using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;

namespace CinemaPOS.Api.Auth;

internal static class TerminalAccess
{
    internal const string DeniedMessage = "Quyền sử dụng máy POS đã hết hạn hoặc bị thu hồi.";

    internal static IQueryable<PosAccessGrant> CurrentGrants(AppDbContext db, int terminalId, int employeeId, DateTime now) =>
        db.PosAccessGrants.Where(g => g.TerminalId == terminalId && g.EmployeeId == employeeId
            && !g.IsRevoked && g.Employee.IsActive && g.ValidFromUtc <= now && now < g.ValidToUtc);
}
