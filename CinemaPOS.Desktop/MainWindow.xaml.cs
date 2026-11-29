using System.Windows;
using CinemaPOS.Desktop.ViewModels;

namespace CinemaPOS.Desktop;

public partial class MainWindow : Window
{
    public MainWindow(ShellViewModel shell)
    {
        InitializeComponent();
        DataContext = shell;
    }
}
