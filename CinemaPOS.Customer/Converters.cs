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

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) =>
        value is null || value is string { Length: 0 } || value is System.Collections.ICollection { Count: 0 } ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Đường dẫn ảnh do API trả ("/customer/posters/x.jpg") → ảnh tải từ máy chủ; không có ảnh thì để trống (giao diện hiện khối màu).</summary>
public sealed class ImageUrlConverter : IValueConverter
{
    private static readonly Dictionary<string, BitmapImage> Cache = [];

    public object? Convert(object? value, Type t, object p, CultureInfo c)
    {
        if (value is not string path || !path.StartsWith('/')) return null;
        if (Cache.TryGetValue(path, out var cached)) return cached;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(App.Api.Absolute(path));
            image.DecodePixelWidth = 480;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            return Cache[path] = image;
        }
        catch (Exception ex) when (ex is UriFormatException or IOException or NotSupportedException) { return null; }
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class MoneyConverter : IValueConverter
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    public static string Format(decimal value) => value.ToString("N0", Vi) + " ₫";
    public object Convert(object value, Type t, object p, CultureInfo c) => value is decimal d ? Format(d) : "";
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Màu ghế theo trạng thái: trống, bạn đang giữ, khách khác giữ, đã bán, khóa; ghế đôi tô hồng nhạt.</summary>
public sealed class SeatBrushConverter : IMultiValueConverter
{
    private static SolidColorBrush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    private static readonly Brush Free = B("#FFFFFF"), Couple = B("#FCE7F3"), Vip = B("#FEF3C7"), Mine = B("#F59E0B"), Held = B("#CBD5E1"), Sold = B("#64748B"), Blocked = B("#00000000");
    public object Convert(object[] values, Type t, object p, CultureInfo c)
    {
        var status = values.Length > 0 && values[0] is SeatStatus s ? s : SeatStatus.Blocked;
        bool couple = values.Length > 1 && values[1] is true;
        bool vip = values.Length > 2 && values[2] is string type && type.Equals("VIP", StringComparison.OrdinalIgnoreCase);
        return status switch
        {
            SeatStatus.Available => couple ? Couple : vip ? Vip : Free,
            SeatStatus.HeldByMe => Mine,
            SeatStatus.Held => Held,
            SeatStatus.Sold => Sold,
            _ => Blocked,
        };
    }
    public object[] ConvertBack(object value, Type[] t, object p, CultureInfo c) => throw new NotSupportedException();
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
