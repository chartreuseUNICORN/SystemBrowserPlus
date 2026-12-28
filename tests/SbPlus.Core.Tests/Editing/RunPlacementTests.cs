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

    [Fact]
    public void DropOnElbow_IsRefused_AndNotMovedToAPipe()
    {
        var result = RunPlacement.Locate(Run, 3.1, 0.4, 0.1);

        Assert.Equal(PlacementOutcome.NotStraight, result.Outcome);
        Assert.Equal(-1, result.PieceIndex);
        Assert.Equal(1, RunPlacement.PieceAt(Run, 3.1)); // names what is in the way
        Assert.Equal(-1, RunPlacement.PieceAt([], 3.1));
    }

    [Fact]
    public void ShortPipe_IsRefused_EvenWhenTheNextOneHasRoom()
    {
        var result = RunPlacement.Locate(Run, 1.5, 4.0, 0.1);

        Assert.Equal(PlacementOutcome.TooShort, result.Outcome);
        Assert.Equal(-1, result.PieceIndex);
        Assert.Equal(4.2, result.RequiredLength, 9);
        Assert.Equal(3.0, result.AvailableLength, 9);
    }

    [Fact]
    public void WherePiecesMeet_TheOneWithRoomIsUsed()
    {
        Assert.Equal(1, RunPlacement.Locate([new(1, 0.2, true), new(2, 5, true)], 0.2, 0.4, 0.1).PieceIndex);
        Assert.Equal(0, RunPlacement.Locate(Run, 3.0, 0.4, 0.1).PieceIndex);
    }

    [Fact]
    public void ABranchTappedIntoTheSide_IsKeptClearOf()
    {
        RunPiece[] tapped = [new(0, 2, true) { TakenAtStart = 0.5, TakenAtEnd = 0.25 }];

        Assert.Equal(0.8, RunPlacement.Locate(tapped, 0.0, 0.4, 0.1).OffsetInPiece, 9);
        Assert.Equal(1.45, RunPlacement.Locate(tapped, 2.0, 0.4, 0.1).OffsetInPiece, 9);
        var tooLong = RunPlacement.Locate(tapped, 1.0, 1.2, 0.1);
        Assert.Equal(PlacementOutcome.TooShort, tooLong.Outcome);
        Assert.Equal(1.25, tooLong.AvailableLength, 9);
    }

    [Fact]
    public void ExactFit_IsAccepted()
    {
        var result = RunPlacement.Locate([new(0, 0.3, true)], 0.0, 0.1, 0.1);

        Assert.Equal(PlacementOutcome.Placed, result.Outcome);
        Assert.Equal(0.15, result.OffsetInPiece, 9);
    }

    [Fact]
    public void OnlyFittings_OrNothing_HasNothingStraight()
    {
        Assert.Equal(PlacementOutcome.NotStraight,
            RunPlacement.Locate([new(0, 5, false)], 1, 0.1, 0.1).Outcome);
        Assert.Equal(PlacementOutcome.NotStraight, RunPlacement.Locate([], 0, 0.1, 0.1).Outcome);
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

    private const double Inch = 1.0 / 12;

    private static Placement Refit(double before, double after, double wanted, double length, bool touchesBefore = false) =>
        RunPlacement.Refit(new(before, touchesBefore), new(after, false), currentLength: 1, wanted, length, endClearance: Inch);

    [Theory]
    [InlineData(0.5, 5.0)] // half an inch of line on one side
    [InlineData(0.5, 0.5)] // and on both
    [InlineData(-0.2, 5.0)] // a branch that reaches in
    public void Refit_SameLength_StaysWhereItIs_HoweverLittleLineIsLeft(double inchesBefore, double inchesAfter)
    {
        var placement = Refit(0.5 + inchesBefore * Inch, 0.5 + inchesAfter * Inch, wanted: 0, length: 1);
        Assert.Equal(PlacementOutcome.Placed, placement.Outcome);
        Assert.Equal(0, placement.OffsetInPiece, 9);
        Assert.Equal(0, placement.Shift, 9);
    }

    [Fact]
    public void Refit_LongerComponent_ShiftsToTheRoomThereIs_OrIsRefused()
    {
        var shifted = Refit(0.5 + 0.5 * Inch, 2, wanted: 0, length: 1.5);
        Assert.Equal(PlacementOutcome.Placed, shifted.Outcome);
        Assert.Equal(0.25, shifted.Shift, 9);

        var refused = Refit(0.5 + 0.5 * Inch, 0.5 + 0.5 * Inch, wanted: 0, length: 1.01);
        Assert.Equal(PlacementOutcome.TooShort, refused.Outcome);
        Assert.True(refused.RequiredLength > refused.AvailableLength);
    }

    [Fact]
    public void Refit_Slide_GoesWhereAsked_AndKeepsClearOfTheEnds()
    {
        Assert.Equal(1.5, Refit(3, 3, wanted: 1.5, length: 1).OffsetInPiece, 9);

        var atEnd = Refit(3, 3, wanted: 3, length: 1);
        Assert.Equal(3 - Inch - 0.5, atEnd.OffsetInPiece, 9);
        Assert.Equal(atEnd.OffsetInPiece - 3, atEnd.Shift, 9);
    }

    [Fact]
    public void Refit_AgainstAFitting_StaysAgainstIt()
    {
        var placement = Refit(0.5, 4, wanted: 0, length: 0.8, touchesBefore: true);
        Assert.Equal(-0.1, placement.OffsetInPiece, 9);
    }
}
