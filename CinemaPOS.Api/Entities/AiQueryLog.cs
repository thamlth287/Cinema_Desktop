namespace CinemaPOS.Api.Entities;

public class AiQueryLog
{
    public long Id { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public int EmployeeId { get; set; }
    public string Role { get; set; } = "";
    public int ScopeId { get; set; }
    public string NaturalPrompt { get; set; } = "";
    public string? GeneratedSql { get; set; }
    public string Status { get; set; } = "Started";
    public int DurationMs { get; set; }
    public string? Reason { get; set; }          // lý do từ chối/lỗi (ngoài phạm vi, sai cú pháp, timeout…)
}
