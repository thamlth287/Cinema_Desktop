using System.Security.Claims;
using System.Data.Common;
using System.Text.Json;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Pages;

[Authorize(AuthenticationSchemes = CustomerPortalModel.Scheme)]
[EnableRateLimiting("BookingChat")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CustomerChatModel(AppDbContext db, BookingChatAgent agent,
    ILogger<CustomerChatModel> logger) : PageModel
{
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

    public async Task<IActionResult> OnPostAsync([FromForm] string? question, CancellationToken ct)
    {
        var session = await HttpContext.AuthenticateAsync(CustomerPortalModel.Scheme);
        if (!Guid.TryParse(session.Principal?.FindFirstValue(CustomerPortalModel.CartClaim), out var cart)
            || session.Properties?.ExpiresUtc is not { } expiry) return RedirectToPage("/CustomerPortal");
        question = question?.Trim();
        if (question is not { Length: > 0 and <= 600 }) return BadRequest();
        try
        {
            Messages = await RecentAsync(cart, 24, ct);
            int? memberId = session.Principal?.HasClaim("customer_type", "member") == true
                && int.TryParse(session.Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
            var reply = await agent.RunAsync(cart, Messages.TakeLast(6).ToList(), question, expiry.UtcDateTime, memberId, ct);
            if (reply is not null)
            {
                db.ChatMessages.Add(reply);
                await db.SaveChangesAsync(ct);
                return RedirectToPage("/CustomerChat", null, null, "latest");
            }
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException)
        {
            logger.LogError(ex, "Không hoàn tất tra cứu hoặc lưu tin nhắn đặt vé.");
            Notice = "Chưa thể xác minh kết quả. Hãy kiểm tra ghế đang giữ trên sơ đồ trước khi đặt lại.";
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return Page();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("Không lấy được lệnh chatbot ({ErrorType}).", ex.GetType().Name);
        }
        Notice = "Trợ lý AI tạm thời chưa sẵn sàng. Bạn có thể chọn suất và đặt vé trực tiếp từ danh sách phim.";
        return Page();
    }
}
