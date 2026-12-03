using System.Text;
using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

public sealed record MemberAccountResult(Member? Member, string? Error);

/// <summary>
/// Tài khoản thành viên trên Cổng khách (vai trò Khách hàng, mục 2.1).
/// - Khách mới: đăng ký bằng họ tên + SĐT + mật khẩu, hệ thống cấp mã thành viên.
/// - Thẻ tạo nhanh tại quầy (Quick Membership) chưa có mật khẩu: kích hoạt bằng SĐT + mã in trên thẻ.
/// - Đăng nhập bằng mã thành viên hoặc SĐT.
/// </summary>
public sealed class MemberAccountService(AppDbContext db, IConfiguration configuration)
{
    public const int MinPasswordLength = 8;
    private static readonly string MissingPasswordHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"));

    public static string NormalizePhone(string? phone) => new((phone ?? "").Where(char.IsAsciiDigit).ToArray());

    private static bool PasswordFits(string? password) =>
        password is { Length: >= 1 } && Encoding.UTF8.GetByteCount(password) <= 72;

    public async Task<Member?> VerifyAsync(string? login, string? password, CancellationToken ct)
    {
        login = login?.Trim();
        if (string.IsNullOrEmpty(login) || login.Length > 32 || !PasswordFits(password)) return null;
        var code = login.ToUpperInvariant();
        var phone = NormalizePhone(login);
        Member? member = null;
        if (code.All(char.IsAsciiLetterOrDigit))
            member = await db.Members.SingleOrDefaultAsync(m => m.Code == code, ct);
        if (member is null && phone.Length is >= 9 and <= 11)
            member = await db.Members.SingleOrDefaultAsync(m => m.Phone == phone, ct);

        // Mật khẩu lưu trong DB; cấu hình CustomerPortal:PasswordHashes:{mã} vẫn được hỗ trợ cho bản cũ.
        var hash = member?.PasswordHash ?? (member is null ? null : configuration[$"CustomerPortal:PasswordHashes:{member.Code}"]);
        // Luôn chạy BCrypt kể cả khi không có tài khoản để không lộ thông tin qua thời gian phản hồi.
        bool ok = BCrypt.Net.BCrypt.Verify(password, hash ?? MissingPasswordHash);
        return ok && hash is not null ? member : null;
    }

    public async Task<MemberAccountResult> RegisterAsync(string? fullName, string? phone, string? password,
        string? cardCode, CancellationToken ct)
    {
        var name = fullName?.Trim() ?? "";
        var digits = NormalizePhone(phone);
        if (name.Length is < 2 or > 100) return new(null, "Nhập họ tên từ 2 đến 100 ký tự.");
        if (digits.Length is < 9 or > 11) return new(null, "Số điện thoại không hợp lệ.");
        if (password is null || password.Length < MinPasswordLength || !PasswordFits(password))
            return new(null, $"Mật khẩu cần ít nhất {MinPasswordLength} ký tự.");

        var hash = BCrypt.Net.BCrypt.HashPassword(password);
        var existing = await db.Members.SingleOrDefaultAsync(m => m.Phone == digits, ct);
        if (existing is not null)
        {
            if (existing.PasswordHash is not null || configuration[$"CustomerPortal:PasswordHashes:{existing.Code}"] is not null)
                return new(null, "Số điện thoại này đã có tài khoản. Hãy đăng nhập.");
            // Thẻ tạo tại quầy: phải nhập đúng mã in trên thẻ thì mới được đặt mật khẩu.
            if (!string.Equals(cardCode?.Trim(), existing.Code, StringComparison.OrdinalIgnoreCase))
                return new(null, "Số điện thoại đã đăng ký tại quầy. Nhập mã thành viên in trên thẻ để kích hoạt.");
            int changed = await db.Members.Where(m => m.Id == existing.Id && m.PasswordHash == null)
                .ExecuteUpdateAsync(u => u.SetProperty(m => m.PasswordHash, hash), ct);
            if (changed == 0) return new(null, "Tài khoản vừa được kích hoạt. Hãy đăng nhập.");
            existing.PasswordHash = hash;
            return new(existing, null);
        }

        for (int attempt = 0; attempt < 3; attempt++)
        {
            var next = await db.Members.CountAsync(ct) + 1 + attempt;
            var member = new Member { Code = $"TV{next:0000}", FullName = name, Phone = digits,
                PasswordHash = hash, CreatedAtUtc = DateTime.UtcNow };
            db.Members.Add(member);
            try
            {
                await db.SaveChangesAsync(ct);
                return new(member, null);
            }
            catch (DbUpdateException)
            {
                db.Entry(member).State = EntityState.Detached;
                if (await db.Members.AnyAsync(m => m.Phone == digits, ct))
                    return new(null, "Số điện thoại này vừa được đăng ký. Hãy đăng nhập.");
            }
        }
        return new(null, "Chưa tạo được mã thành viên. Hãy thử lại.");
    }
}
