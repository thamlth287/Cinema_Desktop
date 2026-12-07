using System.Security.Claims;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Pages;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CustomerExploreModel(AppDbContext db, ProductService products) : PageModel
{
    public string Section { get; private set; } = "";
    public DateOnly Day { get; private set; }
    public int? CinemaId { get; private set; }
    public bool HasSession { get; private set; }
    public List<Show> Shows { get; private set; } = [];
    public List<Cinema> Cinemas { get; private set; } = [];
    public List<ProductDto> Combos { get; private set; } = [];
    public List<BenefitCode> Offers { get; private set; } = [];
    public List<Booking> Bookings { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(string section, DateOnly? date, int? cinemaId)
    {
        if (!ModelState.IsValid || date == DateOnly.MinValue || date == DateOnly.MaxValue) return BadRequest();
        Section = section;
        var ct = HttpContext.RequestAborted;
        var now = DateTime.UtcNow;
        var customer = (await HttpContext.AuthenticateAsync(CustomerPortalModel.Scheme)).Principal;
        HasSession = Guid.TryParse(customer?.FindFirstValue(CustomerPortalModel.CartClaim), out var cart);
        switch (section)
        {
            case "lich":
                CinemaId = cinemaId;
                Cinemas = await db.CustomerCinemas(includeDemo: true).ToListAsync(ct);
                Day = date ?? DateOnly.FromDateTime(now + SeedData.VnOffset);
                var start = Day.ToDateTime(TimeOnly.MinValue) - SeedData.VnOffset;
                var end = start.AddDays(1);
                Shows = await db.Showtimes.Where(s => (cinemaId == null || s.CinemaId == cinemaId) && s.StartAt >= start && s.StartAt < end)
                    .OrderBy(s => s.StartAt).ThenBy(s => s.Movie.Title)
                    .Select(s => new Show(s.Id, s.MovieId, s.Movie.Title, s.Room.Cinema.Name, s.Room.Name, s.StartAt,
                        s.Movie.TrailerFileName, s.Movie.Format,
                        s.Room.Cinema.IsDemo ? 0 : s.Room.Seats.Count(seat => !seat.IsBlocked
                            && !db.TicketSeats.Any(t => t.ShowtimeId == s.Id && t.SeatId == seat.Id && t.IsActive)
                            && !db.SeatHolds.Any(h => h.ShowtimeId == s.Id && h.SeatId == seat.Id && h.ExpiresAtUtc > now)),
                        s.Room.Cinema.IsDemo)).ToListAsync(ct);
                break;
            case "bap":
                Cinemas = await db.CustomerCinemas().ToListAsync(ct);
                CinemaId = cinemaId ?? Cinemas.FirstOrDefault()?.Id;
                if (CinemaId is int id)
                {
                    if (!Cinemas.Any(c => c.Id == id)) return NotFound();
                    Combos = (await products.GetForCinemaAsync(id)).Where(p => p.IsCombo).ToList();
                }
                var comboIds = Combos.Select(c => c.Id).ToArray();
                Offers = await db.BenefitCodes.AsNoTracking().Where(b => b.BenefitType == BenefitTypes.Coupon
                    && b.EmployeeId == null && b.IsActive && b.ValidFromUtc <= now && b.ValidToUtc >= now
                    && (b.MaxUses == null || b.UsedCount < b.MaxUses)
                    && (b.ProductId == null || comboIds.Contains(b.ProductId.Value))).OrderBy(b => b.Code).ToListAsync(ct);
                break;
            case "ve":
                if (!HasSession) break;
                int? member = customer?.HasClaim("customer_type", "member") == true
                    && int.TryParse(customer.FindFirstValue(ClaimTypes.NameIdentifier), out var idMember) ? idMember : null;
                Bookings = await db.CustomerBookings(cart, member).OrderByDescending(b => b.OrderId)
                    .Select(b => new Booking(b.OrderId, b.Order.Tickets.Select(t => t.ShowtimeId).First(),
                        b.BookingCode, b.Order.CreatedAtUtc, b.Order.NetAmount, b.Order.Status)).ToListAsync(ct);
                break;
            default: return NotFound();
        }
        return Page();
    }

    public sealed record Show(int Id, int MovieId, string Movie, string Cinema, string Room, DateTime Start, string? TrailerFileName, string Format, int AvailableSeats, bool IsDemo);
    public sealed record Booking(int OrderId, int ShowtimeId, string Code, DateTime Created, decimal Amount, string Status);
}
