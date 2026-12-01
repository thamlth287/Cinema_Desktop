using System.Data;
using System.Net.Http;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Desktop.ViewModels;

public partial class AnalystViewModel(ApiClient api) : ObservableObject
{
    [ObservableProperty] private string question = "";
    [ObservableProperty] private string answer = "";
    [ObservableProperty] private string sql = "";
    [ObservableProperty] private DataView? table;
    [ObservableProperty] private List<AnalystBar> chart = [];
    [ObservableProperty] private decimal maximum = 1;

    [RelayCommand]
    private async Task AskAsync()
    {
        Table = null;
        Sql = "";
        Chart = [];
        if (string.IsNullOrWhiteSpace(Question)) { Answer = "Nhập câu hỏi về số liệu quản lý."; return; }
        Answer = "Đang phân tích…";
        try
        {
            var result = await api.AskAnalystAsync(Question);
            var data = new DataTable();
            foreach (var name in result.Columns) data.Columns.Add(name);
            foreach (var row in result.Rows) data.Rows.Add(row.ToArray());
            Table = data.DefaultView;
            Sql = result.Sql;
            Answer = result.Answer;
            Maximum = Math.Max(1,result.Chart.Select(b => b.Value).DefaultIfEmpty().Max());
            Chart = result.Chart;
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException) { Answer = ex.Message; }
    }
}
