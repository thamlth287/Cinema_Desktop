using System.Net;
using System.Text.RegularExpressions;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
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

public class CustomerPortalRedirectTests
{
    [Fact]
    public async Task RegistrationAndLoginReturnToTheSelectedPortalPage()
    {
        await using var dbConnection = new SqliteConnection("Data Source=:memory:");
        await dbConnection.OpenAsync();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(CustomerPortalModel).Assembly.GetName().Name
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders().AddConsole();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(dbConnection));
        builder.Services.AddAuthentication().AddCookie("CustomerPortal");
        builder.Services.AddRazorPages();
        builder.Services.AddScoped<MemberAccountService>();
        builder.Services.AddScoped<SeatHoldService>();
        builder.Services.AddScoped<ReviewService>();
        builder.Services.AddHttpClient<LlmGateway>();
        builder.Services.AddSingleton<ReviewModerationQueue>();
        await using var app = builder.Build();
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            db.Movies.Add(new Movie { Title = "Cinema Test" });
            await db.SaveChangesAsync();
        }
        app.MapRazorPages();
        await app.StartAsync();
        async Task Submit(string path, string handler, Dictionary<string, string> fields)
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                { BaseAddress = new Uri(app.Urls.Single()) };
            const string date = "2026-12-03";
            var form = await client.GetStringAsync($"{path}?login=true&date={date}");
            fields["__RequestVerificationToken"] = Regex.Match(form,
                """name="__RequestVerificationToken"[^>]*value="([^"]+)""").Groups[1].Value;
            using var response = await client.PostAsync($"{path}?handler={handler}&date={date}", new FormUrlEncodedContent(fields));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal($"{path}?date={date}", response.Headers.Location?.OriginalString);
            Assert.Contains("Portal Test", await client.GetStringAsync(response.Headers.Location));
        }

        const string phone = "0900000123", password = "PortalTest123";
        await Submit("/khach", "Register", new() { ["fullName"] = "Portal Test", ["phone"] = phone,
            ["newPassword"] = password, ["confirmPassword"] = password });
        await Submit("/khach", "Login", new() { ["code"] = phone, ["password"] = password });
        await Submit("/khach/1", "Login", new() { ["code"] = phone, ["password"] = password });
    }
}
