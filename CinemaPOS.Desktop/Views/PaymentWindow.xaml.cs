using System.Windows;
using CinemaPOS.Desktop.ViewModels;

namespace CinemaPOS.Desktop.Views;

public partial class PaymentWindow : Window
{
    public PaymentWindow(PaymentViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += ok => { DialogResult = ok; };
    }
}
