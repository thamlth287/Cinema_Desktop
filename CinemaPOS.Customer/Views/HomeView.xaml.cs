using System.Windows;
using System.Windows.Controls;

namespace CinemaPOS.Customer.Views;

public partial class HomeView : UserControl
{
    public HomeView() => InitializeComponent();

    // For a two-film carousel both actions have the same destination.
    private void Previous(object sender, RoutedEventArgs e) => Wall.Direction = -1;
    private void Next(object sender, RoutedEventArgs e) => Wall.Direction = 1;
}
