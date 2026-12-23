using System.Globalization;
using System.Text.RegularExpressions;
using System.Text.Json;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

public record ChatDraft(int[] SeatIds, Dictionary<int, int> Quantities, DateTime ExpiresAtUtc);

/// <summary>
/// Các công cụ (function calling) của trợ lý đặt vé. Mọi dữ liệu lấy từ DB và các dịch vụ nghiệp vụ sẵn có
/// (SeatHoldService, PricingService, ProductService); tham số do LLM gửi đều được kiểm tra lại ở đây.
/// Mỗi công cụ trả về:
/// - Answer: văn bản dữ liệu thật (gửi lại cho LLM và hiển thị ở trang chat không dùng JavaScript);
/// - Blocks/Brief: thẻ có cấu trúc (phim, suất, tóm tắt đơn…) cho widget.
/// </summary>
public sealed partial class BookingChatService(AppDbContext db, SeatHoldService holds, PricingService pricing, ProductService products,
    IWebHostEnvironment? env = null, IConfiguration? config = null)
{
    public const int MaxRangeDays = 7;
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public async Task<BookingChatMessage> ExecuteAsync(BookingToolCall call, Guid cart, DateTime sessionExpiry, CancellationToken ct, int? memberId = null,
        IReadOnlyList<BookingChatMessage>? history = null)
    {
        var result = new BookingChatMessage { CartId = cart, CreatedAtUtc = DateTime.UtcNow, Tool = call.Name };
        var a = call.Args;
        switch (call.Name)
        {
            case "search_my_bookings":
                result.Answer = await SearchBookingsAsync(result, a.BookingCode, cart, memberId, ct);
                return result;
            case "get_cinema_policies":
                result.Answer = CinemaPolicies(result, a.Topic);
                return result;
            case "get_movie_info":
                result.Answer = await MovieInfoAsync(result, a, ct);
                return result;
            case "get_cinemas":
                result.Answer = await CinemasAsync(result, ct);
                return result;
            case "get_promotions":
                result.Answer = await PromotionsAsync(result, ct);
                return result;
            case "cancel_hold":
                var released = await db.SeatHolds.Where(h => h.CartId == cart && h.TerminalId == SeatHold.OnlineTerminalId
                    && (a.ShowtimeId == null || h.ShowtimeId == a.ShowtimeId) && h.ExpiresAtUtc > DateTime.UtcNow).ExecuteDeleteAsync(ct);
                result.Answer = released == 0 ? "Không có ghế đang giữ cho yêu cầu này." : $"Đã hủy giữ {released} ghế.";
                return result;
        }
        var shows = db.Showtimes.AsNoTracking().Where(s => !s.Room.Cinema.IsDemo && s.StartAt > DateTime.UtcNow);
        if (call.Name == "search_movies_and_showtimes")
        {
            result.Answer = await SearchAsync(result, shows, a, ct);
            return result;
        }
        if (call.Name == "get_ticket_prices" && a.ShowtimeId is null)
        {
            result.Answer = await BasePricesAsync(result, a.Cinema, ct);
            return result;
        }
        if (call.Name == "recommend_concessions" && a.ShowtimeId is null)
        {
            var heldShow = await db.SeatHolds.Where(h => h.CartId == cart && h.TerminalId == SeatHold.OnlineTerminalId && h.ExpiresAtUtc > DateTime.UtcNow)
                .Select(h => (int?)h.ShowtimeId).FirstOrDefaultAsync(ct);
            if (heldShow is null)
            {
                var cinema = await db.Cinemas.Where(c => !c.IsDemo).OrderBy(c => c.Id).Select(c => new { c.Id, c.Name }).FirstOrDefaultAsync(ct);
                if (cinema is null) { result.Answer = "Hiện không còn combo để đặt."; return result; }
                result.Answer = $"Combo bắp nước tại {cinema.Name}:\n" + await RecommendAsync(result, cinema.Id, Math.Clamp(a.Count ?? 2, 1, 10), a.Preference, null, null);
                return result;
            }
            a = a with { ShowtimeId = heldShow };
        }
        if (call.Name == "clarify" || a.ShowtimeId is null)
        {
            result.Answer = SafeClarification(a.Question)
                ?? "Bạn muốn xem phim nào, ngày nào và mấy vé? Nếu đã chọn suất, hãy cho mình biết mã suất.";
            return result;
        }
        var show = await shows.Where(s => s.Id == a.ShowtimeId)
            .Select(s => new { s.Id, s.CinemaId, s.StartAt, s.MovieId, s.Movie.Genre, s.Movie.AgeRating, Cinema = s.Room.Cinema.Name })
            .SingleOrDefaultAsync(ct);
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
        var place = $"{Day(map.StartAtLocal)} · {map.RoomName} · {show.Cinema}";
        var context = new UpsellContext(show.Genre, show.AgeRating, (show.StartAt + SeedData.VnOffset).Hour, a.TicketType);
        var answer = call.Name switch
        {
            "get_seat_map_and_prices" or "get_ticket_prices" => await DescribeAsync(result, show.CinemaId, map, place),
            "hold_seats_for_chat" => await HoldAsync(result, show.CinemaId, map, a, cart, sessionExpiry, mine, context, place),
            "recommend_concessions" => await RecommendAsync(result, show.CinemaId, a.Count ?? Math.Max(1, mine.Count), a.Preference, context,
                mine.Count > 0 ? show.Id : null),
            "create_online_booking_draft" => mine.Count == 0
                ? LostSeats(result, map, history, "lập đơn nháp")
                : await DraftAsync(result, show.CinemaId, map, mine, a.Combos ?? [], place, cart, show.AgeRating),
            _ => "Bạn có thể hỏi lịch chiếu, giá, giữ ghế, chọn combo hoặc lập đơn nháp."
        };
        result.Answer = heading + "\n" + answer;
        return result;
    }

    // ===== Phim =====

    private sealed record MovieRow(int Id, string Title, string Genre, string AgeRating, int DurationMinutes, string Format,
        string Description, string? TrailerFileName, MovieReviewSummary? Summary, int RatingCount, double AverageRating, DateTime? NextShow, bool HasOpened);

    private List<MovieRow>? movieCache;
    private DateTime movieCacheAtUtc;

    /// <summary>
    /// Danh sách phim kèm điểm và suất gần nhất. Service sống theo request nên nhớ tạm trong 30 giây là đủ để một lượt chat
    /// (tính trạng thái, tra phim, tìm suất, tính lại trạng thái) chỉ truy vấn một lần; ghế trống và giá luôn đọc trực tiếp từ DB.
    /// </summary>
    private async Task<List<MovieRow>> LoadMoviesAsync(CancellationToken ct)
    {
        if (movieCache is not null && DateTime.UtcNow - movieCacheAtUtc < TimeSpan.FromSeconds(30)) return movieCache;
        movieCache = await QueryMoviesAsync(ct);
        movieCacheAtUtc = DateTime.UtcNow;
        return movieCache;
    }

    private async Task<List<MovieRow>> QueryMoviesAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var todayEnd = DateOnly.FromDateTime(now + SeedData.VnOffset).AddDays(1).ToDateTime(TimeOnly.MinValue) - SeedData.VnOffset;
        // Chỉ lấy số lượng và điểm trung bình để tránh lặp mô tả và bản tóm tắt theo từng đánh giá.
        var reviews = db.MovieReviews.Where(r => r.Status == "Approved" && !r.IsToxic);
        return await db.Movies.AsNoTracking().Select(m => new MovieRow(m.Id, m.Title, m.Genre, m.AgeRating, m.DurationMinutes, m.Format,
                m.Description, m.TrailerFileName, m.ReviewSummary,
                reviews.Count(r => r.MovieId == m.Id),
                reviews.Where(r => r.MovieId == m.Id).Average(r => (double?)r.Rating) ?? 0,
                db.Showtimes.Where(s => s.MovieId == m.Id && s.StartAt > now && !s.Room.Cinema.IsDemo).Min(s => (DateTime?)s.StartAt),
                db.Showtimes.Any(s => s.MovieId == m.Id && s.StartAt < todayEnd && !s.Room.Cinema.IsDemo)))
            .ToListAsync(ct);
    }

    private static List<MovieRow> Filter(List<MovieRow> movies, BookingArguments a)
    {
        IEnumerable<MovieRow> list = movies;
        if (!string.IsNullOrWhiteSpace(a.Title)) list = ChatText.Best(list, a.Title, m => m.Title);
        if (!string.IsNullOrWhiteSpace(a.Genre))
            list = list.Where(m => m.Genre.Split([',', '/', ';'], StringSplitOptions.RemoveEmptyEntries).Append(m.Genre)
                .Any(g => ChatText.Matches(a.Genre, g)));
        if (!string.IsNullOrWhiteSpace(a.AgeRating)) list = list.Where(m => string.Equals(m.AgeRating, a.AgeRating.Trim(), StringComparison.OrdinalIgnoreCase));
        return list.ToList();
    }

    /// <summary>Thông tin phim từ DB và bản tóm tắt đánh giá đã cache (AI-01 tư vấn phim, AI-07). Status: now | upcoming | all.</summary>
    private async Task<string> MovieInfoAsync(BookingChatMessage message, BookingArguments a, CancellationToken ct)
    {
        var all = await LoadMoviesAsync(ct);
        var status = a.Status?.Trim().ToLowerInvariant();
        var pool = status switch
        {
            "upcoming" => all.Where(m => !m.HasOpened).ToList(),
            "all" => all,
            _ => string.IsNullOrWhiteSpace(a.Title) ? all.Where(m => m.HasOpened && m.NextShow != null).ToList() : all,
        };
        var list = Filter(pool, a);
        if (string.IsNullOrWhiteSpace(a.Title))
            list = list.OrderByDescending(m => m.AverageRating).ThenByDescending(m => m.RatingCount)
                .ThenBy(m => m.NextShow ?? DateTime.MaxValue).ThenBy(m => m.Title).ToList();
        if (status == "upcoming") list = list.OrderBy(m => m.NextShow ?? DateTime.MaxValue).ThenBy(m => m.Title).ToList();
        list = list.Take(6).ToList();
        if (list.Count == 0)
            return status == "upcoming" ? "Hiện chưa có phim sắp chiếu trong hệ thống."
                : "Không tìm thấy phim đang chiếu khớp yêu cầu." + (string.IsNullOrWhiteSpace(a.Genre) ? "" : " Phim có thể chưa được phân loại thể loại.");
        bool brief = list.Count > 2;
        message.Blocks.Add(new("movies", list.Select(MovieCard).ToList(), status == "upcoming" ? "Phim sắp chiếu" : null));
        message.Brief = list.Count == 1 ? $"Thông tin phim {list[0].Title}:" : status == "upcoming" ? "Các phim sắp chiếu:" : "Các phim phù hợp:";
        return string.Join("\n\n", list.Select(m =>
        {
            var lines = new List<string> { $"{m.Title} · {(string.IsNullOrWhiteSpace(m.Genre) ? "chưa phân loại" : m.Genre)} · {m.AgeRating} · {m.DurationMinutes} phút · {m.Format}" };
            if (m.RatingCount > 0) lines.Add($"Khán giả chấm {m.AverageRating:0.0}/5 ({m.RatingCount} đánh giá).");
            lines.Add(m.NextShow is { } next ? $"{(m.HasOpened ? "Suất gần nhất" : "Có lịch từ")} {Day(next + SeedData.VnOffset)}." : "Chưa có lịch chiếu.");
            if (!string.IsNullOrWhiteSpace(m.Description)) lines.Add(brief ? FirstSentence(m.Description, 140) : m.Description.Trim());
            var summary = ReviewSummary.From(m.Summary);
            if (summary is not null)
            {
                lines.Add("Tóm tắt đánh giá: " + summary.Overall);
                if (!brief && summary.Pros.Length > 0) lines.Add("Khen: " + string.Join("; ", summary.Pros));
                if (!brief && summary.Cons.Length > 0) lines.Add("Chê: " + string.Join("; ", summary.Cons));
            }
            return string.Join("\n", lines);
        })) + (brief ? "\nBạn muốn xem chi tiết phim nào?" : "");
    }

    private ChatCard MovieCard(MovieRow m)
    {
        var actions = new List<ChatAction> { ChatAction.Link("Chi tiết", $"/khach/{m.Id}") };
        if (m.TrailerFileName is not null) actions.Add(ChatAction.Link("Trailer", $"/api/movies/{m.Id}/trailer"));
        if (m.NextShow is not null) actions.Add(ChatAction.Ask("Đặt vé", $"Đặt vé phim {m.Title}"));
        var lines = new List<string>();
        if (m.RatingCount > 0) lines.Add($"★ {m.AverageRating:0.0}/5 · {m.RatingCount} đánh giá");
        lines.Add(m.NextShow is { } next ? $"{(m.HasOpened ? "Suất gần nhất" : "Khởi chiếu")} {Day(next + SeedData.VnOffset)}" : "Chưa có lịch chiếu");
        var meta = string.Join(" · ", new[] { m.Genre, $"{m.DurationMinutes} phút", m.AgeRating, m.Format }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return new(m.Title, meta, Poster(m.TrailerFileName),
            string.IsNullOrWhiteSpace(m.Description) ? null : FirstSentence(m.Description, 140), lines, null, actions);
    }

    /// <summary>Poster dùng chung quy ước với Cổng khách: wwwroot/customer/posters/&lt;tên trailer&gt;.jpg.</summary>
    private string? Poster(string? trailerFile)
    {
        if (trailerFile is null || env?.WebRootFileProvider is null) return null;
        var path = "customer/posters/" + Path.GetFileNameWithoutExtension(trailerFile) + ".jpg";
        return env.WebRootFileProvider.GetFileInfo(path).Exists ? "/" + path : null;
    }

    /// <summary>Câu đầu của phần giới thiệu, cắt gọn khi liệt kê nhiều phim.</summary>
    public static string FirstSentence(string text, int max)
    {
        text = text.Trim();
        var end = text.IndexOfAny(['.', '!', '?']);
        if (end > 0 && end < max) return text[..(end + 1)];
        return text.Length <= max ? text : text[..max].TrimEnd() + "…";
    }

    // ===== Suất chiếu =====

    private async Task<string> SearchAsync(BookingChatMessage message, IQueryable<Showtime> shows, BookingArguments a, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow + SeedData.VnOffset);
        var date = today;
        var dateTo = (DateOnly?)null;
        var from = TimeOnly.MinValue;
        var until = TimeOnly.MaxValue;
        if ((a.Date != null && !DateOnly.TryParseExact(a.Date, "yyyy-MM-dd", out date))
            || (a.DateTo != null && !DateOnly.TryParseExact(a.DateTo, "yyyy-MM-dd", out _))
            || date.Year is < 2000 or > 9998
            || (a.From != null && !TimeOnly.TryParseExact(a.From, "HH:mm", out from))
            || (a.Until != null && !TimeOnly.TryParseExact(a.Until, "HH:mm", out until)) || from > until)
            return "Bạn vui lòng cho biết ngày và khoảng giờ chiếu hợp lệ.";
        if (a.DateTo != null) dateTo = DateOnly.ParseExact(a.DateTo, "yyyy-MM-dd");
        if (a.Count is < 1 or > 10)
            return "Mỗi lần đặt từ 1 đến 10 vé. Bạn muốn tìm suất cho bao nhiêu người trong giới hạn này?";
        if (dateTo < date || dateTo?.Year > 9998) return "Bạn vui lòng chọn ngày kết thúc hợp lệ, từ ngày bắt đầu trở đi.";
        var lastDay = dateTo is { } to && to > date ? (to.DayNumber - date.DayNumber > MaxRangeDays ? date.AddDays(MaxRangeDays) : to) : date;

        var movies = await LoadMoviesAsync(ct);
        var wanted = Filter(movies.Where(m => m.NextShow != null).ToList(), a);
        bool filtered = !string.IsNullOrWhiteSpace(a.Title) || !string.IsNullOrWhiteSpace(a.Genre) || !string.IsNullOrWhiteSpace(a.AgeRating);
        if (filtered && wanted.Count == 0)
        {
            var label = string.Join(", ", new[] { a.Title, a.Genre, a.AgeRating }.Where(x => !string.IsNullOrWhiteSpace(x)));
            return $"Không có phim đang chiếu khớp \"{label}\". Bạn có thể hỏi danh sách phim đang chiếu hoặc phim sắp chiếu.";
        }
        var ids = wanted.Select(m => m.Id).ToList();
        if (filtered) shows = shows.Where(s => ids.Contains(s.MovieId));
        if (!string.IsNullOrWhiteSpace(a.Cinema))
        {
            var cinemas = ChatText.Best(await db.Cinemas.AsNoTracking().Where(c => !c.IsDemo).ToListAsync(ct), a.Cinema,
                c => c.Name + " " + c.Code + " " + c.Address).Select(c => c.Id).ToList();
            if (cinemas.Count == 0) return $"Không tìm thấy rạp \"{a.Cinema}\". Bạn có thể hỏi danh sách rạp.";
            shows = shows.Where(s => cinemas.Contains(s.CinemaId));
        }
        var count = a.Count ?? 1;
        var range = lastDay == date ? $"ngày {date:dd/MM}" : $"từ {date:dd/MM} đến {lastDay:dd/MM}";
        if (a.From != null) range += $" từ {a.From}";
        if (a.Until != null) range += $" đến {a.Until}";
        var next = dateTo > lastDay ? $" Để xem tiếp, hãy hỏi lịch từ {lastDay.AddDays(1):dd/MM/yyyy} đến {dateTo:dd/MM/yyyy}." : "";
        if (a.AfterUtc is DateTime after && a.AfterId is int id)
            shows = shows.Where(s => s.StartAt > after || (s.StartAt == after && s.Id > id));
        var found = await QueryShowsAsync(shows, date, lastDay, from, until, count, ct, 9);
        if (found.Count > 8)
        {
            found.RemoveAt(8);
            message.NextPage = a with { Date = date.ToString("yyyy-MM-dd"), AfterUtc = found[^1].StartAt, AfterId = found[^1].Id };
            next = " Còn suất khác trong khoảng này.";
        }
        if (a.AfterId != null && found.Count == 0) return $"Không còn suất phù hợp {range}.{next}";
        if (found.Count > 0)
        {
            AddShowtimes(message, found, $"Lịch chiếu {range}.{next}");
            message.Brief = $"Hiển thị {found.Count} suất phù hợp {range}.{next}";
            return string.Join("\n", found.Select(Line)) + "\n" + message.Brief + "\nBạn chọn suất nào để xem giá và sơ đồ ghế?";
        }
        // Không có suất đúng yêu cầu: gợi ý các suất gần nhất cùng bộ lọc phim trong 7 ngày tới
        var near = await QueryShowsAsync(shows, today, today.AddDays(MaxRangeDays), TimeOnly.MinValue, TimeOnly.MaxValue, count, ct, 4);
        var none = $"Chưa tìm thấy suất còn đủ ghế {range} với bộ lọc này.{next}";
        if (near.Count == 0) return none;
        AddShowtimes(message, near, "Suất gần nhất còn chỗ");
        message.Brief = none + " Đây là các suất gần nhất còn chỗ:";
        return none + "\nCác suất gần nhất còn chỗ:\n" + string.Join("\n", near.Select(Line)) + "\nBạn có muốn chọn một trong các suất này không?";
    }

    private sealed record ShowRow(int Id, string Title, string AgeRating, DateTime StartAt, string Room, string Cinema, int Free);

    private async Task<List<ShowRow>> QueryShowsAsync(IQueryable<Showtime> shows, DateOnly date, DateOnly lastDay, TimeOnly from, TimeOnly until,
        int count, CancellationToken ct, int take = 8)
    {
        var start = date.ToDateTime(TimeOnly.MinValue) - SeedData.VnOffset;
        var end = lastDay.ToDateTime(TimeOnly.MaxValue) - SeedData.VnOffset;
        var now = DateTime.UtcNow;
        shows = shows.Where(s => s.StartAt >= start && s.StartAt <= end);
        if (from != TimeOnly.MinValue || until != TimeOnly.MaxValue)
        {
            // Mỗi ngày có một khoảng UTC riêng để SQL lọc trước khi đếm ghế và giới hạn kết quả.
            var windows = Enumerable.Range(0, lastDay.DayNumber - date.DayNumber + 1).Select(i =>
            {
                var day = date.AddDays(i);
                var min = day.ToDateTime(from) - SeedData.VnOffset;
                var max = day.ToDateTime(until) - SeedData.VnOffset;
                return shows.Where(s => s.StartAt >= min && s.StartAt <= max);
            });
            shows = windows.Aggregate((left, right) => left.Concat(right));
        }
        return (await shows
            .Select(s => new { s.Id, s.Movie.Title, s.Movie.AgeRating, s.StartAt, Room = s.Room.Name, Cinema = s.Room.Cinema.Name,
                Free = s.Room.Seats.Count(seat => !seat.IsBlocked
                    && !db.TicketSeats.Any(t => t.ShowtimeId == s.Id && t.SeatId == seat.Id && t.IsActive)
                    && !db.SeatHolds.Any(h => h.ShowtimeId == s.Id && h.SeatId == seat.Id && h.ExpiresAtUtc > now)) })
            .Where(s => s.Free >= count).OrderBy(s => s.StartAt).ThenBy(s => s.Id).Take(take).ToListAsync(ct))
            .Select(s => new ShowRow(s.Id, s.Title, s.AgeRating, s.StartAt, s.Room, s.Cinema, s.Free)).ToList();
    }

    private static string Line(ShowRow s) =>
        $"#{s.Id} · {s.Title} ({s.AgeRating}) · {(s.StartAt + SeedData.VnOffset):HH:mm dd/MM} · {s.Room} · {s.Free} ghế trống";

    private static void AddShowtimes(BookingChatMessage message, List<ShowRow> rows, string? title)
    {
        bool manyCinemas = rows.Select(r => r.Cinema).Distinct().Count() > 1;
        message.Blocks.Add(new("showtimes", rows.Take(8).Select(s => new ChatCard(s.Title,
            Day(s.StartAt + SeedData.VnOffset) + " · " + s.Room + (manyCinemas ? " · " + s.Cinema : ""), null, null,
            [$"{s.Free} ghế trống · {s.AgeRating}"], null,
            [ChatAction.Ask("Chọn suất này", $"Chọn suất #{s.Id}"), ChatAction.Link("Sơ đồ ghế", $"/khach/ghe/{s.Id}")])).ToList(), title));
    }

    /// <summary>"20:30 T7 06/12" — giờ Việt Nam kèm thứ trong tuần.</summary>
    public static string Day(DateTime local)
    {
        var dow = local.DayOfWeek == DayOfWeek.Sunday ? "CN" : "T" + ((int)local.DayOfWeek + 1);
        return $"{local:HH:mm} {dow} {local:dd/MM}";
    }

    public static string Money(decimal price) => price.ToString("N0", Vi) + " ₫";
    private static string Label(SeatDto s) => $"{s.Row}{s.Number}";

    // ===== Giá vé =====

    private async Task<string> DescribeAsync(BookingChatMessage message, int cinemaId, SeatMapDto map, string place)
    {
        var prices = await pricing.GetPriceListAsync(cinemaId, map.ShowtimeId);
        if (prices is null || prices.Prices.Count == 0) return "Suất này chưa có bảng giá.";
        var lines = PriceLines(prices);
        var available = map.Seats.Where(s => s.Status == SeatStatus.Available).ToList();
        var free = available.GroupBy(s => s.Row).Select(g => $"{g.Key}: {string.Join(", ", g.Select(Label))}");
        message.Blocks.Add(new("summary", [new(map.MovieTitle, place, null, null,
            [.. lines, $"Còn {available.Count} ghế trống"], null, [ChatAction.Link("Mở sơ đồ ghế", $"/khach/ghe/{map.ShowtimeId}")])]));
        message.Brief = $"Giá vé và ghế trống của suất {map.StartAtLocal:HH:mm dd/MM}:";
        return string.Join("\n", lines) + "\nGhế trống:\n" + (free.Any() ? string.Join("\n", free) : "Hết ghế.");
    }

    private static List<string> PriceLines(PriceListDto prices) =>
        prices.TicketTypes.Select(t => new { t.Name, Prices = prices.Prices.Where(p => p.TicketTypeId == t.Id) })
            .Where(t => t.Prices.Any()).Select(t => t.Name + " · " + string.Join(", ", t.Prices.Select(p => $"{p.SeatType} {Money(p.Price)}"))).ToList();

    /// <summary>Bảng giá chung khi khách chưa chọn suất: theo rạp, ngày thường/cuối tuần; phụ thu định dạng tính thêm.</summary>
    private async Task<string> BasePricesAsync(BookingChatMessage message, string? cinemaQuery, CancellationToken ct)
    {
        var cinemas = await db.Cinemas.AsNoTracking().Where(c => !c.IsDemo).OrderBy(c => c.Id).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(cinemaQuery)) cinemas = ChatText.Best(cinemas, cinemaQuery, c => c.Name + " " + c.Code + " " + c.Address);
        var cinema = cinemas.FirstOrDefault();
        if (cinema is null) return "Không tìm thấy rạp để tra giá.";
        var rows = await db.TicketPrices.AsNoTracking().Where(p => p.CinemaId == cinema.Id)
            .Select(p => new { p.DayType, p.SeatType, p.Price, p.TicketType.Name, p.TicketType.SortOrder, p.TicketType.Code }).ToListAsync(ct);
        if (rows.Count == 0) return $"{cinema.Name} chưa có bảng giá.";
        var lines = rows.GroupBy(r => r.DayType).OrderBy(g => g.Key == DayTypes.Weekday ? 0 : 1).SelectMany(g =>
            new[] { g.Key == DayTypes.Weekday ? "Ngày thường (T2–T6):" : "Cuối tuần (T7, CN):" }
                .Concat(g.GroupBy(r => (r.SortOrder, r.Name)).OrderBy(x => x.Key.SortOrder)
                    .Select(x => $"{x.Key.Name} · " + string.Join(", ", x.OrderBy(r => r.Price).Select(r => $"{r.SeatType} {Money(r.Price)}"))))).ToList();
        var surcharges = pricing.FormatSurcharges().Where(s => s.Value > 0).Select(s => $"{s.Key} +{Money(s.Value)}/ghế").ToList();
        var note = surcharges.Count > 0 ? "Phụ thu định dạng: " + string.Join(", ", surcharges) + "." : null;
        message.Blocks.Add(new("list", [new($"Bảng giá vé · {cinema.Name}", null, null, note, lines)]));
        message.Brief = "Bảng giá vé hiện tại:";
        return $"Bảng giá vé tại {cinema.Name}:\n" + string.Join("\n", lines) + (note is null ? "" : "\n" + note)
            + "\nĐặt online được cả 5 loại vé: Adult, U22, Children (trẻ em, không áp dụng phim T13 trở lên), Couple, Couple U22. Vé U22/trẻ em cần xuất trình giấy tờ khi nhận vé tại quầy.";
    }

    // ===== Giữ ghế =====

    public static List<SeatDto> Suggest(IReadOnlyList<SeatDto> seats, int tickets, bool couple, string[] rows, string? position = null)
    {
        if (tickets is < 1 or > 10) return [];
        var allRows = seats.GroupBy(s => s.Row).ToList();
        var size = couple ? 2 * tickets : tickets;
        // Hàng lý tưởng: giữa phòng lệch về sau một chút (mặc định); "back"/"front" theo yêu cầu khách
        double ideal = (allRows.Count - 1) * (position?.ToLowerInvariant() switch { "back" => 0.85, "front" => 0.15, _ => 0.6 });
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
                var score = Math.Abs(r - ideal) * 10 + Math.Abs(i - (row.Count - size) / 2.0);
                candidates.Add((score, block));
            }
        }
        return candidates.OrderBy(c => c.Score).Select(c => c.Seats).FirstOrDefault() ?? [];
    }

    private async Task<string> HoldAsync(BookingChatMessage message, int cinemaId, SeatMapDto map, BookingArguments a, Guid cart,
        DateTime expiry, List<SeatDto> mine, UpsellContext context, string place)
    {
        if (a.Count is null or < 1 or > 10) return "Bạn muốn giữ từ 1 đến 10 vé cho suất này?";
        var type = (a.TicketType ?? OnlineTicketTypes.Adult).Trim().ToUpperInvariant() switch
        {
            "CHILDREN" or "TRE EM" or "TRẺ EM" or "KID" => OnlineTicketTypes.Child,
            var raw => raw.Replace(' ', '_'),
        };
        var prices = await pricing.GetPriceListAsync(cinemaId, map.ShowtimeId);
        var ticket = prices?.TicketTypes.FirstOrDefault(t => t.Code == type);
        if (ticket is null) return "Loại vé đặt online gồm Adult, U22, Children (trẻ em), Couple và Couple U22. Bạn muốn loại vé nào?";
        if (type == OnlineTicketTypes.Child && !OnlineTicketTypes.ChildAllowed(context.AgeRating))
            return $"Phim này có nhãn {context.AgeRating} nên không bán vé trẻ em. Bạn chọn vé Adult hoặc U22 nhé.";
        bool couple = ticket.IsCouple;
        // Khách đổi suất: ghế đang giữ ở suất khác không còn phù hợp → chỉ bỏ khi giữ thành công suất mới
        var notes = new List<string>();
        var other = await db.SeatHolds.Where(h => h.CartId == cart && h.TerminalId == SeatHold.OnlineTerminalId
            && h.ShowtimeId != map.ShowtimeId && h.ExpiresAtUtc > DateTime.UtcNow).Select(h => h.Id).ToListAsync();
        // Khách đổi số vé/ghế trên cùng suất: ghế mình đang giữ được tính là trống khi chọn lại
        var seats = map.Seats.Select(s => s.Status == SeatStatus.HeldByMe ? s with { Status = SeatStatus.Available } : s).ToList();
        var picked = Suggest(seats, a.Count.Value, couple, a.Rows ?? [], a.Position);
        var exact = a.Seats ?? [];
        if (exact.Length > 0)
        {
            var wanted = seats.Where(s => exact.Contains(Label(s), StringComparer.OrdinalIgnoreCase)).ToList();
            string? reason = null;
            var missing = exact.Where(e => !wanted.Any(s => string.Equals(Label(s), e, StringComparison.OrdinalIgnoreCase))).ToList();
            var taken = wanted.Where(s => s.Status != SeatStatus.Available).ToList();
            if (missing.Count > 0) reason = $"Phòng này không có ghế {string.Join(", ", missing)}.";
            else if (taken.Count > 0) reason = string.Join(" ", new[]
                {
                    taken.Where(s => s.Status == SeatStatus.Sold).Select(Label).ToList() is { Count: > 0 } soldSeats ? $"Ghế {string.Join(", ", soldSeats)} đã có khách đặt." : null,
                    taken.Where(s => s.Status == SeatStatus.Held).Select(Label).ToList() is { Count: > 0 } heldOther ? $"Ghế {string.Join(", ", heldOther)} đang được khách khác giữ (có thể trống lại sau vài phút nếu họ không thanh toán)." : null,
                    taken.Where(s => s.Status == SeatStatus.Blocked).Select(Label).ToList() is { Count: > 0 } blocked ? $"Ghế {string.Join(", ", blocked)} đang tạm khóa." : null,
                }.Where(x => x is not null));
            else if (wanted.Any(s => s.CoupleGroup.HasValue != couple))
                reason = couple ? "Vé Couple chỉ dùng cho ghế đôi (hàng ghế đôi)." : "Ghế đôi chỉ bán theo vé Couple.";
            else if (wanted.Count != a.Count * (couple ? 2 : 1) || (couple && wanted.GroupBy(s => s.CoupleGroup).Any(g => g.Count() != 2)))
                reason = couple ? $"{a.Count} vé Couple cần đúng {a.Count} cặp ghế đôi." : $"Số ghế chọn ({wanted.Count}) khác số vé ({a.Count}).";
            if (reason is not null) return reason + " " + Alternative(picked);
            picked = wanted;
        }
        if (picked.Count == 0)
            return (a.Rows is { Length: > 0 } ? $"Hàng {string.Join(", ", a.Rows)} không còn đủ ghế trống liền nhau. " : "")
                + Alternative(Suggest(seats, a.Count.Value, couple, [], a.Position));
        if (picked.Any(s => !prices!.Prices.Any(p => p.TicketTypeId == ticket.Id && p.SeatType == s.SeatType)))
            return $"Chưa có giá vé {ticket.Name} online cho cụm ghế này.";
        var oldIds = mine.Select(s => s.Id).ToList();
        var newIds = picked.Select(s => s.Id).ToList();
        var result = await holds.HoldOnlineAsync(cinemaId, new(map.ShowtimeId, cart, newIds), expiry,
            fromChat: true, ticketType: type, previousSeats: oldIds, previousHolds: other);
        if (!result.Success)
        {
            var latest = await holds.GetSeatMapAsync(cinemaId, map.ShowtimeId, cart, online: true);
            return result.Message + " " + Alternative(Suggest(latest?.Seats ?? [], a.Count.Value, couple, [], a.Position));
        }
        if (oldIds.ToHashSet().SetEquals(newIds))
            return $"Bạn đang giữ đúng các ghế {string.Join(", ", mine.Select(Label))} (vé {ticket.Name}). Bạn muốn thêm combo hay lập đơn chỉ có vé?";
        if (other.Count > 0) notes.Add($"Đã bỏ {other.Count} ghế đang giữ ở suất khác.");
        if (mine.Count > 0) notes.Add($"Đã đổi từ ghế {string.Join(", ", mine.Select(Label))}.");
        var held = picked.Select(s => s with { Status = SeatStatus.HeldByMe }).ToList();
        var estimate = Estimate(held, prices!, held.ToDictionary(s => s.Id, _ => (string?)type), context.AgeRating);
        var until = (result.ExpiresAtUtc + SeedData.VnOffset)?.ToString("HH:mm:ss");
        message.Blocks.Add(new("summary", [new("Ghế đang giữ cho bạn", map.MovieTitle + " · " + place, null,
            "Ghế chỉ được giữ tạm; bạn xác nhận thanh toán ở bước sau.",
            [$"Ghế: {string.Join(", ", picked.Select(Label))} ({ticket.Name})", $"Giữ đến {until}", .. estimate.Lines,
                .. ticket.RequiresIdCheck ? new[] { "Vé ưu đãi: xuất trình giấy tờ khi nhận vé tại quầy" } : []],
            estimate.Total is { } t ? "Tạm tính " + Money(t) : null,
            [ChatAction.Link("Đổi ghế trên sơ đồ", $"/khach/ghe/{map.ShowtimeId}")])]));
        message.Brief = $"Mình đã giữ ghế **{string.Join(", ", picked.Select(Label))}** cho bạn đến {until}"
            + (estimate.Total is { } sum ? $", tạm tính **{Money(sum)}**." : ".")
            + (notes.Count > 0 ? " " + string.Join(" ", notes) : "")
            + " Bạn muốn thêm bắp nước hay lập đơn chỉ có vé?";
        return $"{HeldPrefix}{string.Join(", ", picked.Select(Label))} đến {until}.\n"
            + (estimate.Total is { } total ? $"Tạm tính {Money(total)} ({string.Join("; ", estimate.Lines)}).\n" : "")
            + (notes.Count > 0 ? string.Join(" ", notes) + "\n" : "")
            + await RecommendAsync(message, cinemaId, picked.Count, a.Preference, context, map.ShowtimeId)
            + "\nBạn muốn thêm combo nào hay lập đơn chỉ có vé?";
    }

    /// <summary>Đầu câu trả lời khi giữ ghế thành công; agent dựa vào đây để cho phép lập đơn nháp ngay trong lượt.</summary>
    public const string HeldPrefix = "Đã giữ ";

    [System.Text.RegularExpressions.GeneratedRegex(@"^Đã giữ (?<seats>[A-Z]{1,2}\d{1,3}(?:, [A-Z]{1,2}\d{1,3})*) đến (?<until>\d{2}:\d{2}:\d{2})\.", System.Text.RegularExpressions.RegexOptions.Multiline)]
    private static partial System.Text.RegularExpressions.Regex HeldLine();

    /// <summary>
    /// Khách muốn tiếp tục (lập đơn…) nhưng không còn ghế nào được giữ cho suất này: nói rõ ghế trước đó ra sao
    /// (hết thời gian giữ, giờ đã có người đặt, đang có khách khác giữ hay vẫn trống) và đưa nút giữ lại / tìm ghế khác.
    /// </summary>
    private static string LostSeats(BookingChatMessage message, SeatMapDto map, IReadOnlyList<BookingChatMessage>? history, string action)
    {
        var last = history?.Where(m => m.ShowtimeId == map.ShowtimeId).Select(m => HeldLine().Match(m.Answer ?? ""))
            .LastOrDefault(m => m.Success);
        var id = map.ShowtimeId;
        if (last is null)
        {
            var text = $"Bạn chưa giữ ghế nào cho suất này nên chưa {action} được. Bạn đi mấy người để mình tìm ghế đẹp?";
            message.Blocks.Add(new("summary", [new("Chưa có ghế đang giữ", $"{map.MovieTitle} · {map.StartAtLocal:HH:mm dd/MM}", null,
                "Hãy chọn ghế trước, sau đó mình lập đơn cho bạn.", null, null,
                [ChatAction.Ask("Tìm 2 ghế đẹp", $"Tìm 2 ghế đẹp nhất ở giữa suất #{id}"), ChatAction.Link("Chọn trên sơ đồ ghế", $"/khach/ghe/{id}")])]));
            message.Brief = text;
            return text;
        }
        var labels = last.Groups["seats"].Value.Split(", ");
        var until = last.Groups["until"].Value;
        var seats = map.Seats.Where(s => labels.Contains(Label(s))).ToList();
        var sold = seats.Where(s => s.Status == SeatStatus.Sold).Select(Label).ToList();
        var held = seats.Where(s => s.Status == SeatStatus.Held).Select(Label).ToList();
        var free = seats.Where(s => s.Status == SeatStatus.Available).Select(Label).ToList();
        var lines = new List<string> { $"Ghế đã giữ: {string.Join(", ", labels)} (hạn giữ đến {until})" };
        if (sold.Count > 0) lines.Add($"Đã có khách khác đặt: {string.Join(", ", sold)}");
        if (held.Count > 0) lines.Add($"Đang được khách khác giữ: {string.Join(", ", held)}");
        if (free.Count > 0) lines.Add($"Vẫn còn trống: {string.Join(", ", free)}");
        var status = sold.Count + held.Count == 0
            ? "Các ghế này hiện vẫn còn trống, bạn có thể giữ lại ngay."
            : free.Count == 0 ? "Rất tiếc, các ghế này không còn trống." : "Một phần ghế không còn trống.";
        var brief = $"Ghế **{string.Join(", ", labels)}** của bạn không còn được giữ (hết thời gian giữ lúc {until} hoặc đã được bỏ chọn) nên chưa {action} được. {status}";
        var actions = new List<ChatAction>();
        if (free.Count == labels.Length) actions.Add(ChatAction.Ask("Giữ lại " + string.Join(", ", labels), $"Giữ lại ghế {string.Join(", ", labels)} suất #{id}"));
        actions.Add(ChatAction.Ask($"Tìm {labels.Length} ghế khác", $"Tìm {labels.Length} ghế đẹp nhất ở giữa suất #{id}"));
        actions.Add(ChatAction.Link("Chọn trên sơ đồ ghế", $"/khach/ghe/{id}"));
        message.Blocks.Add(new("summary", [new("Ghế không còn được giữ", $"{map.MovieTitle} · {map.StartAtLocal:HH:mm dd/MM}", null,
            "Ghế chỉ được giữ tạm trong vài phút; hết hạn hệ thống tự nhả để khách khác đặt.", lines, null, actions)]));
        message.Brief = brief;
        return brief.Replace("**", "");
    }

    private static string Alternative(List<SeatDto> available) => available.Count == 0
        ? "Suất này không còn đủ ghế trống liền nhau. Bạn có thể chọn suất khác."
        : $"Bạn muốn giữ {string.Join(", ", available.Select(Label))} thay thế không?";

    /// <summary>
    /// Tạm tính tiền vé theo đúng quy tắc của trang xác nhận (CustomerCheckout): mỗi ghế (cặp ghế đôi) tính theo loại vé
    /// khách đã chọn (codes: mã ghế → mã loại vé), không chọn thì Adult/Couple. Trang xác nhận và CheckoutService vẫn tính lại khi thanh toán.
    /// </summary>
    public static (decimal? Total, List<string> Lines) Estimate(IEnumerable<SeatDto> held, PriceListDto prices,
        IReadOnlyDictionary<int, string?>? codes = null, string? ageRating = null)
    {
        decimal total = 0;
        var lines = new List<string>();
        var priced = new List<(string Name, string SeatType, decimal Price)>();
        foreach (var group in held.GroupBy(s => (IsCouple: s.CoupleGroup.HasValue, Key: s.CoupleGroup ?? s.Id)))
        {
            var first = group.OrderBy(s => s.Number).First();
            var code = codes?.GetValueOrDefault(first.Id) ?? group.Select(s => codes?.GetValueOrDefault(s.Id)).FirstOrDefault(c => c is not null);
            if (OnlineTicketTypes.Resolve(prices, group.Key.IsCouple, first.SeatType, ageRating, code) is not { } ticket) return (null, []);
            priced.Add((ticket.Type.Name, first.SeatType, ticket.Price));
        }
        foreach (var same in priced.GroupBy(p => p))
        {
            total += same.Key.Price * same.Count();
            lines.Add($"{same.Count()} × {same.Key.Name} {same.Key.SeatType} {Money(same.Key.Price)}");
        }
        return (total, lines);
    }

    // ===== Bắp nước =====

    /// <summary>Ngữ cảnh suất chiếu để gợi ý combo (AI-03): thể loại, nhãn tuổi, khung giờ, loại vé.</summary>
    public sealed record UpsellContext(string? Genre, string? AgeRating, int Hour, string? TicketType);

    private static readonly string[] FamilyGenres = ["Gia đình", "Hoạt hình", "Thiếu nhi"];

    private async Task<string> RecommendAsync(BookingChatMessage message, int cinemaId, int people, string? preference,
        UpsellContext? context, int? heldShowtimeId)
    {
        var available = (await products.GetForCinemaAsync(cinemaId)).Where(p => p.IsCombo && p.Available > 0).ToList();
        if (available.Count == 0) return "Hiện không còn combo để đặt.";
        var items = await db.ComboItems.AsNoTracking()
            .Select(i => new { i.ComboId, i.Quantity, Drink = i.Product.Category == ProductCategories.Drink }).ToListAsync();
        var counts = items.GroupBy(i => i.ComboId).ToDictionary(g => g.Key,
            g => (Drinks: g.Where(i => i.Drink).Sum(i => i.Quantity), Items: g.Sum(i => i.Quantity)));
        var ranked = RankCombos(available, counts, people, preference, context).Take(context is null ? 4 : 2).ToList();
        var reason = ComboReason(people, context);
        message.Blocks.Add(new("list", ranked.Select(p => new ChatCard(p.Name, p.ComboDescription, null, null,
            [$"Còn {p.Available}"], Money(p.Price),
            heldShowtimeId is int sid ? [ChatAction.Ask("Thêm vào đơn", $"Lập đơn nháp suất #{sid} kèm 1 combo #{p.Id}")] : null)).ToList(),
            reason?.TrimEnd(':') ?? "Combo bắp nước"));
        message.Brief ??= reason ?? "Các combo bắp nước còn hàng:";
        return (reason is null ? "" : reason + "\n")
            + string.Join("\n", ranked.Select(p => $"Combo #{p.Id} · {p.Name} · {p.ComboDescription} · {Money(p.Price)} · còn {p.Available}"));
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
            .OrderByDescending(p => !string.IsNullOrWhiteSpace(preference) && ChatText.Matches(preference, p.Name + " " + p.ComboDescription))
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

    // ===== Đơn nháp =====

    private async Task<string> DraftAsync(BookingChatMessage message, int cinemaId, SeatMapDto map,
        List<SeatDto> mine, ChatCombo[] combos, string place, Guid cart, string? ageRating)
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
        var prices = await pricing.GetPriceListAsync(cinemaId, map.ShowtimeId);
        var tickets = prices is null ? (null, []) : Estimate(mine, prices, await OnlineTicketTypes.HeldTypesAsync(db, cart, map.ShowtimeId), ageRating);
        decimal? total = tickets.Total + combos.Sum(c => catalog[c.ProductId].Price * c.Quantity);
        var lines = new List<string> { $"Ghế: {string.Join(", ", mine.Select(Label))}" };
        lines.AddRange(tickets.Lines);
        lines.AddRange(combos.Select(c => $"{c.Quantity} × {catalog[c.ProductId].Name} {Money(catalog[c.ProductId].Price)}"));
        lines.Add($"Xác nhận trước {(expires + SeedData.VnOffset):HH:mm:ss}");
        message.Blocks.Add(new("summary", [new("Đơn nháp chờ bạn xác nhận", map.MovieTitle + " · " + place, null,
            "Chưa thanh toán. Giá và ghế được kiểm tra lại khi bạn xác nhận.", lines, total is { } t ? "Tổng tạm tính " + Money(t) : null,
            [ChatAction.Link("Xác nhận & thanh toán", $"/khach/gio/{map.ShowtimeId}?draft={message.DraftKey}")])]));
        message.Brief = "Đơn nháp đã sẵn sàng. Bạn kiểm tra rồi bấm xác nhận để sang bước thanh toán:";
        return $"Đơn nháp · ghế {string.Join(", ", mine.Select(Label))}{(items.Length > 0 ? " · " + items : "")}. "
            + (total is { } sum ? $"Tổng tạm tính {Money(sum)}. " : "")
            + $"Vui lòng xem tổng tiền và xác nhận trước {(expires + SeedData.VnOffset):HH:mm:ss}.";
    }

    // ===== Rạp, khuyến mãi, vé của tôi =====

    private async Task<string> CinemasAsync(BookingChatMessage message, CancellationToken ct)
    {
        var list = await db.Cinemas.AsNoTracking().Where(c => !c.IsDemo).OrderBy(c => c.Name)
            .Select(c => new { c.Name, c.Address, Rooms = c.Rooms.Count }).ToListAsync(ct);
        if (list.Count == 0) return "Chưa có thông tin rạp.";
        message.Blocks.Add(new("list", list.Select(c => new ChatCard(c.Name, c.Address, null, null, [$"{c.Rooms} phòng chiếu"])).ToList(), "Hệ thống rạp"));
        message.Brief = "Các rạp đang mở bán:";
        return string.Join("\n", list.Select(c => $"{c.Name} · {c.Address} · {c.Rooms} phòng chiếu"));
    }

    /// <summary>Chỉ mã Coupon công khai còn hiệu lực; Voucher cá nhân và PP-Card nhân viên không bao giờ hiển thị.</summary>
    private async Task<string> PromotionsAsync(BookingChatMessage message, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var list = await db.BenefitCodes.AsNoTracking()
            .Where(b => b.BenefitType == BenefitTypes.Coupon && b.IsActive && b.ValidFromUtc <= now && b.ValidToUtc >= now
                && (b.MaxUses == null || b.UsedCount < b.MaxUses))
            .OrderBy(b => b.ValidToUtc).Take(6).ToListAsync(ct);
        if (list.Count == 0) return "Hiện chưa có chương trình khuyến mãi công khai.";
        string Detail(BenefitCode b) => string.Join(" · ", new[]
        {
            b.MaxDiscount is { } max ? $"giảm tối đa {Money(max)}" : null,
            b.MinOrderAmount > 0 ? $"đơn từ {Money(b.MinOrderAmount)}" : null,
            $"đến {(b.ValidToUtc + SeedData.VnOffset):dd/MM/yyyy}",
        }.Where(x => x is not null));
        message.Blocks.Add(new("list", list.Select(b => new ChatCard(b.Name, "Mã " + b.Code, null, null, [Detail(b)])).ToList(), "Khuyến mãi đang áp dụng"));
        message.Brief = "Các khuyến mãi đang áp dụng (nhập mã ở bước xác nhận thanh toán):";
        return string.Join("\n", list.Select(b => $"{b.Name} · mã {b.Code} · {Detail(b)}"))
            + "\nNhập mã ở bước xác nhận thanh toán; hệ thống kiểm tra điều kiện khi áp dụng.";
    }

    private string CinemaPolicies(BookingChatMessage message, string? topic)
    {
        var gold = config?.GetValue("Membership:Gold", 5_000_000m) ?? 5_000_000m;
        var diamond = config?.GetValue("Membership:Diamond", 15_000_000m) ?? 15_000_000m;
        var pointDays = config?.GetValue("Membership:PointDays", 365) ?? 365;
        var manualHold = config?.GetValue("CustomerPortal:HoldMinutes", 5) ?? 5;
        var chatHold = config?.GetValue("BookingChat:HoldMinutes", 7) ?? 7;
        var waitHold = config?.GetValue("Membership:HoldMinutes", 5) ?? 5;
        var giftValues = config?.GetSection("Membership:GiftValues").Get<int[]>();
        if (giftValues is not { Length: > 0 }) giftValues = [100_000, 200_000, 500_000, 1_000_000];
        var giftsText = string.Join(", ", giftValues.Select(v => Money(v)));

        var key = ChatText.Normalize(topic ?? "").Replace(' ', '_');
        var cards = new List<ChatCard>();
        var sections = new List<string>();

        void AddRefund()
        {
            cards.Add(new("Chính sách hoàn vé online", "Hoàn toàn bộ đơn trước giờ chiếu tối thiểu 45 phút", null, null,
            [
                "Áp dụng cho đơn online đã thanh toán, còn ít nhất 45 phút trước giờ chiếu (giờ Việt Nam).",
                "Điều kiện: chưa nhận vé hoặc bắp nước tại quầy, chưa check-in, chưa chuyển vé và không có yêu cầu hoàn đang chờ.",
                "Cách hoàn: mở Vé của tôi → chọn đơn → bấm Hoàn vé → kiểm tra số tiền và xác nhận.",
                "Sau khi hoàn: ghế được trả lại, mã QR mất hiệu lực, hoàn số dư thẻ quà tặng (nếu dùng) và thu hồi điểm tích lũy. Đơn tại quầy xử lý trực tiếp tại rạp.",
            ], null, [ChatAction.Link("Mở Vé của tôi", "/khach/xem/ve"), ChatAction.Ask("Kiểm tra vé của mình", "Kiểm tra vé của tôi có hoàn được không?")]));
            sections.Add(
                "Hoàn vé online: cho phép hoàn toàn bộ đơn (gồm cả combo nếu có) khi còn ít nhất 45 phút trước giờ chiếu theo giờ Việt Nam, " +
                "chưa nhận vé/bắp nước, chưa check-in, chưa chuyển vé và chưa có yêu cầu hoàn đang chờ. " +
                "Thao tác: vào mục Vé của tôi → chọn đơn → bấm Hoàn vé và xác nhận (trợ lý không tự hoàn tiền thay khách). " +
                "Khi hoàn thành công: ghế được nhả, mã nhận vé vô hiệu, số dư thẻ quà tặng được hoàn lại, điểm tích lũy của đơn bị thu hồi và yêu cầu hóa đơn VAT (nếu có) chuyển sang chờ xử lý hoàn tiền. " +
                "Đơn mua tại quầy được xử lý theo quy trình nhân viên tại rạp.");
        }

        void AddTransfer()
        {
            cards.Add(new("Chuyển vé cho người khác", "Áp dụng 1 lần · còn hơn 45 phút trước giờ chiếu", null, null,
            [
                "Chỉ áp dụng cho đơn online đúng 1 vé, không kèm bắp nước, chưa in/nhận/check-in, chưa chuyển và chưa hoàn.",
                "Mở Thành viên → Chuyển vé (hoặc từ Chi tiết giao dịch trong Vé của tôi), nhập mã thành viên / SĐT / email người nhận và xác nhận.",
                "Người nhận mở mục Thành viên → Chuyển vé để bấm Nhận vé trước hạn.",
                "Sau khi nhận: mã QR cũ mất hiệu lực; người nhận xem mã QR mới trong Vé của tôi.",
            ], null, [ChatAction.Link("Mở Vé của tôi", "/khach/xem/ve")]));
            sections.Add(
                "Chuyển vé: áp dụng 1 lần cho đơn online gồm đúng 1 vé, không kèm bắp nước, chưa in/nhận vé, chưa check-in, còn hơn 45 phút trước giờ chiếu. " +
                "Người gửi thao tác ở mục Thành viên → Chuyển vé (hoặc nút Chuyển vé trong chi tiết đơn). Người nhận xác nhận trong ứng dụng; mã QR cũ mất hiệu lực và người nhận xem QR mới trong Vé của tôi.");
        }

        void AddMembership()
        {
            cards.Add(new("Hạng thành viên & Điểm thưởng", $"Điểm có hạn {pointDays} ngày", null, null,
            [
                $"Hạng theo chi tiêu 12 tháng: Bạc (×1), Vàng từ {Money(gold)} (×1,5), Kim cương từ {Money(diamond)} (×2).",
                "Đổi điểm lấy voucher dùng 1 lần (hạn 30 ngày): 50 điểm → 10.000 ₫ · 100 điểm → 25.000 ₫ · 200 điểm → 60.000 ₫.",
                "Mở mục Thành viên trên thanh đầu trang để xem chi tiêu, từng lô điểm sắp hết hạn và đổi quà.",
            ], null, null));
            sections.Add(
                $"Thành viên & điểm thưởng: xét hạng theo chi tiêu 12 tháng gồm Bạc (×1), Vàng từ {Money(gold)} (×1,5) và Kim cương từ {Money(diamond)} (×2). " +
                $"Điểm thưởng có hạn {pointDays} ngày. Đổi điểm lấy voucher dùng 1 lần trong 30 ngày tại mục Thành viên: 50 điểm lấy voucher 10.000 ₫, 100 điểm lấy 25.000 ₫, 200 điểm lấy 60.000 ₫.");
        }

        void AddGiftCard()
        {
            cards.Add(new("Thẻ quà tặng (Gift Card)", "Hạn sử dụng 12 tháng", null, null,
            [
                $"Các mệnh giá hỗ trợ: {giftsText}.",
                "Người gửi mua thẻ trong mục Thành viên → Thẻ quà tặng và gửi mã kích hoạt (chỉ hiện 1 lần) cho người nhận.",
                "Người nhận kích hoạt để nhận mã GC- và nhập tại bước thanh toán; phần tiền thiếu có thể trả thêm bằng QR hoặc thẻ.",
            ], null, null));
            sections.Add(
                $"Thẻ quà tặng: mệnh giá {giftsText}, hạn 12 tháng. Người gửi tạo thẻ tại mục Thành viên → Thẻ quà tặng rồi chuyển mã kích hoạt cho người nhận. " +
                "Người nhận kích hoạt để lấy mã GC- và nhập ở bước thanh toán; phần còn thiếu thanh toán thêm bằng QR hoặc thẻ.");
        }

        void AddWaitlist()
        {
            cards.Add(new("Danh sách chờ khi suất hết vé", $"Kiểm tra mỗi 30 giây · giữ ghế {waitHold} phút", null, null,
            [
                "Mở sơ đồ ghế ngay cả khi suất hết vé, chọn số ghế liền nhau cần chờ (từ 1 đến 6 ghế) rồi đăng ký.",
                $"Hệ thống kiểm tra tự động mỗi 30 giây theo thứ tự đăng ký trước (FIFO). Khi có chỗ, ghế được giữ {waitHold} phút và gửi thông báo.",
                "Vào Thành viên → Danh sách chờ và bấm Nhận ghế trước khi hết hạn giữ.",
            ], null, null));
            sections.Add(
                $"Danh sách chờ ghế: khi suất hết vé, thành viên có thể đăng ký chờ từ 1 đến 6 ghế liền nhau ngay trên sơ đồ ghế. " +
                $"Hệ thống quét mỗi 30 giây theo thứ tự đăng ký trước (FIFO); khi có ghế trống sẽ giữ {waitHold} phút và gửi thông báo để bạn vào Thành viên → Danh sách chờ bấm Nhận ghế.");
        }

        void AddInvoice()
        {
            cards.Add(new("Yêu cầu hóa đơn VAT", "Mục Thành viên → Hóa đơn", null, null,
            [
                "Áp dụng cho đơn đã thanh toán của tài khoản thành viên.",
                "Chọn Hóa đơn VAT từ chi tiết biên nhận hoặc trong mục Thành viên → Hóa đơn, điền thông tin cá nhân/doanh nghiệp, mã số thuế và email.",
                "Biên nhận trong ứng dụng không thay thế hóa đơn VAT; nếu đơn được hoàn tiền, yêu cầu hóa đơn sẽ chuyển sang Chờ xử lý hoàn tiền.",
            ], null, [ChatAction.Link("Mở Vé của tôi", "/khach/xem/ve")]));
            sections.Add(
                "Hóa đơn VAT: thành viên mở chi tiết đơn trong Vé của tôi rồi chọn Hóa đơn VAT (hoặc vào Thành viên → Hóa đơn) để gửi yêu cầu cá nhân/doanh nghiệp. " +
                "Biên nhận trong ứng dụng không thay thế hóa đơn VAT.");
        }

        void AddTicketTypes()
        {
            cards.Add(new("Loại vé, giữ ghế & nhận vé", $"Giữ ghế {manualHold} phút thủ công · {chatHold} phút qua trợ lý", null, null,
            [
                "Loại vé: Adult (người lớn), U22 (học sinh/sinh viên dưới 22 tuổi), Children (trẻ em), Couple & Couple U22 (ghế đôi hàng H, bán theo cặp 2 ghế).",
                "Vé U22 và trẻ em cần xuất trình giấy tờ hợp lệ khi nhận vé/vào phòng chiếu; suất có nhãn tuổi (T13/T16/T18) kiểm tra độ tuổi theo quy định.",
                $"Thời gian giữ ghế: {manualHold} phút khi chọn trên sơ đồ, {chatHold} phút khi trợ lý giữ giúp. Thanh toán qua QR, thẻ tín dụng hoặc thẻ quà tặng.",
                "Sau khi thanh toán, mở mã QR trong Vé của tôi để quét tại quầy hoặc máy quét nhận vé.",
            ], null, null));
            sections.Add(
                $"Loại vé & giữ ghế: gồm Adult, U22 (dưới 22 tuổi/HSSV, cần mang giấy tờ khi nhận vé), Children (trẻ em) và Couple / Couple U22 (ghế đôi theo cặp). " +
                $"Thời gian giữ ghế là {manualHold} phút khi chọn thủ công và {chatHold} phút khi đặt qua trợ lý. " +
                "Thanh toán hỗ trợ QR, thẻ tín dụng và thẻ quà tặng (mã GC-). Sau khi đặt, dùng mã QR trong Vé của tôi để nhận vé tại rạp.");
        }

        void AddSupport()
        {
            cards.Add(new("Hỗ trợ & báo đồ thất lạc", "Mục Thành viên → Hỗ trợ", null, null,
            [
                "Vào Thành viên → Hỗ trợ để gửi yêu cầu hỗ trợ hoặc báo đồ thất lạc (ghi rõ rạp, phòng, suất chiếu và mô tả vật phẩm).",
                "Bạn có thể theo dõi trạng thái xử lý và gửi tin nhắn bổ sung trực tiếp trên phiếu SUP.",
            ], null, null));
            sections.Add(
                "Hỗ trợ & báo mất đồ: đăng nhập thành viên rồi vào Thành viên → Hỗ trợ để tạo phiếu hỗ trợ hoặc báo đồ thất lạc (cung cấp rạp, phòng, suất chiếu và mô tả). " +
                "Bạn có thể theo dõi tiến độ và bổ sung thông tin ngay trên phiếu.");
        }

        switch (key)
        {
            case "refund" or "hoan_ve" or "huy_ve" or "hoan_tien": AddRefund(); break;
            case "transfer" or "chuyen_ve" or "tang_ve": AddTransfer(); break;
            case "membership" or "thanh_vien" or "diem" or "tich_diem" or "doi_diem": AddMembership(); break;
            case "gift_card" or "giftcard" or "the_qua_tang": AddGiftCard(); break;
            case "waitlist" or "cho_ghe" or "danh_sach_cho": AddWaitlist(); break;
            case "invoice" or "vat" or "hoa_don": AddInvoice(); break;
            case "ticket_types" or "payment" or "ve" or "giu_ghe" or "thanh_toan" or "u22": AddTicketTypes(); break;
            case "support" or "ho_tro" or "mat_do" or "that_lac": AddSupport(); break;
            default:
                AddRefund();
                AddTransfer();
                AddMembership();
                AddTicketTypes();
                break;
        }

        message.Blocks.Add(new("list", cards, cards.Count == 1 ? cards[0].Title : "Chính sách & dịch vụ CinemaHub"));
        message.Brief = cards.Count == 1 ? $"{cards[0].Title}:" : "Các chính sách chính của CinemaHub:";
        return string.Join("\n\n", sections);
    }

    private async Task<string> SearchBookingsAsync(BookingChatMessage message, string? bookingCode, Guid cart, int? memberId, CancellationToken ct)
    {
        var orderIds = await db.CustomerOrderIdsAsync(cart, memberId, ct);
        if (orderIds.Count == 0)
            return string.IsNullOrWhiteSpace(bookingCode)
                ? memberId is null ? "Chưa có vé nào trong phiên này. Thành viên đăng nhập để xem toàn bộ vé đã mua." : "Bạn chưa có vé nào."
                : "Không tìm thấy đơn đặt vé của bạn với mã này.";

        IQueryable<Order> query = db.Orders.AsNoTracking().Where(o => orderIds.Contains(o.Id));
        if (!string.IsNullOrWhiteSpace(bookingCode))
        {
            var code = bookingCode.Trim().ToUpperInvariant();
            query = query.Where(o => o.OrderCode == code
                || db.OnlineBookings.Any(b => b.OrderId == o.Id && b.BookingCode == code));
        }
        var orders = await query.OrderByDescending(o => o.CreatedAtUtc).ThenByDescending(o => o.Id).Take(5)
            .Include(o => o.Items).Include(o => o.Tickets).ThenInclude(t => t.Seats)
            .AsSplitQuery().ToListAsync(ct);
        if (orders.Count == 0)
            return string.IsNullOrWhiteSpace(bookingCode)
                ? memberId is null ? "Chưa có vé nào trong phiên này. Thành viên đăng nhập để xem toàn bộ vé đã mua." : "Bạn chưa có vé nào."
                : "Không tìm thấy đơn đặt vé của bạn với mã này.";

        var foundIds = orders.Select(o => o.Id).ToArray();
        var showIds = orders.SelectMany(o => o.Tickets).Select(t => t.ShowtimeId).Distinct().ToArray();
        var shows = showIds.Length == 0 ? [] : await db.Showtimes.AsNoTracking().Where(s => showIds.Contains(s.Id))
            .Select(s => new { s.Id, s.StartAt, s.Movie.Title }).ToDictionaryAsync(s => s.Id, ct);
        var seatIds = orders.SelectMany(o => o.Tickets).SelectMany(t => t.Seats).Select(s => s.SeatId).Distinct().ToArray();
        var seatNames = seatIds.Length == 0 ? [] : await db.Seats.AsNoTracking().Where(s => seatIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Row + s.Number, ct);
        var codes = await db.OnlineBookings.AsNoTracking().Where(b => foundIds.Contains(b.OrderId))
            .ToDictionaryAsync(b => b.OrderId, b => b.BookingCode, ct);
        var refundableIds = (await RefundService.RefundableOnline(db, DateTime.UtcNow)
            .Where(o => foundIds.Contains(o.Id)).Select(o => o.Id).ToListAsync(ct)).ToHashSet();

        static string StatusVi(string status) => status switch
        {
            OrderStatus.Paid => "Đã thanh toán",
            OrderStatus.Refunded => "Đã hoàn tiền",
            OrderStatus.PartiallyRefunded => "Đã hoàn một phần",
            _ => status,
        };

        var cards = new List<ChatCard>();
        var text = new List<string>();
        foreach (var order in orders)
        {
            var orderShows = order.Tickets.Select(t => t.ShowtimeId).Distinct().Where(shows.ContainsKey).Select(id => shows[id]).OrderBy(s => s.StartAt).ToList();
            var seats = order.Tickets.SelectMany(t => t.Seats).Select(s => seatNames.GetValueOrDefault(s.SeatId)).Where(x => x != null).Order().ToList();
            var code = codes.GetValueOrDefault(order.Id);
            var first = orderShows.FirstOrDefault();
            var canRefund = refundableIds.Contains(order.Id);
            var refundNote = canRefund && first is not null
                ? $"Có thể hoàn online trước {(first.StartAt + SeedData.VnOffset).AddMinutes(-45):HH:mm dd/MM/yyyy} tại mục Vé của tôi."
                : order.Status == OrderStatus.Refunded ? "Đơn đã được hoàn tiền."
                : order.Channel == "POS" ? "Đơn mua tại quầy (hoàn vé xử lý tại rạp)."
                : "Không còn đủ điều kiện hoàn online (cần còn ít nhất 45 phút trước giờ chiếu, chưa nhận vé/bắp nước và chưa check-in).";

            var lines = new List<string>();
            if (seats.Count > 0) lines.Add("Ghế: " + string.Join(", ", seats));
            lines.AddRange(order.Items.Where(i => i.Kind == OrderItemKind.Product).Select(i => $"{i.Quantity} × {i.Description}"));
            lines.Add(code is not null
                ? $"Mã nhận vé: {code} · {StatusVi(order.Status)}"
                : $"Mã đơn: {order.OrderCode} · {StatusVi(order.Status)}");
            lines.Add(refundNote);

            var cardActions = new List<ChatAction>();
            if (first is not null && code is not null)
                cardActions.Add(ChatAction.Link("Xem vé", $"/khach/gio/{first.Id}?handler=Booking&orderId={order.Id}"));
            cardActions.Add(ChatAction.Link("Mở Vé của tôi", "/khach/xem/ve"));

            cards.Add(new(first?.Title ?? "Đơn " + order.OrderCode, first is null ? null : Day(first.StartAt + SeedData.VnOffset), null, null, lines,
                Money(order.NetAmount), cardActions));
            text.AddRange(orderShows.Select(s => $"{s.Title} · {(s.StartAt + SeedData.VnOffset):dd/MM HH:mm}"));
            if (seats.Count > 0) text.Add("Ghế: " + string.Join(", ", seats));
            text.AddRange(order.Items.Where(i => i.Kind == OrderItemKind.Product).Select(i => $"{i.Quantity} × {i.Description}"));
            text.Add($"Đơn #{order.OrderCode} · {Money(order.NetAmount)} · {StatusVi(order.Status)} · {refundNote}");
        }
        message.Blocks.Add(new("list", cards, "Vé của bạn"));
        message.Brief = orders.Count == 1 ? "Đơn của bạn:" : "Các đơn gần đây của bạn:";
        return string.Join("\n", text);
    }

    // ===== Tìm kiếm thường khi AI gián đoạn =====

    private static readonly string[] PromoWords = ["khuyen mai", "uu dai", "ma giam", "voucher", "coupon", "giam gia"];
    private static readonly string[] ComboWords = ["combo", "bap", "nuoc", "do an"];
    private static readonly string[] PriceWords = ["gia ve", "bao nhieu tien", "gia bao nhieu", "bang gia"];
    private static readonly string[] RefundWords = ["hoan ve", "huy ve", "tra ve", "hoan tien", "hoan don", "huy don"];
    private static readonly string[] TransferWords = ["chuyen ve", "tang ve", "nhuong ve"];
    private static readonly string[] MemberWords = ["tich diem", "doi diem", "hang thanh vien", "diem thuong", "len hang"];
    private static readonly string[] GiftWords = ["the qua tang", "gift card", "ma gc"];
    private static readonly string[] WaitlistWords = ["danh sach cho", "cho ghe", "het ve"];
    private static readonly string[] InvoiceWords = ["hoa don", "vat", "xuat hoa don"];
    private static readonly string[] SupportWords = ["mat do", "that lac", "quen do", "ho tro", "khieu nai"];
    private static readonly string[] TicketPolicyWords = ["u22", "giu ghe", "quet qr", "nhan ve", "chinh sach"];

    /// <summary>
    /// Khi LLM không phản hồi: tìm theo từ khóa trên dữ liệu thật (tên phim gần đúng, khuyến mãi, combo, giá, phim sắp chiếu, chính sách hoàn vé & dịch vụ)
    /// để khách vẫn xem được lịch, chính sách và đặt vé bằng nút bấm.
    /// </summary>
    public async Task<BookingChatMessage> FallbackSearchAsync(string question, Guid cart, CancellationToken ct, int? memberId = null)
    {
        var text = " " + ChatFastRoute.NormalizeTime(question) + " ";
        bool Has(string[] words) => words.Any(w => text.Contains(" " + w + " ") || text.Contains(" " + w));
        BookingToolCall call;
        var movies = await LoadMoviesAsync(ct);
        var named = movies.Where(m => ChatText.Score(m.Title, question) >= 0.75).ToList();
        string? filters = null;
        if (Has(RefundWords)) call = new("get_cinema_policies", new(Topic: "refund"));
        else if (Has(TransferWords)) call = new("get_cinema_policies", new(Topic: "transfer"));
        else if (Has(MemberWords)) call = new("get_cinema_policies", new(Topic: "membership"));
        else if (Has(GiftWords)) call = new("get_cinema_policies", new(Topic: "gift_card"));
        else if (Has(WaitlistWords)) call = new("get_cinema_policies", new(Topic: "waitlist"));
        else if (Has(InvoiceWords)) call = new("get_cinema_policies", new(Topic: "invoice"));
        else if (Has(SupportWords)) call = new("get_cinema_policies", new(Topic: "support"));
        else if (Has(TicketPolicyWords)) call = new("get_cinema_policies", new(Topic: "ticket_types"));
        else if (named.Count > 0 || Has(["lich chieu", "con suat", "co phim gi", "tim suat"]))
        {
            BookingChatMessage Ask(string answer) => new() { Tool = "fallback_search", Answer = answer };
            var today = DateOnly.FromDateTime(DateTime.UtcNow + SeedData.VnOffset);
            var day = text.Contains(" ngay mot ") ? today.AddDays(2) : text.Contains(" mai ") ? today.AddDays(1) : today;
            var explicitDay = day != today || text.Contains(" hom nay ") || text.Contains(" toi nay ");
            if (Regex.IsMatch(text, @" (cuoi tuan|thu [2-7]|chu nhat|ngay \d+) ") || Regex.IsMatch(question, @"\d[/-]\d"))
                return Ask("Bạn muốn xem hôm nay hay ngày mai?");
            if (Regex.IsMatch(text, @" (truoc |den \d|tu \d+h\S* den |buoi sang |buoi chieu )"))
                return Ask("Bạn cho biết một mốc bắt đầu cụ thể, ví dụ sau 18h30 nhé.");
            var time = Regex.Match(text, @" (?:sau |tu |luc )?(?<hour>[01]?\d|2[0-3])h(?<minute>[0-5]\d)?(?<pm> toi)? ");
            var from = time.Success ? ChatFastRoute.ParseHour(time)
                : text.Contains(" toi nay ") || text.Contains(" toi mai ") ? "18:00" : null;
            var evening = text.Contains(" toi mai ") || text.Contains(" toi nay ");
            if (time.Success && (from == null || evening && string.CompareOrdinal(from, "18:00") < 0)
                || !time.Success && Regex.IsMatch(text, @" (sau (?!nguoi |ve |ghe )|luc |[0-9]+h)"))
                return Ask("Bạn muốn xem sau mấy giờ? Ví dụ sau 20h30.");
            var group = Regex.Match(text, @" (\d{1,4}|mot|hai|ba|bon|tu|nam|sau|bay|tam|chin|muoi) (ve|nguoi|ghe) ");
            string[] words = ["", "mot", "hai", "ba", "bon", "nam", "sau", "bay", "tam", "chin", "muoi"];
            var amount = group.Groups[1].Value;
            int? count = !group.Success ? null : int.TryParse(amount, out var n) ? n : Array.IndexOf(words, amount == "tu" ? "bon" : amount);
            string? cinema = null;
            var place = Regex.Match(text, @" (?:o |tai )?(?:rap |o |tai )(?<place>.+?)(?= (?:cho |sau |luc |toi |hom |ngay |mai |\d+ (?:ve|nguoi|ghe) |$))");
            if (place.Success)
            {
                var names = await db.Cinemas.Where(c => !c.IsDemo).Select(c => new { c.Name, c.Address }).ToListAsync(ct);
                var needle = " " + place.Groups["place"].Value + " ";
                var matches = names.Where(c => (" " + ChatText.Normalize(c.Name + " " + c.Address) + " ").Contains(needle))
                    .Select(c => c.Name).ToList();
                if (matches.Count != 1) return Ask("Bạn cho mình tên đầy đủ của rạp để lọc lịch chiếu nhé.");
                cinema = matches[0];
            }
            if (named.Count > 1) return Ask("Bạn muốn xem phim nào trong các phim này? " + string.Join(", ", named.Take(4).Select(m => m.Title)));
            call = new("search_movies_and_showtimes", new(Title: named.FirstOrDefault()?.Title,
                Date: day.ToString("yyyy-MM-dd"), DateTo: explicitDay ? null : today.AddDays(2).ToString("yyyy-MM-dd"),
                Cinema: cinema, Count: count, From: from, Until: text.Contains(" luc ") ? from : null));
            filters = string.Join(" · ", new[] { call.Args.Title, cinema, count == null ? null : $"{count} vé" }.Where(s => s != null));
        }
        else if (Has(PromoWords)) call = new("get_promotions", new());
        else if (Has(PriceWords)) call = new("get_ticket_prices", new());
        else if (Has(ComboWords)) call = new("recommend_concessions", new());
        else if (text.Contains(" sap chieu")) call = new("get_movie_info", new(Status: "upcoming"));
        else if (text.Contains(" rap ") || text.Contains(" dia chi")) call = new("get_cinemas", new());
        else if (text.Contains(" ve cua toi") || text.Contains(" don cua toi") || text.Contains(" ma dat ve")) call = new("search_my_bookings", new());
        else call = new("get_movie_info", new());
        var result = await ExecuteAsync(call, cart, DateTime.UtcNow.AddMinutes(15), ct, memberId);
        if (!string.IsNullOrEmpty(filters))
        {
            result.Answer = filters + "\n" + result.Answer;
            if (result.Brief != null) result.Brief = filters + "\n" + result.Brief;
        }
        result.Tool = "fallback_search";
        return result;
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

    // ===== Trạng thái phiên =====

    /// <summary>Trạng thái thật của phiên chat (ghế đang giữ, gu xem phim của thành viên) để đưa vào prompt cho LLM.</summary>
    public async Task<string?> DescribeSessionAsync(Guid cart, CancellationToken ct, int? memberId = null)
    {
        var holdText = await DescribeHoldsAsync(cart, ct);
        var taste = memberId is int id ? await DescribeTasteAsync(id, ct) : null;
        return taste is null ? holdText : holdText + " " + taste;
    }

    /// <summary>
    /// Phim thành viên đã xem gần đây (đơn Paid, vé hợp lệ) để trợ lý gợi ý đúng gu khi khách nhờ "gợi ý phim".
    /// Chỉ dùng dữ liệu của chính thành viên đang đăng nhập.
    /// </summary>
    public async Task<string?> DescribeTasteAsync(int memberId, CancellationToken ct)
    {
        var watched = await (from order in db.Orders
                             join ticket in db.Tickets on order.Id equals ticket.OrderId
                             join show in db.Showtimes on ticket.ShowtimeId equals show.Id
                             where order.MemberId == memberId && order.Status == OrderStatus.Paid && ticket.Status == TicketStatus.Valid
                                 && show.EndAt < DateTime.UtcNow
                             select new { show.Id, show.StartAt, show.Movie.Title, show.Movie.Genre }).Distinct()
            .AsNoTracking().OrderByDescending(x => x.StartAt).Take(30).ToListAsync(ct);
        var recent = watched.DistinctBy(x => x.Title).Take(5).ToList();
        if (recent.Count == 0) return null;
        var genres = watched.SelectMany(x => (x.Genre ?? "").Split([',', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .GroupBy(g => g, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(2).Select(g => g.Key).ToList();
        return "Thành viên này đã đặt vé cho các suất đã kết thúc: " + string.Join(", ", recent.Select(x => string.IsNullOrWhiteSpace(x.Genre) ? x.Title : $"{x.Title} ({x.Genre})"))
            + (genres.Count > 0 ? $"; hay đặt thể loại {string.Join(", ", genres)}." : ".");
    }

    private async Task<string> DescribeHoldsAsync(Guid cart, CancellationToken ct)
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

    /// <summary>
    /// Trạng thái đặt vé của hội thoại (mục 9): suy ra từ các lệnh công cụ đã chạy trong các tin nhắn gần đây
    /// và đối chiếu với dữ liệu thật (ghế đang giữ trong SeatHolds là nguồn đúng nhất).
    /// Đổi phim hoặc ngày → bỏ suất đã chọn; đổi suất → bỏ đơn nháp cũ; ghế hết hạn → bỏ đơn nháp.
    /// </summary>
    public async Task<ChatState> BuildStateAsync(Guid cart, IReadOnlyList<BookingChatMessage> history, CancellationToken ct)
    {
        int? movieId = null, showtimeId = null, tickets = null;
        string? date = null, ticketType = null;
        Guid? draftKey = null;
        List<MovieRow>? movies = null;
        foreach (var m in history)
        {
            foreach (var (tool, args) in ReadCalls(m.ToolCallsJson))
            {
                if (tool is "search_movies_and_showtimes" or "get_movie_info" && !string.IsNullOrWhiteSpace(args.Title))
                {
                    movies ??= await LoadMoviesAsync(ct);
                    var match = ChatText.Best(movies, args.Title, x => x.Title);
                    if (match.Count == 1 && match[0].Id != movieId) { movieId = match[0].Id; showtimeId = null; draftKey = null; }
                }
                if (tool == "search_movies_and_showtimes" && args.Date is { } d && d != date) { date = d; showtimeId = null; draftKey = null; }
                if (tool == "search_movies_and_showtimes" && args.Count is int c) tickets = c;
                if (tool is "get_seat_map_and_prices" or "get_ticket_prices" or "hold_seats_for_chat" or "create_online_booking_draft" or "recommend_concessions"
                    && args.ShowtimeId is int sid && sid != showtimeId) { showtimeId = sid; draftKey = null; }
                if (tool == "hold_seats_for_chat") { tickets = args.Count ?? tickets; ticketType = args.TicketType ?? ticketType; }
                if (tool == "cancel_hold") draftKey = null;
            }
            if (m.DraftKey is Guid key) draftKey = key;
        }
        var now = DateTime.UtcNow;
        var heldRows = await db.SeatHolds.AsNoTracking()
            .Where(h => h.CartId == cart && h.TerminalId == SeatHold.OnlineTerminalId && h.ExpiresAtUtc > now)
            .Join(db.Seats, h => h.SeatId, s => s.Id, (h, s) => new { h.ShowtimeId, h.ExpiresAtUtc, s.Row, s.Number }).ToListAsync(ct);
        string[] seats = [];
        DateTime? holdUntil = null;
        if (heldRows.Count > 0)
        {
            var group = heldRows.GroupBy(h => h.ShowtimeId).OrderByDescending(g => g.Max(x => x.ExpiresAtUtc)).First();
            if (group.Key != showtimeId) draftKey = null;
            showtimeId = group.Key;
            seats = group.OrderBy(x => x.Row).ThenBy(x => x.Number).Select(x => x.Row + x.Number).ToArray();
            holdUntil = group.Min(x => x.ExpiresAtUtc);
        }
        else draftKey = null;
        string? showLabel = null, movie = null, cinema = null, total = null;
        if (showtimeId is int id)
        {
            var show = await db.Showtimes.AsNoTracking().Where(s => s.Id == id && s.StartAt > now)
                .Select(s => new { s.MovieId, s.Movie.Title, s.StartAt, Room = s.Room.Name, Cinema = s.Room.Cinema.Name, s.CinemaId, s.Movie.AgeRating }).SingleOrDefaultAsync(ct);
            if (show is null) { showtimeId = null; seats = []; draftKey = null; }
            else
            {
                movieId = show.MovieId;
                movie = show.Title;
                cinema = show.Cinema;
                var local = show.StartAt + SeedData.VnOffset;
                date = local.ToString("yyyy-MM-dd");
                showLabel = $"#{id} · {Day(local)} · {show.Room}";
                if (seats.Length > 0)
                {
                    var map = await holds.GetSeatMapAsync(show.CinemaId, id, cart, online: true);
                    var prices = await pricing.GetPriceListAsync(show.CinemaId, id);
                    if (map is not null && prices is not null && Estimate(map.Seats.Where(s => s.Status == SeatStatus.HeldByMe), prices,
                            await OnlineTicketTypes.HeldTypesAsync(db, cart, id), show.AgeRating).Total is { } t)
                        total = Money(t);
                }
            }
        }
        if (movie is null && movieId is int mid)
            movie = (movies ?? await LoadMoviesAsync(ct)).FirstOrDefault(x => x.Id == mid)?.Title;
        var step = draftKey is not null ? "draft" : seats.Length > 0 ? "seats_held" : showtimeId is not null ? "showtime" : movie is not null ? "movie" : "browsing";
        return new(movieId, movie, date, showtimeId, showLabel, cinema, seats.Length > 0 ? seats.Length : tickets, ticketType,
            seats, holdUntil is { } u ? (u + SeedData.VnOffset).ToString("HH:mm:ss") : null, total, draftKey, step);
    }

    private static readonly JsonSerializerOptions CallJson = new(JsonSerializerDefaults.Web);

    internal static BookingArguments? LastSearch(IEnumerable<BookingChatMessage> history) =>
        history.SelectMany(m => ReadCalls(m.ToolCallsJson))
            .LastOrDefault(c => c.Tool == "search_movies_and_showtimes").Args;

    internal static BookingToolCall? NextSchedule(string? json)
    {
        var last = StoredCalls(json).LastOrDefault();
        if (last?.Next is { } page) return new("search_movies_and_showtimes", page);
        var tool = last?.Tool;
        var args = last?.Args ?? new();
        if (tool != "search_movies_and_showtimes" || args.Count is < 1 or > 10 ||
            !DateOnly.TryParseExact(args.DateTo, "yyyy-MM-dd", out var end) || end.Year > 9998) return null;
        var start = DateOnly.FromDateTime(DateTime.UtcNow + SeedData.VnOffset);
        if (args.Date != null && !DateOnly.TryParseExact(args.Date, "yyyy-MM-dd", out start)) return null;
        if (start.Year < 2000 || end.DayNumber - start.DayNumber <= MaxRangeDays) return null;
        return new(tool, args with { AfterUtc = null, AfterId = null, Date = start.AddDays(MaxRangeDays + 1).ToString("yyyy-MM-dd") });
    }

    private static IEnumerable<(string Tool, BookingArguments Args)> ReadCalls(string? json)
    {
        foreach (var c in StoredCalls(json))
            if (c.Tool is not null) yield return (c.Tool, c.Args ?? new());
    }

    private static List<StoredCall> StoredCalls(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<StoredCall>>(json, CallJson) ?? []; }
        catch (JsonException) { return []; }
    }

    private sealed record StoredCall(string? Tool, BookingArguments? Args, BookingArguments? Next);
}

/// <summary>Trạng thái đặt vé hiện tại của hội thoại (Backend tính; gửi cho LLM và hiển thị trên widget).</summary>
public sealed record ChatState(int? MovieId, string? Movie, string? Date, int? ShowtimeId, string? Showtime, string? Cinema,
    int? Tickets, string? TicketType, string[] HeldSeats, string? HoldUntil, string? EstimatedTotal, Guid? DraftKey, string Step)
{
    public ChatProgress? ToProgress() => Step == "browsing" ? null
        : new(Movie, Showtime, Tickets, HeldSeats.Length > 0 ? string.Join(", ", HeldSeats) : null, EstimatedTotal, Step);
}
