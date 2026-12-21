using System.Data;
using System.Security.Claims;
using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace CinemaPOS.Tests;

public class AnalystTests
{
    private sealed class PlanReply(string cinema) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var plan = System.Text.Json.JsonSerializer.Serialize(new { sql = "SELECT SUM(NetRevenue) FROM vw_AI_RevenueDaily", cinema, refused = false });
            var body = System.Text.Json.JsonSerializer.Serialize(new { candidates = new[] { new { finishReason = "STOP",
                content = new { parts = new object[] { new { thought = true, text = "draft" }, new { text = plan[..8] }, new { text = plan[8..] } } } } } });
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Theory]
    [InlineData("HN01", true)]
    [InlineData("HN02", false)]
    [InlineData("", false)]
    public async Task RegionalAnswerMustMatchTheCinemaInTheQuestion(string plannedCinema, bool matches)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var region = new CinemaPOS.Api.Entities.Region { Name = "Hà Nội" };
        var cinema = new CinemaPOS.Api.Entities.Cinema { Code = "HN01", Name = "Rạp A", Region = region };
        db.Cinemas.AddRange(cinema, new() { Code = "HN02", Name = "Rạp B", Region = region });
        await db.SaveChangesAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["BookingChat:ApiKey"] = "stub" }).Build();
        using var http = new HttpClient(new PlanReply(plannedCinema));
        var service = new TextToSqlService(db, new LlmGateway(http, config), config);
        var result = service.PlanAsync("Doanh thu HN01?", region.Id, true, default);
        if (matches) Assert.Equal(cinema.Id, (await result).Cinema);
        else await Assert.ThrowsAsync<AnalystDenied>(() => result);
    }

    [Theory]
    [InlineData("SELECT EmployeeName FROM Employees")]
    [InlineData("SELECT NetRevenue FROM vw_AI_RevenueDaily; SELECT NetRevenue FROM vw_AI_RevenueDaily")]
    [InlineData("SELECT CinemaId FROM vw_AI_RevenueDaily WHERE RegionId=1")]
    [InlineData("UPDATE vw_AI_RevenueDaily SET NetRevenue=0")]
    [InlineData("SELECT EmployeeName FROM vw_AI_RevenueDaily")]
    [InlineData("SELECT SUM(NetRevenue), CinemaName FROM vw_AI_RevenueDaily")]
    public void RejectsStatementsOutsideTheReportingGrammar(string sql) =>
        Assert.Throws<AnalystDenied>(() => AnalystSql.Compile(sql, false));

    [Theory]
    [InlineData(true, "RegionId")]
    [InlineData(false, "CinemaId")]
    public void CapsRowsAndScopesBeforeGrouping(bool regional, string column)
    {
        var sql = AnalystSql.Compile("SELECT TOP 999 CinemaName, SUM(NetRevenue) FROM dbo.vw_AI_RevenueDaily GROUP BY CinemaName ORDER BY 2 DESC",regional);
        Assert.StartsWith("SELECT TOP (200)",sql);
        const string query = "SELECT CinemaName FROM vw_AI_RevenueDaily";
        Assert.StartsWith("SELECT TOP (201)", AnalystSql.CompileQuery(query, regional, detectOverflow: true).Sql);
        Assert.StartsWith("SELECT TOP (10)", AnalystSql.CompileQuery(query.Replace("SELECT", "SELECT TOP 10"), regional, detectOverflow: true).Sql);
        Assert.Contains($"WHERE [{column}] = @scope",sql);
        Assert.EndsWith("GROUP BY [CinemaName] ORDER BY 2 DESC",sql);
    }

    private sealed class SqlFactAttribute : FactAttribute
    {
        public SqlFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CINEMA_CHAT_TEST_SERVER")))
                Skip = "Requires a local SQL Server test instance.";
        }
    }

    [Fact]
    public async Task ReadOnlyConnectionMustTargetTheSameCinemaDatabase()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=localhost;Database=CinemaDb;Integrated Security=True").Options);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            { ["ConnectionStrings:AnalyticsReadOnly"] = "Server=localhost;Database=OtherDb;Integrated Security=True" }).Build();
        using var http = new HttpClient();
        var service = new TextToSqlService(db,new LlmGateway(http,config),config);
        await Assert.ThrowsAsync<AnalystUnavailable>(() => service.ReadAsync(
            new AnalystPlan("SELECT NetRevenue FROM vw_AI_RevenueDaily",null,null,null,false),false,1,null,default));
    }

    [SqlFact]
    public async Task ManagerCatalogChangesReachCheckoutAndStayWithinCinema()
    {
        var cs = new SqlConnectionStringBuilder { DataSource = Environment.GetEnvironmentVariable("CINEMA_CHAT_TEST_SERVER"),
            InitialCatalog = "CinemaCatalogTest_" + Guid.NewGuid().ToString("N"), IntegratedSecurity = true, TrustServerCertificate = true };
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(cs.ConnectionString).Options);
        try
        {
            await SeedData.InitializeAsync(db);
            db.ChangeTracker.Clear();
            var terminal = await db.PosTerminals.SingleAsync(t => t.Code == "POS-01");
            var cinema = terminal.CinemaId;
            var staff = await db.Employees.SingleAsync(e => e.Code == "NV01");
            var other = await db.Cinemas.Where(c => c.Id != cinema).Select(c => c.Id).FirstAsync();
            var ctl = new CatalogController(db) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
            void Scope(int id) => ctl.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(AppClaims.CinemaId, id.ToString())]));
            Scope(cinema);
            Assert.Contains(terminal.Code, (await ctl.Staff()).Single(e => e.Id == staff.Id).Assignments);
            var shared = (await ctl.Products()).First(p => p.IsCombo);
            var change = new CinemaPOS.Shared.Dtos.SaveCatalogItem(shared.Code, shared.Name, shared.Category,
                shared.Price + 5000, false, null, shared.Available);
            Assert.IsType<NoContentResult>(await ctl.SaveProduct(shared.Id, change));
            Assert.DoesNotContain(await new ProductService(db).GetForCinemaAsync(cinema), p => p.Id == shared.Id);
            var otherCombo = (await new ProductService(db).GetForCinemaAsync(other)).Single(p => p.Id == shared.Id);
            Assert.Equal(shared.Price, otherCombo.Price);
            var profile = new CinemaPOS.Shared.Dtos.StaffProfile(0, "NVTEST", "Thu ngân", "Bán vé", "0912345678", true);
            Assert.IsType<NoContentResult>(await ctl.SaveStaff(0, new(profile, "catalog-test")));
            var created = await db.Employees.SingleAsync(e => e.Code == profile.Code);
            Assert.True(BCrypt.Net.BCrypt.Verify("catalog-test", created.PasswordHash));
            Assert.Equal(CinemaPOS.Shared.Roles.Staff, created.Role);
            Scope(other);
            Assert.IsType<NotFoundResult>(await ctl.SaveStaff(created.Id, new(profile, null)));
            Scope(cinema);
            Assert.IsType<NoContentResult>(await ctl.SaveStaff(created.Id, new(profile with { IsActive = false }, null)));
            Assert.False(created.IsActive);
            var show = await db.Showtimes.Include(s => s.Movie).FirstAsync(s => s.CinemaId == cinema);
            var rate = (await ctl.Prices()).First(r => r.DayType == PricingService.DayTypeOf(show.StartAt) && r.SeatType == "Standard");
            Assert.IsType<NoContentResult>(await ctl.SavePrice(rate with { Price = 43210 }));
            var pricing = new PricingService(db, Microsoft.Extensions.Options.Options.Create(new PosRules { FormatSurcharge = new() }));
            Assert.Contains((await pricing.GetPriceListAsync(cinema, show.Id))!.Prices, p => p.TicketTypeId == rate.TicketTypeId && p.SeatType == "Standard" && p.Price == 43210);
            var item = new CinemaPOS.Shared.Dtos.SaveCatalogItem("CAT-TEST", "Nước thử", "Nước", 12000, true, 5, 0);
            Assert.IsType<NoContentResult>(await ctl.SaveProduct(0, item));
            var product = (await ctl.Products()).Single(p => p.Code == item.Code);
            Scope(other);
            Assert.DoesNotContain(await ctl.Products(), p => p.Id == product.Id);
            Assert.IsType<NotFoundResult>(await ctl.SaveProduct(product.Id, item));
            Scope(cinema);
            var benefits = new BenefitService(db, pricing);
            var checkout = new CheckoutService(db, pricing, benefits);
            var cart = new CinemaPOS.Shared.Dtos.CheckoutRequest(Guid.NewGuid(), Guid.NewGuid(), [], [new(product.Id, 1)], [new("Cash", 12000, 12000, null)]);
            Assert.Equal(12000, (await checkout.CheckoutAsync(cinema, terminal.Id, staff.Id, cart)).NetAmount);
            db.ChangeTracker.Clear();
            Assert.IsType<ConflictObjectResult>(await ctl.SaveProduct(product.Id, item with { ExpectedQuantity = 5, Quantity = 2 }));
            Assert.IsType<NoContentResult>(await ctl.SaveProduct(product.Id, item with { Quantity = null, Price = 15000 }));
            Assert.Equal(15000, (await benefits.PriceCartAsync(cinema, [], cart.Products)).Single().UnitPrice);
            Assert.Equal(4, (await ctl.Products()).Single(p => p.Id == product.Id).Available);
            Assert.IsType<NoContentResult>(await ctl.SaveProduct(product.Id, item with { Quantity = null, IsVisible = false }));
            Assert.DoesNotContain(await new ProductService(db).GetForCinemaAsync(cinema), p => p.Id == product.Id);
            await Assert.ThrowsAsync<CheckoutException>(() => checkout.CheckoutAsync(cinema, terminal.Id, staff.Id, cart with { IdempotencyKey = Guid.NewGuid() }));
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }

    [SqlFact]
    public async Task ManualDrawerRequiresActiveGrantAndLogsOneScopedEvent()
    {
        var cs = new SqlConnectionStringBuilder { DataSource = Environment.GetEnvironmentVariable("CINEMA_CHAT_TEST_SERVER"),
            InitialCatalog = "CinemaDrawerTest_" + Guid.NewGuid().ToString("N"), IntegratedSecurity = true, TrustServerCertificate = true };
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(cs.ConnectionString).Options);
        try
        {
            await SeedData.InitializeAsync(db);
            var employee = await db.Employees.SingleAsync(e => e.Code == "NV01");
            var terminal = await db.PosTerminals.SingleAsync(t => t.Code == "POS-01");
            var controller = new TerminalsController(db) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
            Assert.IsType<ForbidResult>(await controller.OpenCashDrawer("Đổi tiền"));
            controller.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new Claim[] {
                new(AppClaims.EmployeeId, employee.Id.ToString()), new(AppClaims.TerminalId, terminal.Id.ToString()),
                new(AppClaims.CinemaId, terminal.CinemaId.ToString()) }, "test"));
            Assert.IsType<BadRequestObjectResult>(await controller.OpenCashDrawer("  "));
            var start = DateTime.UtcNow;
            Assert.IsType<NoContentResult>(await controller.OpenCashDrawer("  Đổi tiền lẻ  "));
            var entry = await db.AuditLogs.SingleAsync(a => a.Action == "ManualCashDrawerOpen");
            Assert.Equal("Đổi tiền lẻ", entry.Reason);
            Assert.Equal(employee.Id, entry.EmployeeId);
            Assert.Equal(terminal.Id, entry.TerminalId);
            Assert.Equal(terminal.CinemaId, entry.CinemaId);
            Assert.Null(entry.OrderId);
            Assert.InRange(entry.CreatedAtUtc, start, DateTime.UtcNow);
            terminal.Status = "Locked";
            await db.SaveChangesAsync();
            Assert.Equal(423, Assert.IsType<ObjectResult>(await controller.OpenCashDrawer("Đổi tiền")).StatusCode);
            terminal.Status = "Online";
            await db.SaveChangesAsync();
            await db.PosAccessGrants.Where(g => g.TerminalId == terminal.Id && g.EmployeeId == employee.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.IsRevoked, true));
            Assert.Equal(423, Assert.IsType<ObjectResult>(await controller.OpenCashDrawer("Đổi tiền")).StatusCode);
            var count = await db.Database.SqlQuery<int>($"SELECT SUM(ManualCashDrawerCount) AS Value FROM dbo.vw_AI_OperationalExceptions WHERE CinemaId={terminal.CinemaId} AND EmployeeCode={employee.Code}").SingleAsync();
            Assert.Equal(1, count);
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }

    [SqlFact]
    public async Task RefundRequiresSameCinemaApprovalAndPostsMoneyAndPointsOnce()
    {
        var cs = new SqlConnectionStringBuilder { DataSource = Environment.GetEnvironmentVariable("CINEMA_CHAT_TEST_SERVER"),
            InitialCatalog = "CinemaRefundTest_" + Guid.NewGuid().ToString("N"), IntegratedSecurity = true, TrustServerCertificate = true };
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(cs.ConnectionString).Options;
        await using var db = new AppDbContext(options);
        try
        {
            await SeedData.InitializeAsync(db);
            var manager = await db.Employees.SingleAsync(e => e.Code == "QLR01");
            var staff = await db.Employees.SingleAsync(e => e.Code == "NV01");
            var terminal = await db.PosTerminals.SingleAsync(t => t.Code == "POS-01");
            var cinema = await db.Cinemas.SingleAsync(c => c.Id == staff.CinemaId);
            var actor = new PosOperator(cinema.Id, terminal.Id, staff.Id);
            var day = CheckoutService.BusinessDateOf(DateTime.UtcNow);
            var saleDay = day.AddYears(-3);
            var order = new CinemaPOS.Api.Entities.Order { CinemaId = cinema.Id, OrderCode = "TC11",
                IdempotencyKey = Guid.NewGuid(), BusinessDate = saleDay, NetAmount = 50000, ProductAmount = 50000 };
            var member = new CinemaPOS.Api.Entities.Member { Code = "TC11", Phone = "TC11", Points = 34 };
            var card = new CinemaPOS.Api.Entities.GiftCard { Code = "TC11", Balance = 10000, InitialValue = 60000 };
            order.Payments.Add(new() { Method = CinemaPOS.Shared.PaymentMethods.GiftCard, Amount = 50000, ProviderReference = card.Code });
            db.AddRange(order, member, card);
            await db.SaveChangesAsync();
            db.MemberPointEntries.Add(new() { MemberId = member.Id, OrderId = order.Id, Points = 7 });
            await db.SaveChangesAsync();
            var reports = new ReportService(db);
            var before = (await reports.RevenueAsync([cinema.Id], day, day)).GetValueOrDefault(cinema.Id);
            var refunds = new RefundService(db, Microsoft.Extensions.Options.Options.Create(new PosRules { RefundApprovalThreshold = 0 }));
            await refunds.RequestAsync(actor, new("TC11", "Khách đổi kế hoạch"));
            var id = await db.Refunds.Select(r => r.Id).SingleAsync();
            await using (var duplicate = new AppDbContext(options))
                await Assert.ThrowsAsync<CheckoutException>(() => new RefundService(duplicate, Microsoft.Extensions.Options.Options.Create(new PosRules { RefundApprovalThreshold = 0 })).RequestAsync(actor, new("TC11", "Gửi lại")));
            await Assert.ThrowsAsync<CheckoutException>(() => refunds.DecideAsync(-1, manager.Id, id, true));
            await refunds.DecideAsync(cinema.Id, manager.Id, id, false);
            Assert.Equal(34, await db.Members.Where(m => m.Id == member.Id).Select(m => m.Points).SingleAsync());
            await refunds.RequestAsync(actor, new("TC11", "Đã xác minh"));
            id = await db.Refunds.MaxAsync(r => r.Id);
            async Task Approve()
            {
                await using var other = new AppDbContext(options);
                await new RefundService(other, Microsoft.Extensions.Options.Options.Create(new PosRules { RefundApprovalThreshold = 0 })).DecideAsync(cinema.Id, manager.Id, id, true);
            }
            await Task.WhenAll(Approve(), Approve());
            Assert.Equal(60000, await db.GiftCards.Where(c => c.Id == card.Id).Select(c => c.Balance).SingleAsync());
            Assert.Equal(1, await db.AuditLogs.CountAsync(l => l.OrderId == order.Id && l.Action == "RefundApproved"));
            Assert.Equal(27, await db.Members.Where(m => m.Id == member.Id).Select(m => m.Points).SingleAsync());
            Assert.Equal(0, await db.MemberPointEntries.Where(p => p.OrderId == order.Id).SumAsync(p => p.Points));
            Assert.Equal(50000, (await reports.RevenueAsync([cinema.Id], saleDay, saleDay))[cinema.Id].NetRevenue);
            var after = (await reports.RevenueAsync([cinema.Id], day, day))[cinema.Id];
            Assert.Equal((before?.Refunds ?? 0) + 50000, after.Refunds);
            Assert.Equal((before?.NetRevenue ?? 0) - 50000, after.NetRevenue);

            var secondStaff = await db.Employees.SingleAsync(e => e.Code == "NV03");
            var start = day.ToDateTime(new TimeOnly(6, 0)) - SeedData.VnOffset;
            void Event(int atCinema, int employee, string action, DateTime utc) => db.AuditLogs.Add(new()
                { CinemaId = atCinema, EmployeeId = employee, TerminalId = terminal.Id, Action = action, CreatedAtUtc = utc });
            Event(cinema.Id, staff.Id, "Reprint", start.AddSeconds(-1));
            Event(cinema.Id, staff.Id, "Reprint", start);
            Event(cinema.Id, staff.Id, "ManualCashDrawerOpen", start.AddDays(1).AddSeconds(-1));
            Event(cinema.Id, staff.Id, "ManualCashDrawerOpen", start.AddDays(1));
            Event(secondStaff.CinemaId!.Value, secondStaff.Id, "Reprint", start);
            await db.SaveChangesAsync();
            ControllerContext Context(string claim, int value) => new() { HttpContext = new DefaultHttpContext
                { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(claim, value.ToString())])) } };
            var dashboard = await new ManageController(db, reports) { ControllerContext = Context(AppClaims.CinemaId, cinema.Id) }.Dashboard(day);
            Assert.Equal((1, 50000m, 1, 1), (dashboard.RefundCount, dashboard.Refunds, dashboard.ReprintCount, dashboard.ManualCashDrawerCount));
            var region = new RegionController(db, reports) { ControllerContext = Context(AppClaims.RegionId, cinema.RegionId) };
            var overview = (await region.Overview(day, day)).Value!;
            Assert.Equal((1, 50000m, 2, 1), (overview.TotalRefundCount, overview.TotalRefundAmount, overview.TotalReprintCount, overview.TotalManualCashDrawerCount));
            var row = overview.Cinemas.Single(c => c.Id == secondStaff.CinemaId);
            Assert.Equal((0, 0m, 1, 0), (row.RefundCount, row.Refunds, row.ReprintCount, row.ManualCashDrawerCount));
            Assert.Equal(3, (await region.Overview(day.AddDays(-1), day)).Value!.TotalReprintCount);
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }

    [SqlFact]
    public async Task ReaderCanOnlySelectViewsAndTotalsMatchScopedDashboard()
    {
        var cs = new SqlConnectionStringBuilder { DataSource = Environment.GetEnvironmentVariable("CINEMA_CHAT_TEST_SERVER"),
            InitialCatalog = "CinemaAnalystTest_" + Guid.NewGuid().ToString("N"), IntegratedSecurity = true, TrustServerCertificate = true };
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(cs.ConnectionString).Options);
        try
        {
            await SeedData.InitializeAsync(db);
            var cinema = await db.Cinemas.SingleAsync(c => c.Code == "HN02");
            var ids = await db.Cinemas.Where(c => c.RegionId == cinema.RegionId).Select(c => c.Id).ToListAsync();
            var totals = await new ReportService(db).RevenueAsync(ids,DateOnly.MinValue,DateOnly.MaxValue);
            await db.Database.ExecuteSqlRawAsync("CREATE USER CinemaAiReader WITHOUT LOGIN; ALTER ROLE CinemaAnalystReader ADD MEMBER CinemaAiReader;");
            await using var conn = new SqlConnection(cs.ConnectionString);
            await conn.OpenAsync();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "EXECUTE AS USER='CinemaAiReader'";
            await cmd.ExecuteNonQueryAsync();
            cmd.CommandText = "SELECT ISNULL(HAS_PERMS_BY_NAME('dbo.Employees','OBJECT','SELECT'),0)";
            Assert.Equal(0,await cmd.ExecuteScalarAsync());
            foreach (var view in AnalystSql.Catalog)
            {
                cmd.CommandText = $"SELECT TOP (1) * FROM dbo.[{view.Name}]";
                using var reader = await cmd.ExecuteReaderAsync();
                Assert.True(reader.FieldCount > 0);
            }
            cmd.Parameters.Add("@from",SqlDbType.Date).Value = DateTime.MinValue;
            cmd.Parameters.Add("@until",SqlDbType.Date).Value = DateTime.MaxValue.Date;
            cmd.Parameters.Add("@cinema",SqlDbType.Int).Value = DBNull.Value;
            var scope = cmd.Parameters.Add("@scope",SqlDbType.Int);
            foreach (bool regional in new[] {false,true})
            {
                scope.Value = regional ? cinema.RegionId : cinema.Id;
                cmd.CommandText = AnalystSql.Compile("SELECT SUM(NetRevenue) FROM vw_AI_RevenueDaily",regional);
                Assert.Equal(regional ? totals.Values.Sum(r => r.NetRevenue) : totals[cinema.Id].NetRevenue, await cmd.ExecuteScalarAsync());
                scope.Value = -1;
                Assert.Equal(DBNull.Value,await cmd.ExecuteScalarAsync());
            }
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
