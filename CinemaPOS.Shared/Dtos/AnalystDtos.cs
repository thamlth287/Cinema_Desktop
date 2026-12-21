namespace CinemaPOS.Shared.Dtos;

// PreviousQuestion/PreviousAnswer: câu hỏi và câu trả lời ngay trước, để AI hiểu câu hỏi nối tiếp ("còn tháng trước thì sao?").
public record AnalystQuestion(string Question, string? PreviousQuestion = null, string? PreviousAnswer = null);
// ChartType: "bar" (cột), "line" (đường), "pie" (tròn) hoặc "none" — AI gợi ý, Backend kiểm tra theo dữ liệu.
public record AnalystResult(string Answer, string Sql, List<string> Columns, List<List<string?>> Rows,
    List<AnalystBar> Chart, string ChartType = "bar", List<string>? Suggestions = null, bool HasMore = false);
// Suggestions: 2–3 câu hỏi tiếp theo do AI gợi ý để quản lý bấm hỏi tiếp.
public record AnalystBar(string Label, decimal Value);
