using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CinemaPOS.Customer.ViewModels;

namespace CinemaPOS.Customer.Views;

// PasswordBox không binding được (bảo mật của WPF) nên mật khẩu đọc ở đây rồi chuyển thẳng cho ViewModel.
public partial class ChangePasswordView : UserControl
{
    public ChangePasswordView()
    {
        InitializeComponent();
        Loaded += (_, _) => Current.Focus();
    }

    private async void Change_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ChangePasswordViewModel vm) await vm.ChangeAsync(Current.Password, NewPassword.Password, Confirm.Password);
    }

    private void Confirm_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Change_Click(sender, e);
    }
}
