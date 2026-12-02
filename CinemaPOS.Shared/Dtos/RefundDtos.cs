namespace CinemaPOS.Shared.Dtos;

public record RequestRefund(string OrderCode, string Reason);
public record RefundRow(int Id, string OrderCode, decimal Amount, string Reason, string Status, int RequestedBy, DateTime RequestedAt);
