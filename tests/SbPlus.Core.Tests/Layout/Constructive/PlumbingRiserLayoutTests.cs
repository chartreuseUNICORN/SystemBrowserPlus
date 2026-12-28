using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Layout.Constructive;

/// <summary>
/// The plumbing riser's rules, judged as relations rather than coordinates: a node stands on the
/// floor of its building level, a riser is a straight vertical column, the pipe along a floor is
/// straight and its branches turn off square, a second riser stands to the right of the first with
/// the main between them, every level gets a floor line, and nothing is ever dropped or overlapped.
/// </summary>
public class PlumbingRiserLayoutTests
{
    private static Dictionary<string, (double Width, double Height)> Sizes(SystemGraph graph) =>
        graph.Nodes.ToDictionary(n => n.Id, n => n.Kind == NodeKind.Equipment ? (60.0, 40.0) : (14.0, 14.0));

    private static Placement Run(SystemGraph graph, PlumbingRiserOptions? options = null) =>
        new PlumbingRiserLayout(options).Place(graph, Sizes(graph));

    private static PlacedNode At(Placement result, string id) => Assert.Single(result.Nodes, n => n.NodeId == id);

    private static double X(Placement result, string id) => At(result, id).X;

    private static double Y(Placement result, string id) => At(result, id).Y;

    private static void AssertNoOverlap(Placement result, Dictionary<string, (double Width, double Height)> sizes)
    {
        foreach (var (a, i) in result.Nodes.Select((n, i) => (n, i)))
        {
            foreach (var b in result.Nodes.Skip(i + 1))
            {
                var (sa, sb) = (sizes[a.NodeId], sizes[b.NodeId]);
                Assert.True(
                    Math.Abs(a.X - b.X) >= (sa.Width + sb.Width) / 2 - 1e-9
                    || Math.Abs(a.Y - b.Y) >= (sa.Height + sb.Height) / 2 - 1e-9,
                    $"{a.NodeId} overlaps {b.NodeId}");
            }
        }
    }

    /// <summary>The graph with a run of unlevelled segments beside it that touches nothing.</summary>
    private static SystemGraph WithIsland(SystemGraph graph, int count)
    {
        var island = new SystemGraphBuilder().SetSystemType("Domestic Cold Water", Discipline.Piping);
        for (var i = 1; i <= count; i++)
        {
            island.AddNode($"X{i}", 7000 + i, NodeKind.Segment, $"Orphan {i}", "Pipes");
            if (i > 1) island.AddEdge($"X{i - 1}", $"X{i}", EdgeKind.Modeled);
        }

        var extra = island.Build();
        return graph with { Nodes = [.. graph.Nodes, .. extra.Nodes], Edges = [.. graph.Edges, .. extra.Edges] };
    }

    // ---------------------------------------------------------------- the floors' heights

    [Fact]
    public void EveryNodeStandsBetweenItsFloorAndTheNext()
    {
        var graph = PlumbingArchetypes.OneRiserThreeLevels();
        var sizes = Sizes(graph);
        var result = Run(graph);

        Assert.Equal(3, result.Floors.Count);
        for (int level = 0; level < 3; level++)
        {
            int n = level + 1;
            string[] own = [$"R{n}", $"T{n}", $"S{n}a", $"S{n}b", $"F{n}a", $"F{n}b"];
            foreach (var id in level == 0 ? [.. own, "SVC"] : own)
            {
                Assert.True(Y(result, id) - sizes[id].Height / 2 > result.Floors[level].Y, $"{id} is below its floor");
                if (level < 2) Assert.True(Y(result, id) + sizes[id].Height / 2 < result.Floors[level + 1].Y, $"{id} reaches the next floor");
            }
        }
    }

    [Fact]
    public void AFloorIsAtLeastTheLevelGapHigh()
    {
        var options = new PlumbingRiserOptions { LevelGap = 500 };
        var result = Run(PlumbingArchetypes.OneRiserThreeLevels(), options);

        Assert.Equal(500, Y(result, "R2") - Y(result, "R1"), 6);
        Assert.Equal(1000, Y(result, "R3") - Y(result, "R1"), 6);
    }

    // ---------------------------------------------------------------- risers and branches

    [Fact]
    public void ARiserIsAStraightVerticalColumn()
    {
        var result = Run(PlumbingArchetypes.OneRiserThreeLevels());

        Assert.Equal(X(result, "R1"), X(result, "R2"), 6);
        Assert.Equal(X(result, "R1"), X(result, "R3"), 6);
    }

    [Fact]
    public void ThePipeAlongAFloorIsStraight_AndItsBranchTurnsOffSquare()
    {
        var result = Run(PlumbingArchetypes.OneRiserThreeLevels());

        for (int n = 1; n <= 3; n++)
        {
            // One fixture ends the pipe and the other is on the branch; the model does not say which.
            var (onward, branch) = Math.Abs(Y(result, $"F{n}a") - Y(result, $"T{n}")) < 1e-6 ? ("a", "b") : ("b", "a");
            string[] run = [$"R{n}", $"T{n}", $"S{n}{onward}", $"F{n}{onward}"];
            foreach (var (id, next) in run.Zip(run.Skip(1), (a, b) => (a, b)))
            {
                Assert.Equal(Y(result, id), Y(result, next), 6);
                Assert.True(X(result, next) > X(result, id), $"{next} is not beyond {id}");
            }

            string[] off = [$"T{n}", $"S{n}{branch}", $"F{n}{branch}"];
            foreach (var (id, next) in off.Zip(off.Skip(1), (a, b) => (a, b)))
            {
                Assert.Equal(X(result, id), X(result, next), 6);
                Assert.NotEqual(Y(result, id), Y(result, next), 6);
            }
        }
    }

    [Fact]
    public void ASecondRiserStandsToTheRightOfTheFirst_WithTheMainBetweenThem()
    {
        var result = Run(PlumbingArchetypes.TwoRisersSecondStartsOnLevelTwo());

        double a = X(result, "RA2");
        double b = X(result, "RB2");

        Assert.Equal(a, X(result, "RA1"), 6);
        Assert.Equal(a, X(result, "RA3"), 6);
        Assert.Equal(b, X(result, "RB3"), 6);
        Assert.True(b > a, $"the second riser (x={b:F1}) is not right of the first (x={a:F1})");

        // The horizontal main that feeds it, and the tee it leaves, are drawn between the two.
        foreach (var id in new[] { "TA2", "M2" })
        {
            Assert.True(X(result, id) > a && X(result, id) < b,
                $"{id} at x={X(result, id):F1} is not between the risers ({a:F1}..{b:F1})");
        }

        // Riser B starts on level 2: it has no node on the bottom row at all.
        double bottom = result.Nodes.Min(n => n.Y);
        Assert.Equal(bottom, Y(result, "RA1"), 6);
        Assert.DoesNotContain(
            result.Nodes.Where(n => Math.Abs(n.Y - bottom) < 1e-6),
            n => n.NodeId.StartsWith("RB", StringComparison.Ordinal));

        // And its own fixture hangs off it, not back between the risers.
        Assert.True(X(result, "FB2") > b, "FB2 was dragged back between the risers");
    }

    // ---------------------------------------------------------------- floors

    [Fact]
    public void EveryLevelHasAFloorLine_UnderItsComponents_EvenWithNothingOnIt()
    {
        var graph = PlumbingArchetypes.OneRiserThreeLevels();
        graph = graph with { Levels = [.. graph.Levels, PlumbingArchetypes.Level(3)] };
        var sizes = Sizes(graph);
        var result = Run(graph);

        Assert.Equal(["Level 1", "Level 2", "Level 3", "Level 4"], result.Floors.Select(f => f.Name));
        for (var level = 0; level < 3; level++)
        {
            var row = Y(result, $"R{level + 1}");
            Assert.All(result.Nodes.Where(n => n.Y == row),
                n => Assert.True(n.Y - sizes[n.NodeId].Height / 2 > result.Floors[level].Y));
            Assert.All(result.Nodes.Where(n => n.Y < row),
                n => Assert.True(n.Y + sizes[n.NodeId].Height / 2 < result.Floors[level].Y));
        }
    }

    // ---------------------------------------------------------------- robustness

    [Fact]
    public void NoTwoBoxesOverlap()
    {
        foreach (var graph in new[]
        {
            PlumbingArchetypes.OneRiserThreeLevels(),
            PlumbingArchetypes.TeesOnTheRiser(),
            PlumbingArchetypes.TwoRisersSecondStartsOnLevelTwo(),
        })
        {
            var result = Run(graph);
            Assert.Equal(graph.Nodes.Count, result.Nodes.Count);
            AssertNoOverlap(result, Sizes(graph));
        }
    }

    [Fact]
    public void ALongLabel_WidensItsOwnPlaceOnly()
    {
        var graph = PlumbingArchetypes.TwoRisersSecondStartsOnLevelTwo();
        var sizes = Sizes(graph);
        double Width() => new PlumbingRiserLayout().Place(graph, sizes).Nodes is var n ? n.Max(p => p.X) - n.Min(p => p.X) : 0;
        var before = Width();

        sizes["FA3"] = (600, 40);

        AssertNoOverlap(new PlumbingRiserLayout().Place(graph, sizes), sizes);
        Assert.InRange(Width(), before, before + 600);
    }

    [Fact]
    public void MissingLevelMetadata_IsInferredFromTheNeighbours()
    {
        var full = Run(PlumbingArchetypes.OneRiserThreeLevels());
        var sparse = Run(PlumbingArchetypes.OneRiserWithMissingLevels());

        Assert.Equal(
            full.Nodes.OrderBy(n => n.NodeId, StringComparer.Ordinal)
                .Select(n => (n.NodeId, n.X, n.Y)).ToList(),
            sparse.Nodes.OrderBy(n => n.NodeId, StringComparer.Ordinal)
                .Select(n => (n.NodeId, n.X, n.Y)).ToList());
    }

    [Fact]
    public void ANodeNoLevelCanBeFoundFor_IsStackedRightOfTheDrawing()
    {
        var graph = PlumbingArchetypes.OneRiserThreeLevels();
        var result = Run(WithIsland(graph, 2));

        Assert.Equal(graph.Nodes.Count + 2, result.Nodes.Count);
        var right = graph.Nodes.Max(n => X(result, n.Id)) + 30;
        Assert.True(X(result, "X1") - 7 > right);
        Assert.Equal(X(result, "X1"), X(result, "X2"), 6);
        Assert.True(Y(result, "X1") > Y(result, "X2"));
    }

    [Fact]
    public void TheStack_DoesNotOverlapWhenBoxHeightsDiffer()
    {
        var graph = WithIsland(PlumbingArchetypes.OneRiserThreeLevels(), 3);
        var sizes = Sizes(graph);
        (sizes["X1"], sizes["X2"], sizes["X3"]) = ((20, 40), (20, 10), (20, 40));

        AssertNoOverlap(new PlumbingRiserLayout().Place(graph, sizes), sizes);
    }

    [Fact]
    public void AGraphWithoutAnyLevel_IsStillPlaced()
    {
        var graph = PlumbingArchetypes.OneRiserThreeLevels();
        graph = graph with { Levels = [] };
        var result = Run(graph);

        Assert.Equal(graph.Nodes.Count, result.Nodes.Count);
        Assert.Empty(result.Floors);
        AssertNoOverlap(result, Sizes(graph));
    }

    [Fact]
    public void TwoRunsOfTheSameGraph_AgreeExactly()
    {
        var graph = PlumbingArchetypes.TwoRisersSecondStartsOnLevelTwo();

        Assert.Equal(
            Run(graph).Nodes.Select(n => (n.NodeId, n.X, n.Y)).ToList(),
            Run(graph).Nodes.Select(n => (n.NodeId, n.X, n.Y)).ToList());
    }

    [Fact]
    public void ReversingTheGraphChangesNothing()
    {
        var graph = PlumbingArchetypes.TwoRisersSecondStartsOnLevelTwo();
        var forward = Run(graph);
        var backward = Run(PlumbingArchetypes.Reversed(graph));

        foreach (var placement in forward.Nodes)
        {
            var other = At(backward, placement.NodeId);
            Assert.Equal(placement.X, other.X, 6);
            Assert.Equal(placement.Y, other.Y, 6);
        }
    }
}
