using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CinemaPOS.Api.Services;

public class SeatHoldService(AppDbContext db, IOptions<PosRules> rules, IConfiguration configuration)
{
    private readonly PosRules _rules = rules.Value;

    // ===== Sơ đồ ghế (POS-02) =====
    public async Task<SeatMapDto?> GetSeatMapAsync(int cinemaId, int showtimeId, Guid? cartId, bool online = false)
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
            : holds.TryGetValue(s.Id, out var h) ? (h.CartId == cartId
                && (h.TerminalId == SeatHold.OnlineTerminalId) == online ? SeatStatus.HeldByMe : SeatStatus.Held)
            : SeatStatus.Available)).ToList();

        DateTime? myExpiry = holds.Values.Where(h => h.CartId == cartId
                && (h.TerminalId == SeatHold.OnlineTerminalId) == online)
            .Select(h => (DateTime?)h.ExpiresAtUtc).Min();

        return new SeatMapDto(st.Id, st.Movie.Title, st.Movie.Format, st.Room.Name,
            st.StartAt + SeedData.VnOffset, (int)Math.Floor((st.StartAt - now).TotalMinutes),
            list, myExpiry);
    }

    // ===== Giữ ghế (POS-06, BR-02, BR-03, TC-04) =====
    public Task<HoldResultDto> HoldOnlineAsync(int cinemaId, HoldRequest req, DateTime sessionExpiresUtc, bool fromChat = false,
        string? ticketType = null, IReadOnlyList<int>? previousSeats = null, IReadOnlyList<int>? previousHolds = null) =>
        HoldAsync(cinemaId, SeatHold.OnlineTerminalId, 0, req, sessionExpiresUtc, fromChat, ticketType, previousSeats, previousHolds);

    public async Task<HoldResultDto> HoldAsync(int cinemaId, int terminalId, int employeeId, HoldRequest req,
        DateTime? sessionExpiresUtc = null, bool fromChat = false, string? ticketType = null, IReadOnlyList<int>? previousSeats = null, IReadOnlyList<int>? previousHolds = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var st = await LockShowtimeAsync(db, req.ShowtimeId, cinemaId);
        var now = DateTime.UtcNow;
        if (st is null) return Fail("Suất chiếu không tồn tại.");
        var online = terminalId == SeatHold.OnlineTerminalId;
        if (online ? now >= st.StartAt : now > st.StartAt.AddMinutes(_rules.StopSellingMinutesAfterStart))
            return Fail("Suất chiếu đã quá giờ bán vé.");
        if (online && sessionExpiresUtc <= now) return Fail("Phiên đã hết hạn. Vui lòng bắt đầu lại.");

        var seats = await ExpandCoupleSeatsAsync(st.RoomId, req.SeatIds);
        if (seats.Count == 0 || (online && req.SeatIds.Except(seats.Select(s => s.Id)).Any()))
            return Fail("Ghế không thuộc phòng của suất chiếu này.");
        if (seats.Any(s => s.IsBlocked)) return Fail("Có ghế đang bị khóa.");
        var seatIds = seats.Select(s => s.Id).ToList();
        var current = db.SeatHolds.Where(h => h.ShowtimeId == st.Id && h.CartId == req.CartId
            && h.TerminalId == SeatHold.OnlineTerminalId && h.ExpiresAtUtc > now);
        if (fromChat)
        {
            var held = await current.Select(h => h.SeatId).ToListAsync();
            if (previousSeats is null ? held.Except(seatIds).Any() : !held.ToHashSet().SetEquals(previousSeats))
                return Fail("Ghế đang giữ đã thay đổi. Vui lòng kiểm tra lại sơ đồ.");
        }

        var soldIds = (await db.TicketSeats
            .Where(t => t.ShowtimeId == st.Id && t.IsActive && seatIds.Contains(t.SeatId))
            .Select(t => t.SeatId).ToListAsync()).ToHashSet();
        if (soldIds.Count > 0) return Fail($"Ghế {Names(seats, soldIds)} đã bán.");

        // 1. Dọn lượt giữ đã hết hạn của các ghế này
        await db.SeatHolds
            .Where(h => h.ShowtimeId == st.Id && seatIds.Contains(h.SeatId) && h.ExpiresAtUtc <= now)
            .ExecuteDeleteAsync();

        // 2. Ghế đang có máy khác giữ → từ chối
        var existing = await db.SeatHolds
            .Where(h => h.ShowtimeId == st.Id && seatIds.Contains(h.SeatId)).ToListAsync();
        var takenByOther = existing.Where(h => h.CartId != req.CartId
            || (h.TerminalId == SeatHold.OnlineTerminalId) != online).Select(h => h.SeatId).ToHashSet();
        if (takenByOther.Count > 0)
            return Fail($"Ghế {Names(seats, takenByOther)} đang được giữ bởi lượt khác.");

        // Chỉ nhả ghế cũ trong cùng giao dịch với lượt giữ mới.
        if (fromChat && previousSeats is not null)
        {
            await current.Where(h => !seatIds.Contains(h.SeatId)).ExecuteDeleteAsync();
            if (previousHolds is { Count: > 0 })
                await db.SeatHolds.Where(h => h.CartId == req.CartId && h.ShowtimeId != st.Id
                    && h.TerminalId == SeatHold.OnlineTerminalId && previousHolds.Contains(h.Id)).ExecuteDeleteAsync();
        }

        // 3. Thêm lượt giữ cho ghế chưa giữ. Nếu máy khác vừa giữ cùng lúc, UNIQUE index báo lỗi.
        var mine = existing.Select(h => h.SeatId).ToHashSet();
        var expires = now.AddMinutes(_rules.HoldMinutes);
        if (online)
        {
            var minutes = Math.Clamp(fromChat ? configuration.GetValue("BookingChat:HoldMinutes", 7)
                : configuration.GetValue("CustomerPortal:HoldMinutes", 5), 1, 15);
            expires = new[] { now.AddMinutes(minutes), sessionExpiresUtc!.Value, st.StartAt }.Min();
        }
        foreach (var id in seatIds.Where(id => !mine.Contains(id)))
            db.SeatHolds.Add(new SeatHold
            {
                ShowtimeId = st.Id, SeatId = id, CartId = req.CartId,
                Source = fromChat ? "CHATBOT" : online ? "WEB" : "POS",
                TerminalId = terminalId, EmployeeId = employeeId, ExpiresAtUtc = expires,
                TicketTypeCode = online ? ticketType : null,
            });
        if (online && ticketType is not null)
            foreach (var hold in existing.Where(h => !takenByOther.Contains(h.SeatId))) hold.TicketTypeCode = ticketType;

        try
        {
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException)
        {
            return Fail("Ghế vừa được máy khác giữ. Vui lòng chọn ghế khác.");
        }

        return new HoldResultDto(true, $"Đã giữ ghế {Names(seats, seatIds)}.", seatIds,
            existing.Select(h => h.ExpiresAtUtc).Append(expires).Min());
    }

    /// <summary>
    /// Khách online đổi loại vé cho ghế mình đang giữ (cả cặp nếu là ghế đôi). Loại vé phải hợp lệ cho ghế và phim
    /// (OnlineTicketTypes); thời hạn giữ không đổi. Trả về false nếu ghế không còn do giỏ này giữ.
    /// </summary>
    public async Task<bool> SetOnlineTicketTypeAsync(int cinemaId, int showtimeId, Guid cartId, int seatId, string code)
    {
        var st = await db.Showtimes.Where(s => s.Id == showtimeId && s.CinemaId == cinemaId)
            .Select(s => new { s.RoomId, s.Movie.AgeRating }).FirstOrDefaultAsync();
        if (st is null) return false;
        var seats = await ExpandCoupleSeatsAsync(st.RoomId, [seatId]);
        var ids = seats.Select(s => s.Id).ToList();
        var mine = await db.SeatHolds.Where(h => h.ShowtimeId == showtimeId && h.CartId == cartId && ids.Contains(h.SeatId)
            && h.TerminalId == SeatHold.OnlineTerminalId && h.ExpiresAtUtc > DateTime.UtcNow).ToListAsync();
        if (seats.Count == 0 || mine.Count != ids.Count) return false;
        var prices = await new PricingService(db, rules).GetPriceListAsync(cinemaId, showtimeId);
        bool couple = seats[0].CoupleGroup.HasValue;
        if (prices is null || !OnlineTicketTypes.Choices(prices, couple, seats[0].SeatType, st.AgeRating).Any(c => c.Code == code)) return false;
        foreach (var hold in mine) hold.TicketTypeCode = code;
        await db.SaveChangesAsync();
        return true;
    }

    // ===== Bỏ giữ (POS-08) =====
    public async Task<int> ReleaseAsync(int cinemaId, HoldRequest req, bool online = false)
    {
        var st = await db.Showtimes.FirstOrDefaultAsync(s => s.Id == req.ShowtimeId && s.CinemaId == cinemaId);
        if (st is null) return 0;
        var seatIds = (await ExpandCoupleSeatsAsync(st.RoomId, req.SeatIds)).Select(s => s.Id).ToList();
        return await db.SeatHolds
            .Where(h => h.ShowtimeId == st.Id && h.CartId == req.CartId && seatIds.Contains(h.SeatId)
                && (h.TerminalId == SeatHold.OnlineTerminalId) == online)
            .ExecuteDeleteAsync();
    }

    // Bỏ toàn bộ ghế của giỏ (Delete All, đăng xuất — POS-09)
    public Task<int> ReleaseCartAsync(Guid cartId, bool online = false) =>
        db.SeatHolds.Where(h => h.CartId == cartId
            && (h.TerminalId == SeatHold.OnlineTerminalId) == online).ExecuteDeleteAsync();

    // Giữ khóa đến khi transaction kết thúc để việc bán và giữ ghế cùng suất không xen kẽ.
    // Khóa dòng suất chiếu trong transaction để các máy giữ ghế/thanh toán cùng suất xếp hàng (BR-02).
    // SQL Server dùng UPDLOCK/HOLDLOCK; SQLite (dùng cho kiểm thử) vốn khóa cả database khi ghi nên đọc thường.
    internal static Task<Showtime?> LockShowtimeAsync(AppDbContext db, int showtimeId, int cinemaId) =>
        db.Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer"
            ? db.Showtimes.FromSqlInterpolated(
                $"SELECT * FROM Showtimes WITH (UPDLOCK, HOLDLOCK) WHERE Id = {showtimeId} AND CinemaId = {cinemaId}")
                .AsNoTracking().SingleOrDefaultAsync()
            : db.Showtimes.AsNoTracking().SingleOrDefaultAsync(s => s.Id == showtimeId && s.CinemaId == cinemaId);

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
