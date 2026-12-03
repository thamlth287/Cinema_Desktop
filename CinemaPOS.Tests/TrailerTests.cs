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
        // Tự tạo file trailer tạm cạnh file chạy test, không phụ thuộc thư mục CinemaPOS.Data/Trailer
        var folder = Path.Combine(AppContext.BaseDirectory, "Trailer");
        Directory.CreateDirectory(folder);
        var fileName = $"test_{Guid.NewGuid():N}_trailer.mp4";
        await File.WriteAllBytesAsync(Path.Combine(folder, fileName), new byte[1024]);
        var movie = new Movie { TrailerFileName = fileName };
        var other = new Movie();
        db.AddRange(movie, other);
        await db.SaveChangesAsync();

        var movies = new MoviesController(db);
        var result = Assert.IsType<PhysicalFileResult>(await movies.Trailer(movie.Id, default));
        Assert.Equal(movie.TrailerFileName, Path.GetFileName(result.FileName));
        Assert.True(File.Exists(result.FileName));
        Assert.True(result.EnableRangeProcessing);
        Assert.IsType<NotFoundResult>(await movies.Trailer(other.Id, default));
        File.Delete(Path.Combine(folder, fileName));
    }
}
