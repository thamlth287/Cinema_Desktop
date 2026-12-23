using System.Net;
using System.Net.Http.Json;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CinemaPOS.Tests;

public class PolicyAndResilienceTests
{
    private static async Task<(SqliteConnection Sql, AppDbContext Db)> CreateDbAsync()
    {
        var sql = new SqliteConnection("Data Source=:memory:");
        await sql.OpenAsync();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(sql).Options);
        await SeedData.InitializeAsync(db);
        return (sql, db);
    }

    [Fact]
    public async Task ApiExceptionMiddlewareReturnsFriendlyJsonForUnhandledAndConcurrencyErrors()
    {
        Assert.Equal(409, ApiExceptionMiddleware.MapException(new DbUpdateConcurrencyException("race")).StatusCode);
        Assert.Equal(500, ApiExceptionMiddleware.MapException(new InvalidOperationException("boom")).StatusCode);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        await using var app = builder.Build();
        app.UseApiExceptionHandling();
        app.MapGet("/khach/api/app/test-boom", () => { throw new InvalidOperationException("secret stack"); });
        app.MapGet("/khach/api/app/test-race", () => { throw new DbUpdateConcurrencyException("race"); });
        await app.StartAsync();

        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var boom = await http.GetAsync("/khach/api/app/test-boom");
        Assert.Equal(HttpStatusCode.InternalServerError, boom.StatusCode);
        var boomDto = await boom.Content.ReadFromJsonAsync<AppMessageDto>();
        Assert.NotNull(boomDto);
        Assert.DoesNotContain("secret stack", boomDto.Message);

        var race = await http.GetAsync("/khach/api/app/test-race");
        Assert.Equal(HttpStatusCode.Conflict, race.StatusCode);
        var raceDto = await race.Content.ReadFromJsonAsync<AppMessageDto>();
        Assert.NotNull(raceDto);
        Assert.Contains("thay đổi", raceDto.Message);
        await app.StopAsync();
    }

    [Fact]
    public async Task CustomerOrderIdsMatchesCustomerOrdersAcrossGuestLegacyMemberAndTransfers()
    {
        var (sql, db) = await CreateDbAsync();
        await using var _ = sql;
        await using var __ = db;

        var cinema = await db.Cinemas.FirstAsync();
        var members = await db.Members.OrderBy(m => m.Id).Take(2).ToListAsync();
        var cart = Guid.NewGuid();

        var guestOrder = new Order { CinemaId = cinema.Id, OrderCode = "GST-1", IdempotencyKey = Guid.NewGuid(), Channel = "WEB", NetAmount = 75000 };
        db.OnlineBookings.Add(new OnlineBooking { BookingCode = "BK-GST-1", CustomerCartId = cart, Order = guestOrder });

        var legacyKey = Guid.NewGuid();
        var legacyOrder = new Order { CinemaId = cinema.Id, OrderCode = "LEG-1", IdempotencyKey = legacyKey, Channel = "ONLINE_CHATBOT", NetAmount = 75000 };
        db.OnlineBookings.Add(new OnlineBooking { BookingCode = "BK-LEG-1", CustomerCartId = null, Order = legacyOrder });
        db.ChatSessions.Add(new ChatSession { Id = cart, Messages = [new BookingChatMessage { DraftKey = legacyKey }] });

        var ownOrder = new Order { CinemaId = cinema.Id, MemberId = members[0].Id, OrderCode = "MEM-1", IdempotencyKey = Guid.NewGuid(), Channel = "WEB", NetAmount = 75000 };
        var sentOrder = new Order { CinemaId = cinema.Id, MemberId = members[0].Id, OrderCode = "SENT-1", IdempotencyKey = Guid.NewGuid(), Channel = "WEB", NetAmount = 75000 };
        var receivedOrder = new Order { CinemaId = cinema.Id, MemberId = members[1].Id, OrderCode = "RECV-1", IdempotencyKey = Guid.NewGuid(), Channel = "WEB", NetAmount = 75000 };
        db.Orders.AddRange(ownOrder, sentOrder, receivedOrder);
        await db.SaveChangesAsync();

        db.Activities.AddRange(
            new MemberActivity { Kind = "Transfer", State = "Đã nhận", MemberId = members[0].Id, RecipientId = members[1].Id, ReferenceId = sentOrder.Id },
            new MemberActivity { Kind = "Transfer", State = "Đã nhận", MemberId = members[1].Id, RecipientId = members[0].Id, ReferenceId = receivedOrder.Id });
        await db.SaveChangesAsync();

        var guestFast = (await db.CustomerOrderIdsAsync(cart, null, default)).Order().ToArray();
        var guestQuery = (await db.CustomerOrders(cart, null).Select(o => o.Id).ToListAsync()).Order().ToArray();
        Assert.Equal(guestQuery, guestFast);
        Assert.Equal(new[] { guestOrder.Id, legacyOrder.Id }.Order().ToArray(), guestFast);

        var memberFast = (await db.CustomerOrderIdsAsync(cart, members[0].Id, default)).Order().ToArray();
        var memberQuery = (await db.CustomerOrders(cart, members[0].Id).Select(o => o.Id).ToListAsync()).Order().ToArray();
        Assert.Equal(memberQuery, memberFast);
        Assert.Contains(ownOrder.Id, memberFast);
        Assert.Contains(receivedOrder.Id, memberFast);
        Assert.DoesNotContain(sentOrder.Id, memberFast);
    }

    [Fact]
    public async Task AiPolicyToolAndGroundingCoverRefundAndMemberPolicies()
    {
        var (sql, db) = await CreateDbAsync();
        await using var _ = sql;
        await using var __ = db;

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Membership:Gold"] = "5000000",
            ["Membership:Diamond"] = "15000000",
            ["Membership:PointDays"] = "365",
            ["Membership:HoldMinutes"] = "5",
            ["CustomerPortal:HoldMinutes"] = "5",
            ["BookingChat:HoldMinutes"] = "7",
        }).Build();
        var rules = Options.Create(new PosRules());
        var service = new BookingChatService(db, new SeatHoldService(db, rules, config), new PricingService(db, rules), new ProductService(db), null, config);
        var cart = Guid.NewGuid();
        var expiry = DateTime.UtcNow.AddMinutes(15);

        var refund = await service.ExecuteAsync(new("get_cinema_policies", new(Topic: "refund")), cart, expiry, default);
        Assert.Contains("45 phút", refund.Answer);
        Assert.Contains("Vé của tôi", refund.Answer);
        Assert.Single(refund.Blocks);

        // Reply referencing 45 phút from policy tool passes BR-15 grounding; claiming autonomous refund fails.
        Assert.True(BookingChatComposer.IsGrounded("Bạn có thể tự hoàn toàn bộ đơn online trước 45 phút so với giờ chiếu trong mục Vé của tôi nhé.", [refund.Answer]));
        Assert.False(BookingChatComposer.IsGrounded("Mình đã hoàn vé cho bạn xong rồi nhé.", [refund.Answer]));

        foreach (var (topic, expected) in new[]
        {
            ("transfer", "45 phút"),
            ("membership", "5.000.000"),
            ("gift_card", "GC-"),
            ("waitlist", "30 giây"),
            ("invoice", "VAT"),
            ("ticket_types", "U22"),
            ("support", "thất lạc"),
            ("", "Hoàn vé online"),
        })
        {
            var res = await service.ExecuteAsync(new("get_cinema_policies", new(Topic: topic)), cart, expiry, default);
            Assert.Contains(expected, res.Answer);
            Assert.NotEmpty(res.Blocks);
        }
    }

    [Fact]
    public async Task SearchMyBookingsReportsRefundEligibilityAndFastRoutesHandlePolicies()
    {
        var (sql, db) = await CreateDbAsync();
        await using var _ = sql;
        await using var __ = db;

        var config = new ConfigurationBuilder().Build();
        var rules = Options.Create(new PosRules());
        var service = new BookingChatService(db, new SeatHoldService(db, rules, config), new PricingService(db, rules), new ProductService(db), null, config);

        var show = await db.Showtimes.Where(s => !s.Room.Cinema.IsDemo && s.StartAt > DateTime.UtcNow.AddHours(3)).OrderBy(s => s.StartAt).FirstAsync();
        var member = await db.Members.FirstAsync();
        var adult = await db.TicketTypes.SingleAsync(t => t.Code == "ADULT");
        var cart = Guid.NewGuid();

        var refundableOrder = new Order { CinemaId = show.CinemaId, MemberId = member.Id, OrderCode = "REF-OK-01", IdempotencyKey = Guid.NewGuid(), Channel = "WEB", NetAmount = 75000, CreatedAtUtc = DateTime.UtcNow };
        var item = new OrderItem { Kind = OrderItemKind.Ticket, Description = "Vé", ShowtimeId = show.Id, TicketTypeId = adult.Id, Quantity = 1, UnitPrice = 75000, LineTotal = 75000 };
        refundableOrder.Items.Add(item);
        refundableOrder.Tickets.Add(new Ticket { TicketCode = "TKT-REF-01", ShowtimeId = show.Id, TicketTypeId = adult.Id, Price = 75000, OrderItem = item });
        db.OnlineBookings.Add(new OnlineBooking { BookingCode = "WEB-REF-OK-01", CustomerCartId = cart, Order = refundableOrder });

        var posOrder = new Order { CinemaId = show.CinemaId, MemberId = member.Id, OrderCode = "POS-01", IdempotencyKey = Guid.NewGuid(), Channel = "POS", NetAmount = 45000, CreatedAtUtc = DateTime.UtcNow.AddMinutes(-5) };
        db.Orders.Add(posOrder);
        await db.SaveChangesAsync();

        var bookings = await service.ExecuteAsync(new("search_my_bookings", new()), cart, DateTime.UtcNow.AddMinutes(15), default, member.Id);
        Assert.Contains("Có thể hoàn online trước", bookings.Answer);
        Assert.Contains("Đơn mua tại quầy", bookings.Answer);

        var emptyState = new ChatState(null, null, null, null, null, null, null, null, [], null, null, null, "browsing");
        Assert.Equal("get_cinema_policies", ChatFastRoute.Match("Chính sách hoàn vé như thế nào?", emptyState)?.Name);
        Assert.Equal("refund", ChatFastRoute.Match("Chính sách hoàn vé như thế nào?", emptyState)?.Args.Topic);
        Assert.Equal("search_my_bookings", ChatFastRoute.Match("Kiểm tra vé của tôi có hoàn được không?", emptyState)?.Name);

        var fallbackRefund = await service.FallbackSearchAsync("toi muon hoan ve online", cart, default, member.Id);
        Assert.Contains("45 phút", fallbackRefund.Answer);
        var fallbackTransfer = await service.FallbackSearchAsync("lam sao chuyen ve cho ban", cart, default, member.Id);
        Assert.Contains("Chuyển vé", fallbackTransfer.Answer);
    }

    [Fact]
    public async Task QrDemoPaymentScanAndConfirmIssuesTicketAndNotifiesDesktop()
    {
        await using var sql = new SqliteConnection("Data Source=:memory:");
        await sql.OpenAsync();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            { ApplicationName = typeof(CinemaPOS.Api.Pages.CustomerPortalModel).Assembly.GetName().Name });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(sql));
        builder.Services.AddAuthentication().AddCookie("CustomerPortal", o => { o.Cookie.Path = "/khach"; o.ExpireTimeSpan = TimeSpan.FromMinutes(15); });
        builder.Services.AddControllers();
        builder.Services.AddRazorPages();
        builder.Services.Configure<PosRules>(_ => { });
        builder.Services.AddMemoryCache().AddSingleton<QrPaymentSessionStore>()
            .AddSingleton(new TrailerStorage(Path.Combine(Path.GetTempPath(), "cinemapos-test-trailers")))
            .AddScoped<RefundService>().AddScoped<SeatHoldService>().AddScoped<PricingService>().AddScoped<ProductService>()
            .AddScoped<ReviewService>().AddScoped<MemberAccountService>().AddScoped<CheckoutService>().AddScoped<BenefitService>()
            .AddSingleton<ReviewModerationQueue>();
        builder.Services.AddHttpClient<LlmGateway>();

        await using var app = builder.Build();
        int showId, seatId;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await SeedData.InitializeAsync(db);
            var show = await db.Showtimes.Where(s => s.Room.Cinema.Code == "HN01" && s.StartAt > DateTime.UtcNow.AddHours(3))
                .OrderBy(s => s.StartAt).FirstAsync();
            showId = show.Id;
            seatId = await db.Seats.Where(s => s.RoomId == show.RoomId && s.SeatType == "Standard" && !s.IsBlocked)
                .OrderBy(s => s.Id).Select(s => s.Id).FirstAsync();
        }
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapRazorPages();
        await app.StartAsync();

        var baseAddress = new Uri(app.Urls.Single());
        using var desktop = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer() }) { BaseAddress = baseAddress };
        using var other = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer() }) { BaseAddress = baseAddress };
        using var phone = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer() }) { BaseAddress = baseAddress };

        var session = (await desktop.GetFromJsonAsync<CustomerSessionDto>("/khach/api/app/phien"))!;
        async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body, string token)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
            req.Headers.Add("RequestVerificationToken", token);
            return await client.SendAsync(req);
        }

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(desktop, "/khach/api/app/phien/khach", new { }, session.Token)).StatusCode);
        session = (await desktop.GetFromJsonAsync<CustomerSessionDto>("/khach/api/app/phien"))!;
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(desktop, $"/khach/api/app/suat/{showId}/giu", new AppSeatsRequest([seatId]), session.Token)).StatusCode);

        var quoteResp = await PostAsync(desktop, "/khach/api/app/thanh-toan/bao-gia",
            new AppQuoteRequest(showId, new(), null, PaymentMethods.QR, null), session.Token);
        Assert.Equal(HttpStatusCode.OK, quoteResp.StatusCode);
        var quote = (await quoteResp.Content.ReadFromJsonAsync<AppQuoteDto>())!;
        Assert.NotNull(quote.QuoteToken);

        var qrResp = await PostAsync(desktop, "/khach/api/app/thanh-toan/qr", new AppQrPaymentRequest(showId, quote.QuoteToken!), session.Token);
        Assert.Equal(HttpStatusCode.OK, qrResp.StatusCode);
        var qr = (await qrResp.Content.ReadFromJsonAsync<AppQrPaymentDto>())!;
        Assert.Contains($"/khach/qr-thanh-toan/{qr.Code}", qr.PayUrl);

        var pending = (await desktop.GetFromJsonAsync<AppQrPaymentStatusDto>($"/khach/api/app/thanh-toan/qr/{qr.Code}"))!;
        Assert.Equal("Pending", pending.Status);

        // Khách khác không thể xem trạng thái phiên QR của người này
        var otherSession = (await other.GetFromJsonAsync<CustomerSessionDto>("/khach/api/app/phien"))!;
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(other, "/khach/api/app/phien/khach", new { }, otherSession.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/khach/api/app/thanh-toan/qr/{qr.Code}")).StatusCode);

        // Điện thoại (không có cookie Desktop) quét QR mở trang và bấm "Xác nhận thanh toán mô phỏng thành công"
        var html = await phone.GetStringAsync($"/khach/qr-thanh-toan/{qr.Code}");
        Assert.Contains("Xác nhận thanh toán mô phỏng thành công", html);
        var tokenMatch = System.Text.RegularExpressions.Regex.Match(html, @"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""");
        Assert.True(tokenMatch.Success);

        var confirmResp = await phone.PostAsync($"/khach/qr-thanh-toan/{qr.Code}?handler=Confirm",
            new FormUrlEncodedContent([new KeyValuePair<string, string>("__RequestVerificationToken", tokenMatch.Groups[1].Value)]));
        Assert.Equal(HttpStatusCode.OK, confirmResp.StatusCode);
        var confirmedHtml = await confirmResp.Content.ReadAsStringAsync();
        Assert.Contains("Thanh toán mô phỏng thành công!", confirmedHtml);

        // Desktop tự nhận trạng thái Completed kèm mã nhận vé
        var completed = (await desktop.GetFromJsonAsync<AppQrPaymentStatusDto>($"/khach/api/app/thanh-toan/qr/{qr.Code}"))!;
        Assert.Equal("Completed", completed.Status);
        Assert.NotNull(completed.Receipt);
        Assert.False(string.IsNullOrWhiteSpace(completed.Receipt!.BookingCode));
        Assert.Contains(completed.Receipt.BookingCode, confirmedHtml);

        await app.StopAsync();
    }
}
