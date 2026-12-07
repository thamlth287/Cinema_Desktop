using CinemaPOS.Customer.Services;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Customer.ViewModels;

/// <summary>
/// Lớp phủ hiện ngay trong cửa sổ chính (trailer, tài khoản, hộp xác nhận): app chỉ có một cửa sổ duy nhất,
/// phù hợp máy kiosk chạy toàn màn hình. Esc hoặc nút Đóng để quay lại màn hình đang xem.
/// </summary>
public abstract class OverlayViewModel(MainViewModel main) : ObservableObject
{
    protected MainViewModel Main { get; } = main;
    public IRelayCommand CloseCommand => Main.CloseOverlayCommand;
}

public sealed class MemberProfileViewModel(MainViewModel main, AppMemberProfileDto profile) : OverlayViewModel(main)
{
    public AppMemberProfileDto Profile { get; } = profile;
}

/// <summary>Trailer MP4 phát trực tiếp từ API (/api/movies/{id}/trailer).</summary>
public sealed class TrailerViewModel(MainViewModel main, string url, string title) : OverlayViewModel(main)
{
    public string Url { get; } = url;
    public string Title { get; } = title;
}

/// <summary>Hộp xác nhận trong cửa sổ (thay cho MessageBox).</summary>
public sealed partial class ConfirmViewModel(MainViewModel main, string message, string confirmLabel, Func<Task> onConfirm) : OverlayViewModel(main)
{
    public string Message { get; } = message;
    public string ConfirmLabel { get; } = confirmLabel;

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        Main.CloseOverlay();
        await onConfirm();
    }
}

/// <summary>Đăng nhập / đăng ký thành viên. Mật khẩu chỉ gửi lên API, app không lưu.</summary>
public sealed partial class AccountViewModel(MainViewModel main) : OverlayViewModel(main)
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowLoginForm))] private bool isRegister;
    /// <summary>Đang ở màn Quên mật khẩu (nhận OTP qua số điện thoại rồi đặt mật khẩu mới).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowLoginForm))] private bool isForgot;
    public bool ShowLoginForm => !IsRegister && !IsForgot;
    [ObservableProperty] private string resetPhone = "";
    [ObservableProperty] private string resetCode = "";
    [ObservableProperty] private bool otpSent;
    [ObservableProperty] private string? info;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ResendLabel), nameof(CanResend))] private int resendLeft;
    public bool CanResend => ResendLeft <= 0;
    public string ResendLabel => ResendLeft > 0 ? $"Gửi lại mã sau {ResendLeft}s" : OtpSent ? "Gửi lại mã" : "Gửi mã OTP";
    private System.Windows.Threading.DispatcherTimer? resendTimer;
    [ObservableProperty] private string loginCode = "";
    [ObservableProperty] private string fullName = "";
    [ObservableProperty] private string phone = "";
    [ObservableProperty] private string cardCode = "";
    [ObservableProperty] private string? error;
    [ObservableProperty] private bool working;

    [RelayCommand] private void ShowLogin() { IsRegister = false; IsForgot = false; Error = null; Info = null; }
    [RelayCommand] private void ShowRegister() { IsRegister = true; IsForgot = false; Error = null; Info = null; }
    [RelayCommand]
    private void ShowForgot()
    {
        IsRegister = false;
        IsForgot = true;
        Error = null;
        Info = null;
        // Gõ sẵn số điện thoại nếu khách đã nhập ở ô đăng nhập
        if (ResetPhone.Length == 0 && LoginCode.Trim().Count(char.IsAsciiDigit) >= 9) ResetPhone = LoginCode.Trim();
    }

    /// <summary>Bước 1 quên mật khẩu: gửi mã OTP 6 số tới số điện thoại.</summary>
    [RelayCommand]
    private async Task SendOtpAsync()
    {
        if (Working || !CanResend) return;
        if (string.IsNullOrWhiteSpace(ResetPhone)) { Error = "Nhập số điện thoại đã đăng ký thành viên."; return; }
        Working = true;
        Error = null;
        Info = null;
        try
        {
            var result = await Main.Api.RequestOtpAsync(ResetPhone.Trim());
            if (result.Ok)
            {
                OtpSent = true;
                Info = result.Value?.Message ?? "Đã gửi mã OTP.";
                if (result.Value?.DemoCode is { } demo) ResetCode = demo;   // chế độ thử: điền sẵn mã
            }
            else Error = result.Value?.Message ?? result.Message ?? "Chưa gửi được mã OTP.";
            StartResendTimer(result.Value?.ResendSeconds ?? 0);
        }
        catch (Exception ex) when (ex is CustomerApiException or System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            Error = MainViewModel.Describe(ex);
        }
        finally { Working = false; OnPropertyChanged(nameof(ResendLabel)); }
    }

    private void StartResendTimer(int seconds)
    {
        ResendLeft = Math.Max(0, seconds);
        if (ResendLeft == 0) return;
        resendTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        resendTimer.Tick -= OnResendTick;
        resendTimer.Tick += OnResendTick;
        resendTimer.Start();
    }

    private void OnResendTick(object? sender, EventArgs e)
    {
        ResendLeft = Math.Max(0, ResendLeft - 1);
        if (ResendLeft == 0) resendTimer?.Stop();
    }

    /// <summary>Bước 2: nhập mã OTP + mật khẩu mới. Thành công thì đăng nhập luôn bằng mật khẩu mới.</summary>
    public async Task ResetAsync(string password, string confirm)
    {
        if (Working) return;
        if (!OtpSent) { Error = "Hãy bấm \"Gửi mã OTP\" trước."; return; }
        if (password != confirm) { Error = "Hai lần nhập mật khẩu chưa khớp."; return; }
        Working = true;
        Error = null;
        try
        {
            var phone = ResetPhone.Trim();
            var result = await Main.Api.ResetPasswordAsync(new AppResetPasswordRequest(phone, ResetCode.Trim(), password, confirm));
            if (!result.Ok) { Error = result.Message ?? "Chưa đặt lại được mật khẩu."; return; }
            resendTimer?.Stop();
            var login = await Main.Api.LoginAsync(phone, password);
            if (login.Ok) await Main.SignedInAsync("Đã đặt lại mật khẩu và đăng nhập.");
            else { ShowLogin(); LoginCode = phone; Info = "Đã đặt lại mật khẩu. Hãy đăng nhập bằng mật khẩu mới."; }
        }
        catch (Exception ex) when (ex is CustomerApiException or System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            Error = MainViewModel.Describe(ex);
        }
        finally { Working = false; }
    }

    public Task LoginAsync(string password)
    {
        if (string.IsNullOrWhiteSpace(LoginCode) || password.Length == 0) { Error = "Nhập mã thẻ/số điện thoại và mật khẩu."; return Task.CompletedTask; }
        return RunAsync(() => Main.Api.LoginAsync(LoginCode.Trim(), password));
    }

    public Task RegisterAsync(string password, string confirm)
    {
        if (password != confirm) { Error = "Hai lần nhập mật khẩu chưa khớp."; return Task.CompletedTask; }
        return RunAsync(() => Main.Api.RegisterAsync(new AppRegisterRequest(FullName.Trim(), Phone.Trim(), password, confirm,
            string.IsNullOrWhiteSpace(CardCode) ? null : CardCode.Trim())));
    }

    private async Task RunAsync(Func<Task<ApiResult<AppMessageDto>>> action)
    {
        if (Working) return;
        Working = true;
        Error = null;
        try
        {
            var result = await action();
            if (result.Ok) { await Main.SignedInAsync(result.Value?.Message ?? "Đăng nhập thành công."); return; }
            Error = result.Message ?? "Chưa thực hiện được. Vui lòng thử lại.";
        }
        catch (Exception ex) when (ex is CustomerApiException or System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            Error = MainViewModel.Describe(ex);
        }
        finally { Working = false; }
    }
}

/// <summary>Đổi mật khẩu cho thành viên đang đăng nhập: mật khẩu hiện tại + mật khẩu mới.</summary>
public sealed partial class ChangePasswordViewModel(MainViewModel main) : OverlayViewModel(main)
{
    [ObservableProperty] private string? error;
    [ObservableProperty] private bool working;

    public async Task ChangeAsync(string current, string password, string confirm)
    {
        if (Working) return;
        if (current.Length == 0) { Error = "Nhập mật khẩu hiện tại."; return; }
        if (password != confirm) { Error = "Hai lần nhập mật khẩu mới chưa khớp."; return; }
        Working = true;
        Error = null;
        try
        {
            var result = await Main.Api.ChangePasswordAsync(new AppChangePasswordRequest(current, password, confirm));
            if (!result.Ok) { Error = result.Message ?? "Chưa đổi được mật khẩu."; return; }
            Main.CloseOverlay();
            Main.ShowInfo(result.Value?.Message ?? "Đã đổi mật khẩu.");
        }
        catch (Exception ex) when (ex is CustomerApiException or System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            Error = MainViewModel.Describe(ex);
        }
        finally { Working = false; }
    }
}
