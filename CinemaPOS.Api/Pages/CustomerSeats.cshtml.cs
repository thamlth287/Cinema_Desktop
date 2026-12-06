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
public sealed class CustomerSeatsModel(
    AppDbContext db,
    SeatHoldService holds,
    PricingService pricing,
    ProductService products) : PageModel
{
    public SeatMapDto Map { get; private set; } = null!;

    public int MovieId { get; private set; }

    public int CinemaId { get; private set; }

    public string? Notice { get; private set; }

    public bool CanHold { get; private set; }

    public List<ProductDto> Combos { get; private set; } = [];

    public List<BillLine> Bill { get; } = [];

    public decimal TicketTotal => Bill.Sum(line => line.Price);

    public string? BillError { get; private set; }

    public bool CanCheckout =>
        CanHold &&
        BillError is null &&
        Bill.Count > 0 &&
        Map.MyHoldExpiresAtUtc is { } expires &&
        expires > DateTime.UtcNow;

    /// <summary>Một dòng vé: ghế (cặp ghế đôi), loại vé đang áp dụng và các loại vé khách có thể đổi sang.</summary>
    public sealed record BillLine(
        string Seats,
        string Name,
        decimal Price,
        int SeatId = 0,
        string Code = "",
        List<TicketChoice>? Choices = null
    );

    /// <summary>Lưu ý khi có vé ưu đãi (cần giấy tờ tại quầy).</summary>
    public string TicketNote { get; private set; } = "";

    private Guid CartId { get; set; }

    [TempData]
    public string? Confirmation { get; set; }

    public Task<IActionResult> OnGetAsync(int showtimeId)
    {
        return LoadAsync(showtimeId);
    }

    public Task<IActionResult> OnGetStateAsync(int showtimeId)
    {
        return LoadAsync(showtimeId, stateOnly: true);
    }

    public Task<IActionResult> OnPostHoldAsync(
        int showtimeId,
        [FromForm] List<int> seatIds)
    {
        return LoadAsync(showtimeId, seatIds);
    }

    /// <summary>Đổi loại vé (Adult, U22, Children, Couple, Couple U22) cho ghế đang giữ.</summary>
    public Task<IActionResult> OnPostTicketTypeAsync(
        int showtimeId,
        [FromForm] int seatId,
        [FromForm] string? code)
    {
        return LoadAsync(showtimeId, ticketType: (seatId, code ?? ""));
    }

    public Task<IActionResult> OnPostReleaseAsync(
        int showtimeId,
        [FromForm] List<int> seatIds)
    {
        return LoadAsync(
            showtimeId,
            seatIds,
            release: true
        );
    }

    public string SeatLabel(SeatDto seat)
    {
        var state = seat.Status switch
        {
            SeatStatus.HeldByMe => "Bạn đang giữ",
            SeatStatus.Held => "Đang giữ ghế (khách khác)",
            SeatStatus.Sold => "Đã đặt",
            SeatStatus.Blocked => "Không khả dụng",
            _ => "Trống"
        };

        var couple = seat.CoupleGroup is null
            ? ""
            : " · Ghế đôi";

        return $"{seat.Row}{seat.Number} · {state}{couple}";
    }

    private async Task<IActionResult> LoadAsync(
        int showtimeId,
        List<int>? seatIds = null,
        bool release = false,
        bool stateOnly = false,
        (int SeatId, string Code)? ticketType = null)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest();
        }

        var show = await (
            from s in db.Showtimes

            join cinema in db.Cinemas
                on s.CinemaId equals cinema.Id

            where s.Id == showtimeId
                  && !cinema.IsDemo

            select new
            {
                s.CinemaId,
                s.MovieId,
                s.StartAt
            }
        ).SingleOrDefaultAsync(
            HttpContext.RequestAborted
        );

        if (show is null)
        {
            return NotFound();
        }

        MovieId = show.MovieId;
        CinemaId = show.CinemaId;

        var session = await HttpContext.AuthenticateAsync(
            CustomerPortalModel.Scheme
        );

        if (!Guid.TryParse(
                session.Principal?.FindFirstValue(
                    CustomerPortalModel.CartClaim
                ),
                out var cartId
            )
            || session.Properties?.ExpiresUtc
                is not { } sessionExpiry)
        {
            return RedirectToPage(
                "/CustomerPortal",
                new
                {
                    movieId = MovieId,

                    date = (
                        show.StartAt + SeedData.VnOffset
                    ).ToString("yyyy-MM-dd")
                }
            );
        }

        stateOnly |=
            Request.Headers.Accept.ToString()
            == "application/json";

        string? message = null;

        CartId = cartId;

        // =========================
        // ĐỔI LOẠI VÉ CHO GHẾ ĐANG GIỮ
        // =========================

        if (ticketType is { } change)
        {
            if (await holds.SetOnlineTicketTypeAsync(show.CinemaId, showtimeId, cartId, change.SeatId, change.Code))
            {
                message = "Đã đổi loại vé.";
            }
            else
            {
                Notice = "Không đổi được loại vé: ghế không còn được giữ cho bạn hoặc loại vé không áp dụng cho ghế/phim này.";

                Response.StatusCode =
                    StatusCodes.Status409Conflict;
            }

            if (!stateOnly && message is not null)
            {
                Confirmation = message;

                return RedirectToPage(
                    new { showtimeId }
                );
            }
        }

        // =========================
        // GIỮ GHẾ / BỎ GIỮ GHẾ
        // =========================

        if (seatIds is not null)
        {
            var request = new HoldRequest(
                showtimeId,
                cartId,
                seatIds
            );

            if (seatIds.Count == 0)
            {
                Notice = "Vui lòng chọn ít nhất một ghế.";

                Response.StatusCode =
                    StatusCodes.Status400BadRequest;
            }
            else if (release)
            {
                var released = await holds.ReleaseAsync(
                    show.CinemaId,
                    request,
                    online: true
                );

                message = released > 0
                    ? "Đã bỏ giữ ghế đã chọn."
                    : "Ghế đã được trả.";
            }
            else
            {
                var result = await holds.HoldOnlineAsync(
                    show.CinemaId,
                    request,
                    sessionExpiry.UtcDateTime
                );

                if (result.Success)
                {
                    message = result.Message;
                }
                else
                {
                    Notice = result.Message;

                    Response.StatusCode =
                        StatusCodes.Status409Conflict;
                }
            }

            if (!stateOnly && message is not null)
            {
                Confirmation = message;

                return RedirectToPage(
                    new { showtimeId }
                );
            }
        }

        // =========================
        // LẤY SƠ ĐỒ GHẾ
        // =========================

        var map = await holds.GetSeatMapAsync(
            show.CinemaId,
            showtimeId,
            cartId,
            online: true
        );

        if (map is null)
        {
            return NotFound();
        }

        Map = map;

        CanHold = show.StartAt > DateTime.UtcNow;

        // Tính giá vé từ bảng giá hệ thống
        await LoadBillAsync(
            show.CinemaId,
            showtimeId
        );

        // =========================
        // CẬP NHẬT GIAO DIỆN QUA JSON
        // =========================

        if (stateOnly)
        {
            return new JsonResult(new
            {
                canHold = CanHold,

                expires = map.MyHoldExpiresAtUtc
                    ?.Add(SeedData.VnOffset)
                    .ToString("HH:mm:ss"),

                message = Notice ?? message,

                bill = Bill.Select(line => new
                {
                    seats = line.Seats,
                    name = line.Name,
                    price = line.Price,
                    seatId = line.SeatId,
                    code = line.Code,
                    choices = line.Choices?.Select(c => new
                    {
                        code = c.Code,
                        name = c.Name,
                        price = c.Price
                    })
                }),

                ticketNote = TicketNote,

                ticketTotal = TicketTotal,

                billError = BillError,

                canCheckout = CanCheckout,

                seats = map.Seats.Select(s => new
                {
                    s.Id,

                    status = s.Status.ToString(),

                    label = SeatLabel(s)
                })
            });
        }

        // =========================
        // LẤY DANH SÁCH COMBO
        // =========================

        Combos = (
            await products.GetForCinemaAsync(
                show.CinemaId
            )
        )
        .Where(p => p.IsCombo)
        .ToList();

        return Page();
    }

    // =========================
    // TÍNH TIỀN VÉ
    // =========================

    private async Task LoadBillAsync(
        int cinemaId,
        int showtimeId)
    {
        Bill.Clear();

        BillError = null;

        if (!CanHold
            || Map.MyHoldExpiresAtUtc is not { } expires
            || expires <= DateTime.UtcNow)
        {
            return;
        }

        var seats = Map.Seats
            .Where(s => s.Status == SeatStatus.HeldByMe)
            .ToList();

        if (seats.Count == 0)
        {
            return;
        }

        var priceList = await pricing.GetPriceListAsync(
            cinemaId,
            showtimeId
        );

        // Loại vé khách đã chọn cho từng ghế (lưu trên SeatHold) và nhãn tuổi của phim (vé trẻ em)
        var chosen = await OnlineTicketTypes.HeldTypesAsync(db, CartId, showtimeId);
        var ageRating = await OnlineTicketTypes.AgeRatingAsync(db, showtimeId);

        // Ghế thường tính từng ghế, ghế đôi tính theo cặp.
        var groups = seats.GroupBy(s => (
            IsCouple: s.CoupleGroup.HasValue,
            Key: s.CoupleGroup ?? s.Id
        ));

        foreach (var group in groups)
        {
            var first = group.OrderBy(s => s.Number).First();
            var resolved = priceList is null
                ? null
                : OnlineTicketTypes.Resolve(priceList, group.Key.IsCouple, first.SeatType, ageRating,
                    chosen.GetValueOrDefault(first.Id));

            if (resolved is not { } ticket
                || (group.Key.IsCouple && group.Count() != 2))
            {
                Bill.Clear();

                BillError =
                    "Chưa có giá hoặc nhóm ghế hợp lệ "
                    + "cho suất chiếu này. "
                    + "Vui lòng chọn lại.";

                return;
            }

            var seatNames = string.Join(
                "–",
                group.OrderBy(s => s.Number).Select(s => $"{s.Row}{s.Number}")
            );

            Bill.Add(new BillLine(
                seatNames,
                ticket.Type.Name,
                ticket.Price,
                first.Id,
                ticket.Type.Code,
                OnlineTicketTypes.Choices(priceList!, group.Key.IsCouple, first.SeatType, ageRating)
            ));
        }

        TicketNote = OnlineTicketTypes.Note(Bill.Select(b => b.Code), priceList!);
    }
}