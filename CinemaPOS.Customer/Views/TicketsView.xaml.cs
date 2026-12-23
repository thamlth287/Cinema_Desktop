using System.Windows;
using System.Windows.Controls;

namespace CinemaPOS.Customer.Views;

public partial class TicketsView : UserControl
{
    public TicketsView() => InitializeComponent();
    private void OpenMember(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not MainWindow window) return;
        if (sender is Button { Tag: int order }) window.ShowServices("Hóa đơn", order);
    }
}
