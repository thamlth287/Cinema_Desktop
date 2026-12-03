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
public sealed class CustomerChatModel(AppDbContext db, BookingChatAgent agent, ILogger<CustomerChatModel> logger) : PageModel
{
    private const string DbNotice = "Chưa thể xác minh kết quả. Hãy kiểm tra ghế đang giữ trên sơ đồ trước khi đặt lại.";
    private const string AiNotice = "Trợ lý AI tạm thời chưa sẵn sàng. Bạn có thể chọn suất và đặt vé trực tiếp từ danh sách phim.";
    private static readonly JsonSerializerOptions StreamJson = new(JsonSerializerDefaults.Web)
        { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public List<BookingChatMessage> Messages { get; private set; } = [];
    public string? Notice { get; private set; }
    private Task<List<BookingChatMessage>> RecentAsync(Guid cart, int count, CancellationToken ct) =>
        db.ChatMessages.AsNoTracking().Where(m => m.CartId == cart).OrderByDescending(m => m.Id)
            .Take(count).OrderBy(m => m.Id).ToListAsync(ct);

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
        var (reply, notice, failed) = await RunAsync(session.Value, question, null, ct);
        if (reply is not null) return RedirectToPage("/CustomerChat", null, null, "latest");
        Messages = await RecentAsync(session.Value.Cart, 24, ct);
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
        var (reply, notice, _) = await RunAsync(session.Value, question,
            p => Send(new { type = p.Kind, tool = p.Tool, text = p.Text }), ct);
        if (reply is not null) await Send(new { type = "done", text = reply.Answer });
        else await Send(new { type = "error", text = notice });
        return new EmptyResult();
    }

    private readonly record struct ChatSessionInfo(Guid Cart, DateTime ExpiresUtc, int? MemberId);

    private async Task<ChatSessionInfo?> ReadSessionAsync()
    {
        var session = await HttpContext.AuthenticateAsync(CustomerPortalModel.Scheme);
        if (!Guid.TryParse(session.Principal?.FindFirstValue(CustomerPortalModel.CartClaim), out var cart)
            || session.Properties?.ExpiresUtc is not { } expiry) return null;
        int? memberId = session.Principal?.HasClaim("customer_type", "member") == true
            && int.TryParse(session.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
        return new(cart, expiry.UtcDateTime, memberId);
    }

    private async Task<(BookingChatMessage? Reply, string? Notice, bool Failed)> RunAsync(ChatSessionInfo session, string question,
        Func<BookingChatProgress, Task>? progress, CancellationToken ct)
    {
        try
        {
            var history = await RecentAsync(session.Cart, 6, ct);
            var clientKey = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "local";
            var reply = await agent.RunAsync(session.Cart, history, question, session.ExpiresUtc, session.MemberId, ct, clientKey, progress);
            if (reply is null) return (null, AiNotice, false);
            reply.Question = question;
            await SaveAsync(session, reply, ct);
            return (reply, null, false);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException)
        {
            logger.LogError(ex, "Không hoàn tất tra cứu hoặc lưu tin nhắn đặt vé.");
            return (null, DbNotice, true);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("Không lấy được lệnh chatbot ({ErrorType}).", ex.GetType().Name);
            return (null, AiNotice, false);
        }
    }

    // Spec mục 8: ChatSessions 1–n ChatMessages; phiên ghi số tin nhắn và số lần gọi LLM để theo dõi chi phí
    private async Task SaveAsync(ChatSessionInfo info, BookingChatMessage reply, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var session = await db.ChatSessions.SingleOrDefaultAsync(s => s.Id == info.Cart, ct);
        if (session is null)
            db.ChatSessions.Add(session = new ChatSession { Id = info.Cart, MemberId = info.MemberId, CreatedAtUtc = now });
        session.MemberId ??= info.MemberId;
        session.LastActivityAtUtc = now;
        session.MessageCount++;
        session.LlmCallCount += reply.LlmCalls;
        db.ChatMessages.Add(reply);
        await db.SaveChangesAsync(ct);
    }
}
