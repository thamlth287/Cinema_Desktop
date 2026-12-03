using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Data;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Controllers;

[ApiController]
[Route("api/showtimes")]
[Authorize(Roles = $"{Roles.Staff},{Roles.CinemaManager}")]
public class ShowtimesController(AppDbContext db, Microsoft.Extensions.Options.IOptions<Services.PosRules> rules) : ControllerBase
{
    // GET /api/showtimes/upcoming?count=12 — phím Timeline: suất còn bán được, sắp theo giờ bắt đầu.
    // Chỉ đọc, không đụng giỏ hàng hay ghế đang giữ.
    [HttpGet("upcoming")]
    public async Task<ActionResult<List<UpcomingShowtimeDto>>> Upcoming([FromQuery] int count = 12)
    {
        if (User.GetCinemaId() is not int cinemaId) return Forbid();
        var now = DateTime.UtcNow;
        var from = now.AddMinutes(-rules.Value.StopSellingMinutesAfterStart);   // suất vừa bắt đầu vẫn còn bán
        var off = SeedData.VnOffset;
        var list = await db.Showtimes
            .Where(s => s.CinemaId == cinemaId && s.StartAt >= from)
            .OrderBy(s => s.StartAt).ThenBy(s => s.Id).Take(Math.Clamp(count, 1, 30))
            .Select(s => new
            {
                s.Id, s.Movie.Title, s.Movie.Format, s.Movie.AgeRating, Room = s.Room.Name, s.StartAt, s.EndAt,
                Total = s.Room.Seats.Count(seat => !seat.IsBlocked),
                Free = s.Room.Seats.Count(seat => !seat.IsBlocked
                    && !db.TicketSeats.Any(t => t.ShowtimeId == s.Id && t.SeatId == seat.Id && t.IsActive)
                    && !db.SeatHolds.Any(h => h.ShowtimeId == s.Id && h.SeatId == seat.Id && h.ExpiresAtUtc > now)),
            })
            .ToListAsync();
        return list.Select(s => new UpcomingShowtimeDto(s.Id, s.Title, s.Format, s.AgeRating, s.Room,
            s.StartAt + off, s.EndAt + off, (int)Math.Floor((s.StartAt - now).TotalMinutes), s.Free, s.Total)).ToList();
    }

    // GET /api/showtimes?date=2026-11-28
    // cinemaId lấy từ token đăng nhập, không nhận từ app → không xem được rạp khác
    [HttpGet]
    public async Task<ActionResult<List<ShowtimeDto>>> GetByDate([FromQuery] DateOnly? date)
    {
        if (User.GetCinemaId() is not int cinemaId)
            return Forbid();

        var off = SeedData.VnOffset;
        var dayVn = (date ?? DateOnly.FromDateTime(DateTime.UtcNow.Add(off))).ToDateTime(TimeOnly.MinValue);
        var fromUtc = dayVn - off;          // 00:00 giờ VN đổi ra UTC
        var toUtc = fromUtc.AddDays(1);

        return await db.Showtimes
            .Where(s => s.CinemaId == cinemaId && s.StartAt >= fromUtc && s.StartAt < toUtc)
            .OrderBy(s => s.StartAt)
            .Select(s => new ShowtimeDto(
                s.Id, s.MovieId, s.Movie.Title, s.Movie.Format,
                s.RoomId, s.Room.Name,
                s.StartAt + off, s.EndAt + off, s.Movie.TrailerFileName != null))
            .ToListAsync();
    }
}
