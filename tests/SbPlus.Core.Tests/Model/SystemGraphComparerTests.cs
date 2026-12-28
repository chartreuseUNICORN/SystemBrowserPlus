using SbPlus.Core.Layout;
using SbPlus.Core.Editing;
using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Model;

public class SystemGraphComparerTests
{
    [Fact]
    public void OrderDirectionAndMetadata_DoNotMatter()
    {
        var a = Graph([Node("A", 1), Node("B", 2), Node("C", 3)], [Edge("A", "B"), Edge("B", "C")]);
        var b = Graph(
            [Node("C", 3), Node("A", 1) with { Metadata = new Dictionary<string, object?> { ["TapT"] = 0.4 } }, Node("B", 2)],
            [Edge("C", "B") with { Metadata = new Dictionary<string, object?> { ["Closing"] = true } }, Edge("A", "B")]);

        Assert.True(SystemGraphComparer.DrawsTheSame(a, b));
    }

    [Fact]
    public void InsertedNode_Differs() =>
        Assert.False(SystemGraphComparer.DrawsTheSame(
            Graph([Node("A", 1), Node("B", 2)], [Edge("A", "B")]),
            Graph([Node("A", 1), Node("V", 9), Node("B", 2)], [Edge("A", "V"), Edge("V", "B")])));

    [Fact]
    public void RenamedNode_Differs() =>
        Assert.False(SystemGraphComparer.DrawsTheSame(
            Graph([Node("A", 1)], []), Graph([Node("A", 1) with { Name = "Pump" }], [])));

    [Fact]
    public void RewiredEdge_WithTheSameCounts_Differs()
    {
        SysNode[] nodes = [Node("A", 1), Node("B", 2), Node("C", 3)];

        Assert.False(SystemGraphComparer.DrawsTheSame(
            Graph(nodes, [Edge("A", "B"), Edge("B", "C")]), Graph(nodes, [Edge("A", "B"), Edge("A", "C")])));
    }

    [Fact]
    public void ParallelEdges_AreCounted()
    {
        SysNode[] nodes = [Node("A", 1), Node("B", 2), Node("C", 3)];

        Assert.False(SystemGraphComparer.DrawsTheSame(
            Graph(nodes, [Edge("A", "B"), Edge("A", "B"), Edge("B", "C")]),
            Graph(nodes, [Edge("A", "B"), Edge("B", "C"), Edge("B", "C")])));
    }

    [Fact]
    public void CriticalPath_Matters()
    {
        var plain = Graph([Node("A", 1)], []);
        var one = plain with { CriticalPath = new CriticalPathInfo { ElementIds = new HashSet<long> { 1 } } };
        var sameAgain = plain with { CriticalPath = new CriticalPathInfo { ElementIds = new HashSet<long> { 1 } } };
        var other = plain with { CriticalPath = new CriticalPathInfo { ElementIds = new HashSet<long> { 2 } } };

        Assert.True(SystemGraphComparer.DrawsTheSame(one, sameAgain));
        Assert.False(SystemGraphComparer.DrawsTheSame(plain, one));
        Assert.False(SystemGraphComparer.DrawsTheSame(one, other));
    }

    [Fact]
    public void FlowDirection_Matters_ButNotTheEdgeOrientation()
    {
        SysNode[] nodes = [Node("A", 1), Node("B", 2)];
        var forward = Graph(nodes, [EdgeFlow.With(Edge("A", "B"), FlowSense.Forward)]);

        Assert.True(SystemGraphComparer.DrawsTheSame(
            forward, Graph(nodes, [EdgeFlow.With(Edge("B", "A"), FlowSense.Reverse)])));
        Assert.False(SystemGraphComparer.DrawsTheSame(
            forward, Graph(nodes, [EdgeFlow.With(Edge("A", "B"), FlowSense.Reverse)])));
    }

    private static SysNode Node(string id, long elementId) =>
        new() { Id = id, ElementId = elementId, Kind = NodeKind.Equipment };

    private static SysEdge Edge(string from, string to) =>
        new() { SourceId = from, TargetId = to, Kind = EdgeKind.Modeled };

    private static SystemGraph Graph(IReadOnlyList<SysNode> nodes, IReadOnlyList<SysEdge> edges) =>
        new() { SystemTypeName = "T", Discipline = Discipline.Piping, SystemIds = [1], Nodes = nodes, Edges = edges };

    /// <summary>A quiet refresh can start at another pipe while the folded drawing stays.</summary>
    [Fact]
    public void ARefreshThatStartsElsewhere_StillFindsTheDrawnRuns()
    {
        var b = new SystemGraphBuilder().SetSystemType("Supply Air", Discipline.Duct).SetRootNodeId("A");
        foreach (var (id, i) in new[] { "A", "s1", "s2", "B" }.Select((id, i) => (id, i)))
            b.AddNode(id, i + 1, id[0] == 's' ? NodeKind.Segment : NodeKind.Junction, id, "Ducts");
        foreach (var (from, to) in new[] { ("A", "s1"), ("s1", "B"), ("A", "s2"), ("s2", "B") })
            b.AddEdge(from, to, EdgeKind.Modeled);
        var drawn = b.Build();
        var displayed = GraphCompactor.Compact(drawn);
        var fresh = drawn with { RootNodeId = "s1" };

        var refreshed = SystemGraphComparer.Refresh(drawn, fresh)!;

        Assert.Single(DropResolver.OnEdge(fresh, displayed, "A", "B", 0.5));
        Assert.Equal(2, DropResolver.OnEdge(refreshed, displayed, "A", "B", 0.5).Count);
        Assert.Equal(displayed.RootNodeId, GraphCompactor.Compact(refreshed).RootNodeId);
        Assert.Null(SystemGraphComparer.Refresh(drawn, drawn with { Edges = [.. drawn.Edges.Skip(1)] }));
    }
}
