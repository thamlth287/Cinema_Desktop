using CinemaPOS.Api.Auth;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Api.Services;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(AppDbContext db, TokenService tokens) : ControllerBase
{
    // POST /api/auth/login — quy trình cấp quyền POS mục 2.3 spec, test TC-01
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest req)
    {
        var emp = await db.Employees
            .Include(e => e.Cinema)
            .Include(e => e.Region)
            .FirstOrDefaultAsync(e => e.Code == req.EmployeeCode.Trim());

        // Không nói rõ sai mã hay sai mật khẩu để tránh dò tài khoản
        if (emp is null || !BCrypt.Net.BCrypt.Verify(req.Password, emp.PasswordHash))
            return Unauthorized(new ApiError("Sai mã nhân viên hoặc mật khẩu."));
        if (!emp.IsActive)
            return Unauthorized(new ApiError("Tài khoản đã bị khóa."));

        PosTerminal? terminal = null;

        // Nhân viên bán hàng bắt buộc đăng nhập tại máy POS đã được cấp quyền
        if (emp.Role == Roles.Staff)
        {
            if (string.IsNullOrWhiteSpace(req.TerminalCode))
                return Forbid403("Nhân viên bán hàng phải đăng nhập tại máy POS.");

            var terminalCode = req.TerminalCode.Trim().ToUpperInvariant();
            terminal = await db.PosTerminals.FirstOrDefaultAsync(t => t.Code == terminalCode);
            if (terminal is null)
                return Forbid403($"Máy POS '{req.TerminalCode}' chưa được đăng ký.");
            if (terminal.CinemaId != emp.CinemaId)
                return Forbid403("Bạn không thuộc rạp của máy POS này.");
            if (terminal.Status == TerminalStatus.Locked)
                return Forbid403("Máy POS đang bị khóa. Liên hệ quản lý rạp.");

            var now = DateTime.UtcNow;
            var grants = TerminalAccess.CurrentGrants(db, terminal.Id, emp.Id, now);
            var updated = await db.PosTerminals.Where(t => t.Id == terminal.Id && t.Status != TerminalStatus.Locked
                    && grants.Any())
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TerminalStatus.Online)
                    .SetProperty(t => t.LastSeenAtUtc, now).SetProperty(t => t.CurrentEmployeeId, emp.Id));
            if (updated == 0)
                return Forbid403("Bạn chưa được cấp quyền dùng máy POS này hoặc quyền đã hết hạn.");
        }

        var (token, expires) = tokens.Create(emp, terminal);
        return new LoginResponse(
            token, expires, emp.Id, emp.Code, emp.FullName, emp.Role,
            emp.CinemaId, emp.Cinema?.Code, emp.Cinema?.Name,
            emp.RegionId, emp.Region?.Name, terminal?.Code);
    }

    // POST /api/auth/logout — máy POS chuyển Offline
    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        if (User.GetTerminalId() is int tid && User.GetEmployeeId() is int employeeId)
            await db.PosTerminals.Where(t => t.Id == tid && t.Status != TerminalStatus.Locked
                    && t.CurrentEmployeeId == employeeId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TerminalStatus.Offline)
                    .SetProperty(t => t.CurrentEmployeeId, (int?)null));
        return NoContent();
    }

    // GET /api/auth/me — kiểm tra token đang chứa gì
    [HttpGet("me")]
    [Authorize]
    public IActionResult Me() =>
        Ok(User.Claims.ToDictionary(c => c.Type, c => c.Value));

    private ObjectResult Forbid403(string message) =>
        StatusCode(StatusCodes.Status403Forbidden, new ApiError(message));
}
