using System.Data;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Controllers;

[ApiController, Route("khach/api/app/thanh-vien"), EnableRateLimiting("CustomerApp")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class MemberServicesController(AppDbContext db, IConfiguration settings, IWebHostEnvironment env) : ControllerBase
{
    private static readonly Dictionary<int, int> Rewards = new() { [50] = 10000, [100] = 25000, [200] = 60000 };
    private int[] Values => settings.GetSection("Membership:GiftValues").Get<int[]>() ?? [];
    private static string Code() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    private static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim().ToUpperInvariant())));
    private static string Local(DateTime? time) => time is DateTime t ? (t + SeedData.VnOffset).ToString("dd/MM/yyyy HH:mm") : "";
    private static void Require(bool valid, string message)
    {
        if (!valid) throw new CheckoutException(message);
    }

    [HttpGet("chua-doc")]
    public async Task<IActionResult> Unread(CancellationToken ct)
    {
        var user = await ChatConversationService.ReadCustomerAsync(HttpContext);
        if (user?.MemberId is not int id) return Unauthorized();
        return Ok(await db.Activities.CountAsync(a => a.MemberId == id && a.Kind == "Notice" && a.State == "Chưa đọc", ct));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Process(MemberAction input, CancellationToken ct)
    {
        var user = await ChatConversationService.ReadCustomerAsync(HttpContext);
        if (user?.MemberId is not int id) return Unauthorized(new AppMessageDto("Vui lòng đăng nhập lại."));
        if (new[] { input.Text, input.Contact, input.Name, input.Address, input.Tax, input.Category }.Any(v => v == null || v.Length > 1500))
            return BadRequest(new AppMessageDto("Thông tin không hợp lệ."));
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var member = await db.Members.SingleAsync(m => m.Id == id, ct);
            var now = DateTime.UtcNow;
            var lots = await MemberWallet.Expire(db, member, now, settings.GetValue("Membership:PointDays", 365));
            var (message, show) = await Apply(input, member, user.Cart, now);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (input.Action == "Đổi điểm") lots = MemberWallet.Replay(await db.MemberPointEntries.Where(e => e.MemberId == id).ToListAsync(ct),
                settings.GetValue("Membership:PointDays", 365));
            return Ok(await Dashboard(member, lots, message, show));
        }
        catch (CheckoutException e) { return Conflict(new AppMessageDto(e.Message)); }
        catch (DbUpdateException) { return Conflict(new AppMessageDto("Dữ liệu đã thay đổi. Vui lòng tải lại.")); }
        catch (Microsoft.Data.SqlClient.SqlException e) when (e.Number == 1205)
        { return Conflict(new AppMessageDto("Giao dịch đồng thời. Vui lòng tải lại.")); }
    }

    private async Task<(string?, int?)> Apply(MemberAction x, Member m, Guid cart, DateTime now)
    {
        var mine = db.Activities.Where(a => a.MemberId == m.Id);
        var entry = db.Activities.Where(a => a.Id == x.Id);
        MemberActivity Add(string kind, string state, string text)
        {
            var item = new MemberActivity { MemberId = m.Id, Kind = kind, State = state, Details = text, ReferenceId = x.Id };
            db.Activities.Add(item);
            return item;
        }
        async Task<Member> Recipient()
        {
            var key = x.Contact.Trim();
            Require(key.Length >= 3, "Nhập email, điện thoại hoặc mã thành viên.");
            var people = await db.Members.Where(p => p.PasswordHash != null && (p.Code == key || p.Email == key || p.Phone == key)).Take(2).ToListAsync();
            Require(people.Count == 1, "Không xác định được người nhận.");
            return people[0];
        }
        switch (x.Action)
        {
            case "Tải lại": return (null, null);
            case "Đã đọc":
            case "Đọc tất cả":
            case "Ẩn":
                await mine.Where(a => a.Kind == "Notice" && a.State != "Ẩn" && (x.Action == "Đọc tất cả" || a.Id == x.Id))
                    .ExecuteUpdateAsync(u => u.SetProperty(a => a.State, x.Action == "Ẩn" ? "Ẩn" : "Đã đọc"));
                break;
            case "Đổi điểm":
            {
                Require(Rewards.TryGetValue(x.Id, out var value) && m.Points >= x.Id, "Không đủ điểm hoặc quà đã ngừng đổi.");
                Require(x.RequestId != Guid.Empty && !await mine.AnyAsync(a => a.Token == x.RequestId && a.Kind == "Reward"), "Đã đổi quà.");
                var code = "TV" + Code()[..18];
                m.Points -= x.Id;
                db.MemberPointEntries.Add(new() { MemberId = m.Id, Points = -x.Id, Reason = $"Đổi voucher {value:N0} đ", CreatedAtUtc = now });
                db.BenefitCodes.Add(new() { Code = code, BenefitType = BenefitTypes.Voucher, Name = "Quà thành viên",
                    DiscountKind = DiscountKinds.Amount, Value = value, MaxUses = 1, ValidFromUtc = now, ValidToUtc = now.AddDays(30) });
                var reward = Add("Reward", "Voucher", $"{code} · {value:N0} đ");
                reward.Token = x.RequestId;
                reward.UntilUtc = now.AddDays(30);
                db.Activities.Add(MemberWallet.Notice(m.Id, $"Đã đổi {x.Id} điểm lấy voucher {value:N0} đ."));
                return (code, null);
            }
            case "Chờ ghế":
            {
                var st = await db.Showtimes.Include(s => s.Movie).Include(s => s.Room).SingleOrDefaultAsync(s => s.Id == x.Id && s.StartAt > now && !s.Room.Cinema.IsDemo)
                    ?? throw new CheckoutException("Suất đã đóng.");
                Require(x.Quantity is >= 1 and <= 6 && !await mine.AnyAsync(a => a.Kind == "Wait" && a.ReferenceId == x.Id &&
                    (a.State == "Đang chờ" || a.State == "Đang giữ") && a.UntilUtc > now), "Bạn đã đăng ký hoặc số ghế không hợp lệ.");
                var cinema = await db.Cinemas.Where(c => c.Id == st.CinemaId).Select(c => c.Name).SingleAsync();
                var wait = Add("Wait", "Đang chờ", $"{st.Movie.Title} · {cinema} · {st.Room.Name} · {Local(st.StartAt)} · {x.Quantity} ghế");
                wait.Quantity = x.Quantity;
                wait.UntilUtc = st.StartAt;
                break;
            }
            case "Nhận ghế":
            case "Hủy chờ":
            {
                var wait = await entry.SingleOrDefaultAsync(a => a.MemberId == m.Id && a.Kind == "Wait" && a.UntilUtc > now &&
                    (a.State == "Đang chờ" || a.State == "Đang giữ")) ?? throw new CheckoutException("Lượt chờ đã hết hạn.");
                var holds = db.SeatHolds.Where(h => h.CartId == wait.Token && h.Source == "WAIT" && h.ExpiresAtUtc > now);
                if (x.Action == "Hủy chờ")
                {
                    await holds.ExecuteDeleteAsync();
                    wait.State = "Đã hủy";
                    break;
                }
                Require(wait.State == "Đang giữ" && await holds.ExecuteUpdateAsync(u => u.SetProperty(h => h.CartId, cart)
                    .SetProperty(h => h.Source, "WEB")) == wait.Quantity, "Không còn đủ ghế.");
                wait.State = "Đã nhận";
                return (null, wait.ReferenceId);
            }
            case "Mua thẻ":
            {
                Require((env.IsDevelopment() || settings.GetValue<bool>("Membership:DemoPayments")) && Values.Contains(x.Id) && x.Id > 0,
                    "Thanh toán thẻ mô phỏng chưa được bật.");
                Require(x.RequestId != Guid.Empty && !await mine.AnyAsync(a => a.Kind == "Gift" && a.Token == x.RequestId), "Đã xử lý thanh toán.");
                var to = await Recipient();
                Require(to.Code == x.Name, "Vui lòng xác nhận lại người nhận.");
                string secret = Code();
                var gift = Add("Gift", "Chờ kích hoạt", $"{m.FullName} → {to.FullName} · {x.Id:N0} đ · {x.Text}");
                gift.Token = x.RequestId;
                gift.RecipientId = to.Id;
                gift.SecretHash = Hash(secret);
                gift.UntilUtc = now.AddYears(1);
                db.Activities.Add(MemberWallet.Notice(to.Id, $"{m.FullName} tặng bạn thẻ {x.Id:N0} đ. Hãy nhận mã từ người gửi."));
                return ($"Thanh toán mô phỏng thành công. Gửi mã này cho {to.FullName}. Mã chỉ hiện một lần.\n{secret}", null);
            }
            case "Kích hoạt":
            {
                var hash = Hash(x.Text);
                var gift = await db.Activities.SingleOrDefaultAsync(a => a.RecipientId == m.Id && a.Kind == "Gift" && a.SecretHash == hash &&
                    a.State == "Chờ kích hoạt" && a.UntilUtc > now) ?? throw new CheckoutException("Mã không hợp lệ hoặc đã kích hoạt.");
                var card = new GiftCard { Code = "GC-" + Code()[..16], InitialValue = gift.ReferenceId, Balance = gift.ReferenceId, ExpiresAtUtc = gift.UntilUtc };
                db.GiftCards.Add(card);
                await db.SaveChangesAsync();
                gift.State = "Đã kích hoạt";
                gift.ReferenceId = card.Id;
                gift.UpdatedUtc = now;
                return (card.Code, null);
            }
            case "Yêu cầu VAT":
            {
                var order = await db.Orders.Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == x.Id && o.MemberId == m.Id &&
                    o.Status == OrderStatus.Paid && o.NetAmount > 0) ?? throw new CheckoutException("Đơn không đủ điều kiện.");
                Require(!await db.Activities.AnyAsync(a => a.Kind == "Invoice" && a.ReferenceId == x.Id), "Đơn đã có yêu cầu.");
                Require(x.Category is "Cá nhân" or "Doanh nghiệp" && x.Name.Trim().Length > 0 && x.Address.Trim().Length > 0 &&
                    MailAddress.TryCreate(x.Contact, out var mail) && mail.Address == x.Contact &&
                    (x.Category == "Cá nhân" && x.Tax == "" || Regex.IsMatch(x.Tax, @"^[0-9]{10}(-?[0-9]{3})?$")), "Kiểm tra tên, địa chỉ, email và mã số thuế.");
                Add("Invoice", "Đã tiếp nhận", $"{OrderText(order)}\n{x.Category} · {x.Name} · {x.Tax}\n{x.Address} · {x.Contact}");
                break;
            }
            case "Hỗ trợ":
            case "Đồ thất lạc":
            {
                Require(!string.IsNullOrWhiteSpace(x.Text) && !string.IsNullOrWhiteSpace(x.Name) && !string.IsNullOrWhiteSpace(x.Contact)
                    && !string.IsNullOrWhiteSpace(x.Category), "Nhập đầy đủ thông tin.");
                if (x.Action == "Đồ thất lạc") Require(!string.IsNullOrWhiteSpace(x.Address), "Nhập rạp, phòng và suất chiếu.");
                Add("Case", "Đã tiếp nhận", $"{x.Action} · {x.Category} · {x.Name}\n{x.Text}\n{x.Address} · {x.Contact}");
                break;
            }
            case "Bổ sung":
            case "Đánh giá":
            {
                var ticket = await mine.SingleOrDefaultAsync(a => a.Kind == "Case" && a.Id == x.Id) ?? throw new CheckoutException("Không tìm thấy phiếu.");
                Require(x.Text.Trim().Length > 0 && (x.Action != "Đánh giá" || ticket.State == "Đã giải quyết"), "Phản hồi không hợp lệ.");
                Add("Reply", x.Action, x.Text);
                break;
            }
            case "Người nhận":
            case "Chuyển vé":
            {
                var to = await Recipient();
                Require(to.Id != m.Id, "Không thể chuyển cho chính mình.");
                if (x.Action == "Người nhận") return ($"{to.FullName} ({to.Code})", null);
                Require(to.Code == x.Name, "Vui lòng xác nhận lại người nhận.");
                var (booking, details, cutoff) = await Transferable(x.Id, m.Id, now);
                Require(!await mine.AnyAsync(a => a.Kind == "Transfer" && a.ReferenceId == x.Id && a.State == "Đang chờ" && a.UntilUtc > now), "Vé đang chờ xác nhận.");
                var send = Add("Transfer", "Đang chờ", $"{m.FullName} → {to.FullName}\n{details}");
                send.RecipientId = to.Id;
                send.UntilUtc = cutoff < now.AddDays(1) ? cutoff : now.AddDays(1);
                db.Activities.Add(MemberWallet.Notice(to.Id, $"{m.FullName} gửi vé cho bạn. Mở Chuyển vé để xác nhận.\n{details}"));
                break;
            }
            case "Nhận vé":
            case "Từ chối":
            case "Hủy chuyển":
            {
                var transfer = await entry.SingleOrDefaultAsync(a => a.Kind == "Transfer" && a.State == "Đang chờ" && a.UntilUtc > now &&
                    (x.Action == "Hủy chuyển" ? a.MemberId == m.Id : a.RecipientId == m.Id)) ?? throw new CheckoutException("Yêu cầu không còn hiệu lực.");
                if (x.Action == "Nhận vé")
                {
                    var (booking, _, _) = await Transferable(transfer.ReferenceId, transfer.MemberId, now);
                    booking.BookingCode = "WEB-" + Code()[..20];
                    booking.Order.Tickets.Single().TicketCode = Code()[..20];
                    booking.CustomerCartId = Guid.NewGuid();
                }
                transfer.State = x.Action == "Nhận vé" ? "Đã nhận" : x.Action == "Từ chối" ? "Đã từ chối" : "Đã hủy";
                transfer.UpdatedUtc = now;
                db.Activities.Add(MemberWallet.Notice(x.Action == "Hủy chuyển" ? transfer.RecipientId!.Value : transfer.MemberId,
                    $"{transfer.State} · {transfer.Details}"));
                break;
            }
            default: throw new CheckoutException("Thao tác không hợp lệ.");
        }
        return (null, null);
    }

    private async Task<(OnlineBooking, string, DateTime)> Transferable(int order, int sender, DateTime now)
    {
        var booking = await db.OnlineBookings.Include(b => b.Order).ThenInclude(o => o.Tickets).ThenInclude(t => t.Seats)
            .SingleOrDefaultAsync(b => b.OrderId == order && b.Order.MemberId == sender && b.Order.Status == OrderStatus.Paid &&
                b.TicketsCollectedAtUtc == null && b.Order.Tickets.Count == 1 && !b.Order.Items.Any(i => i.Kind == "Product") &&
                !db.Refunds.Any(r => r.OrderId == order && r.Status != "Rejected") &&
                !db.Activities.Any(a => a.Kind == "Transfer" && a.ReferenceId == order && a.State == "Đã nhận"))
            ?? throw new CheckoutException("Chỉ chuyển đơn online một vé, chưa nhận, không kèm bắp nước và chưa chuyển hoặc hoàn.");
        var ticket = booking.Order.Tickets.Single();
        var st = await db.Showtimes.Include(s => s.Room).Include(s => s.Movie).SingleAsync(s => s.Id == ticket.ShowtimeId);
        Require(ticket.CheckedInAtUtc == null && ticket.PrintedAtUtc == null && ticket.Status == TicketStatus.Valid &&
            st.StartAt > now.AddMinutes(45), "Vé đã dùng hoặc còn dưới 45 phút.");
        var ids = ticket.Seats.Select(s => s.SeatId).ToArray();
        var seats = await db.Seats.Where(s => ids.Contains(s.Id)).ToListAsync();
        var cinema = await db.Cinemas.Where(c => c.Id == st.CinemaId).Select(c => c.Name).SingleAsync();
        return (booking, $"{st.Movie.Title} · {cinema} · {st.Room.Name} · {Local(st.StartAt)} · {string.Join(", ", seats.Select(s => s.Row + s.Number))}", st.StartAt.AddMinutes(-45));
    }

    private static string OrderText(Order o) => $"{o.OrderCode} · {o.NetAmount:N0} đ\n" +
        string.Join("\n", o.Items.Select(i => $"{i.Description} · {i.Quantity} × {i.UnitPrice:N0} đ"));

    private async Task<MemberDashboard> Dashboard(Member m, List<MemberWallet.Lot> lots, string? message, int? show)
    {
        var now = DateTime.UtcNow;
        var spend = await MemberWallet.Spend(db, m.Id, now);
        var tier = MemberWallet.Tier(spend, settings);
        var rows = new List<MemberRow>();
        var activities = await db.Activities.AsNoTracking().Where(a => a.MemberId == m.Id || a.RecipientId == m.Id)
            .OrderByDescending(a => a.Id).ToListAsync();
        // Older reward events store the issued code before the first space.
        var codes = activities.Where(a => a.Kind == "Reward" && a.MemberId == m.Id)
            .Select(a => a.Details.Split(' ')[0]).Distinct().ToArray();
        var vouchers = await db.BenefitCodes.AsNoTracking().Where(b => codes.Contains(b.Code))
            .ToDictionaryAsync(b => b.Code);
        var unread = activities.Count(a => a.Kind == "Notice" && a.State == "Chưa đọc");
        var summary = $"{m.FullName}   ·   {tier.Name}   ·   {m.Points:N0} điểm   ·   {unread} tin chưa đọc";
        var soon = lots.Where(l => l.End <= now.AddDays(30)).Sum(l => l.Left);
        rows.Add(new(0, "Điểm thưởng", $"Chi tiêu 12 tháng · {spend:N0} đ",
            $"Bạc ×1   ·   Vàng ×1,5   ·   Kim cương ×2\n" +
            (tier.Gap > 0 ? $"Còn {tier.Gap:N0} đ để lên hạng. " : "") + $"{soon} điểm hết hạn trong 30 ngày.", [], "Hạng thành viên"));
        foreach (var reward in Rewards)
            rows.Add(new(reward.Key, "Điểm thưởng", $"Voucher {reward.Value:N0} đ", $"{reward.Key} điểm · dùng một lần trong 30 ngày",
                m.Points >= reward.Key ? ["Đổi điểm"] : [], "Đổi điểm lấy ưu đãi"));
        if (unread > 0) rows.Add(new(0, "Thông báo", $"{unread} tin chưa đọc", "", ["Đọc tất cả"], "Hộp thư"));
        rows.Add(new(0, "Thẻ quà tặng", "Nhận thẻ", "Nhập mã kích hoạt do người gửi cung cấp.", ["Kích hoạt"], "Kích hoạt thẻ"));
        if (env.IsDevelopment() || settings.GetValue<bool>("Membership:DemoPayments"))
            foreach (var amount in Values)
                rows.Add(new(amount, "Thẻ quà tặng", $"{amount:N0} đ", "Thanh toán mô phỏng · hạn 12 tháng", ["Mua thẻ"], "Chọn mệnh giá gửi tặng"));
        rows.Add(new(0, "Hỗ trợ", "Gửi yêu cầu", "Theo dõi phản hồi ngay tại đây.", ["Hỗ trợ", "Đồ thất lạc"]));
        foreach (var a in activities)
        {
            var state = a.State;
            if (a.UntilUtc <= now && state is "Đang giữ" or "Đang chờ" or "Chờ kích hoạt" or "Voucher") state = "Hết hạn";
            var body = a.Details + "\n" + Local(a.CreatedUtc);
            if (a.UpdatedUtc != null) body += " · cập nhật " + Local(a.UpdatedUtc);
            if (a.UntilUtc != null) body += " · hạn " + Local(a.UntilUtc);
            switch (a.Kind)
            {
                case "Notice" when state != "Ẩn":
                    rows.Add(new(a.Id, "Thông báo", state, body, state == "Chưa đọc" ? ["Đã đọc", "Ẩn"] : ["Ẩn"], state == "Chưa đọc" ? "Chưa đọc" : "Đã đọc"));
                    break;
                case "Wait":
                    rows.Add(new(a.Id, "Danh sách chờ", state, body, state == "Đang giữ" ? ["Nhận ghế", "Hủy chờ"] :
                        state == "Đang chờ" ? ["Hủy chờ"] : []));
                    break;
                case "Transfer":
                    rows.Add(new(a.Id, "Chuyển vé", state, body, state != "Đang chờ" ? [] :
                        a.MemberId == m.Id ? ["Hủy chuyển"] : ["Nhận vé", "Từ chối"]));
                    break;
                case "Gift":
                    string? giftCode = null, giftLabel = null;
                    if (a.RecipientId == m.Id && a.State == "Đã kích hoạt")
                    {
                        var card = await db.GiftCards.AsNoTracking().SingleAsync(g => g.Id == a.ReferenceId);
                        state = !card.IsActive ? "Đã khóa" : card.ExpiresAtUtc <= now ? "Hết hạn" : card.Balance == 0 ? "Đã dùng hết" : $"{card.Balance:N0} đ";
                        if (card.IsActive && card.ExpiresAtUtc > now && card.Balance > 0)
                        {
                            giftCode = card.Code;
                            giftLabel = $"Thẻ quà tặng · {card.Balance:N0} đ · {card.Code[^4..]}";
                        }
                        body = card.Code + " · thẻ quà tặng\n" + body;
                        var uses = await (from p in db.Payments join o in db.Orders on p.OrderId equals o.Id
                            where p.ProviderReference == card.Code && p.Method == "GiftCard"
                            select new { o.OrderCode, p.Amount, p.CreatedAtUtc, o.Status }).ToListAsync();
                        foreach (var use in uses)
                            body += $"\n{Local(use.CreatedAtUtc)} · {use.OrderCode} · −{use.Amount:N0} đ" +
                                (use.Status == OrderStatus.Refunded ? $" · hoàn +{use.Amount:N0} đ" : "");
                    }
                    rows.Add(new(a.Id, "Thẻ quà tặng", state, body, [], a.RecipientId == m.Id ? "Thẻ đã nhận" : "Thẻ đã gửi", giftCode, giftLabel));
                    break;
                case "Reward" when a.MemberId == m.Id:
                    var issued = a.Details.Split(' ')[0];
                    string? label = null;
                    if (!vouchers.TryGetValue(issued, out var voucher)) state = "Ngừng sử dụng";
                    else if (voucher.MaxUses is int limit && voucher.UsedCount >= limit) state = "Đã dùng";
                    else if (!voucher.IsActive || now < voucher.ValidFromUtc) state = "Tạm khóa";
                    else if (now > voucher.ValidToUtc) state = "Hết hạn";
                    else
                    {
                        state = $"Giảm {voucher.Value:N0} đ";
                        label = $"{state} · hạn {Local(voucher.ValidToUtc)} · {issued[^4..]}";
                    }
                    rows.Add(new(a.Id, "Điểm thưởng", state, body, [], label == null ? "Mã đã dùng hoặc không còn hiệu lực" : "Mã có thể dùng",
                        label == null ? null : issued, label));
                    break;
                case "Invoice": rows.Add(new(a.Id, "Hóa đơn", state, body, [])); break;
                case "Case":
                    foreach (var reply in activities.Where(r => r.Kind == "Reply" && r.ReferenceId == a.Id).Reverse())
                        body += $"\n{Local(reply.CreatedUtc)} · {reply.State} · {reply.Details}";
                    rows.Add(new(a.Id, "Hỗ trợ", $"SUP-{a.Id:D6} · {state}", body,
                        state == "Đã giải quyết" ? ["Bổ sung", "Đánh giá"] : ["Bổ sung"]));
                    break;
            }
        }
        foreach (var lot in lots)
            rows.Add(new(0, "Điểm thưởng", $"{lot.Left} điểm còn lại", $"Hạn {Local(lot.End)}", [], "Hạn sử dụng điểm"));
        foreach (var e in await db.MemberPointEntries.Where(e => e.MemberId == m.Id).OrderByDescending(e => e.Id).ToListAsync())
            rows.Add(new(e.Id, "Điểm thưởng", $"{e.Points:+0;-0;0} điểm · {e.Reason}", Local(e.CreatedAtUtc), [], "Lịch sử điểm"));
        var orders = await db.Orders.AsNoTracking().Include(o => o.Items).Include(o => o.Tickets).AsSplitQuery()
            .Where(o => o.MemberId == m.Id && o.Status == OrderStatus.Paid).OrderByDescending(o => o.Id).ToListAsync();
        foreach (var order in orders)
        {
            if (order.NetAmount > 0 && !activities.Any(a => a.Kind == "Invoice" && a.ReferenceId == order.Id))
                rows.Add(new(order.Id, "Hóa đơn", "Đơn " + order.OrderCode, OrderText(order), ["Yêu cầu VAT"]));
            if (order.Channel != "POS" && order.Tickets.Count == 1 && order.Items.All(i => i.Kind != "Product") &&
                !activities.Any(a => a.Kind == "Transfer" && a.ReferenceId == order.Id && a.State is "Đang chờ" or "Đã nhận"))
                rows.Add(new(order.Id, "Chuyển vé", "Đơn " + order.OrderCode, OrderText(order), ["Chuyển vé"]));
        }
        return new(summary, rows, message, show);
    }
}
