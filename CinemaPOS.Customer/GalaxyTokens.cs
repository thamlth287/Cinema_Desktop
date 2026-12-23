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

    public const string Available = "#112240", AvailableBase = "#104267", AvailableEdge = "#8738BDF8";
    public const string Selected = "#38BDF8", SelectedBase = "#007092", SelectedEdge = "#A2F6FF";
    public const string Reserved = "#422006", ReservedStripe = "#59617D", ReservedEdge = "#F59E0B";
    public const string Vip = "#244579", Couple = "#373476";
    public const string Sold = "#2A3446", Blocked = "#111827";
    public const string Corn = "#FFDE96", Caramel = "#F6B969", Peach = "#FFD5C1", Copper = "#D68D84";
    public const string Lime = "#E9E8B2", Olive = "#A4BE92", Ice = "#E8F1FB", Mist = "#B9D0EA";
}
