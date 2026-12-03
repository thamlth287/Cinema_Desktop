using CinemaPOS.Api.Services;

namespace CinemaPOS.Api.BackgroundJobs;

// BR-17: khi LLM gián đoạn, đánh giá được lưu ở PendingModeration.
// Job này định kỳ đưa các đánh giá đó qua AI kiểm duyệt lại, để khách không phải chờ quản lý duyệt tay.
public class PendingReviewModerationJob(IServiceScopeFactory scopes, IConfiguration config,
    ILogger<PendingReviewModerationJob> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var every = TimeSpan.FromMinutes(Math.Clamp(config.GetValue("Ai:Review:RetryMinutes", 2), 1, 60));
        int batch = config.GetValue("Ai:Review:RetryBatch", 10);
        using var timer = new PeriodicTimer(every);
        // Chạy một lần ngay sau khi API khởi động (đợi seed xong), sau đó theo chu kỳ.
        await Task.Delay(TimeSpan.FromSeconds(10), ct);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var reviews = scope.ServiceProvider.GetRequiredService<ReviewService>();
                // Bỏ qua đánh giá vừa gửi dưới 1 phút: luồng gửi đánh giá đang tự kiểm duyệt.
                var n = await reviews.ModeratePendingAsync(batch, TimeSpan.FromMinutes(1), ct);
                if (n > 0) log.LogInformation("AI đã kiểm duyệt lại {Count} đánh giá đang chờ", n);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Lỗi khi kiểm duyệt lại đánh giá đang chờ");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }
}
