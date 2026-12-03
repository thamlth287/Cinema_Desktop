using System.Globalization;
using System.Text.Json;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

public record ChatDraft(int[] SeatIds, Dictionary<int, int> Quantities, DateTime ExpiresAtUtc);

public sealed class BookingChatService(AppDbContext db, SeatHoldService holds, PricingService pricing, ProductService products)
{
    public async Task<BookingChatMessage> ExecuteAsync(BookingToolCall call, Guid cart, DateTime sessionExpiry, CancellationToken ct, int? memberId = null)
    {
        var result = new BookingChatMessage { CartId = cart, CreatedAtUtc = DateTime.UtcNow, Tool = call.Name };
        var a = call.Args;
        if (call.Name == "search_my_bookings")
        {
            result.Answer = await SearchBookingsAsync(a.BookingCode, cart, memberId, ct);
            return result;
        }
        if (call.Name == "get_movie_info")
        {
            result.Answer = await MovieInfoAsync(a, ct);
            return result;
        }
        if (call.Name == "cancel_hold")
        {
            var released = await db.SeatHolds.Where(h => h.CartId == cart && h.TerminalId == SeatHold.OnlineTerminalId
                && (a.ShowtimeId == null || h.ShowtimeId == a.ShowtimeId) && h.ExpiresAtUtc > DateTime.UtcNow).ExecuteDeleteAsync(ct);
            result.Answer = released == 0 ? "Không có ghế đang giữ cho yêu cầu này." : $"Đã hủy giữ {released} ghế.";
            return result;
        }
        var shows = db.Showtimes.AsNoTracking().Where(s => !s.Room.Cinema.IsDemo && s.StartAt > DateTime.UtcNow);
        if (call.Name == "search_movies_and_showtimes")
        {
            result.Answer = await SearchAsync(shows, a, ct);
            return result;
        }
        if (call.Name == "clarify" || a.ShowtimeId is null)
        {
            result.Answer = SafeClarification(a.Question)
                ?? "Bạn muốn xem phim nào, ngày nào và mấy vé? Nếu đã chọn suất, hãy cho mình biết mã suất.";
            return result;
        }
        var show = await shows.Where(s => s.Id == a.ShowtimeId)
            .Select(s => new { s.Id, s.CinemaId, s.StartAt, s.Movie.Genre, s.Movie.AgeRating }).SingleOrDefaultAsync(ct);
        if (show is null)
        {
            result.Answer = "Suất này không còn mở bán. Bạn muốn tra lịch cho ngày nào?";
            return result;
        }
        result.ShowtimeId = show.Id;
        var map = await holds.GetSeatMapAsync(show.CinemaId, show.Id, cart, online: true);
        if (map is null) { result.Answer = "Không tìm thấy sơ đồ ghế."; return result; }
        var mine = map.Seats.Where(s => s.Status == SeatStatus.HeldByMe).ToList();
        var heading = $"Suất #{show.Id} · {map.MovieTitle} · {map.StartAtLocal:HH:mm dd/MM} · {map.RoomName}";
        var context = new UpsellContext(show.Genre, show.AgeRating, (show.StartAt + SeedData.VnOffset).Hour, a.TicketType);
        var answer = call.Name switch
        {
            "get_seat_map_and_prices" => await DescribeAsync(show.CinemaId, map),
            "hold_seats_for_chat" => await HoldAsync(show.CinemaId, map, a, cart, sessionExpiry, mine, context),
            "recommend_concessions" => await RecommendAsync(show.CinemaId, a.Count ?? Math.Max(1, mine.Count), a.Preference, context),
            "create_online_booking_draft" => await DraftAsync(result, show.CinemaId, map, mine, a.Combos ?? []),
            _ => "Bạn có thể hỏi lịch chiếu, giá, giữ ghế, chọn combo hoặc lập đơn nháp."
        };
        result.Answer = heading + "\n" + answer;
        return result;
    }

    private async Task<string> SearchBookingsAsync(string? bookingCode, Guid cart, int? memberId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(bookingCode)) return "Bạn muốn tra mã đặt vé nào?";
        var code = bookingCode.Trim().ToUpperInvariant();
        var order = await db.Orders.Where(o => db.OnlineBookings.Any(b => b.OrderId == o.Id && (b.BookingCode == code || o.OrderCode == code))
                && ((memberId != null && o.MemberId == memberId)
                    || db.ChatMessages.Any(m => m.CartId == cart && m.DraftKey == o.IdempotencyKey)))
            .Include(o => o.Items).Include(o => o.Tickets).ThenInclude(t => t.Seats)
            .AsNoTracking().AsSplitQuery().SingleOrDefaultAsync(ct);
        if (order == null) return "Không tìm thấy đơn đặt vé của bạn với mã này.";
        var showIds = order.Tickets.Select(t => t.ShowtimeId).Distinct().ToArray();
        var shows = await db.Showtimes.Where(s => showIds.Contains(s.Id)).OrderBy(s => s.StartAt)
            .Select(s => new { s.StartAt, s.Movie.Title }).ToListAsync(ct);
        var seatIds = order.Tickets.SelectMany(t => t.Seats).Select(s => s.SeatId).Distinct().ToArray();
        var seats = await db.Seats.Where(s => seatIds.Contains(s.Id)).OrderBy(s => s.Row).ThenBy(s => s.Number)
            .Select(s => s.Row + s.Number.ToString()).ToListAsync(ct);
        var lines = shows.Select(s => $"{s.Title} · {(s.StartAt + SeedData.VnOffset):dd/MM HH:mm}").ToList();
        if (seats.Count > 0) lines.Add("Ghế: " + string.Join(", ", seats));
        lines.AddRange(order.Items.Where(i => i.Kind == OrderItemKind.Product).Select(i => $"{i.Quantity} × {i.Description}"));
        lines.Add($"Đơn #{order.OrderCode} · {Money(order.NetAmount)} · {order.Status}");
        return string.Join("\n", lines);
    }

    /// <summary>Thông tin phim từ DB và bản tóm tắt đánh giá đã cache (AI-01 tư vấn phim, AI-07).</summary>
    private async Task<string> MovieInfoAsync(BookingArguments a, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var movies = db.Movies.AsNoTracking()
            .Where(m => db.Showtimes.Any(s => s.MovieId == m.Id && s.StartAt > now && !s.Room.Cinema.IsDemo));
        if (!string.IsNullOrWhiteSpace(a.Title)) movies = movies.Where(m => m.Title.Contains(a.Title));
        if (!string.IsNullOrWhiteSpace(a.Genre)) movies = movies.Where(m => m.Genre.Contains(a.Genre));
        if (!string.IsNullOrWhiteSpace(a.AgeRating)) movies = movies.Where(m => m.AgeRating == a.AgeRating);
        var list = await movies.OrderBy(m => m.Title).Take(6).Select(m => new {
                m.Title, m.Genre, m.AgeRating, m.DurationMinutes, m.Format, m.Description, m.ReviewSummary,
                Ratings = db.MovieReviews.Where(r => r.MovieId == m.Id && r.Status == "Approved" && !r.IsToxic).Select(r => r.Rating).ToList() })
            .ToListAsync(ct);
        if (list.Count == 0) return "Không tìm thấy phim đang chiếu khớp yêu cầu.";
        bool brief = list.Count > 2;   // nhiều phim: chỉ liệt kê gọn
        return string.Join("\n\n", list.Select(m =>
        {
            var lines = new List<string> { $"{m.Title} · {(string.IsNullOrWhiteSpace(m.Genre) ? "chưa phân loại" : m.Genre)} · {m.AgeRating} · {m.DurationMinutes} phút · {m.Format}" };
            if (m.Ratings.Count > 0) lines.Add($"Khán giả chấm {m.Ratings.Average():0.0}/5 ({m.Ratings.Count} đánh giá).");
            if (!brief && !string.IsNullOrWhiteSpace(m.Description)) lines.Add(m.Description.Trim());
            var summary = ReviewSummary.From(m.ReviewSummary);
            if (summary is not null)
            {
                lines.Add("AI tóm tắt đánh giá: " + summary.Overall);
                if (!brief && summary.Pros.Length > 0) lines.Add("Khen: " + string.Join("; ", summary.Pros));
                if (!brief && summary.Cons.Length > 0) lines.Add("Chê: " + string.Join("; ", summary.Cons));
            }
            return string.Join("\n", lines);
        })) + (brief ? "\nBạn muốn xem chi tiết phim nào?" : "");
    }

    private async Task<string> SearchAsync(IQueryable<Showtime> shows, BookingArguments a, CancellationToken ct)
    {
        var date = DateOnly.FromDateTime(DateTime.UtcNow + SeedData.VnOffset);
        var from = TimeOnly.MinValue;
        var until = TimeOnly.MaxValue;
        if ((a.Date != null && !DateOnly.TryParseExact(a.Date, "yyyy-MM-dd", out date))
            || date.Year is < 2000 or > 9998
            || (a.From != null && !TimeOnly.TryParseExact(a.From, "HH:mm", out from))
            || (a.Until != null && !TimeOnly.TryParseExact(a.Until, "HH:mm", out until)) || from > until)
            return "Bạn vui lòng cho biết ngày và khoảng giờ chiếu hợp lệ.";
        var start = date.ToDateTime(from) - SeedData.VnOffset;
        var end = date.ToDateTime(until) - SeedData.VnOffset;
        shows = shows.Where(s => s.StartAt >= start && s.StartAt <= end);
        if (!string.IsNullOrWhiteSpace(a.Title)) shows = shows.Where(s => s.Movie.Title.Contains(a.Title));
        if (!string.IsNullOrWhiteSpace(a.Genre)) shows = shows.Where(s => s.Movie.Genre.Contains(a.Genre));
        if (!string.IsNullOrWhiteSpace(a.AgeRating)) shows = shows.Where(s => s.Movie.AgeRating == a.AgeRating);
        var now = DateTime.UtcNow;
        var count = Math.Max(1, a.Count ?? 1);
        var list = await shows.Select(s => new { s.Id, s.Movie.Title, s.Movie.AgeRating, s.StartAt, Room = s.Room.Name,
                Free = s.Room.Seats.Count(seat => !seat.IsBlocked
                    && !db.TicketSeats.Any(t => t.ShowtimeId == s.Id && t.SeatId == seat.Id && t.IsActive)
                    && !db.SeatHolds.Any(h => h.ShowtimeId == s.Id && h.SeatId == seat.Id && h.ExpiresAtUtc > now)) })
            .Where(s => s.Free >= count).OrderBy(s => s.StartAt).ThenBy(s => s.Id).Take(12).ToListAsync(ct);
        return list.Count == 0 ? $"Chưa tìm thấy suất còn đủ ghế ngày {date:dd/MM} với bộ lọc này."
            : string.Join("\n", list.Select(s => $"#{s.Id} · {s.Title} ({s.AgeRating}) · {(s.StartAt + SeedData.VnOffset):HH:mm dd/MM} · {s.Room} · {s.Free} ghế trống"))
                + "\nBạn chọn suất nào để xem giá và sơ đồ ghế?";
    }

    private static string Money(decimal price) => price.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " ₫";
    private static string Label(SeatDto s) => $"{s.Row}{s.Number}";

    private async Task<string> DescribeAsync(int cinemaId, SeatMapDto map)
    {
        var prices = await pricing.GetPriceListAsync(cinemaId, map.ShowtimeId);
        if (prices is null || prices.Prices.Count == 0) return "Suất này chưa có bảng giá.";
        var lines = prices.TicketTypes.Select(t => new { t.Name, Prices = prices.Prices.Where(p => p.TicketTypeId == t.Id) })
            .Where(t => t.Prices.Any()).Select(t => t.Name + " · " + string.Join(", ", t.Prices.Select(p => $"{p.SeatType} {Money(p.Price)}")));
        var free = map.Seats.Where(s => s.Status == SeatStatus.Available).GroupBy(s => s.Row)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(Label))}");
        return string.Join("\n", lines) + "\nGhế trống:\n" + (free.Any() ? string.Join("\n", free) : "Hết ghế.");
    }

    public static List<SeatDto> Suggest(IReadOnlyList<SeatDto> seats, int tickets, bool couple, string[] rows)
    {
        if (tickets is < 1 or > 10) return [];
        var allRows = seats.GroupBy(s => s.Row).ToList();
        var size = couple ? 2 * tickets : tickets;
        var candidates = new List<(double Score, List<SeatDto> Seats)>();
        for (int r = 0; r < allRows.Count; r++)
        {
            var row = allRows[r].OrderBy(s => s.Number).ToList();
            if (rows.Length > 0 && !rows.Contains(row[0].Row, StringComparer.OrdinalIgnoreCase)) continue;
            for (int i = 0; i + size <= row.Count; i++)
            {
                var block = row.GetRange(i, size);
                if (block.Any(s => s.Status != SeatStatus.Available || s.CoupleGroup.HasValue != couple)
                    || block[^1].Number - block[0].Number != size - 1
                    || (couple && block.GroupBy(s => s.CoupleGroup).Any(g => g.Count() != 2))) continue;
                var score = Math.Abs(r - (allRows.Count - 1) / 2.0) * 10 + Math.Abs(i - (row.Count - size) / 2.0);
                candidates.Add((score, block));
            }
        }
        return candidates.OrderBy(c => c.Score).Select(c => c.Seats).FirstOrDefault() ?? [];
    }

    private async Task<string> HoldAsync(int cinemaId, SeatMapDto map, BookingArguments a, Guid cart,
        DateTime expiry, List<SeatDto> mine, UpsellContext context)
    {
        if (a.Count is null or < 1 or > 10) return "Bạn muốn giữ từ 1 đến 10 vé cho suất này?";
        var type = a.TicketType?.ToUpperInvariant();
        if (type is not ("ADULT" or "COUPLE")) return "Cổng online bán Adult và Couple. Vé ưu đãi cần kiểm tra giấy tờ tại quầy.";
        if (mine.Count > 0) return $"Bạn đang giữ {string.Join(", ", mine.Select(Label))}. Mở sơ đồ để đổi ghế hoặc yêu cầu lập đơn nháp.";
        bool couple = type == "COUPLE";
        var picked = Suggest(map.Seats, a.Count.Value, couple, a.Rows ?? []);
        var exact = a.Seats ?? [];
        if (exact.Length > 0)
        {
            var wanted = map.Seats.Where(s => exact.Contains(Label(s), StringComparer.OrdinalIgnoreCase)).ToList();
            // Nói rõ vì sao không giữ được đúng ghế khách chọn, rồi mới đề xuất ghế khác
            string? reason = null;
            var missing = exact.Where(e => !wanted.Any(s => string.Equals(Label(s), e, StringComparison.OrdinalIgnoreCase))).ToList();
            var taken = wanted.Where(s => s.Status != SeatStatus.Available).ToList();
            if (missing.Count > 0) reason = $"Phòng này không có ghế {string.Join(", ", missing)}.";
            else if (taken.Count > 0) reason = $"Ghế {string.Join(", ", taken.Select(Label))} đang có người giữ hoặc đã bán.";
            else if (wanted.Any(s => s.CoupleGroup.HasValue != couple))
                reason = couple ? "Vé Couple chỉ dùng cho ghế đôi (hàng ghế đôi)." : "Ghế đôi chỉ bán theo vé Couple.";
            else if (wanted.Count != a.Count * (couple ? 2 : 1) || (couple && wanted.GroupBy(s => s.CoupleGroup).Any(g => g.Count() != 2)))
                reason = couple ? $"{a.Count} vé Couple cần đúng {a.Count} cặp ghế đôi." : $"Số ghế chọn ({wanted.Count}) khác số vé ({a.Count}).";
            if (reason is not null) return reason + " " + Alternative(picked);
            picked = wanted;
        }
        if (picked.Count == 0)
            return (a.Rows is { Length: > 0 } ? $"Hàng {string.Join(", ", a.Rows)} không còn đủ ghế trống liền nhau. " : "")
                + Alternative(Suggest(map.Seats, a.Count.Value, couple, []));
        var prices = await pricing.GetPriceListAsync(cinemaId, map.ShowtimeId);
        var ticket = prices?.TicketTypes.FirstOrDefault(t => t.Code == type);
        if (ticket == null || picked.Any(s => !prices!.Prices.Any(p => p.TicketTypeId == ticket.Id && p.SeatType == s.SeatType)))
            return "Chưa có giá online cho cụm ghế này.";
        var result = await holds.HoldOnlineAsync(cinemaId, new(map.ShowtimeId, cart, picked.Select(s => s.Id).ToList()), expiry, fromChat: true);
        if (!result.Success)
        {
            var latest = await holds.GetSeatMapAsync(cinemaId, map.ShowtimeId, cart, online: true);
            return result.Message + " " + Alternative(Suggest(latest?.Seats ?? [], a.Count.Value, couple, []));
        }
        return $"{HeldPrefix}{string.Join(", ", picked.Select(Label))} đến {(result.ExpiresAtUtc + SeedData.VnOffset):HH:mm:ss}.\n"
            + await RecommendAsync(cinemaId, picked.Count, a.Preference, context) + "\nBạn muốn thêm combo nào hay lập đơn chỉ có vé?";
    }

    /// <summary>Đầu câu trả lời khi giữ ghế thành công; agent dựa vào đây để cho phép lập đơn nháp ngay trong lượt.</summary>
    public const string HeldPrefix = "Đã giữ ";

    private static string Alternative(List<SeatDto> available) => available.Count == 0
        ? "Suất này không còn đủ ghế trống liền nhau. Bạn có thể chọn suất khác."
        : $"Bạn muốn giữ {string.Join(", ", available.Select(Label))} thay thế không?";

    /// <summary>Ngữ cảnh suất chiếu để gợi ý combo (AI-03): thể loại, nhãn tuổi, khung giờ, loại vé.</summary>
    public sealed record UpsellContext(string? Genre, string? AgeRating, int Hour, string? TicketType);

    private static readonly string[] FamilyGenres = ["Gia đình", "Hoạt hình", "Thiếu nhi"];

    private async Task<string> RecommendAsync(int cinemaId, int people, string? preference, UpsellContext? context = null)
    {
        var available = (await products.GetForCinemaAsync(cinemaId)).Where(p => p.IsCombo && p.Available > 0).ToList();
        if (available.Count == 0) return "Hiện không còn combo để đặt.";
        var items = await db.ComboItems.AsNoTracking()
            .Select(i => new { i.ComboId, i.Quantity, Drink = i.Product.Category == ProductCategories.Drink }).ToListAsync();
        var counts = items.GroupBy(i => i.ComboId).ToDictionary(g => g.Key,
            g => (Drinks: g.Where(i => i.Drink).Sum(i => i.Quantity), Items: g.Sum(i => i.Quantity)));
        var ranked = RankCombos(available, counts, people, preference, context);
        var reason = ComboReason(people, context);
        return (reason is null ? "" : reason + "\n")
            + string.Join("\n", ranked.Take(2).Select(p => $"Combo #{p.Id} · {p.Name} · {p.ComboDescription} · {Money(p.Price)} · còn {p.Available}"));
    }

    /// <summary>
    /// Xếp hạng combo còn hàng: ưu tiên sở thích khách nêu, rồi số ly nước khớp số khách,
    /// suất gia đình (phim P/K, hoạt hình) ưu tiên combo nhiều món, suất khuya ưu tiên combo gọn và rẻ.
    /// </summary>
    public static List<ProductDto> RankCombos(IReadOnlyList<ProductDto> combos, IReadOnlyDictionary<int, (int Drinks, int Items)> counts,
        int people, string? preference, UpsellContext? context)
    {
        bool family = context is not null && people >= 3 && (context.AgeRating is "P" or "K"
            || FamilyGenres.Any(g => context.Genre?.Contains(g, StringComparison.OrdinalIgnoreCase) == true));
        bool late = context is { Hour: >= 22 or < 5 };
        return combos
            .OrderByDescending(p => !string.IsNullOrWhiteSpace(preference)
                && (p.Name + " " + p.ComboDescription).Contains(preference, StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => Math.Abs((long)counts.GetValueOrDefault(p.Id).Drinks - people))
            .ThenByDescending(p => family ? counts.GetValueOrDefault(p.Id).Items : 0)
            .ThenBy(p => late ? counts.GetValueOrDefault(p.Id).Items : 0)
            .ThenBy(p => p.Price)
            .ToList();
    }

    private static string? ComboReason(int people, UpsellContext? context)
    {
        if (context is null) return null;
        var who = context.TicketType?.ToUpperInvariant() is "COUPLE" or "COUPLE_U22" ? "cặp đôi"
            : people == 1 ? "đi một mình" : $"nhóm {people} người";
        var when = context.Hour is >= 22 or < 5 ? ", suất khuya" : "";
        return $"Gợi ý combo cho {who}{when}:";
    }

    /// <summary>
    /// Câu hỏi làm rõ do LLM soạn chỉ được dùng khi không chứa con số hay tiền tệ,
    /// để chatbot không thể "bịa" giờ chiếu, giá, mã suất hoặc số ghế (BR-15).
    /// </summary>
    public static string? SafeClarification(string? question)
    {
        var text = question?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 240 || text.Any(char.IsDigit)
            || text.Contains('₫') || text.Contains("đồng", StringComparison.OrdinalIgnoreCase)
            || text.Contains("VND", StringComparison.OrdinalIgnoreCase)) return null;
        return text;
    }

    /// <summary>Trạng thái thật của phiên chat (ghế đang giữ) để đưa vào prompt cho LLM.</summary>
    public async Task<string?> DescribeSessionAsync(Guid cart, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var held = await db.SeatHolds.AsNoTracking()
            .Where(h => h.CartId == cart && h.TerminalId == SeatHold.OnlineTerminalId && h.ExpiresAtUtc > now)
            .Join(db.Seats, h => h.SeatId, s => s.Id, (h, s) => new { h.ShowtimeId, h.ExpiresAtUtc, s.Row, s.Number })
            .ToListAsync(ct);
        if (held.Count == 0) return "Khách chưa giữ ghế nào.";
        return string.Join(" ", held.GroupBy(h => h.ShowtimeId).Select(g =>
            $"Đang giữ suất #{g.Key}, ghế {string.Join(", ", g.OrderBy(x => x.Row).ThenBy(x => x.Number).Select(x => x.Row + x.Number))}, " +
            $"hết hạn lúc {(g.Min(x => x.ExpiresAtUtc) + SeedData.VnOffset):HH:mm:ss}."));
    }

    private async Task<string> DraftAsync(BookingChatMessage message, int cinemaId, SeatMapDto map,
        List<SeatDto> mine, ChatCombo[] combos)
    {
        if (mine.Count == 0 || map.MyHoldExpiresAtUtc is not { } expires || expires <= DateTime.UtcNow)
            return "Bạn cần giữ ghế trước khi lập đơn nháp.";
        if (combos.Length > 20 || combos.Any(c => c is null || c.Quantity is < 1 or > 20)
            || combos.Select(c => c.ProductId).Distinct().Count() != combos.Length)
            return "Số lượng hoặc mã combo không hợp lệ.";
        var catalog = (await products.GetForCinemaAsync(cinemaId)).Where(p => p.IsCombo).ToDictionary(p => p.Id);
        if (combos.Any(c => !catalog.TryGetValue(c.ProductId, out var p) || p.Available < c.Quantity))
            return "Combo đã chọn không còn đủ hàng. Hãy chọn lại hoặc lập đơn chỉ có vé.";
        message.DraftKey = Guid.NewGuid();
        message.DraftJson = JsonSerializer.Serialize(new ChatDraft(mine.Select(s => s.Id).Order().ToArray(),
            combos.ToDictionary(c => c.ProductId, c => c.Quantity), expires));
        var items = string.Join(", ", combos.Select(c => $"{c.Quantity} × {catalog[c.ProductId].Name}"));
        return $"Đơn nháp · ghế {string.Join(", ", mine.Select(Label))}{(items.Length > 0 ? " · " + items : "")}. " +
            $"Vui lòng xem tổng tiền và xác nhận trước {(expires + SeedData.VnOffset):HH:mm:ss}.";
    }
}
