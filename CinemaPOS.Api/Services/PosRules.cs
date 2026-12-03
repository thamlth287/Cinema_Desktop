namespace CinemaPOS.Api.Services;

// Các quy tắc cấu hình được (mục 12.1 spec), đọc từ mục "Pos" trong appsettings.json
public class PosRules
{
    public int HoldMinutes { get; set; } = 5;
    public int StopSellingMinutesAfterStart { get; set; } = 15;
    // Refund (mục 3.7): đơn có số tiền thực thu đến mức này được hoàn ngay; vượt mức phải chờ quản lý rạp duyệt
    public decimal RefundApprovalThreshold { get; set; } = 200_000;
    // Phụ thu mỗi ghế theo định dạng phim, ví dụ { "3D": 20000, "IMAX": 40000 }
    public Dictionary<string, decimal> FormatSurcharge { get; set; } = new();
}
