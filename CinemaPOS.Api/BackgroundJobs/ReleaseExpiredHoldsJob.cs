using CinemaPOS.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.BackgroundJobs;

// Cứ 30 giây xóa các lượt giữ ghế đã hết hạn → ghế tự trống lại
public class ReleaseExpiredHoldsJob(IServiceScopeFactory scopes, ILogger<ReleaseExpiredHoldsJob> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var now = DateTime.UtcNow;
                var n = await db.SeatHolds.Where(h => h.ExpiresAtUtc <= now).ExecuteDeleteAsync(ct);
                if (n > 0) log.LogInformation("Đã giải phóng {Count} ghế hết hạn giữ", n);
                await CinemaPOS.Api.Services.SeatQueue.Run(db, scope.ServiceProvider.GetRequiredService<IConfiguration>().GetValue("Membership:HoldMinutes", 5), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Lỗi khi dọn ghế hết hạn");
            }
        }
    }
}
