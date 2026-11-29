namespace CinemaPOS.Api.Entities;

// POS-06: giữ ghế tạm có thời hạn. UNIQUE (ShowtimeId, SeatId) chặn 2 máy giữ cùng ghế.
public class SeatHold {
    public int Id { get; set; }
    public int ShowtimeId { get; set; }
    public int SeatId { get; set; }
    public Guid CartId { get; set; }          // giỏ hàng của máy POS đang giữ
    public int TerminalId { get; set; }
    public int EmployeeId { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
}
