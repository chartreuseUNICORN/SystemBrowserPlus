using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

public class GraphCompactorTests
{
    [Fact]
    public void StraightChain_CollapsesToSingleEdge()
    {
        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("s1", 2, NodeKind.Segment, NodeRole.None),
                ("f1", 3, NodeKind.InlineComponent, NodeRole.None),
                ("s2", 4, NodeKind.Segment, NodeRole.None),
                ("B", 5, NodeKind.Equipment, NodeRole.None),
            ],
            [
                ("A", "s1", EdgeKind.Modeled, null),
                ("s1", "f1", EdgeKind.Modeled, null),
                ("f1", "s2", EdgeKind.Modeled, null),
                ("s2", "B", EdgeKind.Modeled, null),
            ]);

        var result = GraphCompactor.Compact(graph);

        Assert.Equal(["A", "B"], result.Nodes.Select(n => n.Id));
        var edge = Assert.Single(result.Edges);
        Assert.Equal("A", edge.SourceId);
        Assert.Equal("B", edge.TargetId);
        Assert.Equal(EdgeKind.Modeled, edge.Kind);
        Assert.Equal(["s1", "f1", "s2"], edge.InlineComponents.Select(c => c.Id));
        Assert.Equal([0.25, 0.5, 0.75], edge.InlineComponents.Select(c => c.T));
        Assert.Equal(true, edge.Metadata["Compact"]);
        Assert.False(edge.Metadata.ContainsKey("Closing"));
    }

    [Fact]
    public void Junction_SurvivesAsNode_WithOneEdgePerBranch()
    {
        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("s1", 2, NodeKind.Segment, NodeRole.None),
                ("J", 3, NodeKind.Junction, NodeRole.None),
                ("s2", 4, NodeKind.Segment, NodeRole.None),
                ("B", 5, NodeKind.Equipment, NodeRole.None),
                ("s3", 6, NodeKind.Segment, NodeRole.None),
                ("C", 7, NodeKind.Terminal, NodeRole.None),
            ],
            [
                ("A", "s1", EdgeKind.Modeled, null),
                ("s1", "J", EdgeKind.Modeled, null),
                ("J", "s2", EdgeKind.Modeled, null),
                ("s2", "B", EdgeKind.Modeled, null),
                ("J", "s3", EdgeKind.Modeled, null),
                ("s3", "C", EdgeKind.Modeled, null),
            ]);

        var result = GraphCompactor.Compact(graph);

        Assert.Equal(["A", "J", "B", "C"], result.Nodes.Select(n => n.Id));
        Assert.Equal(3, result.Edges.Count);
        Assert.All(result.Edges, e => Assert.Single(e.InlineComponents));
    }

    [Fact]
    public void Apparatus_StaysANode_BetweenTwoChains()
    {
        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("s1", 2, NodeKind.Segment, NodeRole.None),
                ("V", 3, NodeKind.Apparatus, NodeRole.None),
                ("s2", 4, NodeKind.Segment, NodeRole.None),
                ("B", 5, NodeKind.Equipment, NodeRole.None),
            ],
            [
                ("A", "s1", EdgeKind.Modeled, null),
                ("s1", "V", EdgeKind.Modeled, null),
                ("V", "s2", EdgeKind.Modeled, null),
                ("s2", "B", EdgeKind.Modeled, null),
            ]);

        var result = GraphCompactor.Compact(graph);

        Assert.Equal(["A", "V", "B"], result.Nodes.Select(n => n.Id));
        Assert.Equal(2, result.Edges.Count);
        Assert.Equal(["A", "V"], result.Edges.Select(e => e.SourceId));
    }

    [Fact]
    public void DeadEndSegment_StaysANode_AndTerminatesTheChain()
    {
        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("s1", 2, NodeKind.Segment, NodeRole.None),
                ("stub", 3, NodeKind.Segment, NodeRole.None),
            ],
            [
                ("A", "s1", EdgeKind.Modeled, null),
                ("s1", "stub", EdgeKind.Modeled, null),
            ]);

        var result = GraphCompactor.Compact(graph);

        Assert.Equal(["A", "stub"], result.Nodes.Select(n => n.Id));
        var edge = Assert.Single(result.Edges);
        Assert.Equal("A", edge.SourceId);
        Assert.Equal("stub", edge.TargetId);
        Assert.Equal(["s1"], edge.InlineComponents.Select(c => c.Id));
    }

    [Fact]
    public void RootSegment_IsNeverCollapsed()
    {
        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("s1", 2, NodeKind.Segment, NodeRole.None),
                ("s2", 3, NodeKind.Segment, NodeRole.None),
                ("B", 4, NodeKind.Equipment, NodeRole.None),
            ],
            [
                ("A", "s1", EdgeKind.Modeled, null),
                ("s1", "s2", EdgeKind.Modeled, null),
                ("s2", "B", EdgeKind.Modeled, null),
            ],
            rootNodeId: "s1");

        var result = GraphCompactor.Compact(graph);

        Assert.Equal(["A", "s1", "B"], result.Nodes.Select(n => n.Id));
        Assert.Equal(2, result.Edges.Count);
    }

    [Fact]
    public void RoleBearingSegment_IsNeverCollapsed()
    {
        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("p1", 2, NodeKind.Segment, NodeRole.Pump),
                ("s2", 3, NodeKind.Segment, NodeRole.None),
                ("B", 4, NodeKind.Equipment, NodeRole.None),
            ],
            [
                ("A", "p1", EdgeKind.Modeled, null),
                ("p1", "s2", EdgeKind.Modeled, null),
                ("s2", "B", EdgeKind.Modeled, null),
            ]);

        var result = GraphCompactor.Compact(graph);

        Assert.Equal(["A", "p1", "B"], result.Nodes.Select(n => n.Id));
        Assert.Equal(2, result.Edges.Count);
    }

    [Fact]
    public void ClosingMetadata_PropagatesToTheCompactEdge()
    {
        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("s1", 2, NodeKind.Segment, NodeRole.None),
                ("B", 3, NodeKind.Equipment, NodeRole.None),
            ],
            [
                ("A", "s1", EdgeKind.Modeled, null),
                ("s1", "B", EdgeKind.Modeled, new Dictionary<string, object?> { ["Closing"] = true }),
            ]);

        var result = GraphCompactor.Compact(graph);

        var edge = Assert.Single(result.Edges);
        Assert.Equal(true, edge.Metadata["Closing"]);
        Assert.Equal(true, edge.Metadata["Compact"]);
    }

    [Fact]
    public void LogicalChainEdge_MakesTheCompactEdgeLogical()
    {
        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("s1", 2, NodeKind.Segment, NodeRole.None),
                ("s2", 3, NodeKind.Segment, NodeRole.None),
                ("B", 4, NodeKind.Equipment, NodeRole.None),
            ],
            [
                ("A", "s1", EdgeKind.Modeled, null),
                ("s1", "s2", EdgeKind.Logical, null),
                ("s2", "B", EdgeKind.Modeled, null),
            ]);

        var result = GraphCompactor.Compact(graph);

        var edge = Assert.Single(result.Edges);
        Assert.Equal(EdgeKind.Logical, edge.Kind);
    }

    [Fact]
    public void ParallelChains_MergeIntoOneEdge_WithParallelRunsCount()
    {
        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("s1", 2, NodeKind.Segment, NodeRole.None),
                ("s2", 3, NodeKind.Segment, NodeRole.None),
                ("B", 4, NodeKind.Equipment, NodeRole.None),
            ],
            [
                ("A", "s1", EdgeKind.Modeled, null),
                ("s1", "B", EdgeKind.Modeled, null),
                ("A", "s2", EdgeKind.Modeled, null),
                ("s2", "B", EdgeKind.Modeled, null),
            ]);

        var result = GraphCompactor.Compact(graph);

        Assert.Equal(["A", "B"], result.Nodes.Select(n => n.Id));
        var edge = Assert.Single(result.Edges);
        Assert.Equal(2, edge.Metadata["ParallelRuns"]);
        Assert.Equal(["s1", "s2"], edge.InlineComponents.Select(c => c.Id));
        Assert.Equal([1.0 / 3.0, 2.0 / 3.0], edge.InlineComponents.Select(c => c.T));
    }

    [Fact]
    public void AnchorlessCycle_IsLeftUntouched()
    {
        var graph = BuildGraph(
            [
                ("s1", 1, NodeKind.Segment, NodeRole.None),
                ("s2", 2, NodeKind.Segment, NodeRole.None),
                ("s3", 3, NodeKind.Segment, NodeRole.None),
            ],
            [
                ("s1", "s2", EdgeKind.Modeled, null),
                ("s2", "s3", EdgeKind.Modeled, null),
                ("s3", "s1", EdgeKind.Modeled, null),
            ]);

        var result = GraphCompactor.Compact(graph);

        Assert.Equal(["s1", "s2", "s3"], result.Nodes.Select(n => n.Id));
        Assert.Equal(3, result.Edges.Count);
        Assert.All(result.Edges, e => Assert.Empty(e.InlineComponents));
    }

    [Fact]
    public void SelfLoopChain_CollapsesToASelfLoopEdge()
    {
        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("s1", 2, NodeKind.Segment, NodeRole.None),
                ("s2", 3, NodeKind.Segment, NodeRole.None),
            ],
            [
                ("A", "s1", EdgeKind.Modeled, null),
                ("s1", "s2", EdgeKind.Modeled, null),
                ("s2", "A", EdgeKind.Modeled, null),
            ]);

        var result = GraphCompactor.Compact(graph);

        var node = Assert.Single(result.Nodes);
        Assert.Equal("A", node.Id);
        var edge = Assert.Single(result.Edges);
        Assert.Equal("A", edge.SourceId);
        Assert.Equal("A", edge.TargetId);
        Assert.Equal(["s1", "s2"], edge.InlineComponents.Select(c => c.Id));
    }

    [Fact]
    public void CompactEdgeDirection_FollowsTheFirstChainEdge()
    {
        // Chain edges all point away from B: B->s2, s2->s1, s1->A. The walk starts at A
        // (first anchor in node order) but the first edge it crosses is s1->A, so the
        // emitted edge runs B->A and the inline order is reversed to match.
        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("s1", 2, NodeKind.Segment, NodeRole.None),
                ("s2", 3, NodeKind.Segment, NodeRole.None),
                ("B", 4, NodeKind.Equipment, NodeRole.None),
            ],
            [
                ("B", "s2", EdgeKind.Modeled, null),
                ("s2", "s1", EdgeKind.Modeled, null),
                ("s1", "A", EdgeKind.Modeled, null),
            ]);

        var result = GraphCompactor.Compact(graph);

        var edge = Assert.Single(result.Edges);
        Assert.Equal("B", edge.SourceId);
        Assert.Equal("A", edge.TargetId);
        Assert.Equal(["s2", "s1"], edge.InlineComponents.Select(c => c.Id));
        Assert.Equal([1.0 / 3.0, 2.0 / 3.0], edge.InlineComponents.Select(c => c.T));
    }

    [Fact]
    public void Compact_IsIdempotent()
    {
        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("s1", 2, NodeKind.Segment, NodeRole.None),
                ("J", 3, NodeKind.Junction, NodeRole.None),
                ("s2", 4, NodeKind.Segment, NodeRole.None),
                ("B", 5, NodeKind.Equipment, NodeRole.None),
                ("s3", 6, NodeKind.Segment, NodeRole.None),
                ("C", 7, NodeKind.Terminal, NodeRole.None),
            ],
            [
                ("A", "s1", EdgeKind.Modeled, null),
                ("s1", "J", EdgeKind.Modeled, null),
                ("J", "s2", EdgeKind.Modeled, null),
                ("s2", "B", EdgeKind.Modeled, null),
                ("J", "s3", EdgeKind.Modeled, null),
                ("s3", "C", EdgeKind.Modeled, null),
            ]);

        var once = GraphCompactor.Compact(graph);
        var twice = GraphCompactor.Compact(once);

        Assert.Equal(once.Nodes.Select(n => n.Id), twice.Nodes.Select(n => n.Id));
        Assert.Equal(
            once.Edges.Select(Describe),
            twice.Edges.Select(Describe));
    }

    [Fact]
    public void NoCollapsibleNodes_ReturnsTheSameInstance()
    {
        var graph = BuildGraph(
            [
                ("P", 1, NodeKind.Panel, NodeRole.None),
                ("E", 2, NodeKind.Equipment, NodeRole.None),
                ("T", 3, NodeKind.Terminal, NodeRole.None),
            ],
            [
                ("P", "E", EdgeKind.Logical, null),
                ("E", "T", EdgeKind.Logical, null),
            ]);

        var result = GraphCompactor.Compact(graph);

        Assert.Same(graph, result);
    }

    [Fact]
    public void NonGraphProperties_AreCarriedThrough()
    {
        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("s1", 2, NodeKind.Segment, NodeRole.None),
                ("B", 3, NodeKind.Equipment, NodeRole.None),
            ],
            [
                ("A", "s1", EdgeKind.Modeled, null),
                ("s1", "B", EdgeKind.Modeled, null),
            ],
            rootNodeId: "A",
            systemIds: [11, 22],
            classifications: ["SupplyHydronic", "ReturnHydronic"],
            discipline: Discipline.Duct,
            typeName: "CHWS");

        var result = GraphCompactor.Compact(graph);

        Assert.Equal("CHWS", result.SystemTypeName);
        Assert.Equal(Discipline.Duct, result.Discipline);
        Assert.Equal([11L, 22L], result.SystemIds);
        Assert.Equal("A", result.RootNodeId);
        Assert.Equal(["SupplyHydronic", "ReturnHydronic"], result.Classifications);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void DirectEdgeAfterParallelChain_MergesRegardlessOfOrder(int order)
    {
        var chainEdges = new (string Src, string Tgt, EdgeKind Kind, Dictionary<string, object?>? Metadata)[]
        {
            ("A", "x", EdgeKind.Modeled, null),
            ("x", "B", EdgeKind.Modeled, null),
        };
        var directEdge = ("A", "B", EdgeKind.Modeled, (Dictionary<string, object?>?)null);

        var edges = order == 0
            ? new[] { chainEdges[0], chainEdges[1], directEdge }
            : new[] { directEdge, chainEdges[0], chainEdges[1] };

        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("x", 2, NodeKind.Segment, NodeRole.None),
                ("B", 3, NodeKind.Equipment, NodeRole.None),
            ],
            edges);

        var result = GraphCompactor.Compact(graph);

        var edge = Assert.Single(result.Edges);
        Assert.Equal(["x"], edge.InlineComponents.Select(c => c.Id));
        Assert.Equal(2, edge.Metadata["ParallelRuns"]);
        Assert.Equal(true, edge.Metadata["Compact"]);
    }

    [Theory]
    [InlineData(0)] // c1, c2, direct
    [InlineData(1)] // c1, direct, c2
    [InlineData(2)] // direct, c1, c2
    public void TwoChainsAndDirectEdge_AllOrders_YieldOneEdgeWithThreeRuns(int order)
    {
        var graph = BuildTwoChainsAndDirectEdgeGraph(order);

        var result = GraphCompactor.Compact(graph);

        var edge = Assert.Single(result.Edges);
        Assert.Equal(3, edge.Metadata["ParallelRuns"]);
        Assert.Equal(
            new HashSet<string> { "x", "y" },
            edge.InlineComponents.Select(c => c.Id).ToHashSet());
    }

    [Fact]
    public void Idempotent_WithParallelRuns()
    {
        // [c1, direct, c2] order.
        var graph = BuildTwoChainsAndDirectEdgeGraph(1);

        var once = GraphCompactor.Compact(graph);
        var twice = GraphCompactor.Compact(once);

        var onceEdge = Assert.Single(once.Edges);
        var twiceEdge = Assert.Single(twice.Edges);
        Assert.Equal(3, onceEdge.Metadata["ParallelRuns"]);
        Assert.Equal(3, twiceEdge.Metadata["ParallelRuns"]);
        Assert.Equal(
            onceEdge.InlineComponents.Select(c => c.Id).ToHashSet(),
            twiceEdge.InlineComponents.Select(c => c.Id).ToHashSet());
    }

    private static SystemGraph BuildTwoChainsAndDirectEdgeGraph(int order)
    {
        var c1 = new (string Src, string Tgt, EdgeKind Kind, Dictionary<string, object?>? Metadata)[]
        {
            ("A", "x", EdgeKind.Modeled, null),
            ("x", "B", EdgeKind.Modeled, null),
        };
        var c2 = new (string Src, string Tgt, EdgeKind Kind, Dictionary<string, object?>? Metadata)[]
        {
            ("A", "y", EdgeKind.Modeled, null),
            ("y", "B", EdgeKind.Modeled, null),
        };
        var direct = ("A", "B", EdgeKind.Modeled, (Dictionary<string, object?>?)null);

        var edges = order switch
        {
            0 => [.. c1, .. c2, direct],
            1 => new[] { c1[0], c1[1], direct, c2[0], c2[1] },
            _ => new[] { direct, c1[0], c1[1], c2[0], c2[1] },
        };

        return BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("x", 2, NodeKind.Segment, NodeRole.None),
                ("y", 3, NodeKind.Segment, NodeRole.None),
                ("B", 4, NodeKind.Equipment, NodeRole.None),
            ],
            edges);
    }

    [Fact]
    public void FindEdgeUndirected_MatchesEitherDirection_AndReturnsNullWhenAbsent()
    {
        var graph = BuildGraph(
            [
                ("A", 1, NodeKind.Equipment, NodeRole.None),
                ("B", 2, NodeKind.Equipment, NodeRole.None),
                ("C", 3, NodeKind.Equipment, NodeRole.None),
            ],
            [("A", "B", EdgeKind.Modeled, null)]);

        Assert.NotNull(GraphCompactor.FindEdgeUndirected(graph, "A", "B"));
        Assert.NotNull(GraphCompactor.FindEdgeUndirected(graph, "B", "A"));
        Assert.Null(GraphCompactor.FindEdgeUndirected(graph, "A", "C"));
    }

    private static string Describe(SysEdge edge) =>
        $"{edge.SourceId}->{edge.TargetId}|{edge.Kind}|" +
        string.Join(",", edge.InlineComponents.Select(c => c.Id)) + "|" +
        string.Join(",", edge.Metadata.Keys.OrderBy(k => k, StringComparer.Ordinal));

    private static SystemGraph BuildGraph(
        (string Id, long ElemId, NodeKind Kind, NodeRole Role)[] nodes,
        (string Src, string Tgt, EdgeKind Kind, Dictionary<string, object?>? Metadata)[] edges,
        string? rootNodeId = null,
        long[]? systemIds = null,
        string[]? classifications = null,
        Discipline discipline = Discipline.Piping,
        string typeName = "Type A")
    {
        var builder = new SystemGraphBuilder().SetSystemType(typeName, discipline);

        foreach (var id in systemIds ?? [1L])
        {
            builder.AddSystemId(id);
        }

        foreach (var classification in classifications ?? [])
        {
            builder.AddClassification(classification);
        }

        foreach (var (id, elemId, kind, role) in nodes)
        {
            builder.AddNode(id, elemId, kind, role, name: id);
        }

        foreach (var (src, tgt, kind, metadata) in edges)
        {
            builder.AddEdge(src, tgt, kind, colorHex: null, metadata: metadata);
        }

        if (rootNodeId is not null)
        {
            builder.SetRootNodeId(rootNodeId);
        }

        return builder.Build();
    }
}
