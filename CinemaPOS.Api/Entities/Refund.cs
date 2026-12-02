namespace CinemaPOS.Api.Entities;

public class Refund
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public int RequestedBy { get; set; }
    public int TerminalId { get; set; }
    public DateTime RequestedAtUtc { get; set; }
    public string Reason { get; set; } = "";
    public string Status { get; set; } = "Pending";
    public decimal Amount { get; set; }
    public int? DecidedBy { get; set; }
    public DateTime? DecidedAtUtc { get; set; }
    public DateOnly? BusinessDate { get; set; }
}
