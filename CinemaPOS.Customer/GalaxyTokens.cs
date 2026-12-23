using System.Windows.Media;

namespace CinemaPOS.Customer;

internal static class GalaxyTokens
{
    public static readonly Color Shadow = Color.FromArgb(210, 3, 7, 18);
    public static Color Accent(FilmMood mood) => mood switch
    {
        FilmMood.Action => Color.FromRgb(247, 188, 105),
        FilmMood.Suspense => Color.FromRgb(140, 107, 214),
        FilmMood.Family => Color.FromRgb(102, 227, 207),
        FilmMood.Romance => Color.FromRgb(196, 157, 246),
        _ => Color.FromRgb(97, 205, 252)
    };

    public const string Available = "#086989", AvailableBase = "#104267", AvailableEdge = "#55D5FC";
    public const string Selected = "#005985", SelectedBase = "#007092", SelectedEdge = "#A2F6FF";
    public const string Reserved = "#4A5270", ReservedStripe = "#59617D", ReservedEdge = "#ABBDDA";
    public const string Vip = "#1D4ED8", Couple = "#7134AB";
    public const string Sold = "#303949", Blocked = "#404D61";
    public const string Corn = "#FFDE96", Caramel = "#F6B969", Peach = "#FFD5C1", Copper = "#D68D84";
    public const string Lime = "#E9E8B2", Olive = "#A4BE92", Ice = "#E8F1FB", Mist = "#B9D0EA";
}
