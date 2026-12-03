using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CinemaPOS.Api.Controllers;

[ApiController]
[Route("api/orders")]
[Authorize(Roles = Roles.Staff)]
public class OrdersController(CheckoutService checkout) : ControllerBase
{
    // POST /api/orders/checkout — thanh toán và phát hành vé
    [HttpPost("checkout")]
    [TerminalActive(NewOrder = true)]
    public async Task<ActionResult<CheckoutResultDto>> Checkout(CheckoutRequest req)
    {
        if (User.GetCinemaId() is not int cinemaId
            || User.GetTerminalId() is not int terminalId
            || User.GetEmployeeId() is not int employeeId) return Forbid();
        try
        {
            return await checkout.CheckoutAsync(cinemaId, terminalId, employeeId, req);
        }
        catch (CheckoutException ex)
        {
            return Conflict(new ApiError(ex.Message));
        }
    }

    // GET /api/orders/by-key/{key} — mất mạng giữa chừng thì tra trước khi thử lại (POS-18)
    [HttpGet("by-key/{key:guid}")]
    public async Task<ActionResult<CheckoutResultDto>> ByKey(Guid key)
    {
        if (User.GetCinemaId() is not int cinemaId) return Forbid();
        var result = await checkout.FindByKeyAsync(cinemaId, key);
        return result is null ? NotFound(new ApiError("Chưa có đơn với mã giao dịch này.")) : result;
    }
}
