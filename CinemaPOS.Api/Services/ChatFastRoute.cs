using System.Text.RegularExpressions;
using CinemaPOS.Api.Data;

namespace CinemaPOS.Api.Services;

/// <summary>
/// Đường tắt không cần LLM cho các câu hỏi do chính Backend tạo ra (nút gợi ý, nút trên thẻ, câu hỏi mở đầu).
/// Những câu này có cấu trúc cố định và mang sẵn mã suất/combo thật, nên ánh xạ thẳng sang công cụ:
/// trả lời trực tiếp từ DB. Khách cũng có thể gõ câu hỏi lịch chiếu ngắn, có hoặc không dấu.
/// Mọi tham số vẫn được BookingChatService kiểm tra lại như khi LLM gọi.
/// </summary>
public static partial class ChatFastRoute
{
    [GeneratedRegex(@"^(?:Giá vé suất|Xem giá và ghế trống suất|Chọn suất) #(?<id>\d{1,9})$", RegexOptions.IgnoreCase)]
    private static partial Regex SeatMap();
    [GeneratedRegex(@"^Gợi ý combo bắp nước cho suất #(?<id>\d{1,9})$", RegexOptions.IgnoreCase)]
    private static partial Regex Combos();
    [GeneratedRegex(@"^Lập đơn nháp suất #(?<id>\d{1,9}) chỉ có vé, không lấy combo$", RegexOptions.IgnoreCase)]
    private static partial Regex DraftOnlyTickets();
    [GeneratedRegex(@"^Lập đơn nháp suất #(?<id>\d{1,9}) kèm (?<qty>\d{1,2}) combo #(?<combo>\d{1,9})$", RegexOptions.IgnoreCase)]
    private static partial Regex DraftWithCombo();
    [GeneratedRegex(@"^Hủy ghế đang giữ(?: ở suất #(?<id>\d{1,9}))?$", RegexOptions.IgnoreCase)]
    private static partial Regex Cancel();
    [GeneratedRegex(@"^Tìm (?<n>\d{1,2}) ghế đẹp nhất ở giữa suất #(?<id>\d{1,9})$", RegexOptions.IgnoreCase)]
    private static partial Regex BestSeats();
    [GeneratedRegex(@"^Giữ (?<n>\d{1,2}) vé (?<type>Adult|Couple)(?<rest> cạnh nhau| ghế đôi)? suất #(?<id>\d{1,9})$", RegexOptions.IgnoreCase)]
    private static partial Regex Hold();
    [GeneratedRegex(@"^(?:Lịch chiếu phim (?<t1>.{1,120}) hôm nay|Phim (?<t2>.{1,120}) hôm nay còn suất nào\?)$", RegexOptions.IgnoreCase)]
    private static partial Regex Today();
    [GeneratedRegex(@"^Phim (?<t>.{1,120}) ngày mai còn suất nào\?$", RegexOptions.IgnoreCase)]
    private static partial Regex Tomorrow();
    [GeneratedRegex(@"^Phim (?<t>.{1,120}) tối nay sau 18h còn suất nào\?$", RegexOptions.IgnoreCase)]
    private static partial Regex Tonight();
    [GeneratedRegex(@"^Giữ lại ghế (?<seats>[A-Z]{1,2}\d{1,3}(?:, [A-Z]{1,2}\d{1,3}){0,9}) suất #(?<id>\d{1,9})$")]
    private static partial Regex HoldAgain();
    [GeneratedRegex(@"^Đổi sang suất khác của phim (?<t>.{1,120}) cùng ngày$", RegexOptions.IgnoreCase)]
    private static partial Regex OtherShow();
    [GeneratedRegex(@"^Đặt vé phim (?<t>.{1,120})$", RegexOptions.IgnoreCase)]
    private static partial Regex BookMovie();

    private static BookingToolCall Call(string name, BookingArguments args) => new(name, args);

    [GeneratedRegex(@"^(?:(?<day>hom nay|ngay mai|mai|toi nay|toi mai) )?(?:lich chieu|co phim (?:gi|nao)|con suat nao)(?: (?<end>hom nay|ngay mai|mai|toi nay|toi mai))?(?: sau (?<hour>[01]?[0-9]|2[0-3])h(?<minute>[0-5][0-9])?(?<pm> toi)?)?$")]
    private static partial Regex Schedule();

    internal static string NormalizeTime(string q) =>
        Regex.Replace(ChatText.Normalize(Regex.Replace(q, @"(?<=\d):(?=\d{2}\b)", "h")),
            @"(?<=\d) (gio|h)\b", "h");

    internal static string? ParseHour(Match m)
    {
        var hour = int.Parse(m.Groups["hour"].Value);
        if (m.Groups["pm"].Success)
        {
            if (hour is < 6 or > 11) return null;
            hour += 12;
        }
        return $"{hour:00}:" + (m.Groups["minute"].Success ? m.Groups["minute"].Value : "00");
    }

    public static BookingToolCall? Match(string question, ChatState state)
    {
        var q = Regex.Replace(question.Trim(), @"\s+", " ");
        if (q.Length is 0 or > 200) return null;
        var today = DateOnly.FromDateTime(DateTime.UtcNow + SeedData.VnOffset);
        switch (q)
        {
            case "Hôm nay có những phim nào đang chiếu?": return Call("get_movie_info", new(Status: "now"));
            case "Có phim nào sắp chiếu không?": return Call("get_movie_info", new(Status: "upcoming"));
            case "Đang có khuyến mãi gì không?": return Call("get_promotions", new());
            case "Giá vé bao nhiêu?":
                return state.ShowtimeId is int sid ? Call("get_ticket_prices", new(ShowtimeId: sid)) : Call("get_ticket_prices", new());
            case "Ngày mai còn suất nào?": return Call("search_movies_and_showtimes", new(Date: today.AddDays(1).ToString("yyyy-MM-dd")));
            case "Tối nay sau 18h còn suất nào?": return Call("search_movies_and_showtimes", new(Date: today.ToString("yyyy-MM-dd"), From: "18:00"));
            case "Chính sách hoàn vé như thế nào?":
            case "Hướng dẫn hoàn vé":
                return Call("get_cinema_policies", new(Topic: "refund"));
            case "Chính sách chuyển vé như thế nào?":
                return Call("get_cinema_policies", new(Topic: "transfer"));
            case "Chính sách thành viên và đổi điểm?":
                return Call("get_cinema_policies", new(Topic: "membership"));
            case "Kiểm tra vé của tôi có hoàn được không?":
                return Call("search_my_bookings", new());
        }
        Match m;
        if (state.Step == "browsing" && (m = Schedule().Match(NormalizeTime(q))).Success
            && m.Groups["day"].Success != m.Groups["end"].Success)
        {
            var when = m.Groups["day"].Success ? m.Groups["day"].Value : m.Groups["end"].Value;
            var date = when.EndsWith("mai", StringComparison.Ordinal) ? today.AddDays(1) : today;
            var evening = when.StartsWith("toi ", StringComparison.Ordinal);
            string? from = evening ? "18:00" : null;
            if (m.Groups["hour"].Success)
            {
                from = ParseHour(m);
                if (from == null || evening && string.CompareOrdinal(from, "18:00") < 0) return null;
            }
            return Call("search_movies_and_showtimes", new(Date: date.ToString("yyyy-MM-dd"), From: from));
        }
        if ((m = SeatMap().Match(q)).Success) return Call("get_seat_map_and_prices", new(ShowtimeId: Id(m)));
        if ((m = Combos().Match(q)).Success) return Call("recommend_concessions", new(ShowtimeId: Id(m)));
        if ((m = DraftOnlyTickets().Match(q)).Success) return Call("create_online_booking_draft", new(ShowtimeId: Id(m), Combos: []));
        if ((m = DraftWithCombo().Match(q)).Success)
            return Call("create_online_booking_draft", new(ShowtimeId: Id(m),
                Combos: [new ChatCombo(int.Parse(m.Groups["combo"].Value), Math.Clamp(int.Parse(m.Groups["qty"].Value), 1, 20))]));
        if ((m = Cancel().Match(q)).Success) return Call("cancel_hold", new(ShowtimeId: m.Groups["id"].Success ? Id(m) : null));
        if ((m = BestSeats().Match(q)).Success)
        {
            int id = Id(m);
            var type = state.ShowtimeId == id && state.TicketType is { Length: > 0 } t ? t : "ADULT";
            return Call("hold_seats_for_chat", new(ShowtimeId: id, Count: Count(m), TicketType: type, Position: "center"));
        }
        if ((m = HoldAgain().Match(q)).Success)
        {
            // Giữ lại đúng các ghế cũ (hết hạn giữ) với loại vé khách đã chọn trong hội thoại
            var seats = m.Groups["seats"].Value.Split(", ");
            var type = state.TicketType is { Length: > 0 } t ? t.ToUpperInvariant() : "ADULT";
            int count = type.StartsWith("COUPLE") ? Math.Max(1, seats.Length / 2) : seats.Length;
            return Call("hold_seats_for_chat", new(ShowtimeId: Id(m), Count: count, TicketType: type, Seats: seats));
        }
        if ((m = Hold().Match(q)).Success)
            return Call("hold_seats_for_chat", new(ShowtimeId: Id(m), Count: Count(m), TicketType: m.Groups["type"].Value.ToUpperInvariant(), Position: "center"));
        if ((m = Today().Match(q)).Success)
            return Call("search_movies_and_showtimes", new(Title: (m.Groups["t1"].Success ? m.Groups["t1"] : m.Groups["t2"]).Value, Date: today.ToString("yyyy-MM-dd")));
        if ((m = Tomorrow().Match(q)).Success)
            return Call("search_movies_and_showtimes", new(Title: m.Groups["t"].Value, Date: today.AddDays(1).ToString("yyyy-MM-dd")));
        if ((m = Tonight().Match(q)).Success)
            return Call("search_movies_and_showtimes", new(Title: m.Groups["t"].Value, Date: today.ToString("yyyy-MM-dd"), From: "18:00"));
        if ((m = OtherShow().Match(q)).Success && DateOnly.TryParseExact(state.Date, "yyyy-MM-dd", out var day))
            return Call("search_movies_and_showtimes", new(Title: m.Groups["t"].Value, Date: day.ToString("yyyy-MM-dd")));
        if ((m = BookMovie().Match(q)).Success) return Call("search_movies_and_showtimes", new(Title: m.Groups["t"].Value));
        return null;
    }

    private static int Id(Match m) => int.Parse(m.Groups["id"].Value);
    private static int Count(Match m) => Math.Clamp(int.Parse(m.Groups["n"].Value), 1, 10);
}
