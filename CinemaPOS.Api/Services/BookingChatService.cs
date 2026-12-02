
    private async Task<string> SearchBookingsAsync(BookingArguments a)
    {
        if (string.IsNullOrWhiteSpace(a.BookingCode)) return "Nhap ma don can tra cuu.";
        var code = a.BookingCode.Trim().ToUpperInvariant();
        var order = await db.Orders.Include(o => o.Items).ThenInclude(i => i.TicketType).Include(o => o.Tickets).ThenInclude(t => t.Seats).ThenInclude(s => s.Seat).FirstOrDefaultAsync(o => o.OrderCode == code);
        if (order == null) return "Khong tim thay don voi ma nay.";
        var showIds = order.Tickets.Select(t => t.ShowtimeId).Distinct().ToList();
        var shows = showIds.Count > 0 ? await db.Showtimes.Where(s => showIds.Contains(s.Id)).Include(s => s.Movie).ToDictionaryAsync(s => s.Id) : new();
        var seats = order.Tickets.SelectMany(t => t.Seats).Select(ts => ts.Seat).ToList();
        var show = shows.Values.FirstOrDefault();
        var fnb = order.Items.Where(i => i.Kind == OrderItemKind.Product).Select(i => $"{i.Quantity} x {i.Description}");
        var stTxt = show != null ? $"{show.StartAt:dd/MM HH:mm} - {show.Movie.Title}" : "chua co suat";
        return $"Don #{order.OrderCode} · {stTxt} · Ghe: {string.Join(", ", seats.Select(s => $"{s.Row}{s.Number}"))} · Tong: {order.NetAmount:N0} VND · Trang thai: {order.Status}." + (fnb.Any() ? "
F&B: " + string.Join(", ", fnb) : "");
    }

    private async Task<string> CancelHoldAsync(Guid cart)
    {
        var released = await holds.ReleaseCartAsync(cart, online: true);
        return released > 0 ? $"Da huy ghe cho {released} ve tren phien nay." : "Khong co ghe nao dang giu tren phien nay.";
    }
}
