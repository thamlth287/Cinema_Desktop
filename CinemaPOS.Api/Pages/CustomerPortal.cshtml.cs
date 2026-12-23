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
public sealed class CustomerPortalModel(AppDbContext db, SeatHoldService holds, ReviewService reviews, MemberAccountService accounts,
    ReviewModerationQueue moderation) : PageModel
{
    internal const string Scheme = "CustomerPortal";
    internal const string CartClaim = "customer_cart";

    public sealed record Film(int Id, string Title, string Format, string AgeRating, int DurationMinutes,
        string Genre, string? TrailerFileName, DateTime? NextShow);
    public List<Film> Movies { get; private set; } = [];
    public MovieDto? Movie { get; private set; }
    public List<Screening> Screenings { get; private set; } = [];
    public DateOnly Today { get; } = DateOnly.FromDateTime(DateTime.UtcNow.Add(SeedData.VnOffset));
    public DateOnly SelectedDate { get; private set; }
    public string? CustomerName { get; private set; }
    public bool IsGuest { get; private set; }
    public bool ShowLogin { get; private set; }
    public int? RevealedReviewId { get; private set; }   // đánh giá spoiler khách đã chủ động bấm xem
    public int? ReviewRatingFilter { get; private set; }
    public bool HideSpoilerReviews { get; private set; }
    public List<MovieReview> PublicReviews { get; private set; } = [];
    public List<MovieReview> FilteredReviews { get; private set; } = [];
    public MovieReview? MyReview { get; private set; }
    public string? SummaryNote { get; private set; }
    public ReviewSummary? Summary { get; private set; }
    public bool CanReview { get; private set; }
    [TempData] public string? ReviewNotice { get; set; }
    public string? LoginError { get; private set; }
    public string? RegisterError { get; private set; }

    public async Task<IActionResult> OnGetAsync(int? movieId, DateOnly? date, bool login = false, int? reveal = null,
        int? reviewRating = null, bool hideSpoilers = false)
    {
        RevealedReviewId = reveal;
        ReviewRatingFilter = reviewRating is >= 1 and <= 5 ? reviewRating : null;
        HideSpoilerReviews = hideSpoilers;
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
            .Select(m => new MovieDto(m.Id, m.Title, m.DurationMinutes, m.Format, m.AgeRating, m.Genre, m.Description, m.TrailerFileName != null));
        if (movieId is null)
        {
            var now = DateTime.UtcNow;
            Movies = await db.Movies.Select(m => new Film(m.Id, m.Title, m.Format, m.AgeRating, m.DurationMinutes,
                m.Genre, m.TrailerFileName, db.Showtimes.Where(s => s.MovieId == m.Id && !s.Room.Cinema.IsDemo && s.StartAt > now)
                    .Min(s => (DateTime?)s.StartAt))).ToListAsync(HttpContext.RequestAborted);
            return Page();
        }

        Movie = await movies.SingleOrDefaultAsync(HttpContext.RequestAborted);
        if (Movie is null) return NotFound();
        PublicReviews = await db.MovieReviews.AsNoTracking().Where(r => r.MovieId == Movie.Id && r.Status == "Approved" && !r.IsToxic)
            .OrderByDescending(r => r.Id).ToListAsync(HttpContext.RequestAborted);
        FilteredReviews = PublicReviews
            .Where(r => (ReviewRatingFilter is null || r.Rating == ReviewRatingFilter) && (!HideSpoilerReviews || !r.IsSpoiler))
            .ToList();
        var cached = await db.MovieReviewSummaries.AsNoTracking().SingleOrDefaultAsync(s => s.MovieId == Movie.Id, HttpContext.RequestAborted);
        Summary = ReviewSummary.From(cached);
        if (cached != null && Summary != null)
        {
            var eligible = PublicReviews.Where(r => !r.IsSpoiler && !r.IsToxic).ToList();
            var sample = cached.SampleSize is int size ? $"Tóm tắt từ {size}/{cached.ReviewedCountAtGen} bài, ưu tiên bài mới và bài 1–3 sao. " : "";
            var updated = cached.LastGeneratedAt == default ? "" : $"Cập nhật {cached.LastGeneratedAt + SeedData.VnOffset:HH:mm dd/MM/yyyy}. ";
            var ratings = eligible.Count == 0 ? "" :
                $"{100.0 * eligible.Count(r => r.Rating >= 4) / eligible.Count:0.#}% trong {eligible.Count} bài hợp lệ hiện tại chấm 4 hoặc 5 sao.";
            SummaryNote = (sample + updated + ratings).Trim();
        }
        if (await ChatConversationService.ReadCustomerAsync(HttpContext) is { } reviewer)
        {
            MyReview = await reviews.FindMyReviewAsync(Movie.Id, reviewer, HttpContext.RequestAborted);
            CanReview = MyReview is null && await reviews.FindPurchaseAsync(Movie.Id, reviewer, HttpContext.RequestAborted) != null;
        }

        var availabilityNow = DateTime.UtcNow;
        var startUtc = SelectedDate.ToDateTime(TimeOnly.MinValue) - SeedData.VnOffset;
        var endUtc = startUtc.AddDays(1);
        Screenings = await (
            from show in db.Showtimes
            join cinema in db.Cinemas on show.CinemaId equals cinema.Id
            where show.MovieId == movieId && !cinema.IsDemo
                && show.StartAt >= startUtc && show.StartAt < endUtc
            orderby cinema.Name, show.StartAt, show.Room.Name
            select new Screening(show.Id, cinema.Id, cinema.Name, cinema.Address, show.Room.Name,
                show.StartAt + SeedData.VnOffset, show.EndAt + SeedData.VnOffset,
                show.Room.Seats.Count(seat => !seat.IsBlocked
                    && !db.TicketSeats.Any(t => t.ShowtimeId == show.Id && t.SeatId == seat.Id && t.IsActive)
                    && !db.SeatHolds.Any(h => h.ShowtimeId == show.Id && h.SeatId == seat.Id && h.ExpiresAtUtc > availabilityNow))))
            .ToListAsync(HttpContext.RequestAborted);
        return Page();
    }

    public async Task<IActionResult> OnPostReviewAsync(int movieId, int rating, string? content)
    {
        var ct = HttpContext.RequestAborted;
        var customer = await ChatConversationService.ReadCustomerAsync(HttpContext);
        if (customer is null || await reviews.FindPurchaseAsync(movieId, customer, ct) is not { } purchase)
            return StatusCode(403);
        content = content?.Trim();
        if (!ModelState.IsValid || rating is < 1 or > 5 || content is not { Length: > 0 and <= 2000 }) return BadRequest();
        if (await reviews.HasReviewAsync(movieId, customer, ct))
        {
            ReviewNotice = "Bạn đã gửi đánh giá cho phim này.";
            return RedirectToPage(new { movieId });
        }
        var review = new MovieReview { MovieId = movieId, CinemaId = purchase.CinemaId, MemberId = customer.MemberId,
            GuestCartId = purchase.GuestCartId, Rating = rating, Content = content };
        db.MovieReviews.Add(review);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            if (!await reviews.HasReviewAsync(movieId, customer, ct)) throw;
            ReviewNotice = "Bạn đã gửi đánh giá cho phim này.";
            return RedirectToPage(new { movieId });
        }
        // AI kiểm duyệt ở nền (AI-05): khách không phải chờ LLM; nếu AI gián đoạn đánh giá vẫn được lưu chờ duyệt (BR-17)
        moderation.Enqueue(review.Id);
        ReviewNotice = "Đã gửi đánh giá. Đánh giá sẽ hiển thị sau khi được duyệt.";
        return RedirectToPage(new { movieId });
    }

    public async Task<IActionResult> OnPostGuestAsync(int? movieId, DateOnly? date, bool chat = false, int? showtimeId = null)
    {
        if (!ModelState.IsValid) return BadRequest();
        await StartGuestAsync(HttpContext);
        if (showtimeId.HasValue) return RedirectToPage("/CustomerSeats", new { showtimeId });
        return chat ? RedirectToPage("/CustomerChat") : ReturnToPortal(movieId, date);
    }

    // Đăng nhập bằng mã thành viên hoặc số điện thoại
    public async Task<IActionResult> OnPostLoginAsync(int? movieId, DateOnly? date,
        [FromForm] string? code, [FromForm] string? password)
    {
        if (!ModelState.IsValid) return BadRequest();
        var member = await accounts.VerifyAsync(code, password, HttpContext.RequestAborted);
        if (member is not null) return await SignInMemberAsync(member, movieId, date);
        LoginError = "Mã thành viên/số điện thoại hoặc mật khẩu chưa đúng.";
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return await OnGetAsync(movieId, date, login: true);
    }

    // Đăng ký thành viên mới, hoặc kích hoạt thẻ đã tạo tại quầy (cần mã in trên thẻ)
    public async Task<IActionResult> OnPostRegisterAsync(int? movieId, DateOnly? date, [FromForm] string? fullName,
        [FromForm] string? phone, [FromForm] string? newPassword, [FromForm] string? confirmPassword, [FromForm] string? cardCode)
    {
        if (!ModelState.IsValid) return BadRequest();
        var result = newPassword != confirmPassword
            ? new MemberAccountResult(null, "Mật khẩu nhập lại chưa khớp.")
            : await accounts.RegisterAsync(fullName, phone, newPassword, cardCode, HttpContext.RequestAborted);
        if (result.Member is { } member)
        {
            ReviewNotice = $"Chào {member.FullName}! Mã thành viên của bạn là {member.Code}.";
            return await SignInMemberAsync(member, movieId, date);
        }
        RegisterError = result.Error;
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return await OnGetAsync(movieId, date, login: true);
    }

    private async Task<IActionResult> SignInMemberAsync(Member member, int? movieId, DateOnly? date)
    {
        var current = (await HttpContext.AuthenticateAsync(Scheme)).Principal;
        await SignInAsync([new(ClaimTypes.NameIdentifier, member.Id.ToString()),
            new(ClaimTypes.Name, member.FullName), new("customer_type", "member")],
            current?.FindFirstValue(CartClaim));
        return ReturnToPortal(movieId, date);
    }

    private RedirectToPageResult ReturnToPortal(int? movieId, DateOnly? date)
    {
        var routes = new RouteValueDictionary();
        if (movieId.HasValue) routes["movieId"] = movieId.Value;
        if (date.HasValue) routes["date"] = date.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return RedirectToPage("/CustomerPortal", routes);
    }

    public async Task<IActionResult> OnPostLogoutAsync()
    {
        var customer = (await HttpContext.AuthenticateAsync(Scheme)).Principal;
        if (Guid.TryParse(customer?.FindFirstValue(CartClaim), out var cartId))
            await holds.ReleaseCartAsync(cartId, online: true);
        await HttpContext.SignOutAsync(Scheme);
        return RedirectToPage("/CustomerPortal");
    }

    private Task SignInAsync(Claim[] claims, string? cartId = null) => SignInAsync(HttpContext, claims, cartId);

    private static Task SignInAsync(HttpContext http, Claim[] claims, string? cartId = null) =>
        http.SignInAsync(Scheme, new ClaimsPrincipal(new ClaimsIdentity(
            [.. claims, new Claim(CartClaim, cartId ?? Guid.NewGuid().ToString("N"))], Scheme)));

    /// <summary>Bắt đầu phiên khách vãng lai nếu chưa có phiên (dùng chung cho nút "Tiếp tục với tư cách khách" và widget trợ lý).</summary>
    internal static async Task StartGuestAsync(HttpContext http)
    {
        var customer = (await http.AuthenticateAsync(Scheme)).Principal;
        if (customer is null)
            await SignInAsync(http, [new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString("N")), new("customer_type", "guest")]);
        else if (!customer.HasClaim(c => c.Type == CartClaim))
            await SignInAsync(http, customer.Claims.ToArray());
    }

    public sealed record Screening(int Id, int CinemaId, string CinemaName, string Address, string Room,
        DateTime Start, DateTime End, int AvailableSeats);
}
