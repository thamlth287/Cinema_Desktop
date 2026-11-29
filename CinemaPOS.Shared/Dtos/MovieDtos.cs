namespace CinemaPOS.Shared.Dtos;

// DTO = dữ liệu gửi qua API. Không trả thẳng Entity ra ngoài.
public record MovieDto(int Id, string Title, int DurationMinutes, string Format, string AgeRating);

public record ShowtimeDto(
    int Id,
    int MovieId,
    string MovieTitle,
    string Format,
    int RoomId,
    string RoomName,
    DateTime StartAtLocal,   // giờ Việt Nam để hiển thị
    DateTime EndAtLocal);
