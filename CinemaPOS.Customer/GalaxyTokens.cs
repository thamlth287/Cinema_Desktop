
using System.Windows.Media;

namespace CinemaPOS.Customer;

internal static class GalaxyTokens
{
    public static readonly Color Shadow =
        Color.FromArgb(45, 3, 7, 18);

    public static Color Accent(FilmMood mood) =>
        Color.FromRgb(37, 99, 235);

    public const string Available = "#334155";
    public const string AvailableBase = "#293548";
    public const string AvailableEdge = "#64748B";

    public const string Selected = "#2563EB";
    public const string SelectedBase = "#1D4ED8";
    public const string SelectedEdge = "#93C5FD";

    public const string Reserved = "#64748B";
    public const string ReservedStripe = "#64748B";
    public const string ReservedEdge = "#94A3B8";

    public const string Vip = "#1E40AF";
    public const string Couple = "#0369A1";

    public const string Sold = "#1E293B";
    public const string Blocked = "#475569";

    public const string Corn = "#FFDE96";
    public const string Caramel = "#F6B969";
    public const string Peach = "#FFD5C1";
    public const string Copper = "#D68D84";
    public const string Lime = "#E9E8B2";
    public const string Olive = "#A4BE92";
    public const string Ice = "#F1F5F9";
    public const string Mist = "#94A3B8";
}
