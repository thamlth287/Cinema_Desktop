
using System.Windows;
using System.Windows.Media;

namespace CinemaPOS.Customer;

public static class Galaxy
{
    public static Brush Horizon { get; } =
        CreateHorizon();

    private static Brush CreateHorizon()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0)
        };

        brush.GradientStops.Add(
            new GradientStop(
                Color.FromRgb(11, 18, 32), 0));

        brush.GradientStops.Add(
            new GradientStop(
                Color.FromRgb(19, 30, 48), 0.6));

        brush.GradientStops.Add(
            new GradientStop(
                Color.FromRgb(23, 48, 88), 1));

        brush.Freeze();

        return brush;
    }
}
