using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Tests;

public class SeatSpacingTests
{
    private static SeatDto Seat(int n, SeatStatus status = SeatStatus.Available) => new(n, "D", n, "Standard", null, status);

    [Fact]
    public void ReportsWallAndAisleGapsInUnsortedRows()
    {
        var gaps = SeatSpacing.IsolatedBySelection([Seat(5), Seat(3), Seat(2, SeatStatus.HeldByMe), Seat(1)]);
        Assert.Equal(new[] { 1, 3 }, gaps.Select(s => s.Number));
    }

    [Theory]
    [InlineData(SeatStatus.Sold)]
    [InlineData(SeatStatus.Blocked)]
    [InlineData(SeatStatus.Held)]
    public void ReportsSingleGapByOccupiedSeat(SeatStatus boundary)
    {
        Assert.Equal(2, Assert.Single(SeatSpacing.IsolatedBySelection(
            [Seat(1, boundary), Seat(2), Seat(3, SeatStatus.HeldByMe)])).Number);
    }

    [Fact]
    public void IgnoresPairsOtherRowsExistingGapsAndLongRuns()
    {
        Assert.Empty(SeatSpacing.IsolatedBySelection([Seat(1, SeatStatus.Sold), Seat(2), Seat(3, SeatStatus.Held),
            Seat(4) with { CoupleGroup = 4 }, Seat(5, SeatStatus.HeldByMe), Seat(6), Seat(7), Seat(8) with { Row = "E" }]));
    }
}
