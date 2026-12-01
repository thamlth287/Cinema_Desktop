using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Controllers;

[ApiController]
[Authorize(Roles = Roles.CinemaManager)]
[Route("api/manage/terminals")]
public class TerminalAccessController(AppDbContext db) : ControllerBase
{
    private int CinemaId => User.GetCinemaId() ?? throw new UnauthorizedAccessException();

    [HttpPost]
    public async Task<IActionResult> Register(RegisterTerminalRequest request)
    {
        var code = request.Code.Trim().ToUpperInvariant();
        var name = request.Name.Trim();
        var counter = request.Counter.Trim();
        if (code.Length is < 1 or > 32 || !code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            || name.Length is < 1 or > 100 || counter.Length is < 1 or > 100)
            return BadRequest(new ApiError("Nhập mã máy (chữ, số, dấu gạch), tên máy và tên quầy hợp lệ."));

        db.PosTerminals.Add(new PosTerminal { Code = code, Name = name, Counter = counter, CinemaId = CinemaId });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return Conflict(new ApiError("Mã máy POS đã được đăng ký."));
        }
        return NoContent();
    }

    [HttpGet("staff")]
    public Task<List<TerminalStaffDto>> Staff() => StaffQuery().OrderBy(e => e.Code)
        .Select(e => new TerminalStaffDto(e.Code, e.FullName)).ToListAsync();

    [HttpGet("{terminalId:int}/grants")]
    public async Task<ActionResult<List<TerminalGrantDto>>> Grants(int terminalId)
    {
        if (!await OwnsTerminalAsync(terminalId)) return NotFound();
        var now = DateTime.UtcNow;
        return await db.PosAccessGrants.Where(g => g.TerminalId == terminalId)
            .OrderByDescending(g => g.ValidFromUtc).ThenBy(g => g.Employee.Code)
            .Select(g => new TerminalGrantDto(g.Id, g.Employee.Code, g.Employee.FullName,
                g.ValidFromUtc + SeedData.VnOffset, g.ValidToUtc + SeedData.VnOffset, g.ShiftId,
                g.IsRevoked ? "Đã thu hồi" : g.ValidToUtc <= now ? "Hết hạn"
                    : g.ValidFromUtc > now ? "Sắp hiệu lực" : "Đang hiệu lực"))
            .ToListAsync();
    }

    [HttpPost("{terminalId:int}/grants")]
    public async Task<IActionResult> Grant(int terminalId, GrantTerminalAccessRequest request)
    {
        var codes = request.EmployeeCodes.Select(c => c?.Trim().ToUpperInvariant()).Distinct().ToList();
        var from = request.ValidFrom.UtcDateTime;
        var to = request.ValidTo.UtcDateTime;
        if (codes.Count is < 1 or > 100 || (!request.AsShift && codes.Count != 1)
            || codes.Any(c => string.IsNullOrWhiteSpace(c) || c.Length > 32)
            || to <= from || to <= DateTime.UtcNow || from.Year < 2000 || to.Year >= 9999)
            return BadRequest(new ApiError("Chọn nhân viên và khoảng thời gian có giờ kết thúc hợp lệ."));

        await using var transaction = await db.Database.BeginTransactionAsync();
        var terminal = await db.PosTerminals.FromSqlInterpolated(
            $"SELECT * FROM PosTerminals WITH (UPDLOCK, HOLDLOCK) WHERE Id = {terminalId} AND CinemaId = {CinemaId}")
            .AsNoTracking().SingleOrDefaultAsync();
        if (terminal is null) return NotFound();
        var employees = await StaffQuery().Where(e => codes.Contains(e.Code)).Select(e => e.Id).ToListAsync();
        if (employees.Count != codes.Count)
            return BadRequest(new ApiError("Có mã nhân viên không thuộc rạp hoặc tài khoản đã bị khóa."));
        if (await db.PosAccessGrants.AnyAsync(g => g.TerminalId == terminalId && employees.Contains(g.EmployeeId)
            && !g.IsRevoked && g.ValidFromUtc == from && g.ValidToUtc == to))
            return Conflict(new ApiError("Đã có nhân viên được cấp quyền trên máy trong đúng khung giờ này."));

        Guid? shiftId = request.AsShift ? Guid.NewGuid() : null;
        db.PosAccessGrants.AddRange(employees.Select(id => new PosAccessGrant
        {
            EmployeeId = id, TerminalId = terminalId, ValidFromUtc = from, ValidToUtc = to, ShiftId = shiftId,
        }));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return NoContent();
    }

    [HttpPost("{terminalId:int}/grants/{grantId:int}/revoke")]
    public Task<IActionResult> Revoke(int terminalId, int grantId) =>
        RevokeAsync(GrantsForTerminal(terminalId).Where(g => g.Id == grantId));

    [HttpPost("{terminalId:int}/shifts/{shiftId:guid}/revoke")]
    public Task<IActionResult> RevokeShift(int terminalId, Guid shiftId) =>
        RevokeAsync(GrantsForTerminal(terminalId).Where(g => g.ShiftId == shiftId));

    private IQueryable<PosAccessGrant> GrantsForTerminal(int terminalId) =>
        db.PosAccessGrants.Where(g => g.TerminalId == terminalId && g.Terminal.CinemaId == CinemaId);

    private static async Task<IActionResult> RevokeAsync(IQueryable<PosAccessGrant> grants)
    {
        if (!await grants.AnyAsync()) return new NotFoundResult();
        await grants.Where(g => !g.IsRevoked).ExecuteUpdateAsync(s => s.SetProperty(g => g.IsRevoked, true));
        return new NoContentResult();
    }

    private IQueryable<Employee> StaffQuery() =>
        db.Employees.Where(e => e.CinemaId == CinemaId && e.Role == Roles.Staff && e.IsActive);

    private Task<bool> OwnsTerminalAsync(int terminalId) =>
        db.PosTerminals.AnyAsync(t => t.Id == terminalId && t.CinemaId == CinemaId);
}
