using CinemaPOS.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Tests;

public sealed class ShowtimeSeedTests
{
    [Fact]
    public async Task StartupFillsDecemberAndJanuaryForEveryMovieAndCinemaWithoutOverwritingShowtimes()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await SeedData.InitializeAsync(db);

        var startUtc = new DateTime(2026, 12, 1) - SeedData.VnOffset;
        var endUtc = new DateTime(2027, 2, 1) - SeedData.VnOffset;
        var cinemaIds = await db.Cinemas.Select(c => c.Id).ToArrayAsync();
        var movieIds = await db.Movies.Select(m => m.Id).ToArrayAsync();
        var schedule = await db.Showtimes.Where(s => s.StartAt >= startUtc && s.StartAt < endUtc).ToListAsync();
        for (var day = startUtc; day < endUtc; day = day.AddDays(1))
        {
            var shows = schedule.Where(s => s.StartAt >= day && s.StartAt < day.AddDays(1)).ToArray();
            foreach (var cinemaId in cinemaIds)
            foreach (var movieId in movieIds)
                Assert.InRange(shows.Count(s => s.CinemaId == cinemaId && s.MovieId == movieId), 2, 3);
        }
        foreach (var room in schedule.GroupBy(s => s.RoomId))
        {
            var ordered = room.OrderBy(s => s.StartAt).ToArray();
            for (var i = 1; i < ordered.Length; i++)
                Assert.True(ordered[i].StartAt >= ordered[i - 1].EndAt.AddMinutes(15));
        }

        var first = schedule.OrderBy(s => s.StartAt).First();
        first.StartAt = first.StartAt.AddMinutes(5);
        first.EndAt = first.EndAt.AddMinutes(5);
        var missing = schedule.First(s => s.StartAt == first.StartAt.AddMinutes(-5) && s.RoomId != first.RoomId);
        db.Showtimes.Remove(missing);
        await db.SaveChangesAsync();
        var expected = await db.Showtimes.Where(s => s.StartAt >= startUtc && s.StartAt < endUtc)
            .OrderBy(s => s.Id).Select(s => new { s.Id, s.CinemaId, s.MovieId, s.StartAt, s.EndAt }).ToListAsync();

        await SeedData.InitializeAsync(db);

        var after = await db.Showtimes.Where(s => s.StartAt >= startUtc && s.StartAt < endUtc)
            .OrderBy(s => s.Id).Select(s => new { s.Id, s.CinemaId, s.MovieId, s.StartAt, s.EndAt }).ToListAsync();
        Assert.Equal(expected, after.Take(expected.Count));
        var restored = Assert.Single(after.Skip(expected.Count));
        Assert.Equal(missing.CinemaId, restored.CinemaId);
        Assert.Equal(missing.MovieId, restored.MovieId);
        Assert.InRange(restored.StartAt, startUtc, startUtc.AddDays(1).AddTicks(-1));
    }
}
