namespace CinemaPOS.Shared.Dtos;

public record AnalystQuestion(string Question);
public record AnalystResult(string Answer, string Sql, List<string> Columns, List<List<string?>> Rows,
    List<AnalystBar> Chart);
public record AnalystBar(string Label, decimal Value);
