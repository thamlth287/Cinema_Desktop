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
        SeatStatus.Blocked => $"{Label} · ghế khóa",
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
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ContinueCommand))] private bool canCheckout;
    [ObservableProperty] private decimal total;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ContinueCommand))] private bool busy;

    private int revision;
    private bool reloadPending;

    public override async Task LoadAsync()
    {
        if (Busy) { reloadPending = true; return; }
        var request = ++revision;
        CanCheckout = false;
        var map = await Api.SeatsAsync(showtimeId);
        if (request == revision) Apply(map);
    }

    private void Apply(AppSeatMapDto value)
    {
        Map = value;
        OnPropertyChanged(nameof(SelectedLabels));
        Rows.Clear();
        foreach (var row in value.Seats.GroupBy(s => s.Row).OrderBy(g => g.Key))
            Rows.Add(new SeatRow(row.Key, row.OrderBy(s => s.Number).Select(s => new SeatItem(s)).ToList()));
        Bill.Clear();
        foreach (var line in value.Bill) Bill.Add(new BillItem(line, ChangeTypeAsync));
        TicketNote = string.IsNullOrEmpty(value.TicketNote) ? null : value.TicketNote;
        Total = value.TicketTotal;
        CanCheckout = value.CanHold && value.CanCheckout && value.HoldExpiresUtc > Api.UtcNow;
        Message = value.BillError ?? value.Message;
        MessageIsError = value.Failed || value.BillError is not null;
        if (!value.CanHold) { Message = "Suất này đã ngừng bán vé online."; MessageIsError = true; }
        timer.Start();
        Tick(reload: false);
    }

    private void Tick(bool reload = true)
    {
        if (Map?.HoldExpiresUtc is not { } expires || !Map.Seats.Any(s => s.Status == SeatStatus.HeldByMe)) { Countdown = null; return; }
        var left = expires - Api.UtcNow;
        if (left <= TimeSpan.Zero)
        {
            Countdown = null;
            CanCheckout = false;
            timer.Stop();
            Message = "Đã hết thời gian giữ ghế. Vui lòng chọn lại.";
            MessageIsError = true;
            if (reload && !Busy) _ = Main.RunAsync(LoadAsync);
            return;
        }
        Countdown = $"Giữ ghế còn {(int)left.TotalMinutes:00}:{left.Seconds:00}";
    }

    [RelayCommand]
    private Task ToggleAsync(SeatItem item)
    {
        if (!item.CanClick || Map is not { CanHold: true }) return Task.CompletedTask;
        return UpdateSeatsAsync(() => item.Seat.Status == SeatStatus.HeldByMe
            ? Api.ReleaseAsync(showtimeId, [item.Seat.Id]) : Api.HoldAsync(showtimeId, [item.Seat.Id]));
    }

    private Task ChangeTypeAsync(BillItem item, AppTicketChoiceDto choice) =>
        UpdateSeatsAsync(() => Api.TicketTypeAsync(showtimeId, item.Line.SeatId, choice.Code));

    private async Task UpdateSeatsAsync(Func<Task<Services.ApiResult<AppSeatMapDto>>> update)
    {
        if (Busy) return;
        Busy = true;
        CanCheckout = false;
        var request = ++revision;
        try
        {
            var result = await update();
            if (request != revision) return;
            if (result.Value is { Seats: not null, Bill: not null } value && value.ShowtimeId == showtimeId) Apply(value);
            else { Message = result.Message ?? "Chưa cập nhật được ghế. Vui lòng tải lại sơ đồ."; MessageIsError = true; }
        }
        catch (Exception ex) when (ex is Services.CustomerApiException or System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            if (request == revision) { Message = MainViewModel.Describe(ex); MessageIsError = true; Main.ShowError(Message); }
        }
        finally
        {
            Busy = false;
            if (reloadPending && Main.Current == this)
            {
                reloadPending = false;
                await Main.RunAsync(LoadAsync);
            }
        }
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(EstimatedTotal))]
    private ProductDto? quickCombo;
    public decimal EstimatedTotal => Total + (QuickCombo?.Price ?? 0);
    public string SelectedLabels => string.Join(", ", Map?.Seats.Where(s => s.Status == SeatStatus.HeldByMe)
        .Select(s => $"{s.Row}{s.Number}") ?? []);
    partial void OnTotalChanged(decimal value) => OnPropertyChanged(nameof(EstimatedTotal));

    private bool CanContinue() => !Busy && CanCheckout && Map?.HoldExpiresUtc > Api.UtcNow;

    [RelayCommand(CanExecute = nameof(CanContinue))]
    private Task ContinueAsync() => CanContinue() ? Main.OpenCheckoutAsync(showtimeId, combo: QuickCombo) : Task.CompletedTask;

    [RelayCommand] private Task RefreshSeatsAsync() => Main.RunAsync(LoadAsync);
    public int[] GroupSizes { get; } = [1, 2, 3, 4, 5, 6];
    [ObservableProperty] private int groupSize = 2;
    [ObservableProperty] private string suggestion = "";
    [ObservableProperty] private string? spacingWarning;
    [ObservableProperty] private int? previewId;

    partial void OnGroupSizeChanged(int value) => SuggestSeats();
    partial void OnMapChanged(AppSeatMapDto? value)
    {
        SuggestSeats();
        var gaps = SeatSpacing.IsolatedBySelection(value?.Seats ?? []).Select(s => $"{s.Row}{s.Number}").ToArray();
        SpacingWarning = gaps.Length == 0 ? null : $"Bạn đang để lẻ ghế {string.Join(", ", gaps)}. Hãy cân nhắc chọn ghế liền kề.";
    }

    private void SuggestSeats()
    {
        var block = Map is { CanHold: true } map ? CinemaPlanner.Suggest(map.Seats, GroupSize) : [];
        PreviewId = block.Length == 0 ? null : block[(block.Length - 1) / 2].Id;
        Suggestion = Map?.CanHold != true ? "Chưa thể chọn ghế." : block.Length == 0
            ? "Không còn dãy ghế trống liền nhau phù hợp."
            : $"Gợi ý {string.Join(", ", block.Select(s => $"{s.Row}{s.Number}"))} · Chưa giữ ghế";
    }

    [RelayCommand] private Task AskAsync() => Main.AskAssistantAsync($"Xem giá và ghế trống suất #{showtimeId}");
    public override void Leave() { revision++; reloadPending = false; timer.Stop(); }
}

public sealed partial class ComboItem(ProductDto product, int quantity) : ObservableObject
{
    // Ảnh minh họa giống Cổng khách web (Solo: 1 bắp 1 nước, Couple: 1 bắp 2 nước, Gia đình: 2 bắp 3 nước)
    public const string PopcornPhoto = "https://raw.githubusercontent.com/bnigar660-dev/popcorn/main/public/assets/img/product/caramel.webp";
    public const string DrinkPhoto = "https://raw.githubusercontent.com/aaxxeellii/lumen-cinema/main/static/img/snacks/soda.jpg";

    public ProductDto Product { get; } = product;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanIncrease)), NotifyPropertyChangedFor(nameof(CanDecrease))]
    private int quantity = quantity;
    public bool CanIncrease => Quantity < Math.Min(Product.Available, 20);
    public bool CanDecrease => Quantity > 0;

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
    private AppReceiptDto? completedReceipt;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime? holdExpires;

    public CheckoutViewModel(MainViewModel main, int showtimeId, Guid? draft, ProductDto? combo = null) : base(main)
    {
        if (combo != null && draft == null) Combos.Add(new ComboItem(combo, 1));
        this.showtimeId = showtimeId;
        this.draft = draft;
        timer.Tick += (_, _) => Tick();
    }

    public ObservableCollection<AppBillLineDto> Tickets { get; } = [];
    public ObservableCollection<ComboItem> Combos { get; } = [];
    [ObservableProperty] private string benefitCode = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanDirectConfirm), nameof(NeedsQrConfirmationHint))] private bool payByQr = true;
    [ObservableProperty] private decimal discount;
    [ObservableProperty] private decimal total;
    [ObservableProperty] private string? error;
    [ObservableProperty] private string? countdown;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanDirectConfirm), nameof(NeedsQrConfirmationHint))] private bool canConfirm;
    [ObservableProperty] private string? ticketNote;
    private string? quoteToken;
    private string? recoveryId;
    private bool applying;
    private int quoteRevision;
    [ObservableProperty] private bool pendingConfirmation;
    [ObservableProperty] private bool needsQuote;
    [ObservableProperty] private BitmapImage? qrPaymentImage;
    [ObservableProperty] private string? qrPaymentUrl;
    [ObservableProperty] private string? qrPaymentStatusText;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanDirectConfirm), nameof(NeedsQrConfirmationHint))] private bool qrPaymentConfirmed;
    public bool HasQrPayment => QrPaymentImage is not null;
    /// <summary>Với phương thức Quét mã QR, khách phải xác nhận thanh toán mô phỏng qua trang QR trước; không cho bấm xác nhận trực tiếp.</summary>
    public bool CanDirectConfirm => CanConfirm && (!PayByQr || QrPaymentConfirmed);
    public bool NeedsQrConfirmationHint => PayByQr && CanConfirm && !QrPaymentConfirmed;
    private CancellationTokenSource? qrPollCts;

    partial void OnQrPaymentImageChanged(BitmapImage? value) => OnPropertyChanged(nameof(HasQrPayment));

    private void ClearQrPayment()
    {
        qrPollCts?.Cancel();
        qrPollCts?.Dispose();
        qrPollCts = null;
        QrPaymentImage = null;
        QrPaymentUrl = null;
        QrPaymentStatusText = null;
        QrPaymentConfirmed = false;
    }

    private int InvalidateQuote()
    {
        ClearQrPayment();
        CanConfirm = false;
        quoteToken = null;
        NeedsQuote = true;
        return ++quoteRevision;
    }

    partial void OnBenefitCodeChanged(string value)
    {
        if (!applying && !PendingConfirmation) InvalidateQuote();
    }

    public ObservableCollection<WalletOption> Wallet { get; } = [];
    [ObservableProperty] private string? walletStatus;
    [ObservableProperty] private decimal giftAmount;

    public override Task LoadAsync() => completedReceipt is null
        ? RequoteAsync() : Main.OpenReceiptAsync(completedReceipt, push: false);

    [RelayCommand]
    private Task UseWalletAsync(WalletOption row)
    {
        if (PendingConfirmation || !Main.IsMember || !Wallet.Contains(row))
            return Task.CompletedTask;
        BenefitCode = row.Code;
        return Main.RunAsync(RequoteAsync);
    }

    [RelayCommand]
    private Task RemoveCodeAsync()
    {
        if (PendingConfirmation) return Task.CompletedTask;
        BenefitCode = "";
        return Main.RunAsync(RequoteAsync);
    }

    private async Task RequoteAsync()
    {
        if (PendingConfirmation || completedReceipt is not null) return;
        var request = InvalidateQuote();
        if (draft is Guid key)
        {
            var (draftQuote, receipt, problem) = await Api.QuoteDraftAsync(showtimeId, key);
            if (request != quoteRevision) return;
            if (receipt is { BookingCode.Length: > 0 })
            {
                draft = null;
                await Main.OpenReceiptAsync(receipt, push: false);
                return;
            }
            if (draftQuote is not { Tickets.Count: > 0, QuoteToken.Length: > 0, Error: null }
                || draftQuote.HoldExpiresUtc is not DateTime expiry || expiry <= Api.UtcNow)
            {
                Error = problem ?? draftQuote?.Error ?? "Chưa lấy được báo giá đơn nháp. Hãy thử lại hoặc chọn lại ghế.";
                return;
            }
            draft = null;
            Apply(draftQuote);
            return;
        }
        var quantities = Combos.Where(c => c.Quantity > 0).ToDictionary(c => c.Product.Id, c => c.Quantity);
        var result = await Api.QuoteAsync(new AppQuoteRequest(showtimeId, quantities, string.IsNullOrWhiteSpace(BenefitCode) ? null : BenefitCode.Trim(),
            PayByQr ? PaymentMethods.QR : PaymentMethods.Credit, null));
        if (request != quoteRevision) return;
        if ((result.Ok || result.Status == HttpStatusCode.Conflict) && result.Value is { Tickets: not null } quote)
            Apply(result.Ok ? quote : quote with { QuoteToken = null });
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
        Wallet.Clear();
        if (Main.IsMember && quote.Wallet != null)
            foreach (var option in quote.Wallet) Wallet.Add(option);
        WalletStatus = !Main.IsMember ? null : Wallet.Count == 0 ? "Bạn chưa có mã khả dụng."
            : "Chọn một mã để tính lại đơn vé và bắp nước.";
        GiftAmount = quote.GiftAmount;
        Total = quote.Total - GiftAmount;
        TicketNote = string.IsNullOrEmpty(quote.TicketNote) ? null : quote.TicketNote;
        Error = quote.Error ?? (quote.Tickets.Count == 0 ? "Bạn chưa giữ ghế nào cho suất này (hoặc ghế đã hết thời gian giữ)." : null);
        quoteToken = quote.QuoteToken;
        recoveryId = quote.RecoveryId;
        CanConfirm = Error is null && !string.IsNullOrWhiteSpace(quoteToken) && quote.HoldExpiresUtc > Api.UtcNow;
        NeedsQuote = !CanConfirm;
        applying = true;
        BenefitCode = quote.BenefitCode ?? "";
        PayByQr = quote.Method != PaymentMethods.Credit;
        applying = false;
        holdExpires = quote.HoldExpiresUtc;
        timer.Start();
        Tick();
    }

    private void Tick()
    {
        if (holdExpires is not { } expires) { Countdown = null; return; }
        var left = expires - Api.UtcNow;
        if (left <= TimeSpan.Zero) { Countdown = "Đã hết thời gian giữ ghế"; CanConfirm = false; timer.Stop(); return; }
        Countdown = $"Giữ ghế còn {(int)left.TotalMinutes:00}:{left.Seconds:00}";
    }

    [RelayCommand] private Task IncreaseAsync(ComboItem item) => ChangeQuantityAsync(item, 1);
    [RelayCommand] private Task DecreaseAsync(ComboItem item) => ChangeQuantityAsync(item, -1);

    private Task ChangeQuantityAsync(ComboItem item, int delta)
    {
        if (PendingConfirmation || !Combos.Contains(item) || !(delta > 0 ? item.CanIncrease : item.CanDecrease))
            return Task.CompletedTask;
        item.Quantity += delta;
        return Main.RunAsync(RequoteAsync);
    }
    [RelayCommand] private Task ApplyCodeAsync() => Main.RunAsync(RequoteAsync);
    partial void OnPayByQrChanged(bool value) { if (!applying && !PendingConfirmation) _ = Main.RunAsync(RequoteAsync); }

    private bool submitting;

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        if (submitting) return;
        submitting = true;
        try { await Main.RunAsync(SubmitAsync); }
        finally { submitting = false; }
    }

    private async Task SubmitAsync()
    {
        if (quoteToken is null || (!PendingConfirmation && (!CanConfirm || holdExpires <= Api.UtcNow))) return;
        // Dùng lại đúng mã báo giá để máy chủ trả về vé đã phát hành nếu lần trước mất phản hồi.
        var session = Main.SessionToken;
        try { Api.MarkPendingPayment(recoveryId); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Error = "Không lưu được mã đối chiếu. Giao dịch chưa được gửi. Vui lòng liên hệ nhân viên.";
            return;
        }
        CanConfirm = false;
        PendingConfirmation = true;
        Error = null;
        const string uncertain = "Chưa xác nhận được kết quả. Kiểm tra lịch sử giao dịch trước khi thử lại cùng đơn.";
        Services.ApiResult<AppReceiptDto> result;
        try { result = await Api.ConfirmAsync(showtimeId, quoteToken); }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException or Services.CustomerApiException)
        {
            Error = uncertain;
            return;
        }
        if (session.IsCancellationRequested) return;
        if (result.Ok && result.Value is { BookingCode.Length: > 0 } receipt)
        {
            timer.Stop();
            quoteToken = null;
            PendingConfirmation = false;
            // Giữ kết quả trên trang thanh toán nếu khách đã chuyển sang trang khác.
            completedReceipt = receipt;
            Api.ClearPendingPayment(recoveryId);
            if (Main.Current == this) await Main.OpenReceiptAsync(receipt, push: false);
            return;
        }
        if (result.Status is HttpStatusCode.Conflict or HttpStatusCode.BadRequest)
        {
            PendingConfirmation = false;
            Api.ClearPendingPayment(recoveryId);
            InvalidateQuote();
            Error = result.Message;
            if (Main.Current != this) return;
            await RequoteAsync();
            Error ??= result.Message;
        }
        else Error = uncertain;
    }

    [RelayCommand]
    private Task CreateQrPaymentAsync() => Main.RunAsync(async () =>
    {
        if (!PayByQr || quoteToken is null || !CanConfirm || holdExpires <= Api.UtcNow) return;
        ClearQrPayment();
        var result = await Api.CreateQrPaymentAsync(showtimeId, quoteToken);
        if (!result.Ok || result.Value is not { } qr)
        {
            Error = result.Message ?? "Chưa tạo được mã QR thanh toán.";
            return;
        }
        Error = null;
        QrPaymentUrl = qr.PayUrl;
        QrPaymentImage = Qr.Create(qr.PayUrl);
        QrPaymentStatusText = "Quét mã QR (hoặc mở trang thanh toán) rồi bấm xác nhận. Màn hình sẽ tự chuyển sang biên nhận.";
        qrPollCts = CancellationTokenSource.CreateLinkedTokenSource(Main.SessionToken);
        _ = PollQrPaymentAsync(qr.Code, qrPollCts.Token);
    });

    [RelayCommand]
    private void OpenQrPaymentPage()
    {
        if (string.IsNullOrWhiteSpace(QrPaymentUrl)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(QrPaymentUrl) { UseShellExecute = true }); }
        catch (Exception) { Main.ShowError("Không mở được trình duyệt. Bạn có thể quét mã QR trực tiếp."); }
    }

    private async Task PollQrPaymentAsync(string code, CancellationToken ct)
    {
        try
        {
            using var periodic = new System.Threading.PeriodicTimer(TimeSpan.FromSeconds(2));
            while (await periodic.WaitForNextTickAsync(ct))
            {
                if (Main.Current != this || completedReceipt is not null) return;
                AppQrPaymentStatusDto status;
                try { status = await Api.QrPaymentStatusAsync(code, ct); }
                catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or Services.CustomerApiException) { continue; }
                if (ct.IsCancellationRequested || Main.Current != this) return;
                if (status.Status == "Completed" && status.Receipt is { BookingCode.Length: > 0 } receipt)
                {
                    timer.Stop();
                    QrPaymentConfirmed = true;
                    ClearQrPayment();
                    quoteToken = null;
                    PendingConfirmation = false;
                    completedReceipt = receipt;
                    Api.ClearPendingPayment(recoveryId);
                    await Main.OpenReceiptAsync(receipt, push: false);
                    BringAppToFront();
                    return;
                }
                if (status.Status is "Expired" or "Failed")
                {
                    ClearQrPayment();
                    Error = status.Error ?? "Phiên thanh toán QR đã hết hạn.";
                    return;
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private static void BringAppToFront()
    {
        if (System.Windows.Application.Current?.MainWindow is not { } win) return;
        win.Dispatcher.BeginInvoke(() =>
        {
            if (win.WindowState == System.Windows.WindowState.Minimized)
                win.WindowState = System.Windows.WindowState.Normal;
            bool wasTopmost = win.Topmost;
            win.Topmost = true;
            win.Activate();
            win.Focus();
            win.Topmost = wasTopmost;
        });
    }

    [RelayCommand] private Task AskCombosAsync() => Main.AskAssistantAsync($"Gợi ý combo bắp nước cho suất #{showtimeId}");
    [RelayCommand] private Task SeatsAsync() => Main.OpenSeatsAsync(showtimeId);
    public override void Leave() { ClearQrPayment(); quoteRevision++; timer.Stop(); }
}

/// <summary>Biên nhận: mã nhận vé + QR để quét tại quầy POS (Ticket / Scan Online Ticket), vé và hóa đơn.</summary>
public sealed record GatePass(string Seat, string State, BitmapImage? Image);

public sealed class ReceiptViewModel(MainViewModel main, AppReceiptDto receipt) : PageViewModel(main)
{
    public AppReceiptDto Receipt { get; } = receipt;
    public bool CanUseServices => Main.IsMember && !Receipt.IsRefunded && Receipt.Receipt is { NetAmount: > 0, MemberName: not null };
    public bool CanOfferTransfer => CanUseServices && QrImage != null && Tickets.Count == 1 &&
        Tickets[0].StartAtLocal > Api.UtcNow.AddHours(7).AddMinutes(45) && Lines.Count == 1;
    public BitmapImage? QrImage { get; } = receipt.IsRefunded || string.IsNullOrWhiteSpace(receipt.BookingCode)
        ? null : Qr.Create(receipt.BookingCode);
    public string PickupTitle => Receipt.HasProducts ? "MÃ QUẦY BẮP NƯỚC" : "MÃ NHẬN VÉ";
    public string PickupHint => Receipt.ProductsCollectedLocal is DateTime collected
        ? $"Đã nhận bắp nước lúc {collected:HH:mm dd/MM}"
        : Receipt.HasProducts ? "Đưa mã đơn này tại quầy để nhận bắp nước." : "Xuất trình mã đơn này tại quầy nhận vé.";
    public List<GatePass> GatePasses { get; } = receipt.IsRefunded || receipt.GateTimes == null ? [] :
        (receipt.Receipt?.Tickets ?? []).Where(t => receipt.GateTimes.ContainsKey(t.TicketCode))
            .Select(t => receipt.GateTimes[t.TicketCode] is DateTime time
                ? new GatePass(t.Seats, $"Đã soát lúc {time:HH:mm dd/MM}", null)
                : new GatePass(t.Seats, "Chưa soát vé", Qr.Create(t.TicketCode))).ToList();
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
