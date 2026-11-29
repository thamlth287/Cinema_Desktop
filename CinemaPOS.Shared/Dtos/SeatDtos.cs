namespace CinemaPOS.Shared.Dtos;

// Trạng thái ghế theo POS-02: Trống / Đang giữ / Đã bán / Khóa
public enum SeatStatus
{
    Available = 0,   // Trống
    HeldByMe = 1,    // Máy này đang giữ (trong giỏ)
    Held = 2,        // Máy khác đang giữ
    Sold = 3,        // Đã bán (làm ở sprint thanh toán)
    Blocked = 4,     // Ghế hỏng / khóa
}

public record SeatDto(int Id, string Row, int Number, string SeatType, int? CoupleGroup, SeatStatus Status);

public record SeatMapDto(
    int ShowtimeId,
    string MovieTitle,
    string Format,
    string RoomName,
    DateTime StartAtLocal,
    int MinutesToStart,
    List<SeatDto> Seats,
    DateTime? MyHoldExpiresAtUtc);

public record HoldRequest(int ShowtimeId, Guid CartId, List<int> SeatIds);

public record HoldResultDto(bool Success, string Message, List<int> SeatIds, DateTime? ExpiresAtUtc);

public record ReleaseCartRequest(Guid CartId);
