using System.Security.Claims;
using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Controllers;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace CinemaPOS.Tests;

// Kiểm thử lõi POS trên SQLite (không cần SQL Server): TC-03, TC-04, TC-06, TC-07, TC-08, POS-18,
// Refund theo hạn mức (3.7), bán Gift Card hạch toán riêng (6.3) và thống kê đánh giá khu vực.
public sealed class PosCoreTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private AppDbContext _db = null!;
    private Cinema _cinema = null!;
    private Showtime _show = null!;
    private PosTerminal _terminal = null!;
    private Employee _staff = null!;
    private TicketType _adult = null!, _couple = null!;
    private Seat[] _standard = null!, _coupleSeats = null!;
    private Product _popcorn = null!, _drink = null!, _combo = null!;
    private static readonly IOptions<PosRules> Rules = Options.Create(new PosRules { RefundApprovalThreshold = 200_000 });

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        var region = new Region { Name = "Hà Nội" };
        _cinema = new Cinema { Code = "HN01", Name = "Rạp A", Region = region };
        var room = new Room { Name = "P1", Cinema = _cinema };
        _standard = Enumerable.Range(1, 4).Select(n => new Seat { Row = "E", Number = n }).ToArray();
        _coupleSeats = [new Seat { Row = "F", Number = 1, SeatType = "Couple", CoupleGroup = 1 },
                        new Seat { Row = "F", Number = 2, SeatType = "Couple", CoupleGroup = 1 }];
        room.Seats.AddRange(_standard.Concat(_coupleSeats));
        var movie = new Movie { Title = "Phim A", Format = "2D", DurationMinutes = 100 };
        _terminal = new PosTerminal { Code = "POS-01", Name = "Quầy 1", Cinema = _cinema };
        _staff = new Employee { Code = "NV01", FullName = "Nhân viên", Role = Roles.Staff, Cinema = _cinema };
        _adult = new TicketType { Code = "ADULT", Name = "Adult" };
        _couple = new TicketType { Code = "COUPLE", Name = "Couple", IsCouple = true };
        _popcorn = new Product { Code = "BAP", Name = "Bắp", Category = "Bắp", Price = 50_000 };
        _drink = new Product { Code = "NUOC", Name = "Nước", Category = "Nước", Price = 30_000 };
        _db.AddRange(region, _cinema, room, movie, _terminal, _staff, _adult, _couple, _popcorn, _drink);
        await _db.SaveChangesAsync();
        _combo = new Product { Code = "COMBO", Name = "Combo Couple", Category = "Combo", Price = 90_000, IsCombo = true,
            ComboItems = [new() { ProductId = _popcorn.Id, Quantity = 1 }, new() { ProductId = _drink.Id, Quantity = 2 }] };
        _db.Add(_combo);
        _db.ProductStocks.AddRange(new ProductStock { CinemaId = _cinema.Id, ProductId = _popcorn.Id, Quantity = 10 },
            new ProductStock { CinemaId = _cinema.Id, ProductId = _drink.Id, Quantity = 10 });
        foreach (var day in new[] { DayTypes.Weekday, DayTypes.Weekend })
            _db.TicketPrices.AddRange(
                new TicketPrice { CinemaId = _cinema.Id, TicketTypeId = _adult.Id, SeatType = "Standard", DayType = day, Price = 80_000 },
                new TicketPrice { CinemaId = _cinema.Id, TicketTypeId = _couple.Id, SeatType = "Couple", DayType = day, Price = 150_000 });
        var start = DateTime.UtcNow.AddHours(3);
        _show = new Showtime { CinemaId = _cinema.Id, MovieId = movie.Id, RoomId = room.Id, StartAt = start, EndAt = start.AddMinutes(100) };
        _db.Add(_show);
        _db.GiftCards.Add(new GiftCard { Code = "GC100K", InitialValue = 100_000, Balance = 100_000, ExpiresAtUtc = DateTime.UtcNow.AddYears(1) });
        _db.BenefitCodes.Add(new BenefitCode { Code = "KMHETHAN", BenefitType = BenefitTypes.Coupon, Name = "Hết hạn",
            DiscountKind = DiscountKinds.Amount, Value = 10_000, ValidFromUtc = DateTime.UtcNow.AddDays(-10), ValidToUtc = DateTime.UtcNow.AddDays(-1) });
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task WaitlistOffersTheSameBlockOnlyAfterExpiry()
    {
        var first = new MemberActivity { Kind = "Wait", State = "Đang chờ", ReferenceId = _show.Id,
            MemberId = 10, Quantity = 4, UntilUtc = _show.StartAt, CreatedUtc = DateTime.UtcNow.AddMinutes(-2) };
        var second = new MemberActivity { Kind = "Wait", State = "Đang chờ", ReferenceId = _show.Id,
            MemberId = 11, Quantity = 4, UntilUtc = _show.StartAt, CreatedUtc = DateTime.UtcNow.AddMinutes(-1) };
        _db.Activities.AddRange(first, second);
        await _db.SaveChangesAsync();
        await SeatQueue.Run(_db, 5, default);
        Assert.Equal(4, await _db.SeatHolds.CountAsync(h => h.CartId == first.Token));
        Assert.False(await _db.SeatHolds.AnyAsync(h => h.CartId == second.Token));
        var past = DateTime.UtcNow.AddMinutes(-1);
        await _db.SeatHolds.ExecuteUpdateAsync(u => u.SetProperty(h => h.ExpiresAtUtc, past));
        await _db.Activities.Where(a => a.Id == first.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.UntilUtc, past));
        await SeatQueue.Run(_db, 5, default);
        Assert.Equal(4, await _db.SeatHolds.CountAsync(h => h.CartId == second.Token));
        Assert.Equal(2, await _db.Activities.CountAsync(a => a.Kind == "Notice"));
    }

    [Fact]
    public async Task MemberCardIsBoundToRecipientAndRetryDoesNotChargeOrEarnTwice()
    {
        var owner = new Member { Code = "TVA", Phone = "0900000001", FullName = "An" };
        var other = new Member { Code = "TVB", Phone = "0900000002", FullName = "Bình" };
        var card = new GiftCard { Code = "GC-ONLINE", Balance = 100000, InitialValue = 100000, ExpiresAtUtc = DateTime.UtcNow.AddDays(5) };
        _db.AddRange(owner, other, card);
        await _db.SaveChangesAsync();
        _db.Activities.Add(new() { MemberId = other.Id, RecipientId = owner.Id, Kind = "Gift",
            State = "Đã kích hoạt", ReferenceId = card.Id });
        await _db.SaveChangesAsync();
        var request = new CheckoutRequest(Guid.NewGuid(), Guid.NewGuid(), [], [new(_combo.Id, 1)],
            [new(PaymentMethods.GiftCard, 50000, null, card.Code), new(PaymentMethods.QR, 40000, null, "DEMO-OK")], owner.Id);
        var service = Checkout();
        await Assert.ThrowsAsync<CheckoutException>(() => service.CheckoutOnlineAsync(_cinema.Id, request with { MemberId = other.Id }));
        Assert.Equal(100000m, await _db.GiftCards.Where(g => g.Id == card.Id).Select(g => g.Balance).SingleAsync());
        var paid = await service.CheckoutOnlineAsync(_cinema.Id, request);
        Assert.Equal(paid.OrderId, (await service.CheckoutOnlineAsync(_cinema.Id, request)).OrderId);
        Assert.Equal(50000m, await _db.GiftCards.Where(g => g.Id == card.Id).Select(g => g.Balance).SingleAsync());
        Assert.Equal(9, await _db.MemberPointEntries.Where(e => e.OrderId == paid.OrderId).Select(e => e.Points).SingleAsync());
    }

    [Fact]
    public async Task InsufficientStockRollsBackGiftCardDebit()
    {
        await _db.ProductStocks.Where(s => s.ProductId == _drink.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.Quantity, 0));
        await Assert.ThrowsAsync<CheckoutException>(() => PayAsync(Guid.NewGuid(), [], [new(_combo.Id, 1)],
            [new(PaymentMethods.GiftCard, 90000, null, "GC100K")]));
        Assert.False(await _db.Orders.AnyAsync());
        Assert.Equal(100000m, await _db.GiftCards.Select(g => g.Balance).SingleAsync());
        Assert.Equal(10, await _db.ProductStocks.Where(s => s.ProductId == _popcorn.Id).Select(s => s.Quantity).SingleAsync());
    }

    [Fact]
    public async Task InvalidPaymentAndSeatRequestsCannotConsumeHolds()
    {
        var cart = await HoldAsync(_standard[0]);
        List<CheckoutTicketLine> tickets = [new(_show.Id, _adult.Id, [_standard[0].Id])];
        await Assert.ThrowsAsync<CheckoutException>(() => PayAsync(cart, tickets, [], [new("Unknown", 80000, null, null)]));
        await Assert.ThrowsAsync<CheckoutException>(() => PayAsync(cart, tickets, [], [new(PaymentMethods.Cash, 79999, null, null)]));
        await Assert.ThrowsAsync<CheckoutException>(() => PayAsync(cart, tickets, [], [new(PaymentMethods.GiftCard, 80000, null, null)]));
        await Assert.ThrowsAsync<CheckoutException>(() => PayAsync(cart, [tickets[0], tickets[0]], [], []));
        await Assert.ThrowsAsync<CheckoutException>(() => PayAsync(cart, [new(_show.Id, _adult.Id, [-1])], [], []));
        Assert.True(await _db.SeatHolds.AnyAsync(h => h.CartId == cart));
        Assert.False(await _db.Orders.AnyAsync());
    }

    public async Task DisposeAsync() { await _db.DisposeAsync(); await _connection.DisposeAsync(); }

    private SeatHoldService Holds => new(_db, Rules, new ConfigurationBuilder().Build());
    private CheckoutService Checkout()
    {
        var pricing = new PricingService(_db, Rules);
        return new CheckoutService(_db, pricing, new BenefitService(_db, pricing));
    }

    private async Task<Guid> HoldAsync(params Seat[] seats)
    {
        var cart = Guid.NewGuid();
        var result = await Holds.HoldAsync(_cinema.Id, _terminal.Id, _staff.Id, new HoldRequest(_show.Id, cart, seats.Select(s => s.Id).ToList()));
        Assert.True(result.Success, result.Message);
        return cart;
    }

    private Task<CheckoutResultDto> PayAsync(Guid cart, List<CheckoutTicketLine> tickets, List<CheckoutProductLine> products,
        List<PaymentInput> payments, string? benefit = null, Guid? key = null) =>
        Checkout().CheckoutAsync(_cinema.Id, _terminal.Id, _staff.Id,
            new CheckoutRequest(key ?? Guid.NewGuid(), cart, tickets, products, payments, null, benefit));

    [Fact]
    public async Task TC04_TwoTerminalsCannotHoldTheSameSeat()
    {
        await HoldAsync(_standard[0]);
        var second = await Holds.HoldAsync(_cinema.Id, _terminal.Id, _staff.Id, new HoldRequest(_show.Id, Guid.NewGuid(), [_standard[0].Id]));
        Assert.False(second.Success);
    }

    [Fact]
    public async Task TC06_TicketsAndComboAreOneOrderWithCorrectTotalsAndStock()
    {
        var cart = await HoldAsync(_standard[0], _standard[1]);
        var result = await PayAsync(cart,
            [new(_show.Id, _adult.Id, [_standard[0].Id]), new(_show.Id, _adult.Id, [_standard[1].Id])],
            [new(_combo.Id, 1)], [new(PaymentMethods.Cash, 250_000, 300_000, null)]);

        Assert.Equal(250_000, result.NetAmount);
        Assert.Equal(50_000, result.ChangeAmount);
        Assert.Equal(2, result.Tickets.Count);
        var order = await _db.Orders.AsNoTracking().SingleAsync();
        Assert.Equal((160_000m, 90_000m, "POS"), (order.TicketAmount, order.ProductAmount, order.Channel));
        var stock = await _db.ProductStocks.AsNoTracking().ToDictionaryAsync(s => s.ProductId, s => s.Quantity);
        Assert.Equal(9, stock[_popcorn.Id]);
        Assert.Equal(8, stock[_drink.Id]);
        Assert.False(await _db.SeatHolds.AnyAsync());                         // ghế chuyển sang đã bán
        Assert.Equal(2, await _db.TicketSeats.CountAsync(t => t.IsActive));
    }

    [Fact]
    public async Task TC03_CoupleTicketsMustCoverExactlyOnePair()
    {
        var cart = await HoldAsync(_coupleSeats[0], _coupleSeats[1]);
        await Assert.ThrowsAsync<CheckoutException>(() => PayAsync(cart, [new(_show.Id, _couple.Id, [_coupleSeats[0].Id])], [],
            [new(PaymentMethods.Cash, 150_000, null, null)]));
        await Assert.ThrowsAsync<CheckoutException>(() => PayAsync(cart, [new(_show.Id, _adult.Id, [_coupleSeats[0].Id])], [],
            [new(PaymentMethods.Cash, 80_000, null, null)]));
        var ok = await PayAsync(cart, [new(_show.Id, _couple.Id, [_coupleSeats[0].Id, _coupleSeats[1].Id])], [],
            [new(PaymentMethods.Cash, 150_000, null, null)]);
        Assert.Equal(150_000, ok.NetAmount);
    }

    [Fact]
    public async Task TC07_GiftCardPlusCashNeverOverdrawsTheCard()
    {
        var cart = await HoldAsync(_standard[0], _standard[1]);
        List<CheckoutTicketLine> tickets = [new(_show.Id, _adult.Id, [_standard[0].Id]), new(_show.Id, _adult.Id, [_standard[1].Id])];
        await Assert.ThrowsAsync<CheckoutException>(() => PayAsync(cart, tickets, [],
            [new(PaymentMethods.GiftCard, 160_000, null, "GC100K")]));             // vượt số dư
        var result = await PayAsync(cart, tickets, [],
            [new(PaymentMethods.GiftCard, 100_000, null, "gc100k"), new(PaymentMethods.Cash, 60_000, 100_000, null)]);
        Assert.Equal(40_000, result.ChangeAmount);
        Assert.Equal(0, await _db.GiftCards.Where(g => g.Code == "GC100K").Select(g => g.Balance).SingleAsync());
    }

    [Fact]
    public async Task TC08_ExpiredCodesAndUnconfirmedQrAreRejected()
    {
        var cart = await HoldAsync(_standard[0]);
        List<CheckoutTicketLine> tickets = [new(_show.Id, _adult.Id, [_standard[0].Id])];
        var expired = await Assert.ThrowsAsync<CheckoutException>(() => PayAsync(cart, tickets, [],
            [new(PaymentMethods.Cash, 70_000, null, null)], "KMHETHAN"));
        Assert.Contains("hết hạn", expired.Message);
        // QR chỉ được ghi nhận khi đã có mã tham chiếu "callback thành công" mô phỏng
        await Assert.ThrowsAsync<CheckoutException>(() => PayAsync(cart, tickets, [], [new(PaymentMethods.QR, 80_000, null, null)]));
        Assert.False(await _db.Orders.AnyAsync());
    }

    [Fact]
    public async Task POS18_SameIdempotencyKeyNeverChargesTwice()
    {
        var cart = await HoldAsync(_standard[0]);
        var key = Guid.NewGuid();
        List<CheckoutTicketLine> tickets = [new(_show.Id, _adult.Id, [_standard[0].Id])];
        var first = await PayAsync(cart, tickets, [], [new(PaymentMethods.Cash, 80_000, null, null)], key: key);
        _db.ChangeTracker.Clear();
        var retry = await PayAsync(cart, tickets, [], [new(PaymentMethods.Cash, 80_000, null, null)], key: key);
        Assert.Equal(first.OrderCode, retry.OrderCode);
        Assert.Equal(1, await _db.Orders.CountAsync());
    }

    [Theory]
    [InlineData(1, true)]    // 80.000 đ ≤ hạn mức 200.000 đ → hoàn ngay
    [InlineData(3, false)]   // 240.000 đ > hạn mức → chờ quản lý duyệt
    public async Task RefundsUnderTheThresholdAreApprovedAtTheCounter(int tickets, bool auto)
    {
        var seats = _standard.Take(tickets).ToArray();
        var cart = await HoldAsync(seats);
        var order = await PayAsync(cart, seats.Select(s => new CheckoutTicketLine(_show.Id, _adult.Id, [s.Id])).ToList(), [],
            [new(PaymentMethods.Cash, 80_000 * tickets, null, null)]);
        _db.ChangeTracker.Clear();

        var result = await new RefundService(_db, Rules).RequestAsync(new(_cinema.Id, _terminal.Id, _staff.Id), new(order.OrderCode, "Khách đổi ý"));
        Assert.Equal(auto, result.AutoApproved);
        Assert.Equal(auto ? "Approved" : "Pending", await _db.Refunds.Select(r => r.Status).SingleAsync());
        Assert.Equal(auto ? OrderStatus.Refunded : OrderStatus.Paid, await _db.Orders.Select(o => o.Status).SingleAsync());
        Assert.Equal(auto, await _db.AuditLogs.AnyAsync(a => a.Action == "RefundAutoApproved"));
        Assert.Equal(auto ? 0 : tickets, await _db.TicketSeats.CountAsync(t => t.IsActive));
    }

    [Fact]
    public async Task SmallRefundThatCannotBeAutoApprovedStaysPendingForTheManager()
    {
        var cart = await HoldAsync(_standard[0]);
        var order = await PayAsync(cart, [new(_show.Id, _adult.Id, [_standard[0].Id])], [], [new(PaymentMethods.Cash, 80_000, null, null)]);
        await _db.Tickets.ExecuteUpdateAsync(u => u.SetProperty(t => t.CheckedInAtUtc, DateTime.UtcNow));   // khách đã vào rạp
        _db.ChangeTracker.Clear();

        var result = await new RefundService(_db, Rules).RequestAsync(new(_cinema.Id, _terminal.Id, _staff.Id), new(order.OrderCode, "Khách đổi ý"));
        Assert.False(result.AutoApproved);
        Assert.Equal("Pending", await _db.Refunds.Select(r => r.Status).SingleAsync());
        Assert.Equal(OrderStatus.Paid, await _db.Orders.Select(o => o.Status).SingleAsync());
    }

    [Fact]
    public async Task VoucherPreviewUsesBranchPricesAndRejectsMissingProducts()
    {
        var benefits = new BenefitService(_db, new PricingService(_db, Rules));
        var lines = await benefits.PriceCartAsync(_cinema.Id,
            [new(_show.Id, _adult.Id, [_standard[0].Id])], [new(_combo.Id, 2), new(_drink.Id, 0)]);
        Assert.Equal(new decimal[] { 80000, 180000 }, lines.Select(l => l.LineTotal));
        await Assert.ThrowsAsync<BenefitException>(() => benefits.PriceCartAsync(_cinema.Id, [], [new(-1, 1)]));
        await Assert.ThrowsAsync<BenefitException>(() => benefits.PriceCartAsync(_cinema.Id,
            [new(-1, _adult.Id, [_standard[0].Id])], []));
    }

    [Fact]
    public void VoucherRespectsTargetsLimitsAndAllocation()
    {
        var service = new BenefitService(_db, new PricingService(_db, Rules));
        List<PricedLine> cart = [new("Ticket", 1, null, 1, 80000), new("Product", null, 2, 3, 30000),
            new("Product", null, 3, 1, 50000)];
        var code = new BenefitCode { DiscountKind = DiscountKinds.FreeItem, AppliesTo = BenefitTargets.Product };
        var free = service.Calculate(code, cart);
        Assert.Equal(50000m, free.Discount);
        Assert.Equal(2, Assert.Single(free.TargetIndexes));
        code.ProductId = 77;
        Assert.Throws<BenefitException>(() => service.Calculate(code, cart));
        code.AppliesTo = BenefitTargets.Ticket;
        code.TicketTypeId = 2;
        Assert.Throws<BenefitException>(() => service.Calculate(code, cart));
        code.TicketTypeId = 1;
        code.DiscountKind = DiscountKinds.Amount;
        code.Value = 100000;
        Assert.Equal(80000m, service.Calculate(code, cart).Discount);
        code.AppliesTo = BenefitTargets.Order;
        Assert.Throws<BenefitException>(() => service.Calculate(code, []));
        code.MinOrderAmount = 220001;
        Assert.Throws<BenefitException>(() => service.Calculate(code, cart));
        code.MinOrderAmount = 220000;
        code.DiscountKind = DiscountKinds.Percent;
        code.Value = 20;
        code.MaxDiscount = 33333;
        var capped = service.Calculate(code, cart);
        Assert.Equal(33333m, capped.Discount);
        Assert.Equal(capped.Discount, BenefitService.Allocate(capped.Discount, cart, capped.TargetIndexes).Sum());
        code.DiscountKind = "unknown";
        Assert.Throws<BenefitException>(() => service.Calculate(code, cart));
    }

    private BenefitsController GiftCards() => new(_db, new BenefitService(_db, new PricingService(_db, Rules)))
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(AppClaims.CinemaId, _cinema.Id.ToString()), new Claim(AppClaims.EmployeeId, _staff.Id.ToString()),
            new Claim(AppClaims.TerminalId, _terminal.Id.ToString()),
        ], "test")) } },
    };

    [Fact]
    public async Task GiftCardSalesAreBookedSeparatelyFromRevenueAndAreIdempotent()
    {
        var key = Guid.NewGuid();
        var sold = (await GiftCards().Sell(new SellGiftCardRequest(300_000, PaymentMethods.Cash, 500_000, key))).Value!;
        Assert.StartsWith("GC", sold.Code);
        Assert.Equal(200_000, sold.Change);
        var again = (await GiftCards().Sell(new SellGiftCardRequest(300_000, PaymentMethods.Cash, 500_000, key))).Value!;
        Assert.Equal(sold.Code, again.Code);                                            // bấm lại không phát hành thẻ thứ hai

        Assert.Equal(300_000, await _db.GiftCards.Where(g => g.Code == sold.Code).Select(g => g.Balance).SingleAsync());
        Assert.Equal(1, await _db.GiftCardSales.CountAsync());
        Assert.False(await _db.Orders.AnyAsync());                                       // không vào doanh thu vé/F&B
        Assert.True(await _db.AuditLogs.AnyAsync(a => a.Action == "GiftCardSold"));
        Assert.IsType<BadRequestObjectResult>((await GiftCards().Sell(new SellGiftCardRequest(12_345, PaymentMethods.Cash, 20_000, Guid.NewGuid()))).Result);
        Assert.IsType<BadRequestObjectResult>((await GiftCards().Sell(new SellGiftCardRequest(100_000, PaymentMethods.GiftCard, null, Guid.NewGuid()))).Result);
        Assert.IsType<BadRequestObjectResult>((await GiftCards().Sell(new SellGiftCardRequest(100_000, PaymentMethods.QR, null, Guid.NewGuid()))).Result);
        Assert.NotNull((await GiftCards().Sell(new SellGiftCardRequest(100_000, PaymentMethods.QR, null, Guid.NewGuid(), "DEMO-QR-1"))).Value);
    }

    [Fact]
    public async Task RegionManagersSeeReviewStatisticsPerCinema()
    {
        var other = new Cinema { Code = "HN02", Name = "Rạp B", RegionId = _cinema.RegionId, IsDemo = true };
        var movie = await _db.Movies.FirstAsync();
        _db.Add(other);
        await _db.SaveChangesAsync();
        MovieReview Review(int cinema, int rating, string status, bool spoiler = false, string? sentiment = null) => new()
            { CinemaId = cinema, MovieId = movie.Id, Member = new Member { Code = Guid.NewGuid().ToString("N")[..8], Phone = Guid.NewGuid().ToString("N")[..10] },
              Rating = rating, Content = "x", Status = status, IsSpoiler = spoiler, IsToxic = status == "Hidden", Sentiment = sentiment };
        _db.MovieReviews.AddRange(Review(_cinema.Id, 5, "Approved", sentiment: "Positive"), Review(_cinema.Id, 3, "Approved", true, "Neutral"),
            Review(_cinema.Id, 1, "Hidden", sentiment: "Negative"), Review(_cinema.Id, 4, "PendingModeration"), Review(other.Id, 2, "Approved", sentiment: "Negative"));
        await _db.SaveChangesAsync();

        var controller = new RegionController(_db, new ReportService(_db))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(AppClaims.RegionId, _cinema.RegionId.ToString())], "test")) } },
        };
        var stats = (await controller.Reviews(null, null)).Value!;
        var a = stats.Single(s => s.CinemaCode == "HN01");
        Assert.Equal((4, 2, 4.0, 1, 1, 1), (a.ReviewCount, a.PublicCount, a.AverageRating!.Value, a.SpoilerCount, a.HiddenCount, a.PendingCount));
        Assert.True(stats.Single(s => s.CinemaCode == "HN02").IsDemo);
    }
}
