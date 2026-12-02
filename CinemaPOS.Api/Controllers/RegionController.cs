using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Controllers;

// Giao diện Quản lý khu vực (mục 5 spec): CHỈ ĐỌC, chỉ các rạp trong khu vực được giao (BR-14)
[ApiController]
[Route("api/region")]
[Authorize(Roles = Roles.RegionManager)]
public class RegionController(AppDbContext db, ReportService reports) : ControllerBase
{
    // GET /api/region/overview?from=2026-11-01&to=2026-11-30
    [HttpGet("overview")]
    public async Task<ActionResult<RegionOverviewDto>> Overview([FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
    {
        if (User.GetRegionId() is not int regionId) return Forbid();
        var today = CheckoutService.BusinessDateOf(DateTime.UtcNow);
        var f = from ?? today.AddDays(-6);
        var t = to ?? today;
        if (f > t) return BadRequest(new ApiError("Ngày bắt đầu phải trước ngày kết thúc."));

        var region = await db.Regions.FirstAsync(r => r.Id == regionId);
        var cinemas = await db.Cinemas.Where(c => c.RegionId == regionId).OrderBy(c => c.Code)
            .Select(c => new { c.Id, c.Code, c.Name, c.Address, c.IsDemo, Rooms = c.Rooms.Count }).ToListAsync();
        var ids = cinemas.Select(c => c.Id).ToList();

        // Trưởng rạp: chỉ hiện thông tin liên hệ cần thiết (REG-02)
        var managers = (await db.Employees
                .Where(e => e.CinemaId != null && ids.Contains(e.CinemaId.Value) && e.Role == Roles.CinemaManager && e.IsActive)
                .OrderBy(e => e.Id).ToListAsync())
            .GroupBy(e => e.CinemaId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        var rev = await reports.RevenueAsync(ids, f, t);
        var exceptions = await reports.ExceptionsAsync(ids, f, t);

        var list = cinemas.Select(c =>
        {
            var r = rev.GetValueOrDefault(c.Id);
            var e = exceptions.GetValueOrDefault(c.Id);
            var m = managers.GetValueOrDefault(c.Id);
            return new RegionCinemaDto(c.Id, c.Code, c.Name, c.Address, c.Rooms, c.IsDemo,
                m?.FullName, m?.Phone,
                r?.Orders ?? 0, r?.TicketRevenue ?? 0, r?.ProductRevenue ?? 0, r?.Refunds ?? 0, r?.NetRevenue ?? 0,
                e?.RefundCount ?? 0, e?.ReprintCount ?? 0, e?.ManualCashDrawerCount ?? 0);
        }).ToList();

        // TC-14: tổng khu vực = cộng từng rạp
        return new RegionOverviewDto(region.Name, f, t, list.Count,
            list.Sum(c => c.TicketRevenue), list.Sum(c => c.ProductRevenue), list.Sum(c => c.NetRevenue), list);
    }
}
