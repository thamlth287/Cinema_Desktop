namespace CinemaPOS.Api.Entities;

// ===== Thành viên =====
public class Member {
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Phone { get; set; } = "";          // UNIQUE: kiểm tra trùng khi tạo nhanh
    public string? Email { get; set; }
    public int Points { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public int? CreatedByEmployeeId { get; set; }     // log người tạo (Quick Membership)
    public string? PasswordHash { get; set; }         // BCrypt; null = chưa kích hoạt tài khoản trên Cổng khách
}

// Lịch sử cộng/trừ điểm — điểm chỉ cộng sau khi đơn Paid
public class MemberPointEntry {
    public int Id { get; set; }
    public int MemberId { get; set; }
    public int? OrderId { get; set; }
    public int Points { get; set; }                   // + cộng, − trừ
    public string Reason { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
}

// ===== Mã quyền lợi (Coupon / Voucher / PP-Card dùng chung 1 bảng, phân biệt bằng BenefitType) =====
public static class BenefitTypes {
    public const string Coupon = "Coupon";            // mã theo chiến dịch
    public const string Voucher = "Voucher";          // mã đổi mặt hàng / giá trị cụ thể
    public const string PPCard = "PPCard";            // ưu đãi nhân viên
}

public static class DiscountKinds {
    public const string Percent = "Percent";          // giảm % trên phần áp dụng
    public const string Amount = "Amount";            // giảm số tiền cố định
    public const string FreeItem = "FreeItem";        // miễn phí 1 vé / 1 sản phẩm
}

public static class BenefitTargets {
    public const string Order = "Order";
    public const string Ticket = "Ticket";
    public const string Product = "Product";
}

public class BenefitCode {
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string BenefitType { get; set; } = "";
    public string Name { get; set; } = "";
    public string DiscountKind { get; set; } = "";
    public decimal Value { get; set; }                // % hoặc số tiền
    public decimal? MaxDiscount { get; set; }         // trần giảm cho loại %
    public string AppliesTo { get; set; } = BenefitTargets.Order;
    public int? TicketTypeId { get; set; }            // Voucher đổi đúng loại vé
    public int? ProductId { get; set; }               // Coupon/Voucher đổi đúng sản phẩm
    public decimal MinOrderAmount { get; set; }
    public int? MaxUses { get; set; }                 // null = không giới hạn
    public int UsedCount { get; set; }
    public int? MaxUsesPerDay { get; set; }           // PP-Card: giới hạn mỗi ngày
    public int? EmployeeId { get; set; }              // PP-Card: chỉ nhân viên này được dùng
    public DateTime ValidFromUtc { get; set; }
    public DateTime ValidToUtc { get; set; }
    public bool IsActive { get; set; } = true;
}

// Lịch sử dùng mã — mỗi lần dùng gắn với 1 đơn đã Paid (BR-07)
public class BenefitUse {
    public int Id { get; set; }
    public int BenefitCodeId { get; set; }
    public int OrderId { get; set; }
    public int? MemberId { get; set; }
    public int EmployeeId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public decimal DiscountAmount { get; set; }
    public DateTime UsedAtUtc { get; set; }
}

// ===== Gift Card =====
// Bán Gift Card tại quầy: hạch toán riêng, KHÔNG tạo Order nên không cộng vào doanh thu vé/F&B (spec mục 6.3)
public class GiftCardSale {
    public int Id { get; set; }
    public int GiftCardId { get; set; }
    public GiftCard GiftCard { get; set; } = null!;
    public int CinemaId { get; set; }
    public int TerminalId { get; set; }
    public int EmployeeId { get; set; }
    public decimal Amount { get; set; }
    public string PaymentMethod { get; set; } = "";
    public string? ProviderReference { get; set; }
    public DateOnly BusinessDate { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public class GiftCard {
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public decimal InitialValue { get; set; }
    public decimal Balance { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public bool IsActive { get; set; } = true;
}
