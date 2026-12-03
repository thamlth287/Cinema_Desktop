using System.Data;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Desktop.ViewModels;

// Một dòng của biểu đồ; Detail kèm tỷ trọng (%) khi AI gợi ý biểu đồ tròn.
public record AnalystChartRow(string Label, decimal Value, string Detail);

public partial class AnalystViewModel(ApiClient api) : ObservableObject
{
    // Câu hỏi mẫu (SRS 9.4 bước 01): quản lý bấm để điền nhanh.
    public IReadOnlyList<string> Samples { get; } =
    [
        "Phim nào có tỷ lệ lấp đầy ghế cao nhất tuần này?",
        "So sánh doanh thu bắp nước tháng này và tháng trước",
        "Top 3 combo bán chạy nhất 7 ngày qua",
        "Doanh thu thuần từng ngày trong 7 ngày qua",
        "Phim hành động nào lấp đầy cao nhất ở các suất sau 20h tuần này?",
        "Số ghế bán được theo từng khung giờ bắt đầu trong 7 ngày qua",
        "Top 3 nhân viên có nhiều lượt Refund nhất tháng này",
    ];

    [ObservableProperty] private string question = "";
    [ObservableProperty] private string answer = "";
    [ObservableProperty] private string sql = "";
    [ObservableProperty] private DataView? table;
    [ObservableProperty] private List<AnalystChartRow> chart = [];
    [ObservableProperty] private decimal maximum = 1;
    [ObservableProperty] private string chartTitle = "";
    [ObservableProperty] private bool isLineChart;
    [ObservableProperty] private PointCollection linePoints = [];
    [ObservableProperty] private bool isBusy;

    public const double LineWidth = 520, LineHeight = 140;

    [RelayCommand]
    private Task UseSampleAsync(string sample)
    {
        Question = sample;
        return AskAsync();
    }

    [RelayCommand]
    private async Task AskAsync()
    {
        if (IsBusy) return;
        Table = null;
        Sql = "";
        Chart = [];
        ChartTitle = "";
        IsLineChart = false;
        LinePoints = [];
        if (string.IsNullOrWhiteSpace(Question)) { Answer = "Nhập câu hỏi về số liệu quản lý."; return; }
        Answer = "Đang phân tích…";
        IsBusy = true;
        try
        {
            var result = await api.AskAnalystAsync(Question);
            var data = new DataTable();
            foreach (var name in result.Columns) data.Columns.Add(name);
            foreach (var row in result.Rows) data.Rows.Add(row.ToArray());
            Table = data.DefaultView;
            Sql = result.Sql;
            Answer = result.Answer;
            ShowChart(result.ChartType, result.Chart);
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException) { Answer = ex.Message; }
        finally { IsBusy = false; }
    }

    private void ShowChart(string type, List<AnalystBar> bars)
    {
        if (type == "none" || bars.Count == 0) return;
        Maximum = Math.Max(1, bars.Select(b => b.Value).DefaultIfEmpty().Max());
        var total = bars.Sum(b => b.Value);
        Chart = bars.Select(b => new AnalystChartRow(b.Label, b.Value, type == "pie" && total > 0
            ? $"{b.Value:N2} ({b.Value / total:P1})" : $"{b.Value:N2}")).ToList();
        ChartTitle = type switch
        {
            "line" => "Biểu đồ đường (AI gợi ý: xu hướng theo thời gian)",
            "pie" => "Tỷ trọng (AI gợi ý: biểu đồ tròn, hiển thị theo % tổng)",
            _ => "Biểu đồ cột (AI gợi ý: so sánh / xếp hạng)",
        };
        if (type != "line" || bars.Count < 2) return;
        // Vẽ đường bằng Polyline: trục X chia đều theo thứ tự thời gian, trục Y theo giá trị.
        var min = Math.Min(0, bars.Min(b => b.Value));
        var range = Math.Max(1, Maximum - min);
        var points = new PointCollection();
        for (int i = 0; i < bars.Count; i++)
            points.Add(new Point(i * LineWidth / (bars.Count - 1),
                LineHeight - (double)((bars[i].Value - min) / range) * LineHeight));
        LinePoints = points;
        IsLineChart = true;
    }
}
