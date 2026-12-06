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
    [ObservableProperty] private bool isRegister;
    [ObservableProperty] private string loginCode = "";
    [ObservableProperty] private string fullName = "";
    [ObservableProperty] private string phone = "";
    [ObservableProperty] private string cardCode = "";
    [ObservableProperty] private string? error;
    [ObservableProperty] private bool working;

    [RelayCommand] private void ShowLogin() { IsRegister = false; Error = null; }
    [RelayCommand] private void ShowRegister() { IsRegister = true; Error = null; }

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
