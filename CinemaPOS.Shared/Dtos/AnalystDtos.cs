namespace CinemaPOS.Shared.Dtos;

public record AnalystQuestion(string Question);
// ChartType: "bar" (cột), "line" (đường), "pie" (tròn) hoặc "none" — AI gợi ý, Backend kiểm tra theo dữ liệu.
public record AnalystResult(string Answer, string Sql, List<string> Columns, List<List<string?>> Rows,
    List<AnalystBar> Chart, string ChartType = "bar");
public record AnalystBar(string Label, decimal Value);
