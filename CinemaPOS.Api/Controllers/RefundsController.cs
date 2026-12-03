using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Controllers;

[ApiController, Route("api/refunds")]
public class RefundsController(AppDbContext db, RefundService refunds) : ControllerBase
{
    [HttpPost, Authorize(Roles = Roles.Staff), TerminalActive]
    public async Task<ActionResult<RefundRequestResult>> RequestRefund(RequestRefund input)
    {
        if (User.GetCinemaId() is not int c || User.GetEmployeeId() is not int e || User.GetTerminalId() is not int t) return Forbid();
        try { return await refunds.RequestAsync(new(c,t,e), input); }
        catch (CheckoutException ex) { return Conflict(new ApiError(ex.Message)); }
    }

    [HttpGet, Authorize(Roles = Roles.CinemaManager)]
    public Task<List<RefundRow>> List() => db.Refunds.Where(r => r.Order.CinemaId == User.GetCinemaId())
        .OrderByDescending(r => r.Status == "Pending").ThenByDescending(r => r.Id)
        .Select(r => new RefundRow(r.Id,r.Order.OrderCode,r.Amount,r.Reason,r.Status,r.RequestedBy,r.RequestedAtUtc + SeedData.VnOffset,
            db.Employees.Where(e => e.Id == r.RequestedBy).Select(e => e.Code).FirstOrDefault() ?? "")).ToListAsync();

    [HttpPost("{id:int}/decision"), Authorize(Roles = Roles.CinemaManager)]
    public async Task<IActionResult> Decide(int id, [FromBody] bool approve)
    {
        if (User.GetCinemaId() is not int c || User.GetEmployeeId() is not int e) return Forbid();
        try { await refunds.DecideAsync(c,e,id,approve); return NoContent(); }
        catch (CheckoutException ex) { return Conflict(new ApiError(ex.Message)); }
    }
}
