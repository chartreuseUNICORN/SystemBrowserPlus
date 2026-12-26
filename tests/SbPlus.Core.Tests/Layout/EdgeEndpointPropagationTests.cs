using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

/// <summary>
/// Endpoint and system tags must survive the two pure rewrites a graph goes through before
/// layout: merging several systems into one graph, and compacting pass-through runs.
/// </summary>
public class EdgeEndpointPropagationTests
{
    private static EdgeEndpoint End(int id) => new() { ConnectorId = id };

    // ---------- GraphMerger ----------

    [Fact]
    public void Merge_DuplicateEdge_FillsTheKeptEdgesNullEnds()
    {
        var g1 = Graph(b =>
        {
            b.AddNode("A", 1, NodeKind.Equipment).AddNode("B", 2, NodeKind.Equipment);
            b.AddEdge("A", "B", EdgeKind.Modeled);
        });
        var g2 = Graph(b =>
        {
            b.AddNode("A", 1, NodeKind.Equipment).AddNode("B", 2, NodeKind.Equipment);
            b.AddEdge("A", "B", EdgeKind.Modeled, null, null, End(11), End(22), 77, "SupplyHydronic");
        });

        var edge = Assert.Single(GraphMerger.Merge([g1, g2]).Edges);

        Assert.Equal(11, edge.SourceEnd!.ConnectorId);
        Assert.Equal(22, edge.TargetEnd!.ConnectorId);
        Assert.Equal(77, edge.SystemId);
        Assert.Equal("SupplyHydronic", edge.SystemClassification);
    }

    [Fact]
    public void Merge_DuplicateEdgeStoredBackwards_SwapsItsEndsBeforeFilling()
    {
        var g1 = Graph(b =>
        {
            b.AddNode("A", 1, NodeKind.Equipment).AddNode("B", 2, NodeKind.Equipment);
            b.AddEdge("A", "B", EdgeKind.Modeled);
        });
        var g2 = Graph(b =>
        {
            b.AddNode("A", 1, NodeKind.Equipment).AddNode("B", 2, NodeKind.Equipment);
            // Same physical connection, recorded the other way round: c22 is on B, c11 on A.
            b.AddEdge("B", "A", EdgeKind.Modeled, null, null, End(22), End(11));
        });

        var edge = Assert.Single(GraphMerger.Merge([g1, g2]).Edges);

        Assert.Equal("A", edge.SourceId);
        Assert.Equal(11, edge.SourceEnd!.ConnectorId);
        Assert.Equal(22, edge.TargetEnd!.ConnectorId);
    }

    [Fact]
    public void Merge_KeptEdgeKeepsItsOwnEnds()
    {
        var g1 = Graph(b =>
        {
            b.AddNode("A", 1, NodeKind.Equipment).AddNode("B", 2, NodeKind.Equipment);
            b.AddEdge("A", "B", EdgeKind.Modeled, null, null, End(1), null, 5, null);
        });
        var g2 = Graph(b =>
        {
            b.AddNode("A", 1, NodeKind.Equipment).AddNode("B", 2, NodeKind.Equipment);
            b.AddEdge("A", "B", EdgeKind.Modeled, null, null, End(9), End(8), 6, "ReturnHydronic");
        });

        var edge = Assert.Single(GraphMerger.Merge([g1, g2]).Edges);

        Assert.Equal(1, edge.SourceEnd!.ConnectorId);
        Assert.Equal(5, edge.SystemId);
        Assert.Equal(8, edge.TargetEnd!.ConnectorId);
        Assert.Equal("ReturnHydronic", edge.SystemClassification);
    }

    // ---------- GraphCompactor ----------

    [Fact]
    public void Compact_Chain_TakesTheOuterEndsAtEachAnchor()
    {
        var graph = Graph(b =>
        {
            b.AddNode("A", 1, NodeKind.Equipment)
                .AddNode("s1", 2, NodeKind.Segment)
                .AddNode("s2", 3, NodeKind.Segment)
                .AddNode("B", 4, NodeKind.Equipment);
            b.AddEdge("A", "s1", EdgeKind.Modeled, null, null, End(1), End(2));
            b.AddEdge("s1", "s2", EdgeKind.Modeled, null, null, End(3), End(4), 55, "SupplyHydronic");
            b.AddEdge("s2", "B", EdgeKind.Modeled, null, null, End(5), End(6));
        });

        var edge = Assert.Single(GraphCompactor.Compact(graph).Edges);

        Assert.Equal("A", edge.SourceId);
        Assert.Equal("B", edge.TargetId);
        Assert.Equal(1, edge.SourceEnd!.ConnectorId);
        Assert.Equal(6, edge.TargetEnd!.ConnectorId);
        // First non-null along the chain, wherever on the chain it sits.
        Assert.Equal(55, edge.SystemId);
        Assert.Equal("SupplyHydronic", edge.SystemClassification);
    }

    [Fact]
    public void Compact_ChainStoredWithMixedOrientations_StillPutsEachEndOnItsOwnAnchor()
    {
        var graph = Graph(b =>
        {
            b.AddNode("A", 1, NodeKind.Equipment)
                .AddNode("s1", 2, NodeKind.Segment)
                .AddNode("s2", 3, NodeKind.Segment)
                .AddNode("B", 4, NodeKind.Equipment);
            // Anchor A is stored as the TARGET of the first edge, anchor B as the SOURCE of the last.
            b.AddEdge("s1", "A", EdgeKind.Modeled, null, null, End(2), End(1));
            b.AddEdge("s1", "s2", EdgeKind.Modeled, null, null, End(3), End(4));
            b.AddEdge("B", "s2", EdgeKind.Modeled, null, null, End(6), End(5));
        });

        var edge = Assert.Single(GraphCompactor.Compact(graph).Edges);

        // Direction follows the first walked edge, which is stored s1 -> A, so the compact edge
        // runs B -> A; the endpoints follow the ids, not the walk.
        Assert.Equal("B", edge.SourceId);
        Assert.Equal("A", edge.TargetId);
        Assert.Equal(6, edge.SourceEnd!.ConnectorId);
        Assert.Equal(1, edge.TargetEnd!.ConnectorId);
    }

    [Fact]
    public void Compact_ParallelRuns_KeepTheFirstRunsEndsAndFillItsGaps()
    {
        var graph = Graph(b =>
        {
            b.AddNode("A", 1, NodeKind.Equipment)
                .AddNode("x", 2, NodeKind.Segment)
                .AddNode("y", 3, NodeKind.Segment)
                .AddNode("B", 4, NodeKind.Equipment);
            // Run 1: nothing known at A, c6 known at B.
            b.AddEdge("A", "x", EdgeKind.Modeled);
            b.AddEdge("x", "B", EdgeKind.Modeled, null, null, End(5), End(6));
            // Run 2, stored backwards: c9 is the connector on A.
            b.AddEdge("B", "y", EdgeKind.Modeled, null, null, End(7), End(8));
            b.AddEdge("y", "A", EdgeKind.Modeled, null, null, End(10), End(9), 12, "OtherPipe");
        });

        var edge = Assert.Single(GraphCompactor.Compact(graph).Edges);

        Assert.Equal(2.0, Convert.ToDouble(edge.Metadata["ParallelRuns"]));
        Assert.Equal("A", edge.SourceId);
        Assert.Equal(9, edge.SourceEnd!.ConnectorId);
        Assert.Equal(6, edge.TargetEnd!.ConnectorId);
        Assert.Equal(12, edge.SystemId);
        Assert.Equal("OtherPipe", edge.SystemClassification);
    }

    [Fact]
    public void Compact_AnchorToAnchorEdge_KeepsItsEndsUntouched()
    {
        var graph = Graph(b =>
        {
            b.AddNode("A", 1, NodeKind.Equipment).AddNode("B", 2, NodeKind.Equipment)
                .AddNode("s1", 3, NodeKind.Segment).AddNode("C", 4, NodeKind.Equipment);
            b.AddEdge("A", "B", EdgeKind.Modeled, null, null, End(1), End(2), 3, "SupplyHydronic");
            b.AddEdge("B", "s1", EdgeKind.Modeled);
            b.AddEdge("s1", "C", EdgeKind.Modeled);
        });

        var result = GraphCompactor.Compact(graph);

        var direct = Assert.Single(result.Edges, e => e.SourceId == "A" && e.TargetId == "B");
        Assert.Equal(1, direct.SourceEnd!.ConnectorId);
        Assert.Equal(2, direct.TargetEnd!.ConnectorId);
        Assert.Equal(3, direct.SystemId);
    }

    [Fact]
    public void Compact_ParallelRunStoredBackwards_AlignsEndsAndFlowTogether()
    {
        var graph = Graph(b =>
        {
            b.AddNode("A", 1, NodeKind.Equipment)
                .AddNode("x", 2, NodeKind.Segment)
                .AddNode("B", 3, NodeKind.Equipment);
            b.AddEdge("A", "x", EdgeKind.Modeled, null, Flow(FlowSense.Forward));
            b.AddEdge("x", "B", EdgeKind.Modeled, null, Flow(FlowSense.Forward));
            // Also flows A to B, but is stored B -> A.
            b.AddEdge("B", "A", EdgeKind.Modeled, null, Flow(FlowSense.Reverse), End(22), End(11));
        });

        var edge = Assert.Single(GraphCompactor.Compact(graph).Edges);

        Assert.Equal("A", edge.SourceId);
        Assert.Equal(11, edge.SourceEnd!.ConnectorId);
        Assert.Equal(22, edge.TargetEnd!.ConnectorId);
        Assert.Equal(FlowSense.Forward, EdgeFlow.Get(edge));
    }

    private static Dictionary<string, object?> Flow(FlowSense sense)
    {
        var metadata = new Dictionary<string, object?>();
        EdgeFlow.Write(metadata, sense);
        return metadata;
    }

    private static SystemGraph Graph(Action<SystemGraphBuilder> build)
    {
        var builder = new SystemGraphBuilder().SetSystemType("Type A", Discipline.Piping).AddSystemId(1);
        build(builder);
        return builder.Build();
    }
}
