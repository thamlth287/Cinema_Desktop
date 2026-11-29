using System.Security.Claims;

namespace CinemaPOS.Api.Auth;

// Đọc thông tin người dùng từ token. Controller KHÔNG tin cinemaId do app gửi lên.
public static class ClaimsExtensions
{
    public static int? GetIntClaim(this ClaimsPrincipal user, string type) =>
        int.TryParse(user.FindFirstValue(type), out var v) ? v : null;

    public static int? GetCinemaId(this ClaimsPrincipal user) => user.GetIntClaim(AppClaims.CinemaId);
    public static int? GetRegionId(this ClaimsPrincipal user) => user.GetIntClaim(AppClaims.RegionId);
    public static int? GetEmployeeId(this ClaimsPrincipal user) => user.GetIntClaim(AppClaims.EmployeeId);
    public static int? GetTerminalId(this ClaimsPrincipal user) => user.GetIntClaim(AppClaims.TerminalId);
}
