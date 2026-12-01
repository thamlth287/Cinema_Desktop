namespace CinemaPOS.Shared.Dtos;

public record TicketStateDto(string TicketCode, string Status, DateTime? CheckedInAtUtc);
public record PickupDetailsDto(CheckoutResultDto Receipt, string OrderStatus, string? BookingCode,
    DateTime? TicketsCollectedAtUtc, DateTime? ProductsCollectedAtUtc,
    List<ReceiptLineDto> Products, List<TicketStateDto> TicketStates);
