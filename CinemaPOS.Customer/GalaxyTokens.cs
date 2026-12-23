using System.Windows.Media;

namespace CinemaPOS.Customer;

internal static class GalaxyTokens
{
    public static readonly Color Shadow = Color.FromArgb(210, 3, 7, 18);
    public static Color Accent(FilmMood mood) => Color.FromRgb(108, 173, 245);

    public const string Available = "#365375", AvailableBase = "#104267", AvailableEdge = "#577392";
    public const string Selected = "#155ED6", SelectedBase = "#007092", SelectedEdge = "#A2F6FF";
    public const string Reserved = "#4A5270", ReservedStripe = "#59617D", ReservedEdge = "#ABBDDA";
    public const string Vip = "#244579", Couple = "#245D76";
    public const string Sold = "#252E3C", Blocked = "#161D28";
    public const string Corn = "#FFDE96", Caramel = "#F6B969", Peach = "#FFD5C1", Copper = "#D68D84";
    public const string Lime = "#E9E8B2", Olive = "#A4BE92", Ice = "#E8F1FB", Mist = "#B9D0EA";
}
