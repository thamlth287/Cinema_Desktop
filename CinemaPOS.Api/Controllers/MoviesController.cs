using CinemaPOS.Api.Data;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Controllers;

[ApiController]
[Route("api/movies")]
[Authorize]
public class MoviesController(AppDbContext db) : ControllerBase
{
    // GET /api/movies
    [HttpGet]
    public async Task<List<MovieDto>> GetAll() =>
        await db.Movies
            .OrderBy(m => m.Title)
            .Select(m => new MovieDto(m.Id, m.Title, m.DurationMinutes, m.Format, m.AgeRating, m.Genre, m.Description))
            .ToListAsync();
}
