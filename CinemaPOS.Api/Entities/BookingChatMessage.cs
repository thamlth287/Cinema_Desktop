namespace CinemaPOS.Api.Entities;

public sealed class BookingChatMessage
{
    public long Id { get; set; }
    public Guid CartId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string Question { get; set; } = "";
    public string Tool { get; set; } = "";
    public string Answer { get; set; } = "";
    public int? ShowtimeId { get; set; }
    public Guid? DraftKey { get; set; }
    public string? DraftJson { get; set; }
    public string? ToolCallsJson { get; set; }   // chuỗi tool AI đã gọi trong lượt này (tên + tham số), để đối soát
}
