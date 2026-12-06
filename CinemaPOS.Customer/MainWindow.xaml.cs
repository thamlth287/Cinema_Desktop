using System.Windows;
using System.Windows.Input;

namespace CinemaPOS.Customer;

public partial class MainWindow : Window
{
    private WindowState restoreState = WindowState.Normal;

    public MainWindow()
    {
        InitializeComponent();
        // F11: bật/tắt toàn màn hình (chế độ kiosk tại rạp)
        InputBindings.Add(new KeyBinding(new RelayKey(() => SetFullScreen(WindowStyle != WindowStyle.None)), Key.F11, ModifierKeys.None));
        // Esc: đóng lớp phủ đang mở (trailer, tài khoản, xác nhận)
        InputBindings.Add(new KeyBinding(new RelayKey(() => Main?.CloseOverlay()), Key.Escape, ModifierKeys.None));
    }

    private ViewModels.MainViewModel? Main => DataContext as ViewModels.MainViewModel;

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
