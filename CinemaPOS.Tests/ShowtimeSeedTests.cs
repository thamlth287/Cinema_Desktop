using CinemaPOS.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Tests;

public sealed class ShowtimeSeedTests
{
    [Fact]
    public async Task StartupFillsSixWeeksOfShowtimesWithoutOverwritingExistingShowtimes()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await SeedData.InitializeAsync(db);

        var today = (DateTime.UtcNow + SeedData.VnOffset).Date - SeedData.VnOffset;
        for (var day = 1; day < 42; day++)
        {
            var start = today.AddDays(day);
            var shows = await db.Showtimes.Where(s => s.StartAt >= start && s.StartAt < start.AddDays(1)).ToListAsync();
            Assert.Equal(28, shows.Count);
            Assert.Equal(5, shows.Select(s => s.MovieId).Distinct().Count());
            foreach (var room in shows.GroupBy(s => s.RoomId))
            {
                var ordered = room.OrderBy(s => s.StartAt).ToArray();
                Assert.Equal(7, ordered.Length);
                for (var i = 1; i < ordered.Length; i++)
                    Assert.True(ordered[i].StartAt >= ordered[i - 1].EndAt.AddMinutes(15));
            }
        }

        var tomorrow = today.AddDays(1);
        var first = await db.Showtimes.Where(s => s.StartAt >= tomorrow).OrderBy(s => s.StartAt).FirstAsync();
        first.StartAt = first.StartAt.AddMinutes(5);
        first.EndAt = first.EndAt.AddMinutes(5);
        var missing = await db.Showtimes.FirstAsync(s => s.RoomId != first.RoomId && s.StartAt >= tomorrow);
        db.Showtimes.Remove(missing);
        await db.SaveChangesAsync();
        var expected = await db.Showtimes.OrderBy(s => s.Id).Select(s => new { s.Id, s.StartAt, s.EndAt }).ToListAsync();

        await SeedData.InitializeAsync(db);

        var after = await db.Showtimes.OrderBy(s => s.Id).Select(s => new { s.Id, s.StartAt, s.EndAt }).ToListAsync();
        Assert.Equal(expected, after.Take(expected.Count));
        var restored = Assert.Single(after.Skip(expected.Count));
        Assert.Equal(missing.StartAt, restored.StartAt);
        Assert.Equal(missing.EndAt, restored.EndAt);
    }
}
