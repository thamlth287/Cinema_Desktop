using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CinemaPOS.Customer.ViewModels;

namespace CinemaPOS.Customer.Views;

// PasswordBox không binding được (bảo mật của WPF) nên mật khẩu đọc ở đây rồi chuyển thẳng cho ViewModel.
public partial class AccountView : UserControl
{
    public AccountView()
    {
        InitializeComponent();
        Loaded += (_, _) => LoginCode.Focus();
    }

    private AccountViewModel? Account => DataContext as AccountViewModel;

    private async void Login_Click(object sender, RoutedEventArgs e)
    {
        if (Account is { } account) await account.LoginAsync(LoginPassword.Password);
    }

    private void LoginPassword_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Login_Click(sender, e);
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (Account is { } account) await account.ResetAsync(ResetPassword.Password, ResetConfirm.Password);
    }

    private async void Register_Click(object sender, RoutedEventArgs e)
    {
        if (Account is { } account) await account.RegisterAsync(RegPassword.Password, RegConfirm.Password);
    }
}
