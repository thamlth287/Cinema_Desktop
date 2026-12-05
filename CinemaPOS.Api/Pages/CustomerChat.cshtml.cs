using System.Security.Claims;
using System.Data.Common;
using System.Text.Json;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Pages;

[Authorize(AuthenticationSchemes = CustomerPortalModel.Scheme)]
[EnableRateLimiting("BookingChat")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CustomerChatModel(ChatConversationService chats) : PageModel
{
    private static readonly JsonSerializerOptions StreamJson = new(JsonSerializerDefaults.Web)
        { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public List<BookingChatMessage> Messages { get; private set; } = [];
    public string? Notice { get; private set; }
    private Task<List<BookingChatMessage>> RecentAsync(Guid cart, int count, CancellationToken ct) => chats.RecentAsync(cart, count, ct);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(CustomerPortalModel.CartClaim), out var cart)) return RedirectToPage("/CustomerPortal");
        Messages = await RecentAsync(cart, 24, ct);
        return Page();
    }

    // Gửi form thường (trình duyệt tắt JavaScript): chạy hết các bước rồi tải lại trang
    public async Task<IActionResult> OnPostAsync([FromForm] string? question, CancellationToken ct)
    {
        var session = await ReadSessionAsync();
        if (session is null) return RedirectToPage("/CustomerPortal");
        question = question?.Trim();
        if (question is not { Length: > 0 and <= 600 }) return BadRequest();
        var (reply, notice, failed) = await RunAsync(session, question, null, ct);
        if (reply is not null) return RedirectToPage("/CustomerChat", null, null, "latest");
        Messages = await RecentAsync(session.Cart, 24, ct);
        Notice = notice;
        if (failed) Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return Page();
    }

    // Streaming (spec mục 10: phản hồi đầu tiên ≤ 2 giây): trả NDJSON, mỗi dòng là một trạng thái hoặc kết quả
    // của một bước công cụ để khách thấy tiến độ ngay thay vì chờ cả lượt.
    public async Task<IActionResult> OnPostStreamAsync([FromForm] string? question, CancellationToken ct)
    {
        var session = await ReadSessionAsync();
        if (session is null) return Unauthorized();
        question = question?.Trim();
        if (question is not { Length: > 0 and <= 600 }) return BadRequest();

        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        Response.ContentType = "application/x-ndjson; charset=utf-8";
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Accel-Buffering"] = "no";
        async Task Send(object line)
        {
            await Response.WriteAsync(JsonSerializer.Serialize(line, StreamJson) + "\n", ct);
            await Response.Body.FlushAsync(ct);
        }
        await Send(new { type = "status", text = "Trợ lý đang đọc yêu cầu…" });
        var (reply, notice, _) = await RunAsync(session, question,
            p => Send(new { type = p.Kind, tool = p.Tool, text = p.Text }), ct);
        if (reply is not null) await Send(new { type = "done", text = reply.Answer });
        else await Send(new { type = "error", text = notice });
        return new EmptyResult();
    }

    private Task<ChatCustomer?> ReadSessionAsync() => ChatConversationService.ReadCustomerAsync(HttpContext);

    private async Task<(BookingChatMessage? Reply, string? Notice, bool Failed)> RunAsync(ChatCustomer session, string question,
        Func<BookingChatProgress, Task>? progress, CancellationToken ct)
    {
        var result = await chats.RunTurnAsync(session, question, HttpContext.Connection.RemoteIpAddress?.ToString() ?? "local", progress, ct);
        return (result.Reply, result.Notice, result.Failed);
    }
}
