using CinemaPOS.Api.Data;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Controllers;

[ApiController]
[Route("api/movies")]
[Authorize]
public class MoviesController(AppDbContext db, TrailerStorage storage) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("{id:int}/trailer", Name = "MovieTrailer")]
    public async Task<IActionResult> Trailer(int id, CancellationToken cancellationToken)
    {
        var name = await db.Movies.Where(m => m.Id == id)
            .Select(m => m.TrailerFileName).SingleOrDefaultAsync(cancellationToken);
        if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name)
            || !name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            return NotFound();

        var path = Path.Combine(storage.DirectoryPath, name);
        return System.IO.File.Exists(path)
            ? PhysicalFile(path, "video/mp4", enableRangeProcessing: true)
            : NotFound();
    }

    // GET /api/movies
    [HttpGet]
    public async Task<List<MovieDto>> GetAll() =>
        await db.Movies
            .OrderBy(m => m.Title)
            .Select(m => new MovieDto(m.Id, m.Title, m.DurationMinutes, m.Format, m.AgeRating, m.Genre, m.Description, m.TrailerFileName != null))
            .ToListAsync();
}
