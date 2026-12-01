namespace CinemaPOS.Api.Entities;

public class MovieReview
{
    public int Id { get; set; }
    public int CinemaId { get; set; }
    public int MovieId { get; set; }
    public Movie Movie { get; set; } = null!;
    public int MemberId { get; set; }
    public Member Member { get; set; } = null!;
    public int Rating { get; set; }
    public string Content { get; set; } = "";
    public bool IsSpoiler { get; set; }
    public bool IsToxic { get; set; }
    public string Status { get; set; } = "PendingModeration";
    public string? Sentiment { get; set; }
    public string? AiReason { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
