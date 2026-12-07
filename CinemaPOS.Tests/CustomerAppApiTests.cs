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
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(CustomerPortalModel).Assembly.GetName().Name });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            { ["CustomerPortal:PasswordHashes:TV0001"] = BCrypt.Net.BCrypt.HashPassword("CinemaDemo26!") });
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(connection));
        builder.Services.AddAuthentication().AddCookie("CustomerPortal", o => { o.Cookie.Path = "/khach"; o.ExpireTimeSpan = TimeSpan.FromMinutes(15); });
        builder.Services.AddControllers();
        builder.Services.AddRazorPages();
        builder.Services.Configure<PosRules>(_ => { });
        builder.Services.AddScoped<SeatHoldService>().AddScoped<PricingService>().AddScoped<ProductService>().AddScoped<ReviewService>()
            .AddScoped<MemberAccountService>().AddScoped<CheckoutService>().AddScoped<BenefitService>().AddSingleton<ReviewModerationQueue>();
        // CustomerAppController dùng bộ nhớ đệm danh sách phim và kiểm tra file trailer
        builder.Services.AddMemoryCache().AddSingleton(new TrailerStorage(Path.Combine(Path.GetTempPath(), "cinemapos-test-trailers")));
        builder.Services.AddHttpClient<LlmGateway>();
        await using var app = builder.Build();
        int showId, movieId, cinemaId, otherCinemaId, counterOrderId;
        List<int> seatIds;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await SeedData.InitializeAsync(db);
            var show = await db.Showtimes.Where(s => !s.Room.Cinema.IsDemo && s.StartAt > DateTime.UtcNow.AddHours(3)).OrderBy(s => s.StartAt).FirstAsync();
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
                OverallSummary = "AI summary fixture", ReviewedCountAtGen = 1 });
            var otherCinema = new Cinema { Code = "FILTER", Name = "Cinema Filter Test", RegionId = cinema.RegionId };
            db.Cinemas.AddRange(otherCinema, new Cinema { Code = "FILTERDEMO", Name = "Cinema Demo Filter Test", RegionId = cinema.RegionId, IsDemo = true });
            await db.SaveChangesAsync();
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
        var title = movies.First(m => m.Id == movieId).Title;
        Assert.Equal(movieId, (await alice.Http.GetFromJsonAsync<List<AppMovieDto>>("/khach/api/app/phim?q=" + Uri.EscapeDataString(ChatText.Normalize(title)), Json))![0].Id);
        var showDate = DateOnly.FromDateTime((await alice.Http.GetFromJsonAsync<List<AppMovieDto>>("/khach/api/app/phim", Json))!.First(m => m.Id == movieId).NextShowLocal!.Value);
        var detail = (await alice.Http.GetFromJsonAsync<AppMovieDetailDto>($"/khach/api/app/phim/{movieId}?date={showDate:yyyy-MM-dd}", Json))!;
        Assert.Equal(title, detail.Movie.Title);
        Assert.NotEmpty(detail.Screenings);
        Assert.Equal("AI summary fixture", detail.SummaryOverall);
        Assert.Equal("Audience review fixture", Assert.Single(detail.Reviews).Content);
        var webDetail = await alice.Http.GetStringAsync($"/khach?movieId={movieId}&date={showDate:yyyy-MM-dd}");
        var summaryPosition = webDetail.IndexOf("id=\"ai-review-summary\"", StringComparison.Ordinal);
        var reviewsPosition = webDetail.IndexOf("id=\"audience-review-list\"", StringComparison.Ordinal);
        Assert.True(summaryPosition >= 0 && summaryPosition < reviewsPosition);
        Assert.Contains("AI summary fixture", webDetail[summaryPosition..reviewsPosition]);
        Assert.Contains("Audience review fixture", webDetail[reviewsPosition..]);
        var otherMovie = movies.First(m => m.Id != movieId);
        var withoutSummary = await alice.Http.GetStringAsync($"/khach?movieId={otherMovie.Id}");
        Assert.Contains("Chưa có tóm tắt từ AI.", withoutSummary);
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
        var demoCinema = Assert.Single(cinemas, c => c.Name == "Bỏng Ngô Cầu Giấy (demo)");
        var demoFilter = $"date=2026-12-01&cinemaId={demoCinema.Id}";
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
        Assert.Equal(HttpStatusCode.NotFound, (await alice.Http.GetAsync($"/khach/api/app/suat/{demoSchedule[0].Id}/ghe")).StatusCode);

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
        Assert.Equal(HttpStatusCode.Unauthorized, (await alice.Http.GetAsync("/khach/api/app/phien/ho-so")).StatusCode);
        Assert.Equal(booking.Code, Assert.Single(onlineHistory.Transactions).BookingCode);
        var onlineDetail = (await alice.Http.GetFromJsonAsync<AppReceiptDto>($"/khach/api/app/giao-dich/{booking.OrderId}", Json))!;
        Assert.Equal(booking.Code, onlineDetail.BookingCode);
        Assert.Equal("Paid", onlineDetail.OrderStatus);
        Assert.Null(Assert.Single(onlineDetail.Receipt!.Payments).Reference);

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
        Assert.Equal(HttpStatusCode.OK, (await bob.PostAsync("/khach/api/app/phien/dang-xuat")).StatusCode);
        Assert.False((await bob.SessionAsync()).SignedIn);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bob.Http.GetAsync("/khach/api/app/phien/ho-so")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await bob.Http.GetAsync($"/khach/api/app/giao-dich/{counterOrderId}")).StatusCode);
        await app.StopAsync();
    }
}
