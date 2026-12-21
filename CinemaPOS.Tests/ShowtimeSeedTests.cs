using CinemaPOS.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Tests;

public sealed class ShowtimeSeedTests
{
    [Fact]
    public async Task StartupFillsCurrentAndNextMonthForEveryMovieAndCinemaWithoutOverwritingShowtimes()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await SeedData.InitializeAsync(db, seedDemo: false);
        Assert.False(await db.Showtimes.AnyAsync());
        Assert.False(await db.Cinemas.AnyAsync());
        await SeedData.InitializeAsync(db);

        var today = (DateTime.UtcNow + SeedData.VnOffset).Date;
        var start = new DateTime(today.Year, today.Month, 1);
        var startUtc = start - SeedData.VnOffset;
        var endUtc = start.AddMonths(2) - SeedData.VnOffset;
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
        var cauGiay = await db.Cinemas.Include(c => c.Rooms).ThenInclude(r => r.Seats).SingleAsync(c => c.Code == "HN02");
        cauGiay.IsDemo = true;
        var emptyRoom = cauGiay.Rooms.OrderBy(r => r.Id).First();
        db.Seats.RemoveRange(emptyRoom.Seats);
        var existingSeat = cauGiay.Rooms.OrderBy(r => r.Id).Skip(1).First().Seats.First();
        existingSeat.IsBlocked = true;
        await db.SaveChangesAsync();
        var expected = await db.Showtimes.Where(s => s.StartAt >= startUtc && s.StartAt < endUtc)
            .OrderBy(s => s.Id).Select(s => new { s.Id, s.CinemaId, s.MovieId, s.StartAt, s.EndAt }).ToListAsync();

        await SeedData.InitializeAsync(db);

        Assert.False(cauGiay.IsDemo);
        Assert.Equal(96, await db.Seats.CountAsync(s => s.RoomId == emptyRoom.Id));
        Assert.True(await db.Seats.Where(s => s.Id == existingSeat.Id).Select(s => s.IsBlocked).SingleAsync());
        var after = await db.Showtimes.Where(s => s.StartAt >= startUtc && s.StartAt < endUtc)
            .OrderBy(s => s.Id).Select(s => new { s.Id, s.CinemaId, s.MovieId, s.StartAt, s.EndAt }).ToListAsync();
        Assert.Equal(expected, after.Take(expected.Count));
        var restored = Assert.Single(after.Skip(expected.Count));
        Assert.Equal(missing.CinemaId, restored.CinemaId);
        Assert.Equal(missing.MovieId, restored.MovieId);
        Assert.InRange(restored.StartAt, startUtc, startUtc.AddDays(1).AddTicks(-1));
    }
}
