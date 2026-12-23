using CinemaPOS.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public IQueryable<MemberActivity> AcceptedTransfers =>
        Activities.Where(a => a.Kind == "Transfer" && a.State == "Đã nhận");

    public IQueryable<OnlineBooking> CustomerBookings(Guid cart, int? memberId) =>
        OnlineBookings.Where(b => !AcceptedTransfers.Any(a => a.ReferenceId == b.OrderId) && (b.CustomerCartId == cart
            || (memberId != null && b.Order.MemberId == memberId)
            || (b.CustomerCartId == null && ChatMessages.Any(m => m.CartId == cart && m.DraftKey == b.Order.IdempotencyKey))));

    public IQueryable<Order> CustomerOrders(Guid cart, int? memberId)
    {
        var orders = Orders.AsNoTracking();
        if (memberId is not int id)
            return orders.Where(o => o.MemberId == null && (
                OnlineBookings.Any(b => b.OrderId == o.Id && b.CustomerCartId == cart)
                || (OnlineBookings.Any(b => b.OrderId == o.Id && b.CustomerCartId == null)
                    && ChatMessages.Any(m => m.CartId == cart && m.DraftKey == o.IdempotencyKey))));

        return orders.Where(o =>
            ((o.MemberId == id
              || (o.MemberId == null && (
                  OnlineBookings.Any(b => b.OrderId == o.Id && b.CustomerCartId == cart)
                  || (OnlineBookings.Any(b => b.OrderId == o.Id && b.CustomerCartId == null)
                      && ChatMessages.Any(m => m.CartId == cart && m.DraftKey == o.IdempotencyKey)))))
             && !AcceptedTransfers.Any(a => a.ReferenceId == o.Id))
            || AcceptedTransfers.Any(a => a.ReferenceId == o.Id && a.RecipientId == id));
    }

    /// <summary>
    /// Lấy danh sách mã đơn thuộc phiên/thành viên bằng các truy vấn nhỏ theo khóa/chỉ mục
    /// (tránh câu SQL lồng UNION ALL + EXISTS lớn gây chậm và timeout 500 trên SQL Server).
    /// </summary>
    public async Task<List<int>> CustomerOrderIdsAsync(Guid cart, int? memberId, CancellationToken ct)
    {
        var guestCandidates = await OnlineBookings.AsNoTracking()
            .Where(b => b.CustomerCartId == cart)
            .Select(b => b.OrderId).ToListAsync(ct);

        var draftKeys = await ChatMessages.AsNoTracking()
            .Where(m => m.CartId == cart && m.DraftKey != null)
            .Select(m => m.DraftKey!.Value).Distinct().ToListAsync(ct);
        if (draftKeys.Count > 0)
        {
            var legacyIds = await OnlineBookings.AsNoTracking()
                .Where(b => b.CustomerCartId == null && draftKeys.Contains(b.Order.IdempotencyKey))
                .Select(b => b.OrderId).ToListAsync(ct);
            guestCandidates.AddRange(legacyIds);
        }

        var ids = new HashSet<int>();
        if (guestCandidates.Count > 0)
        {
            var distinctGuest = guestCandidates.Distinct().ToArray();
            var guestOrders = await Orders.AsNoTracking()
                .Where(o => o.MemberId == null && distinctGuest.Contains(o.Id))
                .Select(o => o.Id).ToListAsync(ct);
            ids.UnionWith(guestOrders);
        }

        if (memberId is not int id) return ids.ToList();

        var memberOrders = await Orders.AsNoTracking()
            .Where(o => o.MemberId == id)
            .Select(o => o.Id).ToListAsync(ct);
        ids.UnionWith(memberOrders);

        if (ids.Count > 0)
        {
            var ownIds = ids.ToArray();
            var transferredOut = await AcceptedTransfers.AsNoTracking()
                .Where(a => ownIds.Contains(a.ReferenceId))
                .Select(a => a.ReferenceId).ToListAsync(ct);
            ids.ExceptWith(transferredOut);
        }

        var transferredIn = await AcceptedTransfers.AsNoTracking()
            .Where(a => a.RecipientId == id)
            .Select(a => a.ReferenceId).ToListAsync(ct);
        ids.UnionWith(transferredIn);
        return ids.ToList();
    }

    public DbSet<Region> Regions => Set<Region>();
    public DbSet<Cinema> Cinemas => Set<Cinema>();
    public IQueryable<Cinema> CustomerCinemas(bool includeDemo = false) =>
        Cinemas.AsNoTracking().Where(c => includeDemo || !c.IsDemo).OrderBy(c => c.Name);
    public DbSet<Movie> Movies => Set<Movie>();
    public DbSet<MovieReview> MovieReviews => Set<MovieReview>();
    public DbSet<AiQueryLog> AiQueryLogs => Set<AiQueryLog>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Seat> Seats => Set<Seat>();
    public DbSet<Showtime> Showtimes => Set<Showtime>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<PosTerminal> PosTerminals => Set<PosTerminal>();
    public DbSet<PosAccessGrant> PosAccessGrants => Set<PosAccessGrant>();
    public DbSet<SeatHold> SeatHolds => Set<SeatHold>();
    public DbSet<TicketType> TicketTypes => Set<TicketType>();
    public DbSet<TicketPrice> TicketPrices => Set<TicketPrice>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ComboItem> ComboItems => Set<ComboItem>();
    public DbSet<ProductStock> ProductStocks => Set<ProductStock>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketSeat> TicketSeats => Set<TicketSeat>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PosCommand> PosCommands => Set<PosCommand>();
    public DbSet<Member> Members => Set<Member>();
    public DbSet<MemberActivity> Activities => Set<MemberActivity>();
    public DbSet<MemberPointEntry> MemberPointEntries => Set<MemberPointEntry>();
    public DbSet<BenefitCode> BenefitCodes => Set<BenefitCode>();
    public DbSet<BenefitUse> BenefitUses => Set<BenefitUse>();
    public DbSet<GiftCard> GiftCards => Set<GiftCard>();

    public DbSet<OnlineBooking> OnlineBookings => Set<OnlineBooking>();
    public DbSet<BookingChatMessage> ChatMessages => Set<BookingChatMessage>();
    public DbSet<ChatSession> ChatSessions => Set<ChatSession>();
    public DbSet<MovieReviewSummary> MovieReviewSummaries => Set<MovieReviewSummary>();
    public DbSet<GiftCardSale> GiftCardSales => Set<GiftCardSale>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Refund>().Property(r => r.Amount).HasPrecision(18, 0);
        b.Entity<Refund>().Property(r => r.Status).HasMaxLength(16);
        b.Entity<Refund>().Property(r => r.Reason).HasMaxLength(500);
        b.Entity<Refund>().HasIndex(r => r.OrderId).IsUnique().HasFilter("[Status] <> 'Rejected'");
        b.Entity<Refund>().HasOne(r => r.Order).WithMany().OnDelete(DeleteBehavior.Restrict);
        b.Entity<MovieReview>().HasIndex(r => new { r.MovieId, r.MemberId }).IsUnique().HasFilter("[MemberId] IS NOT NULL");
        b.Entity<MovieReview>().HasIndex(r => new { r.MovieId, r.GuestCartId }).IsUnique().HasFilter("[GuestCartId] IS NOT NULL");
        b.Entity<MovieReview>().HasOne(r => r.Member).WithMany().OnDelete(DeleteBehavior.Cascade);
        b.Entity<MovieReview>().HasIndex(r => new { r.MovieId, r.Status });
        b.Entity<BookingChatMessage>().HasIndex(m => new { m.CartId, m.Id });
        b.Entity<Order>().Property(o => o.Channel).HasMaxLength(16).HasDefaultValue("POS");
        b.Entity<SeatHold>().Property(h => h.Source).HasMaxLength(16).HasDefaultValue("POS");
        b.Entity<SeatHold>().Property(h => h.TicketTypeCode).HasMaxLength(20);
        b.Entity<Member>().Property(m => m.PasswordHash).HasMaxLength(100);
        b.Entity<PosTerminal>().Property(t => t.AcceptingOrders).HasDefaultValue(true);
        b.Entity<MovieReviewSummary>().HasKey(s => s.MovieId);
        b.Entity<MovieReviewSummary>().HasOne(s => s.Movie).WithOne(m => m.ReviewSummary)
            .HasForeignKey<MovieReviewSummary>(s => s.MovieId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<MovieReviewSummary>().Property(s => s.OverallSummary).HasMaxLength(1000);
        b.Entity<ChatSession>().HasMany(s => s.Messages).WithOne().HasForeignKey(m => m.CartId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ChatSession>().HasIndex(s => s.MemberId);
        b.Entity<GiftCardSale>().Property(s => s.Amount).HasPrecision(18, 0);
        b.Entity<GiftCardSale>().Property(s => s.PaymentMethod).HasMaxLength(20);
        b.Entity<GiftCardSale>().Property(s => s.ProviderReference).HasMaxLength(100);
        b.Entity<GiftCardSale>().HasIndex(s => new { s.CinemaId, s.BusinessDate });
        b.Entity<GiftCardSale>().HasIndex(s => s.ProviderReference).IsUnique().HasFilter("[ProviderReference] IS NOT NULL");
        b.Entity<PosCommand>().Property(c => c.Message).HasMaxLength(300);
        b.Entity<PosCommand>().HasIndex(c => new { c.TerminalId, c.DeliveredAtUtc });
        b.Entity<AiQueryLog>().Property(l => l.Reason).HasMaxLength(300);
        b.Entity<BookingChatMessage>().HasIndex(m => m.DraftKey).IsUnique().HasFilter("[DraftKey] IS NOT NULL");
        b.Entity<Seat>().HasIndex(s => new { s.RoomId, s.Row, s.Number }).IsUnique();
        b.Entity<Showtime>().HasOne(s => s.Room).WithMany()
            .OnDelete(DeleteBehavior.Restrict);   // tránh lỗi "multiple cascade paths"

        b.Entity<Employee>().HasIndex(e => e.Code).IsUnique();
        b.Entity<Employee>().HasOne(e => e.Cinema).WithMany().HasForeignKey(e => e.CinemaId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<Employee>().HasOne(e => e.Region).WithMany().HasForeignKey(e => e.RegionId)
            .OnDelete(DeleteBehavior.Restrict);

        b.Entity<PosTerminal>().HasIndex(t => t.Code).IsUnique();

        b.Entity<PosAccessGrant>().HasOne(g => g.Employee).WithMany()
            .OnDelete(DeleteBehavior.Restrict);

        // BR-02: mỗi ghế trong 1 suất chỉ có tối đa 1 lượt giữ — database tự từ chối bản ghi trùng
        b.Entity<SeatHold>().HasOne<Showtime>().WithMany().HasForeignKey(h => h.ShowtimeId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<SeatHold>().HasOne<Seat>().WithMany().HasForeignKey(h => h.SeatId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TicketSeat>().HasOne<Showtime>().WithMany().HasForeignKey(t => t.ShowtimeId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TicketSeat>().HasOne<Seat>().WithMany().HasForeignKey(t => t.SeatId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<SeatHold>().HasIndex(h => new { h.ShowtimeId, h.SeatId }).IsUnique();
        b.Entity<SeatHold>().HasIndex(h => h.CartId);
        b.Entity<SeatHold>().HasIndex(h => h.ExpiresAtUtc);

        b.Entity<TicketType>().HasIndex(t => t.Code).IsUnique();
        b.Entity<TicketPrice>().Property(p => p.Price).HasPrecision(18, 0);   // tiền dùng decimal
        b.Entity<TicketPrice>()
            .HasIndex(p => new { p.CinemaId, p.TicketTypeId, p.SeatType, p.DayType }).IsUnique();

        b.Entity<Product>().HasIndex(p => p.Code).IsUnique();
        b.Entity<Product>().Property(p => p.Price).HasPrecision(18, 0);
        b.Entity<ProductStock>().Property(s => s.SalePrice).HasPrecision(18, 0);
        b.Entity<Product>().HasMany(p => p.ComboItems).WithOne().HasForeignKey(ci => ci.ComboId);
        b.Entity<ComboItem>().HasOne(ci => ci.Product).WithMany().HasForeignKey(ci => ci.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<ProductStock>().HasIndex(s => new { s.CinemaId, s.ProductId }).IsUnique();

        b.Entity<OnlineBooking>().HasIndex(x => x.CustomerCartId);
        b.Entity<OnlineBooking>().HasKey(x => x.OrderId);
        b.Entity<OnlineBooking>().HasOne(x => x.Order).WithOne().HasForeignKey<OnlineBooking>(x => x.OrderId);
        b.Entity<OnlineBooking>().Property(x => x.BookingCode).HasMaxLength(64);
        b.Entity<OnlineBooking>().HasIndex(x => x.BookingCode).IsUnique();
        b.Entity<AuditLog>().Property(x => x.Action).HasMaxLength(32);
        b.Entity<AuditLog>().Property(x => x.Reason).HasMaxLength(500);
        b.Entity<AuditLog>().HasIndex(x => new { x.CinemaId, x.OrderId, x.CreatedAtUtc });

        // ===== Bán hàng =====
        b.Entity<Order>().HasIndex(o => o.IdempotencyKey).IsUnique();     // chống thanh toán 2 lần (POS-18)
        b.Entity<Order>().HasIndex(o => o.OrderCode).IsUnique();
        b.Entity<Order>().HasIndex(o => new { o.CinemaId, o.BusinessDate });
        foreach (var prop in new[] { "GrossAmount", "DiscountAmount", "NetAmount", "TicketAmount", "ProductAmount" })
            b.Entity<Order>().Property(prop).HasPrecision(18, 0);
        b.Entity<Order>().HasMany(o => o.Items).WithOne().HasForeignKey(i => i.OrderId);
        b.Entity<Order>().HasMany(o => o.Payments).WithOne().HasForeignKey(p => p.OrderId);
        b.Entity<Order>().HasMany(o => o.Tickets).WithOne().HasForeignKey(t => t.OrderId);

        foreach (var prop in new[] { "UnitPrice", "Discount", "LineTotal" })
            b.Entity<OrderItem>().Property(prop).HasPrecision(18, 0);

        b.Entity<Ticket>().HasIndex(t => t.TicketCode).IsUnique();
        b.Entity<Ticket>().Property(t => t.Price).HasPrecision(18, 0);
        b.Entity<Ticket>().HasOne(t => t.OrderItem).WithMany().HasForeignKey(t => t.OrderItemId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<Ticket>().HasMany(t => t.Seats).WithOne().HasForeignKey(s => s.TicketId);

        // BR-02: mỗi ghế trong 1 suất chỉ có 1 vé còn hiệu lực
        b.Entity<TicketSeat>().HasIndex(t => new { t.ShowtimeId, t.SeatId }).IsUnique()
            .HasFilter("[IsActive] = 1");

        foreach (var prop in new[] { "Amount", "CashReceived", "ChangeAmount" })
            b.Entity<Payment>().Property(prop).HasPrecision(18, 0);

        // ===== Thành viên & ưu đãi =====
        b.Entity<Member>().HasIndex(m => m.Phone).IsUnique();
        b.Entity<Member>().HasIndex(m => m.Code).IsUnique();
        b.Entity<BenefitCode>().HasIndex(c => c.Code).IsUnique();
        foreach (var prop in new[] { "Value", "MaxDiscount", "MinOrderAmount" })
            b.Entity<BenefitCode>().Property(prop).HasPrecision(18, 2);
        b.Entity<BenefitUse>().Property(u => u.DiscountAmount).HasPrecision(18, 0);
        b.Entity<BenefitUse>().HasIndex(u => new { u.BenefitCodeId, u.BusinessDate });
        b.Entity<MemberActivity>().HasIndex(a => new { a.MemberId, a.Kind });
        b.Entity<MemberActivity>().HasIndex(a => new { a.Kind, a.State, a.ReferenceId });
        b.Entity<MemberActivity>().Property(a => a.Kind).HasMaxLength(24);
        b.Entity<MemberActivity>().Property(a => a.State).HasMaxLength(32);
        b.Entity<GiftCard>().HasIndex(g => g.Code).IsUnique();
        b.Entity<GiftCard>().Property(g => g.Balance).HasPrecision(18, 0);
        b.Entity<GiftCard>().Property(g => g.InitialValue).HasPrecision(18, 0);
    }
}
