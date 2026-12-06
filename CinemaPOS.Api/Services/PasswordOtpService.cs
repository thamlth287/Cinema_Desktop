using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using CinemaPOS.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace CinemaPOS.Api.Services;

/// <summary>Cấu hình "PasswordReset" trong appsettings.json.</summary>
public sealed class PasswordResetOptions
{
    /// <summary>"Dev" (miễn phí: mã ghi ra log API và hiện trên app khi chạy Development) hoặc "Telegram" (Telegram Gateway, ~0,01 USD/mã).</summary>
    public string Sender { get; set; } = "Dev";
    public int OtpMinutes { get; set; } = 5;
    public int ResendSeconds { get; set; } = 60;
    public int MaxAttempts { get; set; } = 5;
    public string TelegramToken { get; set; } = "";
}

public sealed record OtpSendResult(bool Ok, string? Error = null);

/// <summary>Kênh gửi mã OTP tới số điện thoại của khách.</summary>
public interface IOtpSender
{
    /// <summary>true: mã không được gửi thật (chế độ thử) nên API trả mã về cho app hiển thị.</summary>
    bool IsDemo { get; }
    Task<OtpSendResult> SendAsync(string phone, string code, TimeSpan ttl, CancellationToken ct);
}

/// <summary>Chế độ thử (miễn phí): không gửi SMS, chỉ ghi mã ra log của API.</summary>
public sealed class DevOtpSender(ILogger<DevOtpSender> logger) : IOtpSender
{
    public bool IsDemo => true;
    public Task<OtpSendResult> SendAsync(string phone, string code, TimeSpan ttl, CancellationToken ct)
    {
        logger.LogWarning("[OTP thử] Mã đặt lại mật khẩu cho {Phone}: {Code} (hết hạn sau {Minutes} phút)", phone, code, ttl.TotalMinutes);
        return Task.FromResult(new OtpSendResult(true));
    }
}

/// <summary>
/// Gửi mã qua Telegram Gateway (https://core.telegram.org/gateway): khách nhận mã trong Telegram của số điện thoại đó.
/// Chỉ dùng được khi số điện thoại có tài khoản Telegram. Cần token trong PasswordReset:TelegramToken.
/// </summary>
public sealed class TelegramOtpSender(HttpClient http, PasswordResetOptions options, ILogger<TelegramOtpSender> logger) : IOtpSender
{
    public bool IsDemo => false;

    public async Task<OtpSendResult> SendAsync(string phone, string code, TimeSpan ttl, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(options.TelegramToken)) return new(false, "Chưa cấu hình PasswordReset:TelegramToken.");
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://gatewayapi.telegram.org/sendVerificationMessage")
        {
            Content = JsonContent.Create(new { phone_number = ToE164(phone), code, ttl = (int)ttl.TotalSeconds }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.TelegramToken);
        try
        {
            using var response = await http.SendAsync(request, ct);
            var body = await response.Content.ReadFromJsonAsync<GatewayResponse>(ct);
            if (body?.Ok == true) return new(true);
            logger.LogWarning("Telegram Gateway từ chối gửi OTP: {Error}", body?.Error);
            return new(false, body?.Error == "PHONE_NUMBER_NOT_FOUND"
                ? "Số điện thoại này chưa dùng Telegram nên không nhận được mã."
                : "Chưa gửi được mã OTP. Vui lòng thử lại sau.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            logger.LogWarning(ex, "Không gọi được Telegram Gateway");
            return new(false, "Chưa gửi được mã OTP. Vui lòng thử lại sau.");
        }
    }

    /// <summary>0912345678 → +84912345678.</summary>
    public static string ToE164(string digits) =>
        digits.StartsWith("84", StringComparison.Ordinal) ? "+" + digits : digits.StartsWith('0') ? "+84" + digits[1..] : "+" + digits;

    private sealed record GatewayResponse([property: JsonPropertyName("ok")] bool Ok, [property: JsonPropertyName("error")] string? Error);
}

public sealed record OtpRequestResult(bool Ok, string Message, int ResendSeconds, string? DemoCode = null);

/// <summary>
/// Quên mật khẩu bằng OTP gửi tới số điện thoại thành viên, và đổi mật khẩu khi đã đăng nhập.
/// Mã OTP 6 số chỉ lưu dạng băm trong bộ nhớ của API (không ghi DB), hết hạn sau vài phút, sai quá số lần cho phép thì hủy.
/// </summary>
public sealed class PasswordOtpService(AppDbContext db, IMemoryCache cache, IOtpSender sender, PasswordResetOptions options,
    IWebHostEnvironment env)
{
    private sealed class Entry
    {
        public required int MemberId { get; init; }
        public required byte[] CodeHash { get; init; }
        public required DateTime ExpiresUtc { get; init; }
        public required DateTime SentUtc { get; init; }
        public int Attempts { get; set; }
    }

    private static string Key(string phone) => "pwd-otp:" + phone;
    private static byte[] Hash(string phone, string code) => SHA256.HashData(Encoding.UTF8.GetBytes(phone + ":" + code));

    private static bool PasswordFits(string? password) =>
        password is not null && password.Length >= MemberAccountService.MinPasswordLength && Encoding.UTF8.GetByteCount(password) <= 72;

    public async Task<OtpRequestResult> RequestAsync(string? phoneInput, CancellationToken ct)
    {
        var phone = MemberAccountService.NormalizePhone(phoneInput);
        if (phone.Length is < 9 or > 11) return new(false, "Số điện thoại không hợp lệ.", 0);

        var key = Key(phone);
        if (cache.TryGetValue(key, out Entry? previous) && previous is not null)
        {
            var wait = previous.SentUtc.AddSeconds(options.ResendSeconds) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) return new(false, $"Vui lòng chờ {(int)Math.Ceiling(wait.TotalSeconds)} giây rồi gửi lại mã.", (int)Math.Ceiling(wait.TotalSeconds));
        }

        // Không tiết lộ số điện thoại có tài khoản hay không (trừ chế độ thử khi chạy Development)
        const string generic = "Nếu số điện thoại đã đăng ký thành viên, mã OTP đã được gửi tới số đó.";
        var memberId = await db.Members.Where(m => m.Phone == phone).Select(m => (int?)m.Id).FirstOrDefaultAsync(ct);
        bool demo = sender.IsDemo && env.IsDevelopment();
        if (memberId is null)
            return new(true, demo ? "Số điện thoại này chưa đăng ký thành viên (chế độ thử)." : generic, options.ResendSeconds);

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("000000");
        var ttl = TimeSpan.FromMinutes(options.OtpMinutes);
        var sent = await sender.SendAsync(phone, code, ttl, ct);
        if (!sent.Ok) return new(false, sent.Error ?? "Chưa gửi được mã OTP. Vui lòng thử lại sau.", 0);

        var now = DateTime.UtcNow;
        cache.Set(key, new Entry { MemberId = memberId.Value, CodeHash = Hash(phone, code), ExpiresUtc = now + ttl, SentUtc = now }, ttl);
        return demo
            ? new(true, $"Chế độ thử (không gửi SMS): mã OTP của bạn là {code}. Mã hết hạn sau {options.OtpMinutes} phút.", options.ResendSeconds, code)
            : new(true, generic, options.ResendSeconds);
    }

    public async Task<string?> ResetAsync(string? phoneInput, string? code, string? newPassword, string? confirmPassword, CancellationToken ct)
    {
        var phone = MemberAccountService.NormalizePhone(phoneInput);
        code = code?.Trim();
        if (newPassword != confirmPassword) return "Mật khẩu nhập lại chưa khớp.";
        if (!PasswordFits(newPassword)) return $"Mật khẩu mới cần ít nhất {MemberAccountService.MinPasswordLength} ký tự.";
        if (code is not { Length: 6 } || !code.All(char.IsAsciiDigit)) return "Mã OTP gồm 6 chữ số.";

        var key = Key(phone);
        if (!cache.TryGetValue(key, out Entry? entry) || entry is null || entry.ExpiresUtc <= DateTime.UtcNow)
        {
            cache.Remove(key);
            return "Mã OTP đã hết hạn hoặc chưa được gửi. Hãy bấm gửi lại mã.";
        }
        if (!CryptographicOperations.FixedTimeEquals(entry.CodeHash, Hash(phone, code)))
        {
            entry.Attempts++;
            if (entry.Attempts >= options.MaxAttempts) { cache.Remove(key); return "Nhập sai mã quá nhiều lần. Hãy gửi lại mã mới."; }
            return $"Mã OTP chưa đúng. Bạn còn {options.MaxAttempts - entry.Attempts} lần thử.";
        }

        cache.Remove(key);   // mã chỉ dùng một lần
        var hash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        int changed = await db.Members.Where(m => m.Id == entry.MemberId)
            .ExecuteUpdateAsync(u => u.SetProperty(m => m.PasswordHash, hash), ct);
        return changed == 0 ? "Không tìm thấy tài khoản thành viên." : null;
    }

    /// <summary>Đổi mật khẩu khi đã đăng nhập: phải nhập đúng mật khẩu hiện tại.</summary>
    public async Task<string?> ChangeAsync(int memberId, string? currentPassword, string? newPassword, string? confirmPassword, CancellationToken ct)
    {
        if (newPassword != confirmPassword) return "Mật khẩu nhập lại chưa khớp.";
        if (!PasswordFits(newPassword)) return $"Mật khẩu mới cần ít nhất {MemberAccountService.MinPasswordLength} ký tự.";
        if (newPassword == currentPassword) return "Mật khẩu mới phải khác mật khẩu hiện tại.";

        var member = await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == memberId, ct);
        if (member?.PasswordHash is not { } current || currentPassword is null || Encoding.UTF8.GetByteCount(currentPassword) > 72
            || !BCrypt.Net.BCrypt.Verify(currentPassword, current))
            return "Mật khẩu hiện tại chưa đúng.";

        var hash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        // Chỉ cập nhật nếu mật khẩu chưa bị đổi ở nơi khác trong lúc này
        int changed = await db.Members.Where(m => m.Id == memberId && m.PasswordHash == current)
            .ExecuteUpdateAsync(u => u.SetProperty(m => m.PasswordHash, hash), ct);
        return changed == 0 ? "Mật khẩu vừa được đổi ở nơi khác. Vui lòng thử lại." : null;
    }
}
