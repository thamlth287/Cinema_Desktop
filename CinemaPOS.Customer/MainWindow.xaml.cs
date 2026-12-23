using System.Windows;
using System.Windows.Input;
using System.Windows.Data;
using System.Windows.Media.Animation;

namespace CinemaPOS.Customer;

public partial class MainWindow : Window
{
    private WindowState restoreState = WindowState.Normal;

    private readonly ResourceDictionary light = new() { Source = new Uri("/CinemaPOS.Customer;component/Light.xaml", UriKind.Relative) };

    private void ToggleTheme(object sender, RoutedEventArgs e) =>
        ApplyTheme(!Resources.MergedDictionaries.Contains(light));

    private void ApplyTheme(bool useLight)
    {
        if (useLight) Resources.MergedDictionaries.Add(light);
        else Resources.MergedDictionaries.Remove(light);
        ThemeButton.Content = ThemeButton.ToolTip = useLight ? "Chuyển sang giao diện tối" : "Chuyển sang giao diện sáng";
        ThemeButton.ContentTemplate = (DataTemplate)FindResource(useLight ? "MoonIcon" : "SunIcon");
    }

    private void PageChanged(object sender, DataTransferEventArgs e)
    {
        if (e.TargetObject != sender || !SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast)
            return;
        ((UIElement)sender).BeginAnimation(OpacityProperty, new DoubleAnimation(.65, 1, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        });
    }

    public MainWindow()
    {
        InitializeComponent();
        ApplyTheme(!SystemParameters.HighContrast);
        FitToScreen();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
            {
                ToggleQuick();
                e.Handled = true;
            }
            else if (Quick.IsVisible && e.Key == Key.Escape)
            {
                HideQuick();
                e.Handled = true;
            }
        };
        DataContextChanged += (_, _) => HideQuick();
        Quick.IsVisibleChanged += (_, _) =>
        {
            if (!Quick.IsVisible && Quick.Visibility == Visibility.Visible) HideQuick();
        };
        var idle = System.Diagnostics.Stopwatch.StartNew();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        PreviewKeyDown += (_, _) => idle.Restart();
        PreviewMouseDown += (_, _) => idle.Restart();
        PreviewTouchDown += (_, _) => idle.Restart();
        PreviewMouseWheel += (_, _) => idle.Restart();
        timer.Tick += async (_, _) =>
        {
            if (Main is not { } main) return;
            main.CheckIdle(idle.Elapsed);
            await main.ReconnectIfNeededAsync();
        };
        Loaded += (_, _) => timer.Start();
        Closed += (_, _) => timer.Stop();
        // F11: bật/tắt toàn màn hình (chế độ kiosk tại rạp)
        InputBindings.Add(new KeyBinding(new RelayKey(() => SetFullScreen(WindowStyle != WindowStyle.None)), Key.F11, ModifierKeys.None));
        // Esc: đóng lớp phủ đang mở (trailer, tài khoản, xác nhận)
        InputBindings.Add(new KeyBinding(new RelayKey(() => Main?.CloseOverlay()), Key.Escape, ModifierKeys.None));
    }

    private IInputElement? previousFocus;

    private void OpenCommands(object sender, RoutedEventArgs e) => ToggleQuick();
    private void CloseQuick(object sender, RoutedEventArgs e) => HideQuick();
    private void DismissQuick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == Quick) HideQuick();
    }

    private void ToggleQuick()
    {
        if (Quick.IsVisible) { HideQuick(); return; }
        if (Main is not { Overlay: null, IsBusy: false, LogoutLocked: false }) return;
        previousFocus = Keyboard.FocusedElement;
        Quick.Visibility = Visibility.Visible;
        FirstQuick.Focus();
    }

    private void HideQuick()
    {
        Quick.Visibility = Visibility.Collapsed;
        if (previousFocus is UIElement { IsVisible: true } target) target.Focus();
        previousFocus = null;
    }

    private ViewModels.MainViewModel? Main => DataContext as ViewModels.MainViewModel;

    // Giao diện thiết kế cho cửa sổ 1360×860 ở tỉ lệ 0.88.
    private const double DesignWidth = 1360, DesignHeight = 860, DesignScale = 0.88;

    /// <summary>
    /// Mở cửa sổ vừa vùng làm việc của màn hình (không tính thanh tác vụ): rộng tối đa 92%, không vượt 1600×1000.
    /// Màn hình nhỏ (laptop 1366×768, hoặc đặt tỉ lệ hiển thị 125–150%) thì thu nhỏ giao diện theo cùng tỉ lệ
    /// để không bị cắt nội dung; dưới 1100 px thì mở toàn cửa sổ.
    /// </summary>
    private void FitToScreen()
    {
        var area = SystemParameters.WorkArea;
        double width = Math.Min(area.Width * 0.92, 1600), height = Math.Min(area.Height * 0.92, 1000);
        MinWidth = Math.Min(MinWidth, area.Width);
        MinHeight = Math.Min(MinHeight, area.Height);
        Width = Math.Max(width, MinWidth);
        Height = Math.Max(height, MinHeight);
        double scale = DesignScale * Math.Min(1, Math.Min(Width / DesignWidth, Height / DesignHeight));
        UiScale.ScaleX = UiScale.ScaleY = Math.Max(0.66, scale);
        if (area.Width < 1100 || area.Height < 650) WindowState = WindowState.Maximized;
    }

    // Bấm vào vùng tối bên ngoài khung nội dung thì đóng lớp phủ
    private void Overlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender)) Main?.CloseOverlay();
    }

    public void SetFullScreen(bool on)
    {
        if (on)
        {
            restoreState = WindowState;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Normal;   // đổi trạng thái để Windows tính lại kích thước che cả thanh tác vụ
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = restoreState;
        }
    }

    private sealed class RelayKey(Action action) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => action();
    }
}
