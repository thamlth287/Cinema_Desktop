using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CinemaPOS.Customer.ViewModels;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Customer.Views;

public partial class SeatsView : UserControl
{
    // Queue intentions, never stale SeatItem instances. Only the server confirms a hold.
    private readonly Queue<int> requests = new();
    private bool draining;
    private bool inspecting;
    private int generation;

    public SeatsView()
    {
        InitializeComponent();
        Preview.SeatPressed += RequestSeat;
        Preview.MapChanged += UpdateSummary;
        Loaded += (_, _) =>
        {
            if ((RenderCapability.Tier >> 16) == 0 || SystemParameters.HighContrast)
                SetPlan(true);
            UpdateSummary();
        };
        Unloaded += (_, _) => { generation++; requests.Clear(); };
        DataContextChanged += (_, _) => { generation++; requests.Clear(); };
        PreviewKeyDown += HandleKeys;
    }

    private void HandleKeys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && inspecting)
        {
            SetInspect(false);
            e.Handled = true;
        }
        else if (e.Key == Key.F6 && !e.IsRepeat)
        {
            SetPlan(RoomView.Visibility == Visibility.Visible);
            e.Handled = true;
        }
    }

    private void PreviewSuggestion(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SeatsViewModel { PreviewId: int id }) return;
        if (!RoomView.IsVisible) SetPlan(false);
        SetInspect(true);
        Preview.Visit(id);
        RoomView.BringIntoView();
    }

    private void ToggleInspect(object sender, RoutedEventArgs e) => SetInspect(!inspecting);

    private void SetInspect(bool active)
    {
        inspecting = active;
        Preview.Inspecting = active;
        if (!active && Preview.FocusSeat != null) Preview.Overview(true);
        Inspect.Content = active ? "Quay lại chọn ghế" : "Xem góc nhìn";
        Hint.Text = active ? "Chọn ghế trên một trong hai bảng để xem thử. Các ghế đang giữ sẽ không thay đổi."
            : "Chọn ghế trên sơ đồ. Bấm lại để bỏ chọn.";
    }

    private void SwitchMode(object sender, RoutedEventArgs e) => SetPlan(RoomView.Visibility == Visibility.Visible);

    private void SetPlan(bool usePlan)
    {
        SetInspect(false);
        RoomColumn.Width = usePlan ? new GridLength(0) : new GridLength(9, GridUnitType.Star);
        RoomView.Visibility = usePlan ? Visibility.Collapsed : Visibility.Visible;
        Inspect.Visibility = RoomView.Visibility;
        SwitchView.Content = usePlan ? "Hiện 3D" : "Ẩn 3D";
    }

    private void HighlightNumber(object sender, MouseEventArgs e)
    {
        if (RoomView.IsVisible && sender is Button { DataContext: SeatItem item })
            Preview.HighlightSeat(item.Seat.Id);
    }

    private void ClearHighlight(object sender, MouseEventArgs e) => Preview.HighlightSeat(null);

    private void PressNumber(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SeatItem item }) return;
        if (inspecting) Preview.Visit(item.Seat.Id);
        else RequestSeat(item.Seat.Id);
    }

    private void UpdateSummary()
    {
        if (DataContext is not SeatsViewModel vm || vm.Map is not { } map) return;
        var labels = map.Seats.Where(s => s.Status == SeatStatus.HeldByMe)
            .OrderBy(s => s.Row).ThenBy(s => s.Number).Select(s => $"{s.Row}{s.Number}").ToArray();
        SelectedSeats.Text = labels.Length == 0 ? "Chưa chọn ghế" : $"Đang giữ {labels.Length} ghế  ·  {string.Join(", ", labels)}";
        SelectedSeats.ToolTip = SelectedSeats.Text;
    }

    private async void RequestSeat(int id)
    {
        if (!IsLoaded || inspecting || DataContext is not SeatsViewModel vm || vm.Map?.CanHold != true) return;
        if (vm.Map.Seats.FirstOrDefault(s => s.Id == id) is not { } initial || !new SeatItem(initial).CanClick) return;
        requests.Enqueue(id);
        if (draining) { Feedback.Text = $"Đang cập nhật · còn {requests.Count} lượt"; return; }
        draining = true;
        int version = generation;
        try
        {
            while (requests.Count > 0 && version == generation && IsLoaded)
            {
                if (vm.Busy || vm.Map?.CanHold != true)
                {
                    Feedback.Text = "Sơ đồ đang cập nhật. Vui lòng thử lại.";
                    break;
                }
                int next = requests.Dequeue();
                var before = vm.Map;
                if (before.Seats.FirstOrDefault(s => s.Id == next) is not { } seat || !new SeatItem(seat).CanClick)
                {
                    Feedback.Text = "Ghế không còn trống. Vui lòng kiểm tra lại lựa chọn.";
                    break;
                }
                var item = new SeatItem(seat);
                Feedback.Text = $"Đang cập nhật ghế {item.Label}…";
                bool restore = Keyboard.FocusedElement is Button { DataContext: SeatItem };
                await vm.ToggleCommand.ExecuteAsync(item);
                if (version != generation || !IsLoaded) return;
                UpdateSummary();
                if (ReferenceEquals(before, vm.Map) || vm.MessageIsError ||
                    vm.Map?.Seats.FirstOrDefault(s => s.Id == next)?.Status !=
                    (seat.Status == SeatStatus.HeldByMe ? SeatStatus.Available : SeatStatus.HeldByMe))
                {
                    Feedback.Text = vm.MessageIsError && !string.IsNullOrWhiteSpace(vm.Message)
                        ? vm.Message : "Chưa xác nhận được lựa chọn. Kiểm tra sơ đồ trước khi chọn tiếp.";
                    break;
                }
                Feedback.Text = "";
                if (restore && requests.Count == 0 && NumberedPlan.IsVisible && Keyboard.FocusedElement is not Button { IsKeyboardFocused: true })
                    await Dispatcher.InvokeAsync(() => RestoreFocus(NumberedPlan, next), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }
        finally
        {
            requests.Clear();
            draining = false;
        }
    }

    private static bool RestoreFocus(DependencyObject node, int id)
    {
        if (node is Button { DataContext: SeatItem item } button && item.Seat.Id == id)
            return button.Focus();
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (RestoreFocus(VisualTreeHelper.GetChild(node, i), id)) return true;
        return false;
    }
}
