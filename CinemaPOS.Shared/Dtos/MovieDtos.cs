namespace CinemaPOS.Shared.Dtos;

// DTO = dữ liệu gửi qua API. Không trả thẳng Entity ra ngoài.
public record MovieDto(int Id, string Title, int DurationMinutes, string Format, string AgeRating,
    string Genre = "", string Description = "", bool HasTrailer = false);

public record ShowtimeDto(
    int Id,
    int MovieId,
    string MovieTitle,
    string Format,
    int RoomId,
    string RoomName,
    DateTime StartAtLocal,   // giờ Việt Nam để hiển thị
    DateTime EndAtLocal, bool HasTrailer = false);

// Phím Timeline (mục 3.5): các suất sắp chiếu gần nhất để tư vấn nhanh tại quầy
public record UpcomingShowtimeDto(
    int Id, string MovieTitle, string Format, string AgeRating, string RoomName,
    DateTime StartAtLocal, DateTime EndAtLocal, int MinutesToStart, int FreeSeats, int TotalSeats)
{
    public string StartsIn => MinutesToStart <= 0 ? $"Đã chiếu {-MinutesToStart} phút"
        : MinutesToStart < 60 ? $"Còn {MinutesToStart} phút" : $"Còn {MinutesToStart / 60} giờ {MinutesToStart % 60:00} phút";
    public string SeatsText => $"{FreeSeats}/{TotalSeats} ghế trống";
}
