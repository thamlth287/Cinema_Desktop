using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

public record PosOperator(int CinemaId, int TerminalId, int EmployeeId);

public class PickupService(AppDbContext db, CheckoutService checkout)
{
    public async Task<PickupDetailsDto?> LookupAsync(int cinemaId, string code)
    {
        var order = await db.Orders.AsNoTracking().AsSplitQuery()
            .Include(o => o.Tickets).ThenInclude(t => t.Seats)
            .Include(o => o.Items).Include(o => o.Payments)
            .FirstOrDefaultAsync(o => o.CinemaId == cinemaId && (o.OrderCode == code
                || o.Tickets.Any(t => t.TicketCode == code)
                || db.OnlineBookings.Any(b => b.OrderId == o.Id && b.BookingCode == code)));
        if (order is null) return null;
        var booking = await db.OnlineBookings.AsNoTracking().SingleOrDefaultAsync(b => b.OrderId == order.Id);
        var products = order.Items.Where(i => i.Kind == OrderItemKind.Product)
            .Select(i => new ReceiptLineDto(i.Description, i.Quantity, i.UnitPrice, i.LineTotal)).ToList();
        return new(await checkout.ToResultAsync(order), order.Status, booking?.BookingCode,
            booking?.TicketsCollectedAtUtc, booking?.ProductsCollectedAtUtc, products,
            order.Tickets.Select(t => new TicketStateDto(t.TicketCode, t.Status, t.CheckedInAtUtc)).ToList());
    }

    public async Task CollectAsync(PosOperator actor, string bookingCode, bool tickets)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var booking = db.OnlineBookings.Where(b => b.BookingCode == bookingCode
            && b.Order.CinemaId == actor.CinemaId && b.Order.Status == OrderStatus.Paid);
        int? orderId = await booking.Select(b => (int?)b.OrderId).SingleOrDefaultAsync();
        if (orderId is null) throw new CheckoutException("Không có đơn online đã thanh toán với mã này tại rạp.");

        // UPDATE có điều kiện cấp quyền một lần, kể cả hai quầy quét cùng lúc.
        var now = DateTime.UtcNow;
        if (tickets)
        {
            int updated = await booking.Where(b => b.TicketsCollectedAtUtc == null && b.Order.Tickets.Any()
                    && !b.Order.Tickets.Any(t => t.Status != TicketStatus.Valid))
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.TicketsCollectedAtUtc, now));
            if (updated == 0) throw new CheckoutException("Vé đã nhận hoặc đơn không có vé hợp lệ.");
            await db.Tickets.Where(t => t.OrderId == orderId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.PrintedAtUtc, now));
        }
        else
        {
            int updated = await booking.Where(b => b.ProductsCollectedAtUtc == null
                    && b.Order.Items.Any(i => i.Kind == OrderItemKind.Product))
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.ProductsCollectedAtUtc, now));
            if (updated == 0) throw new CheckoutException("Bắp nước đã nhận hoặc đơn không có bắp nước.");
            if (!await booking.AnyAsync(b => b.StockDeductedAtCheckout))
                await AdjustStockAsync(db, actor.CinemaId, orderId.Value, restore: false);
        }
        await LogAsync(actor, orderId.Value, tickets ? "TicketPickup" : "ProductPickup", now);
        await tx.CommitAsync();
    }

    internal static async Task AdjustStockAsync(AppDbContext db, int cinemaId, int orderId, bool restore)
    {
        var lines = await db.OrderItems.Where(i => i.OrderId == orderId && i.Kind == OrderItemKind.Product).ToListAsync();
        var ids = lines.Select(i => i.ProductId).ToList();
        var products = await db.Products.Include(p => p.ComboItems).Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var need = new Dictionary<int, int>();
        foreach (var line in lines)
        {
            if (line.ProductId is not int id || !products.TryGetValue(id, out var product) || line.Quantity <= 0
                || (product.IsCombo && product.ComboItems.Count == 0))
                throw new CheckoutException("Chi tiết sản phẩm của đơn không hợp lệ.");
            ProductService.AddStockRequirements(need, product, line.Quantity);
        }
        foreach (var (productId, qty) in need.OrderBy(n => n.Key))
        {
            var delta = restore ? qty : -qty;
            var changed = await db.ProductStocks.Where(s => s.CinemaId == cinemaId && s.ProductId == productId && (restore || s.Quantity >= qty))
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.Quantity, s => s.Quantity + delta));
            if (changed == 0) throw new CheckoutException("Không đủ tồn kho để giao toàn bộ bắp nước.");
        }
    }

    public async Task AuthorizeReprintAsync(PosOperator actor, string orderCode)
    {
        int? orderId = await db.Orders.Where(o => o.OrderCode == orderCode && o.CinemaId == actor.CinemaId
            && o.Status == OrderStatus.Paid && !o.Tickets.Any(t => t.Status != TicketStatus.Valid)
            && !(o.Tickets.Any() && db.OnlineBookings.Any(b => b.OrderId == o.Id && b.TicketsCollectedAtUtc == null)))
            .Select(o => (int?)o.Id).SingleOrDefaultAsync();
        if (orderId is null) throw new CheckoutException("Chỉ in lại đơn đã thanh toán với vé hợp lệ. Vé online cần được nhận lần đầu ở BOX.");
        await LogAsync(actor, orderId.Value, "Reprint", DateTime.UtcNow);
    }

    private Task LogAsync(PosOperator actor, int orderId, string action, DateTime now)
    {
        db.AuditLogs.Add(new AuditLog { OrderId = orderId, CinemaId = actor.CinemaId, EmployeeId = actor.EmployeeId,
            TerminalId = actor.TerminalId, Action = action, CreatedAtUtc = now });
        return db.SaveChangesAsync();
    }
}
