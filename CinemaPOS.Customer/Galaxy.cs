using System.Windows;
using System.Windows.Media;

namespace CinemaPOS.Customer;

// One immutable vector background shared by the feature panel and page banners.
public static class Galaxy
{
    public static Brush Horizon { get; } = CreateHorizon();

    private static DrawingBrush CreateHorizon()
    {
        var art = new DrawingGroup();
        var bounds = new Rect(0, 0, 1440, 440);
        using (var sky = art.Open())
        {
            sky.PushClip(new RectangleGeometry(bounds));
            sky.DrawRectangle(new LinearGradientBrush(Color.FromRgb(8, 6, 22), Color.FromRgb(30, 15, 78), 12), null, bounds);
            var glow = new RadialGradientBrush(Color.FromArgb(168, 105, 62, 239), Colors.Transparent);
            sky.DrawEllipse(glow, null, new Point(1050, 295), 660, 340);

            var random = new Random(41);
            for (int i = 0; i < 220; i++)
            {
                double x = 480 + random.NextDouble() * 960, y = random.NextDouble() * 440;
                double radius = i % 17 == 0 ? 1.45 : .65;
                sky.DrawEllipse(i % 17 == 0 ? Brushes.Lavender : Brushes.SlateBlue, null, new Point(x, y), radius, radius);
            }

            // A thin sunlit rim around the dark side of the planet.
            var planet = new RadialGradientBrush();
            planet.GradientStops.Add(new(Color.FromRgb(8, 6, 26), 0));
            planet.GradientStops.Add(new(Color.FromRgb(18, 11, 55), .81));
            planet.GradientStops.Add(new(Color.FromRgb(66, 38, 143), .95));
            planet.GradientStops.Add(new(Color.FromRgb(136, 100, 246), .99));
            planet.GradientStops.Add(new(Color.FromRgb(222, 213, 255), 1));
            sky.DrawEllipse(planet, null, new Point(1120, 1185), 1000, 895);
            var sunrise = new RadialGradientBrush(Color.FromArgb(205, 154, 220, 255), Colors.Transparent);
            sky.DrawEllipse(sunrise, null, new Point(1130, 290), 205, 22);
            var shade = new LinearGradientBrush();
            shade.StartPoint = new Point(0, 0);
            shade.EndPoint = new Point(1, 0);
            shade.GradientStops.Add(new(Color.FromRgb(9, 7, 25), 0));
            shade.GradientStops.Add(new(Color.FromArgb(235, 15, 10, 42), .34));
            shade.GradientStops.Add(new(Color.FromArgb(0, 15, 10, 42), .68));
            sky.DrawRectangle(shade, null, bounds);
            sky.Pop();
        }
        var brush = new DrawingBrush(art) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds, Stretch = Stretch.Fill };
        brush.Freeze();
        return brush;
    }
}
