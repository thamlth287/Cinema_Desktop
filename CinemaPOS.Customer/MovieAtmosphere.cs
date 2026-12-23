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

    public static DrawingBrush Draw(AppMovieDto movie, FilmMood mood)
    {
        var background = new System.Windows.Media.Imaging.BitmapImage(Galaxy.LocalPhoto(movie.Poster, wide: true) ?? Galaxy.Earth);
        var art = new DrawingGroup();
        using (var dc = art.Open())
        {
            var frame = new Rect(0, 0, 800, 500);
            dc.DrawRectangle(new ImageBrush(background) { Stretch = Stretch.UniformToFill }, null, frame);
            dc.DrawRectangle(new SolidColorBrush(GalaxyTokens.Accent(mood)) { Opacity = .15 }, null, frame);
            dc.DrawRectangle(new SolidColorBrush(GalaxyTokens.Shadow) { Opacity = .66 }, null, frame);
        }
        var result = new DrawingBrush(art) { Stretch = Stretch.UniformToFill };
        result.Freeze();
        return result;
    }
}
