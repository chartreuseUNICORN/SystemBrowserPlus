using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Serialization;
using Xunit;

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
    [InlineData(FlowSense.Forward, ArrowStyle.None, ArrowStyle.Normal)]
    [InlineData(FlowSense.Reverse, ArrowStyle.Normal, ArrowStyle.None)]
    [InlineData(FlowSense.Unknown, ArrowStyle.None, ArrowStyle.None)]
    public void Adapter_PutsArrowAtTheDownstreamEnd(FlowSense sense, ArrowStyle atSource, ArrowStyle atTarget)
    {
        var graph = Build([("A", NodeKind.Equipment), ("B", NodeKind.Equipment)], [("A", "B", sense)]);

        var edge = Assert.Single(MsaglGraphAdapter.ToDrawingGraph(graph).Edges);

        Assert.Equal("A", edge.Source);
        Assert.Equal(atSource, edge.Attr.ArrowheadAtSource);
        Assert.Equal(atTarget, edge.Attr.ArrowheadAtTarget);
    }

    [Fact]
    public void Adapter_KeepsFlowWhenItReorientsAnEdge()
    {
        // No root: the adapter re-orients away from the busiest equipment node (B).
        var graph = Build(
            [("A", NodeKind.Terminal), ("B", NodeKind.Equipment), ("C", NodeKind.Terminal)],
            [("A", "B", F), ("B", "C", F)]) with { RootNodeId = null };

        var edges = MsaglGraphAdapter.ToDrawingGraph(graph).Edges.ToList();

        var flipped = Assert.Single(edges, e => e.Target == "A");
        Assert.Equal(ArrowStyle.Normal, flipped.Attr.ArrowheadAtSource);
        Assert.Equal(ArrowStyle.None, flipped.Attr.ArrowheadAtTarget);
    }

    [Theory]
    [InlineData(FlowSense.Forward)]
    [InlineData(FlowSense.Reverse)]
    public void Run_ShowsOneArrowAtTheSameEnd_FullAndCompact(FlowSense sense)
    {
        var graph = Build(
            [("A", NodeKind.Equipment), ("s1", NodeKind.Segment), ("f", NodeKind.InlineComponent),
             ("s2", NodeKind.Segment), ("B", NodeKind.Equipment)],
            [("A", "s1", sense), ("s1", "f", sense), ("f", "s2", sense), ("s2", "B", sense)]);
        var downstream = sense == F ? "B" : "A";

        foreach (var g in new[] { graph, GraphCompactor.Compact(graph) })
        {
            var heads = MsaglGraphAdapter.ToDrawingGraph(g).Edges.SelectMany(Heads).ToList();
            Assert.Equal([downstream], heads);
        }
    }

    [Fact]
    public void Electrical_KeepsItsExistingArrows()
    {
        var graph = Build([("P", NodeKind.Panel), ("B", NodeKind.Equipment)], [("P", "B", U)])
            with { Discipline = Discipline.Electrical };

        Assert.True(Assert.Single(MsaglGraphAdapter.ToDrawingGraph(graph).Edges).Attr.ArrowAtTarget);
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

    private static IEnumerable<string> Heads(Edge e)
    {
        if (e.Attr.ArrowAtSource) yield return e.Source;
        if (e.Attr.ArrowAtTarget) yield return e.Target;
    }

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
