using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Controllers;

// Giao diện Quản lý rạp (mục 4 spec). Mọi truy vấn giới hạn theo cinemaId trong token.
[ApiController]
[Route("api/manage")]
[Authorize(Roles = Roles.CinemaManager)]
public class ManageController(AppDbContext db, ReportService reports) : ControllerBase
{
    private const int CleaningMinutes = 15;   // khoảng vệ sinh giữa 2 suất trong cùng phòng

    private int CinemaId => User.GetCinemaId() ?? throw new UnauthorizedAccessException();

    // ===== MGR-01 Dashboard =====
    [HttpGet("dashboard")]
    public async Task<CinemaDashboardDto> Dashboard([FromQuery] DateOnly? date)
    {
        var day = date ?? CheckoutService.BusinessDateOf(DateTime.UtcNow);
        var cinema = await db.Cinemas.FirstAsync(c => c.Id == CinemaId);

        // Suất của ngày nghiệp vụ: 06:00 hôm đó → 06:00 hôm sau (giờ VN)
        var fromUtc = day.ToDateTime(new TimeOnly(6, 0)) - SeedData.VnOffset;
        var toUtc = fromUtc.AddDays(1);
        var showtimes = await db.Showtimes.CountAsync(s => s.CinemaId == CinemaId && s.StartAt >= fromUtc && s.StartAt < toUtc);

        var orderIds = db.Orders.Where(o => o.CinemaId == CinemaId && o.BusinessDate == day).Select(o => o.Id);
        var ticketsSold = await db.TicketSeats.CountAsync(ts => ts.IsActive
            && db.Tickets.Any(t => t.Id == ts.TicketId && orderIds.Contains(t.OrderId)));

        var rev = (await reports.RevenueAsync([CinemaId], day, day)).GetValueOrDefault(CinemaId);
        var exceptions = (await reports.ExceptionsAsync([CinemaId], day, day)).GetValueOrDefault(CinemaId);
        var now = DateTime.UtcNow;
        var terminals = (await db.PosTerminals.Where(t => t.CinemaId == CinemaId).ToListAsync())
            .Select(t => ReportService.DisplayStatus(t, now)).ToList();

        return new CinemaDashboardDto(cinema.Code, cinema.Name, day,
            await db.Rooms.CountAsync(r => r.CinemaId == CinemaId), showtimes, ticketsSold,
            rev?.Orders ?? 0, rev?.TicketRevenue ?? 0, rev?.ProductRevenue ?? 0, rev?.Refunds ?? 0, rev?.NetRevenue ?? 0,
            terminals.Count(s => s == TerminalStatus.Online),
            terminals.Count(s => s == TerminalStatus.Offline),
            terminals.Count(s => s == TerminalStatus.Locked),
            exceptions?.RefundCount ?? 0, exceptions?.ReprintCount ?? 0, exceptions?.ManualCashDrawerCount ?? 0,
            await db.GiftCardSales.Where(s => s.CinemaId == CinemaId && s.BusinessDate == day).SumAsync(s => (decimal?)s.Amount) ?? 0,
            await db.GiftCardSales.CountAsync(s => s.CinemaId == CinemaId && s.BusinessDate == day));
    }

    // ===== MGR-05 Máy POS =====
    [HttpGet("terminals")]
    public async Task<List<TerminalDto>> Terminals()
    {
        var now = DateTime.UtcNow;
        var list = await db.PosTerminals.Where(t => t.CinemaId == CinemaId).OrderBy(t => t.Code).ToListAsync();
        var empIds = list.Where(t => t.CurrentEmployeeId != null).Select(t => t.CurrentEmployeeId!.Value).ToList();
        var emps = await db.Employees.Where(e => empIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => $"{e.Code} {e.FullName}");

        return list.Select(t =>
        {
            var status = ReportService.DisplayStatus(t, now);
            return new TerminalDto(t.Id, t.Code, t.Name, t.Counter, status,
                t.LastSeenAtUtc + SeedData.VnOffset,
                status == TerminalStatus.Online && t.CurrentEmployeeId is int id ? emps.GetValueOrDefault(id) : null,
                t.AcceptingOrders);
        }).ToList();
    }

    // TC-13: khóa máy → máy chặn giao dịch mới ngay (API trả 423) và tự đăng xuất ở lần heartbeat tiếp theo
    [HttpPost("terminals/{id:int}/lock")]
    public Task<IActionResult> Lock(int id) => SetTerminalStatus(id, TerminalStatus.Locked, "Lock");

    [HttpPost("terminals/{id:int}/unlock")]
    public Task<IActionResult> Unlock(int id) => SetTerminalStatus(id, TerminalStatus.Offline, "Unlock");

    private Task<IActionResult> SetTerminalStatus(int id, string status, string action) =>
        TerminalCommand(id, action, null, t =>
        {
            t.Status = status;
            if (status == TerminalStatus.Locked) t.CurrentEmployeeId = null;
        });

    // ===== MGR-06 Điều khiển từ xa an toàn (mức ứng dụng) =====

    // Đăng xuất từ xa: mọi phiên đăng nhập trước thời điểm này trên máy bị từ chối (API trả 423),
    // máy POS nhận ở lần heartbeat kế tiếp, trả ghế đang giữ và về màn hình đăng nhập.
    [HttpPost("terminals/{id:int}/logout")]
    public Task<IActionResult> RemoteLogout(int id) => TerminalCommand(id, "Logout", null, t =>
    {
        t.SessionsRevokedAtUtc = DateTime.UtcNow;
        t.CurrentEmployeeId = null;
        if (t.Status != TerminalStatus.Locked) t.Status = TerminalStatus.Offline;
    });

    // Bật/tắt nhận đơn mới: khi tắt, máy không giữ ghế hay thanh toán đơn mới
    // nhưng vẫn lấy vé online, tra QR, in lại để phục vụ khách đã mua.
    [HttpPost("terminals/{id:int}/orders")]
    public Task<IActionResult> SetAcceptingOrders(int id, TerminalOrdersRequest req) =>
        TerminalCommand(id, req.Accepting ? "ResumeOrders" : "PauseOrders", null, t => t.AcceptingOrders = req.Accepting);

    // Gửi thông báo tới máy POS; máy hiển thị ở lần heartbeat kế tiếp (tối đa ~10 giây)
    [HttpPost("terminals/{id:int}/notify")]
    public Task<IActionResult> Notify(int id, TerminalNoticeRequest req)
    {
        var message = req.Message?.Trim() ?? "";
        if (message.Length is 0 or > 300)
            return Task.FromResult<IActionResult>(BadRequest(new ApiError("Nhập nội dung thông báo từ 1 đến 300 ký tự.")));
        return TerminalCommand(id, "Notify", message, _ => { });
    }

    // Mọi lệnh điều khiển máy POS đều ghi PosCommands và AuditLogs (BR-12)
    private async Task<IActionResult> TerminalCommand(int id, string action, string? message, Action<PosTerminal> apply)
    {
        var t = await db.PosTerminals.FirstOrDefaultAsync(x => x.Id == id && x.CinemaId == CinemaId);
        if (t is null) return NotFound(new ApiError("Máy POS không thuộc rạp của bạn."));
        var issuer = User.GetEmployeeId() ?? 0;
        var now = DateTime.UtcNow;
        apply(t);
        db.PosCommands.Add(new PosCommand
        {
            TerminalId = t.Id, IssuerEmployeeId = issuer, Action = action, Message = message, CreatedAtUtc = now,
        });
        db.AuditLogs.Add(new AuditLog
        {
            Action = "Terminal" + action, Reason = message, CinemaId = t.CinemaId,
            EmployeeId = issuer, TerminalId = t.Id, CreatedAtUtc = now,
        });
        await db.SaveChangesAsync();
        return NoContent();
    }

    // ===== MGR-03 Phòng & suất chiếu =====
    [HttpGet("rooms")]
    public Task<List<RoomDto>> Rooms() =>
        db.Rooms.Where(r => r.CinemaId == CinemaId).OrderBy(r => r.Name)
            .Select(r => new RoomDto(r.Id, r.Name, r.Seats.Count)).ToListAsync();

    [HttpGet("showtimes")]
    public async Task<List<ManagerShowtimeDto>> Showtimes([FromQuery] DateOnly? date)
    {
        var off = SeedData.VnOffset;
        var dayVn = (date ?? DateOnly.FromDateTime(DateTime.UtcNow + off)).ToDateTime(TimeOnly.MinValue);
        var fromUtc = dayVn - off;
        var toUtc = fromUtc.AddDays(1);

        return await db.Showtimes
            .Where(s => s.CinemaId == CinemaId && s.StartAt >= fromUtc && s.StartAt < toUtc)
            .OrderBy(s => s.StartAt).ThenBy(s => s.Room.Name)
            .Select(s => new ManagerShowtimeDto(s.Id, s.Movie.Title, s.Movie.Format, s.Room.Name,
                s.StartAt + off, s.EndAt + off,
                db.TicketSeats.Count(t => t.ShowtimeId == s.Id && t.IsActive),
                s.Room.Seats.Count, s.MovieId, s.RoomId))
            .ToListAsync();
    }

    [HttpPost("showtimes")]
    public Task<IActionResult> CreateShowtime(CreateShowtimeRequest req) => SaveShowtimeAsync(null, req);

    [HttpPut("showtimes/{id:int}")]
    public Task<IActionResult> UpdateShowtime(int id, CreateShowtimeRequest req) => SaveShowtimeAsync(id, req);

    private async Task<IActionResult> SaveShowtimeAsync(int? id, CreateShowtimeRequest req)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        // Tuần tự hóa thay đổi lịch trong rạp, kể cả khi hai quản lý cùng chuyển suất giữa các phòng.
        await db.Cinemas.FromSqlInterpolated($"SELECT * FROM Cinemas WITH (UPDLOCK, HOLDLOCK) WHERE Id = {CinemaId}")
            .AsNoTracking().SingleAsync();
        var showtime = new Showtime { CinemaId = CinemaId };
        if (id is int showtimeId)
        {
            var existing = await SeatHoldService.LockShowtimeAsync(db, showtimeId, CinemaId);
            if (existing is null) return NotFound(new ApiError("Suất chiếu không tồn tại."));
            if (existing.StartAt <= DateTime.UtcNow
                || await db.TicketSeats.AnyAsync(t => t.ShowtimeId == showtimeId)
                || await db.SeatHolds.AnyAsync(h => h.ShowtimeId == showtimeId && h.ExpiresAtUtc > DateTime.UtcNow))
                return Conflict(new ApiError("Suất đã bắt đầu, đã bán vé hoặc còn ghế đang giữ."));
            showtime = existing;
            db.Attach(showtime);
        }

        var movie = await db.Movies.FindAsync(req.MovieId);
        var room = await db.Rooms.FirstOrDefaultAsync(r => r.Id == req.RoomId && r.CinemaId == CinemaId);
        if (movie is null || room is null) return BadRequest(new ApiError("Phim hoặc phòng không hợp lệ."));

        if (req.StartAtLocal.Year < 2000 || req.StartAtLocal.Year >= 9999)
            return BadRequest(new ApiError("Ngày giờ chiếu không hợp lệ."));
        var startUtc = DateTime.SpecifyKind(req.StartAtLocal - SeedData.VnOffset, DateTimeKind.Utc);
        if (startUtc <= DateTime.UtcNow) return BadRequest(new ApiError("Giờ chiếu phải ở trong tương lai."));
        var endUtc = startUtc.AddMinutes(movie.DurationMinutes);

        // Không trùng giờ với suất khác trong cùng phòng, tính cả thời gian vệ sinh
        var conflict = await db.Showtimes.Include(s => s.Movie)
            .Where(s => s.RoomId == room.Id && (id == null || s.Id != id)
                        && s.StartAt < endUtc.AddMinutes(CleaningMinutes)
                        && startUtc < s.EndAt.AddMinutes(CleaningMinutes))
            .OrderBy(s => s.StartAt).FirstOrDefaultAsync();
        if (conflict is not null)
            return Conflict(new ApiError(
                $"Trùng với suất {conflict.Movie.Title} {(conflict.StartAt + SeedData.VnOffset):HH:mm}–{(conflict.EndAt + SeedData.VnOffset):HH:mm} " +
                $"tại {room.Name} (cần cách nhau {CleaningMinutes} phút vệ sinh)."));

        showtime.MovieId = movie.Id;
        showtime.RoomId = room.Id;
        showtime.StartAt = startUtc;
        showtime.EndAt = endUtc;
        if (id is null) db.Showtimes.Add(showtime);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return NoContent();
    }

    [HttpPost("movies")]
    public Task<IActionResult> CreateMovie(SaveMovieRequest req) => SaveMovieAsync(null, req);

    [HttpPut("movies/{id:int}")]
    public Task<IActionResult> UpdateMovie(int id, SaveMovieRequest req) => SaveMovieAsync(id, req);

    private async Task<IActionResult> SaveMovieAsync(int? id, SaveMovieRequest req)
    {
        var title = req.Title.Trim();
        var format = req.Format.Trim().ToUpperInvariant();
        var rating = req.AgeRating.Trim().ToUpperInvariant();
        var genre = req.Genre?.Trim() ?? "";
        var description = req.Description?.Trim() ?? "";
        if (title.Length is < 1 or > 200 || req.DurationMinutes is < 1 or > 600
            || format.Length is < 1 or > 30 || rating.Length is < 1 or > 12
            || genre.Length > 100 || description.Length > 4000)
            return BadRequest(new ApiError("Kiểm tra tên, thời lượng (1–600 phút), định dạng, phân loại, thể loại và mô tả phim."));

        var movie = id is int movieId ? await db.Movies.FindAsync(movieId) : new Movie();
        if (movie is null) return NotFound(new ApiError("Phim không tồn tại."));
        movie.Title = title;
        movie.DurationMinutes = req.DurationMinutes;
        movie.Format = format;
        movie.AgeRating = rating;
        movie.Genre = genre;
        movie.Description = description;
        if (id is null) db.Movies.Add(movie);
        await db.SaveChangesAsync();
        return NoContent();
    }

    // Chỉ xóa được suất chưa bán vé và không có ghế đang giữ
    [HttpDelete("showtimes/{id:int}")]
    public async Task<IActionResult> DeleteShowtime(int id)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var st = await SeatHoldService.LockShowtimeAsync(db, id, CinemaId);
        if (st is null) return NotFound(new ApiError("Suất chiếu không tồn tại."));
        if (await db.TicketSeats.AnyAsync(t => t.ShowtimeId == id) || await db.SeatHolds.AnyAsync(h => h.ShowtimeId == id))
            return Conflict(new ApiError("Suất đã có vé bán hoặc ghế đang giữ, không thể xóa."));
        db.Showtimes.Remove(st);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return NoContent();
    }
}
