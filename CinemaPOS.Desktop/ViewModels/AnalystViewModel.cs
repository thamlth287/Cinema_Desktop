using System.Data;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Desktop.ViewModels;

// Một dòng của biểu đồ; Detail kèm tỷ trọng (%) khi AI gợi ý biểu đồ tròn. Color dùng cho chú giải biểu đồ tròn.
public record AnalystChartRow(string Label, decimal Value, string Detail, Brush? Color = null);
// Một lát của biểu đồ tròn
public record PieSlice(Geometry Data, Brush Fill, string Tooltip);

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
    [ObservableProperty] private bool isPieChart;
    [ObservableProperty] private List<PieSlice> pieSlices = [];
    [ObservableProperty] private bool isBarChart;

    public const double PieSize = 180;
    private static readonly Brush[] Palette = new[] { "#2563EB", "#F59E0B", "#10B981", "#EF4444", "#8B5CF6", "#EC4899", "#14B8A6", "#6B7280" }
        .Select(c => (Brush)new SolidColorBrush((Color)ColorConverter.ConvertFromString(c))).ToArray();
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
        IsPieChart = false;
        IsBarChart = false;
        PieSlices = [];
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

    // Vẽ các lát bằng cung tròn; một lát duy nhất 100% vẽ thành hình tròn đầy đủ
    private static List<PieSlice> BuildPie(List<AnalystBar> bars, decimal total)
    {
        var slices = new List<PieSlice>();
        double r = PieSize / 2, angle = -90;
        var center = new Point(r, r);
        Point At(double degrees) => new(center.X + r * Math.Cos(degrees * Math.PI / 180), center.Y + r * Math.Sin(degrees * Math.PI / 180));
        for (int i = 0; i < bars.Count; i++)
        {
            double sweep = (double)(bars[i].Value / total) * 360;
            var fill = Palette[i % Palette.Length];
            var tip = $"{bars[i].Label}: {bars[i].Value:N2} ({bars[i].Value / total:P1})";
            if (sweep >= 359.99)
            {
                slices.Add(new(new EllipseGeometry(center, r, r), fill, tip));
                break;
            }
            var figure = new PathFigure { StartPoint = center, IsClosed = true };
            figure.Segments.Add(new LineSegment(At(angle), true));
            figure.Segments.Add(new ArcSegment(At(angle + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true));
            var geometry = new PathGeometry([figure]);
            geometry.Freeze();
            slices.Add(new(geometry, fill, tip));
            angle += sweep;
        }
        return slices;
    }

    private void ShowChart(string type, List<AnalystBar> bars)
    {
        if (type == "none" || bars.Count == 0) return;
        Maximum = Math.Max(1, bars.Select(b => b.Value).DefaultIfEmpty().Max());
        var total = bars.Sum(b => b.Value);
        Chart = bars.Select((b, i) => new AnalystChartRow(b.Label, b.Value, type == "pie" && total > 0
            ? $"{b.Value:N2} ({b.Value / total:P1})" : $"{b.Value:N2}", type == "pie" ? Palette[i % Palette.Length] : null)).ToList();
        if (type == "pie" && total > 0)
        {
            PieSlices = BuildPie(bars, total);
            IsPieChart = true;
        }
        else IsBarChart = true;
        ChartTitle = type switch
        {
            "line" => "Biểu đồ đường (AI gợi ý: xu hướng theo thời gian)",
            "pie" => "Biểu đồ tròn (AI gợi ý: tỷ trọng theo % tổng)",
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
