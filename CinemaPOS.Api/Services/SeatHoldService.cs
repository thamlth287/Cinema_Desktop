using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CinemaPOS.Api.Services;

public class SeatHoldService(AppDbContext db, IOptions<PosRules> rules)
{
    private readonly PosRules _rules = rules.Value;

    // ===== Sơ đồ ghế (POS-02) =====
    public async Task<SeatMapDto?> GetSeatMapAsync(int cinemaId, int showtimeId, Guid? cartId)
    {
        var st = await db.Showtimes
            .Include(s => s.Movie).Include(s => s.Room)
            .FirstOrDefaultAsync(s => s.Id == showtimeId && s.CinemaId == cinemaId);
        if (st is null) return null;

        var now = DateTime.UtcNow;
        var seats = await db.Seats.Where(s => s.RoomId == st.RoomId)
            .OrderBy(s => s.Row).ThenBy(s => s.Number).ToListAsync();
        var holds = await db.SeatHolds
            .Where(h => h.ShowtimeId == showtimeId && h.ExpiresAtUtc > now)
            .ToDictionaryAsync(h => h.SeatId);

        var sold = (await db.TicketSeats
            .Where(t => t.ShowtimeId == showtimeId && t.IsActive)
            .Select(t => t.SeatId).ToListAsync()).ToHashSet();

        var list = seats.Select(s => new SeatDto(s.Id, s.Row, s.Number, s.SeatType, s.CoupleGroup,
            s.IsBlocked ? SeatStatus.Blocked
            : sold.Contains(s.Id) ? SeatStatus.Sold
            : holds.TryGetValue(s.Id, out var h) ? (h.CartId == cartId ? SeatStatus.HeldByMe : SeatStatus.Held)
            : SeatStatus.Available)).ToList();

        DateTime? myExpiry = holds.Values.Where(h => h.CartId == cartId)
            .Select(h => (DateTime?)h.ExpiresAtUtc).Min();

        return new SeatMapDto(st.Id, st.Movie.Title, st.Movie.Format, st.Room.Name,
            st.StartAt + SeedData.VnOffset, (int)Math.Floor((st.StartAt - now).TotalMinutes),
            list, myExpiry);
    }

    // ===== Giữ ghế (POS-06, BR-02, BR-03, TC-04) =====
    public async Task<HoldResultDto> HoldAsync(int cinemaId, int terminalId, int employeeId, HoldRequest req)
    {
        var now = DateTime.UtcNow;
        var st = await db.Showtimes.FirstOrDefaultAsync(s => s.Id == req.ShowtimeId && s.CinemaId == cinemaId);
        if (st is null) return Fail("Suất chiếu không tồn tại.");
        if (now > st.StartAt.AddMinutes(_rules.StopSellingMinutesAfterStart))
            return Fail("Suất chiếu đã quá giờ bán vé.");

        var seats = await ExpandCoupleSeatsAsync(st.RoomId, req.SeatIds);
        if (seats.Count == 0) return Fail("Ghế không thuộc phòng của suất chiếu này.");
        if (seats.Any(s => s.IsBlocked)) return Fail("Có ghế đang bị khóa.");
        var seatIds = seats.Select(s => s.Id).ToList();

        var soldIds = (await db.TicketSeats
            .Where(t => t.ShowtimeId == st.Id && t.IsActive && seatIds.Contains(t.SeatId))
            .Select(t => t.SeatId).ToListAsync()).ToHashSet();
        if (soldIds.Count > 0) return Fail($"Ghế {Names(seats, soldIds)} đã bán.");

        await using var tx = await db.Database.BeginTransactionAsync();

        // 1. Dọn lượt giữ đã hết hạn của các ghế này
        await db.SeatHolds
            .Where(h => h.ShowtimeId == st.Id && seatIds.Contains(h.SeatId) && h.ExpiresAtUtc <= now)
            .ExecuteDeleteAsync();

        // 2. Ghế đang có máy khác giữ → từ chối
        var existing = await db.SeatHolds
            .Where(h => h.ShowtimeId == st.Id && seatIds.Contains(h.SeatId)).ToListAsync();
        var takenByOther = existing.Where(h => h.CartId != req.CartId).Select(h => h.SeatId).ToHashSet();
        if (takenByOther.Count > 0)
            return Fail($"Ghế {Names(seats, takenByOther)} đang được máy khác giữ.");

        // 3. Thêm lượt giữ cho ghế chưa giữ. Nếu máy khác vừa giữ cùng lúc, UNIQUE index báo lỗi.
        var mine = existing.Select(h => h.SeatId).ToHashSet();
        var expires = now.AddMinutes(_rules.HoldMinutes);
        foreach (var id in seatIds.Where(id => !mine.Contains(id)))
            db.SeatHolds.Add(new SeatHold
            {
                ShowtimeId = st.Id, SeatId = id, CartId = req.CartId,
                TerminalId = terminalId, EmployeeId = employeeId, ExpiresAtUtc = expires,
            });

        try
        {
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException)
        {
            return Fail("Ghế vừa được máy khác giữ. Vui lòng chọn ghế khác.");
        }

        return new HoldResultDto(true, $"Đã giữ ghế {Names(seats, seatIds)}.", seatIds, expires);
    }

    // ===== Bỏ giữ (POS-08) =====
    public async Task<int> ReleaseAsync(int cinemaId, HoldRequest req)
    {
        var st = await db.Showtimes.FirstOrDefaultAsync(s => s.Id == req.ShowtimeId && s.CinemaId == cinemaId);
        if (st is null) return 0;
        var seatIds = (await ExpandCoupleSeatsAsync(st.RoomId, req.SeatIds)).Select(s => s.Id).ToList();
        return await db.SeatHolds
            .Where(h => h.ShowtimeId == st.Id && h.CartId == req.CartId && seatIds.Contains(h.SeatId))
            .ExecuteDeleteAsync();
    }

    // Bỏ toàn bộ ghế của giỏ (Delete All, đăng xuất — POS-09)
    public Task<int> ReleaseCartAsync(Guid cartId) =>
        db.SeatHolds.Where(h => h.CartId == cartId).ExecuteDeleteAsync();

    // BR-03: chọn 1 ghế đôi thì luôn lấy đủ cả cặp
    private async Task<List<Seat>> ExpandCoupleSeatsAsync(int roomId, List<int> seatIds)
    {
        var seats = await db.Seats.Where(s => s.RoomId == roomId && seatIds.Contains(s.Id)).ToListAsync();
        var groups = seats.Where(s => s.CoupleGroup != null).Select(s => s.CoupleGroup).Distinct().ToList();
        if (groups.Count == 0) return seats;

        var partners = await db.Seats
            .Where(s => s.RoomId == roomId && groups.Contains(s.CoupleGroup)).ToListAsync();
        return seats.Concat(partners).DistinctBy(s => s.Id).ToList();
    }

    private static string Names(IEnumerable<Seat> seats, IEnumerable<int> ids)
    {
        var set = ids.ToHashSet();
        return string.Join(", ", seats.Where(s => set.Contains(s.Id))
            .OrderBy(s => s.Row).ThenBy(s => s.Number).Select(s => $"{s.Row}{s.Number}"));
    }

    private static HoldResultDto Fail(string msg) => new(false, msg, [], null);
}
