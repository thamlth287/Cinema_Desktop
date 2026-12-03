using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CinemaPOS.Tests;

public class PickupTests : IAsyncLifetime
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"cinema-{Guid.NewGuid():N}.db");
    private readonly PosOperator _actor = new(1, 2, 3);
    private AppDbContext Open() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseSqlite($"Data Source={_file};Pooling=False").Options);

    private static PickupService Service(AppDbContext db)
    {
        var pricing = new PricingService(db, Options.Create(new PosRules()));
        return new(db, new CheckoutService(db, pricing, new BenefitService(db, pricing)));
    }

    public async Task InitializeAsync()
    {
        await using var db = Open();
        await db.Database.EnsureCreatedAsync();
        var cinema = new Cinema { Id = 1, Code = "HN", Name = "Rạp", Region = new Region() };
        var room = new Room { Name = "Phòng 1", Cinema = cinema };
        var seat = new Seat { Row = "E", Number = 2 };
        var show = new Showtime { CinemaId = cinema.Id, Movie = new Movie { Title = "Phim" }, Room = room };
        var type = new TicketType { Code = "ADULT", Name = "Adult" };
        db.AddRange(show, type);
        var popcorn = new Product { Code = "BAP", Name = "Bắp" };
        var drink = new Product { Code = "NUOC", Name = "Nước" };
        db.AddRange(popcorn, drink);
        await db.SaveChangesAsync();
        seat.RoomId = room.Id;
        db.Add(seat);
        var combo = new Product { Code = "COMBO", Name = "Combo", IsCombo = true,
            ComboItems = [new() { ProductId = popcorn.Id, Quantity = 1 }, new() { ProductId = drink.Id, Quantity = 2 }] };
        db.Add(combo);
        foreach (var p in new[] { popcorn, drink })
            db.ProductStocks.Add(new() { CinemaId = 1, ProductId = p.Id, Quantity = 8 });
        await db.SaveChangesAsync();
        var order = new Order { OrderCode = "ORDER", CinemaId = cinema.Id, IdempotencyKey = Guid.NewGuid(),
            GrossAmount = 120000, NetAmount = 120000, TicketAmount = 80000, ProductAmount = 40000 };
        var item = new OrderItem { Kind = OrderItemKind.Ticket, Quantity = 1, Description = "Phim",
            ShowtimeId = show.Id, TicketTypeId = type.Id, UnitPrice = 80000, LineTotal = 80000 };
        order.Items.Add(item);
        order.Items.Add(new() { Kind = OrderItemKind.Product, ProductId = combo.Id, Description = "Combo", Quantity = 2,
            UnitPrice = 20000, LineTotal = 40000 });
        order.Tickets.Add(new Ticket { TicketCode = "TICKET", OrderItem = item, ShowtimeId = show.Id, TicketTypeId = type.Id,
            Seats = [new() { ShowtimeId = show.Id, SeatId = seat.Id }] });
        order.Payments.Add(new() { Amount = order.NetAmount, Method = "QR" });
        db.OnlineBookings.Add(new() { BookingCode = "BOOK", Order = order });
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync()
    {
        File.Delete(_file);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task RefundRechecksTicketAtApprovalAndRestoresOnlyUndeliveredStock()
    {
        await using var db = Open();
        await db.OnlineBookings.ExecuteUpdateAsync(u => u.SetProperty(b => b.StockDeductedAtCheckout, true));
        var service = new RefundService(db, Microsoft.Extensions.Options.Options.Create(new PosRules { RefundApprovalThreshold = 0 }));
        await service.RequestAsync(_actor, new("ORDER", "Hoàn vé và combo"));
        var id = await db.Refunds.Select(r => r.Id).SingleAsync();
        await db.Tickets.ExecuteUpdateAsync(u => u.SetProperty(t => t.CheckedInAtUtc, DateTime.UtcNow));
        await Assert.ThrowsAsync<CheckoutException>(() => service.DecideAsync(1, 4, id, true));
        Assert.Equal("Pending", await db.Refunds.Select(r => r.Status).SingleAsync());
        await db.Tickets.ExecuteUpdateAsync(u => u.SetProperty(t => t.CheckedInAtUtc, (DateTime?)null));
        await service.DecideAsync(1, 4, id, true);
        Assert.False(await db.TicketSeats.Select(t => t.IsActive).SingleAsync());
        Assert.Equal(TicketStatus.Refunded, await db.Tickets.Select(t => t.Status).SingleAsync());
        Assert.Equal(new[] { 10, 12 }, await db.ProductStocks.OrderBy(s => s.Product.Code).Select(s => s.Quantity).ToArrayAsync());
        await Assert.ThrowsAsync<CheckoutException>(() => Service(db).CollectAsync(_actor, "BOOK", false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcurrentScansGrantEachEntitlementOnce(bool tickets)
    {
        async Task<bool> ScanAsync()
        {
            await using var db = Open();
            try { await Service(db).CollectAsync(_actor, "BOOK", tickets); return true; }
            catch (CheckoutException) { return false; }
        }

        var attempts = await Task.WhenAll(Task.Run(ScanAsync), Task.Run(ScanAsync));
        Assert.Single(attempts, success => success);
        await using var verify = Open();
        await Service(verify).CollectAsync(_actor, "BOOK", !tickets);
        var booking = await verify.OnlineBookings.SingleAsync();
        Assert.NotNull(booking.TicketsCollectedAtUtc);
        Assert.NotNull(booking.ProductsCollectedAtUtc);
        Assert.Equal(new[] { 6, 4 }, await verify.ProductStocks.OrderBy(s => s.Product.Code).Select(s => s.Quantity).ToArrayAsync());
        Assert.Equal(2, await verify.AuditLogs.CountAsync());
        Assert.Equal(120000m, (await verify.Orders.SingleAsync()).NetAmount);
        Assert.Single(await verify.Tickets.ToListAsync());
        Assert.Single(await verify.Payments.ToListAsync());
    }

    [Fact]
    public async Task StockShortageRollsBackDeliveryAndAllowsRetry()
    {
        await using var db = Open();
        var drink = await db.ProductStocks.Include(s => s.Product).SingleAsync(s => s.Product.Code == "NUOC");
        drink.Quantity = 1;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<CheckoutException>(() => Service(db).CollectAsync(_actor, "BOOK", false));
        Assert.Null((await db.OnlineBookings.SingleAsync()).ProductsCollectedAtUtc);
        Assert.Equal(8, await db.ProductStocks.Where(s => s.Product.Code == "BAP").Select(s => s.Quantity).SingleAsync());
        Assert.False(await db.AuditLogs.AnyAsync());
        drink.Quantity = 4;
        await db.SaveChangesAsync();
        await Service(db).CollectAsync(_actor, "BOOK", false);
        Assert.Equal(0, await db.ProductStocks.Where(s => s.Product.Code == "NUOC").Select(s => s.Quantity).SingleAsync());
    }

    [Theory]
    [InlineData("BOOK")]
    [InlineData("ORDER")]
    [InlineData("TICKET")]
    public async Task LookupShowsTicketAndPickupStatusWithoutRedeeming(string code)
    {
        await using var db = Open();
        var lookup = await Service(db).LookupAsync(1, code);
        Assert.NotNull(lookup);
        Assert.Equal("Paid", lookup.OrderStatus);
        Assert.Equal("E2", Assert.Single(lookup.Receipt.Tickets).Seats);
        Assert.Equal("Valid", Assert.Single(lookup.TicketStates).Status);
        Assert.Equal(2, Assert.Single(lookup.Products).Quantity);
        Assert.Null(lookup.TicketsCollectedAtUtc);
        Assert.Null(lookup.ProductsCollectedAtUtc);
        Assert.False(await db.AuditLogs.AnyAsync());
        Assert.Null(await Service(db).LookupAsync(2, code));
    }

    [Fact]
    public async Task ReprintRequiresFirstPickupAndRecordsOperatorForEachCopy()
    {
        await using var db = Open();
        var service = Service(db);
        await Assert.ThrowsAsync<CheckoutException>(() => service.AuthorizeReprintAsync(_actor, "ORDER"));
        await service.CollectAsync(_actor, "BOOK", true);
        await service.AuthorizeReprintAsync(_actor, "ORDER");
        await service.AuthorizeReprintAsync(_actor, "ORDER");
        var logs = await db.AuditLogs.Where(a => a.Action == "Reprint").ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.All(logs, l => {
            Assert.Equal(_actor.EmployeeId, l.EmployeeId);
            Assert.Equal(_actor.TerminalId, l.TerminalId);
            Assert.Equal(_actor.CinemaId, l.CinemaId);
            Assert.NotEqual(default, l.CreatedAtUtc);
        });
        Assert.Equal(8, await db.ProductStocks.MinAsync(s => s.Quantity));
        Assert.Single(await db.Tickets.ToListAsync());
    }

    [Fact]
    public async Task ExistingPosOrderAllowsLookupAndReprintButNoOnlineRedemption()
    {
        await using var db = Open();
        await db.OnlineBookings.ExecuteDeleteAsync();
        var lookup = await Service(db).LookupAsync(1, "TICKET");
        Assert.NotNull(lookup);
        Assert.Null(lookup.BookingCode);
        await Service(db).AuthorizeReprintAsync(_actor, "ORDER");
        await Assert.ThrowsAsync<CheckoutException>(() => Service(db).CollectAsync(_actor, "ORDER", true));
    }

    [Theory]
    [InlineData(2, "Paid")]
    [InlineData(1, "Refunded")]
    [InlineData(1, "Pending")]
    public async Task OtherCinemaOrIneligibleStatusCannotRedeemOrReprint(int cinemaId, string status)
    {
        await using var db = Open();
        await db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, status));
        var actor = _actor with { CinemaId = cinemaId };
        var service = Service(db);
        await Assert.ThrowsAsync<CheckoutException>(() => service.CollectAsync(actor, "BOOK", true));
        await Assert.ThrowsAsync<CheckoutException>(() => service.CollectAsync(actor, "BOOK", false));
        await Assert.ThrowsAsync<CheckoutException>(() => service.AuthorizeReprintAsync(actor, "ORDER"));
        Assert.False(await db.AuditLogs.AnyAsync());
    }
}
