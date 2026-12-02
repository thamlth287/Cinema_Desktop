using System.Net.Http.Json;
using System.Text.Json;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;

namespace CinemaPOS.Api.Services;

public sealed record BookingToolCall(string Name, BookingArguments Args);
public sealed record BookingArguments(string? Title = null, string? Genre = null, string? AgeRating = null,
    string? Date = null, string? From = null, string? Until = null, int? ShowtimeId = null, int? Count = null,
    string? TicketType = null, string[]? Rows = null, string[]? Seats = null, string? Preference = null,
    ChatCombo[]? Combos = null, string? BookingCode = null);
public sealed record ChatCombo(int ProductId, int Quantity);

public sealed class BookingChatPlanner(HttpClient http, IConfiguration config)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly object Str = new { type = "STRING" };
    private static readonly object Num = new { type = "INTEGER" };
    private static readonly object Strings = new { type = "ARRAY", items = Str };
    private static object Tool(string name, string description, object properties, params string[] required) =>
        new { name, description, parameters = new { type = "OBJECT", properties, required } };

    private static readonly object[] Tools =
    [
        Tool("search_movies_and_showtimes", "Tìm suất theo ngày giờ Việt Nam, tên phim, thể loại, nhãn tuổi và số ghế trống cần thiết.",
            new { title = Str, genre = Str, ageRating = Str, date = Str, from = Str, until = Str, count = Num }),
        Tool("get_seat_map_and_prices", "Tra ghế và giá thật của một suất.", new { showtimeId = Num }, "showtimeId"),
        Tool("hold_seats_for_chat", "Chỉ giữ khi khách yêu cầu đặt. count là số vé; COUPLE là số cặp. rows là hàng ưu tiên, seats là nhãn ghế chính xác nếu khách chỉ định.",
            new { showtimeId = Num, count = Num, ticketType = Str, rows = Strings, seats = Strings }, "showtimeId", "count", "ticketType"),
        Tool("recommend_concessions", "Gợi ý combo theo suất, số khách và sở thích bắp/nước.",
            new { showtimeId = Num, count = Num, preference = Str }, "showtimeId"),
        Tool("create_online_booking_draft", "Lập đơn nháp từ ghế đang giữ và các combo khách chọn. Dùng ID combo từ hội thoại.",
            new { showtimeId = Num, combos = new { type = "ARRAY", items = new { type = "OBJECT",
                properties = new { productId = Num, quantity = Num }, required = new[] { "productId", "quantity" } } } }, "showtimeId"),
        Tool("search_my_bookings", "Tra don hang da dat theo ma don hoac so dien thoai.", new { bookingCode = Str }),
        Tool("cancel_hold", "Huy ghe dang giu tren phien nay truoc khi het han.", new { showtimeId = Num }),
        new { name = "clarify", description = "Yêu cầu khách làm rõ nếu chưa xác định được suất, số lượng hoặc lựa chọn." },
    ];

    public async Task<BookingToolCall?> PlanAsync(IReadOnlyList<BookingChatMessage> history, string question, CancellationToken ct)
    {
        var key = config["BookingChat:ApiKey"] ?? config["GEMINI_API_KEY"];
        if (string.IsNullOrWhiteSpace(key)) return null;
        var model = config["BookingChat:Model"] ?? "gemini-3.5-flash-lite";
        var today = (DateTime.UtcNow + SeedData.VnOffset).ToString("yyyy-MM-dd");
        var instruction = $"Hôm nay tại Việt Nam là {today}. Chọn đúng một công cụ cho yêu cầu mới nhất. " +
            "Không tự tạo ID, giá, giờ, nhãn tuổi hay trạng thái ghế. Chỉ dùng ID khách nêu hoặc kết quả tra cứu. " +
            "Nếu khách nêu tên phim mà chưa biết mã suất, tìm suất trước. Nếu có nhiều lựa chọn chưa chốt, hỏi lại. " +
            "Chỉ giữ khi khách muốn đặt, không giữ khi chỉ hỏi còn chỗ. Dùng ADULT, COUPLE, U22, CHILD hoặc COUPLE_U22 đúng yêu cầu. " +
            "Ngày yyyy-MM-dd, giờ HH:mm. Không dịch tựa phim. Dùng P nếu khách hỏi phim mọi lứa tuổi. " +
            "Khách phải tự xác nhận thanh toán trên giao diện. Không có công cụ thanh toán.";
        var contents = new List<object>();
        foreach (var m in history)
        {
            contents.Add(new { role = "user", parts = new[] { new { text = m.Question } } });
            contents.Add(new { role = "model", parts = new[] { new { text = m.Answer } } });
        }
        contents.Add(new { role = "user", parts = new[] { new { text = question } } });
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent");
        request.Headers.Add("x-goog-api-key", key);
        request.Content = JsonContent.Create(new
        {
            systemInstruction = new { parts = new[] { new { text = instruction } } }, contents,
            tools = new[] { new { functionDeclarations = Tools } },
            toolConfig = new { functionCallingConfig = new { mode = "ANY" } }
        });
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (!json.RootElement.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0
            || !candidates[0].TryGetProperty("content", out var content) || !content.TryGetProperty("parts", out var parts))
            return null;
        var calls = parts.EnumerateArray().Where(p => p.TryGetProperty("functionCall", out _)).ToList();
        if (calls.Count != 1) return null;
        var call = calls[0].GetProperty("functionCall");
        if (!call.TryGetProperty("name", out var name) || name.GetString() is not { } tool) return null;
        var args = call.TryGetProperty("args", out var argsJson) ? argsJson.Deserialize<BookingArguments>(Json) : new();
        return args is null ? null : new(tool, args);
    }
}


