using System.Windows;
using System.Windows.Controls;

namespace CinemaPOS.Customer.Views;

public partial class ReceiptView : UserControl
{
    public ReceiptView() => InitializeComponent();

    private async void RefreshTicket(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.ReceiptViewModel vm || vm.Receipt.Receipt is not { } order ||
            Window.GetWindow(this)?.DataContext is not ViewModels.MainViewModel main) return;
        var token = main.SessionToken;
        await main.RunAsync(async () =>
        {
            var updated = await main.Api.TransactionAsync(order.OrderId, token);
            if (!token.IsCancellationRequested && main.Current == vm)
                await main.OpenReceiptAsync(updated, push: false);
        });
    }

    private void Export(string extension, string filter, Action<string> write)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = "CinemaHub" + extension,
            DefaultExt = extension, Filter = filter };
        if (dialog.ShowDialog() != true) return;
        try { write(dialog.FileName); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show("Không thể lưu tệp. Hãy chọn thư mục khác.", "CinemaHub");
        }
    }

    private void SaveTicket(object sender, RoutedEventArgs e)
    {
        Export(".png", "Ảnh vé (*.png)|*.png", path =>
        {
            var size = new Rect(TicketSheet.RenderSize);
            var visual = new System.Windows.Media.DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle((System.Windows.Media.Brush)FindResource("Page"), null, size);
                dc.DrawRectangle(new System.Windows.Media.VisualBrush(TicketSheet), null, size);
            }
            double scale = Math.Min(1.5, 8192 / Math.Max(size.Height, size.Width));
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(size.Width * scale),
                (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var output = System.IO.File.Create(path);
            png.Save(output);
        });
    }

    private void SaveCalendar(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.ReceiptViewModel vm || vm.Tickets.FirstOrDefault() is not { } movie ||
            vm.Receipt.Receipt is not { } order) return;
        static string Escape(string text) => text.Replace(@"\", @"\\").Replace(",", @"\,")
            .Replace(";", @"\;").Replace("\r", "").Replace("\n", @"\n");
        var start = DateTime.SpecifyKind(movie.StartAtLocal, DateTimeKind.Unspecified).AddHours(-7);
        var calendar = string.Join("\r\n", "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//CinemaHub//VN",
            "BEGIN:VEVENT", $"UID:{order.OrderId}-{vm.Receipt.ShowtimeId}@cinemahub",
            $"DTSTAMP:{DateTime.UtcNow:yyyyMMdd'T'HHmmss'Z'}", $"DTSTART:{start:yyyyMMdd'T'HHmmss'Z'}",
            "SUMMARY:" + Escape(movie.MovieTitle), "LOCATION:" + Escape(order.CinemaName + " · " + movie.RoomName),
            "DESCRIPTION:Ghế " + Escape(string.Join(", ", vm.Tickets.Select(t => t.Seats))),
            "END:VEVENT", "END:VCALENDAR", "");
        Export(".ics", "Lịch chiếu (*.ics)|*.ics", path => System.IO.File.WriteAllText(path, calendar));
    }

    private void OrderServices(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string group } && DataContext is ViewModels.ReceiptViewModel vm &&
            vm.Receipt.Receipt is { } order && Window.GetWindow(this) is MainWindow window)
            window.ShowServices(group, order.OrderId);
    }

    private void ArrangeReceipt(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        bool compact = e.NewSize.Width < 860;
        DockPanel.SetDock(Stub, compact ? Dock.Top : Dock.Right);
        Stub.Width = compact ? double.NaN : 306;
        Stub.Margin = new Thickness(compact ? 0 : 24, 20, 0, 0);
    }
}
