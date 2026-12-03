using System.Windows.Controls;
using CinemaPOS.Desktop.ViewModels;

namespace CinemaPOS.Desktop.Views;

public partial class AnalystPanel : UserControl
{
    public AnalystPanel() => InitializeComponent();

    // Tiêu đề cột tiếng Việt; dùng TextBlock để dấu "_" không bị WPF hiểu là phím tắt
    private void OnAutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e) =>
        e.Column.Header = new TextBlock { Text = AnalystViewModel.ColumnHeader(e.PropertyName) };
}
