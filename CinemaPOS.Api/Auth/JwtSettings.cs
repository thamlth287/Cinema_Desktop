namespace CinemaPOS.Api.Auth;

// Đọc từ mục "Jwt" trong appsettings.json
public class JwtSettings
{
    public string Issuer { get; set; } = "";
    public string Audience { get; set; } = "";
    public string Key { get; set; } = "";       // tối thiểu 32 ký tự
    public int ExpireHours { get; set; } = 12;  // 1 ca làm việc
}

// Tên các claim nằm trong token
public static class AppClaims
{
    public const string EmployeeId = "employeeId";
    public const string EmployeeCode = "employeeCode";
    public const string Name = "name";
    public const string Role = "role";
    public const string CinemaId = "cinemaId";
    public const string RegionId = "regionId";
    public const string TerminalId = "terminalId";
    public const string LoginAt = "loginAt";        // thời điểm đăng nhập (Unix ms), để thu hồi phiên từ xa
}
