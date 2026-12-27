using SbPlus.Core.Inspection;
using Xunit;

namespace SbPlus.Core.Tests.Inspection;

public class TappedFlowTests
{
    [Theory]
    [InlineData(0.1, 1000)]
    [InlineData(0.5, 800)]
    [InlineData(0.9, 500)]
    public void SupplyMain_LosesFlowAtEachTap(double t, double expected)
    {
        FlowPort[] taps = [new(0.3, 200, false), new(0.7, 300, false)];

        Assert.Equal(expected, TappedFlow.At(new(0, 1000, true), new(1, 500, false), taps, t));
        // The same main modeled from the other end.
        FlowPort[] mirrored = [new(0.7, 200, false), new(0.3, 300, false)];
        Assert.Equal(expected, TappedFlow.At(new(0, 500, false), new(1, 1000, true), mirrored, 1 - t), 6);
    }

    [Theory]
    [InlineData(0.1, 500)]
    [InlineData(0.5, 700)]
    [InlineData(0.9, 1000)]
    public void ReturnMain_GainsFlowAtEachTap(double t, double expected)
    {
        FlowPort[] taps = [new(0.3, 200, true), new(0.7, 300, true)];

        Assert.Equal(expected, TappedFlow.At(new(0, 500, true), new(1, 1000, false), taps, t));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenBothEndsReportTheFullFlow_TheTapsTellWhichEndCarriesIt(bool supply)
    {
        FlowPort[] taps = [new(0.5, 400, !supply)];
        FlowPort start = new(0, 1000, true), end = new(1, 1000, false);

        Assert.Equal(supply ? 1000 : 600, TappedFlow.At(start, end, taps, 0.2));
        Assert.Equal(supply ? 600 : 1000, TappedFlow.At(start, end, taps, 0.8));
        Assert.Equal(supply ? 600 : 1000, TappedFlow.At(end with { T = 0 }, start with { T = 1 }, taps, 0.2));
    }

    [Fact]
    public void CappedMain_CarriesNothingPastItsLastTap()
    {
        FlowPort[] taps = [new(0.4, 600, false), new(0.8, 400, false)];

        Assert.Equal(0, TappedFlow.At(new(0, 1000, true), new(1, 0, null), taps, 0.9));
    }

    [Fact]
    public void UnknownDirections_AreTakenAsBranchesOfTheMain()
    {
        FlowPort[] taps = [new(0.4, 600, null)];

        Assert.Equal(400, TappedFlow.At(new(0, 1000, null), new(1, 400, null), taps, 0.9));
    }
}
