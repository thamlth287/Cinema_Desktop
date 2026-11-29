using System.Windows;
using System.Windows.Controls;
using CinemaPOS.Desktop.ViewModels;

namespace CinemaPOS.Desktop.Views;

public partial class LoginView : UserControl
{
    public LoginView()
    {
        InitializeComponent();
        Loaded += (_, _) => CodeBox.Focus();
    }

    // PasswordBox không hỗ trợ binding (vì lý do bảo mật) nên chuyển giá trị sang ViewModel ở đây
    private void PwdBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is LoginViewModel vm) vm.Password = PwdBox.Password;
    }
}
