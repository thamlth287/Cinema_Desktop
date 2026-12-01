using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Data;

internal static class DemoOnlineBooking
{
    // Đơn mẫu đã thanh toán cho môi trường Development.
    internal static async Task SeedAsync(AppDbContext db)
    {
        const string bookingCode = "ONLINE-HN01-01";
        if (await db.OnlineBookings.AnyAsync(b => b.BookingCode == bookingCode)) return;

        var cinemaId = await db.Cinemas.Where(c => c.Code == "HN01").Select(c => (int?)c.Id).SingleOrDefaultAsync();
        var adult = await db.TicketTypes.SingleOrDefaultAsync(t => t.Code == "ADULT");
        var combo = await db.Products.SingleOrDefaultAsync(p => p.Code == "COMBO-SOLO");
        if (cinemaId is null || adult is null || combo is null) return;
        var now = DateTime.UtcNow;
        var slot = await (from show in db.Showtimes
                          join seat in db.Seats on show.RoomId equals seat.RoomId
                          where show.CinemaId == cinemaId && seat.SeatType == "Standard" && !seat.IsBlocked
                              && !db.TicketSeats.Any(t => t.ShowtimeId == show.Id && t.SeatId == seat.Id && t.IsActive)
                              && !db.SeatHolds.Any(h => h.ShowtimeId == show.Id && h.SeatId == seat.Id && h.ExpiresAtUtc > now)
                          orderby show.StartAt < now, show.StartAt, seat.Id
                          select new { ShowId = show.Id, SeatId = seat.Id, show.Movie.Title }).FirstOrDefaultAsync();
        if (slot is null) return;
        const decimal ticketPrice = 75000; // Giá đã trả trên đơn mẫu
        var order = new Order
        {
            Channel = "WEB",
            OrderCode = "WEB-HN01-01", IdempotencyKey = Guid.NewGuid(), CinemaId = cinemaId.Value,
            BusinessDate = CheckoutService.BusinessDateOf(now), CreatedAtUtc = now,
            TicketAmount = ticketPrice, ProductAmount = combo.Price,
            GrossAmount = ticketPrice + combo.Price, NetAmount = ticketPrice + combo.Price
        };
        var item = new OrderItem { Kind = OrderItemKind.Ticket, Description = slot.Title, ShowtimeId = slot.ShowId,
            TicketTypeId = adult.Id, Quantity = 1, UnitPrice = ticketPrice, LineTotal = ticketPrice };
        order.Items.Add(item);
        order.Items.Add(new OrderItem { Kind = OrderItemKind.Product, ProductId = combo.Id, Description = combo.Name,
            Quantity = 1, UnitPrice = combo.Price, LineTotal = combo.Price });
        order.Tickets.Add(new Ticket { TicketCode = "TKT-HN01-01", ShowtimeId = slot.ShowId, TicketTypeId = adult.Id,
            Price = ticketPrice, OrderItem = item, Seats = [new TicketSeat { ShowtimeId = slot.ShowId, SeatId = slot.SeatId }] });
        order.Payments.Add(new Payment { Method = PaymentMethods.QR, Amount = order.NetAmount, ProviderReference = bookingCode,
            IsSimulated = true, CreatedAtUtc = now });
        db.OnlineBookings.Add(new OnlineBooking { BookingCode = bookingCode, Order = order });
        await db.SaveChangesAsync();
    }
}
