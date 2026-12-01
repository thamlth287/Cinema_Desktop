using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Controllers;

[ApiController]
[Route("api/terminals")]
[Authorize(Roles = Roles.Staff)]
public class TerminalsController(AppDbContext db) : ControllerBase
{
    // POST /api/terminals/heartbeat — máy POS báo "còn sống" mỗi 10 giây, nhận lại trạng thái (mục 10 spec)
    [HttpPost("heartbeat")]
    public async Task<ActionResult<HeartbeatResultDto>> Heartbeat()
    {
        if (User.GetTerminalId() is not int tid || User.GetEmployeeId() is not int employeeId
            || await db.PosTerminals.AsNoTracking().SingleOrDefaultAsync(t => t.Id == tid) is not { } t)
            return Forbid();

        var now = DateTime.UtcNow;
        var terminal = db.PosTerminals.Where(p => p.Id == tid && p.Status != TerminalStatus.Locked);
        var grants = TerminalAccess.CurrentGrants(db, tid, employeeId, now);
        var updated = await terminal.Where(p => grants.Any()).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.LastSeenAtUtc, now).SetProperty(p => p.Status, TerminalStatus.Online)
            .SetProperty(p => p.CurrentEmployeeId, employeeId));
        if (updated > 0) return new HeartbeatResultDto(t.Code, TerminalStatus.Online);

        await terminal.Where(p => p.CurrentEmployeeId == employeeId && !grants.Any()).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.Status, TerminalStatus.Offline).SetProperty(p => p.CurrentEmployeeId, (int?)null));
        if (await db.PosTerminals.AnyAsync(p => p.Id == tid && p.Status == TerminalStatus.Locked))
            return new HeartbeatResultDto(t.Code, TerminalStatus.Locked);
        return StatusCode(StatusCodes.Status423Locked, new ApiError(TerminalAccess.DeniedMessage));
    }
}
