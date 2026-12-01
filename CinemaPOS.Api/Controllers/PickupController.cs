using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CinemaPOS.Api.Controllers;

[ApiController, Route("api/pickup"), Authorize(Roles = Roles.Staff), TerminalActive]
public class PickupController(PickupService pickup) : ControllerBase
{
    [HttpGet("lookup")]
    public async Task<ActionResult<PickupDetailsDto>> Lookup([FromQuery] string code)
    {
        if (User.GetCinemaId() is not int cinema) return Forbid();
        var result = await pickup.LookupAsync(cinema, code.Trim());
        return result is null ? NotFound(new ApiError("Không tìm thấy mã tại rạp này.")) : result;
    }

    [HttpPost("{bookingCode}/tickets")]
    public Task<IActionResult> Tickets(string bookingCode) =>
        Execute(actor => pickup.CollectAsync(actor, bookingCode.Trim(), tickets: true));

    [HttpPost("{bookingCode}/products")]
    public Task<IActionResult> Products(string bookingCode) =>
        Execute(actor => pickup.CollectAsync(actor, bookingCode.Trim(), tickets: false));

    [HttpPost("{orderCode}/reprint")]
    public Task<IActionResult> Reprint(string orderCode) =>
        Execute(actor => pickup.AuthorizeReprintAsync(actor, orderCode.Trim()));

    private async Task<IActionResult> Execute(Func<PosOperator, Task> action)
    {
        if (User.GetCinemaId() is not int cinema || User.GetTerminalId() is not int terminal
            || User.GetEmployeeId() is not int employee) return Forbid();
        try
        {
            await action(new(cinema, terminal, employee));
            return NoContent();
        }
        catch (CheckoutException e) { return Conflict(new ApiError(e.Message)); }
    }
}
