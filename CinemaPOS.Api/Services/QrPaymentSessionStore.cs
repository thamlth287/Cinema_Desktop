using System.Security.Cryptography;
using CinemaPOS.Shared.Dtos;
using Microsoft.Extensions.Caching.Memory;

namespace CinemaPOS.Api.Services;

public sealed class QrPaymentSession
{
    public required string Code { get; init; }
    public required int ShowtimeId { get; init; }
    public required int CinemaId { get; init; }
    public required Guid CartId { get; init; }
    public int? MemberId { get; init; }
    public required string QuoteToken { get; init; }
    public required string MovieTitle { get; init; }
    public required string RoomName { get; init; }
    public required DateTime StartAtLocal { get; init; }
    public required string SeatsSummary { get; init; }
    public required decimal Amount { get; init; }
    public required DateTime ExpiresAtUtc { get; init; }
    public string Status { get; set; } = "Pending";
    public string? BookingCode { get; set; }
    public AppReceiptDto? Receipt { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// Lưu phiên thanh toán QR mô phỏng ngắn hạn trong bộ nhớ (hết hạn theo thời gian giữ ghế).
/// Khách quét mã QR trên điện thoại/trình duyệt và bấm xác nhận mô phỏng; ứng dụng Desktop/Web tự nhận kết quả.
/// </summary>
public sealed class QrPaymentSessionStore(IMemoryCache cache)
{
    private static string Key(string code) => "qr-demo-pay:" + code;

    public QrPaymentSession Create(int showtimeId, int cinemaId, Guid cartId, int? memberId, string quoteToken,
        string movieTitle, string roomName, DateTime startAtLocal, string seatsSummary, decimal amount, DateTime expiresAtUtc)
    {
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var session = new QrPaymentSession
        {
            Code = code,
            ShowtimeId = showtimeId,
            CinemaId = cinemaId,
            CartId = cartId,
            MemberId = memberId,
            QuoteToken = quoteToken,
            MovieTitle = movieTitle,
            RoomName = roomName,
            StartAtLocal = startAtLocal,
            SeatsSummary = seatsSummary,
            Amount = amount,
            ExpiresAtUtc = expiresAtUtc,
        };
        var ttl = expiresAtUtc - DateTime.UtcNow + TimeSpan.FromMinutes(5);
        if (ttl < TimeSpan.FromMinutes(1)) ttl = TimeSpan.FromMinutes(1);
        if (ttl > TimeSpan.FromMinutes(20)) ttl = TimeSpan.FromMinutes(20);
        cache.Set(Key(code), session, ttl);
        return session;
    }

    public QrPaymentSession? Get(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : cache.Get<QrPaymentSession>(Key(code.Trim().ToLowerInvariant()));

    public static string BuildPayUrl(HttpRequest request, IConfiguration config, string code)
    {
        var configured = config["QrPayment:PublicBaseUrl"]?.Trim().TrimEnd('/');
        var baseUrl = !string.IsNullOrEmpty(configured)
            ? configured
            : $"{request.Scheme}://{request.Host}";
        return $"{baseUrl}/khach/qr-thanh-toan/{code}";
    }
}
