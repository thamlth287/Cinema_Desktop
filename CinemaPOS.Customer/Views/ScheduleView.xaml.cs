using System.Windows;
using System.Windows.Controls;

namespace CinemaPOS.Customer.Views;

public partial class ScheduleView : UserControl
{
    public ScheduleView() => InitializeComponent();

    private void ArrangeMovie(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || sender is not Grid grid ||
            grid.Children[0] is not Button photo || grid.Children[1] is not StackPanel copy) return;
        bool compact = e.NewSize.Width < 580;
        grid.ColumnDefinitions[0].Width = compact ? new GridLength(0) : GridLength.Auto;
        Grid.SetColumn(photo, compact ? 1 : 0);
        Grid.SetRow(copy, compact ? 1 : 0);
        photo.HorizontalAlignment = HorizontalAlignment.Left;
        photo.Margin = compact ? new Thickness(0, 0, 0, 14) : new Thickness(0, 0, 22, 12);
        photo.MaxWidth = compact ? e.NewSize.Width : double.PositiveInfinity;
    }
}
