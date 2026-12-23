using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Shared;

public static class SeatSpacing
{
    // Only report single gaps next to this customer's holds. Aisles split a row.
    public static IEnumerable<SeatDto> IsolatedBySelection(IEnumerable<SeatDto> seats)
    {
        foreach (var group in seats.GroupBy(s => s.Row))
        {
            var row = group.OrderBy(s => s.Number).ToArray();
            for (int i = 0; i < row.Length; i++)
            {
                var seat = row[i];
                if (seat.Status != SeatStatus.Available || seat.CoupleGroup.HasValue) continue;
                var left = i > 0 && row[i - 1].Number == seat.Number - 1 ? row[i - 1].Status : SeatStatus.Blocked;
                var right = i + 1 < row.Length && row[i + 1].Number == seat.Number + 1 ? row[i + 1].Status : SeatStatus.Blocked;
                if (left != SeatStatus.Available && right != SeatStatus.Available &&
                    (left == SeatStatus.HeldByMe || right == SeatStatus.HeldByMe))
                    yield return seat;
            }
        }
    }
}
