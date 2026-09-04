using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Model;

public class UndirectedEdgeSetTests
{
    [Fact]
    public void TryAddReturnsTrueForNewPair()
    {
        var set = new UndirectedEdgeSet();

        Assert.True(set.TryAdd("A", "B"));
        Assert.Equal(1, set.Count);
        Assert.True(set.Contains("A", "B"));
    }

    [Fact]
    public void TryAddRejectsDuplicatePair()
    {
        var set = new UndirectedEdgeSet();
        set.TryAdd("A", "B");

        Assert.False(set.TryAdd("A", "B"));
        Assert.Equal(1, set.Count);
    }

    [Fact]
    public void TryAddRejectsReversedPair()
    {
        var set = new UndirectedEdgeSet();
        set.TryAdd("A", "B");

        Assert.False(set.TryAdd("B", "A"));
        Assert.Equal(1, set.Count);
        Assert.True(set.Contains("B", "A"));
    }

    [Fact]
    public void SelfLoopIsRecordedOnce()
    {
        var set = new UndirectedEdgeSet();

        Assert.True(set.TryAdd("A", "A"));
        Assert.False(set.TryAdd("A", "A"));
        Assert.Equal(1, set.Count);
        Assert.True(set.Contains("A", "A"));
    }

    [Fact]
    public void DistinctPairsAreTrackedSeparately()
    {
        var set = new UndirectedEdgeSet();

        Assert.True(set.TryAdd("A", "B"));
        Assert.True(set.TryAdd("B", "C"));
        Assert.True(set.TryAdd("A", "C"));

        Assert.Equal(3, set.Count);
        Assert.False(set.Contains("A", "D"));
    }

    [Fact]
    public void ComparisonIsOrdinalAndCaseSensitive()
    {
        var set = new UndirectedEdgeSet();
        set.TryAdd("a", "B");

        Assert.True(set.TryAdd("A", "b"));
        Assert.Equal(2, set.Count);
    }
}
