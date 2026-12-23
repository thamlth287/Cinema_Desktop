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
            sky.DrawRectangle(new LinearGradientBrush(Color.FromRgb(3, 7, 18), Color.FromRgb(11, 27, 68), 12), null, bounds);
            var glow = new RadialGradientBrush(Color.FromArgb(155, 21, 96, 219), Colors.Transparent);
            sky.DrawEllipse(glow, null, new Point(1050, 295), 660, 340);

            var random = new Random(41);
            for (int i = 0; i < 220; i++)
            {
                double x = 480 + random.NextDouble() * 960, y = random.NextDouble() * 440;
                double radius = i % 17 == 0 ? 1.45 : .65;
                sky.DrawEllipse(i % 17 == 0 ? Brushes.Lavender : Brushes.SteelBlue, null, new Point(x, y), radius, radius);
            }

            // Sparse orbital paths and two spiral arms, drawn once rather than per frame.
            sky.PushTransform(new RotateTransform(-21, 1190, 90));
            var center = new Point(1190, 90);
            var orbit = new Pen(new SolidColorBrush(Color.FromArgb(75, 100, 201, 255)), 1);
            sky.DrawEllipse(null, orbit, center, 395, 106);
            sky.DrawEllipse(null, orbit, center, 425, 115);
            for (int i = 0; i < 360; i++)
            {
                double r = random.NextDouble() * 304;
                double angle = r * .015 + i % 2 * Math.PI + random.NextDouble() * .7;
                double size = random.NextDouble() * 1.3;
                sky.DrawEllipse(i % 4 == 0 ? Brushes.LightCyan : Brushes.CornflowerBlue, null,
                    new Point(center.X + Math.Cos(angle) * r, center.Y + Math.Sin(angle) * r * .36), size, size);
            }
            sky.DrawEllipse(new RadialGradientBrush(Colors.LightCyan, Colors.Transparent), null, center, 78, 22);
            sky.Pop();

            // A thin sunlit rim around the dark side of the planet.
            var planet = new RadialGradientBrush();
            planet.GradientStops.Add(new(Color.FromRgb(3, 7, 18), 0));
            planet.GradientStops.Add(new(Color.FromRgb(6, 13, 36), .81));
            planet.GradientStops.Add(new(Color.FromRgb(11, 52, 127), .95));
            planet.GradientStops.Add(new(Color.FromRgb(38, 151, 241), .99));
            planet.GradientStops.Add(new(Color.FromRgb(182, 241, 255), 1));
            sky.DrawEllipse(planet, null, new Point(1120, 1185), 1000, 895);
            var sunrise = new RadialGradientBrush(Color.FromArgb(205, 154, 220, 255), Colors.Transparent);
            sky.DrawEllipse(sunrise, null, new Point(1130, 290), 205, 22);
            var shade = new LinearGradientBrush();
            shade.StartPoint = new Point(0, 0);
            shade.EndPoint = new Point(1, 0);
            shade.GradientStops.Add(new(Color.FromRgb(3, 7, 18), 0));
            shade.GradientStops.Add(new(Color.FromArgb(245, 6, 13, 36), .34));
            shade.GradientStops.Add(new(Color.FromArgb(0, 6, 13, 36), .68));
            sky.DrawRectangle(shade, null, bounds);
            sky.Pop();
        }
        var brush = new DrawingBrush(art) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds, Stretch = Stretch.Fill };
        brush.Freeze();
        return brush;
    }
}
