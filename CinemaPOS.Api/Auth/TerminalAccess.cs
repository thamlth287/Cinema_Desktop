using System.Security.Claims;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;

namespace CinemaPOS.Api.Auth;

internal static class TerminalAccess
{
    internal const string DeniedMessage = "Quyền sử dụng máy POS đã hết hạn hoặc bị thu hồi.";
    internal const string RevokedMessage = "Quản lý rạp đã đăng xuất phiên bán hàng trên máy này từ xa.";
    internal const string PausedMessage = "Máy POS đang tạm ngưng nhận đơn mới theo lệnh quản lý rạp. Vẫn có thể lấy vé online, tra QR và in lại.";

    /// <summary>Phiên bị thu hồi khi đăng nhập trước lệnh "Đăng xuất từ xa" (token cũ không có loginAt cũng bị coi là cũ).</summary>
    internal static bool IsRevoked(ClaimsPrincipal user, DateTime? revokedAtUtc)
    {
        if (revokedAtUtc is not { } revoked) return false;
        if (!long.TryParse(user.FindFirst(AppClaims.LoginAt)?.Value, out var ms)) return true;
        return DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime < DateTime.SpecifyKind(revoked, DateTimeKind.Utc);
    }

    internal static IQueryable<PosAccessGrant> CurrentGrants(AppDbContext db, int terminalId, int employeeId, DateTime now) =>
        db.PosAccessGrants.Where(g => g.TerminalId == terminalId && g.EmployeeId == employeeId
            && !g.IsRevoked && g.Employee.IsActive && g.ValidFromUtc <= now && now < g.ValidToUtc);
}
