namespace CinemaPOS.Shared.Dtos;

// ===== Thành viên (Member, Quick Membership) =====
public record MemberDto(int Id, string Code, string FullName, string Phone, string? Email, int Points);
public record QuickMemberRequest(string FullName, string Phone, string? Email);

// ===== Mã ưu đãi: Coupon / Voucher / PP-Card (mục 3.5 spec) =====
// Xem trước số tiền giảm cho giỏ hiện tại; API kiểm tra lại khi thanh toán
public record BenefitPreviewRequest(string Code, List<CheckoutTicketLine> Tickets, List<CheckoutProductLine> Products);
public record BenefitPreviewDto(string Code, string BenefitType, string Name, decimal DiscountAmount, string Description);

// ===== Gift Card =====
public record GiftCardDto(string Code, decimal Balance, DateTime? ExpiresAtUtc, bool IsUsable, string? Reason);
// Bán Gift Card tại quầy (hạch toán riêng, không tính vào doanh thu vé/F&B)
// ProviderReference: mã "callback thành công" mô phỏng, bắt buộc khi bán bằng QR/thẻ (giống thanh toán vé)
public record SellGiftCardRequest(decimal Amount, string PaymentMethod, decimal? CashReceived, Guid IdempotencyKey,
    string? ProviderReference = null);
public record GiftCardSaleResult(string Code, decimal Amount, DateTime ExpiresAtLocal, string PaymentMethod, decimal? Change);
