using System.Net;
using System.Text;
using System.Text.Json;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace CinemaPOS.Tests;

// Tốc độ phản hồi: số lần gọi LLM nối tiếp trong một lượt chat (mỗi lần ~0,5–2 giây) và hạn giờ mỗi lần gọi.
public class AiChatSpeedTests
{
    private sealed class Llm : HttpMessageHandler
    {
        private readonly Queue<object[]> queue = new();
        public List<JsonElement> Requests { get; } = [];
        public TimeSpan Delay { get; set; }
        public Llm Respond(params object[] parts) { queue.Enqueue(parts); return this; }
        public static object Call(string name, object args) => new { functionCall = new { name, args } };
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone());
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
            if (queue.Count == 0) return new(HttpStatusCode.ServiceUnavailable);
            var body = JsonSerializer.Serialize(new { candidates = new[] { new { finishReason = "STOP", content = new { role = "model", parts = queue.Dequeue() } } } });
            return new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static async Task<(SqliteConnection, AppDbContext, BookingChatService, Showtime)> SeedAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await SeedData.InitializeAsync(db);
        var room = await db.Rooms.FirstAsync(r => !r.Cinema.IsDemo);
        var day = (DateTime.UtcNow + SeedData.VnOffset).Date.AddDays(10);
        var show = new Showtime { CinemaId = room.CinemaId, RoomId = room.Id, MovieId = await db.Movies.OrderBy(m => m.Id).Skip(2).Select(m => m.Id).FirstAsync(),
            StartAt = DateTime.SpecifyKind(day.AddHours(20) - SeedData.VnOffset, DateTimeKind.Utc) };
        show.EndAt = show.StartAt.AddHours(2);
        db.Showtimes.Add(show);
        await db.SaveChangesAsync();
        var rules = Options.Create(new PosRules());
        var booking = new BookingChatService(db, new SeatHoldService(db, rules, new ConfigurationBuilder().Build()), new PricingService(db, rules), new ProductService(db));
        return (connection, db, booking, show);
    }

    private static BookingChatAgent Agent(BookingChatService booking, Llm llm, params (string, string)[] extra)
    {
        var values = new Dictionary<string, string?> { ["Ai:ApiKey"] = "stub", ["Ai:RetryDelayMs"] = "0" };
        foreach (var (k, v) in extra) values[k] = v;
        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var gateway = new LlmGateway(new HttpClient(llm), config);
        return new BookingChatAgent(new BookingChatPlanner(gateway), booking, config, composer: new BookingChatComposer(gateway, config));
    }

    private static string Date(Showtime s) => (s.StartAt + SeedData.VnOffset).ToString("yyyy-MM-dd");

    [Fact]
    public async Task ASearchTurnNeedsTwoModelCallsBecauseFinishCarriesTheReply()
    {
        var (connection, db, booking, show) = await SeedAsync();
        await using var dbScope = db; await using var connScope = connection;
        var llm = new Llm()
            .Respond(Llm.Call("search_movies_and_showtimes", new { title = "biet doi", date = Date(show), from = "19:30" }))
            .Respond(Llm.Call("finish", new { reply = "Tối đó **Biệt Đội Ngân Hà** có suất **20:00**. Bạn đi mấy người?" }));
        var reply = await Agent(booking, llm).RunAsync(Guid.NewGuid(), [], "toi do co bdnh ko", DateTime.UtcNow.AddMinutes(15), null, default);
        Assert.Equal(2, reply!.LlmCalls);                 // trước đây: tìm suất → finish → soạn câu trả lời = 3 lần
        Assert.Equal(2, llm.Requests.Count);
        Assert.StartsWith("Tối đó **Biệt Đội Ngân Hà**", ChatUi.Read(reply.UiJson)!.Text);
        // Phần prompt cố định giống hệt nhau giữa các lần gọi (Gemini cache được)
        Assert.Equal(llm.Requests[0].GetProperty("systemInstruction").GetRawText(), llm.Requests[1].GetProperty("systemInstruction").GetRawText());
    }

    [Fact]
    public async Task ParallelReadOnlyCallsRunInOneStep()
    {
        var (connection, db, booking, show) = await SeedAsync();
        await using var dbScope = db; await using var connScope = connection;
        var llm = new Llm()
            .Respond(Llm.Call("get_movie_info", new { title = "Biệt Đội Ngân Hà" }), Llm.Call("get_promotions", new { }))
            .Respond(Llm.Call("finish", new { reply = "Phim đang được chấm cao và đang có mã **KM20VE** giảm tiền vé." }));
        var reply = await Agent(booking, llm).RunAsync(Guid.NewGuid(), [], "bdnh co hay ko, co khuyen mai gi ko", DateTime.UtcNow.AddMinutes(15), null, default);
        Assert.Equal("get_movie_info → get_promotions", reply!.Tool);
        Assert.Equal(2, reply.LlmCalls);                 // trước đây: 4 lần (hai công cụ nối tiếp + finish + soạn)
        var second = llm.Requests[1].GetProperty("contents");
        var responses = second[second.GetArrayLength() - 1].GetProperty("parts");
        Assert.Equal(2, responses.GetArrayLength());     // hai kết quả trả trong cùng một lượt, khớp hai functionCall
        Assert.Equal(2, second[second.GetArrayLength() - 2].GetProperty("parts").EnumerateArray().Count(p => p.TryGetProperty("functionCall", out _)));
        Assert.Contains("KM20VE", ChatUi.Read(reply.UiJson)!.Text);
    }

    [Fact]
    public async Task GreetingsTakeOneCallAndBookingActionsDoNotWaitForAnExtraCompose()
    {
        var (connection, db, booking, show) = await SeedAsync();
        await using var dbScope = db; await using var connScope = connection;
        var greet = new Llm().Respond(Llm.Call("finish", new { reply = "Chào bạn! Bạn muốn xem phim gì hôm nay?" }));
        var hello = await Agent(booking, greet).RunAsync(Guid.NewGuid(), [], "alo", DateTime.UtcNow.AddMinutes(15), null, default);
        Assert.Equal(1, hello!.LlmCalls);
        Assert.Equal("Chào bạn! Bạn muốn xem phim gì hôm nay?", ChatUi.Read(hello.UiJson)!.Text);

        // Giữ ghế rồi model kết thúc mà không viết reply: dùng câu dựng sẵn từ dữ liệu, không gọi thêm LLM để soạn
        var hold = new Llm()
            .Respond(Llm.Call("hold_seats_for_chat", new { showtimeId = show.Id, count = 2, ticketType = "ADULT" }))
            .Respond(Llm.Call("finish", new { }));
        var held = await Agent(booking, hold).RunAsync(Guid.NewGuid(), [], "lay 2 ghe giua", DateTime.UtcNow.AddMinutes(15), null, default);
        Assert.Equal(2, held!.LlmCalls);
        var text = ChatUi.Read(held.UiJson)!.Text;
        Assert.StartsWith("Mình đã giữ ghế **", text);
        Assert.Contains("tạm tính", text);

        // Reply có số bịa → bỏ, dùng câu dẫn dựng sẵn; không tốn thêm lần soạn
        var fake = new Llm()
            .Respond(Llm.Call("get_promotions", new { }))
            .Respond(Llm.Call("finish", new { reply = "Có mã giảm 99% cho bạn!" }));
        var promo = await Agent(booking, fake).RunAsync(Guid.NewGuid(), [], "khuyen mai", DateTime.UtcNow.AddMinutes(15), null, default);
        Assert.Equal(2, promo!.LlmCalls);
        Assert.DoesNotContain("99%", promo.UiJson);
    }

    [Fact]
    public async Task ASlowModelFallsBackToSearchInsteadOfKeepingTheCustomerWaiting()
    {
        var (connection, db, booking, show) = await SeedAsync();
        await using var dbScope = db; await using var connScope = connection;
        var slow = new Llm { Delay = TimeSpan.FromSeconds(10) }.Respond(Llm.Call("finish", new { reply = "x" }));
        var started = DateTime.UtcNow;
        var reply = await Agent(booking, slow, ("BookingChat:PlanSeconds", "2")).RunAsync(Guid.NewGuid(), [], "khuyen mai", DateTime.UtcNow.AddMinutes(15), null, default);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(6));
        Assert.Equal("fallback_search", reply!.Tool);
        Assert.Contains("KM20VE", reply.Answer);
    }
}
