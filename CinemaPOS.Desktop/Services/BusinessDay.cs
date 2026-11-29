namespace CinemaPOS.Desktop.Services;

// Ngày nghiệp vụ: 06:00 hôm nay → 05:59 hôm sau (khớp với CheckoutService.BusinessDateOf ở API).
// Ví dụ 00:30 ngày 30/11 vẫn thuộc ngày nghiệp vụ 29/11.
public static class BusinessDay
{
    public const int StartHour = 6;
    public static DateTime Today => DateTime.Now.AddHours(-StartHour).Date;
}
