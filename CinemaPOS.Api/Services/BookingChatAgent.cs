using System.Text.Json;
using CinemaPOS.Api.Entities;

namespace CinemaPOS.Api.Services;

/// <summary>Tiến độ một lượt chat để giao diện hiển thị dần (streaming). Kind: status hoặc step.</summary>
/// Kind "cards": thẻ dữ liệu (phim, suất…) đã có sau bước tra cứu, gửi trước để khách xem trong lúc trợ lý soạn lời tư vấn.
public sealed record BookingChatProgress(string Kind, string Tool, string Text, List<ChatBlock>? Blocks = null);

/// <summary>
/// AI Orchestrator của trợ lý đặt vé (AI-01 → AI-04):
/// 1. Backend tính trạng thái đặt vé của hội thoại (phim, ngày, suất, số vé, ghế đang giữ, đơn nháp).
/// 2. LLM (planner) hiểu tin nhắn và gọi nối tiếp các công cụ; Backend kiểm tra tham số và thực hiện bằng dịch vụ nghiệp vụ sẵn có.
///    Chỉ công cụ chỉ đọc mới được nối tiếp; giữ ghế, lập đơn, hủy giữ, hỏi lại luôn kết thúc lượt.
/// 3. LLM (composer) viết lời trả lời tự nhiên; mọi con số phải có trong kết quả công cụ (BR-15), nếu không dùng câu dẫn dựng sẵn.
/// 4. Thẻ (phim, suất, tóm tắt đơn) và nút gợi ý do Backend dựng từ dữ liệu thật, không lấy từ văn bản LLM.
/// Nếu LLM gián đoạn ngay từ đầu, trợ lý chuyển sang tìm kiếm thường trên dữ liệu thật.
/// </summary>
public sealed class BookingChatAgent(BookingChatPlanner planner, BookingChatService booking, IConfiguration config,
    ILogger<BookingChatAgent>? log = null, ChatLlmBudget? budget = null, BookingChatComposer? composer = null)
{
    public const string BusyMessage = "Trợ lý đang nhận quá nhiều yêu cầu từ thiết bị này. Bạn thử lại sau ít phút hoặc đặt vé trực tiếp từ danh sách phim.";
    public const string FallbackNotice = "Trợ lý đặt vé đang tạm gián đoạn. Bạn có thể xem lịch chiếu và đặt vé từ kết quả tìm kiếm bên dưới.";

    public static string StatusFor(string tool) => tool switch
    {
        "search_movies_and_showtimes" => "Đang tìm suất chiếu…",
        "get_movie_info" => "Đang tra thông tin phim…",
        "get_seat_map_and_prices" => "Đang xem sơ đồ ghế và giá vé…",
        "get_ticket_prices" => "Đang tra giá vé…",
        "hold_seats_for_chat" => "Đang chọn và giữ ghế…",
        "recommend_concessions" => "Đang chọn combo phù hợp…",
        "create_online_booking_draft" => "Đang lập đơn nháp…",
        "search_my_bookings" => "Đang tra đơn của bạn…",
        "get_cinema_policies" => "Đang tra chính sách và hướng dẫn…",
        "get_promotions" => "Đang xem khuyến mãi…",
        "get_cinemas" => "Đang tra thông tin rạp…",
        "cancel_hold" => "Đang hủy giữ ghế…",
        "compose" => "Đang soạn câu trả lời…",
        _ => "Đang xử lý…",
    };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public async Task<BookingChatMessage?> RunAsync(Guid cart, IReadOnlyList<BookingChatMessage> history, string question,
        DateTime sessionExpiry, int? memberId, CancellationToken ct,
        string? clientKey = null, Func<BookingChatProgress, Task>? progress = null)
    {
        int llmCalls = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var timings = new List<string>();   // đo từng chặng để biết lượt chat chậm ở đâu (ghi log)
        long mark = 0;
        void Lap(string name) { timings.Add($"{name} {clock.ElapsedMilliseconds - mark} ms"); mark = clock.ElapsedMilliseconds; }
        var chatState = await booking.BuildStateAsync(cart, history, ct);
        var taste = memberId is int id ? await booking.DescribeTasteAsync(id, ct) : null;
        string StateText(ChatState s) => LlmGateway.ToPromptJson(s with { DraftKey = null })
            + (s.HeldSeats.Length == 0 ? " Khách chưa giữ ghế nào." : "") + (taste is null ? "" : " " + taste);
        var state = StateText(chatState);
        Lap("trạng thái");
        int maxSteps = Math.Clamp(config.GetValue("BookingChat:MaxSteps", 5), 1, 6);
        var planTimeout = TimeSpan.FromSeconds(Math.Clamp(config.GetValue("BookingChat:PlanSeconds", 10), 2, 30));
        var steps = new List<BookingStep>();
        var replies = new List<BookingChatMessage>();
        bool heldThisTurn = false, finished = false, stop = false;
        string? finishReply = null;
        // Câu hỏi từ nút của hệ thống (mẫu cố định, mã thật): chạy thẳng công cụ, không chờ LLM
        bool fast = false;
        const string nextSchedule = "Xem tiếp lịch chiếu với cùng bộ lọc";
        var direct = question == nextSchedule ? BookingChatService.NextSchedule(history.LastOrDefault()?.ToolCallsJson)
            : ChatFastRoute.Match(question, chatState);
        if (direct != null)
        {
            if (progress is not null) await progress(new("status", direct.Name, StatusFor(direct.Name)));
            var reply = await booking.ExecuteAsync(direct, cart, sessionExpiry, ct, memberId, history);
            replies.Add(reply);
            steps.Add(new(direct, reply.Answer));
            fast = stop = true;
            Lap("nút nhanh " + direct.Name);
        }
        for (int i = 0; i < maxSteps && !stop; i++)
        {
            BookingPlan? plan;
            if (budget is not null && clientKey is not null && !budget.TryAcquire(clientKey))
            {
                if (steps.Count > 0) break;   // hết ngân sách giữa chừng: trả kết quả các bước đã chạy
                return new BookingChatMessage { CartId = cart, CreatedAtUtc = DateTime.UtcNow, Tool = "busy",
                    Question = question, Answer = BusyMessage, UiJson = new ChatUi(BusyMessage, [], []).Serialize() };
            }
            try
            {
                llmCalls++;
                // Mỗi lần gọi LLM có hạn giờ riêng: model chậm thì dừng sớm thay vì để khách chờ tới hết timeout HTTP
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(planTimeout);
                plan = await planner.PlanStepAsync(history, question, timeout.Token, state, steps);
                Lap("LLM chọn công cụ");
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException
                || ex is OperationCanceledException && !ct.IsCancellationRequested)
            {
                log?.LogWarning("Chatbot dừng sau {Steps} bước vì LLM lỗi ({Type}).", steps.Count, ex.GetType().Name);
                if (steps.Count > 0) break;
                return await FallbackAsync(cart, question, memberId, llmCalls, progress, ct);
            }
            if (plan is null)
            {
                if (steps.Count == 0) return await FallbackAsync(cart, question, memberId, llmCalls, progress, ct);
                break;
            }
            // Model có thể gọi song song nhiều công cụ chỉ đọc trong một phản hồi: chạy hết trong cùng bước (đỡ một vòng gọi LLM)
            int executed = 0, groupStart = steps.Count;
            foreach (var call in plan.Calls)
            {
                if (call.Name == "finish") { finished = true; finishReply = call.Args.Reply; stop = true; break; }
                // Sau khi giữ ghế trong lượt này, chỉ được lập đơn nháp (khách vẫn phải tự xác nhận thanh toán, BR-16)
                if (heldThisTurn && call.Name != "create_online_booking_draft") { stop = true; break; }
                var key = call.Name + JsonSerializer.Serialize(call.Args, Json);
                if (steps.Any(s => s.Call.Name + JsonSerializer.Serialize(s.Call.Args, Json) == key)) { stop = true; break; }   // chống lặp
                bool readOnly = BookingChatPlanner.ReadOnlyTools.Contains(call.Name);
                if (!readOnly && executed > 0) break;   // thao tác ghi chỉ chạy khi đứng đầu phản hồi, sau các bước đọc sẽ hỏi lại model

                if (progress is not null) await progress(new("status", call.Name, StatusFor(call.Name)));
                var reply = await booking.ExecuteAsync(call, cart, sessionExpiry, ct, memberId, history);
                replies.Add(reply);
                steps.Add(new(call, reply.Answer, SameTurn: executed > 0));
                executed++;
                Lap("công cụ " + call.Name);
                if (progress is not null) await progress(new("step", call.Name, reply.Brief ?? reply.Answer));
                // Có thẻ dữ liệu: gửi trước cho khách xem, không đợi lời tư vấn
                if (readOnly && progress is not null && reply.Blocks.Count > 0)
                    await progress(new("cards", call.Name, reply.Brief ?? "", replies.SelectMany(r => r.Blocks).ToList()));
                if (readOnly) continue;
                // Khách đã nói luôn combo / muốn chốt đơn: cho phép thêm đúng một bước lập đơn nháp sau khi giữ ghế thành công
                if (call.Name == "hold_seats_for_chat" && !heldThisTurn && reply.Answer.Split('\n').Any(l => l.StartsWith(BookingChatService.HeldPrefix, StringComparison.Ordinal)))
                {
                    heldThisTurn = true;
                    state = StateText(await booking.BuildStateAsync(cart, [.. history, Turn(steps, replies)], ct));
                    break;
                }
                stop = true;   // giữ ghế thất bại, lập đơn, hủy giữ, hỏi lại: kết thúc lượt
                break;
            }
            if (executed > 0)
                steps[groupStart] = steps[groupStart] with { Call = steps[groupStart].Call with
                    { ModelContent = BookingChatPlanner.KeepCalls(plan.ModelContent, executed) } };
            else if (!finished) break;
        }

        var toolCallsJson = JsonSerializer.Serialize(steps.Select((s, i) => new { tool = s.Call.Name, args = s.Call.Args, next = replies[i].NextPage }), Json);
        // Trạng thái sau lượt này (đổi phim/ngày/suất đã làm mất hiệu lực lựa chọn cũ; ghế giữ lấy từ DB)
        var after = steps.Count == 0 ? chatState : await booking.BuildStateAsync(cart, [.. history, Turn(steps, replies)], ct);
        // Câu trả lời: ưu tiên reply viết kèm finish (không tốn thêm lần gọi LLM); mọi con số phải có nguồn (BR-15)
        string? lead = null;
        var sources = steps.Select(s => s.Result).Append(question).Append(state).Append(StateText(after))
            .Append((DateTime.UtcNow + Data.SeedData.VnOffset).ToString("yyyy-MM-dd HH:mm"));
        if (finishReply is not null)
        {
            if (BookingChatComposer.IsGrounded(finishReply.Trim(), sources)) lead = finishReply.Trim();
            else log?.LogInformation("Bỏ câu trả lời của chatbot vì có số liệu không có trong kết quả công cụ.");
        }
        // Model không viết reply (hoặc lượt dừng giữa chừng sau các bước tra cứu): soạn bằng một lần gọi riêng.
        // Sau thao tác ghi (giữ ghế, lập đơn, hủy) dùng câu dựng sẵn từ dữ liệu, không chờ thêm LLM.
        bool lastWrites = steps.Count > 0 && !BookingChatPlanner.ReadOnlyTools.Contains(steps[^1].Call.Name);
        if (lead is null && finishReply is null && !lastWrites && !fast && composer is { Enabled: true } && (steps.Count > 0 || finished)
            && (budget is null || clientKey is null || budget.TryAcquire(clientKey)))
        {
            if (progress is not null) await progress(new("status", "compose", StatusFor("compose")));
            llmCalls++;
            lead = await composer.ComposeAsync(history, question, steps, StateText(after), ct);
            Lap("LLM soạn lời");
        }
        log?.LogInformation("Lượt chat {Total} ms, {Calls} lần gọi LLM: {Timings}", clock.ElapsedMilliseconds, llmCalls, string.Join(" · ", timings));

        var blocks = replies.SelectMany(r => r.Blocks).ToList();
        var actions = ChatQuickReplies.Build(after, replies.Select(r => r.Tool).ToList(), blocks);
        if (BookingChatService.NextSchedule(toolCallsJson) is { } next)
            actions.Insert(0, ChatAction.Ask(next.Args.AfterId != null ? "Xem thêm suất" : $"Xem tiếp từ {next.Args.Date}", nextSchedule));
        if (replies.Count == 0)
        {
            var text = lead ?? "Bạn muốn xem phim nào, ngày nào và mấy vé? Mình có thể tra lịch chiếu, giá vé, khuyến mãi hoặc gợi ý phim.";
            return new BookingChatMessage { CartId = cart, CreatedAtUtc = DateTime.UtcNow, Tool = "finish", Question = question,
                Answer = text, LlmCalls = llmCalls, UiJson = new ChatUi(text, [], actions, after.ToProgress()).Serialize() };
        }
        var last = replies[^1];
        var full = replies.Select((r, i) => lead is not null || i < replies.Count - 1 ? DropTrailingQuestion(r.Answer) : r.Answer);
        // Khi không có lời tư vấn: bước có thẻ chỉ cần câu dẫn ngắn, bước không có thẻ giữ nguyên văn bản dữ liệu
        var uiText = lead ?? string.Join("\n\n", replies.Select((r, i) => r.Blocks.Count > 0 && r.Brief is not null ? r.Brief
            : i < replies.Count - 1 ? DropTrailingQuestion(r.Answer) : r.Answer));
        return new BookingChatMessage
        {
            CartId = cart, CreatedAtUtc = DateTime.UtcNow, Question = question,
            Tool = string.Join(" → ", replies.Select(r => r.Tool)),
            Answer = (lead is null ? "" : lead + "\n\n") + string.Join("\n\n", full),
            ShowtimeId = replies.LastOrDefault(r => r.ShowtimeId != null)?.ShowtimeId,
            DraftKey = last.DraftKey, DraftJson = last.DraftJson,
            ToolCallsJson = toolCallsJson,
            UiJson = new ChatUi(uiText, blocks, actions, after.ToProgress()).Serialize(),
            LlmCalls = llmCalls,
        };
    }

    /// <summary>Tin nhắn tạm của lượt hiện tại để tính lại trạng thái đặt vé ngay sau khi công cụ chạy.</summary>
    private static BookingChatMessage Turn(List<BookingStep> steps, List<BookingChatMessage> replies) => new()
    {
        ToolCallsJson = JsonSerializer.Serialize(steps.Select(s => new { tool = s.Call.Name, args = s.Call.Args }), Json),
        DraftKey = replies.LastOrDefault(r => r.DraftKey != null)?.DraftKey,
    };

    /// <summary>LLM không sẵn sàng: tìm kiếm thường trên dữ liệu thật để khách vẫn xem lịch và đặt vé bằng nút bấm.</summary>
    private async Task<BookingChatMessage> FallbackAsync(Guid cart, string question, int? memberId, int llmCalls,
        Func<BookingChatProgress, Task>? progress, CancellationToken ct)
    {
        if (progress is not null) await progress(new("status", "fallback_search", "Đang tìm kiếm nhanh…"));
        var result = await booking.FallbackSearchAsync(question, cart, ct, memberId);
        var state = await booking.BuildStateAsync(cart, [], ct);
        var actions = ChatQuickReplies.Build(state, [result.Tool], result.Blocks);
        if (result.NextPage is { } page)
        {
            result.ToolCallsJson = JsonSerializer.Serialize(new[] { new { tool = "search_movies_and_showtimes", args = page, next = page } }, Json);
            actions.Insert(0, ChatAction.Ask("Xem thêm suất", "Xem tiếp lịch chiếu với cùng bộ lọc"));
        }
        var text = FallbackNotice + (result.Blocks.Count > 0 && result.Brief is not null ? "\n\n" + result.Brief : "\n\n" + result.Answer);
        result.Question = question;
        result.Answer = FallbackNotice + "\n\n" + result.Answer;
        result.LlmCalls = llmCalls;
        result.UiJson = new ChatUi(text, result.Blocks, actions, state.ToProgress()).Serialize();
        return result;
    }

    // Bước giữa đã được bước sau trả lời: bỏ câu hỏi cuối (vd. "Bạn chọn suất nào…?") để khách không bị hỏi điều đã xong
    public static string DropTrailingQuestion(string answer)
    {
        var lines = answer.TrimEnd().Split('\n');
        return lines.Length > 1 && lines[^1].TrimEnd().EndsWith('?') ? string.Join('\n', lines[..^1]).TrimEnd() : answer;
    }
}
