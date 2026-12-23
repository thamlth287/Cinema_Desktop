using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Customer.ViewModels;

public sealed record TimeWindow(string Label, int Start, int End)
{
    public override string ToString() => Label;
}

public static class CinemaPlanner
{
    public static IReadOnlyList<TimeWindow> Windows { get; } =
    [
        new("Cả ngày", 0, 24), new("Trước 12 giờ", 0, 12),
        new("12 đến trước 18 giờ", 12, 18), new("Từ 18 giờ", 18, 24)
    ];

    public static IEnumerable<AppScreeningDto> Filter(IEnumerable<AppScreeningDto> shows,
        DateTime now, TimeWindow window, int party, string? format) =>
        shows.Where(s => s.StartLocal > now && s.StartLocal.Hour >= window.Start &&
            s.StartLocal.Hour < window.End && (format == null || s.Format == format) &&
            (party == 0 || (!s.IsDemo && s.AvailableSeats >= party)))
            .OrderBy(s => s.StartLocal).ThenByDescending(s => s.AvailableSeats);

    public static string[] Genres(AppMovieDto movie) =>
        (movie.Genre ?? "").Split([',', '/', ';', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    public static AppMovieDto[] Shortlist(IEnumerable<AppMovieDto> movies, DateTime now, string? genre, int maxMinutes) =>
        movies.Where(m => m.NextShowLocal > now &&
                (genre == null || Genres(m).Contains(genre, StringComparer.OrdinalIgnoreCase)) &&
                (maxMinutes == 0 || m.DurationMinutes > 0 && m.DurationMinutes <= maxMinutes))
            .OrderByDescending(m => m.RatingCount > 0 ? m.Rating : null)
            .ThenByDescending(m => m.RatingCount).ThenBy(m => m.NextShowLocal)
            .DistinctBy(m => m.Id).Take(3).ToArray();

    // Rank contiguous runs around the screen axis, slightly behind the middle row.
    // Include blocked seats in the room dimensions, never in a candidate.
    public static SeatDto[] Suggest(IReadOnlyList<SeatDto> seats, int count)
    {
        if (count is < 1 or > 6 || seats.Count == 0) return [];
        var rows = seats.GroupBy(s => s.Row).OrderBy(g => g.Key).ToArray();
        double center = (seats.Min(s => s.Number) + (double)seats.Max(s => s.Number)) / 2;
        var pairs = seats.Where(s => s.CoupleGroup.HasValue).ToLookup(s => s.CoupleGroup);
        double best = double.PositiveInfinity;
        SeatDto[] result = [];
        for (int r = 0; r < rows.Length; r++)
        {
            var row = rows[r].OrderBy(s => s.Number).ToArray();
            for (int i = 0; i + count <= row.Length; i++)
            {
                var block = row[i..(i + count)];
                if (block.Where((s, k) => s.Status != SeatStatus.Available ||
                    s.Number != block[0].Number + k).Any()) continue;
                if (block.Any(s => s.CoupleGroup is int group &&
                    (pairs[group].Count() != 2 || block.Count(t => t.CoupleGroup == group) != 2))) continue;
                var score = Math.Abs(block.Average(s => s.Number) - center) +
                    1.5 * Math.Abs(r - (rows.Length - 1) * .6);
                if (score >= best) continue;
                best = score;
                result = block;
            }
        }
        return result;
    }
}
