using System.Windows;
using System.Windows.Controls;

namespace CinemaPOS.Customer.Views;

public partial class ReceiptView : UserControl
{
    public ReceiptView() => InitializeComponent();

    private void OrderServices(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string group } && DataContext is ViewModels.ReceiptViewModel vm &&
            vm.Receipt.Receipt is { } order && Window.GetWindow(this) is MainWindow window)
            window.ShowServices(group, order.OrderId);
    }

    private void ArrangeReceipt(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        bool compact = e.NewSize.Width < 860;
        DockPanel.SetDock(Stub, compact ? Dock.Top : Dock.Right);
        Stub.Width = compact ? double.NaN : 306;
        Stub.Margin = new Thickness(compact ? 0 : 24, 20, 0, 0);
    }
}
