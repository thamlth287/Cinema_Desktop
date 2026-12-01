using System.Text.RegularExpressions;

namespace CinemaPOS.Api.Services;

public sealed class AnalystDenied(string message) : Exception(message);

// Restricted SELECT grammar. The executable statement is rebuilt only from catalog identifiers,
// known aggregate names and parsed integers. Model text is never appended to a SQL command.
public static class AnalystSql
{
    public record View(string Name, string Dimensions, string Measures);
    public static readonly View[] Catalog = [
        new("vw_AI_RevenueDaily", "BusinessDate BusinessMonth CinemaId CinemaName RegionId IsDemoData",
            "TicketRevenue FnBRevenue DiscountAmount RefundAmount NetRevenue PaidOrderCount"),
        new("vw_AI_ShowtimeOccupancy", "BusinessDate BusinessMonth CinemaId CinemaName RegionId ShowtimeId MovieTitle Genre RoomName StartTime",
            "TotalSeats SoldSeats OccupancyRate"),
        new("vw_AI_ProductSales", "BusinessDate BusinessMonth CinemaId CinemaName RegionId ProductName Category IsCombo",
            "QuantitySold FnBNetRevenue"),
        new("vw_AI_OperationalExceptions", "BusinessDate BusinessMonth CinemaId CinemaName RegionId EmployeeCode EmployeeName",
            "RefundCount RefundTotal ReprintCount ManualCashDrawerCount")
    ];

    private static Regex Grammar(string pattern) => new(pattern,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex Select = Grammar(
        @"\ASELECT\s+(?:TOP\s+(?<top>[0-9]+)\s+)?(?<fields>[A-Z0-9_(),\s]+?)\s+FROM\s+(?:dbo\.)?(?<view>[A-Z_]+)(?:\s+GROUP\s+BY\s+(?<groups>[A-Z_,\s]+?))?(?:\s+ORDER\s+BY\s+(?<order>[0-9]+)(?:\s+(?<direction>ASC|DESC))?)?\z");
    private static readonly Regex Field = Grammar(@"\A(?:(?<agg>SUM|AVG|MIN|MAX|COUNT)\(\s*(?<measure>[A-Z_]+)\s*\)|(?<plain>[A-Z_]+))\z");
    private static AnalystDenied Invalid() => new("Câu hỏi cần một truy vấn SELECT hợp lệ trên một view phân tích được phép.");

    public static string Compile(string input, bool regional)
    {
        if (input.Length > 2000) throw Invalid();
        var m = Select.Match(input.Trim());
        if (!m.Success) throw Invalid();
        var view = Catalog.SingleOrDefault(v => v.Name.Equals(m.Groups["view"].Value, StringComparison.OrdinalIgnoreCase)) ?? throw Invalid();
        var dimensions = view.Dimensions.Split(' ');
        var measures = view.Measures.Split(' ');
        var columns = dimensions.Concat(measures).ToDictionary(c => c, StringComparer.OrdinalIgnoreCase);
        var fields = new List<string>();
        var plain = new List<string>();
        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var expr in m.Groups["fields"].Value.Split(','))
        {
            var f = Field.Match(expr.Trim());
            bool aggregated = f.Groups["agg"].Success;
            if (!f.Success || !columns.TryGetValue(f.Groups[aggregated ? "measure" : "plain"].Value, out var col)) throw Invalid();
            var agg = f.Groups["agg"].Value.ToUpperInvariant();
            if (aggregated && agg != "COUNT" && !measures.Contains(col)) throw Invalid();
            var label = aggregated ? agg + "_" + col : col;
            if (!labels.Add(label)) throw Invalid();
            fields.Add(aggregated ? $"{agg}([{col}]) AS [{label}]" : $"[{col}]");
            if (!aggregated) plain.Add(col);
        }
        var groups = new List<string>();
        if (m.Groups["groups"].Success)
            foreach (var g in m.Groups["groups"].Value.Split(','))
            {
                if (!columns.TryGetValue(g.Trim(), out var col) || !dimensions.Contains(col) || groups.Contains(col)) throw Invalid();
                groups.Add(col);
            }
        if ((fields.Count != plain.Count || groups.Count > 0) && !plain.ToHashSet().SetEquals(groups)) throw Invalid();
        int limit = 200;
        if (m.Groups["top"].Success && (!int.TryParse(m.Groups["top"].Value, out limit) || limit < 1)) throw Invalid();
        var sql = $"SELECT TOP ({Math.Min(limit, 200)}) {string.Join(", ", fields)} FROM [dbo].[{view.Name}] " +
            $"WHERE [{(regional ? "RegionId" : "CinemaId")}] = @scope AND [BusinessDate] BETWEEN @from AND @until " +
            "AND (@cinema IS NULL OR [CinemaId] = @cinema)";
        if (groups.Count > 0) sql += " GROUP BY " + string.Join(", ", groups.Select(c => $"[{c}]"));
        if (m.Groups["order"].Success)
        {
            if (!int.TryParse(m.Groups["order"].Value, out var n) || n < 1 || n > fields.Count) throw Invalid();
            sql += $" ORDER BY {n} " + (m.Groups["direction"].Value.Equals("DESC", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC");
        }
        return sql;
    }
}
