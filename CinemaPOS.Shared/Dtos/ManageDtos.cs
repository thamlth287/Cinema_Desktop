namespace CinemaPOS.Shared.Dtos;

// ===== Máy POS =====
// AcceptingOrders = false: quản lý tạm ngưng nhận đơn mới; Notices: thông báo quản lý gửi tới máy (MGR-06)
public record HeartbeatResultDto(string TerminalCode, string Status, bool AcceptingOrders = true, List<string>? Notices = null);

public record TerminalDto(
    int Id, string Code, string Name, string Counter,
    string Status,                 // Online / Offline / Locked (Offline = quá 60 giây không có heartbeat)
    DateTime? LastSeenLocal,
    string? CurrentEmployee,
    bool AcceptingOrders = true);

// ===== Điều khiển máy POS từ xa (MGR-06) =====
public record TerminalOrdersRequest(bool Accepting);
public record TerminalNoticeRequest(string Message);

public record RegisterTerminalRequest(string Code, string Name, string Counter);
public record TerminalStaffDto(string Code, string FullName);
public record GrantTerminalAccessRequest(List<string> EmployeeCodes, DateTimeOffset ValidFrom,
    DateTimeOffset ValidTo, bool AsShift);
public record TerminalGrantDto(int Id, string EmployeeCode, string EmployeeName, DateTime ValidFromLocal,
    DateTime ValidToLocal, Guid? ShiftId, string Status);

// ===== Dashboard rạp (MGR-01) =====
public record CinemaDashboardDto(
    string CinemaCode, string CinemaName, DateOnly BusinessDate,
    int Rooms, int Showtimes, int TicketsSold, int Orders,
    decimal TicketRevenue, decimal ProductRevenue, decimal Refunds, decimal NetRevenue,
    int TerminalsOnline, int TerminalsOffline, int TerminalsLocked,
    int RefundCount = 0, int ReprintCount = 0, int ManualCashDrawerCount = 0,
    decimal GiftCardSales = 0, int GiftCardSaleCount = 0);   // bán Gift Card: hạch toán riêng, không cộng vào doanh thu thuần

// ===== Suất chiếu (MGR-03) =====
public record RoomDto(int Id, string Name, int Capacity);

public record ManagerShowtimeDto(
    int Id, string MovieTitle, string Format, string RoomName,
    DateTime StartAtLocal, DateTime EndAtLocal, int SoldSeats, int Capacity, int MovieId = 0, int RoomId = 0);

public record CreateShowtimeRequest(int MovieId, int RoomId, DateTime StartAtLocal);

public record SaveMovieRequest(string Title, int DurationMinutes, string Format, string AgeRating,
    string? Genre, string? Description);

// ===== Khu vực (REG-01 → REG-04) =====
// Ma trận quyền 2.2 + mục 6.1: quản lý khu vực xem thống kê đánh giá phim theo rạp (chỉ đọc)
public record RegionReviewStatDto(int CinemaId, string CinemaCode, string CinemaName, bool IsDemo,
    int ReviewCount, int PublicCount, double? AverageRating, int SpoilerCount, int HiddenCount, int PendingCount,
    int PositiveCount, int NegativeCount);

public record RegionCinemaDto(
    int Id, string Code, string Name, string Address, int Rooms, bool IsDemo,
    string? ManagerName, string? ManagerPhone,
    int Orders, decimal TicketRevenue, decimal ProductRevenue, decimal Refunds, decimal NetRevenue,
    int RefundCount = 0, int ReprintCount = 0, int ManualCashDrawerCount = 0);

public record RegionOverviewDto(
    string RegionName, DateOnly From, DateOnly To, int CinemaCount,
    decimal TotalTicketRevenue, decimal TotalProductRevenue, decimal TotalNetRevenue,
    List<RegionCinemaDto> Cinemas)
{
    public decimal TotalRefundAmount => Cinemas.Sum(c => c.Refunds);
    public int TotalRefundCount => Cinemas.Sum(c => c.RefundCount);
    public int TotalReprintCount => Cinemas.Sum(c => c.ReprintCount);
    public int TotalManualCashDrawerCount => Cinemas.Sum(c => c.ManualCashDrawerCount);
}
