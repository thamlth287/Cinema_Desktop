using CinemaPOS.Shared.Dtos;
using System.Windows;
using System.Windows.Media;

namespace CinemaPOS.Customer;

internal enum FilmMood { Orbit, Action, Suspense, Family, Romance }

internal static class MovieAtmosphere
{
    internal static FilmMood Classify(string? genre)
    {
        var text = (genre ?? "").ToLowerInvariant();
        if (text.Contains("kinh dị") || text.Contains("tâm lý") || text.Contains("horror")) return FilmMood.Suspense;
        if (text.Contains("hoạt hình") || text.Contains("gia đình") || text.Contains("animation")) return FilmMood.Family;
        if (text.Contains("viễn tưởng") || text.Contains("sci-fi")) return FilmMood.Orbit;
        if (text.Contains("hành động") || text.Contains("action")) return FilmMood.Action;
        if (text.Contains("tình cảm") || text.Contains("lãng mạn") || text.Contains("romance")) return FilmMood.Romance;
        return FilmMood.Orbit;
    }

    // A separate, frozen illustration for each title. The wash never covers text or controls.
    public static DrawingBrush Draw(AppMovieDto movie, FilmMood mood)
    {
        var ink = GalaxyTokens.Accent(mood);
        var art = new DrawingGroup();
        var bounds = new Rect(0, 0, 800, 500);
        using (var dc = art.Open())
        {
            dc.PushClip(new RectangleGeometry(bounds));
            dc.DrawRectangle(Galaxy.Horizon, null, bounds);
            var wash = ink;
            wash.A = 65;
            dc.DrawEllipse(new RadialGradientBrush(wash, Colors.Transparent), null, new Point(505, 235), 545, 425);
            var random = new Random(movie.Id);
            var pen = new Pen(new SolidColorBrush(ink) { Opacity = .48 }, 1.25);
            var haze = new RadialGradientBrush(wash, Colors.Transparent);
            switch (mood)
            {
                case FilmMood.Action:
                    for (int i = 0; i < 18; i++)
                    {
                        double x = random.Next(-220, 800);
                        dc.DrawLine(pen, new Point(x, 500), new Point(x + 320, 0));
                    }
                    break;
                case FilmMood.Suspense:
                    dc.DrawRectangle(new RadialGradientBrush(Colors.Transparent, GalaxyTokens.Shadow), null, bounds);
                    for (int i = 0; i < 4; i++)
                        dc.DrawEllipse(haze, null, new Point(random.Next(800), random.Next(500)), 320, 42);
                    break;
                case FilmMood.Family:
                case FilmMood.Romance:
                    for (int i = 0; i < 26; i++)
                    {
                        double radius = random.Next(4, mood == FilmMood.Family ? 28 : 62);
                        dc.DrawEllipse(haze, mood == FilmMood.Family ? pen : null,
                            new Point(random.Next(800), random.Next(500)), radius, radius);
                    }
                    break;
                default:
                    dc.PushTransform(new RotateTransform(-13, 400, 250));
                    for (int i = 0; i < 3; i++)
                        dc.DrawEllipse(null, pen, new Point(400, 250), 405 + i * 18, 188 + i * 20);
                    dc.Pop();
                    break;
            }
            dc.Pop();
        }
        var result = new DrawingBrush(art) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds };
        result.Freeze();
        return result;
    }
}
