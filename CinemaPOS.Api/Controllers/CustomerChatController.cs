using System.Text.Json;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Pages;
using CinemaPOS.Api.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace CinemaPOS.Api.Controllers;

/// <summary>
/// API của widget trợ lý trên Cổng khách. Nằm dưới /khach để dùng chung cookie phiên khách (Path=/khach).
/// Mọi thao tác ghi yêu cầu antiforgery token (header RequestVerificationToken) và bị giới hạn tần suất (BookingChat).
/// </summary>
[ApiController, Route("khach/api/tro-ly")]
[EnableRateLimiting("BookingChat")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CustomerChatController(ChatConversationService chats, IAntiforgery antiforgery, LlmGateway llm) : ControllerBase
{
    public sealed record ChatInput(string? Question);
    public sealed record ChatMessageView(long Id, string Question, string Text, List<ChatBlock> Blocks, List<ChatAction> Actions,
        ChatProgress? Progress, DateTime CreatedAtUtc);

    private static readonly JsonSerializerOptions Ndjson = ChatUi.Json;

    /// <summary>Lịch sử hội thoại của phiên hiện tại (đóng/mở lại widget hoặc chuyển trang vẫn giữ).</summary>
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var customer = await ChatConversationService.ReadCustomerAsync(HttpContext);
        var starters = ChatQuickReplies.Starters.Select(q => ChatAction.Ask(q.Label, q.Question)).ToList();
        // Token chống CSRF sinh trong cùng ngữ cảnh xác thực với các lệnh POST bên dưới
        var token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken;
        llm.WarmUp();   // khách vừa mở khung chat: mở sẵn kết nối tới LLM cho tin nhắn đầu tiên
        if (customer is null) return Ok(new { signedIn = false, token, starters, messages = Array.Empty<ChatMessageView>() });
        var messages = (await chats.RecentAsync(customer.Cart, BookingChatPlanner.HistoryTurns, ct)).Select(View).ToList();
        return Ok(new { signedIn = true, token, name = customer.Name, isMember = customer.MemberId is not null, starters, messages });
    }

    /// <summary>Khách chưa có phiên: tạo phiên khách vãng lai (giống nút "Tiếp tục với tư cách khách").</summary>
    [HttpPost("phien"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Start()
    {
        await CustomerPortalModel.StartGuestAsync(HttpContext);
        return Ok(new { signedIn = true });
    }

    [HttpGet("tien-do")]
    public async Task<IActionResult> Progress([FromServices] BookingChatService booking, CancellationToken ct)
    {
        var customer = await ChatConversationService.ReadCustomerAsync(HttpContext);
        if (customer is null) return Unauthorized();
        var history = await chats.RecentAsync(customer.Cart, BookingChatPlanner.HistoryTurns, ct);
        var state = await booking.BuildStateAsync(customer.Cart, history, ct);
        return Ok(new { progress = state.ToProgress() });
    }

    [HttpPost("moi"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Reset(CancellationToken ct)
    {
        var customer = await ChatConversationService.ReadCustomerAsync(HttpContext);
        if (customer is null) return Unauthorized(new { message = "Phiên đã hết hạn." });
        await chats.ResetAsync(customer, ct);
        return Ok(new { messages = Array.Empty<ChatMessageView>() });
    }

    /// <summary>Gửi tin nhắn: trả NDJSON, mỗi dòng là trạng thái/bước công cụ, dòng cuối là tin nhắn hoàn chỉnh (spec mục 10/11: streaming).</summary>
    [HttpPost("tin-nhan"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Send([FromBody] ChatInput input, CancellationToken ct)
    {
        var customer = await ChatConversationService.ReadCustomerAsync(HttpContext);
        if (customer is null) return Unauthorized(new { message = "Phiên đã hết hạn. Hãy bắt đầu lại." });
        var question = input.Question?.Trim();
        if (question is not { Length: > 0 and <= 600 }) return BadRequest(new { message = "Tin nhắn từ 1 đến 600 ký tự." });

        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        Response.ContentType = "application/x-ndjson; charset=utf-8";
        Response.Headers["X-Accel-Buffering"] = "no";
        async Task Send(object line)
        {
            await Response.WriteAsync(JsonSerializer.Serialize(line, Ndjson) + "\n", ct);
            await Response.Body.FlushAsync(ct);
        }
        try
        {
            await Send(new { type = "status", text = "Trợ lý đang đọc yêu cầu…" });
            var clientKey = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "local";
            var result = await chats.RunTurnAsync(customer, question, clientKey, p => Send(new { type = p.Kind, text = p.Text, blocks = p.Blocks }), ct);
            if (result.Reply is { } reply) await Send(new { type = "message", message = View(reply) });
            else await Send(new { type = "error", text = result.Notice });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Khách dừng hoặc đóng màn hình chat giữa chừng: kết thúc êm, không ghi lỗi 500.
        }
        catch (Exception)
        {
            if (!ct.IsCancellationRequested)
            {
                try { await Send(new { type = "error", text = "Trợ lý gặp sự cố tạm thời. Bạn vui lòng thử lại sau." }); }
                catch (OperationCanceledException) { }
            }
        }
        return new EmptyResult();
    }

    public static ChatMessageView View(BookingChatMessage m)
    {
        if (ChatUi.Read(m.UiJson) is { } ui)
            return new(m.Id, m.Question, ui.Text, ui.Blocks, ui.Actions, ui.Progress, m.CreatedAtUtc);
        // Tin nhắn trước khi có widget: hiển thị văn bản và nút dựng lại từ dữ liệu
        var actions = ChatQuickReplies.For(m).Select(q => ChatAction.Ask(q.Label, q.Question)).ToList();
        if (m.DraftKey is Guid key && m.ShowtimeId is int sid) actions.Insert(0, ChatAction.Link("Xem đơn và xác nhận", $"/khach/gio/{sid}?draft={key}"));
        return new(m.Id, m.Question, m.Answer, [], actions, null, m.CreatedAtUtc);
    }
}
