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
public class ShowtimesController(AppDbContext db) : ControllerBase
{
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
                s.StartAt + off, s.EndAt + off))
            .ToListAsync();
    }
}
