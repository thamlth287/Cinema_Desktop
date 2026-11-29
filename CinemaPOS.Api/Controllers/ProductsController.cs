using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CinemaPOS.Api.Controllers;

[ApiController]
[Route("api/products")]
[Authorize(Roles = $"{Roles.Staff},{Roles.CinemaManager}")]
public class ProductsController(ProductService products) : ControllerBase
{
    // GET /api/products — sản phẩm bán tại rạp của người đăng nhập
    [HttpGet]
    public async Task<ActionResult<List<ProductDto>>> Get()
    {
        if (User.GetCinemaId() is not int cinemaId) return Forbid();
        return await products.GetForCinemaAsync(cinemaId);
    }
}
