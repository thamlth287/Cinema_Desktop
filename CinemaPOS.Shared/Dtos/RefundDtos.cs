namespace CinemaPOS.Shared.Dtos;

public record RequestRefund(string OrderCode, string Reason);
// AutoApproved: số tiền không vượt hạn mức nên được hoàn ngay; ngược lại chờ quản lý rạp duyệt
public record RefundRequestResult(bool AutoApproved, decimal Amount, decimal ApprovalThreshold);
public record RefundRow(int Id, string OrderCode, decimal Amount, string Reason, string Status, int RequestedBy, DateTime RequestedAt,
    string RequestedByCode = "");
