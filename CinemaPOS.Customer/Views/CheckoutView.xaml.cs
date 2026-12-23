using System.Windows;
using System.Windows.Controls;

namespace CinemaPOS.Customer.Views;

public partial class CheckoutView : UserControl
{
    public CheckoutView() => InitializeComponent();

    private void ArrangeCheckout(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        bool stack = e.NewSize.Width < 890;
        SummaryColumn.Width = new GridLength(stack ? 0 : 365);
        Grid.SetColumn(Summary, stack ? 0 : 1);
        Grid.SetRow(Summary, stack ? 1 : 0);
        Summary.Margin = stack ? new Thickness(0, 18, 0, 0) : new Thickness(24, 0, 0, 0);
    }
}
