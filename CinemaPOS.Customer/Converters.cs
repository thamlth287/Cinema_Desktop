using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CinemaPOS.Shared.Dtos;
using QRCoder;

namespace CinemaPOS.Customer;

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class InvertBool : IValueConverter
{
    public static readonly InvertBool Instance = new();
    public object Convert(object value, Type t, object p, CultureInfo c) => value is not true;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => value is not true;
}

/// <summary>Hiện khi chuỗi rỗng (chữ gợi ý trong ô nhập).</summary>
public sealed class EmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) => string.IsNullOrEmpty(value as string) ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Ẩn khi null/rỗng. ConverterParameter="invert": ngược lại, chỉ hiện khi null/rỗng.</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c)
    {
        bool empty = value is null || value is string { Length: 0 } || value is System.Collections.ICollection { Count: 0 };
        if (p as string == "invert") empty = !empty;
        return empty ? Visibility.Collapsed : Visibility.Visible;
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Số lượng (vd. Reviews.Count) → hiện khi &gt; 0; ConverterParameter="invert" thì chỉ hiện khi bằng 0.</summary>
public sealed class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c)
    {
        bool any = value is int n && n > 0;
        if (p as string == "invert") any = !any;
        return any ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Chiều rộng → chiều cao theo tỉ lệ khung hình (ảnh/trailer 16:9 giống web).</summary>
public sealed class Ratio : IValueConverter
{
    public static readonly Ratio SixteenNine = new(9.0 / 16.0);
    private readonly double factor;
    private Ratio(double factor) => this.factor = factor;
    public object Convert(object value, Type t, object p, CultureInfo c) => value is double w && w > 0 ? w * factor : double.NaN;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Đường dẫn ảnh do API trả ("/customer/posters/x.jpg") → ảnh tải từ máy chủ; không có ảnh thì để trống (giao diện hiện khối màu).</summary>
public sealed class ImageUrlConverter : IValueConverter
{
    private static readonly Dictionary<string, BitmapImage> Cache = [];

    public object? Convert(object? value, Type t, object p, CultureInfo c)
    {
        if (value is not string path || !path.StartsWith('/')) return null;
        bool wide = p as string == "wide";
        string key = wide ? "wide:" + path : path;
        if (Cache.TryGetValue(key, out var cached)) return cached;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = Galaxy.LocalPhoto(path, wide) ?? new Uri(App.Api.Absolute(path));
            image.DecodePixelWidth = wide ? 1200 : 720;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            return Cache[key] = image;
        }
        catch (Exception ex) when (ex is UriFormatException or IOException or NotSupportedException) { return null; }
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class MoneyConverter : IValueConverter
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    public static string Format(decimal value) => value.ToString("N0", Vi) + " đ";
    public object Convert(object value, Type t, object p, CultureInfo c) => value is decimal d ? Format(d) : "";
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>
/// Màu ghế dùng chung: trống đỏ, đã bán/khóa xám đen, bạn đang chọn xanh dương,
/// khách khác đang giữ sọc xám xanh. Tham số "border" trả về màu viền.
/// </summary>
public sealed class SeatBrushConverter : IMultiValueConverter
{
    private static SolidColorBrush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }

    public static readonly Brush Vip = B(GalaxyTokens.Vip), Couple = B(GalaxyTokens.Couple);
    private static readonly Brush Free = B(GalaxyTokens.Available), Sold = B(GalaxyTokens.Sold), Blocked = B(GalaxyTokens.Blocked);
    private static readonly Brush Mine = B(GalaxyTokens.Selected), Held = B(GalaxyTokens.Reserved);
    private static readonly Brush FreeBorder = B(GalaxyTokens.AvailableEdge), MineBorder = B(GalaxyTokens.SelectedEdge), HeldBorder = B(GalaxyTokens.ReservedEdge);


    /// <summary>Màu dùng cho ô chú thích (legend) theo cùng bảng màu.</summary>
    public static Brush For(SeatStatus status, string? type = null, bool couple = false) => status switch
    {
        SeatStatus.Available when couple => Couple,
        SeatStatus.Available when string.Equals(type, "VIP", StringComparison.OrdinalIgnoreCase) => Vip,
        SeatStatus.Available => Free,
        SeatStatus.HeldByMe => Mine,
        SeatStatus.Held => Held,
        SeatStatus.Blocked => Blocked,
        _ => Sold,
    };

    public object Convert(object[] values, Type t, object p, CultureInfo c)
    {
        var status = values.Length > 0 && values[0] is SeatStatus s ? s : SeatStatus.Blocked;
        if (p as string == "border")
            return status switch
            {
                SeatStatus.Available => FreeBorder,
                SeatStatus.HeldByMe => MineBorder,
                SeatStatus.Held => HeldBorder,
                SeatStatus.Blocked => Blocked,
                _ => Sold,
            };
        return For(status, values.ElementAtOrDefault(1) as string, values.ElementAtOrDefault(2) is true);
    }
    public object[] ConvertBack(object value, Type[] t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Một mục chú thích màu ghế trong XAML: Key là SeatStatus, Value là nhãn hiển thị.</summary>
public sealed class LegendEntry
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

/// <summary>Ô chú thích ghế: SeatStatus → cùng màu với sơ đồ ghế.</summary>
public sealed class SeatLegendConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        SeatBrushConverter.For(Enum.TryParse<SeatStatus>(p as string ?? value?.ToString(), out var s) ? s : SeatStatus.Sold);
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Nền minh họa combo giống web: Solo vàng cam, Couple hồng, Gia đình xanh lá (theo mã sản phẩm).</summary>
public sealed class ComboArtConverter : IValueConverter
{
    private static Brush R(string inner, string outer)
    {
        var b = new RadialGradientBrush((Color)ColorConverter.ConvertFromString(inner), (Color)ColorConverter.ConvertFromString(outer))
        { Center = new Point(0.55, 0.8), GradientOrigin = new Point(0.55, 0.8), RadiusX = 0.8, RadiusY = 0.8 };
        b.Freeze();
        return b;
    }
    private static readonly Brush Solo = R(GalaxyTokens.Corn, GalaxyTokens.Caramel), Couple = R(GalaxyTokens.Peach, GalaxyTokens.Copper), Family = R(GalaxyTokens.Lime, GalaxyTokens.Olive), Other = R(GalaxyTokens.Ice, GalaxyTokens.Mist);

    public object Convert(object value, Type t, object p, CultureInfo c) => (value as string ?? "").ToUpperInvariant() switch
    {
        "COMBO-SOLO" => Solo,
        "COMBO-COUPLE" => Couple,
        "COMBO-FAMILY" => Family,
        _ => value is string code && code.Contains("COMBO", StringComparison.OrdinalIgnoreCase) ? Solo : Other,
    };
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Khóa các ngày đã qua (theo giờ Việt Nam) trên lịch DatePicker: khách chỉ chọn được hôm nay trở đi.</summary>
public static class DatePickerPast
{
    public static readonly DependencyProperty BlockProperty = DependencyProperty.RegisterAttached("Block", typeof(bool), typeof(DatePickerPast),
        new PropertyMetadata(false, (d, e) =>
        {
            if (d is not DatePicker picker) return;
            picker.PreviewMouseLeftButtonDown -= OpenFromText;
            if (e.NewValue is true)
            {
                picker.BlackoutDates.Add(new CalendarDateRange(DateTime.MinValue, DateTime.UtcNow.AddHours(7).Date.AddDays(-1)));
                picker.PreviewMouseLeftButtonDown += OpenFromText;
            }
        }));
    private static void OpenFromText(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is DatePicker picker && !picker.IsDropDownOpen &&
            picker.Template.FindName("PART_TextBox", picker) is TextBox text && text.IsMouseOver)
        {
            picker.Focus();
            picker.SetCurrentValue(DatePicker.IsDropDownOpenProperty, true);
            e.Handled = true;
        }
    }

    public static bool GetBlock(DependencyObject d) => (bool)d.GetValue(BlockProperty);
    public static void SetBlock(DependencyObject d, bool value) => d.SetValue(BlockProperty, value);
}

/// <summary>
/// Cuộn mượt bằng con lăn chuột cho ScrollViewer của trang: mỗi nấc chuột trượt dần tới vị trí mới
/// thay vì nhảy 48 px một lần. Bỏ qua khi giữ Shift/Ctrl (cuộn ngang kệ phim) và khi con trỏ nằm trong
/// một vùng cuộn dọc khác (ô nhập nhiều dòng, danh sách thả xuống, lịch của DatePicker).
/// </summary>
public static class SmoothScroll
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(SmoothScroll),
        new PropertyMetadata(false, (d, e) =>
        {
            if (d is not ScrollViewer viewer) return;
            if (e.NewValue is true) viewer.PreviewMouseWheel += OnWheel;
            else viewer.PreviewMouseWheel -= OnWheel;
        }));
    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    /// <summary>Quãng cuộn cho một nấc chuột (Delta = 120), đơn vị điểm ảnh trước khi thu nhỏ giao diện.</summary>
    private const double PixelsPerNotch = 110;

    private sealed class State
    {
        public double Target;
        public EventHandler? Tick;
        public long LastFrame;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ScrollViewer, State> States = new();

    private static void OnWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (!SystemParameters.ClientAreaAnimation || e.Handled || sender is not ScrollViewer viewer || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.None) return;
        if (!ReachesViewer(e.OriginalSource as DependencyObject, viewer) || viewer.ScrollableHeight <= 0) return;

        var state = States.GetOrCreateValue(viewer);
        if (state.Tick is null) state.Target = viewer.VerticalOffset;
        state.Target = Math.Clamp(state.Target - e.Delta / 120.0 * PixelsPerNotch, 0, viewer.ScrollableHeight);
        e.Handled = true;
        if (state.Tick is not null) return;
        state.LastFrame = System.Diagnostics.Stopwatch.GetTimestamp();
        state.Tick = (_, _) => Step(viewer, state);
        CompositionTarget.Rendering += state.Tick;
    }

    private static void Step(ScrollViewer viewer, State state)
    {
        double target = Math.Min(state.Target, viewer.ScrollableHeight);
        double diff = target - viewer.VerticalOffset;
        if (Math.Abs(diff) < 0.6 || !viewer.IsLoaded)
        {
            if (viewer.IsLoaded) viewer.ScrollToVerticalOffset(target);
            CompositionTarget.Rendering -= state.Tick;
            state.Tick = null;
            return;
        }
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double seconds = System.Diagnostics.Stopwatch.GetElapsedTime(state.LastFrame, now).TotalSeconds;
        state.LastFrame = now;
        viewer.ScrollToVerticalOffset(viewer.VerticalOffset + diff * (1 - Math.Exp(-15 * seconds)));
    }

    /// <summary>Đi từ phần tử dưới con trỏ lên tới viewer; gặp vùng cuộn dọc khác trước thì để vùng đó tự xử lý.</summary>
    private static bool ReachesViewer(DependencyObject? node, ScrollViewer viewer)
    {
        while (node is not null)
        {
            if (ReferenceEquals(node, viewer)) return true;
            if (node is ScrollViewer inner && inner.ScrollableHeight > 0) return false;
            node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }
        return false;   // phần tử nằm trong cửa sổ bật lên (popup), không thuộc trang này
    }
}

/// <summary>
/// Cuộn chuột trong một kệ phim cuộn ngang: chuyển lên ScrollViewer cha để trang vẫn cuộn dọc bình thường
/// (giữ Shift để cuộn ngang kệ phim).
/// </summary>
public static class WheelForward
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(WheelForward),
        new PropertyMetadata(false, (d, e) =>
        {
            if (d is not UIElement element) return;
            if (e.NewValue is true) element.PreviewMouseWheel += OnWheel;
            else element.PreviewMouseWheel -= OnWheel;
        }));
    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    private static void OnWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer own && System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift))
        {
            own.ScrollToHorizontalOffset(own.HorizontalOffset - e.Delta);
            e.Handled = true;
            return;
        }
        if (sender is not DependencyObject d) return;
        var parent = VisualTreeHelper.GetParent(d);
        while (parent is not null and not ScrollViewer) parent = VisualTreeHelper.GetParent(parent);
        if (parent is not ScrollViewer outer) return;
        e.Handled = true;
        outer.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = sender });
    }
}

/// <summary>
/// Hiển thị câu trả lời của trợ lý: hỗ trợ **in đậm** và xuống dòng. Chỉ tạo Run/Bold từ chuỗi,
/// không diễn giải HTML hay liên kết, nên nội dung AI không thể chèn phần tử lạ vào giao diện.
/// </summary>
public static partial class Markdown
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(Markdown),
        new PropertyMetadata(null, (d, e) => { if (d is TextBlock block) Render(block, e.NewValue as string); }));
    public static string? GetText(DependencyObject d) => (string?)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string? value) => d.SetValue(TextProperty, value);

    [GeneratedRegex(@"\*\*([^*]+)\*\*")]
    private static partial Regex Bold();

    private static void Render(TextBlock block, string? text)
    {
        block.Inlines.Clear();
        var lines = (text ?? "").Replace("\r", "").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) block.Inlines.Add(new LineBreak());
            var line = Regex.Replace(lines[i], @"^\s*[-*]\s+", "• ");
            int last = 0;
            foreach (Match m in Bold().Matches(line))
            {
                block.Inlines.Add(new Run(line[last..m.Index]));
                block.Inlines.Add(new Bold(new Run(m.Groups[1].Value)));
                last = m.Index + m.Length;
            }
            block.Inlines.Add(new Run(line[last..]));
        }
    }
}

public static class Qr
{
    /// <summary>Mã QR của mã nhận vé để quét tại quầy POS (Ticket / Scan Online Ticket).</summary>
    public static BitmapImage? Create(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        using var data = QRCodeGenerator.GenerateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        var image = new BitmapImage();
        using var stream = new MemoryStream(png);
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
