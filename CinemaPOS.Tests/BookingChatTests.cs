using System.Net;
using System.Security.Claims;
using System.Text;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Pages;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CinemaPOS.Tests;

public class BookingChatTests
{
    [Fact]
    public async Task PlannerAcceptsFunctionCallAndNeverUsesModelTextAsBookingFacts()
    {
        var handler = new GeminiStub();
        using var http = new HttpClient(handler);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["BookingChat:ApiKey"] = "stub-key" }).Build();
        var planner = new BookingChatPlanner(new LlmGateway(http, config));
        handler.Body = """{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"Đã thu tiền"}]}}]}""";
        Assert.Null(await planner.PlanAsync([], "Xem suất", default));
        var complete = """{"candidates":[{"finishReason":"STOP","content":{"parts":[{"functionCall":{"name":"hold_seats_for_chat","args":{"showtimeId":4,"count":2,"ticketType":"ADULT","rows":["E"]}}}]}}]}""";
        foreach (var reason in new[] { "MAX_TOKENS", "SAFETY" })
        {
            handler.Body = complete.Replace("STOP", reason);
            await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => planner.PlanAsync([], "Giữ hai vé", default));
        }
        handler.Body = complete;
        var call = await planner.PlanAsync([], "Giữ hai vé", default);
        Assert.Equal("hold_seats_for_chat", call!.Name);
        Assert.Equal(4, call.Args.ShowtimeId);
        Assert.Equal(["E"], call.Args.Rows ?? []);
        Assert.Contains("create_online_booking_draft", handler.Request);
        Assert.DoesNotContain("stub-key", handler.Request);
    }

    private sealed class GeminiStub : HttpMessageHandler
    {
        public string Body { get; set; } = "";
        public string Request { get; private set; } = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = await request.Content!.ReadAsStringAsync(ct);
            return new(HttpStatusCode.OK) { Content = new StringContent(Body, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public void SuggestHonorsRowsBlocksAndWholeCoupleGroups()
    {
        SeatDto[] seats = [
            new(1, "E", 1, "Standard", null, SeatStatus.Available), new(2, "E", 2, "Standard", null, SeatStatus.Held),
            new(3, "F", 3, "Standard", null, SeatStatus.Available), new(4, "F", 4, "Standard", null, SeatStatus.Available),
            new(5, "H", 1, "Couple", 1, SeatStatus.Sold), new(6, "H", 2, "Couple", 1, SeatStatus.Available),
            new(7, "H", 3, "Couple", 2, SeatStatus.Available), new(8, "H", 4, "Couple", 2, SeatStatus.Available)
        ];
        Assert.Empty(BookingChatService.Suggest(seats, 2, false, ["E"]));
        Assert.Equal([3, 4], BookingChatService.Suggest(seats, 2, false, []).Select(s => s.Id));
        Assert.Equal([7, 8], BookingChatService.Suggest(seats, 1, true, ["H"]).Select(s => s.Id));
    }

    // Use an isolated, uniquely named SQL Server database to exercise the same locks and migrations as the POS.
    private sealed class SqlServerFactAttribute : FactAttribute
    {
        public SqlServerFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CINEMA_CHAT_TEST_SERVER")))
                Skip = "Set CINEMA_CHAT_TEST_SERVER to a local SQL Server instance with integrated authentication.";
        }
    }

    [SqlServerFact]
    public async Task ChatUsesLiveInventoryAndOnlyCustomerConfirmationIssuesRedeemableBooking()
    {
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = Environment.GetEnvironmentVariable("CINEMA_CHAT_TEST_SERVER"),
            InitialCatalog = "CinemaChatTest_" + Guid.NewGuid().ToString("N"),
            IntegratedSecurity = true, TrustServerCertificate = true
        };
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connection.ConnectionString).Options);
        await ChatToCounterPickupAsync(db);
    }

    // TC-15 + TC-16 chạy trên SQLite với đúng dữ liệu seed của app (không cần SQL Server)
    [Fact]
    public async Task TC15_TC16_ChatBookingRespectsPosHoldsAndIsCollectedOnceAtTheCounter()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=chat_" + Guid.NewGuid().ToString("N") + ";Mode=Memory;Cache=Shared").Options);
        await ChatToCounterPickupAsync(db);
    }

    private static async Task ChatToCounterPickupAsync(AppDbContext db)
    {
        try
        {
            if (db.Database.IsSqlite()) await db.Database.OpenConnectionAsync();
            await SeedData.InitializeAsync(db);
            if (db.Database.IsSqlServer())
            {
                // Mỗi khách sử dụng một DbContext riêng, không gửi yêu cầu đến Gemini.
                var watch = System.Diagnostics.Stopwatch.StartNew();
                await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
                {
                    await using var client = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                        .UseSqlServer(db.Database.GetConnectionString()).Options);
                    var config = new ConfigurationBuilder().Build();
                    var options = Options.Create(new PosRules());
                    var reader = new BookingChatService(client, new SeatHoldService(client, options, config),
                        new PricingService(client, options), new ProductService(client));
                    var tool = i % 2 == 0 ? "get_movie_info" : "search_movies_and_showtimes";
                    var reply = await reader.ExecuteAsync(new(tool, new(Date: (DateTime.UtcNow + SeedData.VnOffset)
                        .AddDays(1).ToString("yyyy-MM-dd"))), Guid.NewGuid(), DateTime.UtcNow.AddMinutes(10), default);
                    Assert.NotEmpty(reply.Blocks);
                }));
                Console.WriteLine($"8 concurrent customer queries: {watch.ElapsedMilliseconds} ms");
            }
            var start = DateTime.UtcNow.AddDays(30);
            var room = await db.Rooms.Include(r => r.Cinema).FirstAsync(r => r.Cinema.Code == "HN01");
            var movie = await db.Movies.OrderBy(m => m.Id).FirstAsync();
            var show = new Showtime { CinemaId = room.CinemaId, RoomId = room.Id,
                MovieId = movie.Id, StartAt = start, EndAt = start.AddHours(2) };
            db.Showtimes.Add(show);
            await db.SaveChangesAsync();
            var rules = Options.Create(new PosRules());
            var holds = new SeatHoldService(db, rules, new ConfigurationBuilder().Build());
            var prices = new PricingService(db, rules);
            var products = new ProductService(db);
            var service = new BookingChatService(db, holds, prices, products);
            var checkout = new CheckoutService(db, prices, new BenefitService(db, prices));
            var cart = Guid.NewGuid();
            var expiry = DateTime.UtcNow.AddMinutes(15);
            var args = new BookingArguments(ShowtimeId: show.Id, Count: 2, TicketType: "ADULT");
            Task<BookingChatMessage> Run(string name, BookingArguments input) => service.ExecuteAsync(new(name, input), cart, expiry, default);
            var date = (start + SeedData.VnOffset).ToString("yyyy-MM-dd");
            Assert.Contains($"#{show.Id} ·", (await Run("search_movies_and_showtimes",
                new(Title: movie.Title, Date: date, Cinema: room.Cinema.Name))).Answer);
            Assert.Contains("Adult", (await Run("get_seat_map_and_prices", args)).Answer);

            var seat = await db.Seats.FirstAsync(s => s.RoomId == room.Id && !s.IsBlocked && s.CoupleGroup == null);
            var posHold = await holds.HoldAsync(show.CinemaId, 1, 1, new(show.Id, Guid.NewGuid(), [seat.Id]));
            Assert.True(posHold.Success);
            var conflict = await Run("hold_seats_for_chat", args with { Count = 1, Seats = [$"{seat.Row}{seat.Number}"] });
            Assert.Contains("thay thế", conflict.Answer);
            Assert.Contains($"Ghế {seat.Row}{seat.Number} đang được khách khác giữ", conflict.Answer);   // nói rõ: đang giữ, không phải đã bán
            Assert.False(await db.SeatHolds.AnyAsync(h => h.CartId == cart));

            var hold = await Run("hold_seats_for_chat", args);
            Assert.Contains("Đã giữ", hold.Answer);
            var held = await db.SeatHolds.Where(h => h.CartId == cart).ToListAsync();
            Assert.Equal(2, held.Count);
            Assert.All(held, h => { Assert.Equal("CHATBOT", h.Source); Assert.InRange(h.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(6), DateTime.UtcNow.AddMinutes(7)); });
            Assert.False((await holds.HoldAsync(show.CinemaId, 1, 1, new(show.Id, Guid.NewGuid(), [held[0].SeatId]))).Success);

            var combo = (await products.GetForCinemaAsync(show.CinemaId)).First(p => p.IsCombo && p.Available > 0);
            Assert.Contains("Combo #", (await Run("recommend_concessions", args)).Answer);
            Assert.Null((await Run("create_online_booking_draft", args with { Combos = [new(combo.Id, 999)] })).DraftKey);
            var draft = await Run("create_online_booking_draft", args with { Combos = [new(combo.Id, 1)] });
            Assert.NotNull(draft.DraftKey);
            // Giống CustomerChat.SaveAsync: tin nhắn thuộc một ChatSession (khóa ngoại ChatMessages.CartId)
            db.ChatSessions.Add(new ChatSession { Id = cart, CreatedAtUtc = DateTime.UtcNow, LastActivityAtUtc = DateTime.UtcNow, MessageCount = 1 });
            db.ChatMessages.Add(draft);
            await db.SaveChangesAsync();
            Assert.False(await db.Orders.AnyAsync(o => o.IdempotencyKey == draft.DraftKey));

            var services = new ServiceCollection();
            services.AddLogging();
            var protection = new EphemeralDataProtectionProvider();
            services.AddSingleton<IDataProtectionProvider>(protection);
            services.AddAuthentication().AddCookie("CustomerPortal");
            using var provider = services.BuildServiceProvider();
            using var ownerScope = provider.CreateScope();
            using var otherScope = provider.CreateScope();
            CustomerCheckoutModel Page(Guid owner, IServiceScope scope)
            {
                var options = provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get("CustomerPortal");
                var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim("customer_cart", owner.ToString())], "CustomerPortal")), "CustomerPortal");
                var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
                context.Request.Headers.Cookie = options.Cookie.Name + "=" + options.TicketDataFormat.Protect(ticket);
                return new(db, holds, prices, products, checkout, protection, new BenefitService(db, prices)) { PageContext = new PageContext { HttpContext = context } };
            }
            var other = Page(Guid.NewGuid(), otherScope);
            Assert.IsType<NotFoundResult>(await other.OnGetAsync(show.Id, null, draft.DraftKey));
            var web = Page(cart, ownerScope);
            Assert.IsType<PageResult>(await web.OnPostReviewAsync(show.Id, [], "KM20VE", PaymentMethods.Credit));
            Assert.NotNull(web.QuoteToken);
            Assert.True(web.Discount > 0);
            Assert.Equal(PaymentMethods.Credit, web.Method);
            var page = Page(cart, ownerScope);
            Assert.IsType<PageResult>(await page.OnGetAsync(show.Id, null, draft.DraftKey));
            Assert.Equal(combo.Id, Assert.Single(page.SelectedCombos).Product.Id);
            Assert.NotNull(page.QuoteToken);
            Assert.IsType<BadRequestResult>(await other.OnPostConfirmAsync(show.Id, page.QuoteToken));
            Assert.False(await db.Orders.AnyAsync(o => o.IdempotencyKey == draft.DraftKey));
            Assert.IsType<RedirectToPageResult>(await page.OnPostConfirmAsync(show.Id, page.QuoteToken));
            Assert.IsType<RedirectToPageResult>(await page.OnPostConfirmAsync(show.Id, page.QuoteToken));
            var booking = await db.OnlineBookings.Include(b => b.Order).SingleAsync(b => b.Order.IdempotencyKey == draft.DraftKey);
            Assert.Equal("ONLINE_CHATBOT", booking.Order.Channel);
            Assert.Equal(cart, booking.CustomerCartId);
            Assert.IsType<RedirectToPageResult>(await page.OnGetBookingAsync(show.Id, booking.OrderId));
            Assert.IsType<NotFoundResult>(await other.OnGetBookingAsync(show.Id, booking.OrderId));
            var lookup = new BookingArguments(BookingCode: booking.BookingCode);
            Assert.Contains(booking.Order.OrderCode, (await Run("search_my_bookings", lookup)).Answer);
            var foreign = await service.ExecuteAsync(new("search_my_bookings", lookup), Guid.NewGuid(), expiry, default);
            Assert.DoesNotContain(booking.Order.OrderCode, foreign.Answer);
            Assert.Equal(page.Total, booking.Order.NetAmount);
            var pickup = new PickupService(db, checkout);
            var actor = new PosOperator(show.CinemaId, 1, 1);
            await pickup.CollectAsync(actor, booking.BookingCode, tickets: true);
            await pickup.CollectAsync(actor, booking.BookingCode, tickets: false);
            await Assert.ThrowsAsync<CheckoutException>(() => pickup.CollectAsync(actor, booking.BookingCode, tickets: false));
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
            await db.Database.EnsureDeletedAsync();
        }
    }
}
