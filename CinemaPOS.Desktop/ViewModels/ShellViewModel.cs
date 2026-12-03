using System.Windows;
using System.Windows.Threading;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;

namespace CinemaPOS.Desktop.ViewModels;

// Khung chính: thanh trên + vùng nội dung đổi theo màn hình hiện tại
public partial class ShellViewModel : ObservableObject
{
    private readonly IServiceProvider _sp;
    private readonly SessionStore _session;
    private readonly ApiClient _api;
    private readonly DispatcherTimer _heartbeat;
    private bool _lockNotified;

    [ObservableProperty] private ObservableObject? currentView;
    [ObservableProperty] private string clock = "";
    [ObservableProperty] private bool isLoggedIn;
    [ObservableProperty] private string headerInfo = "";

    // MGR-06: trạng thái do quản lý điều khiển từ xa, hiện trên dải thông báo dưới thanh trên cùng
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBanner))]
    private bool ordersPaused;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBanner), nameof(HasNotice))]
    private string noticeText = "";
    public bool HasNotice => NoticeText.Length > 0;
    public bool HasBanner => OrdersPaused || HasNotice;

    [RelayCommand]
    private void DismissNotice() => NoticeText = "";

    public ShellViewModel(IServiceProvider sp, SessionStore session, ApiClient api)
    {
        _sp = sp;
        _session = session;
        _api = api;
        _api.SessionExpired += () => App.Current.Dispatcher.Invoke(EndSession);
        _api.TerminalLocked += msg => App.Current.Dispatcher.Invoke(() => OnTerminalLocked(msg));

        // Máy POS gửi heartbeat mỗi 10 giây để quản lý thấy Online và để nhận lệnh khóa
        _heartbeat = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _heartbeat.Tick += async (_, _) => await SendHeartbeatAsync();

        // Đồng hồ trên thanh trên cùng
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Clock = DateTime.Now.ToString("HH:mm:ss  dd/MM/yyyy");
        timer.Start();

        ShowLogin();
    }

    private void ShowLogin()
    {
        var vm = _sp.GetRequiredService<LoginViewModel>();
        vm.LoggedIn += ShowHomeForRole;
        IsLoggedIn = false;
        HeaderInfo = "";
        CurrentView = vm;
    }

    // Mở màn hình theo vai trò (mục 9.3 spec)
    private void ShowHomeForRole()
    {
        var s = _session.Current!;
        IsLoggedIn = true;

        switch (s.Role)
        {
            case Roles.Staff:
                HeaderInfo = $"{s.CinemaCode} – {s.CinemaName}   ·   {s.TerminalCode}   ·   {s.EmployeeCode} {s.FullName}";
                var pos = _sp.GetRequiredService<ShowtimeListViewModel>();
                CurrentView = pos;
                _ = pos.InitializeAsync();
                _lockNotified = false;
                _heartbeat.Start();
                break;

            case Roles.CinemaManager:
                HeaderInfo = $"{s.CinemaCode} – {s.CinemaName}   ·   Quản lý rạp   ·   {s.EmployeeCode} {s.FullName}";
                var mgr = _sp.GetRequiredService<ManagerViewModel>();
                CurrentView = mgr;
                _ = mgr.InitializeAsync();
                break;

            case Roles.RegionManager:
                HeaderInfo = $"{s.RegionName}   ·   Quản lý khu vực   ·   {s.EmployeeCode} {s.FullName}";
                var region = _sp.GetRequiredService<RegionViewModel>();
                CurrentView = region;
                _ = region.LoadAsync();
                break;
        }
    }

    // Đăng xuất: trả lại các ghế đang giữ rồi kết thúc phiên
    [RelayCommand]
    private async Task LogoutAsync()
    {
        if (_session.Current?.Role == Roles.Staff)
        {
            try { await _api.ReleaseCartAsync(_session.CartId); }
            catch { /* mất mạng: ghế sẽ tự hết hạn giữ */ }
            try { await _api.LogoutAsync(); }      // máy POS chuyển Offline
            catch { /* bỏ qua */ }
        }
        EndSession();
    }

    private void EndSession()
    {
        if (!_session.IsLoggedIn) return;   // đã kết thúc rồi
        _heartbeat.Stop();
        OrdersPaused = false;
        NoticeText = "";
        (CurrentView as IDisposable)?.Dispose();
        _session.Clear();
        _api.SetToken(null);
        ShowLogin();
    }

    private async Task SendHeartbeatAsync()
    {
        if (!_session.IsLoggedIn) { _heartbeat.Stop(); return; }
        try
        {
            var r = await _api.HeartbeatAsync();
            if (r.Status == "Locked") { OnTerminalLocked("Máy POS đã bị quản lý rạp khóa."); return; }
            OrdersPaused = !r.AcceptingOrders;
            if (r.Notices is { Count: > 0 } notices)
            {
                var lines = notices.Select(n => $"[{DateTime.Now:HH:mm}] {n}");
                NoticeText = string.Join("\n", HasNotice ? lines.Prepend(NoticeText) : lines);
                System.Media.SystemSounds.Asterisk.Play();
            }
        }
        catch { /* mất mạng tạm thời: thử lại lần sau */ }
    }

    // TC-13: máy bị khóa → báo nhân viên, trả ghế đang giữ, đăng xuất
    private async void OnTerminalLocked(string message)
    {
        if (_lockNotified || !_session.IsLoggedIn) return;
        _lockNotified = true;
        _heartbeat.Stop();
        try { await _api.ReleaseCartAsync(_session.CartId); } catch { }
        MessageBox.Show(message + "\nPhiên bán hàng sẽ kết thúc.", "Quyền sử dụng máy POS",
            MessageBoxButton.OK, MessageBoxImage.Warning);
        EndSession();
    }
}
