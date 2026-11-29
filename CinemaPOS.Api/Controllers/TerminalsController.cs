using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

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
        if (User.GetTerminalId() is not int tid || await db.PosTerminals.FindAsync(tid) is not { } t)
            return Forbid();

        t.LastSeenAtUtc = DateTime.UtcNow;
        if (t.Status != TerminalStatus.Locked)
        {
            t.Status = TerminalStatus.Online;
            t.CurrentEmployeeId = User.GetEmployeeId();
        }
        await db.SaveChangesAsync();
        return new HeartbeatResultDto(t.Code, t.Status);
    }
}
