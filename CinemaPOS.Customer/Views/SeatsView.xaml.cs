using System.Windows.Controls;
using System.Windows.Input;
using CinemaPOS.Customer.ViewModels;

namespace CinemaPOS.Customer.Views;

public partial class SeatsView : UserControl
{
    public SeatsView() => InitializeComponent();

    private void PreviewSeat(object sender, MouseEventArgs e)
    {
        if (sender is Button { DataContext: SeatItem item }) Preview.ShowSeat(item.Seat);
    }

    private void ResetPreview(object sender, MouseEventArgs e) => Preview.ShowSeat(null);
}
