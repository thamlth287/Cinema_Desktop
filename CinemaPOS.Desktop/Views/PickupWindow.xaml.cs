using System.Windows;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Desktop.Views;

public enum PickupMode { Lookup, Tickets, Products, Reprint, Refund }

public partial class PickupWindow : Window
{
    private readonly ApiClient _api;
    private readonly PickupMode _mode;
    private PickupDetailsDto? _result;

    public PickupWindow(ApiClient api, PickupMode mode)
    {
        InitializeComponent();
        _api = api;
        _mode = mode;
        (Title, Confirm.Content) = mode switch
        {
            PickupMode.Refund => ("Yêu cầu hoàn toàn bộ đơn", "Gửi yêu cầu"),
            PickupMode.Tickets => ("Lấy vé online", "Xem vé để in"),
            PickupMode.Products => ("Đổi bắp nước online", "Xác nhận giao bắp nước"),
            PickupMode.Reprint => ("In lại vé và hóa đơn", "Xem bản REPRINT"),
            _ => ("Tra cứu QR", "")
        };
        if (mode == PickupMode.Refund) RefundPanel.Visibility = Visibility.Visible;
        if (mode == PickupMode.Lookup) Confirm.Visibility = Visibility.Collapsed;
    }

    private void Code_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        _result = null;
        if (Confirm is null) return;
        Confirm.IsEnabled = false;
        Details.Text = "";
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Code.Text)) return;
        IsEnabled = false;
        try
        {
            _result = await _api.LookupPickupAsync(Code.Text.Trim());
            var r = _result;
            var lines = new List<string> { $"Đơn {r.Receipt.OrderCode} · {r.Receipt.CinemaName}",
                $"Thanh toán: {r.OrderStatus} · {r.Receipt.NetAmount:N0} đ" };
            if (r.BookingCode is not null)
            {
                lines.Add($"Mã đặt online: {r.BookingCode}");
                if (r.Receipt.Tickets.Count > 0) lines.Add("Vé: " + PickupStatus(r.TicketsCollectedAtUtc));
                if (r.Products.Count > 0) lines.Add("Bắp nước: " + PickupStatus(r.ProductsCollectedAtUtc));
            }
            foreach (var ticket in r.Receipt.Tickets)
            {
                var state = r.TicketStates.Single(s => s.TicketCode == ticket.TicketCode);
                lines.Add($"\n{ticket.TicketCode} · {ticket.MovieTitle} ({ticket.Format})\n{ticket.StartAtLocal:HH:mm dd/MM/yyyy} · {ticket.RoomName} · Ghế {ticket.Seats}\n{ticket.TicketType} · {state.Status} · {(state.CheckedInAtUtc.HasValue ? "Đã check-in" : "Chưa check-in")}");
            }
            foreach (var p in r.Products) lines.Add($"{p.Quantity} × {p.Description}");
            Details.Text = string.Join("\n", lines);
            var validTickets = r.TicketStates.All(t => t.Status == "Valid");
            Confirm.IsEnabled = r.OrderStatus == "Paid" && (_mode switch
            {
                PickupMode.Tickets => validTickets && r.BookingCode != null && r.Receipt.Tickets.Count > 0 && r.TicketsCollectedAtUtc == null,
                PickupMode.Products => r.BookingCode != null && r.Products.Count > 0 && r.ProductsCollectedAtUtc == null,
                PickupMode.Refund => validTickets && r.Receipt.NetAmount > 0 && r.TicketStates.All(t => t.CheckedInAtUtc == null),
                PickupMode.Reprint => validTickets && (r.BookingCode == null || r.Receipt.Tickets.Count == 0 || r.TicketsCollectedAtUtc != null),
                _ => false
            });
        }
        catch (Exception ex) { _result = null; Confirm.IsEnabled = false; Details.Text = ex.Message; }
        finally { IsEnabled = true; }
    }

    private static string PickupStatus(DateTime? at) =>
        at.HasValue ? $"Đã nhận lúc {at.Value.AddHours(7):HH:mm dd/MM/yyyy}" : "Chưa nhận";

    private async void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (_result is not { } r) return;
        IsEnabled = false;
        try
        {
            if (_mode == PickupMode.Refund)
            {
                if (string.IsNullOrWhiteSpace(Reason.Text)) { Reason.Focus(); return; }
                var refund = await _api.RequestRefundAsync(new(r.Receipt.OrderCode, Reason.Text.Trim()));
                Details.Text = refund.AutoApproved
                    ? $"Đã hoàn {refund.Amount:N0} đ cho đơn {r.Receipt.OrderCode} (không vượt hạn mức {refund.ApprovalThreshold:N0} đ nên được hoàn ngay). Trả tiền cho khách theo hình thức đã thanh toán."
                    : $"Đã gửi yêu cầu hoàn {refund.Amount:N0} đ cho đơn {r.Receipt.OrderCode}. Vượt hạn mức {refund.ApprovalThreshold:N0} đ nên đang chờ quản lý duyệt.";
                Confirm.IsEnabled = false;
            }
            else if (_mode == PickupMode.Products)
            {
                await _api.CollectProductsAsync(r.BookingCode!);
                Details.Text = $"Đã giao bắp nước của đơn {r.Receipt.OrderCode}.";
                Confirm.IsEnabled = false;
            }
            else
            {
                bool reprint = _mode == PickupMode.Reprint;
                Func<Task> authorize = reprint ? () => _api.AuthorizeReprintAsync(r.Receipt.OrderCode)
                    : () => _api.CollectTicketsAsync(r.BookingCode!);
                var print = new ReceiptWindow(r.Receipt, authorize, reprint) { Owner = this };
                if (print.ShowDialog() == true) DialogResult = true;
            }
        }
        catch (Exception ex) { Confirm.IsEnabled = false; Details.Text = ex.Message + "\nTra lại mã để cập nhật trạng thái."; }
        finally { IsEnabled = true; }
    }
}
