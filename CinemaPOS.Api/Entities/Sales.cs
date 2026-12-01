namespace CinemaPOS.Api.Entities;

public static class OrderStatus {
    public const string Paid = "Paid";
    public const string Refunded = "Refunded";          // làm ở bước Refund
    public const string PartiallyRefunded = "PartiallyRefunded";
}

// Đơn hàng: chỉ được ghi khi thanh toán thành công (BR-06). Giỏ nháp nằm ở app + bảng SeatHolds.
public class Order {
    public int Id { get; set; }
    public string OrderCode { get; set; } = "";
    public Guid IdempotencyKey { get; set; }            // UNIQUE: gửi lại cùng key → trả đơn cũ, không tạo mới
    public int CinemaId { get; set; }
    public int? TerminalId { get; set; }
    public int? EmployeeId { get; set; }
    public DateOnly BusinessDate { get; set; }          // ngày nghiệp vụ 06:00 → 05:59 hôm sau
    public string Status { get; set; } = OrderStatus.Paid;
    public string Channel { get; set; } = "POS";
    public decimal GrossAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal NetAmount { get; set; }
    public decimal TicketAmount { get; set; }           // doanh thu vé (để báo cáo)
    public decimal ProductAmount { get; set; }          // doanh thu F&B
    public int? MemberId { get; set; }
    public int? BenefitCodeId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public List<OrderItem> Items { get; set; } = new();
    public List<Payment> Payments { get; set; } = new();
    public List<Ticket> Tickets { get; set; } = new();
}

public static class OrderItemKind {
    public const string Ticket = "Ticket";
    public const string Product = "Product";
}

public class OrderItem {
    public int Id { get; set; }
    public int OrderId { get; set; }
    public string Kind { get; set; } = "";
    public string Description { get; set; } = "";
    public int? ShowtimeId { get; set; }
    public int? TicketTypeId { get; set; }
    public int? ProductId { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Discount { get; set; }
    public decimal LineTotal { get; set; }
}

public static class TicketStatus {
    public const string Valid = "Valid";
    public const string Refunded = "Refunded";
}

public class Ticket {
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int OrderItemId { get; set; }
    public int ShowtimeId { get; set; }
    public int TicketTypeId { get; set; }
    public string TicketCode { get; set; } = "";        // in trên vé, dùng làm QR
    public decimal Price { get; set; }
    public string Status { get; set; } = TicketStatus.Valid;
    public DateTime? CheckedInAtUtc { get; set; }
    public DateTime? PrintedAtUtc { get; set; }
    public OrderItem? OrderItem { get; set; }
    public List<TicketSeat> Seats { get; set; } = new();
}

// 1 vé thường = 1 dòng, vé đôi = 2 dòng. UNIQUE (ShowtimeId, SeatId) khi IsActive → không bán trùng ghế.
public class TicketSeat {
    public int Id { get; set; }
    public int TicketId { get; set; }
    public int ShowtimeId { get; set; }
    public int SeatId { get; set; }
    public bool IsActive { get; set; } = true;          // false khi vé bị hoàn
}

public class Payment {
    public int Id { get; set; }
    public int OrderId { get; set; }
    public string Method { get; set; } = "";
    public decimal Amount { get; set; }                 // số tiền tính vào đơn
    public decimal? CashReceived { get; set; }          // Cash: tiền khách đưa
    public decimal? ChangeAmount { get; set; }          // Cash: tiền thừa trả khách
    public string? ProviderReference { get; set; }      // QR/Credit: mã giao dịch (mô phỏng)
    public bool IsSimulated { get; set; }               // "Demo Payment" — không phải tiền thật
    public string Status { get; set; } = "Success";
    public DateTime CreatedAtUtc { get; set; }
}
