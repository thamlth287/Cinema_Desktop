using System.Text.Json;
using CinemaPOS.Api.Entities;

namespace CinemaPOS.Api.Services;

/// <summary>
/// Điều phối một lượt chat đặt vé (AI-01 → AI-04): LLM được gọi nối tiếp nhiều công cụ trong cùng một tin nhắn,
/// ví dụ "Đặt 2 vé Biệt Đội Ngân Hà 20h tối nay" → tìm suất → giữ ghế (kèm gợi ý combo).
/// - Chỉ công cụ chỉ đọc mới được nối tiếp; giữ ghế, lập đơn, hủy giữ, hỏi lại luôn kết thúc lượt.
/// - Câu trả lời cho khách ghép từ kết quả công cụ do Backend tạo, không lấy văn bản tự do của LLM (BR-15).
/// - Nếu LLM lỗi giữa chừng, khách vẫn nhận kết quả các bước đã chạy.
/// </summary>
/// <summary>Tiến độ một lượt chat để giao diện hiển thị dần (streaming). Kind: status hoặc step.</summary>
public sealed record BookingChatProgress(string Kind, string Tool, string Text);

public sealed class BookingChatAgent(BookingChatPlanner planner, BookingChatService booking, IConfiguration config,
    ILogger<BookingChatAgent>? log = null, ChatLlmBudget? budget = null)
{
    public const string BusyMessage = "Trợ lý đang nhận quá nhiều yêu cầu từ thiết bị này. Bạn thử lại sau ít phút hoặc đặt vé trực tiếp từ danh sách phim.";

    public static string StatusFor(string tool) => tool switch
    {
        "search_movies_and_showtimes" => "Đang tìm suất chiếu…",
        "get_movie_info" => "Đang tra thông tin phim…",
        "get_seat_map_and_prices" => "Đang xem sơ đồ ghế và giá vé…",
        "hold_seats_for_chat" => "Đang giữ ghế…",
        "recommend_concessions" => "Đang chọn combo phù hợp…",
        "create_online_booking_draft" => "Đang lập đơn nháp…",
        "search_my_bookings" => "Đang tra đơn của bạn…",
        "cancel_hold" => "Đang hủy giữ ghế…",
        _ => "Đang xử lý…",
    };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <returns>null khi AI không đưa ra được lệnh nào (giao diện báo trợ lý tạm thời chưa sẵn sàng).</returns>
    public async Task<BookingChatMessage?> RunAsync(Guid cart, IReadOnlyList<BookingChatMessage> history, string question,
        DateTime sessionExpiry, int? memberId, CancellationToken ct,
        string? clientKey = null, Func<BookingChatProgress, Task>? progress = null)
    {
        int llmCalls = 0;
        var state = await booking.DescribeSessionAsync(cart, ct);
        int maxSteps = Math.Clamp(config.GetValue("BookingChat:MaxSteps", 4), 1, 6);
        var steps = new List<BookingStep>();
        var replies = new List<BookingChatMessage>();
        bool heldThisTurn = false;
        for (int i = 0; i < maxSteps; i++)
        {
            BookingToolCall? call;
            if (budget is not null && clientKey is not null && !budget.TryAcquire(clientKey))
            {
                if (steps.Count > 0) break;   // hết ngân sách giữa chừng: trả kết quả các bước đã chạy
                return new BookingChatMessage { CartId = cart, CreatedAtUtc = DateTime.UtcNow, Tool = "busy",
                    Question = question, Answer = BusyMessage };
            }
            try
            {
                llmCalls++;
                call = await planner.PlanAsync(history, question, ct, state, steps);
            }
            catch (Exception ex) when (steps.Count > 0 && (ex is HttpRequestException or JsonException or InvalidOperationException
                || ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                log?.LogWarning("Chatbot dừng sau {Steps} bước vì LLM lỗi ({Type}).", steps.Count, ex.GetType().Name);
                break;
            }
            if (call is null) { if (steps.Count == 0) return null; break; }
            if (call.Name == "finish") break;
            // Sau khi giữ ghế trong lượt này, chỉ được lập đơn nháp (khách vẫn phải tự xác nhận thanh toán, BR-16)
            if (heldThisTurn && call.Name != "create_online_booking_draft") break;
            var key = call.Name + JsonSerializer.Serialize(call.Args, Json);
            if (steps.Any(s => s.Call.Name + JsonSerializer.Serialize(s.Call.Args, Json) == key)) break;   // chống lặp

            if (progress is not null) await progress(new("status", call.Name, StatusFor(call.Name)));
            var reply = await booking.ExecuteAsync(call, cart, sessionExpiry, ct, memberId);
            replies.Add(reply);
            steps.Add(new(call, reply.Answer));
            if (progress is not null) await progress(new("step", call.Name, reply.Answer));
            if (BookingChatPlanner.ReadOnlyTools.Contains(call.Name)) continue;
            // Khách đã nói luôn combo / muốn chốt đơn: cho phép thêm đúng một bước lập đơn nháp sau khi giữ ghế thành công
            if (call.Name == "hold_seats_for_chat" && !heldThisTurn && reply.Answer.Split('\n').Any(l => l.StartsWith(BookingChatService.HeldPrefix, StringComparison.Ordinal)))
            {
                heldThisTurn = true;
                state = await booking.DescribeSessionAsync(cart, ct);
                continue;
            }
            break;
        }

        if (replies.Count == 0)
            return new BookingChatMessage { CartId = cart, CreatedAtUtc = DateTime.UtcNow, Tool = "finish", Question = question,
                Answer = "Bạn muốn xem phim nào, ngày nào và mấy vé? Mình có thể tra lịch chiếu, giá vé hoặc giới thiệu phim.",
                LlmCalls = llmCalls };
        var last = replies[^1];
        return new BookingChatMessage
        {
            CartId = cart, CreatedAtUtc = DateTime.UtcNow, Question = question,
            Tool = string.Join(" → ", replies.Select(r => r.Tool)),
            Answer = string.Join("\n\n", replies.Select((r, i) => i < replies.Count - 1 ? DropTrailingQuestion(r.Answer) : r.Answer)),
            ShowtimeId = replies.LastOrDefault(r => r.ShowtimeId != null)?.ShowtimeId,
            DraftKey = last.DraftKey, DraftJson = last.DraftJson,
            ToolCallsJson = JsonSerializer.Serialize(steps.Select(s => new { tool = s.Call.Name, args = s.Call.Args }), Json),
            LlmCalls = llmCalls,
        };
    }

    // Bước giữa đã được bước sau trả lời: bỏ câu hỏi cuối (vd. "Bạn chọn suất nào…?") để khách không bị hỏi điều đã xong
    public static string DropTrailingQuestion(string answer)
    {
        var lines = answer.TrimEnd().Split('\n');
        return lines.Length > 1 && lines[^1].TrimEnd().EndsWith('?') ? string.Join('\n', lines[..^1]).TrimEnd() : answer;
    }
}
