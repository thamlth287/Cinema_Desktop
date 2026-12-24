namespace CinemaPOS.Shared.Dtos;

public record ReviewRow(int Id, int MovieId, string Movie, int Rating, string Content, string Status,
    bool IsSpoiler, bool IsToxic, string? Sentiment, string? AiReason,
    string? AiDecision = null, bool AiSpoiler = false, int ModerationMs = 0, int? InputTokens = null, int? OutputTokens = null, decimal? CostUsd = null);
public record ReviewDecision(bool Publish, bool IsSpoiler);
