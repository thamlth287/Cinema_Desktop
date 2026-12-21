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
using Microsoft.Extensions.Options;

namespace CinemaPOS.Tests;

// Đợt cải tiến AI 3: nút chọn nhanh, gợi ý theo gu thành viên, Analyst hỏi nối tiếp và gợi ý câu hỏi tiếp.
public class AiPhase3Tests
{
    private static IConfiguration Config() => new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?> { ["Ai:ApiKey"] = "stub", ["Ai:RetryDelayMs"] = "0" }).Build();

    private sealed class Scripted : HttpMessageHandler
    {
        public Queue<string> Texts { get; } = new();
        public List<string> Bodies { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            var body = JsonSerializer.Serialize(new { candidates = new[] { new { finishReason = "STOP",
                content = new { role = "model", parts = new[] { new { text = Texts.Dequeue() } } } } } });
            return new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static async Task<(SqliteConnection, AppDbContext)> SeededAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        await SeedData.InitializeAsync(db);
        return (connection, db);
    }

    // ===== Nút chọn nhanh (spec 9.3 bước 03) =====

    [Fact]
    public void QuickRepliesComeFromBackendResultsOnly()
    {
        var search = new BookingChatMessage { Tool = "search_movies_and_showtimes", Answer =
            "Mình gợi ý suất #12 vì còn nhiều ghế.\n\n#12 · Biệt Đội Ngân Hà (T13) · 20:30 05/12 · P1 · 40 ghế trống\n" +
            "#15 · Hành Tinh Bắp Rang (P) · 21:00 05/12 · P2 · 12 ghế trống" };
        var quick = ChatQuickReplies.For(search);
        Assert.Equal(["Xem giá và ghế trống suất #12", "Xem giá và ghế trống suất #15"], quick.Select(q => q.Question));
        Assert.Equal("20:30 05/12 · Biệt Đội Ngân Hà", quick[0].Label);

        var held = new BookingChatMessage { Tool = "hold_seats_for_chat", ShowtimeId = 12, Answer =
            "Suất #12 · Biệt Đội Ngân Hà · 20:30 05/12 · P1\nĐã giữ E5, E6 đến 20:10:00.\nGợi ý combo cho nhóm 2 người:\n" +
            "Combo #3 · Combo Couple · 1 bắp + 2 nước · 99.000 ₫ · còn 20\nCombo #4 · Combo Solo · 1 bắp + 1 nước · 69.000 ₫ · còn 5" };
        quick = ChatQuickReplies.For(held);
        Assert.Equal("Lập đơn nháp suất #12 kèm 1 combo #3", quick[0].Question);
        Assert.Equal("Thêm Combo Couple", quick[0].Label);
        Assert.Contains(quick, q => q.Question == "Lập đơn nháp suất #12 chỉ có vé, không lấy combo");
        Assert.Contains(quick, q => q.Label == "Hủy giữ ghế");

        var seats = new BookingChatMessage { Tool = "get_seat_map_and_prices", ShowtimeId = 12, Answer =
            "Suất #12 · Biệt Đội Ngân Hà · 20:30 05/12 · P1\nAdult · STANDARD 90.000 ₫\nCouple · COUPLE 180.000 ₫\nGhế trống:\nE: E5, E6" };
        Assert.Equal(["Giữ 1 vé", "Giữ 2 vé cạnh nhau", "Giữ 1 cặp ghế đôi"], ChatQuickReplies.For(seats).Select(q => q.Label));

        var movies = new BookingChatMessage { Tool = "get_movie_info", Answer =
            "Biệt Đội Ngân Hà · Khoa học viễn tưởng · T13 · 120 phút · 2D\nKhán giả chấm 4.5/5 (3 đánh giá).\n\n" +
            "Hành Tinh Bắp Rang · Hoạt hình · P · 95 phút · 2D\nBạn muốn xem chi tiết phim nào?" };
        Assert.Equal(["Phim Biệt Đội Ngân Hà hôm nay còn suất nào?", "Phim Hành Tinh Bắp Rang hôm nay còn suất nào?"],
            ChatQuickReplies.For(movies).Select(q => q.Question));

        Assert.Empty(ChatQuickReplies.For(new BookingChatMessage { Answer = held.Answer, ShowtimeId = 12, DraftKey = Guid.NewGuid() }));
    }

    // ===== Gợi ý theo gu thành viên =====

    [Fact]
    public async Task MemberTasteComesFromTheirOwnPaidTickets()
    {
        var (connection, db) = await SeededAsync();
        await using var _ = db; using var __ = connection;
        var me = new Member { Code = "TV9001", FullName = "A", Phone = "0900000001" };
        var other = new Member { Code = "TV9002", FullName = "B", Phone = "0900000002" };
        db.Members.AddRange(me, other);
        await db.SaveChangesAsync();
        var show = await db.Showtimes.Include(s => s.Movie).FirstAsync();
        var type = await db.TicketTypes.Select(t => t.Id).FirstAsync();
        foreach (var (member, status) in new[] { (me.Id, OrderStatus.Paid), (other.Id, OrderStatus.Paid) })
        {
            var item = new OrderItem { Kind = OrderItemKind.Ticket, Description = "Vé", Quantity = 1 };
            var order = new Order { OrderCode = "O" + member, IdempotencyKey = Guid.NewGuid(), CinemaId = show.CinemaId, MemberId = member,
                Status = status, Items = [item] };
            order.Tickets.Add(new Ticket { ShowtimeId = show.Id, TicketTypeId = type, TicketCode = "T" + member, OrderItem = item });
            db.Orders.Add(order);
        }
        await db.SaveChangesAsync();
        var rules = Options.Create(new PosRules());
        var config = Config();
        var booking = new BookingChatService(db, new SeatHoldService(db, rules, config), new PricingService(db, rules), new ProductService(db));

        show.StartAt = DateTime.UtcNow.AddDays(1);
        show.EndAt = show.StartAt.AddHours(2);
        await db.SaveChangesAsync();
        Assert.Null(await booking.DescribeTasteAsync(me.Id, default));
        show.StartAt = DateTime.UtcNow.AddDays(-1);
        show.EndAt = show.StartAt.AddHours(2);
        await db.SaveChangesAsync();
        var state = await booking.DescribeSessionAsync(Guid.NewGuid(), default, me.Id);
        Assert.Contains("Khách chưa giữ ghế nào.", state);
        Assert.Contains("đã đặt vé cho các suất đã kết thúc: " + show.Movie.Title, state);
        Assert.Null(await booking.DescribeTasteAsync(424242, default));
        Assert.DoesNotContain("đã xem", await booking.DescribeSessionAsync(Guid.NewGuid(), default));   // khách vãng lai
    }

    // ===== AI Analyst =====

    [Fact]
    public async Task AnalystSendsThePreviousTurnForFollowUpQuestions()
    {
        var (connection, db) = await SeededAsync();
        await using var _ = db; using var __ = connection;
        var cinema = await db.Cinemas.Where(c => !c.IsDemo).FirstAsync();
        var handler = new Scripted();
        handler.Texts.Enqueue("""{"sql":"SELECT BusinessMonth, SUM(FnBNetRevenue) FROM vw_AI_ProductSales GROUP BY BusinessMonth ORDER BY 1 ASC","refused":false,"chart":"line"}""");
        var service = new TextToSqlService(db, new LlmGateway(new HttpClient(handler), Config()), Config());
        await service.PlanAsync("Còn tháng trước thì sao?", cinema.Id, false, default,
            "Doanh thu bắp nước tháng này?", "Doanh thu bắp nước tháng này là 12.000.000 ₫.");
        var system = JsonDocument.Parse(handler.Bodies[0]).RootElement.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString();
        Assert.Contains("câu hỏi trước là \"Doanh thu bắp nước tháng này?\"", system);
        Assert.Contains("12.000.000 ₫", system);

        handler.Texts.Enqueue("""{"sql":"SELECT SUM(NetRevenue) FROM vw_AI_RevenueDaily","refused":false,"chart":"none"}""");
        await service.PlanAsync("Doanh thu hôm nay?", cinema.Id, false, default);
        Assert.DoesNotContain("câu hỏi trước", handler.Bodies[1]);
    }

    [Fact]
    public async Task AnalystReturnsCleanFollowUpSuggestions()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        var handler = new Scripted();
        var service = new TextToSqlService(db, new LlmGateway(new HttpClient(handler), Config()), Config());
        var result = new AnalystResult("Mẫu", "SQL", ["ProductName", "SUM_QuantitySold"],
            [["Combo Couple", "120"], ["Combo Solo", "80"]], [new("Combo Couple", 120), new("Combo Solo", 80)], "bar");
        handler.Texts.Enqueue(JsonSerializer.Serialize(new { answer = "Combo Couple dẫn đầu với 120 phần.", suggestions = new[] {
            "So với tuần trước thì sao?", "Combo nào bán chạy?", "Tách theo khung giờ suất chiếu", "ngắn", "Combo nào bán chạy theo từng ngày?", "Câu thứ tư bị bỏ" } }));
        var explained = await service.ExplainAsync("Combo nào bán chạy?", result, default);
        Assert.StartsWith("Combo Couple dẫn đầu", explained.Answer);
        Assert.Equal(["So với tuần trước thì sao?", "Tách theo khung giờ suất chiếu", "Combo nào bán chạy theo từng ngày?"], explained.Suggestions);

        // Câu trả lời bịa số vẫn bị bỏ, nhưng gợi ý câu hỏi vẫn dùng được
        handler.Texts.Enqueue(JsonSerializer.Serialize(new { answer = "Combo Couple bán 999 phần.", suggestions = new[] { "Doanh thu combo theo ngày?" } }));
        explained = await service.ExplainAsync("Combo nào bán chạy?", result, default);
        Assert.Equal("Mẫu", explained.Answer);
        Assert.Equal(["Doanh thu combo theo ngày?"], explained.Suggestions);
    }
}
