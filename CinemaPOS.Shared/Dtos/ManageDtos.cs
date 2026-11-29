namespace CinemaPOS.Shared.Dtos;

// ===== Máy POS =====
public record HeartbeatResultDto(string TerminalCode, string Status);

public record TerminalDto(
    int Id, string Code, string Name, string Counter,
    string Status,                 // Online / Offline / Locked (Offline = quá 60 giây không có heartbeat)
    DateTime? LastSeenLocal,
    string? CurrentEmployee);

// ===== Dashboard rạp (MGR-01) =====
public record CinemaDashboardDto(
    string CinemaCode, string CinemaName, DateOnly BusinessDate,
    int Rooms, int Showtimes, int TicketsSold, int Orders,
    decimal TicketRevenue, decimal ProductRevenue, decimal Refunds, decimal NetRevenue,
    int TerminalsOnline, int TerminalsOffline, int TerminalsLocked);

// ===== Suất chiếu (MGR-03) =====
public record RoomDto(int Id, string Name, int Capacity);

public record ManagerShowtimeDto(
    int Id, string MovieTitle, string Format, string RoomName,
    DateTime StartAtLocal, DateTime EndAtLocal, int SoldSeats, int Capacity);

public record CreateShowtimeRequest(int MovieId, int RoomId, DateTime StartAtLocal);

// ===== Khu vực (REG-01 → REG-04) =====
public record RegionCinemaDto(
    int Id, string Code, string Name, string Address, int Rooms, bool IsDemo,
    string? ManagerName, string? ManagerPhone,
    int Orders, decimal TicketRevenue, decimal ProductRevenue, decimal Refunds, decimal NetRevenue);

public record RegionOverviewDto(
    string RegionName, DateOnly From, DateOnly To, int CinemaCount,
    decimal TotalTicketRevenue, decimal TotalProductRevenue, decimal TotalNetRevenue,
    List<RegionCinemaDto> Cinemas);
