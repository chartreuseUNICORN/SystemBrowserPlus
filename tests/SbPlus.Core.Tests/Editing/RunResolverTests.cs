using SbPlus.Core.Editing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Editing;

public class RunResolverTests
{
    [Fact]
    public void BetweenAnchors_OrdersTheRunInTheDirectionAsked()
    {
        var graph = Graph("A-s1 s1-f1 f1-s2 s2-B");

        Assert.Equal(["A", "s1", "f1", "s2", "B"], Assert.Single(RunResolver.BetweenAnchors(graph, "A", "B")).NodeIds);
        Assert.Equal(["B", "s2", "f1", "s1", "A"], Assert.Single(RunResolver.BetweenAnchors(graph, "B", "A")).NodeIds);
    }

    [Fact]
    public void BetweenAnchors_KeepsParallelRunsApart_WhereCompactMergesThem()
    {
        var graph = Graph("A-s1 s1-B A-s2 s2-f1 f1-B");

        Assert.Single(GraphCompactor.Compact(graph).Edges);
        Assert.Equal(
            [["A", "s1", "B"], ["A", "s2", "f1", "B"]],
            RunResolver.BetweenAnchors(graph, "A", "B").Select(r => r.NodeIds));
    }

    [Fact]
    public void BetweenAnchors_IgnoresRunsToOtherAnchors()
    {
        var graph = Graph("A-s1 s1-J J-s2 s2-B J-s3 s3-C");

        Assert.Equal(["J", "s2", "B"], Assert.Single(RunResolver.BetweenAnchors(graph, "J", "B")).NodeIds);
        Assert.Empty(RunResolver.BetweenAnchors(graph, "A", "B"));
    }

    [Fact]
    public void BetweenAnchors_SameAnchor_ReturnsTheLoopOnce()
    {
        var graph = Graph("A-s1 s1-s2 s2-A A-s3 s3-B");

        Assert.Equal(["A", "s1", "s2", "A"], Assert.Single(RunResolver.BetweenAnchors(graph, "A", "A")).NodeIds);
    }

    [Fact]
    public void BetweenAnchors_DirectEdgeBetweenTwoTapsOfOnePipe_IsARun()
    {
        var graph = Graph("A-J0 J0-J1 J1-B");

        Assert.Equal(["J0", "J1"], Assert.Single(RunResolver.BetweenAnchors(graph, "J0", "J1")).NodeIds);
    }

    [Fact]
    public void LogicalRuns_AreNotEditable()
    {
        var graph = Graph("A-s1 s1~B");

        Assert.Empty(RunResolver.BetweenAnchors(graph, "A", "B"));
        Assert.Null(RunResolver.Containing(graph, "A", "s1"));
    }

    [Theory]
    [InlineData("A", "s1")]
    [InlineData("s1", "f1")]
    [InlineData("f1", "s2")]
    [InlineData("s2", "B")]
    public void Containing_ExtendsAnyEdgeToTheWholeRun(string from, string to)
    {
        var graph = Graph("A-s1 s1-f1 f1-s2 s2-B");

        Assert.Equal(["A", "s1", "f1", "s2", "B"], RunResolver.Containing(graph, from, to)!.NodeIds);
        Assert.Equal(["B", "s2", "f1", "s1", "A"], RunResolver.Containing(graph, to, from)!.NodeIds);
    }

    [Fact]
    public void Containing_DeadEndStub_EndsAtTheStub()
    {
        var graph = Graph("A-s1 s1-f1 f1-s2");

        Assert.Equal(["A", "s1", "f1", "s2"], RunResolver.Containing(graph, "s1", "f1")!.NodeIds);
    }

    [Fact]
    public void Containing_LoopBackToOneAnchor_ListsEachPassThroughOnce()
    {
        var graph = Graph("A-s1 s1-s2 s2-A A-s3 s3-B");

        Assert.Equal(["A", "s1", "s2", "A"], RunResolver.Containing(graph, "s1", "s2")!.NodeIds);
    }

    [Fact]
    public void Containing_NoAnchorOrNoEdge_ReturnsNull()
    {
        var graph = Graph("s1-s2 s2-s3 s3-s1 A-B");

        Assert.Null(RunResolver.Containing(graph, "s1", "s2"));
        Assert.Null(RunResolver.Containing(graph, "A", "s1"));
        Assert.Null(RunResolver.Containing(graph, "missing", "s1"));
    }

    /// <summary>"A-s1" is a modeled edge, "A~s1" a logical one. Names starting with s are segments,
    /// f fittings, J junctions, anything else equipment.</summary>
    internal static SystemGraph Graph(string edges)
    {
        var parsed = edges.Split(' ').Select(e =>
        {
            var ids = e.Split('-', '~');
            return new SysEdge
            {
                SourceId = ids[0],
                TargetId = ids[1],
                Kind = e.Contains('~') ? EdgeKind.Logical : EdgeKind.Modeled,
            };
        }).ToList();

        var nodes = parsed.SelectMany(e => new[] { e.SourceId, e.TargetId }).Distinct()
            .Select((id, i) => new SysNode
            {
                Id = id,
                ElementId = i + 1,
                Kind = id[0] switch
                {
                    's' => NodeKind.Segment,
                    'f' => NodeKind.InlineComponent,
                    'J' => NodeKind.Junction,
                    _ => NodeKind.Equipment,
                },
            }).ToList();

        return new SystemGraph
        {
            SystemTypeName = "Test",
            Discipline = Discipline.Piping,
            SystemIds = [1],
            Nodes = nodes,
            Edges = parsed,
        };
    }
}
