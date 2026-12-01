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
[Route("api/members")]
[Authorize(Roles = $"{Roles.Staff},{Roles.CinemaManager}")]
public class MembersController(AppDbContext db) : ControllerBase
{
    // GET /api/members/search?q=0912... — tra cứu bằng mã thành viên hoặc số điện thoại (phím Member)
    [HttpGet("search")]
    public async Task<List<MemberDto>> Search([FromQuery] string q)
    {
        q = (q ?? "").Trim();
        if (q.Length < 3) return [];
        return await db.Members
            .Where(m => m.Phone.Contains(q) || m.Code == q.ToUpper())
            .OrderBy(m => m.FullName).Take(20)
            .Select(m => new MemberDto(m.Id, m.Code, m.FullName, m.Phone, m.Email, m.Points))
            .ToListAsync();
    }

    // POST /api/members/quick — Quick Membership: tên + SĐT, kiểm tra trùng, tạo mã nhanh (mục 3.7 spec)
    [HttpPost("quick")]
    [TerminalActive]
    [Authorize(Roles = Roles.Staff)]
    public async Task<ActionResult<MemberDto>> Quick(QuickMemberRequest req)
    {
        var name = req.FullName.Trim();
        var phone = new string(req.Phone.Where(char.IsDigit).ToArray());
        if (name.Length < 2) return BadRequest(new ApiError("Nhập họ tên khách."));
        if (phone.Length is < 9 or > 11) return BadRequest(new ApiError("Số điện thoại không hợp lệ."));
        if (await db.Members.AnyAsync(m => m.Phone == phone))
            return Conflict(new ApiError($"Số {phone} đã là thành viên. Dùng phím Member để tra cứu."));

        var next = await db.Members.CountAsync() + 1;
        var m = new Member
        {
            Code = $"TV{next:0000}", FullName = name, Phone = phone,
            Email = string.IsNullOrWhiteSpace(req.Email) ? null : req.Email.Trim(),
            CreatedAtUtc = DateTime.UtcNow, CreatedByEmployeeId = User.GetEmployeeId(),
        };
        db.Members.Add(m);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Conflict(new ApiError("Số điện thoại hoặc mã thành viên vừa bị trùng, thử lại.")); }
        return new MemberDto(m.Id, m.Code, m.FullName, m.Phone, m.Email, m.Points);
    }
}
