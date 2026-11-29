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
        var now = DateTime.UtcNow;
        var terminals = (await db.PosTerminals.Where(t => t.CinemaId == CinemaId).ToListAsync())
            .Select(t => ReportService.DisplayStatus(t, now)).ToList();

        return new CinemaDashboardDto(cinema.Code, cinema.Name, day,
            await db.Rooms.CountAsync(r => r.CinemaId == CinemaId), showtimes, ticketsSold,
            rev?.Orders ?? 0, rev?.TicketRevenue ?? 0, rev?.ProductRevenue ?? 0, rev?.Refunds ?? 0, rev?.NetRevenue ?? 0,
            terminals.Count(s => s == TerminalStatus.Online),
            terminals.Count(s => s == TerminalStatus.Offline),
            terminals.Count(s => s == TerminalStatus.Locked));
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
                status == TerminalStatus.Online && t.CurrentEmployeeId is int id ? emps.GetValueOrDefault(id) : null);
        }).ToList();
    }

    // TC-13: khóa máy → máy chặn giao dịch mới ngay (API trả 423) và tự đăng xuất ở lần heartbeat tiếp theo
    [HttpPost("terminals/{id:int}/lock")]
    public Task<IActionResult> Lock(int id) => SetTerminalStatus(id, TerminalStatus.Locked, "Lock");

    [HttpPost("terminals/{id:int}/unlock")]
    public Task<IActionResult> Unlock(int id) => SetTerminalStatus(id, TerminalStatus.Offline, "Unlock");

    private async Task<IActionResult> SetTerminalStatus(int id, string status, string action)
    {
        var t = await db.PosTerminals.FirstOrDefaultAsync(x => x.Id == id && x.CinemaId == CinemaId);
        if (t is null) return NotFound(new ApiError("Máy POS không thuộc rạp của bạn."));
        t.Status = status;
        if (status == TerminalStatus.Locked) t.CurrentEmployeeId = null;
        db.PosCommands.Add(new PosCommand
        {
            TerminalId = t.Id, IssuerEmployeeId = User.GetEmployeeId() ?? 0,
            Action = action, CreatedAtUtc = DateTime.UtcNow,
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
                s.Room.Seats.Count))
            .ToListAsync();
    }

    [HttpPost("showtimes")]
    public async Task<IActionResult> CreateShowtime(CreateShowtimeRequest req)
    {
        var movie = await db.Movies.FindAsync(req.MovieId);
        var room = await db.Rooms.FirstOrDefaultAsync(r => r.Id == req.RoomId && r.CinemaId == CinemaId);
        if (movie is null || room is null) return BadRequest(new ApiError("Phim hoặc phòng không hợp lệ."));

        var startUtc = DateTime.SpecifyKind(req.StartAtLocal - SeedData.VnOffset, DateTimeKind.Utc);
        if (startUtc < DateTime.UtcNow) return BadRequest(new ApiError("Không tạo suất chiếu trong quá khứ."));
        var endUtc = startUtc.AddMinutes(movie.DurationMinutes);

        // Không trùng giờ với suất khác trong cùng phòng, tính cả thời gian vệ sinh
        var conflict = await db.Showtimes.Include(s => s.Movie)
            .Where(s => s.RoomId == room.Id
                        && s.StartAt < endUtc.AddMinutes(CleaningMinutes)
                        && startUtc < s.EndAt.AddMinutes(CleaningMinutes))
            .OrderBy(s => s.StartAt).FirstOrDefaultAsync();
        if (conflict is not null)
            return Conflict(new ApiError(
                $"Trùng với suất {conflict.Movie.Title} {(conflict.StartAt + SeedData.VnOffset):HH:mm}–{(conflict.EndAt + SeedData.VnOffset):HH:mm} " +
                $"tại {room.Name} (cần cách nhau {CleaningMinutes} phút vệ sinh)."));

        db.Showtimes.Add(new Showtime { CinemaId = CinemaId, MovieId = movie.Id, RoomId = room.Id, StartAt = startUtc, EndAt = endUtc });
        await db.SaveChangesAsync();
        return NoContent();
    }

    // Chỉ xóa được suất chưa bán vé và không có ghế đang giữ
    [HttpDelete("showtimes/{id:int}")]
    public async Task<IActionResult> DeleteShowtime(int id)
    {
        var st = await db.Showtimes.FirstOrDefaultAsync(s => s.Id == id && s.CinemaId == CinemaId);
        if (st is null) return NotFound(new ApiError("Suất chiếu không tồn tại."));
        if (await db.TicketSeats.AnyAsync(t => t.ShowtimeId == id) || await db.SeatHolds.AnyAsync(h => h.ShowtimeId == id))
            return Conflict(new ApiError("Suất đã có vé bán hoặc ghế đang giữ, không thể xóa."));
        db.Showtimes.Remove(st);
        await db.SaveChangesAsync();
        return NoContent();
    }
}
