using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

public class GraphMergerTests
{
    [Fact]
    public void SingleGraph_ReturnedUnchanged()
    {
        var graph = BuildGraph("Type A", [1], [("A", 100)], [("A", "A", EdgeKind.Logical)]);

        var result = GraphMerger.Merge([graph]);

        Assert.Same(graph, result);
    }

    [Fact]
    public void TwoGraphs_MergesNodes()
    {
        var g1 = BuildGraph("Type A", [1], [("A", 100), ("B", 200)], []);
        var g2 = BuildGraph("Type A", [2], [("C", 300), ("D", 400)], []);

        var result = GraphMerger.Merge([g1, g2]);

        Assert.Equal(4, result.Nodes.Count);
        Assert.Equal("Type A", result.SystemTypeName);
        Assert.Equal([1L, 2L], result.SystemIds);
    }

    [Fact]
    public void SharedNodes_Deduplicated()
    {
        var g1 = BuildGraph("Type A", [1], [("A", 100), ("B", 200)], []);
        var g2 = BuildGraph("Type A", [2], [("B", 200), ("C", 300)], []);

        var result = GraphMerger.Merge([g1, g2]);

        Assert.Equal(3, result.Nodes.Count);
        Assert.Equal(["A", "B", "C"], result.Nodes.Select(n => n.Id));
    }

    [Fact]
    public void NodesSharingAnElementId_AreAllKept_AndEveryEdgeEndpointResolves()
    {
        // Virtual tap junctions elem_<id>_j0/_j1/_j2 share one ElementId but are distinct
        // nodes; keying dedupe on ElementId used to delete them and leave dangling edges.
        var g1 = BuildGraph(
            "Type A", [1],
            [("elem_100_j0", 100), ("elem_100_j1", 100), ("elem_100_j2", 100), ("elem_21", 21)],
            [
                ("elem_100_j0", "elem_100_j1", EdgeKind.Modeled),
                ("elem_100_j1", "elem_100_j2", EdgeKind.Modeled),
                ("elem_100_j1", "elem_21", EdgeKind.Modeled),
            ]);
        var g2 = BuildGraph(
            "Type A", [2],
            [("elem_21", 21), ("elem_7", 7)],
            [("elem_21", "elem_7", EdgeKind.Modeled)]);

        var result = GraphMerger.Merge([g1, g2]);

        var nodeIds = result.Nodes.Select(n => n.Id).ToList();
        Assert.Equal(
            ["elem_100_j0", "elem_100_j1", "elem_100_j2", "elem_21", "elem_7"],
            nodeIds);
        Assert.Equal(nodeIds.Count, nodeIds.Distinct().Count());

        var known = new HashSet<string>(nodeIds);
        foreach (var edge in result.Edges)
        {
            Assert.Contains(edge.SourceId, known);
            Assert.Contains(edge.TargetId, known);
        }

        Assert.Equal(4, result.Edges.Count);
    }

    [Fact]
    public void RoleConflict_KeepsFirstAndReportsWarning()
    {
        var g1 = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping).AddSystemId(1)
            .AddNode("A", 100, NodeKind.Equipment, NodeRole.HeatTransfer)
            .Build();
        var g2 = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping).AddSystemId(2)
            .AddNode("A", 100, NodeKind.Equipment, NodeRole.Pump)
            .Build();

        var result = GraphMerger.Merge([g1, g2], out var warnings);

        var node = Assert.Single(result.Nodes);
        Assert.Equal(NodeRole.HeatTransfer, node.Role);
        Assert.Equal(["role conflict on A: HeatTransfer vs Pump"], warnings);
    }

    [Fact]
    public void NoRoleConflict_ReportsNoWarnings()
    {
        var g1 = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping).AddSystemId(1)
            .AddNode("A", 100, NodeKind.Equipment)
            .Build();
        var g2 = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping).AddSystemId(2)
            .AddNode("A", 100, NodeKind.Equipment, NodeRole.Pump)
            .AddNode("B", 200, NodeKind.Equipment, NodeRole.Pump)
            .Build();

        GraphMerger.Merge([g1, g2], out var warnings);

        Assert.Empty(warnings);
    }

    [Fact]
    public void Edges_Unioned()
    {
        var g1 = BuildGraph("Type A", [1], [("A", 100), ("B", 200)], [("A", "B", EdgeKind.Modeled)]);
        var g2 = BuildGraph("Type A", [2], [("C", 300), ("D", 400)], [("C", "D", EdgeKind.Modeled)]);

        var result = GraphMerger.Merge([g1, g2]);

        Assert.Equal(2, result.Edges.Count);
    }

    [Fact]
    public void DuplicateEdges_Deduplicated()
    {
        var g1 = BuildGraph("Type A", [1], [("A", 100), ("B", 200)], [("A", "B", EdgeKind.Modeled)]);
        var g2 = BuildGraph("Type A", [2], [("A", 100), ("B", 200)], [("A", "B", EdgeKind.Modeled)]);

        var result = GraphMerger.Merge([g1, g2]);

        Assert.Single(result.Edges);
    }

    [Fact]
    public void EmptyList_Throws()
    {
        Assert.Throws<ArgumentException>(() => GraphMerger.Merge([]));
    }

    [Fact]
    public void PreservesDiscipline()
    {
        var g1 = BuildGraph("Type A", [1], [("A", 100)], [], Discipline.Duct);
        var g2 = BuildGraph("Type A", [2], [("B", 200)], [], Discipline.Duct);

        var result = GraphMerger.Merge([g1, g2]);

        Assert.Equal(Discipline.Duct, result.Discipline);
    }

    [Fact]
    public void PreservesEdgeColor()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping)
            .AddSystemId(1)
            .AddNode("A", 100, NodeKind.Equipment)
            .AddNode("B", 200, NodeKind.Terminal);
        builder.AddEdge("A", "B", EdgeKind.Modeled, "#FF0000");
        var graph = builder.Build();

        var result = GraphMerger.Merge([graph]);

        Assert.Equal("#FF0000", result.Edges[0].ColorHex);
    }

    [Fact]
    public void Classifications_Unioned()
    {
        var g1 = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping).AddSystemId(1)
            .AddClassification("SupplyHydronic")
            .AddClassification("OtherPipe")
            .AddNode("A", 100, NodeKind.Equipment)
            .Build();
        var g2 = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping).AddSystemId(2)
            .AddClassification("ReturnHydronic")
            .AddClassification("OtherPipe")
            .AddNode("B", 200, NodeKind.Equipment)
            .Build();

        var result = GraphMerger.Merge([g1, g2]);

        Assert.Equal(["SupplyHydronic", "OtherPipe", "ReturnHydronic"], result.Classifications);
    }

    [Fact]
    public void ReversedEdge_Deduplicated()
    {
        var g1 = BuildGraph("Type A", [1], [("A", 100), ("B", 200)], [("A", "B", EdgeKind.Modeled)]);
        var g2 = BuildGraph("Type A", [2], [("A", 100), ("B", 200)], [("B", "A", EdgeKind.Modeled)]);

        var result = GraphMerger.Merge([g1, g2]);

        var edge = Assert.Single(result.Edges);
        Assert.Equal("A", edge.SourceId);
        Assert.Equal("B", edge.TargetId);
    }

    [Fact]
    public void SelfLoop_KeptOnce()
    {
        var g1 = BuildGraph("Type A", [1], [("A", 100)], [("A", "A", EdgeKind.Logical)]);
        var g2 = BuildGraph("Type A", [2], [("A", 100)], [("A", "A", EdgeKind.Logical)]);

        var result = GraphMerger.Merge([g1, g2]);

        Assert.Single(result.Edges);
    }

    [Fact]
    public void SharedNode_RolePreservedFromLaterGraph()
    {
        // A chiller appears in both the supply and the return system; only the
        // return-side extraction knew its role.
        var g1 = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping).AddSystemId(1)
            .AddNode("A", 100, NodeKind.Equipment)
            .Build();
        var g2 = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping).AddSystemId(2)
            .AddNode("A", 100, NodeKind.Equipment, NodeRole.HeatTransfer)
            .Build();

        var result = GraphMerger.Merge([g1, g2], out var warnings);

        var node = Assert.Single(result.Nodes);
        Assert.Equal("A", node.Id);
        Assert.Equal(NodeRole.HeatTransfer, node.Role);
        Assert.Empty(warnings);
    }

    [Fact]
    public void CriticalPath_CarriedFromFirstNonNull()
    {
        var criticalPath = new CriticalPathInfo
        {
            ElementIds = new HashSet<long> { 200 },
            TotalPressureLoss = 3.5,
        };

        var g1 = BuildGraph("Type A", [1], [("A", 100)], []);
        var g2 = BuildGraph("Type A", [2], [("B", 200)], []) with { CriticalPath = criticalPath };

        var result = GraphMerger.Merge([g1, g2]);

        Assert.Same(criticalPath, result.CriticalPath);
    }

    private static SystemGraph BuildGraph(
        string typeName,
        long[] systemIds,
        (string Id, long ElemId)[] nodes,
        (string Src, string Tgt, EdgeKind Kind)[] edges,
        Discipline discipline = Discipline.Piping)
    {
        var builder = new SystemGraphBuilder().SetSystemType(typeName, discipline);
        foreach (var id in systemIds) builder.AddSystemId(id);
        foreach (var (nodeId, elemId) in nodes) builder.AddNode(nodeId, elemId, NodeKind.Equipment);
        foreach (var (src, tgt, kind) in edges) builder.AddEdge(src, tgt, kind);
        return builder.Build();
    }
}
