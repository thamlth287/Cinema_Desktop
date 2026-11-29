namespace CinemaPOS.Shared.Dtos;

// Loại vé (POS-03): Adult, U22, Children, Couple, Couple U22
public record TicketTypeDto(int Id, string Code, string Name, bool IsCouple, bool RequiresIdCheck);

// Giá 1 loại vé trên 1 loại ghế của 1 suất chiếu (đã gồm phụ thu định dạng 3D/IMAX)
public record TicketPriceDto(int TicketTypeId, string SeatType, decimal Price);

public record PriceListDto(int ShowtimeId, string DayType, List<TicketTypeDto> TicketTypes, List<TicketPriceDto> Prices);
