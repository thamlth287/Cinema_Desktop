namespace CinemaPOS.Shared.Dtos;

public record LoginRequest(string EmployeeCode, string Password, string? TerminalCode);

public record LoginResponse(
    string Token,
    DateTime ExpiresAtUtc,
    int EmployeeId,
    string EmployeeCode,
    string FullName,
    string Role,
    int? CinemaId,
    string? CinemaCode,
    string? CinemaName,
    int? RegionId,
    string? RegionName,
    string? TerminalCode);

// Thông báo lỗi API trả về cho app
public record ApiError(string Message);
