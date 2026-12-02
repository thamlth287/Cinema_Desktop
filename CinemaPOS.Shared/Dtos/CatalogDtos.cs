namespace CinemaPOS.Shared.Dtos;

public record StaffProfile(int Id, string Code, string FullName, string JobTitle, string Phone, bool IsActive, string Assignments = "");
public record SaveStaffProfile(StaffProfile Profile, string? Password);
public record CatalogItem(int Id, string Code, string Name, string Category, decimal Price, int Available,
    bool IsVisible, bool IsCombo, string Components);
public record SaveCatalogItem(string Code, string Name, string Category, decimal Price, bool IsVisible,
    int? Quantity, int ExpectedQuantity);
public record TicketRate(int TicketTypeId, string TicketName, string SeatType, string DayType, decimal? Price)
{
    public string DayLabel => DayType == "Weekend" ? "Cuối tuần" : "Ngày thường";
}
