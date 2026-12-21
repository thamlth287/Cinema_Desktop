using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Pages;
using CinemaPOS.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CinemaPOS.Tests;

// Kiểm thử HTTP thật cho API widget: phiên khách bằng cookie, antiforgery, stream NDJSON, cách ly hội thoại, trang chủ có widget.
public class AiChatWidgetHttpTests
{
    [Fact]
    public async Task WidgetApiRequiresSessionAndAntiforgeryStreamsMessagesAndIsolatesCustomers()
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
            .AddScoped<MemberAccountService>().AddSingleton<ReviewModerationQueue>();
        builder.Services.AddHttpClient<LlmGateway>();   // không có khóa API → trợ lý dùng tìm kiếm thường
        builder.Services.AddScoped<BookingChatPlanner>().AddScoped<BookingChatService>().AddScoped<BookingChatComposer>()
            .AddScoped<BookingChatAgent>().AddScoped<ChatConversationService>();
        await using var app = builder.Build();
        using (var scope = app.Services.CreateScope()) await SeedData.InitializeAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
        app.UseAuthentication();
        app.MapControllers();
        app.MapRazorPages();
        await app.StartAsync();
        var baseUri = new Uri(app.Urls.Single());
        HttpClient Client() => new(new HttpClientHandler { CookieContainer = new CookieContainer(), AllowAutoRedirect = false }) { BaseAddress = baseUri };
        static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        static HttpRequestMessage Post(string path, string? token, object? body = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body ?? new { }) };
            if (token is not null) request.Headers.Add("RequestVerificationToken", token);
            return request;
        }

        using var alice = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await alice.GetAsync("/khach/api/tro-ly/tien-do")).StatusCode);
        var first = await Json(await alice.GetAsync("/khach/api/tro-ly"));
        Assert.False(first.GetProperty("signedIn").GetBoolean());
        Assert.Equal(6, first.GetProperty("starters").GetArrayLength());
        var token = first.GetProperty("token").GetString();

        // Chưa có phiên → 401; thiếu antiforgery token → 400
        Assert.Equal(HttpStatusCode.Unauthorized, (await alice.SendAsync(Post("/khach/api/tro-ly/tin-nhan", token, new { question = "hi" }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.SendAsync(Post("/khach/api/tro-ly/phien", null))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alice.SendAsync(Post("/khach/api/tro-ly/phien", token))).StatusCode);
        // Giống widget: sau khi tạo phiên lấy lại token (token gắn với danh tính hiện tại)
        var signed = await Json(await alice.GetAsync("/khach/api/tro-ly"));
        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync("/khach/api/tro-ly/tien-do")).StatusCode);
        Assert.True(signed.GetProperty("signedIn").GetBoolean());
        token = signed.GetProperty("token").GetString();

        var stream = await alice.SendAsync(Post("/khach/api/tro-ly/tin-nhan", token, new { question = "co khuyen mai gi khong" }));
        Assert.True(stream.Content.Headers.ContentType?.MediaType == "application/x-ndjson", await stream.Content.ReadAsStringAsync());
        var lines = (await stream.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement).ToList();
        Assert.Equal("status", lines[0].GetProperty("type").GetString());
        var message = lines[^1];
        Assert.Equal("message", message.GetProperty("type").GetString());
        Assert.Contains("KM20VE", message.GetRawText());
        Assert.True(message.GetProperty("message").GetProperty("actions").GetArrayLength() > 0);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.SendAsync(Post("/khach/api/tro-ly/tin-nhan", token, new { question = new string('a', 601) }))).StatusCode);

        // Đóng/mở lại hoặc chuyển trang: lịch sử lấy lại từ server
        var history = await Json(await alice.GetAsync("/khach/api/tro-ly"));
        Assert.True(history.GetProperty("signedIn").GetBoolean());
        Assert.Equal(1, history.GetProperty("messages").GetArrayLength());

        // Khách khác không thấy hội thoại của Alice
        using var bob = Client();
        var bobView = await Json(await bob.GetAsync("/khach/api/tro-ly"));
        Assert.Equal(0, bobView.GetProperty("messages").GetArrayLength());

        // Cuộc trò chuyện mới
        Assert.Equal(HttpStatusCode.OK, (await alice.SendAsync(Post("/khach/api/tro-ly/moi", token))).StatusCode);
        Assert.Equal(0, (await Json(await alice.GetAsync("/khach/api/tro-ly"))).GetProperty("messages").GetArrayLength());

        // Widget có trên trang chủ, không còn iframe cũ
        var home = await alice.GetStringAsync("/khach");
        Assert.Contains("id=\"cinemahub-assistant\"", home);
        Assert.Contains("/customer/assistant.js", home);
        Assert.DoesNotContain("assistant-frame", home);
        await app.StopAsync();
    }
}
