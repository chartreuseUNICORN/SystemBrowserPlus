using SbPlus.Core.Editing;
using Xunit;

namespace SbPlus.Core.Tests.Editing;

public class RunPlacementTests
{
    // 3 m pipe, 0.2 m elbow, 8.8 m pipe: 12 m in all.
    private static readonly RunPiece[] Run =
    [
        new(1, 3.0, true),
        new(2, 0.2, false),
        new(3, 8.8, true),
    ];

    [Fact]
    public void Fraction_IsOfRealLength_NotOfElementCount()
    {
        var distance = RunPlacement.DistanceAtFraction(Run, 0.5);
        var result = RunPlacement.Locate(Run, distance, 0.4, 0.1);

        Assert.Equal(6.0, distance, 9);
        Assert.Equal(PlacementOutcome.Placed, result.Outcome);
        Assert.Equal(2, result.PieceIndex);
        Assert.Equal(2.8, result.OffsetInPiece, 9);
        Assert.Equal(0.0, result.Shift, 9);
    }

    [Theory]
    [InlineData(-0.5, 0.0)]
    [InlineData(1.5, 12.0)]
    public void Fraction_IsClamped(double fraction, double expected) =>
        Assert.Equal(expected, RunPlacement.DistanceAtFraction(Run, fraction), 9);

    [Fact]
    public void DropNearPipeEnd_SlidesToLeaveClearance()
    {
        var result = RunPlacement.Locate(Run, 0.0, 0.4, 0.1);

        Assert.Equal(0, result.PieceIndex);
        Assert.Equal(0.3, result.OffsetInPiece, 9);
        Assert.Equal(0.3, result.Shift, 9);
    }

    [Theory]
    [InlineData(3.05, 0, 2.7, -0.35)]
    [InlineData(3.15, 2, 0.3, 0.35)]
    public void DropOnElbow_SlidesToTheNearerPipe(double distance, int piece, double offset, double shift)
    {
        var result = RunPlacement.Locate(Run, distance, 0.4, 0.1);

        Assert.Equal(piece, result.PieceIndex);
        Assert.Equal(offset, result.OffsetInPiece, 9);
        Assert.Equal(shift, result.Shift, 9);
    }

    [Fact]
    public void EqualDistances_FavourTheEarlierPiece() =>
        Assert.Equal(0, RunPlacement.Locate(Run, 3.1, 0.4, 0.1).PieceIndex);

    [Fact]
    public void ShortPipe_IsSkippedForOneThatFits()
    {
        var result = RunPlacement.Locate(Run, 1.5, 4.0, 0.1);

        Assert.Equal(2, result.PieceIndex);
        Assert.Equal(2.1, result.OffsetInPiece, 9);
    }

    [Fact]
    public void NothingLongEnough_ReportsWhatWasNeeded()
    {
        var result = RunPlacement.Locate(Run, 6.0, 10.0, 0.5);

        Assert.Equal(PlacementOutcome.TooShort, result.Outcome);
        Assert.Equal(-1, result.PieceIndex);
        Assert.Equal(11.0, result.RequiredLength, 9);
        Assert.Equal(8.8, result.LongestAvailable, 9);
    }

    [Fact]
    public void ExactFit_IsAccepted()
    {
        var result = RunPlacement.Locate([new(0, 0.3, true)], 0.0, 0.1, 0.1);

        Assert.Equal(PlacementOutcome.Placed, result.Outcome);
        Assert.Equal(0.15, result.OffsetInPiece, 9);
    }

    [Fact]
    public void OnlyFittings_OrNothing_HasNoStraightPiece()
    {
        Assert.Equal(PlacementOutcome.NoStraightPiece,
            RunPlacement.Locate([new(0, 5, false)], 1, 0.1, 0.1).Outcome);
        Assert.Equal(PlacementOutcome.NoStraightPiece, RunPlacement.Locate([], 0, 0.1, 0.1).Outcome);
    }

    [Fact]
    public void DistanceAt_FollowsTheKindOfDrop()
    {
        const int last = 4;
        Assert.Equal(6.0, RunPlacement.DistanceAt(Run, new DropPoint.Fraction(0.5), last), 9);
        Assert.Equal(7.6, RunPlacement.DistanceAt(Run, new DropPoint.MiddleOfNode(3), last), 9);
        // From the start of the run to the middle of the first pipe, and from the last pipe to the end.
        Assert.Equal(0.75, RunPlacement.DistanceAt(Run, new DropPoint.BetweenNodes(0, 0.5), last), 9);
        Assert.Equal(9.8, RunPlacement.DistanceAt(Run, new DropPoint.BetweenNodes(3, 0.5), last), 9);
    }

    /// <summary>Moving along the drawing moves along the pipe: no jumps at an element, none skipped.</summary>
    [Fact]
    public void DistanceAt_CoversTheWholeRun_WithoutGaps()
    {
        var end = 0.0;
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(end, RunPlacement.DistanceAt(Run, new DropPoint.BetweenNodes(i, 0), 4), 9);
            end = RunPlacement.DistanceAt(Run, new DropPoint.BetweenNodes(i, 1), 4);
        }

        Assert.Equal(12.0, end, 9);
    }
}
