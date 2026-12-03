using CinemaPOS.Api.Controllers;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Tests;

public class TrailerTests
{
    [Fact]
    public async Task TrailerServesTheLinkedMovieFileWithSeeking()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();
        var movie = new Movie { TrailerFileName = "dem_khong_ngu_trailer.mp4" };
        var other = new Movie();
        db.AddRange(movie, other);
        await db.SaveChangesAsync();

        var movies = new MoviesController(db);
        var result = Assert.IsType<PhysicalFileResult>(await movies.Trailer(movie.Id, default));
        Assert.Equal(movie.TrailerFileName, Path.GetFileName(result.FileName));
        Assert.True(File.Exists(result.FileName));
        Assert.True(result.EnableRangeProcessing);
        Assert.IsType<NotFoundResult>(await movies.Trailer(other.Id, default));
    }
}
