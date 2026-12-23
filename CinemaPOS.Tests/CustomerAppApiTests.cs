using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Pages;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CinemaPOS.Tests;

// API /khach/api/app cho app khách trên desktop: chạy trọn luồng đặt vé qua HTTP thật, dùng chung nghiệp vụ với Cổng khách web.
public class CustomerAppApiTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed class Client(HttpClient http) : IDisposable
    {
        public HttpClient Http { get; } = http;
        public string Token { get; private set; } = "";
        public async Task<CustomerSessionDto> SessionAsync()
        {
            var s = (await Http.GetFromJsonAsync<CustomerSessionDto>("/khach/api/app/phien", Json))!;
            Token = s.Token;
            return s;
        }
        public Task<HttpResponseMessage> PostAsync(string path, object? body = null, bool token = true)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body ?? new { }) };
            if (token) request.Headers.Add("RequestVerificationToken", Token);
            return Http.SendAsync(request);
        }
        public void Dispose() => Http.Dispose();
    }

    [Fact]
    public async Task DesktopCustomerCanBrowseHoldSeatsPayAndReopenTheTicketWithTheSameRulesAsTheWeb()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await ExerciseCustomerAppAsync(options => options.UseSqlite(connection));
    }

    private sealed class SqlServerFactAttribute : FactAttribute
    {
        public SqlServerFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CINEMA_CHAT_TEST_SERVER")))
                Skip = "Requires a local SQL Server test instance.";
        }
    }

    [SqlServerFact]
    public async Task DesktopCustomerCanLoadTransactionHistoryOnSqlServer()
    {
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = Environment.GetEnvironmentVariable("CINEMA_CHAT_TEST_SERVER"),
            InitialCatalog = "CinemaCustomerTest_" + Guid.NewGuid().ToString("N"),
            IntegratedSecurity = true, TrustServerCertificate = true
        }.ConnectionString;
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connection).Options);
        try
        {
            await ExerciseCustomerAppAsync(options => options.UseSqlServer(connection));
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    private static async Task ExerciseCustomerAppAsync(Action<DbContextOptionsBuilder> configureDatabase)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(CustomerPortalModel).Assembly.GetName().Name });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            { ["CustomerPortal:PasswordHashes:TV0001"] = BCrypt.Net.BCrypt.HashPassword("CinemaDemo26!") });
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddDbContext<AppDbContext>(configureDatabase);
        builder.Services.AddAuthentication().AddCookie("CustomerPortal", o => { o.Cookie.Path = "/khach"; o.ExpireTimeSpan = TimeSpan.FromMinutes(15); });
        builder.Services.AddControllers();
        builder.Services.AddRazorPages();
        builder.Services.Configure<PosRules>(_ => { });
        builder.Services.AddScoped<RefundService>().AddScoped<SeatHoldService>().AddScoped<PricingService>().AddScoped<ProductService>().AddScoped<ReviewService>()
            .AddScoped<MemberAccountService>().AddScoped<CheckoutService>().AddScoped<BenefitService>().AddSingleton<ReviewModerationQueue>();
        // CustomerAppController dùng bộ nhớ đệm danh sách phim và kiểm tra file trailer
        builder.Services.AddMemoryCache().AddSingleton(new TrailerStorage(Path.Combine(Path.GetTempPath(), "cinemapos-test-trailers")));
        builder.Services.AddHttpClient<LlmGateway>();
        await using var app = builder.Build();
        int showId, movieId, cinemaId, otherCinemaId, counterOrderId, demoShowId;
        DateOnly showDate;
        List<int> seatIds;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await SeedData.InitializeAsync(db);
            var show = await db.Showtimes.Where(s => s.Room.Cinema.Code == "HN01" && s.StartAt > DateTime.UtcNow.AddHours(3)).OrderBy(s => s.StartAt).FirstAsync();
            (showId, movieId) = (show.Id, show.MovieId);
            var cinema = await db.Cinemas.SingleAsync(c => c.Id == show.CinemaId);
            cinemaId = cinema.Id;
            var counterOrder = new Order { CinemaId = cinemaId, OrderCode = "TEST-COUNTER", IdempotencyKey = Guid.NewGuid(),
                MemberId = await db.Members.Where(m => m.Code == "TV0001").Select(m => m.Id).SingleAsync(),
                Channel = "POS", GrossAmount = 45000, NetAmount = 45000, CreatedAtUtc = DateTime.UtcNow };
            counterOrder.Items.Add(new OrderItem { Kind = OrderItemKind.Product, Description = "Bắp tại quầy", Quantity = 1, UnitPrice = 45000, LineTotal = 45000 });
            counterOrder.Payments.Add(new Payment { Method = PaymentMethods.Cash, Amount = 45000 });
            db.Orders.Add(counterOrder);
            db.MovieReviews.Add(new MovieReview { CinemaId = cinemaId, MovieId = movieId,
                MemberId = await db.Members.Where(m => m.Code == "TV0002").Select(m => m.Id).SingleAsync(),
                Status = "Approved", Rating = 4, Content = "Audience review fixture" });
            db.MovieReviewSummaries.Add(new MovieReviewSummary { MovieId = movieId,
                OverallSummary = "AI summary fixture", ReviewedCountAtGen = 1, SampleSize = 1, LastGeneratedAt = DateTime.UtcNow });
            var otherCinema = new Cinema { Code = "FILTER", Name = "Cinema Filter Test", RegionId = cinema.RegionId };
            showDate = DateOnly.FromDateTime(show.StartAt + SeedData.VnOffset);
            var demoVenue = new Cinema { Code = "FILTERDEMO", Name = "Cinema Demo Filter Test", RegionId = cinema.RegionId, IsDemo = true,
                Rooms = [new Room { Name = "Phòng demo" }] };
            db.Cinemas.AddRange(otherCinema, demoVenue);
            await db.SaveChangesAsync();
            var demoShow = new Showtime { CinemaId = demoVenue.Id, RoomId = demoVenue.Rooms[0].Id, MovieId = movieId,
                StartAt = show.StartAt, EndAt = show.EndAt };
            db.Showtimes.Add(demoShow);
            await db.SaveChangesAsync();
            demoShowId = demoShow.Id;
            counterOrderId = counterOrder.Id;
            otherCinemaId = otherCinema.Id;
            seatIds = await db.Seats.Where(s => s.RoomId == show.RoomId && s.CoupleGroup == null && !s.IsBlocked)
                .OrderBy(s => s.Row).ThenBy(s => s.Number).Select(s => s.Id).Take(2).ToListAsync();
        }
        app.UseAuthentication();
        app.MapControllers();
        app.MapRazorPages();
        await app.StartAsync();
        Client NewClient() => new(new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer(), AllowAutoRedirect = false })
            { BaseAddress = new Uri(app.Urls.Single()) });

        using var alice = NewClient();
        Assert.False((await alice.SessionAsync()).SignedIn);
        Assert.Equal(HttpStatusCode.Unauthorized, (await alice.Http.GetAsync("/khach/api/app/giao-dich")).StatusCode);
        var movies = (await alice.Http.GetFromJsonAsync<List<AppMovieDto>>("/khach/api/app/phim", Json))!;
        Assert.Contains(movies, m => m.Id == movieId && m.NextShowLocal != null);
        var upcoming = (await alice.Http.GetFromJsonAsync<List<AppMovieDto>>("/khach/api/app/phim?status=upcoming", Json))!;
        Assert.Empty(upcoming.Select(m => m.Id).Intersect(movies.Select(m => m.Id)));
        var title = movies.First(m => m.Id == movieId).Title;
        Assert.Equal(movieId, (await alice.Http.GetFromJsonAsync<List<AppMovieDto>>("/khach/api/app/phim?q=" + Uri.EscapeDataString(ChatText.Normalize(title)), Json))![0].Id);
        Assert.NotNull((await alice.Http.GetFromJsonAsync<List<AppMovieDto>>("/khach/api/app/phim", Json))!.First(m => m.Id == movieId).NextShowLocal);
        var detail = (await alice.Http.GetFromJsonAsync<AppMovieDetailDto>($"/khach/api/app/phim/{movieId}?date={showDate:yyyy-MM-dd}", Json))!;
        Assert.Equal(title, detail.Movie.Title);
        Assert.NotEmpty(detail.Screenings);
        Assert.Equal("AI summary fixture", detail.SummaryOverall);
        Assert.Contains("1/1 bài", detail.SummaryNote);
        Assert.Contains("Cập nhật", detail.SummaryNote);
        Assert.Contains("4 hoặc 5 sao", detail.SummaryNote);
        Assert.Equal("Audience review fixture", Assert.Single(detail.Reviews).Content);
        var webDetail = await alice.Http.GetStringAsync($"/khach?movieId={movieId}&date={showDate:yyyy-MM-dd}");
        var summaryPosition = webDetail.IndexOf("id=\"ai-review-summary\"", StringComparison.Ordinal);
        var reviewsPosition = webDetail.IndexOf("id=\"audience-review-list\"", StringComparison.Ordinal);
        Assert.True(summaryPosition >= 0 && summaryPosition < reviewsPosition);
        Assert.Contains("Tóm tắt đánh giá", System.Net.WebUtility.HtmlDecode(webDetail[summaryPosition..reviewsPosition]));
        Assert.Contains("AI summary fixture", webDetail[summaryPosition..reviewsPosition]);
        Assert.Contains("Audience review fixture", webDetail[reviewsPosition..]);
        var otherMovie = movies.First(m => m.Id != movieId);
        var withoutSummary = await alice.Http.GetStringAsync($"/khach?movieId={otherMovie.Id}");
        Assert.DoesNotContain("id=\"ai-review-summary\"", withoutSummary);
        Assert.NotEmpty((await alice.Http.GetFromJsonAsync<List<AppScreeningDto>>($"/khach/api/app/lich?date={showDate:yyyy-MM-dd}", Json))!);
        var cinemas = (await alice.Http.GetFromJsonAsync<List<AppCinemaDto>>("/khach/api/app/rap", Json))!;
        Assert.Contains(cinemas, c => c.Id == cinemaId);
        Assert.Contains(cinemas, c => c.Id == otherCinemaId);
        Assert.Contains(cinemas, c => c.Name == "Cinema Demo Filter Test (demo)");

        var filteredPath = $"date={showDate:yyyy-MM-dd}&cinemaId={otherCinemaId}";
        Assert.Empty((await alice.Http.GetFromJsonAsync<List<AppScreeningDto>>($"/khach/api/app/lich?{filteredPath}", Json))!);
        var webSchedule = await alice.Http.GetStringAsync($"/khach/xem/lich?{filteredPath}");
        Assert.Contains("<select id=\"cinema\" name=\"cinemaId\">", webSchedule);
        Assert.Contains($"<option value=\"{otherCinemaId}\" selected=\"selected\">Cinema Filter Test</option>", webSchedule);
        Assert.DoesNotContain("schedule-movie", webSchedule);
        var demoCinema = Assert.Single(cinemas, c => c.Name == "Cinema Demo Filter Test (demo)");
        var demoFilter = $"date={showDate:yyyy-MM-dd}&cinemaId={demoCinema.Id}";
        var demoSchedule = (await alice.Http.GetFromJsonAsync<List<AppScreeningDto>>($"/khach/api/app/lich?{demoFilter}", Json))!;
        Assert.NotEmpty(demoSchedule);
        Assert.All(demoSchedule, show => Assert.True(show.IsDemo && show.AvailableSeats == 0));
        var demoWeb = await alice.Http.GetStringAsync($"/khach/xem/lich?{demoFilter}");
        Assert.Contains("Lịch demo · Chỉ xem", demoWeb);
        Assert.DoesNotContain("Đặt vé</button>", demoWeb);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.Http.GetAsync("/khach/api/app/phim/999999")).StatusCode);

        // Chưa có phiên: không xem được sơ đồ giữ ghế; thiếu antiforgery token bị chặn
        Assert.Equal(HttpStatusCode.Unauthorized, (await alice.Http.GetAsync($"/khach/api/app/suat/{showId}/ghe")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsync("/khach/api/app/phien/khach", token: false)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alice.PostAsync("/khach/api/app/phien/khach")).StatusCode);
        Assert.True((await alice.SessionAsync()).SignedIn);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.Http.GetAsync($"/khach/api/app/suat/{demoShowId}/ghe")).StatusCode);

        foreach (var name in new[] { "Bỏng Ngô Cầu Giấy", "Bỏng Ngô Long Biên" })
        {
            var branch = Assert.Single(cinemas, c => c.Name == name);
            var shows = (await alice.Http.GetFromJsonAsync<List<AppScreeningDto>>(
                $"/khach/api/app/lich?date={showDate.AddDays(1):yyyy-MM-dd}&cinemaId={branch.Id}", Json))!;
            var screening = shows.First(s => s.StartLocal > DateTime.UtcNow + SeedData.VnOffset + TimeSpan.FromHours(1));
            Assert.False(screening.IsDemo);
            Assert.True(screening.AvailableSeats > 0);
            var branchMap = (await alice.Http.GetFromJsonAsync<AppSeatMapDto>($"/khach/api/app/suat/{screening.Id}/ghe", Json))!;
            Assert.True(branchMap.CanHold);
            Assert.Contains(branchMap.Seats, s => s.SeatType == "VIP");
            var pair = branchMap.Seats.Where(s => s.CoupleGroup == 1).ToArray();
            Assert.Equal(new[] { "H1", "H2" }, pair.Select(s => $"{s.Row}{s.Number}"));
            using var buyer = NewClient();
            await buyer.SessionAsync();
            Assert.Equal(HttpStatusCode.OK, (await buyer.PostAsync("/khach/api/app/phien/khach")).StatusCode);
            await buyer.SessionAsync();
            var heldPair = (await (await buyer.PostAsync($"/khach/api/app/suat/{screening.Id}/giu", new AppSeatsRequest([pair[0].Id])))
                .Content.ReadFromJsonAsync<AppSeatMapDto>(Json))!;
            Assert.True(heldPair.CanCheckout);
            Assert.Equal(2, heldPair.Seats.Count(s => s.Status == SeatStatus.HeldByMe));
            var branchQuote = (await (await buyer.PostAsync("/khach/api/app/thanh-toan/bao-gia",
                new AppQuoteRequest(screening.Id, [], null, PaymentMethods.QR, null))).Content.ReadFromJsonAsync<AppQuoteDto>(Json))!;
            Assert.Null(branchQuote.Error);
            Assert.NotNull(branchQuote.QuoteToken);
            var branchReceipt = await buyer.PostAsync("/khach/api/app/thanh-toan/xac-nhan",
                new AppConfirmRequest(screening.Id, branchQuote.QuoteToken));
            Assert.Equal(HttpStatusCode.OK, branchReceipt.StatusCode);
            Assert.False(string.IsNullOrEmpty((await branchReceipt.Content.ReadFromJsonAsync<AppReceiptDto>(Json))!.BookingCode));
        }

        var map = (await alice.Http.GetFromJsonAsync<AppSeatMapDto>($"/khach/api/app/suat/{showId}/ghe", Json))!;
        Assert.True(map.CanHold);
        Assert.False(map.CanCheckout);
        var held = (await (await alice.PostAsync($"/khach/api/app/suat/{showId}/giu", new AppSeatsRequest(seatIds))).Content.ReadFromJsonAsync<AppSeatMapDto>(Json))!;
        Assert.False(held.Failed);
        Assert.Equal(2, held.Seats.Count(s => s.Status == SeatStatus.HeldByMe));
        Assert.True(held.CanCheckout);
        Assert.Equal(2, held.Bill.Count);

        // Khách khác thấy ghế đang bị giữ và không giữ được
        using var bob = NewClient();
        await bob.SessionAsync();
        await bob.PostAsync("/khach/api/app/phien/khach");
        await bob.SessionAsync();
        var clash = (await (await bob.PostAsync($"/khach/api/app/suat/{showId}/giu", new AppSeatsRequest([seatIds[0]]))).Content.ReadFromJsonAsync<AppSeatMapDto>(Json))!;
        Assert.True(clash.Failed);
        Assert.NotNull(clash.Message);
        Assert.Equal(SeatStatus.Held, clash.Seats.Single(s => s.Id == seatIds[0]).Status);

        // Báo giá, mã giảm giá, xác nhận thanh toán mô phỏng
        var quote = (await (await alice.PostAsync("/khach/api/app/thanh-toan/bao-gia",
            new AppQuoteRequest(showId, [], "KM20VE", PaymentMethods.QR, null))).Content.ReadFromJsonAsync<AppQuoteDto>(Json))!;
        Assert.Null(quote.Error);
        Assert.Equal(2, quote.Tickets.Count);
        Assert.True(quote.Discount > 0);
        Assert.Equal(quote.Tickets.Sum(t => t.Price) - quote.Discount, quote.Total);
        Assert.NotNull(quote.QuoteToken);
        Assert.NotEmpty(quote.AvailableCombos);
        Assert.Equal(HttpStatusCode.BadRequest, (await bob.PostAsync("/khach/api/app/thanh-toan/xac-nhan", new AppConfirmRequest(showId, quote.QuoteToken!))).StatusCode);
        var paid = await alice.PostAsync("/khach/api/app/thanh-toan/xac-nhan", new AppConfirmRequest(showId, quote.QuoteToken!));
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        var receipt = (await paid.Content.ReadFromJsonAsync<AppReceiptDto>(Json))!;
        Assert.False(string.IsNullOrEmpty(receipt.BookingCode));
        Assert.Equal(quote.Total, receipt.Receipt!.NetAmount);

        var moviePath = $"/khach/api/app/phim/{movieId}";
        var reviewPath = moviePath + "/danh-gia";
        var review = new AppReviewRequest(5, "Diễn xuất rất tự nhiên.");
        Assert.True((await alice.Http.GetFromJsonAsync<AppMovieDetailDto>(moviePath, Json))!.CanReview);
        Assert.Contains("Gửi đánh giá", await alice.Http.GetStringAsync($"/khach?movieId={movieId}"));
        Assert.False((await bob.Http.GetFromJsonAsync<AppMovieDetailDto>(moviePath, Json))!.CanReview);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.PostAsync(reviewPath, review)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.PostAsync($"/khach/api/app/phim/{otherMovie.Id}/danh-gia", review)).StatusCode);
        using var formResponse = await alice.Http.PostAsync($"/khach/{movieId}?handler=Review", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = alice.Token, ["rating"] = "5", ["content"] = review.Content! }));
        Assert.Equal(HttpStatusCode.Redirect, formResponse.StatusCode);
        using var duplicate = await alice.PostAsync(reviewPath, review);
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.Equal("Bạn đã gửi đánh giá cho phim này.", (await duplicate.Content.ReadFromJsonAsync<AppMessageDto>(Json))!.Message);
        var afterReview = (await alice.Http.GetFromJsonAsync<AppMovieDetailDto>(moviePath, Json))!;
        Assert.False(afterReview.CanReview);
        Assert.DoesNotContain(afterReview.Reviews, r => r.Content == review.Content);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var saved = await db.MovieReviews.SingleAsync(r => r.MovieId == movieId && r.Content == review.Content);
            Assert.Equal(cinemaId, saved.CinemaId);
            Assert.Equal("PendingModeration", saved.Status);
            await scope.ServiceProvider.GetRequiredService<ReviewService>().DecideAsync(saved, true, false, default);
        }
        Assert.Contains((await alice.Http.GetFromJsonAsync<AppMovieDetailDto>(moviePath, Json))!.Reviews, r => r.Content == review.Content);

        // Vé của tôi và mở lại vé; khách khác không xem được
        var mine = (await alice.Http.GetFromJsonAsync<List<AppBookingDto>>("/khach/api/app/ve", Json))!;
        var booking = Assert.Single(mine);
        Assert.Equal(receipt.BookingCode, booking.Code);
        Assert.Equal(title, booking.Movie);
        Assert.Equal(receipt.BookingCode, (await alice.Http.GetFromJsonAsync<AppReceiptDto>($"/khach/api/app/ve/{booking.OrderId}?showtimeId={showId}", Json))!.BookingCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.Http.GetAsync($"/khach/api/app/ve/{booking.OrderId}?showtimeId={showId}")).StatusCode);
        Assert.Empty((await bob.Http.GetFromJsonAsync<List<AppBookingDto>>("/khach/api/app/ve", Json))!);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.Http.GetAsync($"/khach/api/app/giao-dich/{counterOrderId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.Http.GetAsync($"/khach/api/app/giao-dich/{booking.OrderId}")).StatusCode);
        var onlineHistory = (await alice.Http.GetFromJsonAsync<AppTransactionHistoryDto>("/khach/api/app/giao-dich", Json))!;
        Assert.Null(onlineHistory.Profile);
        Assert.NotNull(quote.RecoveryId);
        Assert.Equal(quote.RecoveryId, Assert.Single(onlineHistory.Transactions).RecoveryId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await alice.Http.GetAsync("/khach/api/app/phien/ho-so")).StatusCode);
        Assert.Equal(booking.Code, Assert.Single(onlineHistory.Transactions).BookingCode);
        var onlineDetail = (await alice.Http.GetFromJsonAsync<AppReceiptDto>($"/khach/api/app/giao-dich/{booking.OrderId}", Json))!;
        Assert.Equal(booking.Code, onlineDetail.BookingCode);
        Assert.Equal("Paid", onlineDetail.OrderStatus);
        Assert.Null(Assert.Single(onlineDetail.Receipt!.Payments).Reference);

        Assert.True(Assert.Single(onlineHistory.Transactions).CanRefund);
        var refundPath = $"/khach/api/app/giao-dich/{booking.OrderId}/hoan";
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsync(refundPath, token: false)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync(refundPath)).StatusCode);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var show = await db.Showtimes.SingleAsync(s => s.Id == showId);
            var deadline = show.StartAt.AddMinutes(-45);
            Assert.True(await RefundService.RefundableOnline(db, deadline).AnyAsync(o => o.Id == booking.OrderId));
            Assert.False(await RefundService.RefundableOnline(db, deadline.AddSeconds(1)).AnyAsync(o => o.Id == booking.OrderId));
            var purchase = await db.OnlineBookings.SingleAsync(b => b.OrderId == booking.OrderId);
            purchase.ProductsCollectedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
            Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsync(refundPath)).StatusCode);
            purchase.ProductsCollectedAtUtc = null;
            purchase.TicketsCollectedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
            Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsync(refundPath)).StatusCode);
            purchase.TicketsCollectedAtUtc = null;
            var ticket = await db.Tickets.FirstAsync(t => t.OrderId == booking.OrderId);
            ticket.CheckedInAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
            Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsync(refundPath)).StatusCode);
            ticket.CheckedInAtUtc = null;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await alice.PostAsync(refundPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsync(refundPath)).StatusCode);
        var refunded = await alice.Http.GetFromJsonAsync<AppReceiptDto>($"/khach/api/app/giao-dich/{booking.OrderId}", Json);
        Assert.True(refunded!.IsRefunded);
        var updated = await alice.Http.GetFromJsonAsync<AppTransactionHistoryDto>("/khach/api/app/giao-dich", Json);
        Assert.False(Assert.Single(updated!.Transactions).CanRefund);
        var released = await bob.Http.GetFromJsonAsync<AppSeatMapDto>($"/khach/api/app/suat/{showId}/ghe", Json);
        Assert.All(seatIds, id => Assert.Equal(SeatStatus.Available, released!.Seats.Single(s => s.Id == id).Status));
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var refund = await db.Refunds.SingleAsync(r => r.OrderId == booking.OrderId);
            Assert.Equal(booking.Amount, refund.Amount);
            Assert.Equal("Approved", refund.Status);
        }

        // Các đơn chat cũ dùng khóa nháp để tìm giỏ thay vì lưu CustomerCartId.
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var legacy = await db.OnlineBookings.Include(b => b.Order).SingleAsync(b => b.OrderId == booking.OrderId);
            var cartId = legacy.CustomerCartId!.Value;
            db.ChatSessions.Add(new ChatSession
            {
                Id = cartId,
                Messages = [new BookingChatMessage { DraftKey = legacy.Order.IdempotencyKey }]
            });
            legacy.CustomerCartId = null;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await alice.PostAsync("/khach/api/app/phien/dang-nhap", new AppLoginRequest("TV0001", "CinemaDemo26!"))).StatusCode);
        var combinedHistory = (await alice.Http.GetFromJsonAsync<AppTransactionHistoryDto>("/khach/api/app/giao-dich", Json))!;
        Assert.Equal(new[] { booking.OrderId, counterOrderId }, combinedHistory.Transactions.Select(t => t.OrderId));
        Assert.Equal(booking.Code, (await alice.Http.GetFromJsonAsync<AppReceiptDto>($"/khach/api/app/giao-dich/{booking.OrderId}", Json))!.BookingCode);

        // Tài khoản thành viên
        var wrong = await bob.PostAsync("/khach/api/app/phien/dang-nhap", new AppLoginRequest("TV0001", "sai"));
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Contains("chưa đúng", (await wrong.Content.ReadFromJsonAsync<AppMessageDto>(Json))!.Message);
        Assert.Equal(HttpStatusCode.OK, (await bob.PostAsync("/khach/api/app/phien/dang-nhap", new AppLoginRequest("TV0001", "CinemaDemo26!"))).StatusCode);
        var member = await bob.SessionAsync();
        Assert.True(member.IsMember);
        Assert.False(string.IsNullOrEmpty(member.Name));
        var history = (await bob.Http.GetFromJsonAsync<AppTransactionHistoryDto>("/khach/api/app/giao-dich", Json))!;
        Assert.Equal("TV0001", history.Profile!.Code);
        var profile = await bob.Http.GetFromJsonAsync<AppMemberProfileDto>("/khach/api/app/phien/ho-so", Json);
        Assert.Equal(history.Profile, profile);
        Assert.Equal(member.Name, profile!.FullName);
        using var editResponse = await bob.PostAsync("/khach/api/app/phien/ho-so", new { fullName = "Changed" });
        Assert.Equal(HttpStatusCode.MethodNotAllowed, editResponse.StatusCode);
        Assert.Equal(profile, await bob.Http.GetFromJsonAsync<AppMemberProfileDto>("/khach/api/app/phien/ho-so", Json));
        Assert.Equal(counterOrderId, Assert.Single(history.Transactions).OrderId);
        var counterDetail = (await bob.Http.GetFromJsonAsync<AppReceiptDto>($"/khach/api/app/giao-dich/{counterOrderId}", Json))!;
        Assert.Empty(counterDetail.BookingCode);
        Assert.Equal("Paid", counterDetail.OrderStatus);
        Assert.Equal("Bắp tại quầy", Assert.Single(counterDetail.Receipt!.Lines).Description);
        Assert.Equal(PaymentMethods.Cash, Assert.Single(counterDetail.Receipt.Payments).Method);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.PostAsync($"/khach/api/app/phim/{movieId}/danh-gia", new AppReviewRequest(5, "Hay"))).StatusCode);

        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var order = await db.Orders.SingleAsync(o => o.Id == counterOrderId);
            var line = new OrderItem { OrderId = order.Id, Kind = OrderItemKind.Ticket, ShowtimeId = showId, Quantity = 1 };
            order.Tickets.Add(new Ticket { TicketCode = "TEST-COUNTER-TICKET", ShowtimeId = showId, OrderItem = line, Status = TicketStatus.Refunded });
            order.Status = OrderStatus.PartiallyRefunded;
            await db.SaveChangesAsync();
            Assert.Equal(HttpStatusCode.Forbidden, (await bob.PostAsync(reviewPath, review)).StatusCode);
            order.Tickets.Single().Status = TicketStatus.Valid;
            await db.SaveChangesAsync();
        }
        Assert.True((await bob.Http.GetFromJsonAsync<AppMovieDetailDto>(moviePath, Json))!.CanReview);
        Assert.Equal(HttpStatusCode.OK, (await bob.PostAsync(reviewPath, new AppReviewRequest(4, "Nhạc phim hay."))).StatusCode);
        Assert.False((await bob.Http.GetFromJsonAsync<AppMovieDetailDto>(moviePath, Json))!.CanReview);
        Assert.Equal(HttpStatusCode.OK, (await bob.PostAsync("/khach/api/app/phien/dang-xuat")).StatusCode);
        Assert.False((await bob.SessionAsync()).SignedIn);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bob.Http.GetAsync("/khach/api/app/phien/ho-so")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bob.Http.GetAsync($"/khach/api/app/giao-dich/{counterOrderId}")).StatusCode);
        await app.StopAsync();
    }
}
