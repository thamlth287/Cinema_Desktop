using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

public record RevenueRow(int CinemaId, int Orders, decimal TicketRevenue, decimal ProductRevenue, decimal Refunds, decimal NetRevenue);

// Dashboard rạp và báo cáo khu vực dùng CHUNG một cách tính doanh thu (mục 6.2 bước 06 spec)
public class ReportService(AppDbContext db)
{
    // Chỉ tính đơn đã thanh toán; lấy vé online / đổi bắp nước không sinh thêm doanh thu (mục 6.3)
    public async Task<Dictionary<int, RevenueRow>> RevenueAsync(IEnumerable<int> cinemaIds, DateOnly from, DateOnly to)
    {
        var ids = cinemaIds.ToList();
        var rows = await db.Orders
            .Where(o => ids.Contains(o.CinemaId) && o.BusinessDate >= from && o.BusinessDate <= to
                        && o.Status == OrderStatus.Paid)
            .GroupBy(o => o.CinemaId)
            .Select(g => new RevenueRow(
                g.Key, g.Count(),
                g.Sum(o => o.TicketAmount), g.Sum(o => o.ProductAmount),
                0m,                                   // hoàn tiền: làm ở bước Refund
                g.Sum(o => o.NetAmount)))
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
