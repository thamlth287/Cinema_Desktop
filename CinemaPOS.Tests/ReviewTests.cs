using System.Net;
using System.Text.Json;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace CinemaPOS.Tests;

public class ReviewTests
{
    private sealed class Gemini : HttpMessageHandler
    {
        public Queue<string> Results { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var text = Results.Dequeue();
            var body = JsonSerializer.Serialize(new { candidates = new[] { new { finishReason = "STOP", content = new { parts = new[] { new { text } } } } } });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task ModerationVisibilityAndCachedSummariesFollowPublicDecisions()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            { ["GEMINI_API_KEY"] = "test", ["Reviews:RefreshThreshold"] = "2" }).Build();
        var gemini = new Gemini();
        using var http = new HttpClient(gemini);
        var service = new ReviewService(db, new LlmGateway(http, config), config, NullLogger<ReviewService>.Instance);
        var movie = new Movie { Title = "Phim" };
        int number = 0;
        async Task<MovieReview> Add(string result)
        {
            number++;
            var review = new MovieReview { Movie = movie, Member = new Member { Code = $"M{number}", Phone = $"{number}" },
                Rating = 4, Content = "Đánh giá " + number, CinemaId = 1 };
            db.Add(review);
            await db.SaveChangesAsync();
            gemini.Results.Enqueue(result);
            if (number is 3 or 5) gemini.Results.Enqueue("""{"pros":["Diễn xuất"],"cons":[],"overall":"Cho khán giả yêu phim."}""");
            await service.ModerateAsync(review, default);
            await db.Entry(review).ReloadAsync();
            return review;
        }
        const string approved = """{"isSpoiler":false,"isToxic":false,"sentiment":"Positive","reason":"Phù hợp"}""";
        Assert.Equal("PendingModeration", (await Add("{}")).Status);
        var toxic = await Add("""{"isSpoiler":false,"isToxic":true,"sentiment":"Negative","reason":"Spam"}""");
        Assert.Equal("Hidden", toxic.Status);
        var first = await Add(approved);
        Assert.Equal("Approved", first.Status);
        await Add(approved);
        Assert.Equal(1, await db.MovieReviewSummaries.Where(s => s.MovieId == movie.Id).Select(s => s.ReviewedCountAtGen).SingleAsync());
        await Add(approved);
        Assert.Equal(3, await db.MovieReviewSummaries.Where(s => s.MovieId == movie.Id).Select(s => s.ReviewedCountAtGen).SingleAsync());
        var spoiler = await Add("""{"isSpoiler":true,"isToxic":false,"sentiment":"Neutral","reason":"Kết phim"}""");
        Assert.True(spoiler.IsSpoiler);
        Assert.Equal("Approved", spoiler.Status);
        gemini.Results.Enqueue("invalid");
        await service.DecideAsync(first, false, false, default);
        Assert.False(await db.MovieReviewSummaries.AnyAsync(s => s.MovieId == movie.Id));
        Assert.Empty(gemini.Results);
    }
}
