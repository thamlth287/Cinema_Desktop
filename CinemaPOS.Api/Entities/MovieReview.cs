namespace CinemaPOS.Api.Entities;

public class MovieReview
{
    public int Id { get; set; }
    public int CinemaId { get; set; }
    public int MovieId { get; set; }
    public Movie Movie { get; set; } = null!;
    public int? MemberId { get; set; }
    public Member? Member { get; set; }
    public Guid? GuestCartId { get; set; }
    public int Rating { get; set; }
    public string Content { get; set; } = "";
    public bool IsSpoiler { get; set; }
    public bool IsToxic { get; set; }
    public string Status { get; set; } = "PendingModeration";
    public string? Sentiment { get; set; }
    public string? AiReason { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

// AI-07: bản tóm tắt đánh giá được cache (spec mục 8.2: MovieReviewSummaries, Movie 1–1 Summary)
public class MovieReviewSummary
{
    public int MovieId { get; set; }
    public Movie Movie { get; set; } = null!;
    public string ProsJson { get; set; } = "[]";
    public string ConsJson { get; set; } = "[]";
    public string OverallSummary { get; set; } = "";
    public int? SampleSize { get; set; }
    public int ReviewedCountAtGen { get; set; }      // số đánh giá hợp lệ lúc tạo, để biết khi nào đủ N đánh giá mới
    public DateTime LastGeneratedAt { get; set; }
}
