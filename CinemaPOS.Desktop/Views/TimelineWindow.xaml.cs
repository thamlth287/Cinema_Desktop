using System.Net.Http;
using System.Windows;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Desktop.Views;

// Phím Timeline (mục 3.5 spec): suất sắp chiếu gần nhất để tư vấn nhanh tại quầy.
// Chỉ đọc dữ liệu; chọn một suất chỉ mở sơ đồ ghế, không thay đổi giỏ hàng.
public partial class TimelineWindow : Window
{
    private readonly ApiClient _api;
    public UpcomingShowtimeDto? Selected { get; private set; }

    public TimelineWindow(ApiClient api)
    {
        InitializeComponent();
        _api = api;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var list = await _api.GetUpcomingShowtimesAsync(15);
            Grid.ItemsSource = list;
            Status.Text = list.Count == 0 ? "Không còn suất nào đang bán."
                : $"{list.Count} suất gần nhất · cập nhật {DateTime.Now:HH:mm:ss}";
        }
        catch (ApiException ex) { Status.Text = ex.Message; }
        catch (HttpRequestException) { Status.Text = "Không kết nối được API."; }
        catch (TaskCanceledException) { Status.Text = "API phản hồi quá lâu."; }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void Grid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
        Pick.IsEnabled = Grid.SelectedItem is UpcomingShowtimeDto;

    private void Grid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (Grid.SelectedItem is UpcomingShowtimeDto) Pick_Click(sender, e);
    }

    private void Pick_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not UpcomingShowtimeDto show) return;
        Selected = show;
        DialogResult = true;
    }
}
