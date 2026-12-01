using System.Security.Claims;
using System.Text;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using System.Text.Json;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Pages;

[EnableRateLimiting("CustomerLogin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CustomerPortalModel(AppDbContext db, IConfiguration configuration, SeatHoldService holds, ReviewService reviews) : PageModel
{
    internal const string Scheme = "CustomerPortal";
    internal const string CartClaim = "customer_cart";
    private static readonly string MissingPasswordHash = BCrypt.Net.BCrypt.HashPassword(
        Guid.NewGuid().ToString("N"));

    public List<MovieDto> Movies { get; private set; } = [];
    public MovieDto? Movie { get; private set; }
    public List<Screening> Screenings { get; private set; } = [];
    public DateOnly Today { get; } = DateOnly.FromDateTime(DateTime.UtcNow.Add(SeedData.VnOffset));
    public DateOnly SelectedDate { get; private set; }
    public string? CustomerName { get; private set; }
    public bool IsGuest { get; private set; }
    public bool ShowLogin { get; private set; }
    public List<MovieReview> PublicReviews { get; private set; } = [];
    public ReviewSummary? Summary { get; private set; }
    public bool CanReview { get; private set; }
    [TempData] public string? ReviewNotice { get; set; }
    public string? LoginError { get; private set; }

    public async Task<IActionResult> OnGetAsync(int? movieId, DateOnly? date, bool login = false)
    {
        if (!ModelState.IsValid || date == DateOnly.MinValue || date == DateOnly.MaxValue)
            return BadRequest();

        ShowLogin = login;
        SelectedDate = date ?? Today;
        var customer = (await HttpContext.AuthenticateAsync(Scheme)).Principal;
        if (customer?.HasClaim(c => c.Type == CartClaim) == true)
        {
            CustomerName = customer.Identity?.Name;
            IsGuest = customer.HasClaim("customer_type", "guest");
        }

        var movies = db.Movies.Where(m => movieId == null || m.Id == movieId)
            .OrderBy(m => m.Title)
            .Select(m => new MovieDto(m.Id, m.Title, m.DurationMinutes, m.Format, m.AgeRating, m.Genre, m.Description));
        if (movieId is null)
        {
            Movies = await movies.ToListAsync(HttpContext.RequestAborted);
            return Page();
        }

        Movie = await movies.SingleOrDefaultAsync(HttpContext.RequestAborted);
        if (Movie is null) return NotFound();
        PublicReviews = await db.MovieReviews.AsNoTracking().Where(r => r.MovieId == Movie.Id && r.Status == "Approved")
            .OrderByDescending(r => r.Id).ToListAsync(HttpContext.RequestAborted);
        var cached = await db.Movies.Where(m => m.Id == Movie.Id).Select(m => m.ReviewSummaryJson).SingleAsync();
        Summary = cached == null ? null : JsonSerializer.Deserialize<ReviewSummary>(cached);
        if (customer?.HasClaim("customer_type", "member") == true && int.TryParse(customer.FindFirstValue(ClaimTypes.NameIdentifier), out var memberId))
            CanReview = await reviews.WatchedAtAsync(Movie.Id, memberId) != null
                && !await db.MovieReviews.AnyAsync(r => r.MovieId == Movie.Id && r.MemberId == memberId);

        var startUtc = SelectedDate.ToDateTime(TimeOnly.MinValue) - SeedData.VnOffset;
        var endUtc = startUtc.AddDays(1);
        Screenings = await (
            from show in db.Showtimes
            join cinema in db.Cinemas on show.CinemaId equals cinema.Id
            where show.MovieId == movieId && !cinema.IsDemo
                && show.StartAt >= startUtc && show.StartAt < endUtc
            orderby cinema.Name, show.StartAt, show.Room.Name
            select new Screening(show.Id, cinema.Id, cinema.Name, cinema.Address, show.Room.Name,
                show.StartAt + SeedData.VnOffset, show.EndAt + SeedData.VnOffset))
            .ToListAsync(HttpContext.RequestAborted);
        return Page();
    }

    public async Task<IActionResult> OnPostReviewAsync(int movieId, int rating, string? content)
    {
        var customer = (await HttpContext.AuthenticateAsync(Scheme)).Principal;
        if (customer?.HasClaim("customer_type", "member") != true ||
            !int.TryParse(customer.FindFirstValue(ClaimTypes.NameIdentifier), out var memberId)) return StatusCode(403);
        var cinema = await reviews.WatchedAtAsync(movieId, memberId);
        if (cinema is null) return StatusCode(403);
        content = content?.Trim();
        if (!ModelState.IsValid || rating is < 1 or > 5 || content is not { Length: > 0 and <= 2000 }) return BadRequest();
        var review = new MovieReview { MovieId = movieId, CinemaId = cinema.Value, MemberId = memberId, Rating = rating, Content = content };
        db.MovieReviews.Add(review);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            ReviewNotice = "Bạn đã gửi đánh giá cho phim này.";
            return RedirectToPage(new { movieId });
        }
        await reviews.ModerateAsync(review, HttpContext.RequestAborted);
        ReviewNotice = "Đã nhận đánh giá của bạn. Đánh giá được hiển thị sau khi duyệt.";
        return RedirectToPage(new { movieId });
    }

    public async Task<IActionResult> OnPostGuestAsync(int? movieId, DateOnly? date, bool chat = false)
    {
        if (!ModelState.IsValid) return BadRequest();
        var customer = (await HttpContext.AuthenticateAsync(Scheme)).Principal;
        if (customer is null)
            await SignInAsync([new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString("N")),
                new("customer_type", "guest")]);
        else if (!customer.HasClaim(c => c.Type == CartClaim))
            await SignInAsync(customer.Claims.ToArray());
        return chat ? RedirectToPage("/CustomerChat") : RedirectToPage(new { date });
    }

    public async Task<IActionResult> OnPostLoginAsync(int? movieId, DateOnly? date,
        [FromForm] string? code, [FromForm] string? password)
    {
        if (!ModelState.IsValid) return BadRequest();
        code = code?.Trim().ToUpperInvariant();
        if (code is { Length: > 0 and <= 32 } && code.All(char.IsAsciiLetterOrDigit)
            && password is { Length: > 0 } && Encoding.UTF8.GetByteCount(password) <= 72)
        {
            var hash = configuration[$"CustomerPortal:PasswordHashes:{code}"];
            if (BCrypt.Net.BCrypt.Verify(password, hash ?? MissingPasswordHash) && hash is not null)
            {
                var member = await db.Members.SingleOrDefaultAsync(m => m.Code == code, HttpContext.RequestAborted);
                if (member is not null)
                {
                    var current = (await HttpContext.AuthenticateAsync(Scheme)).Principal;
                    await SignInAsync([new(ClaimTypes.NameIdentifier, member.Id.ToString()),
                        new(ClaimTypes.Name, member.FullName), new("customer_type", "member")],
                        current?.FindFirstValue(CartClaim));
                    return RedirectToPage(new { date });
                }
            }
        }

        LoginError = "Mã thành viên hoặc mật khẩu chưa đúng.";
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return await OnGetAsync(movieId, date, login: true);
    }

    public async Task<IActionResult> OnPostLogoutAsync()
    {
        var customer = (await HttpContext.AuthenticateAsync(Scheme)).Principal;
        if (Guid.TryParse(customer?.FindFirstValue(CartClaim), out var cartId))
            await holds.ReleaseCartAsync(cartId, online: true);
        await HttpContext.SignOutAsync(Scheme);
        return RedirectToPage("/CustomerPortal");
    }

    private Task SignInAsync(Claim[] claims, string? cartId = null) =>
        HttpContext.SignInAsync(Scheme, new ClaimsPrincipal(new ClaimsIdentity(
            [..claims, new Claim(CartClaim, cartId ?? Guid.NewGuid().ToString("N"))], Scheme)));

    public sealed record Screening(int Id, int CinemaId, string CinemaName, string Address, string Room,
        DateTime Start, DateTime End);
}
