using System.Security.Cryptography;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

// Lỗi nghiệp vụ khi chốt đơn → controller trả 409 kèm thông báo
public class CheckoutException(string message) : Exception(message);

// POS-16, POS-17, POS-18: kiểm tra giỏ, tính lại giá, nhận thanh toán, phát hành vé
public class CheckoutService(AppDbContext db, PricingService pricing, BenefitService benefits, IConfiguration? settings = null)
{
    public Task<CheckoutResultDto> CheckoutAsync(int cinemaId, int terminalId, int employeeId, CheckoutRequest req) =>
        CheckoutAsync(cinemaId, terminalId, employeeId, req, online: false);

    public Task<CheckoutResultDto> CheckoutOnlineAsync(int cinemaId, CheckoutRequest req, bool fromChat = false) =>
        CheckoutAsync(cinemaId, SeatHold.OnlineTerminalId, 0, req, online: true, fromChat: fromChat);

    private async Task<CheckoutResultDto> CheckoutAsync(int cinemaId, int terminalId, int employeeId,
        CheckoutRequest req, bool online, bool fromChat = false)
    {
        // 1. Đã có đơn với IdempotencyKey này → trả lại đơn cũ, KHÔNG thu tiền lần 2
        if (await FindByKeyAsync(cinemaId, req.IdempotencyKey) is { } existing) return existing;

        if (req.Tickets.Count == 0 && req.Products.Count == 0)
            throw new CheckoutException("Giỏ hàng trống.");

        var now = DateTime.UtcNow;
        var order = new Order
        {
            OrderCode = NewCode(10),
            IdempotencyKey = req.IdempotencyKey,
            Channel = fromChat ? "ONLINE_CHATBOT" : online ? "WEB" : "POS",
            CinemaId = cinemaId, TerminalId = online ? null : terminalId, EmployeeId = online ? null : employeeId,
            BusinessDate = BusinessDateOf(now),
            CreatedAtUtc = now,
        };

        // 2. Vé: kiểm tra ghế đang được giỏ này giữ, loại vé hợp ghế, tính lại giá từ bảng giá
        var allSeatIds = new List<(int ShowtimeId, int SeatId)>();
        foreach (var group in req.Tickets.GroupBy(t => t.ShowtimeId))
        {
            var st = await db.Showtimes.Include(s => s.Movie).Include(s => s.Room)
                .FirstOrDefaultAsync(s => s.Id == group.Key && s.CinemaId == cinemaId)
                ?? throw new CheckoutException("Suất chiếu không tồn tại.");
            var prices = await pricing.GetPriceListAsync(cinemaId, st.Id)
                ?? throw new CheckoutException("Không có bảng giá cho suất chiếu.");

            var seatIds = group.SelectMany(t => t.SeatIds).ToList();
            if (seatIds.Count != seatIds.Distinct().Count()) throw new CheckoutException("Một ghế xuất hiện 2 lần trong giỏ.");
            var seats = await db.Seats.Where(s => s.RoomId == st.RoomId && seatIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id);
            var held = await db.SeatHolds
                .Where(h => h.ShowtimeId == st.Id && h.CartId == req.CartId && h.ExpiresAtUtc > now
                    && (h.TerminalId == SeatHold.OnlineTerminalId) == online)
                .Select(h => h.SeatId).ToListAsync();

            foreach (var line in group)
            {
                var type = prices.TicketTypes.FirstOrDefault(t => t.Id == line.TicketTypeId)
                    ?? throw new CheckoutException("Loại vé không hợp lệ.");
                var lineSeats = line.SeatIds.Select(id => seats.GetValueOrDefault(id)
                    ?? throw new CheckoutException("Ghế không thuộc phòng chiếu.")).ToList();
                var label = string.Join("-", lineSeats.OrderBy(s => s.Number).Select(s => $"{s.Row}{s.Number}"));

                if (line.SeatIds.Any(id => !held.Contains(id)) || (online && lineSeats.Any(s => s.IsBlocked)))
                    throw new CheckoutException($"Ghế {label} đã hết thời gian giữ. Vui lòng chọn lại.");

                // BR-03: vé đôi đúng 2 ghế cùng cặp; vé thường đúng 1 ghế không phải ghế đôi
                if (type.IsCouple)
                {
                    if (lineSeats.Count != 2 || lineSeats.Any(s => s.SeatType != "Couple")
                        || lineSeats[0].CoupleGroup != lineSeats[1].CoupleGroup)
                        throw new CheckoutException($"Vé {type.Name} phải gồm đúng 1 cặp ghế đôi ({label}).");
                }
                else if (lineSeats.Count != 1 || lineSeats[0].SeatType == "Couple")
                    throw new CheckoutException($"Vé {type.Name} không áp dụng cho ghế {label}.");

                var price = prices.Prices.FirstOrDefault(p => p.TicketTypeId == type.Id && p.SeatType == lineSeats[0].SeatType)?.Price
                    ?? throw new CheckoutException($"Chưa có giá {type.Name} cho ghế {lineSeats[0].SeatType}.");

                var item = new OrderItem
                {
                    Kind = OrderItemKind.Ticket,
                    Description = $"{st.Movie.Title} ({st.Movie.Format}) {(st.StartAt + SeedData.VnOffset):HH:mm dd/MM} · {st.Room.Name} · {type.Name} · {label}",
                    ShowtimeId = st.Id, TicketTypeId = type.Id,
                    Quantity = 1, UnitPrice = price, LineTotal = price,
                };
                order.Items.Add(item);
                var ticket = new Ticket { ShowtimeId = st.Id, TicketTypeId = type.Id, Price = price, TicketCode = NewCode(8), OrderItem = item };
                foreach (var s in lineSeats)
                {
                    ticket.Seats.Add(new TicketSeat { ShowtimeId = st.Id, SeatId = s.Id });
                    allSeatIds.Add((st.Id, s.Id));
                }
                order.Tickets.Add(ticket);
            }
        }

        // 3. Bắp nước: giá lấy từ DB; gom số lượng cần trừ kho (combo → từng thành phần)
        var need = new Dictionary<int, int>();
        var catalog = req.Products.Count == 0 ? [] : await new ProductService(db).LoadCatalogAsync(cinemaId);
        foreach (var line in req.Products.Where(p => p.Quantity > 0))
        {
            var p = catalog.FirstOrDefault(x => x.Product.Id == line.ProductId && x.Product.IsActive && (!online || x.Product.IsCombo)).Product
                ?? throw new CheckoutException("Sản phẩm không còn bán.");
            order.Items.Add(new OrderItem
            {
                Kind = OrderItemKind.Product, Description = p.Name, ProductId = p.Id,
                Quantity = line.Quantity, UnitPrice = p.Price, LineTotal = p.Price * line.Quantity,
            });
            ProductService.AddStockRequirements(need, p, line.Quantity);
        }

        // 4. Thành viên (tích điểm sau khi Paid)
        Member? member = null;
        if (req.MemberId is int memberId)
        {
            member = await db.Members.FindAsync(memberId) ?? throw new CheckoutException("Thành viên không tồn tại.");
            order.MemberId = member.Id;
        }

        // 5. Mã ưu đãi: tối đa 1 mã / đơn; API tự kiểm tra lại và tính tiền giảm (BR-07)
        BenefitCode? benefit = null;
        if (!string.IsNullOrWhiteSpace(req.BenefitCode))
        {
            try
            {
                benefit = await benefits.ValidateAsync(req.BenefitCode, employeeId, order.BusinessDate);
                var priced = order.Items.Select(i => new PricedLine(i.Kind, i.TicketTypeId, i.ProductId, i.Quantity, i.UnitPrice)).ToList();
                var (discount, targets, _) = benefits.Calculate(benefit, priced);
                var perLine = BenefitService.Allocate(discount, priced, targets);
                for (int i = 0; i < order.Items.Count; i++)
                {
                    order.Items[i].Discount = perLine[i];
                    order.Items[i].LineTotal = order.Items[i].UnitPrice * order.Items[i].Quantity - perLine[i];
                }
                order.BenefitCodeId = benefit.Id;
            }
            catch (BenefitException ex) { throw new CheckoutException(ex.Message); }
        }

        // 6. Tổng tiền: doanh thu vé / F&B đã trừ phần giảm phân bổ cho từng dòng
        order.TicketAmount = order.Items.Where(i => i.Kind == OrderItemKind.Ticket).Sum(i => i.LineTotal);
        order.ProductAmount = order.Items.Where(i => i.Kind == OrderItemKind.Product).Sum(i => i.LineTotal);
        order.DiscountAmount = order.Items.Sum(i => i.Discount);
        order.GrossAmount = order.Items.Sum(i => i.UnitPrice * i.Quantity);
        order.NetAmount = order.GrossAmount - order.DiscountAmount;

        // 7. Thanh toán: tổng các khoản phải đúng bằng số tiền phải thu (POS-16)
        if (req.Payments.Count == 0 && order.NetAmount > 0) throw new CheckoutException("Chưa chọn hình thức thanh toán.");
        if (req.Payments.Count(p => p.Method == PaymentMethods.Cash) > 1) throw new CheckoutException("Chỉ nhận 1 khoản tiền mặt.");
        var giftCards = new List<(string Code, decimal Amount)>();
        if (req.Payments.Sum(p => p.Amount) != order.NetAmount)
            throw new CheckoutException($"Số tiền thanh toán ({req.Payments.Sum(p => p.Amount):N0}) khác số phải thu ({order.NetAmount:N0}).");
        foreach (var p in req.Payments)
        {
            if (p.Amount <= 0) throw new CheckoutException("Số tiền thanh toán phải lớn hơn 0.");
            var payment = new Payment { Method = p.Method, Amount = p.Amount, CreatedAtUtc = now };
            switch (p.Method)
            {
                case PaymentMethods.Cash:
                    var received = p.CashReceived ?? p.Amount;
                    if (received < p.Amount) throw new CheckoutException("Tiền khách đưa chưa đủ.");
                    payment.CashReceived = received;
                    payment.ChangeAmount = received - p.Amount;
                    break;
                case PaymentMethods.QR:
                case PaymentMethods.Credit:
                    // MVP: chỉ chấp nhận khi app đã nhận "callback thành công" mô phỏng và có mã tham chiếu
                    if (string.IsNullOrWhiteSpace(p.ProviderReference))
                        throw new CheckoutException($"Thanh toán {p.Method} chưa được xác nhận thành công.");
                    payment.ProviderReference = p.ProviderReference;
                    payment.IsSimulated = true;
                    break;
                case PaymentMethods.GiftCard:
                    // Trừ số dư thật sự ở bước 8 (trong transaction); không trừ vượt số dư
                    if (string.IsNullOrWhiteSpace(p.ProviderReference)) throw new CheckoutException("Thiếu mã Gift Card.");
                    payment.ProviderReference = p.ProviderReference.Trim().ToUpper();
                    giftCards.Add((payment.ProviderReference, p.Amount));
                    break;
                default:
                    throw new CheckoutException($"Hình thức {p.Method} chưa hỗ trợ.");
            }
            order.Payments.Add(payment);
        }

        // 8. Ghi tất cả trong 1 transaction: trừ thẻ, trừ lượt mã, trừ kho, bỏ giữ ghế, lưu đơn + vé, cộng điểm (POS-17)
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            foreach (var showtimeId in allSeatIds.Select(x => x.ShowtimeId).Distinct().Order())
            {
                var showtime = await SeatHoldService.LockShowtimeAsync(db, showtimeId, cinemaId);
                if (showtime is null)
                    throw new CheckoutException("Suất chiếu không tồn tại.");
            }

            if (allSeatIds.Count > 0 && await FindByKeyAsync(cinemaId, req.IdempotencyKey) is { } completed)
                return completed;

            foreach (var (code, amount) in giftCards)
            {
                if (code.StartsWith("GC-", StringComparison.OrdinalIgnoreCase) &&
                    (!online || member is null || !await db.Activities.AnyAsync(a => a.Kind == "Gift" && a.State == "Đã kích hoạt"
                        && a.RecipientId == member.Id && db.GiftCards.Any(g => g.Id == a.ReferenceId && g.Code == code))))
                    throw new CheckoutException("Thẻ không thuộc tài khoản này.");
                // Chỉ trừ khi thẻ còn hiệu lực và đủ số dư; 0 dòng = không đủ
                var rows = await db.GiftCards
                    .Where(g => g.Code == code && g.IsActive && g.Balance >= amount
                                && (g.ExpiresAtUtc == null || g.ExpiresAtUtc > now))
                    .ExecuteUpdateAsync(g => g.SetProperty(x => x.Balance, x => x.Balance - amount));
                if (rows == 0) throw new CheckoutException($"Gift Card {code} không hợp lệ hoặc không đủ số dư.");
            }

            if (benefit is not null)
            {
                // Tăng lượt dùng có điều kiện → 2 máy dùng cùng 1 mã 1 lượt thì chỉ 1 máy thành công
                var rows = await db.BenefitCodes
                    .Where(b => b.Id == benefit.Id && (b.MaxUses == null || b.UsedCount < b.MaxUses))
                    .ExecuteUpdateAsync(b => b.SetProperty(x => x.UsedCount, x => x.UsedCount + 1));
                if (rows == 0) throw new CheckoutException($"Mã {benefit.Code} vừa được dùng hết lượt.");
                // UPDATE ở trên giữ khóa trên mã đến khi ghi xong BenefitUses.
                if (benefit.MaxUsesPerDay is int limit && await db.BenefitUses.CountAsync(u =>
                    u.BenefitCodeId == benefit.Id && u.BusinessDate == order.BusinessDate) >= limit)
                    throw new CheckoutException($"Mã {benefit.Code} đã hết lượt hôm nay.");
            }

            foreach (var (productId, qty) in need.OrderBy(n => n.Key))
            {
                if (code.StartsWith("GC-", StringComparison.OrdinalIgnoreCase) &&
                    (!online || member is null || !await db.Activities.AnyAsync(a => a.Kind == "Gift" && a.State == "Đã kích hoạt"
                        && a.RecipientId == member.Id && db.GiftCards.Any(g => g.Id == a.ReferenceId && g.Code == code))))
                    throw new CheckoutException("Thẻ không thuộc tài khoản này.");
                // Chỉ trừ khi còn đủ hàng; 0 dòng bị cập nhật = không đủ hàng
                var rows = await db.ProductStocks
                    .Where(s => s.CinemaId == cinemaId && s.ProductId == productId && s.Quantity >= qty)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Quantity, x => x.Quantity - qty));
                if (rows == 0)
                {
                    var name = await db.Products.Where(x => x.Id == productId).Select(x => x.Name).FirstAsync();
                    throw new CheckoutException($"{name} không còn đủ hàng.");
                }
            }

            foreach (var g in allSeatIds.GroupBy(x => x.ShowtimeId))
            {
                var ids = g.Select(x => x.SeatId).ToList();
                var checkoutAt = DateTime.UtcNow;
                var released = await db.SeatHolds.Where(h => h.ShowtimeId == g.Key && h.CartId == req.CartId
                        && ids.Contains(h.SeatId) && (h.TerminalId == SeatHold.OnlineTerminalId) == online
                        && h.ExpiresAtUtc > checkoutAt)
                    .ExecuteDeleteAsync();
                if (released != ids.Count)
                    throw new CheckoutException("Ghế đã hết thời gian giữ. Vui lòng chọn lại.");
            }

            if (online)
                db.OnlineBookings.Add(new OnlineBooking
                {
                    CustomerCartId = req.CartId, BookingCode = "WEB-" + NewCode(20), Order = order, StockDeductedAtCheckout = true,
                });
            else
                db.Orders.Add(order);
            await db.SaveChangesAsync();   // UNIQUE trên TicketSeats chặn bán trùng ghế

            if (benefit is not null)
                db.BenefitUses.Add(new BenefitUse
                {
                    BenefitCodeId = benefit.Id, OrderId = order.Id, MemberId = order.MemberId, EmployeeId = employeeId,
                    BusinessDate = order.BusinessDate, DiscountAmount = order.DiscountAmount, UsedAtUtc = now,
                });

            // Tích điểm: 1 điểm / 10.000 đ thanh toán sau giảm giá
            if (member is not null)
            {
                var spend = await MemberWallet.Spend(db, member.Id, now);
                var tier = MemberWallet.Tier(spend, settings);
                var pts = (int)Math.Floor(order.NetAmount * tier.Factor / 10000m);
                db.Activities.Add(MemberWallet.Notice(member.Id, $"Đã thanh toán {order.OrderCode} · {order.NetAmount:N0} đ · +{pts} điểm"));
                if (tier.Name != MemberWallet.Tier(spend - order.NetAmount, settings).Name)
                    db.Activities.Add(MemberWallet.Notice(member.Id, $"Bạn đã lên hạng {tier.Name}."));
                if (pts > 0)
                {
                    db.MemberPointEntries.Add(new MemberPointEntry
                    {
                        MemberId = member.Id, OrderId = order.Id, Points = pts,
                        Reason = $"Mua hàng đơn {order.OrderCode}", CreatedAtUtc = now,
                    });
                    await db.Members.Where(m => m.Id == member.Id)
                        .ExecuteUpdateAsync(m => m.SetProperty(x => x.Points, x => x.Points + pts));
                }
            }
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException)
        {
            await tx.RollbackAsync();
            db.ChangeTracker.Clear();
            // Cùng IdempotencyKey vừa được ghi bởi yêu cầu khác → trả đơn đó
            if (await FindByKeyAsync(cinemaId, req.IdempotencyKey) is { } again) return again;
            throw new CheckoutException("Có ghế vừa được bán ở máy khác. Vui lòng kiểm tra lại giỏ.");
        }

        return (await FindByKeyAsync(cinemaId, req.IdempotencyKey))!;
    }

    // POS-18: tra cứu theo IdempotencyKey trước khi thử lại
    public async Task<CheckoutResultDto?> FindByKeyAsync(int cinemaId, Guid key)
    {
        var o = await db.Orders.AsNoTracking()
            .Include(x => x.Items).Include(x => x.Payments).Include(x => x.Tickets).ThenInclude(t => t.Seats)
            .FirstOrDefaultAsync(x => x.IdempotencyKey == key && x.CinemaId == cinemaId);
        return o is null ? null : await ToResultAsync(o);
    }

    internal async Task<CheckoutResultDto> ToResultAsync(Order o)
    {
        var cinema = await db.Cinemas.FindAsync(o.CinemaId);
        var terminal = o.TerminalId is int tid ? await db.PosTerminals.FindAsync(tid) : null;
        var emp = o.EmployeeId is int eid ? await db.Employees.FindAsync(eid) : null;

        var showtimeIds = o.Tickets.Select(t => t.ShowtimeId).Distinct().ToList();
        var shows = await db.Showtimes.Include(s => s.Movie).Include(s => s.Room)
            .Where(s => showtimeIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        var seatIds = o.Tickets.SelectMany(t => t.Seats).Select(s => s.SeatId).ToList();
        var seats = await db.Seats.Where(s => seatIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        var types = await db.TicketTypes.ToDictionaryAsync(t => t.Id, t => t.Name);

        var tickets = o.Tickets.Select(t =>
        {
            var st = shows[t.ShowtimeId];
            var label = string.Join("-", t.Seats.Select(s => seats[s.SeatId]).OrderBy(s => s.Number).Select(s => $"{s.Row}{s.Number}"));
            return new IssuedTicketDto(t.TicketCode, st.Movie.Title, st.Movie.Format, st.Room.Name,
                st.StartAt + SeedData.VnOffset, label, types[t.TicketTypeId], t.Price);
        }).ToList();

        var cash = o.Payments.Where(p => p.Method == PaymentMethods.Cash).ToList();
        var member = o.MemberId is int mid ? await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mid) : null;
        var earned = o.MemberId is null ? 0
            : await db.MemberPointEntries.Where(e => e.OrderId == o.Id).SumAsync(e => e.Points);
        var benefitName = o.BenefitCodeId is int bid
            ? await db.BenefitCodes.Where(b => b.Id == bid).Select(b => b.Code + " · " + b.Name).FirstOrDefaultAsync()
            : null;
        return new CheckoutResultDto(
            o.Id, o.OrderCode, o.CreatedAtUtc + SeedData.VnOffset,
            cinema?.Name ?? "", terminal?.Code ?? "Online", emp?.FullName ?? "—",
            o.GrossAmount, o.DiscountAmount, o.NetAmount,
            cash.Sum(p => p.CashReceived ?? 0), cash.Sum(p => p.ChangeAmount ?? 0),
            tickets,
            o.Items.Select(i => new ReceiptLineDto(i.Description, i.Quantity, i.UnitPrice, i.LineTotal)).ToList(),
            o.Payments.Select(p => new PaymentLineDto(p.Method, p.Amount, p.ProviderReference)).ToList(),
            o.Payments.Any(p => p.IsSimulated),
            member?.FullName, earned, member?.Points ?? 0, benefitName);
    }

    public static int PointsFor(decimal netAmount) => (int)Math.Floor(netAmount / 10000);

    // Ngày nghiệp vụ: 06:00 hôm nay → 05:59 hôm sau (giờ VN), để suất khuya tính vào ngày trước
    public static DateOnly BusinessDateOf(DateTime utc) =>
        DateOnly.FromDateTime(utc + SeedData.VnOffset - TimeSpan.FromHours(6));

    // Mã ngẫu nhiên dễ đọc (bỏ ký tự dễ nhầm 0/O, 1/I)
    private static string NewCode(int length)
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        return string.Create(length, chars, (span, c) =>
        {
            for (int i = 0; i < span.Length; i++) span[i] = c[RandomNumberGenerator.GetInt32(c.Length)];
        });
    }
}
