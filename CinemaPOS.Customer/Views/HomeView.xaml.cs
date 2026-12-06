using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CinemaPOS.Customer.Views;

public partial class HomeView : UserControl
{
    public HomeView() => InitializeComponent();

    // Bo góc 22px cho carousel "Phim hot" (ClipToBounds của Border không cắt theo góc bo)
    private void HeroArea_SizeChanged(object sender, SizeChangedEventArgs e) =>
        HeroArea.Clip = new RectangleGeometry(new Rect(e.NewSize), 22, 22);
}
