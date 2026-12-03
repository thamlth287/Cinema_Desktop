using System.Security.Claims;
using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Controllers;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CinemaPOS.Tests;

// MGR-06 (đăng xuất từ xa, bật/tắt nhận đơn, gửi thông báo) và phím Timeline (mục 3.5)
public class RemoteTerminalTests
{
    private sealed record World(SqliteConnection Connection, AppDbContext Db, Cinema Cinema, PosTerminal Terminal,
        Employee Staff, Employee Manager) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { await Db.DisposeAsync(); await Connection.DisposeAsync(); }
    }

    private static async Task<World> NewWorldAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var cinema = new Cinema { Code = "HN01", Name = "Rạp A", Region = new Region { Name = "HN" } };
        var terminal = new PosTerminal { Code = "POS-01", Name = "Quầy 1", Cinema = cinema };
        var staff = new Employee { Code = "NV01", FullName = "Nhân viên", Role = Roles.Staff, Cinema = cinema };
        var manager = new Employee { Code = "QLR01", FullName = "Quản lý", Role = Roles.CinemaManager, Cinema = cinema };
        db.AddRange(cinema, terminal, staff, manager, new PosAccessGrant { Terminal = terminal, Employee = staff,
            ValidFromUtc = DateTime.UtcNow.AddHours(-1), ValidToUtc = DateTime.UtcNow.AddHours(8) });
        await db.SaveChangesAsync();
        return new(connection, db, cinema, terminal, staff, manager);
    }

    private static ClaimsPrincipal User(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "test", AppClaims.Name, AppClaims.Role));

    private static ClaimsPrincipal Staff(World w, DateTime loginAt) => User((AppClaims.EmployeeId, w.Staff.Id.ToString()),
        (AppClaims.TerminalId, w.Terminal.Id.ToString()), (AppClaims.CinemaId, w.Cinema.Id.ToString()), (AppClaims.Role, Roles.Staff),
        (AppClaims.LoginAt, new DateTimeOffset(loginAt).ToUnixTimeMilliseconds().ToString()));

    private static T WithUser<T>(T controller, ClaimsPrincipal user) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } };
        return controller;
    }

    private static ManageController Manager(World w) => WithUser(new ManageController(w.Db, new ReportService(w.Db)),
        User((AppClaims.EmployeeId, w.Manager.Id.ToString()), (AppClaims.CinemaId, w.Cinema.Id.ToString()), (AppClaims.Role, Roles.CinemaManager)));

    private static async Task<ActionResult<HeartbeatResultDto>> HeartbeatAsync(World w, DateTime loginAt)
    {
        w.Db.ChangeTracker.Clear();
        return await WithUser(new TerminalsController(w.Db), Staff(w, loginAt)).Heartbeat();
    }

    [Fact]
    public async Task RemoteLogoutEndsOldSessionsButNotNewLogins()
    {
        await using var w = await NewWorldAsync();
        var oldLogin = DateTime.UtcNow.AddMinutes(-30);
        Assert.Equal(TerminalStatus.Online, (await HeartbeatAsync(w, oldLogin)).Value!.Status);

        Assert.IsType<NoContentResult>(await Manager(w).RemoteLogout(w.Terminal.Id));

        var revoked = (await HeartbeatAsync(w, oldLogin)).Result as ObjectResult;
        Assert.Equal(StatusCodes.Status423Locked, revoked!.StatusCode);
        Assert.Equal(TerminalStatus.Online, (await HeartbeatAsync(w, DateTime.UtcNow.AddSeconds(1))).Value!.Status);   // đăng nhập lại được
        Assert.True(await w.Db.AuditLogs.AnyAsync(a => a.Action == "TerminalLogout" && a.EmployeeId == w.Manager.Id));
    }

    [Fact]
    public async Task PausedTerminalsBlockOnlyNewOrdersAndNoticesAreDeliveredOnce()
    {
        await using var w = await NewWorldAsync();
        var login = DateTime.UtcNow.AddMinutes(-5);
        var manager = Manager(w);
        Assert.IsType<NoContentResult>(await manager.SetAcceptingOrders(w.Terminal.Id, new TerminalOrdersRequest(false)));
        Assert.IsType<NoContentResult>(await manager.Notify(w.Terminal.Id, new TerminalNoticeRequest("Phòng 2 bảo trì, ngừng bán suất 20:00")));
        Assert.IsType<BadRequestObjectResult>(await manager.Notify(w.Terminal.Id, new TerminalNoticeRequest("   ")));

        var beat = (await HeartbeatAsync(w, login)).Value!;
        Assert.False(beat.AcceptingOrders);
        Assert.Equal(["Phòng 2 bảo trì, ngừng bán suất 20:00"], beat.Notices);
        Assert.Empty((await HeartbeatAsync(w, login)).Value!.Notices!);          // không hiện lại

        // Bộ lọc API: giữ ghế/thanh toán (NewOrder) bị chặn 409, thao tác khác (lấy vé online) vẫn chạy
        Assert.IsType<ConflictObjectResult>(await RunFilterAsync(w, new TerminalActiveAttribute { NewOrder = true }, login));
        Assert.Null(await RunFilterAsync(w, new TerminalActiveAttribute(), login));

        await manager.SetAcceptingOrders(w.Terminal.Id, new TerminalOrdersRequest(true));
        Assert.Null(await RunFilterAsync(w, new TerminalActiveAttribute { NewOrder = true }, login));
        Assert.Equal(["TerminalPauseOrders", "TerminalNotify", "TerminalResumeOrders"],
            await w.Db.AuditLogs.OrderBy(a => a.Id).Select(a => a.Action).ToListAsync());
    }

    [Fact]
    public async Task FilterRejectsRevokedSessionsWith423()
    {
        await using var w = await NewWorldAsync();
        await Manager(w).RemoteLogout(w.Terminal.Id);
        var result = await RunFilterAsync(w, new TerminalActiveAttribute(), DateTime.UtcNow.AddMinutes(-1)) as ObjectResult;
        Assert.Equal(StatusCodes.Status423Locked, result!.StatusCode);
    }

    private static async Task<IActionResult?> RunFilterAsync(World w, TerminalActiveAttribute filter, DateTime loginAt)
    {
        w.Db.ChangeTracker.Clear();
        var services = new ServiceCollection().AddSingleton(w.Db).BuildServiceProvider();
        var http = new DefaultHttpContext { User = Staff(w, loginAt), RequestServices = services };
        var context = new ActionExecutingContext(new ActionContext(http, new RouteData(), new ActionDescriptor()),
            [], new Dictionary<string, object?>(), controller: null!);
        await filter.OnActionExecutionAsync(context, () => Task.FromResult(new ActionExecutedContext(context, [], null!)));
        return context.Result;
    }

    [Fact]
    public async Task TimelineListsUpcomingShowtimesWithFreeSeats()
    {
        await using var w = await NewWorldAsync();
        var room = new Room { Name = "P1", CinemaId = w.Cinema.Id };
        for (int i = 1; i <= 4; i++) room.Seats.Add(new Seat { Row = "A", Number = i, IsBlocked = i == 4 });
        var movie = new Movie { Title = "Phim A", AgeRating = "P", DurationMinutes = 100 };
        w.Db.AddRange(room, movie);
        await w.Db.SaveChangesAsync();
        var now = DateTime.UtcNow;
        Showtime Show(int minutes) => new() { CinemaId = w.Cinema.Id, MovieId = movie.Id, RoomId = room.Id,
            StartAt = now.AddMinutes(minutes), EndAt = now.AddMinutes(minutes + 100) };
        var (ended, started, soon, later) = (Show(-60), Show(-5), Show(30), Show(200));   // suất bắt đầu 60 phút trước đã hết bán
        w.Db.Showtimes.AddRange(ended, later, started, soon);
        await w.Db.SaveChangesAsync();
        w.Db.SeatHolds.Add(new SeatHold { ShowtimeId = soon.Id, SeatId = room.Seats[0].Id, TerminalId = w.Terminal.Id,
            CartId = Guid.NewGuid(), EmployeeId = w.Staff.Id, ExpiresAtUtc = now.AddMinutes(5) });
        await w.Db.SaveChangesAsync();

        var controller = WithUser(new ShowtimesController(w.Db, Options.Create(new PosRules())), Staff(w, now));
        var list = (await controller.Upcoming(10)).Value!;
        Assert.Equal([started.Id, soon.Id, later.Id], list.Select(s => s.Id));
        Assert.InRange(list[1].MinutesToStart, 29, 30);
        Assert.All(list, s => Assert.Equal(3, s.TotalSeats));          // ghế hỏng không tính
        Assert.Equal(2, list.Single(s => s.Id == soon.Id).FreeSeats);  // 1 ghế đang có người giữ
        Assert.StartsWith("Còn 3", list[^1].StartsIn);
    }
}
