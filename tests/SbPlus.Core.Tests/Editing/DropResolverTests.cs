using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Editing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using Xunit;
using Point = Microsoft.Msagl.Core.Geometry.Point;

namespace SbPlus.Core.Tests.Editing;

public class DropResolverTests
{
    [Fact]
    public void CompactEdge_UsesTheFraction_InDrawnDirection()
    {
        var source = RunResolverTests.Graph("A-s1 s1-f1 f1-B");
        var compact = GraphCompactor.Compact(source);

        var drop = Assert.Single(DropResolver.OnEdge(source, compact, "B", "A", 0.25));

        Assert.Equal(["B", "f1", "s1", "A"], drop.Run.NodeIds);
        Assert.Equal(new DropPoint.Fraction(0.25), drop.At);
    }

    [Fact]
    public void MergedParallelRuns_OfferEveryRun()
    {
        var source = RunResolverTests.Graph("A-s1 s1-B A-s2 s2-f1 f1-B");

        Assert.Equal(2, DropResolver.OnEdge(source, GraphCompactor.Compact(source), "A", "B", 0.5).Count);
    }

    [Fact]
    public void FullLayout_EdgeRunsFromElementToElement()
    {
        var source = RunResolverTests.Graph("A-s1 s1-f1 f1-s2 s2-B");

        var drop = Assert.Single(DropResolver.OnEdge(source, source, "s2", "f1", 0.9));

        Assert.Equal(["B", "s2", "f1", "s1", "A"], drop.Run.NodeIds);
        Assert.Equal(new DropPoint.BetweenNodes(1, 0.9), drop.At);
    }

    [Fact]
    public void FullLayout_DirectEdgeBesideAnotherRun_IsNotAmbiguous()
    {
        var source = RunResolverTests.Graph("J0-J1 J0-s1 s1-J1");

        var drop = Assert.Single(DropResolver.OnEdge(source, source, "J0", "J1", 0.4));

        Assert.Equal(["J0", "J1"], drop.Run.NodeIds);
        Assert.Equal(new DropPoint.Fraction(0.4), drop.At);
    }

    [Fact]
    public void LogicalEdge_HasNoCandidates()
    {
        var source = RunResolverTests.Graph("A~B");

        Assert.Empty(DropResolver.OnEdge(source, source, "A", "B", 0.5));
    }

    [Fact]
    public void PipeNode_AimsAtItsMiddle_OthersAreRefused()
    {
        var source = RunResolverTests.Graph("A-s1 s1-f1 f1-s2 s2-B");

        var drop = DropResolver.OnNode(source, "s2")!;

        Assert.Equal(new DropPoint.MiddleOfNode(3), drop.At);
        Assert.Equal("s2", drop.Run.NodeIds[3]);
        Assert.Null(DropResolver.OnNode(source, "A"));
        Assert.Null(DropResolver.OnNode(source, "f1"));
    }

    [Theory]
    [InlineData(NodeKind.Apparatus, true)]
    [InlineData(NodeKind.Equipment, true)]
    [InlineData(NodeKind.InlineComponent, false)] // an elbow belongs to the shape of the line
    [InlineData(NodeKind.Segment, false)]
    [InlineData(NodeKind.Terminal, false)]
    public void OnlyAComponentTheLineRunsThrough_CanBeEdited(NodeKind kind, bool expected)
    {
        Assert.Equal(expected, DropResolver.IsInline(With("s1-V V-s2"), "V"));
        Assert.False(DropResolver.IsInline(With("s1-V"), "V"));
        Assert.False(DropResolver.IsInline(With("s1-V V-s2 V-s3"), "V"));
        Assert.False(DropResolver.IsInline(With("s1-V V~s2"), "V"));

        SystemGraph With(string edges)
        {
            var graph = RunResolverTests.Graph(edges);
            return graph with { Nodes = graph.Nodes.Select(n => n.Id == "V" ? n with { Kind = kind } : n).ToList() };
        }
    }

    [Fact]
    public void IsInline_TakesFittingsThatStayVisible_AndNoOthers()
    {
        var graph = RunResolverTests.Graph("s1-V V-s2");
        graph = graph with
        {
            Nodes = graph.Nodes.Select(n => n.Id == "V" ? n with { Kind = NodeKind.InlineComponent, Name = "Sight Glass" } : n).ToList(),
        };
        Assert.False(DropResolver.IsInline(graph, "V"));

        var marked = ShownFittings.Mark(graph, new DisciplineSettings { ShownFittings = ["Sight Glass"] });
        Assert.True(DropResolver.IsInline(marked, "V"));
    }

    [Fact]
    public void HitTest_MeasuresByDrawnLength_AroundCorners()
    {
        var graph = new Graph();
        var edge = graph.AddEdge("A", "B");
        graph.CreateGeometryGraph();
        // 30 across, then 10 up: the corner is at three quarters.
        edge.GeometryEdge.Curve = new Polyline(new Point(0, 0), new Point(30, 0), new Point(30, 10));

        Assert.Equal(0.25, EdgeHitTester.Nearest(graph, new Point(10, 2), 5)!.Fraction, 3);
        Assert.Equal(0.875, EdgeHitTester.Nearest(graph, new Point(32, 5), 5)!.Fraction, 3);
        Assert.Null(EdgeHitTester.Nearest(graph, new Point(10, 9), 5));
    }
}
