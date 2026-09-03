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
        var g2 = BuildGraph("Type A", [2], [("B2", 200), ("C", 300)], []);

        var result = GraphMerger.Merge([g1, g2]);

        Assert.Equal(3, result.Nodes.Count);
        var elementIds = result.Nodes.Select(n => n.ElementId).OrderBy(x => x).ToList();
        Assert.Equal([100L, 200L, 300L], elementIds);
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
