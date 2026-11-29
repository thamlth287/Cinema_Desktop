namespace CinemaPOS.Shared.Dtos;

// ===== Yêu cầu thanh toán: app gửi giỏ hàng, API tự tính lại giá =====
public record CheckoutTicketLine(int ShowtimeId, int TicketTypeId, List<int> SeatIds);
public record CheckoutProductLine(int ProductId, int Quantity);
public record PaymentInput(string Method, decimal Amount, decimal? CashReceived, string? ProviderReference);

public record CheckoutRequest(
    Guid IdempotencyKey,          // app tạo 1 lần cho mỗi lần thanh toán; gửi lại cùng key không bị thu 2 lần
    Guid CartId,
    List<CheckoutTicketLine> Tickets,
    List<CheckoutProductLine> Products,
    List<PaymentInput> Payments,
    int? MemberId = null,         // thành viên được tích điểm
    string? BenefitCode = null);  // tối đa 1 mã Coupon / Voucher / PP-Card mỗi đơn

// ===== Kết quả: đủ để in vé và hóa đơn =====
public record IssuedTicketDto(
    string TicketCode, string MovieTitle, string Format, string RoomName,
    DateTime StartAtLocal, string Seats, string TicketType, decimal Price);

public record ReceiptLineDto(string Description, int Quantity, decimal UnitPrice, decimal LineTotal);

public record PaymentLineDto(string Method, decimal Amount, string? Reference);

public record CheckoutResultDto(
    int OrderId,
    string OrderCode,
    DateTime PaidAtLocal,
    string CinemaName,
    string TerminalCode,
    string EmployeeName,
    decimal GrossAmount,
    decimal DiscountAmount,
    decimal NetAmount,
    decimal CashReceived,
    decimal ChangeAmount,
    List<IssuedTicketDto> Tickets,
    List<ReceiptLineDto> Lines,
    List<PaymentLineDto> Payments,
    bool IsDemoPayment,
    string? MemberName = null,
    int PointsEarned = 0,
    int MemberPoints = 0,
    string? BenefitName = null);
