using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CinemaPOS.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize(Roles = $"{Roles.Staff},{Roles.CinemaManager}")]
public class PricesController(PricingService pricing) : ControllerBase
{
    // GET /api/showtimes/{id}/prices — bảng giá áp dụng cho suất chiếu
    [HttpGet("showtimes/{id:int}/prices")]
    public async Task<ActionResult<PriceListDto>> Get(int id)
    {
        if (User.GetCinemaId() is not int cinemaId) return Forbid();
        var list = await pricing.GetPriceListAsync(cinemaId, id);
        return list is null ? NotFound(new ApiError("Suất chiếu không tồn tại.")) : list;
    }
}
