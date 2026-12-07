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

// Chọn loại vé khi đặt online (POS-03): Adult / U22 / Children cho ghế thường, Couple / Couple U22 cho ghế đôi.
public class CustomerTicketTypeTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task CustomerPicksTicketTypePerSeatAndPaysThatPrice()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(CustomerPortalModel).Assembly.GetName().Name });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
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
        int showId, movieId, single;
        List<int> pair;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await SeedData.InitializeAsync(db);
            var show = await db.Showtimes.Where(s => !s.Room.Cinema.IsDemo && s.StartAt > DateTime.UtcNow.AddHours(3)
                && s.Room.Seats.Any(x => x.CoupleGroup != null)).OrderBy(s => s.StartAt).FirstAsync();
            (showId, movieId) = (show.Id, show.MovieId);
            await db.Movies.Where(m => m.Id == movieId).ExecuteUpdateAsync(m => m.SetProperty(x => x.AgeRating, "P"));
            single = await db.Seats.Where(s => s.RoomId == show.RoomId && s.CoupleGroup == null && !s.IsBlocked).OrderBy(s => s.Row).ThenBy(s => s.Number).Select(s => s.Id).FirstAsync();
            var group = await db.Seats.Where(s => s.RoomId == show.RoomId && s.CoupleGroup != null).Select(s => s.CoupleGroup).FirstAsync();
            pair = await db.Seats.Where(s => s.RoomId == show.RoomId && s.CoupleGroup == group).Select(s => s.Id).ToListAsync();
        }
        app.UseAuthentication();
        app.MapControllers();
        app.MapRazorPages();
        await app.StartAsync();
        using var http = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer(), AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.Single()) };
        string token = "";
        async Task<T> Post<T>(string path, object body)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
            request.Headers.Add("RequestVerificationToken", token);
            var response = await http.SendAsync(request);
            return (await response.Content.ReadFromJsonAsync<T>(Json))!;
        }
        token = (await http.GetFromJsonAsync<CustomerSessionDto>("/khach/api/app/phien", Json))!.Token;
        await Post<AppMessageDto>("/khach/api/app/phien/khach", new { });
        token = (await http.GetFromJsonAsync<CustomerSessionDto>("/khach/api/app/phien", Json))!.Token;

        var map = await Post<AppSeatMapDto>($"/khach/api/app/suat/{showId}/giu", new AppSeatsRequest([single, pair[0]]));
        Assert.Equal(2, map.Bill.Count);
        var seatLine = map.Bill.Single(b => b.SeatId == single);
        var coupleLine = map.Bill.Single(b => b.SeatId != single);
        // Mặc định Adult / Couple; ghế thường đổi được sang U22, trẻ em; ghế đôi sang Couple U22
        Assert.Equal(("ADULT", "COUPLE"), (seatLine.Code, coupleLine.Code));
        Assert.Equal(["ADULT", "U22", "CHILD"], seatLine.Choices!.Select(c => c.Code));
        Assert.Equal(["COUPLE", "COUPLE_U22"], coupleLine.Choices!.Select(c => c.Code));

        map = await Post<AppSeatMapDto>($"/khach/api/app/suat/{showId}/loai-ve", new AppTicketTypeRequest(single, "U22"));
        map = await Post<AppSeatMapDto>($"/khach/api/app/suat/{showId}/loai-ve", new AppTicketTypeRequest(pair[1], "COUPLE_U22"));
        Assert.False(map.Failed);
        var u22 = seatLine.Choices!.Single(c => c.Code == "U22").Price;
        var coupleU22 = coupleLine.Choices!.Single(c => c.Code == "COUPLE_U22").Price;
        Assert.Equal(u22 + coupleU22, map.TicketTotal);
        Assert.Contains("giấy tờ", map.TicketNote);

        // Trang ghế web hiển thị cùng lựa chọn loại vé (danh sách chọn ở hóa đơn tạm tính)
        var html = await http.GetStringAsync($"/khach/ghe/{showId}");
        Assert.Contains("class=\"ticket-type\"", html);
        Assert.Contains("<option value=\"U22\" selected=\"selected\">", html);
        Assert.Contains("<option value=\"COUPLE_U22\" selected=\"selected\">", html);

        // Loại vé không hợp lệ cho ghế: không đổi
        var wrong = await Post<AppSeatMapDto>($"/khach/api/app/suat/{showId}/loai-ve", new AppTicketTypeRequest(single, "COUPLE"));
        Assert.True(wrong.Failed);
        Assert.Equal("U22", wrong.Bill.Single(b => b.SeatId == single).Code);

        // Phim T18: không bán vé trẻ em
        using (var scope = app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Movies.Where(m => m.Id == movieId).ExecuteUpdateAsync(m => m.SetProperty(x => x.AgeRating, "T18"));
        var adultOnly = await Post<AppSeatMapDto>($"/khach/api/app/suat/{showId}/loai-ve", new AppTicketTypeRequest(single, "CHILD"));
        Assert.True(adultOnly.Failed);
        Assert.DoesNotContain(adultOnly.Bill.Single(b => b.SeatId == single).Choices!, c => c.Code == "CHILD");

        // Báo giá và vé xuất ra đúng loại vé, đúng giá
        var quote = await Post<AppQuoteDto>("/khach/api/app/thanh-toan/bao-gia", new AppQuoteRequest(showId, [], null, PaymentMethods.QR, null));
        Assert.Equal(u22 + coupleU22, quote.Total);
        Assert.Equal(["Couple U22", "U22"], quote.Tickets.Select(t => t.Name).Order());
        var receipt = await Post<AppReceiptDto>("/khach/api/app/thanh-toan/xac-nhan", new AppConfirmRequest(showId, quote.QuoteToken!));
        Assert.Equal(u22 + coupleU22, receipt.Receipt!.NetAmount);
        Assert.Contains(receipt.Receipt.Tickets, t => t.TicketType == "U22");
        Assert.Contains(receipt.Receipt.Tickets, t => t.TicketType == "Couple U22");
        await app.StopAsync();
    }
}
