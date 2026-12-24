using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace CinemaPOS.Api.Pages;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CustomerCheckoutModel(AppDbContext db, SeatHoldService holds, PricingService pricing,
    ProductService products, CheckoutService checkout, IDataProtectionProvider protection, BenefitService benefits) : PageModel
{
    private readonly IDataProtector quoteProtector = protection.CreateProtector("CustomerCheckout.Quote.v1");
    private readonly IDataProtector receiptProtector = protection.CreateProtector("CustomerCheckout.Receipt.v1");

    public int CinemaId { get; private set; }
    public int ShowtimeId { get; private set; }
    public SeatMapDto? Map { get; private set; }
    public List<ProductDto> Combos { get; private set; } = [];
    public List<TicketLine> Tickets { get; } = [];
    public List<ComboLine> SelectedCombos { get; } = [];
    public string? BenefitCode { get; private set; }
    public decimal Discount { get; private set; }
    public string Method { get; private set; } = PaymentMethods.QR;
    public List<WalletOption>? Wallet { get; private set; }
    public decimal GiftAmount { get; private set; }
    public decimal Total => Tickets.Sum(t => t.Price) + SelectedCombos.Sum(c => c.Product.Price * c.Quantity) - Discount;
    public Guid? QuoteKey { get; private set; }
    public string? QuoteToken { get; private set; }
    public bool IsRefunded { get; private set; }
    public string? BookingCode { get; private set; }
    public string? BookingQr { get; private set; }
    public string? PaymentQr { get; private set; }
    public string? PaymentQrUrl { get; private set; }
    public string? PaymentQrCode { get; private set; }
    public CheckoutResultDto? Receipt { get; private set; }
    public string? ErrorMessage { get; private set; }
    /// <summary>Lưu ý khi đơn có vé ưu đãi (U22, trẻ em): xuất trình giấy tờ khi nhận vé.</summary>
    public string TicketNote { get; private set; } = "";

    public async Task<IActionResult> OnGetAsync(int showtimeId, string? receipt, Guid? draft = null)
    {
        if (draft is Guid key && receipt is null)
        {
            var (owner, _) = await GetCustomerAsync();
            var entry = await db.ChatMessages.AsNoTracking().SingleOrDefaultAsync(m => m.CartId == owner
                && m.ShowtimeId == showtimeId && m.DraftKey == key, HttpContext.RequestAborted);
            if (entry?.DraftJson is null) return NotFound();
            var saved = JsonSerializer.Deserialize<ChatDraft>(entry.DraftJson)!;
            return await LoadCartAsync(showtimeId, saved.Quantities, saved, key);
        }
        if (receipt is null) return await LoadCartAsync(showtimeId);
        var (cartId, _) = await GetCustomerAsync();
        var reference = ReadToken<ReceiptReference>(receiptProtector, receipt);
        if (reference is null || reference.CartId != cartId || reference.ShowtimeId != showtimeId)
            return NotFound();

        CinemaId = reference.CinemaId;
        BookingCode = await FindBookingCodeAsync(reference);
        if (BookingCode is null) return NotFound();
        IsRefunded = await db.OnlineBookings.AnyAsync(b => b.BookingCode == BookingCode && b.Order.Status == OrderStatus.Refunded);
        if (IsRefunded) return Page();
        Receipt = await checkout.FindByKeyAsync(reference.CinemaId, reference.Key);
        if (Receipt is null) return NotFound();
        using var data = QRCodeGenerator.GenerateQrCode(BookingCode, QRCodeGenerator.ECCLevel.M);
        using var qr = new PngByteQRCode(data);
        BookingQr = "data:image/png;base64," + Convert.ToBase64String(qr.GetGraphic(6));
        return Page();
    }

    public async Task<IActionResult> OnGetBookingAsync(int showtimeId, int orderId)
    {
        var (cart, member) = await GetCustomerAsync();
        if (cart is null) return NotFound();
        var order = await db.CustomerBookings(cart.Value, member)
            .Where(b => b.OrderId == orderId && b.Order.Tickets.Any(t => t.ShowtimeId == showtimeId))
            .Select(b => new { b.Order.IdempotencyKey, b.Order.CinemaId }).SingleOrDefaultAsync();
        if (order is null) return NotFound();
        var reference = new ReceiptReference(order.IdempotencyKey, cart.Value, order.CinemaId, showtimeId);
        return RedirectToPage(new { showtimeId, receipt = receiptProtector.Protect(JsonSerializer.Serialize(reference)) });
    }

    public Task<IActionResult> OnPostReviewAsync(int showtimeId, [FromForm] Dictionary<int, int> quantities,
        [FromForm] string? benefitCode, [FromForm] string method = PaymentMethods.QR) =>
        LoadCartAsync(showtimeId, quantities, benefitCode: benefitCode, method: method);

    public async Task<IActionResult> OnPostConfirmAsync(int showtimeId, [FromForm] string quoteToken)
    {
        var (cartId, memberId) = await GetCustomerAsync();
        var quote = ReadToken<Quote>(quoteProtector, quoteToken);
        if (quote is null || quote.Reference.CartId != cartId || quote.Reference.ShowtimeId != showtimeId
            || quote.MemberId != memberId)
            return BadRequest();

        var reference = quote.Reference;
        if (await FindBookingCodeAsync(reference) is null)
        {
            if (quote.ExpiresAtUtc <= DateTime.UtcNow)
                return await ConflictCartAsync(showtimeId, "Ghế đã hết thời gian giữ. Vui lòng chọn lại.");

            var payments = new List<PaymentInput>();
            if (quote.GiftAmount > 0)
                payments.Add(new(PaymentMethods.GiftCard, quote.GiftAmount, null, quote.BenefitCode));
            if (quote.Total > quote.GiftAmount)
                payments.Add(new(quote.Method ?? PaymentMethods.QR, quote.Total - quote.GiftAmount, null, "DEMO-" + reference.Key.ToString("N")));
            var request = new CheckoutRequest(reference.Key, reference.CartId, quote.Tickets, quote.Products,
                payments, memberId, quote.GiftAmount > 0 ? null : quote.BenefitCode);
            try
            {
                await checkout.CheckoutOnlineAsync(reference.CinemaId, request, quote.FromChat);
            }
            catch (CheckoutException ex)
            {
                // Một lần xác nhận song song có thể đã hoàn tất khi yêu cầu này kiểm tra ghế.
                if (await FindBookingCodeAsync(reference) is null)
                    return await ConflictCartAsync(showtimeId, ex.Message);
            }
        }

        return RedirectToPage(new { showtimeId,
            receipt = receiptProtector.Protect(JsonSerializer.Serialize(reference)) });
    }

    private async Task<IActionResult> LoadCartAsync(int showtimeId, Dictionary<int, int>? quantities = null,
        ChatDraft? draft = null, Guid? draftKey = null, string? benefitCode = null, string method = PaymentMethods.QR)
    {
        if (!ModelState.IsValid) return BadRequest();
        ShowtimeId = showtimeId;
        var (cartId, memberId) = await GetCustomerAsync();
        if (cartId is null) return RedirectToPage("/CustomerPortal");

        var cinemaId = await (from show in db.Showtimes
            join venue in db.Cinemas on show.CinemaId equals venue.Id
            where show.Id == showtimeId && !venue.IsDemo
            select (int?)venue.Id).SingleOrDefaultAsync(HttpContext.RequestAborted);
        if (cinemaId is not int cinema) return NotFound();
        CinemaId = cinema;
        var reference = new ReceiptReference(draftKey ?? Guid.NewGuid(), cartId.Value, cinema, showtimeId);
        if (draft is not null && await FindBookingCodeAsync(reference) is not null)
            return RedirectToPage(new { showtimeId, receipt = receiptProtector.Protect(JsonSerializer.Serialize(reference)) });
        Map = await holds.GetSeatMapAsync(cinema, showtimeId, cartId, online: true);
        if (Map is null) return NotFound();
        if (Map.MyHoldExpiresAtUtc is not { } expires || expires <= DateTime.UtcNow)
        {
            ErrorMessage ??= "Giỏ chưa có ghế đang giữ cho suất chiếu này.";
            if (draft is not null) Response.StatusCode = StatusCodes.Status409Conflict;
            return Page();
        }

        if (memberId is int owner) Wallet = await MemberWallet.Options(db, owner, DateTime.UtcNow);
        var priceList = await pricing.GetPriceListAsync(cinema, showtimeId);
        var seats = Map.Seats.Where(s => s.Status == SeatStatus.HeldByMe);
        if (draft is not null && (draft.ExpiresAtUtc <= DateTime.UtcNow
            || !seats.Select(s => s.Id).Order().SequenceEqual(draft.SeatIds)))
        {
            ErrorMessage = "Ghế của đơn nháp đã thay đổi hoặc hết hạn. Vui lòng chọn lại.";
            Response.StatusCode = StatusCodes.Status409Conflict;
            return Page();
        }
        // Loại vé khách chọn cho từng ghế ở trang ghế / app / chatbot (lưu trên SeatHold); không chọn thì Adult/Couple
        var chosen = await OnlineTicketTypes.HeldTypesAsync(db, cartId.Value, showtimeId);
        var ageRating = await OnlineTicketTypes.AgeRatingAsync(db, showtimeId);
        foreach (var group in seats.GroupBy(s => (IsCouple: s.CoupleGroup.HasValue, Key: s.CoupleGroup ?? s.Id)))
        {
            var first = group.OrderBy(s => s.Number).First();
            var resolved = priceList is null ? null
                : OnlineTicketTypes.Resolve(priceList, group.Key.IsCouple, first.SeatType, ageRating, chosen.GetValueOrDefault(first.Id));
            if (resolved is not { } ticket || (group.Key.IsCouple && group.Count() != 2))
            {
                Tickets.Clear();
                ErrorMessage = "Chưa có giá hoặc nhóm ghế hợp lệ cho suất chiếu này. Vui lòng chọn lại.";
                return Page();
            }
            Tickets.Add(new(string.Join("–", group.OrderBy(s => s.Number).Select(s => $"{s.Row}{s.Number}")), ticket.Type.Name,
                ticket.Price, new(showtimeId, ticket.Type.Id, group.Select(s => s.Id).ToList()), ticket.Type.Code));
        }
        if (Tickets.Count == 0) return Page();
        TicketNote = OnlineTicketTypes.Note(Tickets.Select(t => t.Code), priceList!);
        Combos = (await products.GetForCinemaAsync(cinema)).Where(p => p.IsCombo).ToList();
        if (quantities is null) return Page();

        foreach (var (productId, quantity) in quantities)
        {
            var combo = Combos.FirstOrDefault(p => p.Id == productId);
            if (combo is null || quantity < 0 || quantity > Math.Min(combo.Available, 20))
            {
                SelectedCombos.Clear();
                ErrorMessage = "Số lượng combo vượt mức có thể bán. Vui lòng chọn lại.";
                Response.StatusCode = StatusCodes.Status409Conflict;
                return Page();
            }
            if (quantity > 0) SelectedCombos.Add(new(combo, quantity));
        }

        if (!PaymentMethods.IsSimulated(method) || benefitCode?.Length > 64) return BadRequest();
        Method = method;
        if (!string.IsNullOrWhiteSpace(benefitCode))
        {
            BenefitCode = benefitCode.Trim();
            try
            {
                if (BenefitCode.StartsWith("GC-", StringComparison.OrdinalIgnoreCase))
                {
                    var card = await db.GiftCards.SingleOrDefaultAsync(g => g.Code == BenefitCode && g.IsActive &&
                        g.Balance > 0 && g.ExpiresAtUtc > DateTime.UtcNow && memberId != null &&
                        db.Activities.Any(a => a.ReferenceId == g.Id && a.Kind == "Gift" && a.RecipientId == memberId && a.State == "Đã kích hoạt"));
                    if (card == null) throw new BenefitException("Thẻ không khả dụng.");
                    GiftAmount = Math.Min(card.Balance, Total);
                    TicketNote += $" Thẻ quà tặng trả {GiftAmount:N0} đ. Còn lại {Total - GiftAmount:N0} đ.";
                }
                else
                {
                    var benefit = await benefits.ValidateAsync(BenefitCode, 0, CheckoutService.BusinessDateOf(DateTime.UtcNow));
                    if (benefit.BenefitType == BenefitTypes.PPCard) throw new BenefitException("Mã này dành cho nhân viên.");
                    var lines = Tickets.Select(t => new PricedLine("Ticket", t.Line.TicketTypeId, null, 1, t.Price))
                        .Concat(SelectedCombos.Select(c => new PricedLine("Product", null, c.Product.Id, c.Quantity, c.Product.Price))).ToList();
                    Discount = benefits.Calculate(benefit, lines).Discount;
                }
            }
            catch (BenefitException ex)
            {
                ErrorMessage = ex.Message;
                return Page();
            }
        }
        QuoteKey = reference.Key;
        var quoteExpires = draft is not null && draft.ExpiresAtUtc < expires ? draft.ExpiresAtUtc : expires;
        QuoteToken = quoteProtector.Protect(JsonSerializer.Serialize(new Quote(reference, memberId,
            quoteExpires,
            Tickets.Select(t => t.Line).ToList(),
            SelectedCombos.Select(c => new CheckoutProductLine(c.Product.Id, c.Quantity)).ToList(), Total, draft is not null, BenefitCode, Method, GiftAmount)));
        if (Method == PaymentMethods.QR && HttpContext?.RequestServices.GetService<QrPaymentSessionStore>() is { } qrStore)
        {
            var cfg = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
            var seatsSummary = string.Join(", ", Tickets.Select(t => t.Seats));
            var qrSession = qrStore.Create(showtimeId, cinema, cartId.Value, memberId, QuoteToken,
                Map.MovieTitle, Map.RoomName, Map.StartAtLocal, seatsSummary, Math.Max(0, Total - GiftAmount), quoteExpires);
            PaymentQrCode = qrSession.Code;
            PaymentQrUrl = QrPaymentSessionStore.BuildPayUrl(Request, cfg, qrSession.Code);
            using var qrData = QRCodeGenerator.GenerateQrCode(PaymentQrUrl, QRCodeGenerator.ECCLevel.M);
            using var qrPng = new PngByteQRCode(qrData);
            PaymentQr = "data:image/png;base64," + Convert.ToBase64String(qrPng.GetGraphic(6));
        }
        return Page();
    }

    private async Task<IActionResult> ConflictCartAsync(int showtimeId, string message)
    {
        ErrorMessage = message;
        Response.StatusCode = StatusCodes.Status409Conflict;
        return await LoadCartAsync(showtimeId);
    }

    private async Task<(Guid? CartId, int? MemberId)> GetCustomerAsync()
    {
        var customer = (await HttpContext.AuthenticateAsync(CustomerPortalModel.Scheme)).Principal;
        Guid? cartId = Guid.TryParse(customer?.FindFirstValue(CustomerPortalModel.CartClaim), out var cart) ? cart : null;
        int? memberId = customer?.HasClaim("customer_type", "member") == true
            && int.TryParse(customer.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
        return (cartId, memberId);
    }

    private Task<string?> FindBookingCodeAsync(ReceiptReference reference) => db.OnlineBookings
        .Where(b => !db.AcceptedTransfers.Any(a => a.ReferenceId == b.OrderId) && b.Order.CinemaId == reference.CinemaId && b.Order.IdempotencyKey == reference.Key)
        .Select(b => (string?)b.BookingCode).SingleOrDefaultAsync(HttpContext.RequestAborted);

    private static T? ReadToken<T>(IDataProtector protector, string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return default;
        try { return JsonSerializer.Deserialize<T>(protector.Unprotect(token)); }
        catch (CryptographicException) { return default; }
        catch (JsonException) { return default; }
    }

    public sealed record TicketLine(string Seats, string Name, decimal Price, CheckoutTicketLine Line, string Code = "");
    public sealed record ComboLine(ProductDto Product, int Quantity);
    internal sealed record QuoteInfo(int CinemaId, decimal Total, decimal GiftAmount, DateTime ExpiresAtUtc, int[] SeatIds);
    private sealed record ReceiptReference(Guid Key, Guid CartId, int CinemaId, int ShowtimeId);
    private sealed record Quote(ReceiptReference Reference, int? MemberId, DateTime ExpiresAtUtc,
        List<CheckoutTicketLine> Tickets, List<CheckoutProductLine> Products, decimal Total, bool FromChat = false, string? BenefitCode = null, string? Method = null, decimal GiftAmount = 0);

    internal QuoteInfo? InspectQuote(int showtimeId, string quoteToken, Guid cartId, int? memberId)
    {
        var quote = ReadToken<Quote>(quoteProtector, quoteToken);
        if (quote is null || quote.Reference.CartId != cartId || quote.Reference.ShowtimeId != showtimeId || quote.MemberId != memberId)
            return null;
        return new(quote.Reference.CinemaId, quote.Total, quote.GiftAmount, quote.ExpiresAtUtc,
            quote.Tickets.SelectMany(t => t.SeatIds).Distinct().ToArray());
    }

    internal async Task<(bool Ok, AppReceiptDto? Receipt, string? Error)> ConfirmQuoteDirectAsync(int showtimeId, string quoteToken, Guid cartId, int? memberId)
    {
        var quote = ReadToken<Quote>(quoteProtector, quoteToken);
        if (quote is null || quote.Reference.CartId != cartId || quote.Reference.ShowtimeId != showtimeId || quote.MemberId != memberId)
            return (false, null, "Báo giá không hợp lệ hoặc không thuộc phiên này.");

        var reference = quote.Reference;
        var bookingCode = await FindBookingCodeAsync(reference);
        if (bookingCode is null)
        {
            if (quote.ExpiresAtUtc <= DateTime.UtcNow)
                return (false, null, "Ghế đã hết thời gian giữ. Vui lòng quay lại chọn ghế.");

            var payments = new List<PaymentInput>();
            if (quote.GiftAmount > 0)
                payments.Add(new(PaymentMethods.GiftCard, quote.GiftAmount, null, quote.BenefitCode));
            if (quote.Total > quote.GiftAmount)
                payments.Add(new(quote.Method ?? PaymentMethods.QR, quote.Total - quote.GiftAmount, null, "DEMO-" + reference.Key.ToString("N")));
            var request = new CheckoutRequest(reference.Key, reference.CartId, quote.Tickets, quote.Products,
                payments, memberId, quote.GiftAmount > 0 ? null : quote.BenefitCode);
            try
            {
                await checkout.CheckoutOnlineAsync(reference.CinemaId, request, quote.FromChat);
            }
            catch (CheckoutException ex)
            {
                bookingCode = await FindBookingCodeAsync(reference);
                if (bookingCode is null) return (false, null, ex.Message);
            }
            bookingCode ??= await FindBookingCodeAsync(reference);
        }
        if (bookingCode is null) return (false, null, "Không tìm thấy mã đặt chỗ sau khi xác nhận.");
        var receipt = await checkout.FindByKeyAsync(reference.CinemaId, reference.Key);
        if (receipt is null) return (false, null, "Không đọc được biên nhận đơn hàng.");
        return (true, new AppReceiptDto(showtimeId, bookingCode, false, receipt), null);
    }
}
