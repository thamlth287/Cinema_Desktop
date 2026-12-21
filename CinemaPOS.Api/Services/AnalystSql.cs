using System.Text.RegularExpressions;

namespace CinemaPOS.Api.Services;

public sealed class AnalystDenied(string message) : Exception(message);

// Restricted SELECT grammar. The executable statement is rebuilt only from catalog identifiers,
// known aggregate names and parsed integers. Model text is never appended to a SQL command.
public static class AnalystSql
{
    public record View(string Name, string Dimensions, string Measures);
    public static readonly View[] Catalog = [
        new("vw_AI_RevenueDaily", "BusinessDate BusinessMonth CinemaId CinemaName RegionId IsDemoData Channel",
            "TicketRevenue FnBRevenue DiscountAmount RefundAmount NetRevenue PaidOrderCount"),
        new("vw_AI_ShowtimeOccupancy", "BusinessDate BusinessMonth CinemaId CinemaName RegionId ShowtimeId MovieTitle Genre RoomName StartTime StartHour",
            "TotalSeats SoldSeats OccupancyRate"),
        new("vw_AI_ProductSales", "BusinessDate BusinessMonth CinemaId CinemaName RegionId ProductName Category IsCombo Channel",
            "QuantitySold FnBNetRevenue"),
        new("vw_AI_OperationalExceptions", "BusinessDate BusinessMonth CinemaId CinemaName RegionId EmployeeCode EmployeeName",
            "RefundCount RefundTotal ReprintCount ManualCashDrawerCount")
    ];

    /// <summary>Cột tính sẵn: tên cột ảo → biểu thức SQL cố định (không lấy từ văn bản của model).</summary>
    private static readonly Dictionary<string, string> Computed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["StartHour"] = "DATEPART(HOUR, [StartTime])",   // giờ bắt đầu theo giờ Việt Nam, 0–23
    };

    /// <summary>Không cho lọc phạm vi/ngày bằng WHERE: Backend tự gắn theo phiên đăng nhập và from/until.</summary>
    private static readonly HashSet<string> NotFilterable = new(StringComparer.OrdinalIgnoreCase)
        { "RegionId", "CinemaId", "CinemaName", "BusinessDate" };

    public sealed record Query(string Sql, IReadOnlyList<(string Name, object Value)> Parameters);

    private static Regex Grammar(string pattern) => new(pattern,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex Select = Grammar(
        @"\ASELECT\s+(?:TOP\s+(?<top>[0-9]+)\s+)?(?<fields>[A-Z0-9_(),\s]+?)\s+FROM\s+(?:dbo\.)?(?<view>[A-Z_]+)(?:\s+WHERE\s+(?<where>.+?))?(?:\s+GROUP\s+BY\s+(?<groups>[A-Z_,\s]+?))?(?:\s+ORDER\s+BY\s+(?<order>[0-9]+)(?:\s+(?<direction>ASC|DESC))?)?\z");
    private static readonly Regex Field = Grammar(@"\A(?:(?<agg>SUM|AVG|MIN|MAX|COUNT)\(\s*(?<measure>[A-Z_]+)\s*\)|(?<plain>[A-Z_]+))\z");
    private static readonly Regex Condition = new(
        @"\A(?<col>[A-Z_]+)\s*(?<op>=|<>|!=|>=|<=|>|<|LIKE)\s*(?<val>N?'(?:[^']|'')*'|-?[0-9]+(?:\.[0-9]+)?)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
    private static AnalystDenied Invalid() => new("Câu hỏi cần một truy vấn SELECT hợp lệ trên một view phân tích được phép.");

    public static string Compile(string input, bool regional) => CompileQuery(input, regional).Sql;

    public static Query CompileQuery(string input, bool regional, bool detectOverflow = false)
    {
        if (input.Length > 2000) throw Invalid();
        var m = Select.Match(input.Trim());
        if (!m.Success) throw Invalid();
        var view = Catalog.SingleOrDefault(v => v.Name.Equals(m.Groups["view"].Value, StringComparison.OrdinalIgnoreCase)) ?? throw Invalid();
        var dimensions = view.Dimensions.Split(' ');
        var measures = view.Measures.Split(' ');
        var columns = dimensions.Concat(measures).ToDictionary(c => c, StringComparer.OrdinalIgnoreCase);
        string Ref(string col) => Computed.TryGetValue(col, out var expr) ? expr : $"[{col}]";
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
            fields.Add(aggregated ? $"{agg}({Ref(col)}) AS [{label}]" : Computed.ContainsKey(col) ? $"{Ref(col)} AS [{col}]" : $"[{col}]");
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
        int limit = int.MaxValue;
        if (m.Groups["top"].Success && (!int.TryParse(m.Groups["top"].Value, out limit) || limit < 1)) throw Invalid();
        var parameters = new List<(string Name, object Value)>();
        var filters = m.Groups["where"].Success ? ParseWhere(m.Groups["where"].Value, columns, Ref, parameters) : "";
        var sql = $"SELECT TOP ({Math.Min(limit, detectOverflow ? 201 : 200)}) {string.Join(", ", fields)} FROM [dbo].[{view.Name}] " +
            $"WHERE [{(regional ? "RegionId" : "CinemaId")}] = @scope AND [BusinessDate] BETWEEN @from AND @until " +
            "AND (@cinema IS NULL OR [CinemaId] = @cinema)" + filters;
        if (groups.Count > 0) sql += " GROUP BY " + string.Join(", ", groups.Select(Ref));
        if (m.Groups["order"].Success)
        {
            if (!int.TryParse(m.Groups["order"].Value, out var n) || n < 1 || n > fields.Count) throw Invalid();
            sql += $" ORDER BY {n} " + (m.Groups["direction"].Value.Equals("DESC", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC");
        }
        return new(sql, parameters);
    }

    /// <summary>
    /// WHERE chỉ gồm các điều kiện "cột toán_tử giá_trị" nối bằng AND. Cột lấy từ danh mục view,
    /// giá trị luôn đi qua tham số @w0, @w1… nên văn bản của model không bao giờ nằm trong câu SQL.
    /// </summary>
    private static string ParseWhere(string where, Dictionary<string, string> columns, Func<string, string> reference,
        List<(string Name, object Value)> parameters)
    {
        var parts = SplitAnd(where);
        if (parts.Count is 0 or > 5) throw Invalid();
        var sql = new System.Text.StringBuilder();
        foreach (var part in parts)
        {
            var c = Condition.Match(part.Trim());
            if (!c.Success || !columns.TryGetValue(c.Groups["col"].Value, out var col) || NotFilterable.Contains(col)) throw Invalid();
            var op = c.Groups["op"].Value.ToUpperInvariant() switch { "!=" => "<>", var o => o };
            var raw = c.Groups["val"].Value;
            object value;
            if (raw.EndsWith('\''))
            {
                var text = raw[(raw.IndexOf('\'') + 1)..^1].Replace("''", "'");
                if (text.Length > 100) throw Invalid();
                value = text;
            }
            else
            {
                if (op == "LIKE" || !decimal.TryParse(raw, System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture, out var number)) throw Invalid();
                value = number;
            }
            var name = "@w" + parameters.Count;
            parameters.Add((name, value));
            sql.Append($" AND {reference(col)} {op} {name}");
        }
        return sql.ToString();
    }

    // Tách theo AND nằm ngoài dấu nháy, để giá trị như 'Bắp AND nước' không bị cắt.
    private static List<string> SplitAnd(string where)
    {
        var parts = new List<string>();
        int start = 0;
        bool quoted = false;
        for (int i = 0; i < where.Length; i++)
        {
            if (where[i] == '\'') { quoted = !quoted; continue; }
            if (!quoted && i + 5 <= where.Length && char.IsWhiteSpace(where[i])
                && string.Compare(where, i + 1, "AND", 0, 3, StringComparison.OrdinalIgnoreCase) == 0
                && i + 4 < where.Length && char.IsWhiteSpace(where[i + 4]))
            {
                parts.Add(where[start..i]);
                start = i + 5;
                i += 4;
            }
        }
        if (quoted) throw Invalid();
        parts.Add(where[start..]);
        return parts;
    }
}
