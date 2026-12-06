using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CinemaPOS.Customer.ViewModels;

namespace CinemaPOS.Customer.Views;

public partial class MovieView : UserControl
{
    public MovieView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is MovieViewModel old) old.PropertyChanged -= OnViewModelChanged;
        if (e.NewValue is MovieViewModel vm) vm.PropertyChanged += OnViewModelChanged;
    }

    // Mở từ nút "Đặt vé" (trang chủ): tải xong thì cuộn tới phần Lịch chiếu
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MovieViewModel.Detail) || sender is not MovieViewModel { FocusSchedule: true } vm || vm.Detail is null) return;
        vm.FocusSchedule = false;
        Dispatcher.BeginInvoke(ScrollToSchedule, DispatcherPriority.Loaded);
    }

    private void Book_Click(object sender, RoutedEventArgs e) => ScrollToSchedule();

    private void ScrollToSchedule()
    {
        if (!ScheduleAnchor.IsVisible) return;
        var top = ScheduleAnchor.TransformToAncestor(Scroller).Transform(new Point(0, 0)).Y;
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + top - 12);
    }

    // Bo góc 12px cho khung trailer
    private void MediaArea_SizeChanged(object sender, SizeChangedEventArgs e) =>
        MediaArea.Clip = new RectangleGeometry(new Rect(e.NewSize), 12, 12);
}
