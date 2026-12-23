using CinemaPOS.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace CinemaPOS.Api.Pages;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class QrDemoPayModel(QrPaymentSessionStore store) : PageModel
{
    public QrPaymentSession? Session { get; private set; }
    public string? ErrorMessage { get; private set; }
    public bool IsExpired => Session is { Status: "Pending" } s && s.ExpiresAtUtc <= DateTime.UtcNow;

    public IActionResult OnGet(string code)
    {
        Session = store.Get(code);
        return Page();
    }

    public async Task<IActionResult> OnPostConfirmAsync(string code)
    {
        Session = store.Get(code);
        if (Session is null) return Page();
        if (Session.Status == "Completed") return Page();
        if (Session.ExpiresAtUtc <= DateTime.UtcNow)
        {
            ErrorMessage = "Phiên giữ ghế đã hết hạn. Vui lòng chọn lại ghế trên ứng dụng.";
            return Page();
        }

        var checkoutPage = ActivatorUtilities.CreateInstance<CustomerCheckoutModel>(HttpContext.RequestServices);
        checkoutPage.PageContext = new PageContext { HttpContext = HttpContext };
        var (ok, receipt, error) = await checkoutPage.ConfirmQuoteDirectAsync(
            Session.ShowtimeId, Session.QuoteToken, Session.CartId, Session.MemberId);
        if (ok && receipt is not null)
        {
            Session.Status = "Completed";
            Session.BookingCode = receipt.BookingCode;
            Session.Receipt = receipt;
            Session.Error = null;
            return Page();
        }

        Session.Status = "Failed";
        Session.Error = error ?? "Không hoàn tất được thanh toán mô phỏng.";
        ErrorMessage = Session.Error;
        return Page();
    }
}
