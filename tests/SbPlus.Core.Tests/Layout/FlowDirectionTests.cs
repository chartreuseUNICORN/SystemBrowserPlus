using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Serialization;
using Xunit;
using Point = Microsoft.Msagl.Core.Geometry.Point;

namespace SbPlus.Core.Tests.Layout;

public class FlowDirectionTests
{
    private const FlowSense F = FlowSense.Forward;
    private const FlowSense R = FlowSense.Reverse;
    private const FlowSense U = FlowSense.Unknown;

    [Fact]
    public void Inference_FollowsReturnLoadsBackThroughTeesToTheRoot()
    {
        // Return main: edges point away from the chiller, the coils push flow back towards it.
        var graph = Build(
            [("CH", NodeKind.Equipment), ("p", NodeKind.Segment), ("T", NodeKind.Junction),
             ("a", NodeKind.Segment), ("L1", NodeKind.Equipment), ("b", NodeKind.Segment), ("L2", NodeKind.Equipment)],
            [("CH", "p", U), ("p", "T", U), ("T", "a", U), ("a", "L1", R), ("T", "b", U), ("b", "L2", R)]);

        var result = FlowInference.Complete(graph);

        Assert.All(result.Edges, e => Assert.Equal(R, EdgeFlow.Get(e)));
    }

    [Fact]
    public void Inference_LeavesAmbiguousTeeUnknown()
    {
        var graph = Build(
            [("A", NodeKind.Equipment), ("T", NodeKind.Junction), ("B", NodeKind.Equipment), ("C", NodeKind.Equipment)],
            [("A", "T", F), ("T", "B", U), ("T", "C", U)]);
        Assert.Equal([F, U, U], Senses(FlowInference.Complete(graph)));

        // One in, one out: the third leg could be either.
        var mixed = Build(
            [("A", NodeKind.Equipment), ("T", NodeKind.Junction), ("B", NodeKind.Equipment), ("C", NodeKind.Equipment)],
            [("A", "T", F), ("T", "B", F), ("T", "C", U)]);
        Assert.Equal([F, F, U], Senses(FlowInference.Complete(mixed)));
    }

    [Fact]
    public void Inference_DoesNotPassThroughEquipment()
    {
        var graph = Build(
            [("A", NodeKind.Terminal), ("AHU", NodeKind.Equipment), ("B", NodeKind.Terminal)],
            [("A", "AHU", F), ("AHU", "B", U)]);

        Assert.Equal([F, U], Senses(FlowInference.Complete(graph)));
    }

    [Fact]
    public void Inference_LeavesContradictoryEndsUnknown()
    {
        var graph = Build(
            [("A", NodeKind.Equipment), ("s1", NodeKind.Segment), ("s2", NodeKind.Segment), ("B", NodeKind.Equipment)],
            [("A", "s1", F), ("s1", "s2", U), ("s2", "B", R)]);

        Assert.Equal([F, U, R], Senses(FlowInference.Complete(graph)));
    }

    [Theory]
    [InlineData(FlowSense.Forward, "B")]
    [InlineData(FlowSense.Reverse, "A")]
    [InlineData(FlowSense.Unknown, null)]
    public void Arrow_SitsHalfwayAndPointsDownstream(FlowSense sense, string? towards)
    {
        var graph = Build([("A", NodeKind.Equipment), ("B", NodeKind.Equipment)], [("A", "B", sense)]);

        var drawn = LayOut(graph);

        Assert.All(drawn.Edges, e => Assert.False(e.Attr.ArrowAtSource || e.Attr.ArrowAtTarget));
        Assert.Equal(towards is null ? [] : [towards], Heads(drawn));
        foreach (var arrow in FlowArrows.Of(drawn))
        {
            var curve = arrow.Edge.GeometryEdge.Curve;
            Assert.True((Center(arrow) - (curve.Start + curve.End) / 2).Length < 0.01);
        }
    }

    [Fact]
    public void Arrow_KeepsFlowWhenTheAdapterReorientsAnEdge()
    {
        // No root: the adapter re-orients away from the busiest equipment node (B).
        var graph = Build(
            [("A", NodeKind.Terminal), ("B", NodeKind.Equipment), ("C", NodeKind.Terminal)],
            [("A", "B", F), ("B", "C", F)]) with { RootNodeId = null };

        Assert.Equal(["B", "C"], Heads(LayOut(graph)).Order());
    }

    [Theory]
    [InlineData(FlowSense.Forward)]
    [InlineData(FlowSense.Reverse)]
    public void Run_ShowsOneArrow_FullAndCompact(FlowSense sense)
    {
        var graph = Build(
            [("A", NodeKind.Equipment), ("s1", NodeKind.Segment), ("f", NodeKind.InlineComponent), ("B", NodeKind.Equipment)],
            [("A", "s1", sense), ("s1", "f", sense), ("f", "B", sense)]);

        Assert.Equal([sense == F ? "f" : "s1"], Heads(LayOut(graph)));
        Assert.Equal([sense == F ? "B" : "A"], Heads(LayOut(GraphCompactor.Compact(graph))));
    }

    [Fact]
    public void Electrical_PointsToWhatIsFed()
    {
        var graph = Build([("P", NodeKind.Panel), ("B", NodeKind.Equipment)], [("P", "B", U)])
            with { Discipline = Discipline.Electrical };

        Assert.Equal(["B"], Heads(LayOut(graph)));
    }

    [Theory]
    // Halfway is on the second leg.
    [InlineData(new double[] { 0, 0, 20, 0, 20, 100 }, 20, 40)]
    // Halfway is the corner itself: the arrow slides clear of it.
    [InlineData(new double[] { 0, 0, 50, 0, 50, 50 }, 44.5, 0)]
    // Halfway is on a jog too short for an arrow.
    [InlineData(new double[] { 0, 0, 40, 0, 40, 4, 82, 4 }, 61, 4)]
    public void Arrow_LiesOnAStraightLeg(double[] route, double x, double y)
    {
        var drawn = LayOut(Build([("A", NodeKind.Equipment), ("B", NodeKind.Equipment)], [("A", "B", F)]));
        var curve = new Curve();
        for (var i = 2; i < route.Length; i += 2)
            curve.AddSegment(new LineSegment(new Point(route[i - 2], route[i - 1]), new Point(route[i], route[i + 1])));
        Assert.Single(drawn.Edges).GeometryEdge.EdgeGeometry.Curve = curve;

        var arrow = Assert.Single(FlowArrows.Of(drawn));

        Assert.True((Center(arrow) - new Point(x, y)).Length < 0.01, $"arrow at {Center(arrow)}");
        Assert.Contains("<path", FlowArrows.Svg(drawn));
    }

    [Fact]
    public void Compact_ComparesFlowAlongTheWalk_NotPerEdgeOrientation()
    {
        // Same physical direction A→B, but the closing edge is stored the other way round.
        var graph = Build(
            [("A", NodeKind.Equipment), ("s1", NodeKind.Segment), ("s2", NodeKind.Segment), ("B", NodeKind.Equipment)],
            [("A", "s1", F), ("s2", "s1", R), ("s2", "B", U)]);
        Assert.Equal([F], Senses(GraphCompactor.Compact(graph)));

        var conflicting = Build(
            [("A", NodeKind.Equipment), ("s1", NodeKind.Segment), ("B", NodeKind.Equipment)],
            [("A", "s1", F), ("s1", "B", R)]);
        Assert.Equal([U], Senses(GraphCompactor.Compact(conflicting)));
    }

    [Theory]
    [InlineData(FlowSense.Forward, FlowSense.Forward, FlowSense.Forward)]
    [InlineData(FlowSense.Forward, FlowSense.Reverse, FlowSense.Unknown)]
    [InlineData(FlowSense.Forward, FlowSense.Unknown, FlowSense.Unknown)]
    [InlineData(FlowSense.Unknown, FlowSense.Forward, FlowSense.Unknown)]
    public void Compact_ParallelRunsKeepFlowOnlyWhenTheyAgree(FlowSense one, FlowSense two, FlowSense expected)
    {
        var graph = Build(
            [("A", NodeKind.Junction), ("s1", NodeKind.Segment), ("s2", NodeKind.Segment), ("B", NodeKind.Junction)],
            [("A", "s1", one), ("s1", "B", one), ("A", "s2", two), ("s2", "B", two)]);

        Assert.Equal([expected], Senses(GraphCompactor.Compact(graph)));
    }

    [Fact]
    public void Flow_SurvivesSerialization()
    {
        var graph = Build(
            [("A", NodeKind.Equipment), ("B", NodeKind.Equipment), ("C", NodeKind.Equipment), ("D", NodeKind.Equipment)],
            [("A", "B", F), ("B", "C", R), ("C", "D", U)]);

        Assert.Equal([F, R, U], Senses(SystemGraphSerializer.Deserialize(SystemGraphSerializer.Serialize(graph))));
    }

    private static Graph LayOut(SystemGraph graph)
    {
        var drawn = MsaglGraphAdapter.ToDrawingGraph(graph);
        drawn.CreateGeometryGraph();
        foreach (var node in drawn.Nodes)
            node.GeometryNode.BoundaryCurve = CurveFactory.CreateRectangle(30, 20, new Point());
        Microsoft.Msagl.Miscellaneous.LayoutHelpers.CalculateLayout(drawn.GeometryGraph, drawn.LayoutAlgorithmSettings, null);
        return drawn;
    }

    /// <summary>The component each arrow points at.</summary>
    private static List<string> Heads(Graph graph) => FlowArrows.Of(graph)
        .Select(a => (a.Tip - Center(a)) * (a.Edge.TargetNode.GeometryNode.Center - a.Edge.SourceNode.GeometryNode.Center) > 0
            ? a.Edge.Target
            : a.Edge.Source)
        .ToList();

    private static Point Center(FlowArrow arrow) => (arrow.Tip + (arrow.Left + arrow.Right) / 2) / 2;

    private static IEnumerable<FlowSense> Senses(SystemGraph graph) => graph.Edges.Select(EdgeFlow.Get);

    private static SystemGraph Build(
        (string Id, NodeKind Kind)[] nodes, (string Source, string Target, FlowSense Flow)[] edges)
    {
        var builder = new SystemGraphBuilder().SetSystemType("Test", Discipline.Piping).SetRootNodeId(nodes[0].Id);
        for (var i = 0; i < nodes.Length; i++)
            builder.AddNode(nodes[i].Id, i + 1, nodes[i].Kind);
        foreach (var (source, target, flow) in edges)
        {
            var metadata = new Dictionary<string, object?>();
            EdgeFlow.Write(metadata, flow);
            builder.AddEdge(source, target, EdgeKind.Modeled, null, metadata);
        }

        return builder.Build();
    }
}
