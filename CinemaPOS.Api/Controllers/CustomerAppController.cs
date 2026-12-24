using System.Security.Claims;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Pages;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace CinemaPOS.Api.Controllers;

/// <summary>
/// API JSON cho app khách trên desktop (CinemaPOS.Customer).
/// Không có nghiệp vụ riêng: mỗi endpoint gọi lại đúng PageModel mà Cổng khách web đang dùng
/// (CustomerPortal, CustomerExplore, CustomerSeats, CustomerCheckout), nên giá, giữ ghế, mã giảm giá, thanh toán mô phỏng
/// và quyền xem vé giống hệt bản web. Dùng chung cookie phiên khách (Path=/khach) và trợ lý AI /khach/api/tro-ly.
/// Lệnh ghi yêu cầu antiforgery token (header RequestVerificationToken) lấy từ GET /khach/api/app/phien.
/// </summary>
[ApiController, Route("khach/api/app")]
[EnableRateLimiting("CustomerApp")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CustomerAppController(AppDbContext db, IAntiforgery antiforgery, IWebHostEnvironment env,
    TrailerStorage trailers, IMemoryCache cache) : ControllerBase
{
    /// <summary>Danh sách phim giữ trong bộ nhớ 30 giây: trang chủ, tìm kiếm và trang Lịch chiếu dùng chung, không truy vấn lại mỗi lần.</summary>
    private const string MoviesCacheKey = "customer-app:movies";
    private static readonly TimeSpan MoviesCacheTime = TimeSpan.FromSeconds(30);

    private sealed record MovieRow(AppMovieDto Movie, bool HasOpened);

    /// <summary>Chỉ báo có trailer khi file MP4 đã nằm trong thư mục trailer (đồng bộ xong), để app không hiện nút phát cho file chưa có.</summary>
    private bool TrailerReady(string? name) => name is { Length: > 0 } && name == Path.GetFileName(name)
        && System.IO.File.Exists(Path.Combine(trailers.DirectoryPath, name));

    /// <summary>Tạo PageModel của Cổng khách với đúng HttpContext của yêu cầu hiện tại (cookie, DI, phản hồi).</summary>
    private T Page<T>() where T : PageModel
    {
        var page = ActivatorUtilities.CreateInstance<T>(HttpContext.RequestServices);
        page.PageContext = new PageContext { HttpContext = HttpContext };
        return page;
    }

    private static DateTime Local(DateTime utc) => utc + SeedData.VnOffset;

    // ===== Phiên khách =====

    private static string RecoveryId(Guid key) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(key.ToByteArray()));

    [HttpGet("phien")]
    public async Task<CustomerSessionDto> Session()
    {
        var customer = await ChatConversationService.ReadCustomerAsync(HttpContext);
        var token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken ?? "";
        return new(customer is not null, customer?.MemberId is not null, customer?.Name, token);
    }

    [HttpGet("phien/ho-so")]
    public async Task<IActionResult> MemberProfile(CancellationToken ct)
    {
        var customer = await ChatConversationService.ReadCustomerAsync(HttpContext);
        if (customer?.MemberId is not int memberId)
            return Unauthorized(new AppMessageDto("Vui lòng đăng nhập thành viên để xem thông tin cá nhân."));
        var profile = await FindMemberProfileAsync(memberId, ct);
        return profile is null ? NotFound() : Ok(profile);
    }

    private Task<AppMemberProfileDto?> FindMemberProfileAsync(int memberId, CancellationToken ct) =>
        db.Members.Where(m => m.Id == memberId)
            .Select(m => new AppMemberProfileDto(m.Code, m.FullName, m.Phone, m.Email)).SingleOrDefaultAsync(ct);

    [HttpPost("phien/khach"), ValidateAntiForgeryToken]
    public async Task<IActionResult> StartGuest()
    {
        await CustomerPortalModel.StartGuestAsync(HttpContext);
        return Ok(new AppMessageDto("Đã bắt đầu phiên khách."));
    }

    [HttpPost("phien/dang-nhap"), ValidateAntiForgeryToken, EnableRateLimiting("CustomerAppLogin")]
    public async Task<IActionResult> Login(AppLoginRequest input)
    {
        var page = Page<CustomerPortalModel>();
        var result = await page.OnPostLoginAsync(null, null, input.Code, input.Password);
        return result is RedirectToPageResult ? Ok(new AppMessageDto("Đăng nhập thành công."))
            : BadRequest(new AppMessageDto(page.LoginError ?? "Mã thành viên/số điện thoại hoặc mật khẩu chưa đúng."));
    }

    [HttpPost("phien/dang-ky"), ValidateAntiForgeryToken, EnableRateLimiting("CustomerAppLogin")]
    public async Task<IActionResult> Register(AppRegisterRequest input)
    {
        var page = Page<CustomerPortalModel>();
        var result = await page.OnPostRegisterAsync(null, null, input.FullName, input.Phone, input.Password, input.ConfirmPassword, input.CardCode);
        return result is RedirectToPageResult ? Ok(new AppMessageDto(page.ReviewNotice ?? "Đăng ký thành công."))
            : BadRequest(new AppMessageDto(page.RegisterError ?? "Chưa đăng ký được. Vui lòng kiểm tra thông tin."));
    }

    // ===== Quên mật khẩu / đổi mật khẩu =====

    /// <summary>Gửi mã OTP 6 số tới số điện thoại thành viên (chế độ thử: trả mã về để hiển thị, không gửi SMS).</summary>
    [HttpPost("phien/quen-mat-khau/otp"), ValidateAntiForgeryToken, EnableRateLimiting("CustomerAppLogin")]
    public async Task<IActionResult> RequestOtp(AppOtpRequest input, [FromServices] PasswordOtpService otp)
    {
        var result = await otp.RequestAsync(input.Phone, HttpContext.RequestAborted);
        var dto = new AppOtpSentDto(result.Message, result.ResendSeconds, result.DemoCode);
        return result.Ok ? Ok(dto) : BadRequest(dto);
    }

    /// <summary>Đặt mật khẩu mới bằng mã OTP. Thành công thì app đăng nhập lại bằng mật khẩu mới.</summary>
    [HttpPost("phien/quen-mat-khau"), ValidateAntiForgeryToken, EnableRateLimiting("CustomerAppLogin")]
    public async Task<IActionResult> ResetPassword(AppResetPasswordRequest input, [FromServices] PasswordOtpService otp)
    {
        var error = await otp.ResetAsync(input.Phone, input.Code, input.NewPassword, input.ConfirmPassword, HttpContext.RequestAborted);
        return error is null ? Ok(new AppMessageDto("Đã đặt lại mật khẩu.")) : BadRequest(new AppMessageDto(error));
    }

    /// <summary>Đổi mật khẩu cho thành viên đang đăng nhập (cần mật khẩu hiện tại).</summary>
    [HttpPost("phien/doi-mat-khau"), ValidateAntiForgeryToken, EnableRateLimiting("CustomerAppLogin")]
    public async Task<IActionResult> ChangePassword(AppChangePasswordRequest input, [FromServices] PasswordOtpService otp)
    {
        var customer = await ChatConversationService.ReadCustomerAsync(HttpContext);
        if (customer?.MemberId is not int memberId) return Unauthorized(new AppMessageDto("Vui lòng đăng nhập thành viên để đổi mật khẩu."));
        var error = await otp.ChangeAsync(memberId, input.CurrentPassword, input.NewPassword, input.ConfirmPassword, HttpContext.RequestAborted);
        return error is null ? Ok(new AppMessageDto("Đã đổi mật khẩu.")) : BadRequest(new AppMessageDto(error));
    }

    [HttpPost("phien/dang-xuat"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await Page<CustomerPortalModel>().OnPostLogoutAsync();
        return Ok(new AppMessageDto("Đã đăng xuất."));
    }

    // ===== Phim =====

    /// <summary>Danh sách phim. status: now (đã khởi chiếu và còn lịch), upcoming (chưa khởi chiếu), all. q: tìm gần đúng theo tên (gõ không dấu được).</summary>
    [HttpGet("phim")]
    public async Task<List<AppMovieDto>> Movies(string? status, string? q, CancellationToken ct)
    {
        var rows = await cache.GetOrCreateAsync(MoviesCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = MoviesCacheTime;
            return await LoadMoviesAsync(ct);
        }) ?? [];
        IEnumerable<MovieRow> list = status switch
        {
            "upcoming" => rows.Where(r => !r.HasOpened),
            "all" => rows,
            _ => rows.Where(r => r.HasOpened && r.Movie.NextShowLocal != null),
        };
        if (!string.IsNullOrWhiteSpace(q)) list = ChatText.Best(list, q, r => r.Movie.Title);
        else list = status == "upcoming"
            ? list.OrderBy(r => r.Movie.NextShowLocal ?? DateTime.MaxValue).ThenBy(r => r.Movie.Title)
            : list.OrderBy(r => r.Movie.NextShowLocal).ThenBy(r => r.Movie.Title);
        return list.Select(r => r.Movie).ToList();
    }

    /// <summary>
    /// Một truy vấn cho cả danh sách: suất gần nhất, đã khởi chiếu, điểm trung bình và số đánh giá đều tính trong SQL
    /// (trước đây kéo toàn bộ điểm đánh giá của mọi phim về rồi mới tính trung bình).
    /// </summary>
    private async Task<List<MovieRow>> LoadMoviesAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var todayEnd = DateOnly.FromDateTime(Local(now)).AddDays(1).ToDateTime(TimeOnly.MinValue) - SeedData.VnOffset;
        var rows = await db.Movies.AsNoTracking().Select(m => new
        {
            m.Id, m.Title, m.Genre, m.AgeRating, m.DurationMinutes, m.Format, m.Description, m.TrailerFileName,
            Next = db.Showtimes.Where(s => s.MovieId == m.Id && s.StartAt > now && !s.Room.Cinema.IsDemo).Min(s => (DateTime?)s.StartAt),
            Opened = db.Showtimes.Any(s => s.MovieId == m.Id && s.StartAt < todayEnd && !s.Room.Cinema.IsDemo),
            Rating = db.MovieReviews.Where(r => r.MovieId == m.Id && r.Status == "Approved" && !r.IsToxic).Average(r => (double?)r.Rating),
            RatingCount = db.MovieReviews.Count(r => r.MovieId == m.Id && r.Status == "Approved" && !r.IsToxic),
        }).ToListAsync(ct);
        return rows.Select(r => new MovieRow(new AppMovieDto(r.Id, r.Title, r.Genre, r.AgeRating, r.DurationMinutes, r.Format, r.Description,
            Poster(r.TrailerFileName), TrailerReady(r.TrailerFileName), r.Next is { } n ? Local(n) : null,
            r.Rating is { } avg ? Math.Round(avg, 1) : null, r.RatingCount), r.Opened)).ToList();
    }

    /// <summary>Chi tiết phim, tóm tắt AI, đánh giá công khai (spoiler có cờ), suất chiếu theo ngày; dùng CustomerPortalModel.</summary>
    [HttpGet("phim/{id:int}")]
    public async Task<IActionResult> Movie(int id, DateOnly? date)
    {
        var page = Page<CustomerPortalModel>();
        var result = await page.OnGetAsync(id, date);
        if (result is not PageResult || page.Movie is not { } m) return result is BadRequestResult ? BadRequest() : NotFound();
        var ratings = page.PublicReviews.Where(r => !r.IsToxic).Select(r => r.Rating).ToList();
        var now = DateTime.UtcNow;
        // Gộp hai truy vấn (suất gần nhất, tên file trailer) thành một lượt gọi database
        var extra = await db.Movies.Where(x => x.Id == id).Select(x => new
        {
            x.TrailerFileName,
            Next = db.Showtimes.Where(s => s.MovieId == id && s.StartAt > now && !s.Room.Cinema.IsDemo).Min(s => (DateTime?)s.StartAt),
        }).SingleAsync(HttpContext.RequestAborted);
        var movie = new AppMovieDto(m.Id, m.Title, m.Genre, m.AgeRating, m.DurationMinutes, m.Format, m.Description, Poster(extra.TrailerFileName),
            TrailerReady(extra.TrailerFileName), extra.Next is { } n ? Local(n) : null,
            ratings.Count > 0 ? Math.Round(ratings.Average(), 1) : null, ratings.Count);
        var myReview = page.MyReview is { } mine
            ? new AppMyReviewDto(mine.Id, mine.Rating, mine.Content, mine.Status, mine.IsSpoiler, Local(mine.CreatedAtUtc))
            : null;
        return Ok(new AppMovieDetailDto(movie, page.Summary?.Overall, [.. page.Summary?.Pros ?? []], [.. page.Summary?.Cons ?? []],
            page.PublicReviews.Where(r => !r.IsToxic).Select(r => new AppReviewDto(r.Id, r.Rating, r.Content, r.IsSpoiler, Local(r.CreatedAtUtc))).ToList(),
            page.CanReview, page.SelectedDate,
            page.Screenings.Select(s => new AppScreeningDto(s.Id, s.CinemaName, s.Address, s.Room, s.Start, s.End, s.AvailableSeats, m.Title, m.Id, m.Format)).ToList(),
            page.SummaryNote, myReview));
    }

    /// <summary>Khách đã mua vé hợp lệ của phim có thể gửi đánh giá để kiểm duyệt.</summary>
    [HttpPost("phim/{id:int}/danh-gia"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Review(int id, AppReviewRequest input)
    {
        var page = Page<CustomerPortalModel>();
        var result = await page.OnPostReviewAsync(id, input.Rating, input.Content);
        return result switch
        {
            RedirectToPageResult => Ok(new AppMessageDto(page.ReviewNotice ?? "Đã nhận đánh giá của bạn.")),
            StatusCodeResult { StatusCode: 403 } => StatusCode(403, new AppMessageDto("Bạn cần có vé hợp lệ của phim này để gửi đánh giá.")),
            _ => BadRequest(new AppMessageDto("Hãy chọn từ 1 đến 5 sao và nhập nhận xét tối đa 2.000 ký tự.")),
        };
    }

    // ===== Lịch chiếu =====

    [HttpGet("rap")]
    public async Task<List<AppCinemaDto>> Cinemas(CancellationToken ct) =>
        await db.CustomerCinemas(includeDemo: true)
            .Select(c => new AppCinemaDto(c.Id, c.IsDemo ? c.Name + " (demo)" : c.Name)).ToListAsync(ct);

    [HttpGet("suat/{showtimeId:int}/combo")]
    public async Task<IActionResult> QuickCombos(int showtimeId, [FromServices] ProductService products)
    {
        var cinema = await db.Showtimes.Where(s => s.Id == showtimeId && !s.Room.Cinema.IsDemo)
            .Select(s => (int?)s.CinemaId).SingleOrDefaultAsync(HttpContext.RequestAborted);
        if (cinema is not int id) return NotFound();
        return Ok((await products.GetForCinemaAsync(id)).Where(p => p.IsCombo && p.Available > 0));
    }

    [HttpGet("lich")]
    public async Task<IActionResult> Schedule(DateOnly? date, int? cinemaId)
    {
        var page = Page<CustomerExploreModel>();
        if (await page.OnGetAsync("lich", date, cinemaId) is not PageResult) return BadRequest();
        return Ok(page.Shows.Select(s => new AppScreeningDto(s.Id, s.Cinema, "", s.Room, Local(s.Start), Local(s.Start), s.AvailableSeats,
            s.Movie, s.MovieId, s.Format, s.IsDemo)).ToList());
    }

    // ===== Ghế: dùng CustomerSeatsModel (cùng quy tắc giữ ghế, hết hạn, tính tiền với web) =====

    [HttpGet("suat/{id:int}/ghe")]
    public Task<IActionResult> Seats(int id) => SeatStateAsync(id, null, false);

    [HttpPost("suat/{id:int}/giu"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Hold(int id, AppSeatsRequest input)
    {
        var page = Page<CustomerSeatsModel>();
        var result = await page.OnPostHoldAsync(id, input.SeatIds ?? []);
        return await AfterSeatChangeAsync(id, page, result);
    }

    [HttpPost("suat/{id:int}/bo"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Release(int id, AppSeatsRequest input)
    {
        var page = Page<CustomerSeatsModel>();
        var result = await page.OnPostReleaseAsync(id, input.SeatIds ?? []);
        return await AfterSeatChangeAsync(id, page, result);
    }

    /// <summary>Đổi loại vé (Adult, U22, Children, Couple, Couple U22) cho ghế đang giữ; trả sơ đồ và hóa đơn mới.</summary>
    [HttpPost("suat/{id:int}/loai-ve"), ValidateAntiForgeryToken]
    public async Task<IActionResult> TicketType(int id, AppTicketTypeRequest input)
    {
        if (input.SeatId <= 0 || string.IsNullOrWhiteSpace(input.Code) || input.Code.Length > 20)
            return BadRequest(new AppMessageDto("Loại vé không hợp lệ."));
        var page = Page<CustomerSeatsModel>();
        var result = await page.OnPostTicketTypeAsync(id, input.SeatId, input.Code.Trim().ToUpperInvariant());
        return await AfterSeatChangeAsync(id, page, result);
    }

    private async Task<IActionResult> AfterSeatChangeAsync(int id, CustomerSeatsModel page, IActionResult result)
    {
        if (result is NotFoundResult) return NotFound();
        if (result is RedirectToPageResult { PageName: "/CustomerPortal" }) return Unauthorized(new AppMessageDto("Phiên đã hết hạn."));
        bool failed = Response.StatusCode is 400 or 409;
        return await SeatStateAsync(id, page.Notice ?? page.Confirmation, failed);
    }

    private async Task<IActionResult> SeatStateAsync(int id, string? message, bool failed)
    {
        Response.StatusCode = 200;
        var page = Page<CustomerSeatsModel>();
        var result = await page.OnGetStateAsync(id);
        if (result is NotFoundResult) return NotFound();
        if (result is RedirectToPageResult) return Unauthorized(new AppMessageDto("Phiên đã hết hạn."));
        if (result is not JsonResult) return BadRequest();
        var map = page.Map;
        return Ok(new AppSeatMapDto(map.ShowtimeId, page.MovieId, map.MovieTitle, map.Format, map.RoomName, map.StartAtLocal, page.CanHold,
            map.MyHoldExpiresAtUtc, map.Seats, page.Bill.Select(b => new AppBillLineDto(b.Seats, b.Name, b.Price, b.SeatId, b.Code,
                b.Choices?.Select(c => new AppTicketChoiceDto(c.Code, c.Name, c.Price, c.RequiresIdCheck)).ToList())).ToList(),
            page.TicketTotal, page.BillError, page.CanCheckout, message, failed, page.TicketNote));
    }

    // ===== Thanh toán: dùng CustomerCheckoutModel (báo giá có chữ ký, kiểm tra lại ghế/giá khi xác nhận) =====

    /// <summary>Báo giá: vé đang giữ + combo + mã giảm giá. Draft = mã đơn nháp do trợ lý AI lập (lấy combo trong đơn nháp).</summary>
    [HttpPost("thanh-toan/bao-gia"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Quote(AppQuoteRequest input)
    {
        var page = Page<CustomerCheckoutModel>();
        var result = input.Draft is Guid draft && input.Quantities is null
            ? await page.OnGetAsync(input.ShowtimeId, null, draft)
            : await page.OnPostReviewAsync(input.ShowtimeId, input.Quantities ?? [], input.BenefitCode, input.Method ?? PaymentMethods.QR);
        var status = Response.StatusCode;
        Response.StatusCode = 200;
        if (result is NotFoundResult) return NotFound(new AppMessageDto("Không tìm thấy suất chiếu hoặc đơn nháp."));
        if (result is RedirectToPageResult { PageName: "/CustomerPortal" }) return Unauthorized(new AppMessageDto("Phiên đã hết hạn."));
        if (result is RedirectToPageResult done && done.RouteValues?["receipt"] is string receipt)
            return Ok(await ReceiptAsync(input.ShowtimeId, receipt));   // đơn nháp này đã thanh toán trước đó
        if (result is not PageResult) return BadRequest(new AppMessageDto("Phương thức thanh toán hoặc mã giảm giá không hợp lệ."));
        var dto = new AppQuoteDto(input.ShowtimeId,
            page.Tickets.Select(t => new AppBillLineDto(t.Seats, t.Name, t.Price)).ToList(),
            page.SelectedCombos.Select(c => new AppComboLineDto(c.Product.Id, c.Product.Name, c.Product.Price, c.Quantity)).ToList(),
            page.Combos, page.Discount, page.Tickets.Count == 0 ? 0 : page.Total, page.QuoteToken, page.ErrorMessage,
            page.Method, page.BenefitCode, page.Map?.MyHoldExpiresAtUtc, page.TicketNote, page.QuoteKey is Guid key ? RecoveryId(key) : null, page.Wallet, page.GiftAmount);
        return status == 409 ? Conflict(dto) : Ok(dto);
    }

    /// <summary>Khách bấm xác nhận thanh toán (mô phỏng). Backend kiểm tra lại ghế, giá, tồn kho trước khi tạo đơn.</summary>
    [HttpPost("thanh-toan/xac-nhan"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(AppConfirmRequest input)
    {
        var page = Page<CustomerCheckoutModel>();
        var result = await page.OnPostConfirmAsync(input.ShowtimeId, input.QuoteToken);
        Response.StatusCode = 200;
        if (result is RedirectToPageResult redirect && redirect.RouteValues?["receipt"] is string receipt)
            return Ok(await ReceiptAsync(input.ShowtimeId, receipt));
        if (result is BadRequestResult) return BadRequest(new AppMessageDto("Báo giá không hợp lệ hoặc không thuộc phiên này."));
        return Conflict(new AppMessageDto(page.ErrorMessage ?? "Không hoàn tất được thanh toán. Vui lòng chọn lại ghế."));
    }

    /// <summary>Tạo mã QR thanh toán mô phỏng: người dùng quét QR (hoặc mở link) để bấm nút xác nhận thanh toán thành công.</summary>
    [HttpPost("thanh-toan/qr"), ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateQrPayment(AppQrPaymentRequest input, [FromServices] QrPaymentSessionStore store,
        [FromServices] IConfiguration config, CancellationToken ct)
    {
        var customer = await ChatConversationService.ReadCustomerAsync(HttpContext);
        if (customer is null) return Unauthorized(new AppMessageDto("Phiên đã hết hạn."));
        var page = Page<CustomerCheckoutModel>();
        var info = page.InspectQuote(input.ShowtimeId, input.QuoteToken, customer.Cart, customer.MemberId);
        if (info is null) return BadRequest(new AppMessageDto("Báo giá không hợp lệ hoặc không thuộc phiên này."));
        if (info.ExpiresAtUtc <= DateTime.UtcNow) return Conflict(new AppMessageDto("Ghế đã hết thời gian giữ. Vui lòng chọn lại."));

        var show = await db.Showtimes.AsNoTracking().Where(s => s.Id == input.ShowtimeId)
            .Select(s => new { s.Movie.Title, Room = s.Room.Name, s.StartAt }).SingleOrDefaultAsync(ct);
        if (show is null) return NotFound(new AppMessageDto("Không tìm thấy suất chiếu."));
        var seats = await db.Seats.AsNoTracking().Where(s => info.SeatIds.Contains(s.Id))
            .OrderBy(s => s.Row).ThenBy(s => s.Number).Select(s => s.Row + s.Number).ToListAsync(ct);
        var payable = Math.Max(0, info.Total - info.GiftAmount);
        var session = store.Create(input.ShowtimeId, info.CinemaId, customer.Cart, customer.MemberId, input.QuoteToken,
            show.Title, show.Room, Local(show.StartAt), string.Join(", ", seats), payable, info.ExpiresAtUtc);
        var payUrl = QrPaymentSessionStore.BuildPayUrl(Request, config, session.Code);
        return Ok(new AppQrPaymentDto(session.Code, payUrl, session.Amount, session.ExpiresAtUtc));
    }

    /// <summary>Kiểm tra trạng thái thanh toán QR mô phỏng để ứng dụng tự động mở biên nhận sau khi khách quét & xác nhận.</summary>
    [HttpGet("thanh-toan/qr/{code}")]
    public async Task<IActionResult> QrPaymentStatus(string code, [FromServices] QrPaymentSessionStore store)
    {
        var customer = await ChatConversationService.ReadCustomerAsync(HttpContext);
        if (customer is null) return Unauthorized(new AppMessageDto("Phiên đã hết hạn."));
        var session = store.Get(code);
        if (session is null || session.CartId != customer.Cart) return NotFound(new AppMessageDto("Không tìm thấy phiên thanh toán QR."));
        if (session.Status == "Pending" && session.ExpiresAtUtc <= DateTime.UtcNow)
            return Ok(new AppQrPaymentStatusDto("Expired", null, "Đã hết thời gian giữ ghế."));
        return Ok(new AppQrPaymentStatusDto(session.Status, session.Receipt, session.Error));
    }

    private async Task<AppReceiptDto?> ReceiptAsync(int showtimeId, string receipt)
    {
        var page = Page<CustomerCheckoutModel>();
        if (await page.OnGetAsync(showtimeId, receipt) is not PageResult || page.BookingCode is null) return null;
        return await WithPickupAsync(new AppReceiptDto(showtimeId, page.BookingCode, page.IsRefunded, page.Receipt));
    }

    private async Task<AppReceiptDto> WithPickupAsync(AppReceiptDto dto)
    {
        if (dto.IsRefunded || dto.Receipt is not { } receipt || string.IsNullOrEmpty(dto.BookingCode)) return dto;
        var booking = await db.OnlineBookings.AsNoTracking()
            .Where(b => b.OrderId == receipt.OrderId && b.BookingCode == dto.BookingCode && b.Order.Status == OrderStatus.Paid)
            .Select(b => new { b.ProductsCollectedAtUtc, Products = b.Order.Items.Any(i => i.Kind == OrderItemKind.Product) })
            .SingleOrDefaultAsync(HttpContext.RequestAborted);
        if (booking == null) return dto;
        var tickets = await db.Tickets.AsNoTracking().Where(t => t.OrderId == receipt.OrderId)
            .Select(t => new { t.TicketCode, t.CheckedInAtUtc }).ToListAsync(HttpContext.RequestAborted);
        return dto with
        {
            HasProducts = booking.Products,
            ProductsCollectedLocal = booking.ProductsCollectedAtUtc + SeedData.VnOffset,
            GateTimes = tickets.ToDictionary(t => t.TicketCode, t => t.CheckedInAtUtc + SeedData.VnOffset)
        };
    }

    // ===== Vé của tôi =====

    [HttpGet("ve")]
    public async Task<IActionResult> Bookings()
    {
        var page = Page<CustomerExploreModel>();
        if (await page.OnGetAsync("ve", null, null) is not PageResult) return BadRequest();
        if (!page.HasSession) return Unauthorized(new AppMessageDto("Phiên đã hết hạn."));
        var ids = page.Bookings.Select(b => b.ShowtimeId).Distinct().ToList();
        var shows = await db.Showtimes.Where(s => ids.Contains(s.Id)).Select(s => new { s.Id, s.Movie.Title, s.StartAt })
            .ToDictionaryAsync(s => s.Id, HttpContext.RequestAborted);
        return Ok(page.Bookings.Select(b => new AppBookingDto(b.OrderId, b.ShowtimeId, b.Code, Local(b.Created), b.Amount, b.Status,
            shows.GetValueOrDefault(b.ShowtimeId)?.Title ?? "", shows.GetValueOrDefault(b.ShowtimeId) is { } s ? Local(s.StartAt) : null)).ToList());
    }

    /// <summary>Mở lại vé đã mua (mã nhận vé + biên nhận); chỉ chủ đơn mới xem được.</summary>
    [HttpGet("ve/{orderId:int}")]
    public async Task<IActionResult> Booking(int orderId, int showtimeId)
    {
        var page = Page<CustomerCheckoutModel>();
        var result = await page.OnGetBookingAsync(showtimeId, orderId);
        if (result is not RedirectToPageResult redirect || redirect.RouteValues?["receipt"] is not string receipt) return NotFound();
        return await ReceiptAsync(showtimeId, receipt) is { } dto ? Ok(dto) : NotFound();
    }

    [HttpGet("giao-dich")]
    public async Task<IActionResult> Transactions(CancellationToken ct)
    {
        var customer = await ChatConversationService.ReadCustomerAsync(HttpContext);
        if (customer is null) return Unauthorized(new AppMessageDto("Phiên đã hết hạn."));

        var profile = customer.MemberId is int memberId
            ? await FindMemberProfileAsync(memberId, ct)
            : null;
        var orderIds = await db.CustomerOrderIdsAsync(customer.Cart, customer.MemberId, ct);
        if (orderIds.Count == 0)
            return Ok(new AppTransactionHistoryDto(profile, []));

        var rows = await (from order in db.Orders.AsNoTracking()
                          join cinema in db.Cinemas.AsNoTracking() on order.CinemaId equals cinema.Id
                          where orderIds.Contains(order.Id)
                          orderby order.CreatedAtUtc descending, order.Id descending
                          select new
                          {
                              order.Id, order.IdempotencyKey, order.OrderCode, order.CreatedAtUtc, order.NetAmount, order.Status, order.Channel, CinemaName = cinema.Name,
                          }).ToListAsync(ct);

        var refundableIds = (await RefundService.RefundableOnline(db, DateTime.UtcNow)
            .Where(o => orderIds.Contains(o.Id))
            .Select(o => o.Id).ToListAsync(ct)).ToHashSet();
        var bookingCodes = await db.OnlineBookings.AsNoTracking()
            .Where(b => orderIds.Contains(b.OrderId))
            .ToDictionaryAsync(b => b.OrderId, b => b.BookingCode, ct);
        var firstShowtimes = await db.Tickets.AsNoTracking()
            .Where(t => orderIds.Contains(t.OrderId))
            .GroupBy(t => t.OrderId)
            .Select(g => new { OrderId = g.Key, ShowtimeId = g.OrderBy(t => t.Id).Select(t => t.ShowtimeId).First() })
            .ToDictionaryAsync(x => x.OrderId, x => x.ShowtimeId, ct);

        var showIds = firstShowtimes.Values.Distinct().ToArray();
        var shows = showIds.Length == 0
            ? []
            : await db.Showtimes.AsNoTracking().Where(s => showIds.Contains(s.Id))
                .Select(s => new { s.Id, s.Movie.Title, s.StartAt })
                .ToDictionaryAsync(s => s.Id, ct);
        var history = rows.Select(row =>
        {
            var show = firstShowtimes.TryGetValue(row.Id, out var showId) ? shows.GetValueOrDefault(showId) : null;
            return new AppTransactionDto(row.Id, row.OrderCode, bookingCodes.GetValueOrDefault(row.Id), Local(row.CreatedAtUtc), row.NetAmount,
                row.Status, row.CinemaName, row.Channel, show?.Title, show is null ? null : Local(show.StartAt), RecoveryId(row.IdempotencyKey),
                refundableIds.Contains(row.Id));
        }).ToList();
        return Ok(new AppTransactionHistoryDto(profile, history));
    }

    [HttpPost("giao-dich/{orderId:int}/hoan"), ValidateAntiForgeryToken]
    public async Task<IActionResult> Refund(int orderId, [FromServices] RefundService refunds, CancellationToken ct)
    {
        var customer = await ChatConversationService.ReadCustomerAsync(HttpContext);
        if (customer is null) return Unauthorized(new AppMessageDto("Phiên đã hết hạn."));
        try
        {
            await refunds.RefundOnlineAsync(customer.Cart, customer.MemberId, orderId, ct);
            return Ok(new AppMessageDto("Đã hoàn toàn bộ đơn. Mã nhận vé không còn hiệu lực."));
        }
        catch (KeyNotFoundException) { return NotFound(new AppMessageDto("Không tìm thấy đơn của bạn.")); }
        catch (CheckoutException ex) { return Conflict(new AppMessageDto(ex.Message)); }
        catch (DbUpdateException) { return Conflict(new AppMessageDto("Đơn hàng vừa thay đổi. Vui lòng tải lại và thử lại.")); }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 1205)
        {
            return Conflict(new AppMessageDto("Hệ thống đang xử lý giao dịch khác. Vui lòng thử lại."));
        }
    }

    [HttpGet("giao-dich/{orderId:int}")]
    public async Task<IActionResult> Transaction(int orderId, [FromServices] CheckoutService checkout, CancellationToken ct)
    {
        var customer = await ChatConversationService.ReadCustomerAsync(HttpContext);
        if (customer is null) return Unauthorized(new AppMessageDto("Phiên đã hết hạn."));

        var ownedIds = await db.CustomerOrderIdsAsync(customer.Cart, customer.MemberId, ct);
        if (!ownedIds.Contains(orderId)) return NotFound();

        var order = await db.Orders.AsNoTracking().Include(o => o.Items).Include(o => o.Payments)
            .Include(o => o.Tickets).ThenInclude(t => t.Seats).AsSplitQuery().SingleOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null) return NotFound();

        var bookingCode = await db.OnlineBookings.AsNoTracking().Where(b => b.OrderId == orderId)
            .Select(b => b.BookingCode).SingleOrDefaultAsync(ct);
        if (order.Channel != "POS" && bookingCode == null && (customer.MemberId is null || order.MemberId != customer.MemberId))
            return NotFound();
        var receipt = await checkout.ToResultAsync(order);
        if (order.MemberId != customer.MemberId)
            receipt = receipt with { MemberName = null, MemberPoints = 0, PointsEarned = 0, BenefitName = null, Payments = [] };
        return Ok(await WithPickupAsync(new AppReceiptDto(order.Tickets.Select(t => t.ShowtimeId).FirstOrDefault(), bookingCode ?? "",
            order.Status == OrderStatus.Refunded, receipt with
            {
                EmployeeName = "",
                Payments = receipt.Payments.Select(p => p with { Reference = null }).ToList(),
            }, order.Status)));
    }

    /// <summary>Poster theo quy ước Cổng khách: wwwroot/customer/posters/&lt;tên trailer&gt;.jpg.</summary>
    private string? Poster(string? trailer)
    {
        if (trailer is null) return null;
        var path = "customer/posters/" + Path.GetFileNameWithoutExtension(trailer) + ".jpg";
        return env.WebRootFileProvider.GetFileInfo(path).Exists ? "/" + path : null;
    }
}
