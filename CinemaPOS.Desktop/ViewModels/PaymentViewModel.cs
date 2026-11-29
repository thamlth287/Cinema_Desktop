using System.Globalization;
using System.Net.Http;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Desktop.ViewModels;

// Hộp thoại thanh toán (mục 3.6 spec): Cash / QR (mô phỏng) / Credit (mô phỏng)
public partial class PaymentViewModel : ObservableObject
{
    private readonly ApiClient _api;
    private readonly CheckoutRequest _template;   // giỏ hàng, chưa có phần thanh toán

    // Tạo 1 lần khi mở hộp thoại; bấm Xác nhận lại nhiều lần vẫn dùng cùng key → không thu 2 lần
    public Guid IdempotencyKey { get; } = Guid.NewGuid();

    public decimal Amount { get; }
    public CheckoutResultDto? Result { get; private set; }
    public event Action<bool>? RequestClose;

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

    public string ChangeText => CashReceived >= Amount
        ? $"Tiền thừa trả khách: {CashReceived - Amount:N0} đ"
        : CashReceived > 0 ? $"Còn thiếu: {Amount - CashReceived:N0} đ" : "";

    public List<decimal> QuickCashOptions { get; }

    // ----- QR / Credit (mô phỏng) -----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private string? providerReference;

    [ObservableProperty] private string simulationStatus = "";
    public string DemoQrText => $"DEMO-PAY|{IdempotencyKey.ToString()[..8].ToUpper()}|{Amount:0}";

    // ----- Trạng thái -----
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool isProcessing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? errorMessage;
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool CanConfirm => !IsProcessing && (IsCash ? CashReceived >= Amount : ProviderReference is not null);

    public PaymentViewModel(ApiClient api, CheckoutRequest template, decimal amount)
    {
        _api = api;
        _template = template;
        Amount = amount;
        // Nút tiền nhanh: đúng số tiền + làm tròn lên các mệnh giá
        QuickCashOptions = new[] { amount, RoundUp(amount, 10000), RoundUp(amount, 50000), RoundUp(amount, 100000), RoundUp(amount, 500000) }
            .Distinct().ToList();
    }

    private static decimal RoundUp(decimal v, decimal step) => Math.Ceiling(v / step) * step;

    [RelayCommand]
    private void SelectMethod(string m)
    {
        Method = m;
        ProviderReference = null;
        SimulationStatus = "";
        ErrorMessage = null;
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
        var payment = IsCash
            ? new PaymentInput(PaymentMethods.Cash, Amount, CashReceived, null)
            : new PaymentInput(Method, Amount, null, ProviderReference);
        var req = _template with { IdempotencyKey = IdempotencyKey, Payments = [payment] };

        try
        {
            Result = await _api.CheckoutAsync(req);
            RequestClose?.Invoke(true);
        }
        catch (ApiException ex)
        {
            ErrorMessage = ex.Message;   // lỗi nghiệp vụ: ghế hết hạn giữ, hết hàng...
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
