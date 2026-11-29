using System.Net.Http;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Desktop.ViewModels;

public partial class LoginViewModel(ApiClient api, SessionStore session, PosSettings settings) : ObservableObject
{
    // Báo cho Shell biết đã đăng nhập xong
    public event Action? LoggedIn;

    public string TerminalCode => settings.TerminalCode;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private string employeeCode = "";

    // Mật khẩu được LoginView gán vào (PasswordBox không binding được)
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand))]
    private string password = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? errorMessage;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    private bool CanLogin() => EmployeeCode.Trim().Length > 0 && Password.Length > 0;

    [RelayCommand(CanExecute = nameof(CanLogin))]
    private async Task LoginAsync()
    {
        ErrorMessage = null;
        try
        {
            var result = await api.LoginAsync(new LoginRequest(EmployeeCode.Trim(), Password, settings.TerminalCode));
            session.Start(result);
            api.SetToken(result.Token);
            Password = "";
            LoggedIn?.Invoke();
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        catch (HttpRequestException) { ErrorMessage = "Không kết nối được API. Hãy chạy CinemaPOS.Api trước."; }
        catch (TaskCanceledException) { ErrorMessage = "API phản hồi quá lâu."; }
    }
}
