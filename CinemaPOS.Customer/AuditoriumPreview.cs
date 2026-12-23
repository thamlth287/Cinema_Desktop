using System.Windows;
using System.Windows.Media;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Customer;

// Illustrative perspective only. Leave the interactive seat map at its true grid positions.
public sealed class AuditoriumPreview : FrameworkElement
{
    public static readonly DependencyProperty MapProperty = DependencyProperty.Register(
        nameof(Map), typeof(AppSeatMapDto), typeof(AuditoriumPreview),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public AppSeatMapDto? Map
    {
        get => (AppSeatMapDto?)GetValue(MapProperty);
        set => SetValue(MapProperty, value);
    }

    private SeatDto? hovered;

    internal void ShowSeat(SeatDto? seat)
    {
        hovered = seat;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Map is not { } map || !map.Seats.Any() || ActualWidth <= 0) return;
        var rows = map.Seats.Select(s => s.Row).Distinct().Order().ToList();
        List<SeatDto> seats = hovered is { } focus ? [focus] : map.Seats.Where(s => s.Status == SeatStatus.HeldByMe).ToList();
        var first = map.Seats.Min(s => s.Number);
        var last = map.Seats.Max(s => s.Number);
        var depth = seats.Count == 0 ? .55 : seats.Average(s => rows.IndexOf(s.Row)) / Math.Max(1, rows.Count - 1);
        var side = seats.Count == 0 ? 0 : (seats.Average(s => s.Number) - (first + last) / 2.0) / Math.Max(1, last - first);
        double center = 300 - side * 150, width = 415 - depth * 165;
        dc.PushTransform(new ScaleTransform(ActualWidth / 600, ActualHeight / 180));
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, 600, 180), 14, 14));
        dc.DrawRectangle(new RadialGradientBrush(Color.FromRgb(39, 91, 173), Color.FromRgb(3, 6, 18)), null, new Rect(0, 0, 600, 180));
        foreach (int sign in new[] { -1, 1 })
        {
            for (int i = 0; i < 5; i++)
            {
                double x = center + sign * (width / 2 + 18 + i * 34);
                dc.DrawLine(new Pen(Brushes.MidnightBlue, 12), new Point(x, 0), new Point(x, 145));
                dc.DrawLine(new Pen(Brushes.DeepSkyBlue, 2), new Point(x, 50 - i * 9), new Point(x, 100 + i * 7));
            }
        }
        var screen = new StreamGeometry();
        using (var g = screen.Open())
        {
            double left = center - width / 2, right = center + width / 2;
            double top = 13 + depth * 27, tilt = side * 24;
            g.BeginFigure(new Point(left, top - tilt), true, true);
            g.LineTo(new Point(right, top + tilt), true, false);
            g.LineTo(new Point(right, 116 - tilt / 3), true, false);
            g.LineTo(new Point(left, 116 + tilt / 3), true, false);
        }
        dc.DrawGeometry(new LinearGradientBrush(Colors.White, Colors.LightSkyBlue, 90), new Pen(Brushes.DodgerBlue, 3), screen);
        var velvet = new LinearGradientBrush(Color.FromRgb(216, 35, 61), Color.FromRgb(49, 4, 24), 90);
        int count = seats.Count == 0 ? 3 : Math.Min(4, (int)Math.Round(depth * (rows.Count - 1)));
        for (int row = 0; row < count; row++)
        {
            double size = 32 + row * 16;
            for (int i = -12; i <= 12; i++)
                dc.DrawRoundedRectangle(velvet, new Pen(Brushes.Black, 2),
                    new Rect(center + (i + .5 * (row % 2)) * size, 126 + row * 12, size - 3, 52), 9, 9);
        }
        dc.Pop();
        dc.Pop();
    }
}
