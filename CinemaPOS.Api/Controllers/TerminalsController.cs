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
    [HttpPost("cash-drawer/open")]
    public async Task<IActionResult> OpenCashDrawer([FromBody] string reason)
    {
        if (User.GetTerminalId() is not int terminal || User.GetEmployeeId() is not int employee ||
            User.GetCinemaId() is not int cinema) return Forbid();
        reason = reason.Trim();
        if (reason.Length is 0 or > 500)
            return BadRequest(new ApiError("Nhập lý do mở két từ 1 đến 500 ký tự."));

        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var now = DateTime.UtcNow;
        var allowed = await TerminalAccess.CurrentGrants(db, terminal, employee, now)
            .AnyAsync(g => g.Terminal.CinemaId == cinema && g.Employee.CinemaId == cinema &&
                g.Employee.Role == Roles.Staff && g.Terminal.Status != TerminalStatus.Locked);
        if (!allowed) return StatusCode(StatusCodes.Status423Locked,
            new ApiError("Máy POS bị khóa hoặc nhân viên không có quyền sử dụng máy này."));
        db.AuditLogs.Add(new AuditLog { Action = "ManualCashDrawerOpen", Reason = reason,
            CinemaId = cinema, EmployeeId = employee, TerminalId = terminal, CreatedAtUtc = now });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return NoContent();
    }

    // POST /api/terminals/heartbeat — máy POS báo "còn sống" mỗi 10 giây, nhận lại trạng thái (mục 10 spec)
    [HttpPost("heartbeat")]
    public async Task<ActionResult<HeartbeatResultDto>> Heartbeat()
    {
        if (User.GetTerminalId() is not int tid || User.GetEmployeeId() is not int employeeId
            || await db.PosTerminals.AsNoTracking().SingleOrDefaultAsync(t => t.Id == tid) is not { } t)
            return Forbid();

        // MGR-06: phiên đã bị quản lý đăng xuất từ xa → máy POS kết thúc phiên (423)
        if (TerminalAccess.IsRevoked(User, t.SessionsRevokedAtUtc))
            return StatusCode(StatusCodes.Status423Locked, new ApiError(TerminalAccess.RevokedMessage));

        var now = DateTime.UtcNow;
        var terminal = db.PosTerminals.Where(p => p.Id == tid && p.Status != TerminalStatus.Locked);
        var grants = TerminalAccess.CurrentGrants(db, tid, employeeId, now);
        var updated = await terminal.Where(p => grants.Any()).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.LastSeenAtUtc, now).SetProperty(p => p.Status, TerminalStatus.Online)
            .SetProperty(p => p.CurrentEmployeeId, employeeId));
        if (updated > 0)
            return new HeartbeatResultDto(t.Code, TerminalStatus.Online, t.AcceptingOrders, await TakeNoticesAsync(tid, now));

        await terminal.Where(p => p.CurrentEmployeeId == employeeId && !grants.Any()).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.Status, TerminalStatus.Offline).SetProperty(p => p.CurrentEmployeeId, (int?)null));
        if (await db.PosTerminals.AnyAsync(p => p.Id == tid && p.Status == TerminalStatus.Locked))
            return new HeartbeatResultDto(t.Code, TerminalStatus.Locked);
        return StatusCode(StatusCodes.Status423Locked, new ApiError(TerminalAccess.DeniedMessage));
    }

    // Thông báo quản lý gửi trong 1 giờ gần nhất mà máy chưa nhận; đánh dấu đã nhận để không hiện lại.
    private async Task<List<string>> TakeNoticesAsync(int terminalId, DateTime now)
    {
        var pending = await db.PosCommands.Where(c => c.TerminalId == terminalId && c.Action == "Notify"
                && c.DeliveredAtUtc == null && c.CreatedAtUtc > now.AddHours(-1))
            .OrderBy(c => c.Id).Take(5).ToListAsync();
        if (pending.Count == 0) return [];
        var ids = pending.Select(c => c.Id).ToList();
        await db.PosCommands.Where(c => ids.Contains(c.Id) && c.DeliveredAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.DeliveredAtUtc, now));
        return pending.Select(c => c.Message ?? "").Where(m => m.Length > 0).ToList();
    }
}
