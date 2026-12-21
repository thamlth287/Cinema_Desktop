using System.Data.Common;
using System.Security.Claims;
using System.Text.Json;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Pages;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

/// <summary>Khách của Cổng khách lấy từ cookie phiên (mỗi phiên một giỏ CartId; mọi hội thoại cách ly theo CartId).</summary>
public sealed record ChatCustomer(Guid Cart, DateTime ExpiresUtc, int? MemberId, string? Name);

public sealed record ChatTurnResult(BookingChatMessage? Reply, string? Notice, bool Failed);

/// <summary>
/// Lưu trữ và chạy hội thoại trợ lý đặt vé, dùng chung cho widget (CustomerChatController) và trang chat không JavaScript.
/// Dùng lại bảng ChatSessions/ChatMessages sẵn có; "Cuộc trò chuyện mới" chỉ đánh dấu mốc ẩn tin nhắn cũ
/// (tin nhắn có DraftKey vẫn cần giữ để khách xem lại vé đã đặt qua chat).
/// </summary>
public sealed class ChatConversationService(AppDbContext db, BookingChatAgent agent, ILogger<ChatConversationService> logger)
{
    public const string DbNotice = "Chưa thể xác minh kết quả. Hãy kiểm tra ghế đang giữ trên sơ đồ trước khi đặt lại.";
    public const string AiNotice = "Trợ lý AI tạm thời chưa sẵn sàng. Bạn có thể chọn suất và đặt vé trực tiếp từ danh sách phim.";

    public static async Task<ChatCustomer?> ReadCustomerAsync(HttpContext http)
    {
        var session = await http.AuthenticateAsync(CustomerPortalModel.Scheme);
        if (!Guid.TryParse(session.Principal?.FindFirstValue(CustomerPortalModel.CartClaim), out var cart)
            || session.Properties?.ExpiresUtc is not { } expiry || expiry <= DateTimeOffset.UtcNow) return null;
        int? memberId = session.Principal?.HasClaim("customer_type", "member") == true
            && int.TryParse(session.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
        return new(cart, expiry.UtcDateTime, memberId, memberId is null ? null : session.Principal?.Identity?.Name);
    }

    public async Task<List<BookingChatMessage>> RecentAsync(Guid cart, int count, CancellationToken ct)
    {
        var cleared = await db.ChatSessions.Where(s => s.Id == cart).Select(s => s.HistoryClearedAtUtc).FirstOrDefaultAsync(ct);
        var messages = db.ChatMessages.AsNoTracking().Where(m => m.CartId == cart);
        if (cleared is DateTime since) messages = messages.Where(m => m.CreatedAtUtc > since);
        return await messages.OrderByDescending(m => m.Id).Take(count).OrderBy(m => m.Id).ToListAsync(ct);
    }

    public async Task<ChatTurnResult> RunTurnAsync(ChatCustomer customer, string question, string clientKey,
        Func<BookingChatProgress, Task>? progress, CancellationToken ct)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var changed = false;
        string tool = "history";
        Task Report(BookingChatProgress p)
        {
            if (p.Kind == "status")
            {
                tool = p.Tool;
                changed |= tool is "hold_seats_for_chat" or "cancel_hold" or "create_online_booking_draft";
            }
            return progress?.Invoke(p) ?? Task.CompletedTask;
        }
        try
        {
            var history = await RecentAsync(customer.Cart, BookingChatPlanner.HistoryTurns, ct);
            var reply = await agent.RunAsync(customer.Cart, history, question, customer.ExpiresUtc, customer.MemberId, ct, clientKey, Report);
            if (reply is null) return new(null, AiNotice, false);
            reply.Question = question;
            await SaveAsync(customer, reply, ct);
            return new(reply, null, false);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException)
        {
            logger.LogError(ex, "Không hoàn tất tra cứu hoặc lưu tin nhắn đặt vé.");
            return new(null, changed ? DbNotice : "Chưa tải được dữ liệu từ rạp. Bạn vui lòng thử lại sau.", true);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("Không lấy được lệnh chatbot ({ErrorType}).", ex.GetType().Name);
            return new(null, changed ? DbNotice : AiNotice, false);
        }
        finally
        {
            logger.LogInformation("Chat {Tool} hoàn tất sau {DurationMs} ms", tool, timer.ElapsedMilliseconds);
        }
    }

    // Spec mục 8: ChatSessions 1–n ChatMessages; phiên ghi số tin nhắn và số lần gọi LLM để theo dõi chi phí
    private async Task SaveAsync(ChatCustomer customer, BookingChatMessage reply, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var session = await SessionAsync(customer, now, ct);
        session.LastActivityAtUtc = now;
        session.MessageCount++;
        session.LlmCallCount += reply.LlmCalls;
        db.ChatMessages.Add(reply);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Cuộc trò chuyện mới: ẩn tin nhắn cũ và bỏ ghế trợ lý đang giữ (ghế chọn trên sơ đồ không bị ảnh hưởng).</summary>
    public async Task ResetAsync(ChatCustomer customer, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var session = await SessionAsync(customer, now, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        session.HistoryClearedAtUtc = now;
        session.LastActivityAtUtc = now;
        await db.SaveChangesAsync(ct);
        await db.SeatHolds.Where(h => h.CartId == customer.Cart && h.TerminalId == SeatHold.OnlineTerminalId && h.Source == "CHATBOT")
            .ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<ChatSession> SessionAsync(ChatCustomer customer, DateTime now, CancellationToken ct)
    {
        var session = await db.ChatSessions.SingleOrDefaultAsync(s => s.Id == customer.Cart, ct);
        if (session is null)
            db.ChatSessions.Add(session = new ChatSession { Id = customer.Cart, MemberId = customer.MemberId, CreatedAtUtc = now, LastActivityAtUtc = now });
        session.MemberId ??= customer.MemberId;
        return session;
    }
}
