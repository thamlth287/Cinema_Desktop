using System.Windows;
using System.Windows.Controls;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Desktop.Views;

// Xem trước vé + hóa đơn; có thể in ra máy in hoặc "Microsoft Print to PDF"
public partial class ReceiptWindow : Window
{
    public ReceiptWindow(CheckoutResultDto result)
    {
        InitializeComponent();
        DataContext = result;
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new PrintDialog();
        if (dlg.ShowDialog() == true)
            dlg.PrintVisual(PrintArea, $"Don {((CheckoutResultDto)DataContext).OrderCode}");
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
