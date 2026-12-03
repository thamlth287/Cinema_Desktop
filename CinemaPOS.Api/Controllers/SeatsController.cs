using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CinemaPOS.Api.Controllers;

[ApiController]
[Route("api")]
public class SeatsController(SeatHoldService holds) : ControllerBase
{
    // GET /api/showtimes/{id}/seats?cartId=...
    [HttpGet("showtimes/{id:int}/seats")]
    [Authorize(Roles = $"{Roles.Staff},{Roles.CinemaManager}")]
    public async Task<ActionResult<SeatMapDto>> GetSeatMap(int id, [FromQuery] Guid? cartId)
    {
        if (User.GetCinemaId() is not int cinemaId) return Forbid();
        var map = await holds.GetSeatMapAsync(cinemaId, id, cartId);
        return map is null ? NotFound(new ApiError("Suất chiếu không tồn tại.")) : map;
    }

    // POST /api/holds — giữ ghế
    [HttpPost("holds")]
    [TerminalActive(NewOrder = true)]
    [Authorize(Roles = Roles.Staff)]
    public async Task<ActionResult<HoldResultDto>> Hold(HoldRequest req)
    {
        if (User.GetCinemaId() is not int cinemaId
            || User.GetTerminalId() is not int terminalId
            || User.GetEmployeeId() is not int employeeId) return Forbid();

        var result = await holds.HoldAsync(cinemaId, terminalId, employeeId, req);
        return result.Success ? result : Conflict(new ApiError(result.Message));   // 409 khi ghế bị chiếm
    }

    // POST /api/holds/release — bỏ giữ một số ghế
    [HttpPost("holds/release")]
    [Authorize(Roles = Roles.Staff)]
    public async Task<IActionResult> Release(HoldRequest req)
    {
        if (User.GetCinemaId() is not int cinemaId) return Forbid();
        await holds.ReleaseAsync(cinemaId, req);
        return NoContent();
    }

    // POST /api/holds/release-cart — bỏ giữ toàn bộ giỏ
    [HttpPost("holds/release-cart")]
    [Authorize(Roles = Roles.Staff)]
    public async Task<IActionResult> ReleaseCart(ReleaseCartRequest req)
    {
        await holds.ReleaseCartAsync(req.CartId);
        return NoContent();
    }
}
