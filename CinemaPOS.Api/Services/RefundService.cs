using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

public class RefundService(AppDbContext db)
{
    public async Task RequestAsync(PosOperator actor, RequestRefund input)
    {
        var reason = input.Reason?.Trim();
        if (reason is not { Length: > 0 and <= 500 }) throw new CheckoutException("Nhập lý do hoàn từ 1 đến 500 ký tự.");
        var order = await db.Orders.SingleOrDefaultAsync(o => o.CinemaId == actor.CinemaId && o.OrderCode == input.OrderCode);
        if (order is null || order.Status != OrderStatus.Paid || order.NetAmount <= 0)
            throw new CheckoutException("Chỉ yêu cầu hoàn đơn đã thanh toán có số tiền thực thu tại rạp.");
        var now = DateTime.UtcNow;
        db.Refunds.Add(new Refund { OrderId = order.Id, Amount = order.NetAmount, RequestedBy = actor.EmployeeId,
            TerminalId = actor.TerminalId, RequestedAtUtc = now, Reason = reason });
        Log("RefundRequested", actor, order.Id, now);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        { throw new CheckoutException("Đơn đã có yêu cầu chờ duyệt hoặc đã được hoàn."); }
    }

    public async Task DecideAsync(int cinema, int manager, int id, bool approve)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var query = db.Refunds.Where(r => r.Id == id && r.Order.CinemaId == cinema);
        var refund = await query.AsNoTracking().SingleOrDefaultAsync() ?? throw new CheckoutException("Không có yêu cầu trong rạp.");
        var status = approve ? "Approved" : "Rejected";
        var now = DateTime.UtcNow;
        var day = CheckoutService.BusinessDateOf(now);
        int changed = await query.Where(r => r.Status == "Pending").ExecuteUpdateAsync(u => u
            .SetProperty(r => r.Status, status).SetProperty(r => r.DecidedBy, manager)
            .SetProperty(r => r.DecidedAtUtc, now).SetProperty(r => r.BusinessDate, approve ? day : (DateOnly?)null));
        if (changed == 0)
        {
            if (await query.AnyAsync(r => r.Status == status)) return;
            throw new CheckoutException("Yêu cầu đã được xử lý.");
        }
        if (approve)
        {
            var orders = db.Orders.Where(o => o.Id == refund.OrderId && o.CinemaId == cinema && o.Status == OrderStatus.Paid
                && o.NetAmount == refund.Amount && !o.Tickets.Any(t => t.CheckedInAtUtc != null || t.Status != TicketStatus.Valid));
            if (await orders.ExecuteUpdateAsync(u => u.SetProperty(o => o.Status, OrderStatus.Refunded)) != 1)
                throw new CheckoutException("Đơn không còn đủ điều kiện hoàn toàn bộ hoặc vé đã check-in.");
            await db.TicketSeats.Where(s => db.Tickets.Any(t => t.Id == s.TicketId && t.OrderId == refund.OrderId))
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.IsActive, false));
            await db.Tickets.Where(t => t.OrderId == refund.OrderId).ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, TicketStatus.Refunded));
            var payments = await db.Payments.Where(p => p.OrderId == refund.OrderId && p.Method == PaymentMethods.GiftCard).ToListAsync();
            foreach (var p in payments)
                if (await db.GiftCards.Where(g => g.Code == p.ProviderReference)
                    .ExecuteUpdateAsync(u => u.SetProperty(g => g.Balance, g => g.Balance + p.Amount)) != 1)
                    throw new CheckoutException("Không thể hoàn số dư vào Gift Card gốc.");
            var points = await db.MemberPointEntries.Where(p => p.OrderId == refund.OrderId && p.Points > 0)
                .GroupBy(p => p.MemberId).Select(g => new { Member = g.Key, Total = g.Sum(p => p.Points) }).ToListAsync();
            foreach (var p in points)
            {
                await db.Members.Where(m => m.Id == p.Member).ExecuteUpdateAsync(u => u.SetProperty(m => m.Points, m => m.Points - p.Total));
                db.MemberPointEntries.Add(new() { OrderId = refund.OrderId, MemberId = p.Member, Points = -p.Total,
                    Reason = $"Hoàn tiền #{id}", CreatedAtUtc = now });
            }
            if (await db.OnlineBookings.AnyAsync(b => b.OrderId == refund.OrderId && b.StockDeductedAtCheckout && b.ProductsCollectedAtUtc == null))
                await PickupService.AdjustStockAsync(db, cinema, refund.OrderId, restore: true);
        }
        Log(approve ? "RefundApproved" : "RefundRejected", new(cinema, refund.TerminalId, manager), refund.OrderId, now);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    private void Log(string action, PosOperator actor, int order, DateTime now) => db.AuditLogs.Add(new()
        { Action = action, OrderId = order, CinemaId = actor.CinemaId, EmployeeId = actor.EmployeeId, TerminalId = actor.TerminalId, CreatedAtUtc = now });
}
