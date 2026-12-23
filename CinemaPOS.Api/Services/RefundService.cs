using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CinemaPOS.Api.Services;

public class RefundService(AppDbContext db, IOptions<PosRules> rules)
{
    // Nhân viên yêu cầu hoàn; đơn không vượt hạn mức được hoàn ngay (ghi nhật ký tự duyệt),
    // vượt hạn mức thì chờ quản lý rạp duyệt (mục 3.7, BR-11).
    public async Task<RefundRequestResult> RequestAsync(PosOperator actor, RequestRefund input)
    {
        var reason = input.Reason?.Trim();
        if (reason is not { Length: > 0 and <= 500 }) throw new CheckoutException("Nhập lý do hoàn từ 1 đến 500 ký tự.");
        var order = await db.Orders.SingleOrDefaultAsync(o => o.CinemaId == actor.CinemaId && o.OrderCode == input.OrderCode);
        if (order is null || order.Status != OrderStatus.Paid || order.NetAmount <= 0)
            throw new CheckoutException("Chỉ yêu cầu hoàn đơn đã thanh toán có số tiền thực thu tại rạp.");
        var now = DateTime.UtcNow;
        var refund = new Refund { OrderId = order.Id, Amount = order.NetAmount, RequestedBy = actor.EmployeeId,
            TerminalId = actor.TerminalId, RequestedAtUtc = now, Reason = reason };
        db.Refunds.Add(refund);
        Log("RefundRequested", actor, order.Id, now);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 }
            || ex.InnerException?.GetType().Name == "SqliteException")
        { throw new CheckoutException("Đơn đã có yêu cầu chờ duyệt hoặc đã được hoàn."); }

        var threshold = Math.Max(0, rules.Value.RefundApprovalThreshold);
        if (refund.Amount > threshold) return new(false, refund.Amount, threshold);
        db.ChangeTracker.Clear();
        try { await DecideAsync(actor.CinemaId, actor.EmployeeId, refund.Id, approve: true, autoApproved: true); }
        catch (CheckoutException)
        {
            // Không tự hoàn được (vd. vé đã check-in): yêu cầu vẫn nằm ở hàng chờ để quản lý xem xét
            db.ChangeTracker.Clear();
            return new(false, refund.Amount, threshold);
        }
        return new(true, refund.Amount, threshold);
    }

    public async Task DecideAsync(int cinema, int manager, int id, bool approve, bool autoApproved = false)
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
        if (approve) await ReverseOrderAsync(refund, cinema, now);
        Log(!approve ? "RefundRejected" : autoApproved ? "RefundAutoApproved" : "RefundApproved",
            new(cinema, refund.TerminalId, manager), refund.OrderId, now);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    // Same eligibility query for transaction history and the authoritative write.
    public static IQueryable<Order> RefundableOnline(AppDbContext db, DateTime utcNow)
    {
        var cutoff = utcNow.AddMinutes(45);
        return db.Orders.Where(o => !db.AcceptedTransfers.Any(a => a.ReferenceId == o.Id) && o.Channel != "POS" && o.Status == OrderStatus.Paid && o.NetAmount > 0
            && db.OnlineBookings.Any(b => b.OrderId == o.Id && b.TicketsCollectedAtUtc == null && b.ProductsCollectedAtUtc == null)
            && !db.Refunds.Any(r => r.OrderId == o.Id && r.Status != "Rejected")
            && o.Tickets.Any() && !o.Tickets.Any(t => t.Status != TicketStatus.Valid || t.CheckedInAtUtc != null
                || !db.Showtimes.Any(s => s.Id == t.ShowtimeId && s.StartAt >= cutoff)));
    }

    public async Task RefundOnlineAsync(Guid cart, int? memberId, int orderId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var owned = db.CustomerOrders(cart, memberId).Where(o => o.Id == orderId);
        if (!await owned.AnyAsync(ct)) throw new KeyNotFoundException("Không tìm thấy đơn của khách.");
        var now = DateTime.UtcNow;
        var order = await RefundableOnline(db, now).AsNoTracking().SingleOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw new CheckoutException("Đơn không thể hoàn. Cần còn ít nhất 45 phút trước giờ chiếu, chưa nhận vé hoặc combo và chưa hoàn tiền.");
        var refund = new Refund
        {
            OrderId = order.Id, Amount = order.NetAmount, TerminalId = SeatHold.OnlineTerminalId,
            RequestedBy = 0, RequestedAtUtc = now, DecidedAtUtc = now, Status = "Approved",
            BusinessDate = CheckoutService.BusinessDateOf(now), Reason = "Khách tự hoàn toàn bộ đơn online"
        };
        db.Refunds.Add(refund);
        Log("CustomerRefundApproved", new(order.CinemaId, SeatHold.OnlineTerminalId, 0), order.Id, now);
        await db.SaveChangesAsync(ct);
        await ReverseOrderAsync(refund, order.CinemaId, now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task ReverseOrderAsync(Refund refund, int cinema, DateTime now)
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
        await db.Activities.Where(a => a.ReferenceId == refund.OrderId && a.Kind == "Invoice")
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.State, "Chờ xử lý hoàn tiền").SetProperty(a => a.UpdatedUtc, now));
        var points = await db.MemberPointEntries.Where(p => p.OrderId == refund.OrderId && (p.Points > 0 || p.Reason == "EXPIRE"))
            .GroupBy(p => p.MemberId).Select(g => new { Member = g.Key, Total = g.Sum(p => p.Points) }).ToListAsync();
        foreach (var p in points)
        {
            db.Activities.Add(MemberWallet.Notice(p.Member, $"Đã hoàn đơn #{refund.OrderId} · thu hồi {p.Total} điểm."));
            await db.Members.Where(m => m.Id == p.Member).ExecuteUpdateAsync(u => u.SetProperty(m => m.Points, m => m.Points - p.Total));
            db.MemberPointEntries.Add(new() { OrderId = refund.OrderId, MemberId = p.Member, Points = -p.Total,
                Reason = $"Hoàn tiền #{refund.Id}", CreatedAtUtc = now });
        }
        if (await db.OnlineBookings.AnyAsync(b => b.OrderId == refund.OrderId && b.StockDeductedAtCheckout && b.ProductsCollectedAtUtc == null))
            await PickupService.AdjustStockAsync(db, cinema, refund.OrderId, restore: true);
    }

    private void Log(string action, PosOperator actor, int order, DateTime now) => db.AuditLogs.Add(new()
        { Action = action, OrderId = order, CinemaId = actor.CinemaId, EmployeeId = actor.EmployeeId, TerminalId = actor.TerminalId, CreatedAtUtc = now });
}
