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
        var motion = new CinemaMotion(Wall, PosterStage);
        PauseSlides.TargetUpdated += (_, _) => motion.Pause(DataContext is HomeViewModel { HeroPaused: true });
        Loaded += (_, _) =>
        {
            bool flat = (RenderCapability.Tier >> 16) == 0 || SystemParameters.HighContrast;
            Wall.Visibility = flat ? Visibility.Collapsed : Visibility.Visible;
            FlatPoster.Visibility = flat ? Visibility.Visible : Visibility.Collapsed;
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
        CopyColumn.Width = compact ? new GridLength(0) : new GridLength(2, GridUnitType.Star);
        Grid.SetColumn(FeatureCopy, compact ? 1 : 0);
        Grid.SetRow(FeatureCopy, compact ? 1 : 0);
        FeatureCopy.Background = compact ? (Brush)FindResource("ControlBar") : null;
        FeatureCopy.Margin = compact ? new Thickness(0,16,0,0) : new Thickness(12,0,28,0);
    }

    private void ScrollBack(object sender, RoutedEventArgs e) => ScrollShelf(sender, -1);
    private void ScrollForward(object sender, RoutedEventArgs e) => ScrollShelf(sender, 1);

    private static void ScrollShelf(object sender, int direction)
    {
        if (sender is not Button { Tag: ScrollViewer shelf }) return;
        const double step = 321; // 300 DIP poster plus horizontal margins
        double from = shelf.HorizontalOffset;
        double destination = Math.Clamp(from + direction * step * Math.Max(1, Math.Floor(shelf.ViewportWidth / step)), 0, shelf.ScrollableWidth);
        if (shelf.Tag is EventHandler previous) CompositionTarget.Rendering -= previous;
        if (!SystemParameters.ClientAreaAnimation)
        {
            shelf.ScrollToHorizontalOffset(destination);
            return;
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        void Render(object? source, EventArgs args)
        {
            double t = Math.Min(1, watch.Elapsed.TotalMilliseconds / 340);
            if (shelf.IsLoaded) shelf.ScrollToHorizontalOffset(from + (destination - from) * (1 - Math.Pow(1 - t, 3)));
            if (t < 1 && shelf.IsLoaded) return;
            CompositionTarget.Rendering -= Render;
            shelf.Tag = null;
        }
        shelf.Tag = (EventHandler)Render;
        CompositionTarget.Rendering += Render;
    }

    private void Previous(object sender, RoutedEventArgs e) => Wall.Direction = -1;
    private void Next(object sender, RoutedEventArgs e) => Wall.Direction = 1;
}
