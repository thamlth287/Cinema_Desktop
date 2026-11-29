using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Data;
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
