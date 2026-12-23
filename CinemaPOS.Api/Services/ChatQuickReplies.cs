using System.Text.RegularExpressions;
using CinemaPOS.Api.Entities;

namespace CinemaPOS.Api.Services;

/// <summary>Một nút chọn nhanh dưới câu trả lời của trợ lý: bấm là gửi Question như khách tự gõ.</summary>
public sealed record QuickReply(string Label, string Question);

/// <summary>
/// Spec 9.3 bước 03: trả về các suất kèm nút chọn nhanh. Nút được dựng từ dữ liệu Backend đã trả
/// (mã suất, mã combo có trong câu trả lời), không do LLM tạo, nên không thể trỏ tới suất hay combo không tồn tại.
/// </summary>
public static partial class ChatQuickReplies
{
    /// <summary>Câu hỏi thường gặp khi mở trợ lý lần đầu.</summary>
    public static readonly IReadOnlyList<QuickReply> Starters =
    [
        new("Hôm nay có phim gì?", "Hôm nay có những phim nào đang chiếu?"),
        new("Gợi ý phim cho mình", "Gợi ý cho mình một phim hay để xem"),
        new("Phim sắp chiếu", "Có phim nào sắp chiếu không?"),
        new("Mình muốn đặt vé", "Mình muốn đặt vé xem phim"),
        new("Giá vé bao nhiêu?", "Giá vé bao nhiêu?"),
        new("Có khuyến mãi không?", "Đang có khuyến mãi gì không?"),
    ];

    /// <summary>
    /// Nút gợi ý theo ngữ cảnh (mục 7): dựa trên trạng thái đặt vé do Backend tính và các thẻ vừa hiển thị.
    /// Mỗi nút gửi một câu hỏi cụ thể (kèm mã suất/combo thật) hoặc mở trang nội bộ.
    /// </summary>
    public static List<ChatAction> Build(ChatState state, IReadOnlyList<string> tools, IReadOnlyList<ChatBlock> blocks)
    {
        var actions = new List<ChatAction>();
        var sid = state.ShowtimeId;
        bool combosShown = blocks.Any(b => b.Cards.Any(c => c.Actions?.Any(a => a.Value.Contains("combo #")) == true));
        switch (state.Step)
        {
            case "draft" when sid is int s:
                actions.Add(ChatAction.Ask("Đổi combo", $"Đổi combo cho đơn suất #{s}"));
                actions.Add(ChatAction.Ask("Hủy giữ ghế", "Hủy ghế đang giữ"));
                return actions;
            case "seats_held" when sid is int s:
                actions.Add(ChatAction.Ask("Chỉ lấy vé", $"Lập đơn nháp suất #{s} chỉ có vé, không lấy combo"));
                if (!combosShown) actions.Add(ChatAction.Ask("Thêm bắp nước", $"Gợi ý combo bắp nước cho suất #{s}"));
                actions.Add(ChatAction.Ask("Đổi giờ chiếu", $"Đổi sang suất khác của phim {state.Movie} cùng ngày"));
                actions.Add(ChatAction.Ask("Hủy giữ ghế", "Hủy ghế đang giữ"));
                return actions;
            case "showtime" when sid is int s:
                actions.Add(ChatAction.Ask("Tìm ghế đẹp nhất", $"Tìm {state.Tickets ?? 2} ghế đẹp nhất ở giữa suất #{s}"));
                if (!tools.Contains("get_seat_map_and_prices") && !tools.Contains("get_ticket_prices"))
                    actions.Add(ChatAction.Ask("Xem giá vé", $"Giá vé suất #{s}"));
                actions.Add(ChatAction.Ask("Đổi giờ chiếu", $"Đổi sang suất khác của phim {state.Movie} cùng ngày"));
                actions.Add(ChatAction.Ask("Thêm bắp nước", $"Gợi ý combo bắp nước cho suất #{s}"));
                return actions;
        }
        var showtimes = blocks.FirstOrDefault(b => b.Type == "showtimes");
        if (showtimes is not null)
        {
            var title = showtimes.Cards.Select(c => c.Title).Distinct().Count() == 1 ? showtimes.Cards[0].Title : state.Movie;
            actions.Add(ChatAction.Ask("Xem ngày mai", title is null ? "Ngày mai còn suất nào?" : $"Phim {title} ngày mai còn suất nào?"));
            actions.Add(ChatAction.Ask("Suất buổi tối", title is null ? "Tối nay sau 18h còn suất nào?" : $"Phim {title} tối nay sau 18h còn suất nào?"));
            actions.Add(ChatAction.Ask("Xem phim khác", "Gợi ý phim khác cho mình"));
            return actions;
        }
        var movies = blocks.FirstOrDefault(b => b.Type == "movies");
        if (movies is { Cards.Count: > 0 })
        {
            var first = movies.Cards[0];
            if (first.Actions?.FirstOrDefault(a => a.Label == "Trailer") is { } trailer) actions.Add(trailer with { Label = "Xem trailer" });
            if (first.Actions?.Any(a => a.Label == "Đặt vé") == true)
            {
                actions.Add(ChatAction.Ask("Xem lịch chiếu", $"Lịch chiếu phim {first.Title} hôm nay"));
                actions.Add(ChatAction.Ask("Đặt phim này", $"Đặt vé phim {first.Title}"));
            }
            actions.Add(ChatAction.Ask("Gợi ý phim khác", "Gợi ý phim khác ngoài " + string.Join(", ", movies.Cards.Take(3).Select(c => c.Title))));
            return actions;
        }
        if (tools.Contains("get_cinema_policies") || tools.Contains("search_my_bookings"))
        {
            actions.Add(ChatAction.Link("Mở Vé của tôi", "/khach/xem/ve"));
            if (!tools.Contains("search_my_bookings"))
                actions.Add(ChatAction.Ask("Kiểm tra vé của tôi", "Kiểm tra vé của tôi có hoàn được không?"));
            if (!tools.Contains("get_cinema_policies"))
                actions.Add(ChatAction.Ask("Chính sách hoàn vé", "Chính sách hoàn vé như thế nào?"));
            actions.Add(ChatAction.Ask("Chính sách chuyển vé", "Chính sách chuyển vé như thế nào?"));
            actions.Add(ChatAction.Ask("Hạng thành viên & điểm", "Chính sách thành viên và đổi điểm?"));
            return actions;
        }
        actions.AddRange(Starters.Take(4).Select(q => ChatAction.Ask(q.Label, q.Question)));
        return actions;
    }

    [GeneratedRegex(@"^#(?<id>\d+) · (?<title>.+?) \([^)]*\) · (?<time>\d{2}:\d{2} \d{2}/\d{2})", RegexOptions.Multiline)]
    private static partial Regex ShowtimeLine();
    [GeneratedRegex(@"^Combo #(?<id>\d+) · (?<name>[^·\n]+?) ·", RegexOptions.Multiline)]
    private static partial Regex ComboLine();
    [GeneratedRegex(@"^(?<title>[^#·\n][^·\n]*?) · [^\n]*· \d+ phút", RegexOptions.Multiline)]
    private static partial Regex MovieLine();

    public static IReadOnlyList<QuickReply> For(BookingChatMessage m)
    {
        // Tin nhắn mới có sẵn nút do Backend dựng (UiJson); tin nhắn cũ dựng lại từ văn bản dữ liệu
        if (ChatUi.Read(m.UiJson) is { } ui)
            return ui.Actions.Concat(ui.Blocks.SelectMany(b => b.Cards).SelectMany(c => c.Actions ?? []))
                .Where(a => a.Kind == "ask").Select(a => new QuickReply(a.Label, a.Value)).DistinctBy(q => q.Question).Take(6).ToList();
        if (m.DraftKey.HasValue || string.IsNullOrEmpty(m.Answer)) return [];
        var replies = new List<QuickReply>();
        var answer = m.Answer;
        bool held = answer.Split('\n').Any(l => l.StartsWith(BookingChatService.HeldPrefix, StringComparison.Ordinal));
        if (held && m.ShowtimeId is int heldShow)
        {
            foreach (Match c in ComboLine().Matches(answer).Take(2))
                replies.Add(new($"Thêm {c.Groups["name"].Value.Trim()}", $"Lập đơn nháp suất #{heldShow} kèm 1 combo #{c.Groups["id"].Value}"));
            replies.Add(new("Chỉ lấy vé", $"Lập đơn nháp suất #{heldShow} chỉ có vé, không lấy combo"));
            replies.Add(new("Hủy giữ ghế", $"Hủy ghế đang giữ ở suất #{heldShow}"));
            return replies;
        }
        if (m.ShowtimeId is int show && answer.Contains("\nGhế trống:", StringComparison.Ordinal))
        {
            replies.Add(new("Giữ 1 vé", $"Giữ 1 vé Adult suất #{show}"));
            replies.Add(new("Giữ 2 vé cạnh nhau", $"Giữ 2 vé Adult cạnh nhau suất #{show}"));
            if (answer.Contains("Couple", StringComparison.OrdinalIgnoreCase))
                replies.Add(new("Giữ 1 cặp ghế đôi", $"Giữ 1 vé Couple ghế đôi suất #{show}"));
        }
        foreach (Match s in ShowtimeLine().Matches(answer).Take(4))
            replies.Add(new($"{s.Groups["time"].Value} · {Short(s.Groups["title"].Value)}", $"Xem giá và ghế trống suất #{s.Groups["id"].Value}"));
        if (replies.Count == 0)
            foreach (var title in MovieLine().Matches(answer).Select(x => x.Groups["title"].Value.Trim()).Distinct().Take(3))
                replies.Add(new($"Lịch chiếu {Short(title)}", $"Phim {title} hôm nay còn suất nào?"));
        return replies.DistinctBy(r => r.Question).Take(6).ToList();
    }

    private static string Short(string title) => title.Length <= 28 ? title : title[..27].TrimEnd() + "…";
}
