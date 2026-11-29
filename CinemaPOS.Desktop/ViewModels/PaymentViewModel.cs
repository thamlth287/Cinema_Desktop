using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.Http;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Desktop.ViewModels;

// Hộp thoại thanh toán (mục 3.6 spec): Gift Card + Cash / QR (mô phỏng) / Credit (mô phỏng)
// POS-16: có thể dùng Gift Card trước, phần còn lại trả bằng hình thức khác
public partial class PaymentViewModel : ObservableObject
{
    private readonly ApiClient _api;
    private readonly CheckoutRequest _template;   // giỏ hàng, chưa có phần thanh toán

    // Tạo 1 lần khi mở hộp thoại; bấm Xác nhận lại nhiều lần vẫn dùng cùng key → không thu 2 lần
    public Guid IdempotencyKey { get; } = Guid.NewGuid();

    public decimal Amount { get; }                 // tổng phải thu (đã trừ ưu đãi)
    public CheckoutResultDto? Result { get; private set; }
    public event Action<bool>? RequestClose;

    // ===== Gift Card =====
    [ObservableProperty] private string giftCardCodeInput = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGiftCard), nameof(GiftCardText), nameof(Remaining), nameof(RemainingText),
        nameof(ChangeText), nameof(CanConfirm), nameof(NeedsOtherMethod))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private decimal giftCardAmount;

    [ObservableProperty] private GiftCardDto? giftCard;
    public bool HasGiftCard => GiftCardAmount > 0;
    public string GiftCardText => GiftCard is null ? ""
        : $"Thẻ {GiftCard.Code}: dùng {GiftCardAmount:N0} đ / số dư {GiftCard.Balance:N0} đ";

    // Phần còn lại phải trả bằng hình thức khác
    public decimal Remaining => Amount - GiftCardAmount;
    public string RemainingText => $"{Remaining:N0} đ";
    public bool NeedsOtherMethod => Remaining > 0;

    [RelayCommand]
    private async Task CheckGiftCardAsync()
    {
        ErrorMessage = null;
        if (GiftCardCodeInput.Trim().Length == 0) { ErrorMessage = "Nhập mã Gift Card."; return; }
        try
        {
            var g = await _api.GetGiftCardAsync(GiftCardCodeInput);
            if (!g.IsUsable) { ErrorMessage = g.Reason; return; }
            GiftCard = g;
            GiftCardAmount = Math.Min(g.Balance, Amount);   // không trừ vượt số dư
            GiftCardCodeInput = "";
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        catch (HttpRequestException) { ErrorMessage = "Mất kết nối API."; }
    }

    [RelayCommand]
    private void RemoveGiftCard()
    {
        GiftCard = null;
        GiftCardAmount = 0;
    }

    partial void OnGiftCardAmountChanged(decimal value) => RebuildQuickCash();

    // ===== Hình thức cho phần còn lại =====
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCash), nameof(IsSimulated), nameof(CanConfirm))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private string method = PaymentMethods.Cash;

    public bool IsCash => Method == PaymentMethods.Cash;
    public bool IsSimulated => PaymentMethods.IsSimulated(Method);

    // ----- Cash -----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CashReceived), nameof(ChangeText), nameof(CanConfirm))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private string cashReceivedText = "";

    public decimal CashReceived =>
        decimal.TryParse(CashReceivedText.Replace(".", "").Replace(",", "").Replace(" ", ""),
            NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0;

    public string ChangeText => CashReceived >= Remaining
        ? $"Tiền thừa trả khách: {CashReceived - Remaining:N0} đ"
        : CashReceived > 0 ? $"Còn thiếu: {Remaining - CashReceived:N0} đ" : "";

    public ObservableCollection<decimal> QuickCashOptions { get; } = new();

    private void RebuildQuickCash()
    {
        QuickCashOptions.Clear();
        if (Remaining <= 0) return;
        foreach (var v in new[] { Remaining, RoundUp(Remaining, 10000), RoundUp(Remaining, 50000),
                                  RoundUp(Remaining, 100000), RoundUp(Remaining, 500000) }.Distinct())
            QuickCashOptions.Add(v);
    }

    private static decimal RoundUp(decimal v, decimal step) => Math.Ceiling(v / step) * step;

    // ----- QR / Credit (mô phỏng) -----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private string? providerReference;

    [ObservableProperty] private string simulationStatus = "";
    public string DemoQrText => $"DEMO-PAY|{IdempotencyKey.ToString()[..8].ToUpper()}|{Remaining:0}";

    // ===== Trạng thái =====
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool isProcessing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? errorMessage;
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool CanConfirm => !IsProcessing && (Remaining <= 0
        || (IsCash ? CashReceived >= Remaining : ProviderReference is not null));

    public PaymentViewModel(ApiClient api, CheckoutRequest template, decimal amount)
    {
        _api = api;
        _template = template;
        Amount = amount;
        RebuildQuickCash();
    }

    [RelayCommand]
    private void SelectMethod(string m)
    {
        Method = m;
        ProviderReference = null;
        SimulationStatus = "";
        ErrorMessage = null;
        OnPropertyChanged(nameof(DemoQrText));
    }

    [RelayCommand]
    private void QuickCash(decimal value) => CashReceivedText = value.ToString("0");

    // Không đánh dấu Paid chỉ vì đã hiện QR: phải có "callback" thành công
    [RelayCommand]
    private void SimulateSuccess()
    {
        ProviderReference = $"DEMO-{Method}-{Random.Shared.Next(100000, 999999)}";
        SimulationStatus = $"Đã nhận xác nhận thành công · mã {ProviderReference}";
    }

    [RelayCommand]
    private void SimulateFailure()
    {
        ProviderReference = null;
        SimulationStatus = "Giao dịch thất bại. Mời khách thử lại hoặc đổi hình thức thanh toán.";
    }

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private async Task ConfirmAsync()
    {
        IsProcessing = true;
        ErrorMessage = null;

        var payments = new List<PaymentInput>();
        if (GiftCardAmount > 0)
            payments.Add(new PaymentInput(PaymentMethods.GiftCard, GiftCardAmount, null, GiftCard!.Code));
        if (Remaining > 0)
            payments.Add(IsCash
                ? new PaymentInput(PaymentMethods.Cash, Remaining, CashReceived, null)
                : new PaymentInput(Method, Remaining, null, ProviderReference));
        var req = _template with { IdempotencyKey = IdempotencyKey, Payments = payments };

        try
        {
            Result = await _api.CheckoutAsync(req);
            RequestClose?.Invoke(true);
        }
        catch (ApiException ex)
        {
            ErrorMessage = ex.Message;   // lỗi nghiệp vụ: ghế hết hạn giữ, hết hàng, thẻ không đủ số dư...
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // POS-18 / BR-13: không biết API đã ghi đơn chưa → tra theo mã giao dịch, không thu mù
            await RecoverAsync();
        }
        finally
        {
            IsProcessing = false;
        }
    }

    private async Task RecoverAsync()
    {
        try
        {
            var found = await _api.FindOrderByKeyAsync(IdempotencyKey);
            if (found is not null)
            {
                Result = found;
                RequestClose?.Invoke(true);
                return;
            }
            ErrorMessage = "Mất kết nối và chưa có đơn nào được ghi nhận. Bấm Xác nhận để thử lại (cùng mã giao dịch, không bị thu 2 lần).";
        }
        catch
        {
            ErrorMessage = "Mất kết nối API. Khi có mạng lại, bấm Xác nhận: hệ thống tự kiểm tra, không thu 2 lần.";
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (!IsProcessing) RequestClose?.Invoke(false);
    }
}
