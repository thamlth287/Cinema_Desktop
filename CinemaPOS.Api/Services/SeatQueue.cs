using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

public static class SeatQueue
{
    public static List<Seat> Find(IEnumerable<Seat> available, int size)
    {
        foreach (var row in available.Where(s => !s.IsBlocked).GroupBy(s => s.Row))
        {
            var seats = row.OrderBy(s => s.Number).ToList();
            for (int i = 0; i <= seats.Count - size; i++)
            {
                var block = seats.GetRange(i, size);
                if (block[^1].Number - block[0].Number == size - 1 &&
                    block.Where(s => s.CoupleGroup != null).GroupBy(s => s.CoupleGroup).All(g => g.Count() == 2))
                    return block;
            }
        }
        return [];
    }

    public static async Task Run(AppDbContext db, int minutes, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        await db.Activities.Where(a => (a.Kind == "Wait" || a.Kind == "Transfer") && a.UntilUtc <= now &&
            (a.State == "Đang chờ" || a.State == "Đang giữ"))
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.State, "Hết hạn").SetProperty(a => a.UpdatedUtc, now), ct);
        var shows = await db.Showtimes.AsNoTracking().Where(s => s.StartAt > now &&
            db.Activities.Any(a => a.Kind == "Wait" && a.State == "Đang chờ" && a.ReferenceId == s.Id))
            .Select(s => new { s.Id, s.CinemaId }).ToListAsync(ct);
        foreach (var show in shows)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var st = await SeatHoldService.LockShowtimeAsync(db, show.Id, show.CinemaId);
            now = DateTime.UtcNow;
            if (st == null || st.StartAt <= now) continue;
            await db.SeatHolds.Where(h => h.ShowtimeId == show.Id && h.ExpiresAtUtc <= now).ExecuteDeleteAsync(ct);
            var free = await db.Seats.AsNoTracking().Where(s => s.RoomId == st.RoomId &&
                !db.TicketSeats.Any(t => t.ShowtimeId == show.Id && t.IsActive && t.SeatId == s.Id) &&
                !db.SeatHolds.Any(h => h.ShowtimeId == show.Id && h.SeatId == s.Id)).ToListAsync(ct);
            var queue = await db.Activities.AsNoTracking().Where(a => a.Kind == "Wait" && a.State == "Đang chờ" && a.ReferenceId == show.Id)
                .OrderBy(a => a.CreatedUtc).ThenBy(a => a.Id).ToListAsync(ct);
            foreach (var request in queue)
            {
                var block = Find(free, request.Quantity);
                if (block.Count == 0) continue;
                var end = now.AddMinutes(Math.Clamp(minutes, 1, 15));
                if (st.StartAt < end) end = st.StartAt;
                if (await db.Activities.Where(a => a.Id == request.Id && a.State == "Đang chờ")
                    .ExecuteUpdateAsync(u => u.SetProperty(a => a.State, "Đang giữ").SetProperty(a => a.UntilUtc, end), ct) != 1) continue;
                foreach (var seat in block)
                {
                    free.Remove(seat);
                    db.SeatHolds.Add(new() { ShowtimeId = show.Id, SeatId = seat.Id, CartId = request.Token,
                        TerminalId = SeatHold.OnlineTerminalId, Source = "WAIT", ExpiresAtUtc = end });
                }
                db.Activities.Add(MemberWallet.Notice(request.MemberId,
                    $"{request.Details} · {string.Join(", ", block.Select(s => s.Row + s.Number))}. Nhận ghế ở Danh sách chờ trước {end + SeedData.VnOffset:HH:mm:ss}."));
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            db.ChangeTracker.Clear();
        }
    }
}
