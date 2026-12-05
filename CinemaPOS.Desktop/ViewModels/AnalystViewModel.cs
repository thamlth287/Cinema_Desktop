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
    // Câu hỏi nối tiếp: gửi kèm câu hỏi và câu trả lời trước để AI hiểu "còn tháng trước thì sao?"
    [ObservableProperty] private bool followUp = true;
    [ObservableProperty] private List<string> suggestions = [];
    [ObservableProperty] private string contextHint = "";
    private string? lastQuestion, lastAnswer;

    public const double LineWidth = 520, LineHeight = 140;

    // Câu hỏi mẫu là câu độc lập: không gửi ngữ cảnh câu trước
    [RelayCommand]
    private Task UseSampleAsync(string sample)
    {
        Question = sample;
        return RunAsync(withContext: false);
    }

    // Câu hỏi AI gợi ý luôn nối tiếp kết quả vừa xem
    [RelayCommand]
    private Task UseSuggestionAsync(string suggestion)
    {
        Question = suggestion;
        return RunAsync(withContext: true);
    }

    [RelayCommand]
    private void NewTopic()
    {
        lastQuestion = lastAnswer = null;
        ContextHint = "";
        Suggestions = [];
    }

    [RelayCommand]
    private Task AskAsync() => RunAsync(FollowUp);

    private async Task RunAsync(bool withContext)
    {
        if (IsBusy) return;
        Suggestions = [];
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
            bool context = withContext && lastQuestion is not null;
            var asked = Question.Trim();
            var result = await api.AskAnalystAsync(asked, context ? lastQuestion : null, context ? lastAnswer : null);
            var data = new DataTable();
            // Giữ tên cột gốc cho binding; tiêu đề tiếng Việt do AnalystPanel gán khi DataGrid tạo cột
            foreach (var name in result.Columns) data.Columns.Add(name);
            var numeric = result.Columns.Select(IsMeasure).ToArray();
            foreach (var row in result.Rows)
                data.Rows.Add(row.Select((v, i) => numeric[i] && decimal.TryParse(v, System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture, out var d) ? Number(d) : v).ToArray<object?>());
            Table = data.DefaultView;
            Sql = result.Sql;
            Answer = result.Answer;
            Suggestions = result.Suggestions ?? [];
            lastQuestion = asked;
            lastAnswer = result.Answer;
            ContextHint = $"Đang hỏi tiếp từ: “{asked}”";
            Question = "";
            ShowChart(result.ChartType, result.Chart);
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or TaskCanceledException) { Answer = ex.Message; }
        finally { IsBusy = false; }
    }

    // Số nguyên (tiền, số vé) không in phần thập phân; tỷ lệ giữ tối đa 2 chữ số
    internal static string Number(decimal value) => value == decimal.Truncate(value) ? value.ToString("N0") : value.ToString("#,##0.##");

    private static readonly Dictionary<string, string> Headers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BusinessDate"] = "Ngày", ["BusinessMonth"] = "Tháng", ["CinemaId"] = "Mã rạp", ["CinemaName"] = "Rạp",
        ["RegionId"] = "Mã khu vực", ["IsDemoData"] = "Dữ liệu demo", ["Channel"] = "Kênh bán",
        ["TicketRevenue"] = "doanh thu vé", ["FnBRevenue"] = "doanh thu F&B", ["DiscountAmount"] = "giảm giá",
        ["RefundAmount"] = "tiền hoàn", ["NetRevenue"] = "doanh thu thuần", ["PaidOrderCount"] = "số đơn",
        ["ShowtimeId"] = "Mã suất", ["MovieTitle"] = "Phim", ["Genre"] = "Thể loại", ["RoomName"] = "Phòng",
        ["StartTime"] = "Giờ chiếu", ["StartHour"] = "Khung giờ", ["TotalSeats"] = "tổng ghế", ["SoldSeats"] = "ghế đã bán",
        ["OccupancyRate"] = "tỷ lệ lấp đầy", ["ProductName"] = "Sản phẩm", ["Category"] = "Nhóm", ["IsCombo"] = "Combo",
        ["QuantitySold"] = "số lượng bán", ["FnBNetRevenue"] = "doanh thu F&B thuần", ["EmployeeCode"] = "Mã NV",
        ["EmployeeName"] = "Nhân viên", ["RefundCount"] = "lượt hoàn", ["RefundTotal"] = "tiền hoàn",
        ["ReprintCount"] = "lượt in lại", ["ManualCashDrawerCount"] = "lượt mở két",
    };
    private static readonly Dictionary<string, string> Aggregates = new(StringComparer.OrdinalIgnoreCase)
        { ["SUM"] = "Tổng", ["AVG"] = "Trung bình", ["COUNT"] = "Số dòng", ["MIN"] = "Thấp nhất", ["MAX"] = "Cao nhất" };

    // "SUM_NetRevenue" → "Tổng doanh thu thuần"; cột chưa biết giữ nguyên tên, bỏ dấu "_"
    internal static string ColumnHeader(string name)
    {
        var cut = name.IndexOf('_');
        if (cut > 0 && Aggregates.TryGetValue(name[..cut], out var agg))
        {
            var column = name[(cut + 1)..];
            return agg == "Số dòng" ? agg : $"{agg} {(Headers.TryGetValue(column, out var h) ? h : column)}";
        }
        if (Headers.TryGetValue(name, out var header)) return char.ToUpper(header[0]) + header[1..];
        return name.Replace("_", " ");
    }

    // Cột số liệu (tổng/trung bình… hoặc chỉ số) mới định dạng nghìn; mã rạp, mã suất giữ nguyên
    private static readonly HashSet<string> Measures = new(StringComparer.OrdinalIgnoreCase)
    {
        "TicketRevenue", "FnBRevenue", "DiscountAmount", "RefundAmount", "NetRevenue", "PaidOrderCount", "TotalSeats",
        "SoldSeats", "OccupancyRate", "QuantitySold", "FnBNetRevenue", "RefundCount", "RefundTotal", "ReprintCount", "ManualCashDrawerCount",
    };
    private static bool IsMeasure(string name)
    {
        var cut = name.IndexOf('_');
        return (cut > 0 && Aggregates.ContainsKey(name[..cut])) || Measures.Contains(name);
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
            var tip = $"{bars[i].Label}: {Number(bars[i].Value)} ({bars[i].Value / total:P1})";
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
            ? $"{Number(b.Value)} ({b.Value / total:P1})" : Number(b.Value), type == "pie" ? Palette[i % Palette.Length] : null)).ToList();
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
