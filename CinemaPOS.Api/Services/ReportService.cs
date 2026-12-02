using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

public record RevenueRow(int CinemaId, int Orders, decimal TicketRevenue, decimal ProductRevenue, decimal Refunds, decimal NetRevenue);

// Dashboard rạp và báo cáo khu vực dùng CHUNG một cách tính doanh thu (mục 6.2 bước 06 spec)
public class ReportService(AppDbContext db)
{
    private record DailyRevenue(int CinemaId, DateOnly BusinessDate, long PaidOrderCount, decimal TicketRevenue, decimal FnBRevenue, decimal RefundAmount, decimal NetRevenue);
    // Chỉ tính đơn đã thanh toán; lấy vé online / đổi bắp nước không sinh thêm doanh thu (mục 6.3)
    public async Task<Dictionary<int, RevenueRow>> RevenueAsync(IEnumerable<int> cinemaIds, DateOnly from, DateOnly to)
    {
        var ids = cinemaIds.ToList();
        var rows = await db.Database.SqlQueryRaw<DailyRevenue>(
                "SELECT CinemaId, BusinessDate, PaidOrderCount, TicketRevenue, FnBRevenue, RefundAmount, NetRevenue FROM dbo.vw_AI_RevenueDaily")
            .Where(o => ids.Contains(o.CinemaId) && o.BusinessDate >= from && o.BusinessDate <= to)
            .GroupBy(o => o.CinemaId)
            .Select(g => new RevenueRow(
                g.Key, (int)g.Sum(o => o.PaidOrderCount),
                g.Sum(o => o.TicketRevenue), g.Sum(o => o.FnBRevenue),
                g.Sum(o => o.RefundAmount), g.Sum(o => o.NetRevenue)))
            .ToListAsync();
        return rows.ToDictionary(r => r.CinemaId);
    }

    // Offline = quá 60 giây không nhận heartbeat
    public static string DisplayStatus(PosTerminal t, DateTime nowUtc) =>
        t.Status == TerminalStatus.Locked ? TerminalStatus.Locked
        : t.LastSeenAtUtc is DateTime seen && nowUtc - seen < TimeSpan.FromSeconds(60) && t.Status == TerminalStatus.Online
            ? TerminalStatus.Online
            : TerminalStatus.Offline;
}
