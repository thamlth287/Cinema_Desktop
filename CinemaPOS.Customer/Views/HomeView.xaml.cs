using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CinemaPOS.Customer.ViewModels;

namespace CinemaPOS.Customer.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (!SystemParameters.ClientAreaAnimation && DataContext is HomeViewModel { HeroPaused: false } home)
                home.TogglePauseCommand.Execute(null);
        };
    }

    private void ArrangeDashboard(object sender, SizeChangedEventArgs e)
    {
        bool stack = e.NewSize.Width < 1070;
        DockPanel.SetDock(MiniRoom, stack ? Dock.Top : Dock.Right);
        MiniRoom.Width = stack ? double.NaN : 446;
    }

    private void ResizeSearch(object sender, SizeChangedEventArgs e)
    {
        bool compact = e.NewSize.Width < 640;
        DockPanel.SetDock(Tabs, compact ? Dock.Top : Dock.Left);
        Tabs.Margin = compact ? new Thickness(0, 0, 0, 10) : new Thickness(0, 0, 16, 0);
    }

    private void ArrangeFeature(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        bool compact = e.NewSize.Width < 880;
        CopyColumn.Width = compact ? new GridLength(0) : new GridLength(3.8, GridUnitType.Star);
        Grid.SetColumn(FeatureCopy, compact ? 1 : 0);
        Grid.SetRow(FeatureCopy, compact ? 1 : 0);
        FeatureCopy.Background = compact ? (Brush)FindResource("ControlBar") : null;
        FeatureCopy.Margin = compact ? new Thickness(0,16,0,0) : new Thickness(12,0,28,0);
    }

    private void FitColumns(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged && sender is System.Windows.Controls.Primitives.UniformGrid grid)
            grid.Columns = e.NewSize.Width >= 1280 ? 4 : e.NewSize.Width >= 820 ? 3 : e.NewSize.Width >= 510 ? 2 : 1;
    }

    private void FitPoster(object sender, SizeChangedEventArgs e)
    {
        var poster = (Border)sender;
        if (e.WidthChanged && e.NewSize.Width > 0)
            poster.Height = e.NewSize.Width * 1.5;
        poster.Clip = new RectangleGeometry(new Rect(e.NewSize), 12, 12);
    }
}
