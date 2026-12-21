using System.Net;
using System.Text;
using System.Text.Json;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared.Dtos;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace CinemaPOS.Tests;

// Kiểm thử các nâng cấp AI theo SRS v3: AI Orchestration, Text-to-SQL, Review, Chatbot.
public class AiImprovementTests
{
    private static IConfiguration Config(params (string Key, string Value)[] extra)
    {
        var values = new Dictionary<string, string?> { ["Ai:ApiKey"] = "stub", ["Ai:RetryDelayMs"] = "0" };
        foreach (var (k, v) in extra) values[k] = v;
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static string Reply(string text) => JsonSerializer.Serialize(new { candidates = new[] {
        new { finishReason = "STOP", content = new { parts = new[] { new { text } } } } } });

    private static string UserText(string body) => JsonDocument.Parse(body).RootElement
        .GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()!;

    private sealed class Scripted : HttpMessageHandler
    {
        public Queue<HttpResponseMessage> Responses { get; } = new();
        public List<(string Url, string Body)> Requests { get; } = [];
        public void Ok(string text) => Responses.Enqueue(new(HttpStatusCode.OK) { Content = new StringContent(Reply(text), Encoding.UTF8, "application/json") });
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add((request.RequestUri!.ToString(), await request.Content!.ReadAsStringAsync(ct)));
            return Responses.Dequeue();
        }
    }

    // ===== AI Orchestration =====

    [Fact]
    public async Task GatewayRetriesOnceWhenProviderIsBusyAndUsesTheFeatureModel()
    {
        var handler = new Scripted();
        handler.Responses.Enqueue(new(HttpStatusCode.ServiceUnavailable));
        handler.Ok("{}");
        var gateway = new LlmGateway(new HttpClient(handler), Config(("Ai:Model", "base-model"), ("Ai:Analyst:Model", "sql-model")));
        using var doc = await gateway.GenerateAsync(AiFeature.Analyst, new { x = 1 }, default);
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r => Assert.Contains("/models/sql-model:generateContent", r.Url));
        Assert.Equal("base-model", gateway.ModelFor(AiFeature.Chat));
    }

    [Fact]
    public async Task GatewayStopsAfterTheRetryBudget()
    {
        var handler = new Scripted();
        handler.Responses.Enqueue(new(HttpStatusCode.TooManyRequests));
        handler.Responses.Enqueue(new(HttpStatusCode.TooManyRequests));
        var gateway = new LlmGateway(new HttpClient(handler), Config());
        await Assert.ThrowsAsync<HttpRequestException>(() => gateway.GenerateAsync(AiFeature.Chat, new { }, default));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public void GatewayFallsBackToLegacyKeys()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["GEMINI_API_KEY"] = "k", ["BookingChat:Model"] = "legacy" }).Build();
        var gateway = new LlmGateway(new HttpClient(), config);
        Assert.True(gateway.IsConfigured);
        Assert.Equal("legacy", gateway.ModelFor(AiFeature.Review));
        Assert.False(new LlmGateway(new HttpClient(), new ConfigurationBuilder().Build()).IsConfigured);
    }

    // ===== Text-to-SQL =====

    [Theory]
    [InlineData("line", "BusinessMonth", 3, "line")]
    [InlineData("line", "ProductName", 3, "bar")]      // không có trục thời gian thì không vẽ đường
    [InlineData("pie", "ProductName", 4, "pie")]
    [InlineData("pie", "ProductName", 12, "bar")]      // quá nhiều phần cho biểu đồ tròn
    [InlineData(null, "BusinessDate", 5, "line")]
    [InlineData("hack", "CinemaName", 2, "bar")]
    [InlineData("none", "CinemaName", 1, "none")]
    public void ChartSuggestionIsCheckedAgainstTheData(string? suggested, string firstColumn, int count, string expected)
    {
        var bars = Enumerable.Range(1, count).Select(i => new AnalystBar("L" + i, i * 10)).ToList();
        Assert.Equal(expected, TextToSqlService.ChooseChart(suggested, [firstColumn, "Value"], bars));
    }

    [Fact]
    public void ExplanationMayOnlyQuoteNumbersFromTheResult()
    {
        List<List<string?>> rows = [["Combo Couple", "1250000.00"], ["Combo Solo", "85.50"]];
        Assert.True(TextToSqlService.IsGrounded("Combo Couple dẫn đầu với 1.250.000 ₫, Combo Solo 85,5.", rows));
        Assert.True(TextToSqlService.IsGrounded("Có 2 combo, Combo Couple bán chạy nhất.", rows));
        Assert.False(TextToSqlService.IsGrounded("Combo Couple đạt 9.990.000 ₫.", rows));
        Assert.False(TextToSqlService.IsGrounded("", rows));
    }

    [Fact]
    public async Task ExplanationFallsBackToTheTemplateWhenTheModelInventsNumbers()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        var handler = new Scripted();
        var service = new TextToSqlService(db, new LlmGateway(new HttpClient(handler), Config()), Config());
        var result = new AnalystResult("Mẫu", "SQL", ["ProductName", "SUM_QuantitySold"],
            [["Combo Couple", "120"], ["Combo Solo", "80"]], [new("Combo Couple", 120), new("Combo Solo", 80)], "bar");

        handler.Ok("""{"answer":"Combo Couple bán chạy nhất với 120 phần, hơn Combo Solo (80)."}""");
        Assert.StartsWith("Combo Couple bán chạy nhất", (await service.ExplainAsync("Combo nào bán chạy?", result, default)).Answer);

        handler.Ok("""{"answer":"Combo Couple bán 450 phần."}""");
        Assert.Equal("Mẫu", (await service.ExplainAsync("Combo nào bán chạy?", result, default)).Answer);

        handler.Responses.Enqueue(new(HttpStatusCode.BadRequest));
        Assert.Equal("Mẫu", (await service.ExplainAsync("Combo nào bán chạy?", result, default)).Answer);
        // Dữ liệu gửi cho LLM giữ nguyên tiếng Việt, không mã hóa \uXXXX
        Assert.Contains("\"question\":\"Combo nào bán chạy?\"", UserText(handler.Requests[0].Body));
    }

    // ===== Review =====

    [Fact]
    public async Task PendingReviewsAreRetriedWithMovieContextAndStopAfterRepeatedFailures()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var movie = new Movie { Title = "Biệt Đội Ngân Hà", Genre = "Khoa học viễn tưởng", Description = "Phi hành đoàn tìm đường về Trái Đất." };
        var old = DateTime.UtcNow.AddMinutes(-10);
        for (int i = 1; i <= 3; i++)
            db.Add(new MovieReview { Movie = movie, Member = new Member { Code = $"M{i}", Phone = $"{i}" }, CinemaId = 1,
                Rating = 4, Content = "Đánh giá " + i, CreatedAtUtc = old });
        db.Add(new MovieReview { Movie = movie, Member = new Member { Code = "M9", Phone = "9" }, CinemaId = 1, Rating = 5, Content = "Vừa gửi" });
        await db.SaveChangesAsync();

        var handler = new Scripted();
        handler.Ok("""{"isSpoiler":true,"isToxic":false,"sentiment":"Neutral","reason":"Tiết lộ kết phim"}""");
        handler.Responses.Enqueue(new(HttpStatusCode.BadRequest));   // LLM gián đoạn từ đánh giá thứ hai
        handler.Responses.Enqueue(new(HttpStatusCode.BadRequest));
        handler.Ok("""{"isSpoiler":false,"isToxic":false,"sentiment":"Positive","reason":"Không được gọi tới"}""");
        var service = new ReviewService(db, new LlmGateway(new HttpClient(handler), Config()), Config(), NullLogger<ReviewService>.Instance);

        var retryAt = new Dictionary<int, DateTime>();
        Assert.Equal(1, await service.ModeratePendingAsync(10, TimeSpan.FromMinutes(1), default, retryAt: retryAt));
        Assert.Equal(2, retryAt.Count);
        Assert.Equal(3, handler.Requests.Count);           // 2 lỗi liên tiếp thì dừng, chưa gọi lại lần thứ tư
        Assert.Contains("Phi hành đoàn tìm đường về Trái Đất.", UserText(handler.Requests[0].Body));
        var statuses = await db.MovieReviews.OrderBy(r => r.Id).Select(r => r.Status).ToListAsync();
        Assert.Equal(["Approved", "PendingModeration", "PendingModeration", "PendingModeration"], statuses);
        await db.MovieReviews.Where(r => r.Id == 4).ExecuteUpdateAsync(u => u.SetProperty(r => r.CreatedAtUtc, old));
        Assert.Equal(1, await service.ModeratePendingAsync(1, TimeSpan.FromMinutes(1), default, service.LastAttemptedReviewId, retryAt));
        Assert.Equal("Approved", await db.MovieReviews.Where(r => r.Id == 4).Select(r => r.Status).SingleAsync());
        Assert.True(await db.MovieReviews.Where(r => r.Id == 1).Select(r => r.IsSpoiler).SingleAsync());
    }

    // ===== Chatbot =====

    [Theory]
    [InlineData("Bạn muốn xem phim hành động hay hoạt hình?", true)]
    [InlineData("Suất 19:30 còn ghế, bạn đặt không?", false)]
    [InlineData("Vé này giá tám mươi nghìn đồng nhé?", false)]
    [InlineData("", false)]
    public void ClarifyingQuestionsCannotCarryInventedFacts(string question, bool kept) =>
        Assert.Equal(kept ? question : null, BookingChatService.SafeClarification(question));

    [Fact]
    public void CombosFollowGroupSizeFamilyAndLateShows()
    {
        ProductDto Combo(int id, string name, decimal price) => new(id, "C" + id, name, "Combo", price, true, "", 10);
        List<ProductDto> combos = [Combo(1, "Combo Solo", 85000), Combo(2, "Combo Couple", 125000), Combo(3, "Combo Gia đình", 199000)];
        var counts = new Dictionary<int, (int Drinks, int Items)> { [1] = (1, 2), [2] = (2, 3), [3] = (3, 6) };

        Assert.Equal(1, BookingChatService.RankCombos(combos, counts, 1, null, null)[0].Id);
        Assert.Equal(2, BookingChatService.RankCombos(combos, counts, 2, null, new(null, "T13", 20, "COUPLE"))[0].Id);
        Assert.Equal(3, BookingChatService.RankCombos(combos, counts, 4, null, new("Hoạt hình", "P", 10, "ADULT"))[0].Id);
        Assert.Equal(3, BookingChatService.RankCombos(combos, counts, 1, "gia đình", null)[0].Id);
    }

    [Fact]
    public async Task PlannerSendsSessionStateAndAcceptsTheFirstOfParallelCalls()
    {
        var handler = new Scripted();
        var body = """
            {"candidates":[{"finishReason":"STOP","content":{"parts":[
            {"functionCall":{"name":"clarify","args":{"question":"Bạn đi mấy người?"}}},
            {"functionCall":{"name":"search_movies_and_showtimes","args":{}}}]}}]}
            """;
        handler.Responses.Enqueue(new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        var planner = new BookingChatPlanner(new LlmGateway(new HttpClient(handler), Config()));
        var call = await planner.PlanAsync([], "Đặt vé", default, "Đang giữ suất #7, ghế E5, E6.");
        Assert.Equal("clarify", call!.Name);
        Assert.Equal("Bạn đi mấy người?", call.Args.Question);
        var request = JsonDocument.Parse(handler.Requests[0].Body).RootElement;
        var instruction = request.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString();
        // Trạng thái đi cùng tin nhắn mới nhất; phần prompt cố định không đổi giữa các lượt để Gemini cache được
        Assert.DoesNotContain("Đang giữ suất #7", instruction);
        var latest = request.GetProperty("contents")[0].GetProperty("parts");
        Assert.Contains("Đang giữ suất #7", latest[0].GetProperty("text").GetString());
        Assert.Equal("Đặt vé", latest[1].GetProperty("text").GetString());
    }
}
