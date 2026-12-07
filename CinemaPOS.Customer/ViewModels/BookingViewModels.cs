using System.Collections.ObjectModel;
using System.Net;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Customer.ViewModels;

public sealed record SeatItem(SeatDto Seat)
{
    public string Label => $"{Seat.Row}{Seat.Number}";
    public bool IsCouple => Seat.CoupleGroup.HasValue;
    public bool IsVisible => Seat.Status != SeatStatus.Blocked;
    public bool CanClick => Seat.Status is SeatStatus.Available or SeatStatus.HeldByMe;
    public string Tooltip => Seat.Status switch
    {
        SeatStatus.HeldByMe => $"{Label} · bạn đang giữ (bấm để bỏ)",
        SeatStatus.Held => $"{Label} · khách khác đang giữ",
        SeatStatus.Sold => $"{Label} · đã bán",
        _ => $"{Label} · trống{(IsCouple ? " · ghế đôi" : "")}{(Seat.SeatType.Equals("VIP", StringComparison.OrdinalIgnoreCase) ? " · VIP" : "")}",
    };
}

public sealed record SeatRow(string Row, List<SeatItem> Seats);

/// <summary>Một dòng vé trong hóa đơn tạm: đổi loại vé (Adult, U22, Children / Couple, Couple U22) ngay tại đây.</summary>
public sealed partial class BillItem : ObservableObject
{
    private readonly Func<BillItem, AppTicketChoiceDto, Task> change;
    private bool ready;

    public BillItem(AppBillLineDto line, Func<BillItem, AppTicketChoiceDto, Task> change)
    {
        Line = line;
        this.change = change;
        Choices = line.Choices ?? [];
        selected = Choices.FirstOrDefault(c => c.Code == line.Code);
        ready = true;
    }

    public AppBillLineDto Line { get; }
    public List<AppTicketChoiceDto> Choices { get; }
    public bool CanChange => Choices.Count > 1 && Line.SeatId > 0;
    [ObservableProperty] private AppTicketChoiceDto? selected;

    partial void OnSelectedChanged(AppTicketChoiceDto? value)
    {
        if (ready && value is not null && value.Code != Line.Code) _ = change(this, value);
    }
}

/// <summary>
/// Sơ đồ ghế: bấm ghế trống để giữ, bấm ghế đang giữ để bỏ. Giữ ghế, ghế đôi, hết hạn và tiền vé đều do Backend xử lý
/// (cùng SeatHoldService với quầy POS nên không bán trùng ghế).
/// </summary>
public sealed partial class SeatsViewModel : PageViewModel
{
    private readonly int showtimeId;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };

    public SeatsViewModel(MainViewModel main, int showtimeId) : base(main)
    {
        this.showtimeId = showtimeId;
        timer.Tick += (_, _) => Tick();
    }

    public ObservableCollection<SeatRow> Rows { get; } = [];
    public ObservableCollection<BillItem> Bill { get; } = [];
    [ObservableProperty] private AppSeatMapDto? map;
    [ObservableProperty] private string? ticketNote;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool messageIsError;
    [ObservableProperty] private string? countdown;
    [ObservableProperty] private bool canCheckout;
    [ObservableProperty] private decimal total;
    [ObservableProperty] private bool busy;

    public override async Task LoadAsync() => Apply(await Api.SeatsAsync(showtimeId));

    private void Apply(AppSeatMapDto value)
    {
        Map = value;
        Rows.Clear();
        foreach (var row in value.Seats.GroupBy(s => s.Row).OrderBy(g => g.Key))
            Rows.Add(new SeatRow(row.Key, row.OrderBy(s => s.Number).Select(s => new SeatItem(s)).ToList()));
        Bill.Clear();
        foreach (var line in value.Bill) Bill.Add(new BillItem(line, ChangeTypeAsync));
        TicketNote = string.IsNullOrEmpty(value.TicketNote) ? null : value.TicketNote;
        Total = value.TicketTotal;
        CanCheckout = value.CanCheckout;
        Message = value.BillError ?? value.Message;
        MessageIsError = value.Failed || value.BillError is not null;
        if (!value.CanHold) { Message = "Suất này đã ngừng bán vé online."; MessageIsError = true; }
        Tick();
        timer.Start();
    }

    private void Tick()
    {
        if (Map?.HoldExpiresUtc is not { } expires || !Map.Seats.Any(s => s.Status == SeatStatus.HeldByMe)) { Countdown = null; return; }
        var left = expires - DateTime.UtcNow;
        if (left <= TimeSpan.Zero)
        {
            Countdown = null;
            timer.Stop();
            Message = "Đã hết thời gian giữ ghế. Vui lòng chọn lại.";
            MessageIsError = true;
            _ = Main.RunAsync(LoadAsync);
            return;
        }
        Countdown = $"Giữ ghế còn {(int)left.TotalMinutes:00}:{left.Seconds:00}";
    }

    [RelayCommand]
    private async Task ToggleAsync(SeatItem item)
    {
        if (Busy || !item.CanClick || Map is not { CanHold: true }) return;
        Busy = true;
        try
        {
            var ids = new List<int> { item.Seat.Id };
            var result = item.Seat.Status == SeatStatus.HeldByMe ? await Api.ReleaseAsync(showtimeId, ids) : await Api.HoldAsync(showtimeId, ids);
            if (result.Value is { } value) Apply(value);
            else { Message = result.Message ?? "Chưa thực hiện được. Vui lòng thử lại."; MessageIsError = true; }
        }
        catch (Exception ex) when (ex is Services.CustomerApiException or System.Net.Http.HttpRequestException) { Main.ShowError(MainViewModel.Describe(ex)); }
        finally { Busy = false; }
    }

    private async Task ChangeTypeAsync(BillItem item, AppTicketChoiceDto choice)
    {
        if (Busy) return;
        Busy = true;
        try
        {
            var result = await Api.TicketTypeAsync(showtimeId, item.Line.SeatId, choice.Code);
            if (result.Value is { } value) Apply(value);
            else { Message = result.Message ?? "Chưa đổi được loại vé."; MessageIsError = true; }
        }
        catch (Exception ex) when (ex is Services.CustomerApiException or System.Net.Http.HttpRequestException) { Main.ShowError(MainViewModel.Describe(ex)); }
        finally { Busy = false; }
    }

    [RelayCommand] private Task ContinueAsync() => Main.OpenCheckoutAsync(showtimeId);
    [RelayCommand] private Task AskAsync() => Main.AskAssistantAsync($"Tìm giúp mình 2 ghế đẹp nhất ở giữa suất #{showtimeId}");
    public override void Leave() => timer.Stop();
}

public sealed partial class ComboItem(ProductDto product, int quantity) : ObservableObject
{
    // Ảnh minh họa giống Cổng khách web (Solo: 1 bắp 1 nước, Couple: 1 bắp 2 nước, Gia đình: 2 bắp 3 nước)
    public const string PopcornPhoto = "https://raw.githubusercontent.com/bnigar660-dev/popcorn/main/public/assets/img/product/caramel.webp";
    public const string DrinkPhoto = "https://raw.githubusercontent.com/aaxxeellii/lumen-cinema/main/static/img/snacks/soda.jpg";

    public ProductDto Product { get; } = product;
    [ObservableProperty] private int quantity = quantity;

    private string Kind => Product.Code.ToUpperInvariant() switch { "COMBO-COUPLE" => "couple", "COMBO-FAMILY" => "family", _ => "solo" };
    public IReadOnlyList<string> Photos => Kind switch
    {
        "family" => [PopcornPhoto, PopcornPhoto, DrinkPhoto, DrinkPhoto, DrinkPhoto],
        "couple" => [PopcornPhoto, DrinkPhoto, DrinkPhoto],
        _ => [PopcornPhoto, DrinkPhoto],
    };
    public bool SoldOut => Product.Available <= 0;
}

/// <summary>
/// Thanh toán (mô phỏng): vé đang giữ + combo + mã giảm giá → báo giá có chữ ký của Backend → khách bấm xác nhận.
/// Backend kiểm tra lại ghế, giá và tồn kho khi xác nhận; app không tự tính tiền.
/// </summary>
public sealed partial class CheckoutViewModel : PageViewModel
{
    private readonly int showtimeId;
    private Guid? draft;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime? holdExpires;

    public CheckoutViewModel(MainViewModel main, int showtimeId, Guid? draft) : base(main)
    {
        this.showtimeId = showtimeId;
        this.draft = draft;
        timer.Tick += (_, _) => Tick();
    }

    public ObservableCollection<AppBillLineDto> Tickets { get; } = [];
    public ObservableCollection<ComboItem> Combos { get; } = [];
    [ObservableProperty] private string benefitCode = "";
    [ObservableProperty] private bool payByQr = true;
    [ObservableProperty] private decimal discount;
    [ObservableProperty] private decimal total;
    [ObservableProperty] private string? error;
    [ObservableProperty] private string? countdown;
    [ObservableProperty] private bool canConfirm;
    [ObservableProperty] private string? ticketNote;
    private string? quoteToken;
    private bool applying;

    public override async Task LoadAsync()
    {
        if (draft is Guid key)
        {
            draft = null;
            var (quote, receipt, problem) = await Api.QuoteDraftAsync(showtimeId, key);
            if (receipt is not null) { await Main.OpenReceiptAsync(receipt); return; }
            if (quote is not null) { Apply(quote); return; }
            Error = problem;
        }
        await RequoteAsync();
    }

    private async Task RequoteAsync()
    {
        var quantities = Combos.Where(c => c.Quantity > 0).ToDictionary(c => c.Product.Id, c => c.Quantity);
        var result = await Api.QuoteAsync(new AppQuoteRequest(showtimeId, quantities, string.IsNullOrWhiteSpace(BenefitCode) ? null : BenefitCode.Trim(),
            PayByQr ? PaymentMethods.QR : PaymentMethods.Credit, null));
        if (result.Value is { } quote) Apply(quote);
        else { Error = result.Message ?? "Chưa lấy được báo giá."; CanConfirm = false; }
    }

    private void Apply(AppQuoteDto quote)
    {
        Tickets.Clear();
        foreach (var t in quote.Tickets) Tickets.Add(t);
        var chosen = quote.Combos.ToDictionary(c => c.ProductId, c => c.Quantity);
        Combos.Clear();
        foreach (var p in quote.AvailableCombos) Combos.Add(new ComboItem(p, chosen.GetValueOrDefault(p.Id)));
        Discount = quote.Discount;
        Total = quote.Total;
        TicketNote = string.IsNullOrEmpty(quote.TicketNote) ? null : quote.TicketNote;
        Error = quote.Error ?? (quote.Tickets.Count == 0 ? "Bạn chưa giữ ghế nào cho suất này (hoặc ghế đã hết thời gian giữ)." : null);
        quoteToken = quote.QuoteToken;
        CanConfirm = quoteToken is not null && quote.Tickets.Count > 0;
        applying = true;
        if (quote.BenefitCode is { } code) BenefitCode = code;
        PayByQr = quote.Method != PaymentMethods.Credit;
        applying = false;
        holdExpires = quote.HoldExpiresUtc;
        Tick();
        timer.Start();
    }

    private void Tick()
    {
        if (holdExpires is not { } expires) { Countdown = null; return; }
        var left = expires - DateTime.UtcNow;
        if (left <= TimeSpan.Zero) { Countdown = "Đã hết thời gian giữ ghế"; CanConfirm = false; timer.Stop(); return; }
        Countdown = $"Giữ ghế còn {(int)left.TotalMinutes:00}:{left.Seconds:00}";
    }

    [RelayCommand] private Task IncreaseAsync(ComboItem item) => Main.RunAsync(async () => { item.Quantity = Math.Min(item.Quantity + 1, Math.Min(item.Product.Available, 20)); await RequoteAsync(); });
    [RelayCommand] private Task DecreaseAsync(ComboItem item) => Main.RunAsync(async () => { item.Quantity = Math.Max(item.Quantity - 1, 0); await RequoteAsync(); });
    [RelayCommand] private Task ApplyCodeAsync() => Main.RunAsync(RequoteAsync);
    partial void OnPayByQrChanged(bool value) { if (!applying && quoteToken is not null) _ = Main.RunAsync(RequoteAsync); }

    [RelayCommand]
    private Task ConfirmAsync() => Main.RunAsync(async () =>
    {
        if (quoteToken is null) return;
        CanConfirm = false;
        var result = await Api.ConfirmAsync(showtimeId, quoteToken);
        if (result.Ok && result.Value is { } receipt) { timer.Stop(); await Main.OpenReceiptAsync(receipt); return; }
        Error = result.Message ?? "Không hoàn tất được thanh toán.";
        if (result.Status == HttpStatusCode.Conflict) await RequoteAsync();
    });

    [RelayCommand] private Task SeatsAsync() => Main.OpenSeatsAsync(showtimeId);
    public override void Leave() => timer.Stop();
}

/// <summary>Biên nhận: mã nhận vé + QR để quét tại quầy POS (Ticket / Scan Online Ticket), vé và hóa đơn.</summary>
public sealed class ReceiptViewModel(MainViewModel main, AppReceiptDto receipt) : PageViewModel(main)
{
    public AppReceiptDto Receipt { get; } = receipt;
    public BitmapImage? QrImage { get; } = receipt.IsRefunded || string.IsNullOrWhiteSpace(receipt.BookingCode)
        ? null : Qr.Create(receipt.BookingCode);
    public List<IssuedTicketDto> Tickets => Receipt.Receipt?.Tickets ?? [];
    public List<ReceiptLineDto> Lines => Receipt.Receipt?.Lines ?? [];
    public IEnumerable<PaymentLineDto> Payments => (Receipt.Receipt?.Payments ?? []).Select(p => p with
    {
        Method = p.Method switch
        {
            PaymentMethods.Cash => "Tiền mặt",
            PaymentMethods.Credit => "Thẻ tín dụng",
            PaymentMethods.GiftCard => "Thẻ quà tặng",
            PaymentMethods.PaymentCode => "Mã thanh toán",
            _ => p.Method,
        },
    });

    public string Title => Receipt.OrderStatus is null && !Receipt.IsRefunded ? "Đặt vé thành công" : "Chi tiết giao dịch";
    public string Status => Receipt.IsRefunded ? StatusLabel("Refunded")
        : Receipt.Receipt?.IsDemoPayment == true ? $"{StatusLabel(Receipt.OrderStatus ?? "Paid")} · Thanh toán mô phỏng"
        : StatusLabel(Receipt.OrderStatus ?? "Paid");

    internal static string StatusLabel(string status) => status switch
    {
        "Paid" => "Đã thanh toán",
        "Refunded" => "Đã hoàn tiền",
        "PartiallyRefunded" => "Đã hoàn một phần",
        _ => status,
    };
}
