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
    public async Task<BookingChatMessage> ExecuteAsync(BookingToolCall call, Guid cart, DateTime sessionExpiry, CancellationToken ct)
    {
        var result = new BookingChatMessage { CartId = cart, CreatedAtUtc = DateTime.UtcNow, Tool = call.Name };
        var a = call.Args;
        var shows = db.Showtimes.AsNoTracking().Where(s => !s.Room.Cinema.IsDemo && s.StartAt > DateTime.UtcNow);
        if (call.Name == "search_movies_and_showtimes")
        {
            result.Answer = await SearchAsync(shows, a, ct);
            return result;
        }
        if (call.Name == "clarify" || a.ShowtimeId is null)
        {
            result.Answer = "Bạn muốn xem phim nào, ngày nào và mấy vé? Nếu đã chọn suất, hãy cho mình biết mã suất.";
            return result;
        }
        var show = await shows.Where(s => s.Id == a.ShowtimeId)
            .Select(s => new { s.Id, s.CinemaId }).SingleOrDefaultAsync(ct);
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
        var answer = call.Name switch
        {
            "get_seat_map_and_prices" => await DescribeAsync(show.CinemaId, map),
            "hold_seats_for_chat" => await HoldAsync(show.CinemaId, map, a, cart, sessionExpiry, mine),
            "recommend_concessions" => await RecommendAsync(show.CinemaId, a.Count ?? Math.Max(1, mine.Count), a.Preference),
            "create_online_booking_draft" => await DraftAsync(result, show.CinemaId, map, mine, a.Combos ?? []),
            _ => "Bạn có thể hỏi lịch chiếu, giá, giữ ghế, chọn combo hoặc lập đơn nháp."
        };
        result.Answer = heading + "\n" + answer;
        return result;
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
        DateTime expiry, List<SeatDto> mine)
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
            if (wanted.Count != exact.Length || wanted.Count != a.Count * (couple ? 2 : 1)
                || wanted.Any(s => s.Status != SeatStatus.Available || s.CoupleGroup.HasValue != couple)
                || (couple && wanted.GroupBy(s => s.CoupleGroup).Any(g => g.Count() != 2)))
                return Alternative(picked);
            picked = wanted;
        }
        if (picked.Count == 0) return Alternative(Suggest(map.Seats, a.Count.Value, couple, []));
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
        return $"Đã giữ {string.Join(", ", picked.Select(Label))} đến {(result.ExpiresAtUtc + SeedData.VnOffset):HH:mm:ss}.\n"
            + await RecommendAsync(cinemaId, picked.Count, a.Preference) + "\nBạn muốn thêm combo nào hay lập đơn chỉ có vé?";
    }

    private static string Alternative(List<SeatDto> available) => available.Count == 0
        ? "Không còn cụm ghế trống phù hợp. Bạn có thể chọn suất khác."
        : $"Cụm yêu cầu không khả dụng. Bạn muốn giữ {string.Join(", ", available.Select(Label))} thay thế không?";

    private async Task<string> RecommendAsync(int cinemaId, int people, string? preference)
    {
        var available = (await products.GetForCinemaAsync(cinemaId)).Where(p => p.IsCombo && p.Available > 0).ToList();
        if (available.Count == 0) return "Hiện không còn combo để đặt.";
        var drinkCounts = await db.ComboItems.Where(i => i.Product.Category == ProductCategories.Drink)
            .GroupBy(i => i.ComboId).Select(g => new { Id = g.Key, Count = g.Sum(i => i.Quantity) })
            .ToDictionaryAsync(g => g.Id, g => g.Count);
        var best = available.OrderByDescending(p => !string.IsNullOrWhiteSpace(preference)
                && (p.Name + " " + p.ComboDescription).Contains(preference, StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => Math.Abs((long)drinkCounts.GetValueOrDefault(p.Id) - people)).ThenBy(p => p.Price).Take(2);
        return string.Join("\n", best.Select(p => $"Combo #{p.Id} · {p.Name} · {p.ComboDescription} · {Money(p.Price)} · còn {p.Available}"));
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
