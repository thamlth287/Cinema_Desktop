namespace CinemaPOS.Api.Entities;

public class TicketType {
    public int Id { get; set; }
    public string Code { get; set; } = "";       // ADULT, U22, CHILD, COUPLE, COUPLE_U22
    public string Name { get; set; } = "";
    public bool IsCouple { get; set; }           // vé đôi: luôn gắn 2 ghế (BR-03)
    public bool RequiresIdCheck { get; set; }    // U22/Children: nhân viên phải xác minh giấy tờ
    public int SortOrder { get; set; }
}

// Bảng giá cấu hình được (BR-04): loại vé × loại ghế × ngày thường/cuối tuần
public class TicketPrice {
    public int Id { get; set; }
    public int CinemaId { get; set; }
    public int TicketTypeId { get; set; }
    public string SeatType { get; set; } = "";   // Standard / VIP / Couple
    public string DayType { get; set; } = "";    // Weekday / Weekend
    public decimal Price { get; set; }           // giá cho 1 vé (vé đôi = giá cả cặp)
    public TicketType TicketType { get; set; } = null!;
}

public static class DayTypes {
    public const string Weekday = "Weekday";
    public const string Weekend = "Weekend";
}
