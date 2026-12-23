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

    // Bộ mẫu cố định để chấm kết quả thật khi chủ dự án chủ động bật kiểm thử có thể tính phí.
    [Fact]
    public async Task LabeledReviewBenchmark()
    {
        var samples = new[] {
            ("Hình ảnh đẹp, nhạc phim rất hay.", false),
            ("Nhịp phim chậm, đoạn giữa kéo dài.", false),
            ("Nhạc hay nhưng nhịp kể quá chậm.", false),
            ("Cuối phim, chính người anh trai là kẻ đánh cắp bức tranh.", true),
            ("Ở cảnh cuối, Minh tự đốt bức tranh rồi đầu thú.", true)
        };
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var movie = new Movie { Title = "Khung tranh", Description = "Minh điều tra vụ mất tranh tại bảo tàng." };
        var live = Environment.GetEnvironmentVariable("CINEMA_REVIEW_BENCHMARK") == "1";
        var fake = new Gemini();
        using var http = live ? new HttpClient() : new HttpClient(fake);
        var config = live ? new ConfigurationBuilder().AddEnvironmentVariables().Build()
            : new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> { ["Ai:ApiKey"] = "stub" }).Build();
        var service = new ReviewService(db, new LlmGateway(http, config), config, NullLogger<ReviewService>.Instance);
        int correct = 0;
        foreach (var (content, spoiler) in samples)
        {
            var row = new MovieReview { Movie = movie, GuestCartId = Guid.NewGuid(), Rating = 4, Content = content };
            db.Add(row);
            await db.SaveChangesAsync();
            if (!live) fake.Results.Enqueue(JsonSerializer.Serialize(new { isSpoiler = spoiler, isToxic = false,
                sentiment = "Neutral", reason = "Kiểm thử" }));
            if (!live && correct == 0) fake.Results.Enqueue("""{"pros":["Nhạc hay"],"cons":[],"overall":"Nhạc hay."}""");
            Assert.True(await service.ModerateAsync(row, default));
            if (await db.MovieReviews.Where(r => r.Id == row.Id).Select(r => r.IsSpoiler).SingleAsync() == spoiler) correct++;
        }
        if (!live) fake.Results.Enqueue("""{"pros":["Nhạc hay"],"cons":["Nhịp chậm"],"overall":"Nhạc hay, nhịp chậm."}""");
        Assert.True(await service.RefreshAsync(movie.Id, true, default));
        var summary = await db.MovieReviewSummaries.AsNoTracking().SingleAsync();
        Console.WriteLine($"Source={(live ? "Gemini" : "fixture")}, spoiler={correct}/{samples.Length}");
        Assert.Equal(samples.Length, correct);
        Assert.Equal(3, summary.SampleSize);
        var parsed = ReviewSummary.From(summary)!;
        Assert.Contains("nhac", ChatText.Normalize(string.Join(" ", parsed.Pros)));
        Assert.Contains("cham", ChatText.Normalize(string.Join(" ", parsed.Cons)));
        Assert.DoesNotContain("dau thu", ChatText.Normalize(parsed.Overall));
    }

    [Fact]
    public async Task SummaryRetryRecoversAfterModerationSucceededButGenerationFailed()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["GEMINI_API_KEY"] = "test" }).Build();
        var gemini = new Gemini();
        using var http = new HttpClient(gemini);
        var service = new ReviewService(db, new LlmGateway(http, config), config, NullLogger<ReviewService>.Instance);
        var review = new MovieReview { Movie = new Movie { Title = "Phim" },
            Member = new Member { Code = "M1", Phone = "1" }, CinemaId = 1, Rating = 4, Content = "Diễn xuất tốt" };
        var spoiler = new MovieReview { Movie = new Movie { Title = "Phim khác" }, Member = review.Member,
            CinemaId = 1, Rating = 4, Content = "Kết phim", Status = "Approved", IsSpoiler = true };
        db.AddRange(review, spoiler);
        await db.SaveChangesAsync();

        gemini.Results.Enqueue("""{"isSpoiler":false,"isToxic":false,"sentiment":"Positive","reason":"Phù hợp"}""");
        gemini.Results.Enqueue("invalid");
        Assert.True(await service.ModerateAsync(review, default));
        Assert.Equal("Approved", await db.MovieReviews.Where(r => r.Id == review.Id).Select(r => r.Status).SingleAsync());
        Assert.Empty(await db.MovieReviewSummaries.ToListAsync());

        gemini.Results.Enqueue("""{"pros":["Diễn xuất"],"cons":[],"overall":"Diễn xuất được khen."}""");
        await service.RetryMissingSummariesAsync(0, 10, default);
        await service.RetryMissingSummariesAsync(0, 10, default);

        var summary = Assert.Single(await db.MovieReviewSummaries.ToListAsync());
        Assert.Equal(review.MovieId, summary.MovieId);
        Assert.Equal(1, summary.SampleSize);
        for (int i = 1; i <= 5; i++)
        {
            db.Add(new MovieReview { MovieId = review.MovieId, CinemaId = review.CinemaId,
                Member = new Member { Code = $"TH{i}", Phone = $"090123450{i}" }, Status = "Approved", Rating = 4, Content = "Hay" });
            await db.SaveChangesAsync();
            if (i == 5) gemini.Results.Enqueue("""{"pros":["Diễn xuất"],"cons":[],"overall":"Diễn xuất được khen."}""");
            await service.RefreshAsync(review.MovieId, false, default);
            Assert.Equal(i == 5 ? 6 : 1, await db.MovieReviewSummaries.Select(s => s.SampleSize).SingleAsync());
        }
        summary.LastGeneratedAt = DateTime.UtcNow.AddDays(-2);
        db.Add(new MovieReview { MovieId = review.MovieId, CinemaId = review.CinemaId, Status = "Approved",
            Member = new Member { Code = "TH6", Phone = "0901234506" }, Rating = 5, Content = "Rất hay" });
        await db.SaveChangesAsync();
        gemini.Results.Enqueue("""{"pros":["Diễn xuất"],"cons":[],"overall":"Diễn xuất được khen."}""");
        await service.RetryMissingSummariesAsync(0, 10, default);
        Assert.Equal(7, await db.MovieReviewSummaries.Select(s => s.SampleSize).SingleAsync());
        Assert.Equal("Diễn xuất được khen.", summary.OverallSummary);
        Assert.Empty(gemini.Results);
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

        // Quản lý duyệt lại bài bị AI gắn nhầm Toxic phải xóa cờ IsToxic để hiển thị đồng nhất và tính vào tóm tắt.
        gemini.Results.Enqueue("""{"pros":["Ổn"],"cons":[],"overall":"Đáng xem."}""");
        Assert.True(await service.DecideAsync(toxic, true, false, default));
        await db.Entry(toxic).ReloadAsync();
        Assert.Equal("Approved", toxic.Status);
        Assert.False(toxic.IsToxic);

        // Tác giả vẫn xem được đánh giá PendingModeration của chính mình, khách khác không thấy.
        var pending = await db.MovieReviews.SingleAsync(r => r.Status == "PendingModeration");
        var owner = new ChatCustomer(Guid.NewGuid(), DateTime.UtcNow.AddMinutes(15), pending.MemberId, "Owner");
        var other = new ChatCustomer(Guid.NewGuid(), DateTime.UtcNow.AddMinutes(15), 9999, "Other");
        Assert.Equal(pending.Id, (await service.FindMyReviewAsync(movie.Id, owner, default))?.Id);
        Assert.Null(await service.FindMyReviewAsync(movie.Id, other, default));
    }
}
