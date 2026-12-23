using System.Windows;
using System.Windows.Controls;

namespace CinemaPOS.Customer.Views;

public partial class SeatsView : UserControl
{
    public SeatsView() => InitializeComponent();

    private void BackToRoom(object sender, RoutedEventArgs e) => Preview.Overview(true);

    private void SwitchMode(object sender, RoutedEventArgs e)
    {
        bool usePlan = NumberedPlan.Visibility != Visibility.Visible;
        Preview.Overview(false);
        NumberedPlan.Visibility = usePlan ? Visibility.Visible : Visibility.Collapsed;
        RoomView.Visibility = usePlan ? Visibility.Collapsed : Visibility.Visible;
        SwitchView.Content = usePlan ? "Phòng chiếu 3D" : "Sơ đồ đánh số";
        RoomTitle.Text = usePlan ? "Sơ đồ đánh số" : "Phòng chiếu 3D";
    }
}
