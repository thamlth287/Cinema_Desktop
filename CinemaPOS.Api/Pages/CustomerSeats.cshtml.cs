using System.Security.Claims;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Pages;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CustomerSeatsModel(AppDbContext db, SeatHoldService holds) : PageModel
{
    public SeatMapDto Map { get; private set; } = null!;
    public int MovieId { get; private set; }
    public string? Notice { get; private set; }
    public bool CanHold { get; private set; }
    [TempData] public string? Confirmation { get; set; }

    public Task<IActionResult> OnGetAsync(int showtimeId) => LoadAsync(showtimeId);
    public Task<IActionResult> OnGetStateAsync(int showtimeId) => LoadAsync(showtimeId, stateOnly: true);

    public Task<IActionResult> OnPostHoldAsync(int showtimeId, [FromForm] List<int> seatIds) =>
        LoadAsync(showtimeId, seatIds);

    public Task<IActionResult> OnPostReleaseAsync(int showtimeId, [FromForm] List<int> seatIds) =>
        LoadAsync(showtimeId, seatIds, release: true);

    public string SeatLabel(SeatDto seat)
    {
        var state = seat.Status switch
        {
            SeatStatus.HeldByMe => "Bạn đang giữ",
            SeatStatus.Held => "Đang giữ ghế (khách khác)",
            SeatStatus.Sold => "Đã đặt",
            SeatStatus.Blocked => "Đang khóa",
            _ => "Trống",
        };
        return $"{seat.Row}{seat.Number} · {state}{(seat.CoupleGroup is null ? "" : " · Ghế đôi")}";
    }

    private async Task<IActionResult> LoadAsync(int showtimeId, List<int>? seatIds = null, bool release = false, bool stateOnly = false)
    {
        if (!ModelState.IsValid) return BadRequest();
        var show = await (from s in db.Showtimes
            join cinema in db.Cinemas on s.CinemaId equals cinema.Id
            where s.Id == showtimeId && !cinema.IsDemo
            select new { s.CinemaId, s.MovieId, s.StartAt }).SingleOrDefaultAsync(HttpContext.RequestAborted);
        if (show is null) return NotFound();
        MovieId = show.MovieId;

        var session = await HttpContext.AuthenticateAsync(CustomerPortalModel.Scheme);
        if (!Guid.TryParse(session.Principal?.FindFirstValue(CustomerPortalModel.CartClaim), out var cartId)
            || session.Properties?.ExpiresUtc is not { } sessionExpiry)
            return RedirectToPage("/CustomerPortal", new { movieId = MovieId,
                date = (show.StartAt + SeedData.VnOffset).ToString("yyyy-MM-dd") });

        stateOnly |= Request.Headers.Accept.ToString() == "application/json";
        string? message = null;
        if (seatIds is not null)
        {
            var request = new HoldRequest(showtimeId, cartId, seatIds);
            if (seatIds.Count == 0)
            {
                Notice = "Vui lòng chọn ít nhất một ghế.";
                Response.StatusCode = StatusCodes.Status400BadRequest;
            }
            else if (release)
            {
                var released = await holds.ReleaseAsync(show.CinemaId, request, online: true);
                message = released > 0 ? "Đã bỏ giữ ghế đã chọn." : "Ghế đã được trả.";
            }
            else
            {
                var result = await holds.HoldOnlineAsync(show.CinemaId, request, sessionExpiry.UtcDateTime);
                if (result.Success) message = result.Message;
                else
                {
                    Notice = result.Message;
                    Response.StatusCode = StatusCodes.Status409Conflict;
                }
            }
            if (!stateOnly && message is not null)
            {
                Confirmation = message;
                return RedirectToPage(new { showtimeId });
            }
        }

        var map = await holds.GetSeatMapAsync(show.CinemaId, showtimeId, cartId, online: true);
        if (map is null) return NotFound();
        Map = map;
        CanHold = show.StartAt > DateTime.UtcNow;
        if (stateOnly) return new JsonResult(new
        {
            canHold = CanHold,
            expires = map.MyHoldExpiresAtUtc?.Add(SeedData.VnOffset).ToString("HH:mm:ss"),
            message = Notice ?? message,
            seats = map.Seats.Select(s => new { s.Id, status = s.Status.ToString(), label = SeatLabel(s) })
        });
        return Page();
    }
}
