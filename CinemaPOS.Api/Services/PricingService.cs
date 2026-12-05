using CinemaPOS.Api.Data;
using CinemaPOS.Api.Entities;
using CinemaPOS.Shared.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CinemaPOS.Api.Services;

public class PricingService(AppDbContext db, IOptions<PosRules> rules)
{
    // Ngày thường / cuối tuần tính theo giờ Việt Nam của suất chiếu
    public static string DayTypeOf(DateTime startUtc)
    {
        var d = (startUtc + SeedData.VnOffset).DayOfWeek;
        return d is DayOfWeek.Saturday or DayOfWeek.Sunday ? DayTypes.Weekend : DayTypes.Weekday;
    }

    /// <summary>Phụ thu mỗi ghế theo định dạng phim (cấu hình Pos:FormatSurcharge).</summary>
    public IReadOnlyDictionary<string, decimal> FormatSurcharges() => rules.Value.FormatSurcharge;

    public async Task<PriceListDto?> GetPriceListAsync(int cinemaId, int showtimeId)
    {
        var st = await db.Showtimes.Include(s => s.Movie)
            .FirstOrDefaultAsync(s => s.Id == showtimeId && s.CinemaId == cinemaId);
        if (st is null) return null;

        var dayType = DayTypeOf(st.StartAt);
        var types = await db.TicketTypes.OrderBy(t => t.SortOrder).ToListAsync();
        var prices = await db.TicketPrices
            .Where(p => p.CinemaId == cinemaId && p.DayType == dayType).ToListAsync();

        // Phụ thu theo định dạng phim; vé đôi tính cho 2 ghế
        var surcharge = rules.Value.FormatSurcharge.GetValueOrDefault(st.Movie.Format, 0);
        var typeById = types.ToDictionary(t => t.Id);

        var list = prices.Select(p => new TicketPriceDto(p.TicketTypeId, p.SeatType,
            p.Price + surcharge * (typeById[p.TicketTypeId].IsCouple ? 2 : 1))).ToList();

        return new PriceListDto(st.Id, dayType,
            types.Select(t => new TicketTypeDto(t.Id, t.Code, t.Name, t.IsCouple, t.RequiresIdCheck)).ToList(),
            list);
    }
}
