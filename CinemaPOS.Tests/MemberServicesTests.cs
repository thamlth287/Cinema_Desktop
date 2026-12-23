using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace CinemaPOS.Tests;

public class MemberServicesTests
{
    private static MemberPointEntry Entry(int order, int amount, int day) => new()
    {
        OrderId = order == 0 ? null : order, Points = amount, CreatedAtUtc = DateTime.UnixEpoch.AddDays(day)
    };

    [Fact]
    public async Task WalletOnlyOffersOwnedLiveCodesAndActivatedCards()
    {
        await using var sql = new SqliteConnection("Data Source=:memory:");
        await sql.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(sql).Options);
        await db.Database.EnsureCreatedAsync();
        var now = DateTime.UtcNow;
        foreach (var code in new[] { "TVLIVE", "TVUSED", "TVPAST", "TVOTHER", "TVOFF" })
        {
            db.BenefitCodes.Add(new() { Code = code, Value = 10000, MaxUses = 1, IsActive = code != "TVOFF",
                UsedCount = code == "TVUSED" ? 1 : 0, ValidFromUtc = now.AddDays(-2),
                ValidToUtc = now.AddDays(code == "TVPAST" ? -1 : 1) });
            db.Activities.Add(new() { Kind = "Reward", State = "Voucher", MemberId = code == "TVOTHER" ? 2 : 1,
                Details = code + " · 10.000 đ" });
        }
        db.GiftCards.Add(new() { Id = 7, Code = "GC-LIVE", Balance = 50000, InitialValue = 50000, ExpiresAtUtc = now.AddDays(2) });
        db.Activities.Add(new() { Kind = "Gift", MemberId = 2, RecipientId = 1, State = "Đã kích hoạt", ReferenceId = 7 });
        await db.SaveChangesAsync();
        Assert.Equal(new[] { "TVLIVE", "GC-LIVE" }, (await MemberWallet.Options(db, 1, now)).Select(o => o.Code));
        Assert.Equal("TVOTHER", Assert.Single(await MemberWallet.Options(db, 2, now)).Code);
        Assert.Empty(await MemberWallet.Options(db, 1, now.AddDays(3)));
    }

    [Fact]
    public void UsesEarliestLotAndCarriesRefundDebt()
    {
        var history = new[] { Entry(1, 60, 1), Entry(2, 20, 2), Entry(0, -50, 3) };
        var lots = MemberWallet.Replay(history.Reverse(), 365);
        Assert.Equal(10, lots[0].Left);
        Assert.Equal(20, lots[1].Left);
        var remaining = MemberWallet.Replay([.. history, Entry(1, -60, 4), Entry(3, 40, 5)], 365);
        Assert.Equal(10, Assert.Single(remaining).Left);
    }

    [Fact]
    public void MembershipUsesConfiguredThresholds()
    {
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Membership:Gold"] = "100", ["Membership:Diamond"] = "200" }).Build();
        Assert.Equal(1m, MemberWallet.Tier(99, settings).Factor);
        Assert.Equal(1.5m, MemberWallet.Tier(100, settings).Factor);
        Assert.Equal(2m, MemberWallet.Tier(200, settings).Factor);
    }

    [Fact]
    public void SeatBlocksCannotCrossGapsRowsOrSplitCouples()
    {
        Seat[] seats = [new() { Row = "A", Number = 1 }, new() { Row = "A", Number = 3 },
            new() { Row = "B", Number = 4, CoupleGroup = 2 }, new() { Row = "B", Number = 5, CoupleGroup = 2 }];
        Assert.Empty(SeatQueue.Find(seats, 3));
        Assert.Equal("B", SeatQueue.Find(seats, 2)[0].Row);
        Assert.Empty(SeatQueue.Find(seats[2..], 1));
        seats[3].IsBlocked = true;
        Assert.Empty(SeatQueue.Find(seats, 2));
    }

    [Fact]
    public async Task ExpirationPostsOnceAndTransferredOrderIsPrivate()
    {
        await using var sql = new SqliteConnection("Data Source=:memory:");
        await sql.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(sql).Options);
        await db.Database.EnsureCreatedAsync();
        var member = new Member { Id = 1, Points = 10 };
        db.Members.Add(member);
        var entry = Entry(1, 10, 1);
        entry.MemberId = 1;
        db.MemberPointEntries.Add(entry);
        await db.SaveChangesAsync();
        for (int i = 0; i < 2; i++) await MemberWallet.Expire(db, member, DateTime.UnixEpoch.AddYears(2), 365);
        Assert.Equal(0, member.Points);
        Assert.Equal(1, await db.MemberPointEntries.CountAsync(e => e.Reason == "EXPIRE"));
        db.Orders.Add(new() { Id = 1, MemberId = 1, OrderCode = "ORD1" });
        db.Activities.Add(new() { Kind = "Transfer", State = "Đã nhận", MemberId = 1, RecipientId = 2, ReferenceId = 1 });
        await db.SaveChangesAsync();
        Assert.False(await db.CustomerOrders(Guid.NewGuid(), 1).AnyAsync());
        Assert.True(await db.CustomerOrders(Guid.NewGuid(), 2).AnyAsync());
        Assert.False(await db.CustomerOrders(Guid.NewGuid(), 3).AnyAsync());
    }
}
