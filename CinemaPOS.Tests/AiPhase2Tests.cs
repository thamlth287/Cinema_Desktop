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

// Kiểm thử đợt sửa 2: tài khoản thành viên, chatbot nhiều bước, Text-to-SQL có WHERE và so sánh kỳ.
public class AiPhase2Tests
{
    private static async Task<(SqliteConnection, AppDbContext)> NewDbAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        return (connection, db);
    }

    private static IConfiguration Config(params (string Key, string? Value)[] values)
    {
        var dict = new Dictionary<string, string?> { ["Ai:ApiKey"] = "stub", ["Ai:RetryDelayMs"] = "0" };
        foreach (var (k, v) in values) dict[k] = v;
        return new ConfigurationBuilder().AddInMemoryCollection(dict).Build();
    }

    // ===== Mục 1: tài khoản thành viên Cổng khách =====

    [Fact]
    public async Task CustomersCanRegisterActivateCounterCardsAndLogInByCodeOrPhone()
    {
        var (connection, db) = await NewDbAsync();
        await using var _ = db; using var __ = connection;
        db.Members.Add(new Member { Code = "TV0001", FullName = "Thẻ tại quầy", Phone = "0912345678" });
        await db.SaveChangesAsync();
        var accounts = new MemberAccountService(db, Config());

        var created = await accounts.RegisterAsync("Nguyễn Mới", "0900 111 222", "matkhau123", null, default);
        Assert.Null(created.Error);
        Assert.Equal("0900111222", created.Member!.Phone);
        Assert.StartsWith("TV", created.Member.Code);

        Assert.NotNull((await accounts.RegisterAsync("Ai đó", "0900111222", "matkhau123", null, default)).Error);   // trùng SĐT
        Assert.NotNull((await accounts.RegisterAsync("Ngắn", "0911000000", "123", null, default)).Error);          // mật khẩu ngắn
        // Thẻ làm tại quầy: phải có mã in trên thẻ mới kích hoạt được
        Assert.NotNull((await accounts.RegisterAsync("Kẻ lạ", "0912345678", "matkhau123", null, default)).Error);
        Assert.NotNull((await accounts.RegisterAsync("Kẻ lạ", "0912345678", "matkhau123", "TV9999", default)).Error);
        Assert.Null((await accounts.RegisterAsync("Chủ thẻ", "0912345678", "matkhau456", "tv0001", default)).Error);
        Assert.NotNull((await accounts.RegisterAsync("Chủ thẻ", "0912345678", "matkhau789", "TV0001", default)).Error); // đã kích hoạt

        Assert.Equal("TV0001", (await accounts.VerifyAsync("tv0001", "matkhau456", default))?.Code);
        Assert.Equal("TV0001", (await accounts.VerifyAsync("0912 345 678", "matkhau456", default))?.Code);
        Assert.Null(await accounts.VerifyAsync("TV0001", "sai-mat-khau", default));
        Assert.Null(await accounts.VerifyAsync("TV4040", "matkhau456", default));
    }

    [Fact]
    public async Task ConfiguredLegacyPasswordsStillWork()
    {
        var (connection, db) = await NewDbAsync();
        await using var _ = db; using var __ = connection;
        db.Members.Add(new Member { Code = "TV0007", FullName = "Cũ", Phone = "0977000000" });
        await db.SaveChangesAsync();
        var accounts = new MemberAccountService(db, Config(("CustomerPortal:PasswordHashes:TV0007", BCrypt.Net.BCrypt.HashPassword("cu-123456"))));
        Assert.NotNull(await accounts.VerifyAsync("TV0007", "cu-123456", default));
        Assert.NotNull((await accounts.RegisterAsync("Cũ", "0977000000", "moi-123456", "TV0007", default)).Error);
    }

    // ===== Mục 2: chatbot nhiều bước =====

    private sealed class Scripted : HttpMessageHandler
    {
        public Queue<Func<HttpResponseMessage>> Responses { get; } = new();
        public List<string> Bodies { get; } = [];
        public void Call(string name, object args) => Responses.Enqueue(() => Ok(JsonSerializer.Serialize(new { candidates = new[] {
            new { finishReason = "STOP", content = new { role = "model", parts = new object[] {
                new { functionCall = new { name, args } , thoughtSignature = "sig-" + name } } } } } })));
        public void Reply(string text) => Responses.Enqueue(() => Ok(JsonSerializer.Serialize(new { candidates = new[] {
            new { finishReason = "STOP", content = new { role = "model", parts = new object[] {
                new { text = JsonSerializer.Serialize(new { reply = text }) } } } } } })));
        private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            return Responses.Dequeue()();
        }
    }

    private static async Task<(SqliteConnection, AppDbContext, Guid)> ChatDbAsync()
    {
        var (connection, db) = await NewDbAsync();
        var region = new Region { Name = "HN" };
        var cinema = new Cinema { Code = "HN01", Name = "Rạp A", Region = region };
        var room = new Room { Name = "P1", Cinema = cinema };
        for (int i = 1; i <= 4; i++) room.Seats.Add(new Seat { Row = "E", Number = i });
        var movie = new Movie { Title = "Biệt Đội Ngân Hà", Genre = "Khoa học viễn tưởng", AgeRating = "T13", DurationMinutes = 120,
            Description = "Phi hành đoàn tìm đường về Trái Đất.",
            ReviewSummary = new MovieReviewSummary { ProsJson = """["Kỹ xảo đẹp"]""", ConsJson = """["Hơi dài"]""",
                OverallSummary = "Hợp khán giả mê khoa học viễn tưởng.", ReviewedCountAtGen = 3, LastGeneratedAt = DateTime.UtcNow } };
        var start = DateTime.UtcNow.AddHours(3);
        db.Showtimes.Add(new Showtime { Movie = movie, Room = room, CinemaId = 0, StartAt = start, EndAt = start.AddHours(2) });
        db.AddRange(region, cinema);
        await db.SaveChangesAsync();
        await db.Showtimes.ExecuteUpdateAsync(u => u.SetProperty(s => s.CinemaId, cinema.Id));
        return (connection, db, Guid.NewGuid());
    }

    private static BookingChatAgent Agent(AppDbContext db, HttpMessageHandler handler, bool compose = false)
    {
        var config = Config();
        var rules = Options.Create(new PosRules());
        var booking = new BookingChatService(db, new SeatHoldService(db, rules, config), new PricingService(db, rules), new ProductService(db));
        var llm = new LlmGateway(new HttpClient(handler), config);
        return new BookingChatAgent(new BookingChatPlanner(llm), booking, config,
            composer: compose ? new BookingChatComposer(llm, config) : null);
    }

    // Lời tư vấn trả lời đúng câu hỏi, đặt trước dữ liệu gốc; chỉ giữ khi mọi con số có trong kết quả công cụ (BR-15)
    [Fact]
    public async Task ChatLeadsWithASpecificGroundedAdviceAndFallsBackToToolResults()
    {
        var (connection, db, cart) = await ChatDbAsync();
        await using var _ = db; using var __ = connection;
        var show = await db.Showtimes.SingleAsync();
        var time = (show.StartAt + SeedData.VnOffset).ToString("HH:mm");
        var date = (show.StartAt + SeedData.VnOffset).ToString("yyyy-MM-dd");

        var handler = new Scripted();
        handler.Call("get_movie_info", new { title = "Biệt Đội" });
        handler.Call("search_movies_and_showtimes", new { title = "Biệt Đội", date });
        handler.Call("finish", new { });
        handler.Reply($"Biệt Đội Ngân Hà hợp với bạn nếu mê khoa học viễn tưởng: khán giả khen kỹ xảo đẹp, chỉ chê hơi dài. " +
            $"Hôm nay còn suất #{show.Id} lúc {time} với 4 ghế trống. Bạn muốn giữ mấy ghế?");
        var reply = await Agent(db, handler, compose: true).RunAsync(cart, [], "Biệt Đội có hay không, hôm nay chiếu mấy giờ?",
            DateTime.UtcNow.AddMinutes(15), null, default);
        Assert.StartsWith("Biệt Đội Ngân Hà hợp với bạn", reply!.Answer);
        Assert.Contains("ghế trống", reply.Answer);                                   // dữ liệu gốc vẫn hiển thị
        Assert.DoesNotContain("Bạn chọn suất nào để xem giá", reply.Answer);          // câu hỏi khuôn mẫu nhường cho lời tư vấn
        Assert.Equal(4, reply.LlmCalls);
        var composeBody = JsonDocument.Parse(handler.Bodies[3]).RootElement;
        Assert.False(composeBody.TryGetProperty("tools", out var __1));
        Assert.Contains("Phi hành đoàn", composeBody.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString());

        // Lời tư vấn bịa giá → bỏ, chỉ trả kết quả công cụ
        handler = new Scripted();
        handler.Call("search_movies_and_showtimes", new { title = "Biệt Đội", date });
        handler.Call("finish", new { });
        handler.Reply("Suất này giá chỉ 75.000 ₫, bạn đặt ngay nhé?");
        reply = await Agent(db, handler, compose: true).RunAsync(cart, [], "Còn suất Biệt Đội không?", DateTime.UtcNow.AddMinutes(15), null, default);
        Assert.StartsWith("#" + show.Id, reply!.Answer);
        Assert.DoesNotContain("75.000", reply.Answer);
        Assert.EndsWith("?", reply.Answer);

        // LLM lỗi ở bước soạn → vẫn trả kết quả công cụ
        handler = new Scripted();
        handler.Call("search_movies_and_showtimes", new { title = "Biệt Đội", date });
        handler.Call("finish", new { });
        handler.Responses.Enqueue(() => new HttpResponseMessage(HttpStatusCode.BadRequest));
        reply = await Agent(db, handler, compose: true).RunAsync(cart, [], "Còn suất Biệt Đội không?", DateTime.UtcNow.AddMinutes(15), null, default);
        Assert.StartsWith("#" + show.Id, reply!.Answer);
    }

    [Theory]
    [InlineData("Suất #12 lúc 20:30 còn 40 ghế, giá 95.000 ₫.", true)]
    [InlineData("Cả 2 phim đều hợp đi cùng con.", true)]
    [InlineData("Suất 21:15 còn chỗ.", false)]                      // giờ không có trong kết quả
    [InlineData("Giá vé chỉ 120.000 ₫.", false)]                    // giá bịa
    [InlineData("Mình đã thanh toán xong cho bạn.", false)]          // BR-16
    public void ComposedAdviceMayOnlyUseNumbersFromToolResults(string reply, bool ok) =>
        Assert.Equal(ok, BookingChatComposer.IsGrounded(reply, ["#12 · Biệt Đội (T13) · 20:30 05/12 · P1 · 40 ghế trống", "ADULT · STANDARD 95.000 ₫"]));

    [Fact]
    public async Task ChatChainsReadOnlyToolsAndSendsResultsBackToTheModel()
    {
        var (connection, db, cart) = await ChatDbAsync();
        await using var _ = db; using var __ = connection;
        var handler = new Scripted();
        handler.Call("get_movie_info", new { title = "Biệt Đội" });
        handler.Call("search_movies_and_showtimes", new { title = "Biệt Đội", date = (DateTime.UtcNow + SeedData.VnOffset).AddHours(3).ToString("yyyy-MM-dd") });
        handler.Call("finish", new { });

        var reply = await Agent(db, handler).RunAsync(cart, [], "Biệt Đội Ngân Hà có hay không, hôm nay chiếu mấy giờ?", DateTime.UtcNow.AddMinutes(15), null, default);

        Assert.NotNull(reply);
        Assert.Equal("get_movie_info → search_movies_and_showtimes", reply!.Tool);
        Assert.Contains("Hợp khán giả mê khoa học viễn tưởng.", reply.Answer);   // tóm tắt review từ cache
        Assert.Contains("ghế trống", reply.Answer);                               // kết quả tìm suất thật
        Assert.Equal(3, handler.Bodies.Count);
        // Bước 2 nhận lại kết quả bước 1 và chữ ký suy nghĩ của model
        var second = JsonDocument.Parse(handler.Bodies[1]).RootElement.GetProperty("contents");
        Assert.Equal("sig-get_movie_info", second[1].GetProperty("parts")[0].GetProperty("thoughtSignature").GetString());
        Assert.Contains("Phi hành đoàn", second[2].GetProperty("parts")[0].GetProperty("functionResponse")
            .GetProperty("response").GetProperty("result").GetString());
        var calls = JsonDocument.Parse(reply.ToolCallsJson!).RootElement;
        Assert.Equal(2, calls.GetArrayLength());
    }

    [Fact]
    public async Task ChatStopsAfterAStateChangingToolAndKeepsResultsWhenTheModelFailsMidway()
    {
        var (connection, db, cart) = await ChatDbAsync();
        await using var _ = db; using var __ = connection;
        var handler = new Scripted();
        handler.Call("search_movies_and_showtimes", new { title = "Biệt Đội" });
        handler.Responses.Enqueue(() => new HttpResponseMessage(HttpStatusCode.BadRequest));
        var reply = await Agent(db, handler).RunAsync(cart, [], "Còn suất Biệt Đội không?", DateTime.UtcNow.AddMinutes(15), null, default);
        Assert.Equal("search_movies_and_showtimes", reply!.Tool);
        Assert.Equal(2, handler.Bodies.Count);

        handler.Bodies.Clear();
        handler.Call("cancel_hold", new { });
        handler.Call("search_movies_and_showtimes", new { });   // không được gọi tới
        reply = await Agent(db, handler).RunAsync(cart, [], "Hủy ghế giúp mình", DateTime.UtcNow.AddMinutes(15), null, default);
        Assert.Equal("cancel_hold", reply!.Tool);
        Assert.Single(handler.Bodies);

        handler.Responses.Clear();
        handler.Call("get_movie_info", new { title = "Biệt Đội" });
        handler.Call("get_movie_info", new { title = "Biệt Đội" });   // lặp lại y hệt → dừng
        reply = await Agent(db, handler).RunAsync(cart, [], "Phim này nói về gì?", DateTime.UtcNow.AddMinutes(15), null, default);
        Assert.Equal("get_movie_info", reply!.Tool);
    }

    // Khách nói luôn combo khi đặt: giữ ghế rồi lập đơn nháp trong cùng một lượt; sau khi giữ không chạy thao tác nào khác
    [Fact]
    public async Task ChatMayDraftRightAfterAHoldButNothingElse()
    {
        var (connection, db) = await NewDbAsync();
        await using var _ = db; using var __ = connection;
        await SeedData.InitializeAsync(db);
        var room = await db.Rooms.FirstAsync(r => !r.Cinema.IsDemo);
        var start = DateTime.UtcNow.AddDays(2);
        var show = new Showtime { CinemaId = room.CinemaId, RoomId = room.Id, MovieId = await db.Movies.Select(m => m.Id).FirstAsync(),
            StartAt = start, EndAt = start.AddHours(2) };
        db.Add(show);
        await db.SaveChangesAsync();
        var combo = await db.Products.Where(p => p.IsCombo).Select(p => p.Id).FirstAsync();
        var expiry = DateTime.UtcNow.AddMinutes(15);

        var handler = new Scripted();
        handler.Call("hold_seats_for_chat", new { showtimeId = show.Id, count = 1, ticketType = "ADULT" });
        handler.Call("create_online_booking_draft", new { showtimeId = show.Id, combos = new[] { new { productId = combo, quantity = 1 } } });
        var reply = await Agent(db, handler).RunAsync(Guid.NewGuid(), [], "Đặt 1 vé Adult kèm 1 combo, lập đơn luôn", expiry, null, default);
        Assert.Equal("hold_seats_for_chat → create_online_booking_draft", reply!.Tool);
        Assert.NotNull(reply.DraftKey);
        Assert.Contains("\n" + BookingChatService.HeldPrefix, "\n" + reply.Answer);
        Assert.DoesNotContain("Bạn muốn thêm combo nào", reply.Answer);   // câu hỏi của bước giữa đã được bước sau trả lời

        handler = new Scripted();
        handler.Call("hold_seats_for_chat", new { showtimeId = show.Id, count = 1, ticketType = "ADULT" });
        handler.Call("cancel_hold", new { showtimeId = show.Id });           // không được chạy sau khi vừa giữ
        var cart = Guid.NewGuid();
        reply = await Agent(db, handler).RunAsync(cart, [], "Giữ 1 ghế", expiry, null, default);
        Assert.Equal("hold_seats_for_chat", reply!.Tool);
        Assert.Equal(2, handler.Bodies.Count);
        Assert.True(await db.SeatHolds.AnyAsync(h => h.CartId == cart));
        Assert.EndsWith("?", reply.Answer);                                   // bước cuối giữ nguyên câu hỏi combo
    }

    [Theory]
    [InlineData("#1 · Phim A\nBạn chọn suất nào?", "#1 · Phim A")]
    [InlineData("Chỉ một dòng?", "Chỉ một dòng?")]
    [InlineData("Dòng 1\nDòng 2", "Dòng 1\nDòng 2")]
    public void IntermediateStepsDropOnlyTheirClosingQuestion(string answer, string expected) =>
        Assert.Equal(expected, BookingChatAgent.DropTrailingQuestion(answer));

    // ===== Mục 5: Text-to-SQL có WHERE =====

    [Fact]
    public void WhereFiltersAreParameterizedAndComputedColumnsAreFixedExpressions()
    {
        var query = AnalystSql.CompileQuery("SELECT MovieTitle, AVG(OccupancyRate) FROM vw_AI_ShowtimeOccupancy " +
            "WHERE Genre LIKE '%Hành động%' AND StartHour >= 20 GROUP BY MovieTitle ORDER BY 2 DESC", false);
        Assert.Contains("AND [Genre] LIKE @w0 AND DATEPART(HOUR, [StartTime]) >= @w1 GROUP BY [MovieTitle] ORDER BY 2 DESC", query.Sql);
        Assert.Equal([("@w0", (object)"%Hành động%"), ("@w1", 20m)], query.Parameters);

        var byHour = AnalystSql.Compile("SELECT StartHour, SUM(SoldSeats) FROM vw_AI_ShowtimeOccupancy GROUP BY StartHour ORDER BY 1", true);
        Assert.Contains("DATEPART(HOUR, [StartTime]) AS [StartHour]", byHour);
        Assert.EndsWith("GROUP BY DATEPART(HOUR, [StartTime]) ORDER BY 1 ASC", byHour);

        // Chuỗi chứa nháy và từ khóa SQL vẫn chỉ là giá trị tham số
        var injected = AnalystSql.CompileQuery("SELECT SUM(QuantitySold) FROM vw_AI_ProductSales WHERE ProductName = 'a''; DROP TABLE Orders --'", false);
        Assert.DoesNotContain("DROP", injected.Sql);
        Assert.Equal("a'; DROP TABLE Orders --", injected.Parameters[0].Value);
        // Từ AND nằm trong chuỗi không bị tách
        Assert.Single(AnalystSql.CompileQuery("SELECT SUM(QuantitySold) FROM vw_AI_ProductSales WHERE ProductName = 'Bắp AND nước'", false).Parameters);
    }

    [Theory]
    [InlineData("SELECT SUM(NetRevenue) FROM vw_AI_RevenueDaily WHERE CinemaId = 2")]
    [InlineData("SELECT SUM(NetRevenue) FROM vw_AI_RevenueDaily WHERE CinemaName = 'Rạp B'")]
    [InlineData("SELECT SUM(NetRevenue) FROM vw_AI_RevenueDaily WHERE BusinessDate >= '2026-01-01'")]
    [InlineData("SELECT SUM(QuantitySold) FROM vw_AI_ProductSales WHERE Category = 'Combo' OR 1 = 1")]
    [InlineData("SELECT SUM(QuantitySold) FROM vw_AI_ProductSales WHERE Category = 'Combo")]
    [InlineData("SELECT SUM(QuantitySold) FROM vw_AI_ProductSales WHERE Password = 'x'")]
    [InlineData("SELECT SUM(QuantitySold) FROM vw_AI_ProductSales WHERE QuantitySold LIKE 5")]
    [InlineData("SELECT SUM(QuantitySold) FROM vw_AI_ProductSales WHERE Category = (SELECT 1)")]
    [InlineData("SELECT StartHour FROM vw_AI_RevenueDaily")]
    public void WhereRejectsScopeColumnsOrAndAnythingOutsideTheGrammar(string sql) =>
        Assert.Throws<AnalystDenied>(() => AnalystSql.Compile(sql, true));

    [Fact]
    public void TwoPeriodComparisonIsComputedByTheBackend()
    {
        var change = TextToSqlService.DescribeChange(["BusinessMonth", "SUM_FnBNetRevenue"],
            [["2026-12-01 00:00", "12000000.00"], ["2026-11-01 00:00", "10000000.00"]]);
        Assert.Equal("12/2026 so với 11/2026: tăng 2.000.000 (20%).", change);
        Assert.Null(TextToSqlService.DescribeChange(["ProductName", "SUM_QuantitySold"], [["A", "1"], ["B", "2"]]));
        var highlights = TextToSqlService.DescribeHighlights(["ProductName", "SUM_QuantitySold"], [["Combo Solo", "30"], ["Combo Couple", "50"], ["Nước", "20"]]);
        Assert.Equal("Tổng 100. Cao nhất: Combo Couple với 50 (50% tổng). Hơn Combo Solo (30) 20. Thấp nhất: Nước với 20.", highlights);
        Assert.StartsWith("Từ 2026-10-01 đến 2026-12-01: tăng 50 (50%).", TextToSqlService.DescribeHighlights(["BusinessMonth", "SUM_NetRevenue"],
            [["2026-11-01", "120"], ["2026-10-01", "100"], ["2026-12-01", "150"]]));
        Assert.Null(TextToSqlService.DescribeHighlights(["ProductName", "X"], [["A", "1"]]));
        // Câu diễn giải được phép dùng số chênh lệch do Backend tính
        List<List<string?>> rows = [["2026-11-01 00:00", "10000000.00"], ["2026-12-01 00:00", "12000000.00"], [change]];
        Assert.True(TextToSqlService.IsGrounded("Doanh thu bắp nước tháng 12 tăng 2.000.000 ₫, tương đương 20%.", rows));
    }
}
