using System.Threading.RateLimiting;

namespace CinemaPOS.Api.Services;

/// <summary>
/// Ngân sách số lần gọi LLM của chatbot theo từng địa chỉ IP (spec mục 10: kiểm soát chi phí token).
/// Giới hạn tin nhắn chỉ đếm số lần gửi; một tin nhắn có thể gọi LLM nhiều lần khi chatbot chạy nhiều bước,
/// nên cần đếm riêng số lần gọi LLM. Mặc định 40 lần/phút/IP (BookingChat:LlmCallsPerMinute).
/// </summary>
public sealed class ChatLlmBudget(IConfiguration config) : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(key =>
        RateLimitPartition.GetTokenBucketLimiter(key, _ =>
        {
            var perMinute = Math.Clamp(config.GetValue("BookingChat:LlmCallsPerMinute", 40), 1, 1000);
            return new TokenBucketRateLimiterOptions
            {
                TokenLimit = perMinute, TokensPerPeriod = perMinute, ReplenishmentPeriod = TimeSpan.FromMinutes(1),
                QueueLimit = 0, AutoReplenishment = true,
            };
        }));

    public bool TryAcquire(string clientKey)
    {
        using var lease = _limiter.AttemptAcquire(clientKey);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
