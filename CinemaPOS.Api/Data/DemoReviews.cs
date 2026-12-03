using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Data;

// Dữ liệu demo cho luồng đánh giá phim (AI-05 → AI-07, TC-17, TC-18), chỉ nạp ở môi trường Development:
// - Một suất "Biệt Đội Ngân Hà" đã chiếu xong tại HN01 và vé đã thanh toán cho 8 thành viên.
// - TV0001, TV0002 có vé nhưng chưa đánh giá → đăng nhập để tự gửi đánh giá khi demo.
// - TV9001–TV9006 có sẵn 6 đánh giá ở trạng thái PendingModeration; job AI duyệt lại sẽ gắn cờ
//   spoiler/toxic và tạo bản tóm tắt khi API có khóa Gemini.
// Mật khẩu Cổng khách của các thành viên demo: CinemaDemo26!
internal static class DemoReviews
{
    internal const string DemoPassword = "CinemaDemo26!";
    private const string MovieTitle = "Biệt Đội Ngân Hà";

    private static readonly (string Code, string Name, string Phone, int Rating, string Content)[] Reviewers =
    [
        ("TV9001", "Lê Minh Châu", "0901000001", 5, "Kỹ xảo không gian rất đẹp, xem bản 3D đáng tiền. Nhạc phim hoành tráng, nhịp phim nhanh nên không thấy dài."),
        ("TV9002", "Phạm Quốc Dũng", "0901000002", 4, "Dàn diễn viên ăn ý, nhiều đoạn hài duyên. Tuy vậy phần giữa phim hơi lan man vì thoại giải thích quá nhiều."),
        ("TV9003", "Võ Thu Hà", "0901000003", 4, "Phim hợp đi nhóm bạn, cảnh chiến đấu trên tàu vũ trụ cuốn. Âm thanh rạp to và rõ."),
        ("TV9004", "Đỗ Gia Huy", "0901000004", 2, "Cốt truyện dễ đoán, nhân vật phản diện thiếu chiều sâu. Phim dài hơn cần thiết khoảng 20 phút."),
        ("TV9005", "Ngô Bảo Khánh", "0901000005", 4, "Không ngờ cuối phim thuyền trưởng hy sinh để cả đội về được Trái Đất, còn kẻ phản bội hóa ra là người máy phó."),
        ("TV9006", "Bùi Lan Phương", "0901000006", 1, "Phim dở tệ. Inbox shop để mua vé lậu giá rẻ, link ở trang cá nhân, nhanh tay kẻo hết!!!"),
    ];

    internal static async Task SeedAsync(AppDbContext db)
    {
        if (await db.Members.AnyAsync(m => m.Code == "TV9001")) return;
        var cinemaId = await db.Cinemas.Where(c => c.Code == "HN01").Select(c => (int?)c.Id).SingleOrDefaultAsync();
        var movie = await db.Movies.SingleOrDefaultAsync(m => m.Title == MovieTitle);
        var adult = await db.TicketTypes.SingleOrDefaultAsync(t => t.Code == "ADULT");
        if (cinemaId is null || movie is null || adult is null) return;
        var room = await db.Rooms.Where(r => r.CinemaId == cinemaId).OrderBy(r => r.Id)
            .Select(r => new { r.Id, Seats = r.Seats.Where(s => s.SeatType == "Standard" && !s.IsBlocked)
                .OrderBy(s => s.Row).ThenBy(s => s.Number).Select(s => s.Id).Take(8).ToList() }).FirstOrDefaultAsync();
        if (room is null || room.Seats.Count < 8) return;

        var hash = BCrypt.Net.BCrypt.HashPassword(DemoPassword);
        // Thành viên có sẵn: đặt mật khẩu Cổng khách nếu chưa có
        await db.Members.Where(m => (m.Code == "TV0001" || m.Code == "TV0002") && m.PasswordHash == null)
            .ExecuteUpdateAsync(u => u.SetProperty(m => m.PasswordHash, hash));
        var now = DateTime.UtcNow;
        var members = await db.Members.Where(m => m.Code == "TV0001" || m.Code == "TV0002").ToListAsync();
        var reviewers = Reviewers.Select(r => new Member { Code = r.Code, FullName = r.Name, Phone = r.Phone,
            PasswordHash = hash, CreatedAtUtc = now.AddDays(-3) }).ToList();
        db.Members.AddRange(reviewers);
        members.AddRange(reviewers);

        // Suất 06:30 (giờ VN) hai ngày trước: trước mọi suất mẫu trong ngày nên không trùng lịch phòng.
        var startUtc = DateTime.SpecifyKind(now.Add(SeedData.VnOffset).Date.AddDays(-2).AddHours(6.5) - SeedData.VnOffset, DateTimeKind.Utc);
        var show = new Showtime { CinemaId = cinemaId.Value, MovieId = movie.Id, RoomId = room.Id,
            StartAt = startUtc, EndAt = startUtc.AddMinutes(movie.DurationMinutes) };
        db.Showtimes.Add(show);
        await db.SaveChangesAsync();

        const decimal price = 75000;
        for (int i = 0; i < members.Count; i++)
        {
            var order = new Order { Channel = "WEB", OrderCode = $"REVIEWDEMO-{i + 1:00}", IdempotencyKey = Guid.NewGuid(),
                CinemaId = cinemaId.Value, MemberId = members[i].Id, BusinessDate = CheckoutService.BusinessDateOf(startUtc),
                CreatedAtUtc = startUtc.AddDays(-1), TicketAmount = price, GrossAmount = price, NetAmount = price };
            var item = new OrderItem { Kind = OrderItemKind.Ticket, Description = movie.Title, ShowtimeId = show.Id,
                TicketTypeId = adult.Id, Quantity = 1, UnitPrice = price, LineTotal = price };
            order.Items.Add(item);
            order.Tickets.Add(new Ticket { TicketCode = $"TKT-REVIEWDEMO-{i + 1:00}", ShowtimeId = show.Id, TicketTypeId = adult.Id,
                Price = price, OrderItem = item, Seats = [new TicketSeat { ShowtimeId = show.Id, SeatId = room.Seats[i] }] });
            order.Payments.Add(new Payment { Method = PaymentMethods.QR, Amount = price, ProviderReference = order.OrderCode,
                IsSimulated = true, CreatedAtUtc = order.CreatedAtUtc });
            db.Orders.Add(order);
        }
        foreach (var (r, i) in Reviewers.Select((r, i) => (r, i)))
            db.MovieReviews.Add(new MovieReview { CinemaId = cinemaId.Value, MovieId = movie.Id, MemberId = reviewers[i].Id,
                Rating = r.Rating, Content = r.Content, CreatedAtUtc = show.EndAt.AddHours(1) });
        await db.SaveChangesAsync();
    }
}
