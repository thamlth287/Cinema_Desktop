namespace CinemaPOS.Shared.Dtos;

public record ReviewRow(int Id, int MovieId, string Movie, int Rating, string Content, string Status,
    bool IsSpoiler, bool IsToxic, string? Sentiment, string? AiReason);
public record ReviewDecision(bool Publish, bool IsSpoiler);
