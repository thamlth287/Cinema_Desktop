using System.Globalization;
using System.Net.Http;
using System.Windows;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Desktop.Views;

// Bán Gift Card tại quầy. Mỗi lần mở cửa sổ dùng một IdempotencyKey: bấm lại sau khi mất mạng không phát hành thẻ thứ hai.
public partial class GiftCardSaleWindow : Window
{
    private readonly ApiClient _api;
    private readonly Guid _idempotencyKey = Guid.NewGuid();
    private string? _providerReference;

    public GiftCardSaleWindow(ApiClient api)
    {
        InitializeComponent();
        _api = api;
    }

    private void Method_Changed(object sender, RoutedEventArgs e)
    {
        _providerReference = null;
        if (CashPanel is not null) CashPanel.Visibility = Cash.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private static decimal? Parse(string text) =>
        decimal.TryParse(text.Replace(".", "").Replace(",", "").Replace(" ", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;

    private async void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (Parse(Amount.Text) is not { } amount) { Result.Text = "Nhập mệnh giá hợp lệ."; return; }
        var method = Cash.IsChecked == true ? PaymentMethods.Cash : Qr.IsChecked == true ? PaymentMethods.QR : PaymentMethods.Credit;
        var cash = method == PaymentMethods.Cash ? Parse(CashReceived.Text) : null;
        if (method == PaymentMethods.Cash && cash is null) { Result.Text = "Nhập số tiền khách đưa."; return; }
        // QR/thẻ: giống màn thanh toán vé, chỉ phát hành thẻ khi đã nhận "callback thành công" (mô phỏng)
        _providerReference ??= method == PaymentMethods.Cash ? null
            : MessageBox.Show(this, $"Khách đã thanh toán {amount:N0} đ bằng {method} thành công? (mô phỏng)", "Xác nhận thanh toán",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes
                ? $"DEMO-{method}-{Random.Shared.Next(100000, 999999)}" : null;
        if (method != PaymentMethods.Cash && _providerReference is null) { Result.Text = "Chưa nhận xác nhận thanh toán thành công."; return; }
        Confirm.IsEnabled = false;
        try
        {
            var sale = await _api.SellGiftCardAsync(new SellGiftCardRequest(amount, method, cash, _idempotencyKey,
                method == PaymentMethods.Cash ? null : _providerReference));
            Result.Text = $"Đã phát hành thẻ {sale.Code} · {sale.Amount:N0} đ · hạn đến {sale.ExpiresAtLocal:dd/MM/yyyy}."
                + (sale.Change is decimal change ? $"\nTiền thừa trả khách: {change:N0} đ." : "");
            Confirm.Content = "Đã phát hành";
            Amount.IsEnabled = CashReceived.IsEnabled = false;
            return;
        }
        catch (ApiException ex) { Result.Text = ex.Message; }
        catch (HttpRequestException) { Result.Text = "Không kết nối được API. Bấm lại để thử: hệ thống không phát hành trùng thẻ."; }
        catch (TaskCanceledException) { Result.Text = "API phản hồi quá lâu. Bấm lại để kiểm tra: hệ thống không phát hành trùng thẻ."; }
        Confirm.IsEnabled = true;
    }
}
