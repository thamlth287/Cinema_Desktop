namespace CinemaPOS.Api.Entities;

// POS-06: giữ ghế tạm có thời hạn. UNIQUE (ShowtimeId, SeatId) chặn 2 máy giữ cùng ghế.
public class SeatHold {
    public const int OnlineTerminalId = 0;
    public int Id { get; set; }
    public int ShowtimeId { get; set; }
    public int SeatId { get; set; }
    public Guid CartId { get; set; }          // giỏ POS hoặc mã ngẫu nhiên của phiên Web
    public int TerminalId { get; set; }
    public int EmployeeId { get; set; }
    public string Source { get; set; } = "POS";
    public DateTime ExpiresAtUtc { get; set; }
    // Loại vé khách online chọn cho ghế này (ADULT, U22, CHILD, COUPLE, COUPLE_U22). Null = mặc định Adult/Couple.
    public string? TicketTypeCode { get; set; }
}
