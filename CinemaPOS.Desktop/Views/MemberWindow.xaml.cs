using System.Windows;
using System.Windows.Input;
using CinemaPOS.Desktop.ViewModels;

namespace CinemaPOS.Desktop.Views;

public partial class MemberWindow : Window
{
    private readonly MemberViewModel _vm;

    public MemberWindow(MemberViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        vm.RequestClose += ok => DialogResult = ok;
        Loaded += (_, _) => SearchBox.Focus();
    }

    private void Results_DoubleClick(object sender, MouseButtonEventArgs e) => _vm.ChooseCommand.Execute(null);
}
