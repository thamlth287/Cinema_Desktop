using CinemaPOS.Api.Data;
using CinemaPOS.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.BackgroundJobs;

// AI-05 / BR-17: kiểm duyệt đánh giá ở nền.
// - Đánh giá mới vào hàng đợi được duyệt ngay (khách không phải chờ LLM khi bấm gửi).
// - Định kỳ duyệt lại các đánh giá còn PendingModeration do LLM gián đoạn hoặc hàng đợi đầy.
public class PendingReviewModerationJob(IServiceScopeFactory scopes, ReviewModerationQueue queue, IConfiguration config,
    ILogger<PendingReviewModerationJob> log) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken ct) => Task.WhenAll(DrainQueueAsync(ct), RetryPendingAsync(ct));

    private async Task DrainQueueAsync(CancellationToken ct)
    {
        await foreach (var id in queue.ReadAllAsync(ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var review = await db.MovieReviews.AsNoTracking()
                    .SingleOrDefaultAsync(r => r.Id == id && r.Status == "PendingModeration", ct);
                if (review is not null) await scope.ServiceProvider.GetRequiredService<ReviewService>().ModerateAsync(review, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogError(ex, "Lỗi khi kiểm duyệt đánh giá #{Id}", id);
            }
        }
    }

    private async Task RetryPendingAsync(CancellationToken ct)
    {
        var every = TimeSpan.FromMinutes(Math.Clamp(config.GetValue("Ai:Review:RetryMinutes", 2), 1, 60));
        int batch = config.GetValue("Ai:Review:RetryBatch", 10);
        int lastSummaryMovieId = 0, afterReview = 0;
        var retryAt = new Dictionary<int, DateTime>();
        using var timer = new PeriodicTimer(every);
        // Chạy một lần ngay sau khi API khởi động (đợi seed xong), sau đó theo chu kỳ.
        await Task.Delay(TimeSpan.FromSeconds(10), ct);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var reviews = scope.ServiceProvider.GetRequiredService<ReviewService>();
                // Bỏ qua đánh giá vừa gửi dưới 1 phút: hàng đợi đang xử lý chúng.
                var n = await reviews.ModeratePendingAsync(batch, TimeSpan.FromMinutes(1), ct, afterReview, retryAt);
                afterReview = reviews.LastAttemptedReviewId;
                if (n > 0) log.LogInformation("AI đã kiểm duyệt lại {Count} đánh giá đang chờ", n);
                lastSummaryMovieId = await reviews.RetryMissingSummariesAsync(lastSummaryMovieId, batch, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Lỗi khi kiểm duyệt lại đánh giá hoặc bổ sung tóm tắt AI");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }
}
