using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize(Roles = Roles.Staff)]
public class BenefitsController(AppDbContext db, BenefitService benefits) : ControllerBase
{
    // POST /api/benefits/preview — xem trước số tiền giảm của 1 mã cho giỏ hiện tại.
    // Chỉ tính thử, KHÔNG trừ lượt dùng: lượt chỉ bị trừ khi đơn thanh toán thành công.
    [HttpPost("benefits/preview")]
    public async Task<ActionResult<BenefitPreviewDto>> Preview(BenefitPreviewRequest req)
    {
        if (User.GetCinemaId() is not int cinemaId || User.GetEmployeeId() is not int employeeId) return Forbid();
        try
        {
            var b = await benefits.ValidateAsync(req.Code, employeeId, CheckoutService.BusinessDateOf(DateTime.UtcNow));
            var lines = await benefits.PriceCartAsync(cinemaId, req.Tickets, req.Products);
            var (discount, _, desc) = benefits.Calculate(b, lines);
            return new BenefitPreviewDto(b.Code, b.BenefitType, b.Name, discount, desc);
        }
        catch (BenefitException ex)
        {
            return UnprocessableEntity(new ApiError(ex.Message));   // 422: mã không áp dụng được, kèm lý do
        }
    }

    // POST /api/giftcards/sell — bán Gift Card tại quầy.
    // Hạch toán riêng (spec mục 6.3): ghi GiftCardSales, KHÔNG tạo Order nên không cộng vào doanh thu vé/F&B;
    // doanh thu chỉ ghi nhận khi thẻ được dùng để mua vé/bắp nước.
    [HttpPost("giftcards/sell"), TerminalActive(NewOrder = true)]
    public async Task<ActionResult<GiftCardSaleResult>> Sell(SellGiftCardRequest req)
    {
        if (User.GetCinemaId() is not int cinemaId || User.GetEmployeeId() is not int employeeId
            || User.GetTerminalId() is not int terminalId) return Forbid();
        if (req.Amount is < 50_000 or > 5_000_000 || req.Amount % 10_000 != 0)
            return BadRequest(new ApiError("Mệnh giá từ 50.000 đến 5.000.000 đ, bội số của 10.000 đ."));
        if (req.PaymentMethod is not (PaymentMethods.Cash or PaymentMethods.QR or PaymentMethods.Credit))
            return BadRequest(new ApiError("Gift Card chỉ bán bằng tiền mặt, QR hoặc thẻ."));
        if (req.PaymentMethod == PaymentMethods.Cash && (req.CashReceived ?? 0) < req.Amount)
            return BadRequest(new ApiError("Tiền khách đưa chưa đủ."));
        if (PaymentMethods.IsSimulated(req.PaymentMethod) && string.IsNullOrWhiteSpace(req.ProviderReference))
            return BadRequest(new ApiError($"Thanh toán {req.PaymentMethod} chưa được xác nhận thành công."));
        if (req.IdempotencyKey == Guid.Empty) return BadRequest(new ApiError("Thiếu mã chống trùng giao dịch."));

        // Chống bán trùng khi mất mạng rồi bấm lại (giống BR-13)
        var reference = "GCSALE-" + req.IdempotencyKey.ToString("N");
        var existing = await SaleByReferenceAsync(reference);
        if (existing is not null)
            return Result(existing.GiftCard, existing.Amount, existing.PaymentMethod, null);

        var now = DateTime.UtcNow;
        var card = new GiftCard { Code = await NewCodeAsync(), InitialValue = req.Amount, Balance = req.Amount, ExpiresAtUtc = now.AddYears(1) };
        db.GiftCardSales.Add(new GiftCardSale { GiftCard = card, CinemaId = cinemaId, TerminalId = terminalId, EmployeeId = employeeId,
            Amount = req.Amount, PaymentMethod = req.PaymentMethod, ProviderReference = reference,
            BusinessDate = CheckoutService.BusinessDateOf(now), CreatedAtUtc = now });
        var paidRef = PaymentMethods.IsSimulated(req.PaymentMethod) ? $" · {req.ProviderReference!.Trim()}" : "";
        db.AuditLogs.Add(new AuditLog { Action = "GiftCardSold", Reason = $"{card.Code} · {req.Amount:N0} đ · {req.PaymentMethod}{paidRef}",
            CinemaId = cinemaId, EmployeeId = employeeId, TerminalId = terminalId, CreatedAtUtc = now });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            // Hai lần bấm cùng khóa tới gần như đồng thời: UNIQUE trên ProviderReference giữ lại 1 thẻ, trả về thẻ đó
            if (await SaleByReferenceAsync(reference) is not { } raced) throw;
            return Result(raced.GiftCard, raced.Amount, raced.PaymentMethod, null);
        }
        return Result(card, req.Amount, req.PaymentMethod,
            req.PaymentMethod == PaymentMethods.Cash ? req.CashReceived - req.Amount : null);
    }

    private Task<GiftCardSale?> SaleByReferenceAsync(string reference)
    {
        db.ChangeTracker.Clear();
        return db.GiftCardSales.AsNoTracking().Include(s => s.GiftCard).SingleOrDefaultAsync(s => s.ProviderReference == reference);
    }

    private static GiftCardSaleResult Result(GiftCard card, decimal amount, string method, decimal? change) =>
        new(card.Code, amount, (card.ExpiresAtUtc ?? DateTime.UtcNow) + SeedData.VnOffset, method, change);

    private async Task<string> NewCodeAsync()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // bỏ ký tự dễ nhầm 0/O, 1/I
        for (;;)
        {
            var code = "GC" + System.Security.Cryptography.RandomNumberGenerator.GetString(alphabet, 10);
            if (!await db.GiftCards.AnyAsync(g => g.Code == code)) return code;
        }
    }

    // GET /api/giftcards/{code} — kiểm tra số dư Gift Card
    [HttpGet("giftcards/{code}")]
    public async Task<ActionResult<GiftCardDto>> GiftCard(string code)
    {
        var g = await db.GiftCards.FirstOrDefaultAsync(x => x.Code == code.Trim().ToUpper());
        if (g is null) return NotFound(new ApiError($"Không tìm thấy thẻ {code}."));
        string? reason = !g.IsActive ? "Thẻ đã bị khóa."
            : g.ExpiresAtUtc < DateTime.UtcNow ? $"Thẻ đã hết hạn ngày {(g.ExpiresAtUtc.Value + SeedData.VnOffset):dd/MM/yyyy}."
            : g.Balance <= 0 ? "Thẻ đã hết số dư." : null;
        return new GiftCardDto(g.Code, g.Balance, g.ExpiresAtUtc, reason is null, reason);
    }
}
