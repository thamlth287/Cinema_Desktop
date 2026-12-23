using System.Windows.Media;

namespace CinemaPOS.Customer;

internal static class GalaxyTokens
{
    public static readonly Color Shadow = Color.FromArgb(210, 3, 7, 18);
    public static Color Accent(FilmMood mood) => mood switch
    {
        FilmMood.Action => Color.FromRgb(231, 148, 97),
        FilmMood.Family => Color.FromRgb(94, 203, 183),
        FilmMood.Suspense => Color.FromRgb(126, 135, 185),
        FilmMood.Romance => Color.FromRgb(223, 147, 165),
        _ => Color.FromRgb(108, 173, 245)
    };

    public const string Available = "#374D65", AvailableBase = "#46627E", AvailableEdge = "#748DA6";
    public const string Selected = "#A5CCF3", SelectedBase = "#477CAF", SelectedEdge = "#D1E7FB";
    public const string Reserved = "#68533D", ReservedStripe = "#6D7280", ReservedEdge = "#D8B37B";
    public const string Vip = "#2E5685", Couple = "#535D79";
    public const string Sold = "#47505C", Blocked = "#222E3C";
    public const string Corn = "#FFDE96", Caramel = "#F6B969", Peach = "#FFD5C1", Copper = "#D68D84";
    public const string Lime = "#E9E8B2", Olive = "#A4BE92", Ice = "#E8F1FB", Mist = "#B9D0EA";
}
