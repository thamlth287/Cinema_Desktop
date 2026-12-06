using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CinemaPOS.Api.Services;

/// <summary>Một lựa chọn loại vé cho một ghế (hoặc một cặp ghế đôi) cùng giá thật của suất.</summary>
public sealed record TicketChoice(string Code, string Name, decimal Price, bool RequiresIdCheck);

/// <summary>
/// Loại vé khi đặt online (POS-03): ghế thường chọn Adult / U22 / Children, ghế đôi chọn Couple / Couple U22.
/// - Giá lấy đúng bảng giá suất theo loại ghế; loại nào chưa có giá thì không cho chọn.
/// - Vé Children không bán cho phim T13/T16/T18 (phim không dành cho trẻ em).
/// - Vé ưu đãi (U22, Children, Couple U22) cần xuất trình giấy tờ khi nhận vé tại quầy.
/// Lựa chọn lưu trên SeatHold.TicketTypeCode nên trang ghế, trang thanh toán, app khách và chatbot dùng chung một kết quả.
/// </summary>
public static class OnlineTicketTypes
{
    public const string Adult = "ADULT", Couple = "COUPLE", Child = "CHILD";

    public static string Default(bool couple) => couple ? Couple : Adult;

    /// <summary>Phim T13 trở lên không bán vé trẻ em.</summary>
    public static bool ChildAllowed(string? ageRating)
    {
        var rating = (ageRating ?? "").Trim().ToUpperInvariant();
        return !(rating.StartsWith("T1") || rating.StartsWith("C1") || rating is "T18" or "C18");
    }

    public static List<TicketChoice> Choices(PriceListDto prices, bool couple, string seatType, string? ageRating) =>
        prices.TicketTypes.Where(t => t.IsCouple == couple && (t.Code != Child || ChildAllowed(ageRating)))
            .Select(t => (Type: t, Price: prices.Prices.FirstOrDefault(p => p.TicketTypeId == t.Id && p.SeatType == seatType)))
            .Where(x => x.Price is not null)
            .Select(x => new TicketChoice(x.Type.Code, x.Type.Name, x.Price!.Price, x.Type.RequiresIdCheck)).ToList();

    /// <summary>Loại vé áp dụng cho một nhóm ghế: loại khách đã chọn nếu còn hợp lệ, không thì Adult/Couple.</summary>
    public static (TicketTypeDto Type, decimal Price)? Resolve(PriceListDto prices, bool couple, string seatType, string? ageRating, string? code)
    {
        var choices = Choices(prices, couple, seatType, ageRating);
        var pick = choices.FirstOrDefault(c => c.Code == code) ?? choices.FirstOrDefault(c => c.Code == Default(couple));
        if (pick is null) return null;
        return (prices.TicketTypes.First(t => t.Code == pick.Code), pick.Price);
    }

    /// <summary>Loại vé khách đã chọn cho các ghế đang giữ online của giỏ ở một suất (mã ghế → mã loại vé).</summary>
    public static Task<Dictionary<int, string?>> HeldTypesAsync(AppDbContext db, Guid cart, int showtimeId) =>
        db.SeatHolds.AsNoTracking()
            .Where(h => h.CartId == cart && h.ShowtimeId == showtimeId && h.TerminalId == SeatHold.OnlineTerminalId)
            .ToDictionaryAsync(h => h.SeatId, h => h.TicketTypeCode);

    public static Task<string?> AgeRatingAsync(AppDbContext db, int showtimeId) =>
        db.Showtimes.Where(s => s.Id == showtimeId).Select(s => (string?)s.Movie.AgeRating).FirstOrDefaultAsync();

    public static string Note(IEnumerable<string> codes, PriceListDto prices) =>
        prices.TicketTypes.Any(t => t.RequiresIdCheck && codes.Contains(t.Code))
            ? "Vé ưu đãi (U22, trẻ em) cần xuất trình giấy tờ khi nhận vé tại quầy." : "";
}
