namespace CinemaPOS.Api.Entities;

// Vé, ghế, dòng hàng và thanh toán thuộc đơn gốc. Hai quyền nhận độc lập tại quầy.
public class OnlineBooking
{
    public Guid? CustomerCartId { get; set; }
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public string BookingCode { get; set; } = "";
    public bool StockDeductedAtCheckout { get; set; }
    public DateTime? TicketsCollectedAtUtc { get; set; }
    public DateTime? ProductsCollectedAtUtc { get; set; }
}

public class AuditLog
{
    public int Id { get; set; }
    public int? OrderId { get; set; }
    public string? Reason { get; set; }
    public int CinemaId { get; set; }
    public int TerminalId { get; set; }
    public int EmployeeId { get; set; }
    public string Action { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
}
