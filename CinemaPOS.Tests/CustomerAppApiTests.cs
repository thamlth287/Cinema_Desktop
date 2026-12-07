using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CinemaPOS.Api.Data;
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
        int showId, movieId;
        List<int> seatIds;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await SeedData.InitializeAsync(db);
            var show = await db.Showtimes.Where(s => !s.Room.Cinema.IsDemo && s.StartAt > DateTime.UtcNow.AddHours(3)).OrderBy(s => s.StartAt).FirstAsync();
            (showId, movieId) = (show.Id, show.MovieId);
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
        var movies = (await alice.Http.GetFromJsonAsync<List<AppMovieDto>>("/khach/api/app/phim", Json))!;
        Assert.Contains(movies, m => m.Id == movieId && m.NextShowLocal != null);
        var title = movies.First(m => m.Id == movieId).Title;
        Assert.Equal(movieId, (await alice.Http.GetFromJsonAsync<List<AppMovieDto>>("/khach/api/app/phim?q=" + Uri.EscapeDataString(ChatText.Normalize(title)), Json))![0].Id);
        var showDate = DateOnly.FromDateTime((await alice.Http.GetFromJsonAsync<List<AppMovieDto>>("/khach/api/app/phim", Json))!.First(m => m.Id == movieId).NextShowLocal!.Value);
        var detail = (await alice.Http.GetFromJsonAsync<AppMovieDetailDto>($"/khach/api/app/phim/{movieId}?date={showDate:yyyy-MM-dd}", Json))!;
        Assert.Equal(title, detail.Movie.Title);
        Assert.NotEmpty(detail.Screenings);
        Assert.NotEmpty((await alice.Http.GetFromJsonAsync<List<AppScreeningDto>>($"/khach/api/app/lich?date={showDate:yyyy-MM-dd}", Json))!);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.Http.GetAsync("/khach/api/app/phim/999999")).StatusCode);

        // Chưa có phiên: không xem được sơ đồ giữ ghế; thiếu antiforgery token bị chặn
        Assert.Equal(HttpStatusCode.Unauthorized, (await alice.Http.GetAsync($"/khach/api/app/suat/{showId}/ghe")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsync("/khach/api/app/phien/khach", token: false)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alice.PostAsync("/khach/api/app/phien/khach")).StatusCode);
        Assert.True((await alice.SessionAsync()).SignedIn);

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

        // Tài khoản thành viên
        var wrong = await bob.PostAsync("/khach/api/app/phien/dang-nhap", new AppLoginRequest("TV0001", "sai"));
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Contains("chưa đúng", (await wrong.Content.ReadFromJsonAsync<AppMessageDto>(Json))!.Message);
        Assert.Equal(HttpStatusCode.OK, (await bob.PostAsync("/khach/api/app/phien/dang-nhap", new AppLoginRequest("TV0001", "CinemaDemo26!"))).StatusCode);
        var member = await bob.SessionAsync();
        Assert.True(member.IsMember);
        Assert.False(string.IsNullOrEmpty(member.Name));
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.PostAsync($"/khach/api/app/phim/{movieId}/danh-gia", new AppReviewRequest(5, "Hay"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bob.PostAsync("/khach/api/app/phien/dang-xuat")).StatusCode);
        Assert.False((await bob.SessionAsync()).SignedIn);
        await app.StopAsync();
    }
}
