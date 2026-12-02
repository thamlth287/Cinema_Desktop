using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

// Một dòng hàng đã có giá (dùng chung cho xem trước mã và khi thanh toán)
public record PricedLine(string Kind, int? TicketTypeId, int? ProductId, int Quantity, decimal UnitPrice)
{
    public decimal LineTotal => UnitPrice * Quantity;
}

public class BenefitException(string message) : Exception(message);

// Kiểm tra và tính tiền giảm của Coupon / Voucher / PP-Card (mục 3.5 spec, BR-07, BR-08, TC-08)
public class BenefitService(AppDbContext db, PricingService pricing)
{
    // Tính giá các dòng trong giỏ từ dữ liệu gốc (không tin giá app gửi lên)
    public async Task<List<PricedLine>> PriceCartAsync(int cinemaId, List<CheckoutTicketLine> tickets, List<CheckoutProductLine> products)
    {
        var lines = new List<PricedLine>();
        foreach (var g in tickets.GroupBy(t => t.ShowtimeId))
        {
            var prices = await pricing.GetPriceListAsync(cinemaId, g.Key) ?? throw new BenefitException("Suất chiếu không tồn tại.");
            var seatIds = g.SelectMany(t => t.SeatIds).ToList();
            var seatTypes = await db.Seats.Where(s => seatIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.SeatType);
            foreach (var t in g)
            {
                var seatType = seatTypes.GetValueOrDefault(t.SeatIds.FirstOrDefault(), "");
                var price = prices.Prices.FirstOrDefault(p => p.TicketTypeId == t.TicketTypeId && p.SeatType == seatType)?.Price ?? 0;
                lines.Add(new PricedLine("Ticket", t.TicketTypeId, null, 1, price));
            }
        }
        var catalog = products.Count == 0 ? [] : await new ProductService(db).GetForCinemaAsync(cinemaId);
        var productPrices = catalog.ToDictionary(p => p.Id, p => p.Price);
        foreach (var p in products.Where(p => p.Quantity > 0))
        {
            if (!productPrices.TryGetValue(p.ProductId, out var price)) throw new BenefitException("Sản phẩm không còn bán.");
            lines.Add(new PricedLine("Product", null, p.ProductId, p.Quantity, price));
        }
        return lines;
    }

    // Tìm mã và kiểm tra hiệu lực, lượt dùng, người được dùng. Ném BenefitException kèm lý do nếu không hợp lệ.
    public async Task<BenefitCode> ValidateAsync(string code, int employeeId, DateOnly businessDate)
    {
        var now = DateTime.UtcNow;
        var b = await db.BenefitCodes.FirstOrDefaultAsync(x => x.Code == code.Trim().ToUpper())
            ?? throw new BenefitException($"Mã {code} không tồn tại.");
        if (!b.IsActive) throw new BenefitException($"Mã {b.Code} đã bị vô hiệu hóa.");
        if (now < b.ValidFromUtc)
            throw new BenefitException($"Mã {b.Code} chưa có hiệu lực (từ {(b.ValidFromUtc + SeedData.VnOffset):dd/MM/yyyy}).");
        if (now > b.ValidToUtc)
            throw new BenefitException($"Mã {b.Code} đã hết hạn ngày {(b.ValidToUtc + SeedData.VnOffset):dd/MM/yyyy}.");
        if (b.MaxUses is int max && b.UsedCount >= max)
            throw new BenefitException($"Mã {b.Code} đã được sử dụng hết lượt.");
        if (b.EmployeeId is int owner && owner != employeeId)
            throw new BenefitException($"PP-Card {b.Code} chỉ dùng cho nhân viên được cấp.");
        if (b.MaxUsesPerDay is int perDay
            && await db.BenefitUses.CountAsync(u => u.BenefitCodeId == b.Id && u.BusinessDate == businessDate) >= perDay)
            throw new BenefitException($"{b.Code} đã dùng đủ {perDay} lần trong ngày.");
        return b;
    }

    // Số tiền giảm trên giỏ + chỉ số các dòng được giảm (để phân bổ giảm giá theo dòng)
    public (decimal Discount, List<int> TargetIndexes, string Description) Calculate(BenefitCode b, List<PricedLine> lines)
    {
        var gross = lines.Sum(l => l.LineTotal);
        if (gross < b.MinOrderAmount)
            throw new BenefitException($"Mã {b.Code} cần đơn tối thiểu {b.MinOrderAmount:N0} đ.");

        var targets = lines.Select((l, i) => (l, i)).Where(x => b.AppliesTo switch
        {
            BenefitTargets.Ticket => x.l.Kind == "Ticket" && (b.TicketTypeId == null || x.l.TicketTypeId == b.TicketTypeId),
            BenefitTargets.Product => x.l.Kind == "Product" && (b.ProductId == null || x.l.ProductId == b.ProductId),
            _ => true,
        }).ToList();
        if (targets.Count == 0)
            throw new BenefitException(b.AppliesTo switch
            {
                BenefitTargets.Ticket => $"Mã {b.Code} chỉ áp dụng cho vé{(b.TicketTypeId != null ? " đúng loại quy định" : "")}; giỏ chưa có.",
                BenefitTargets.Product => $"Mã {b.Code} chỉ áp dụng cho sản phẩm quy định; giỏ chưa có.",
                _ => "Giỏ hàng trống.",
            });

        var targetTotal = targets.Sum(x => x.l.LineTotal);
        decimal discount;
        string desc;
        switch (b.DiscountKind)
        {
            case DiscountKinds.Percent:
                discount = Math.Floor(targetTotal * b.Value / 100);
                if (b.MaxDiscount is decimal cap) discount = Math.Min(discount, cap);
                desc = $"Giảm {b.Value:0}%{(b.MaxDiscount is decimal c ? $" (tối đa {c:N0} đ)" : "")}";
                break;
            case DiscountKinds.Amount:
                discount = Math.Min(b.Value, targetTotal);
                desc = $"Giảm {b.Value:N0} đ";
                break;
            case DiscountKinds.FreeItem:
                // Miễn phí 1 đơn vị: lấy dòng phù hợp có đơn giá cao nhất (có lợi cho khách)
                var best = targets.OrderByDescending(x => x.l.UnitPrice).First();
                discount = best.l.UnitPrice;
                targets = [best];
                desc = "Miễn phí 1 " + (best.l.Kind == "Ticket" ? "vé" : "sản phẩm");
                break;
            default:
                throw new BenefitException("Loại ưu đãi không hợp lệ.");
        }
        return (discount, targets.Select(x => x.i).ToList(), desc);
    }

    // Chia tiền giảm cho các dòng được áp dụng theo tỉ lệ giá trị; dòng cuối nhận phần dư làm tròn
    public static decimal[] Allocate(decimal discount, List<PricedLine> lines, List<int> targetIndexes)
    {
        var result = new decimal[lines.Count];
        var total = targetIndexes.Sum(i => lines[i].LineTotal);
        decimal used = 0;
        for (int k = 0; k < targetIndexes.Count; k++)
        {
            var i = targetIndexes[k];
            result[i] = k == targetIndexes.Count - 1 ? discount - used
                : total == 0 ? 0 : Math.Floor(discount * lines[i].LineTotal / total);
            used += result[i];
        }
        return result;
    }
}
