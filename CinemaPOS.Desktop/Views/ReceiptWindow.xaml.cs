using System.Windows;
using System.Windows.Controls;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Desktop.Views;

public partial class ReceiptWindow : Window
{
    private readonly Func<Task>? _authorizePrint;
    public bool IsReprint { get; }

    public ReceiptWindow(CheckoutResultDto result, Func<Task>? authorizePrint = null, bool isReprint = false)
    {
        _authorizePrint = authorizePrint;
        IsReprint = isReprint;
        InitializeComponent();
        DataContext = result;
    }

    private async void Print_Click(object sender, RoutedEventArgs e)
    {
        bool authorized = false;
        try
        {
            var dlg = new PrintDialog();
            if (dlg.ShowDialog() != true) return;
            IsEnabled = false;
            if (_authorizePrint is not null) await _authorizePrint();
            authorized = true;
            PrintButton.IsEnabled = false;
            dlg.PrintVisual(PrintArea, $"{(IsReprint ? "REPRINT " : "")}Đơn {((CheckoutResultDto)DataContext).OrderCode}");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            var hint = authorized ? "Nếu máy in chưa in vé, dùng Reprint để in lại." : "Tra lại mã trước khi thử lại.";
            MessageBox.Show(this, $"{ex.Message}\n{hint}", "In vé");
        }
        finally { IsEnabled = true; }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
