using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

public class MsaglGraphAdapterTests
{
    [Fact]
    public void EmptyGraph_ProducesEmptyMsaglGraph()
    {
        var graph = BuildGraph("Empty", []);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        Assert.Equal("Empty", result.Label.Text);
        Assert.Empty(result.Nodes);
        Assert.Empty(result.Edges);
    }

    [Fact]
    public void EquipmentNode_MapsToBox()
    {
        var graph = BuildGraph("Test", [("A", 1, NodeKind.Equipment, "AHU")]);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        var node = Assert.Single(result.Nodes);
        Assert.Equal(Shape.Box, node.Attr.Shape);
        Assert.Equal("AHU", node.LabelText);
    }

    [Fact]
    public void JunctionNode_MapsToCircle()
    {
        var graph = BuildGraph("Test", [("J", 2, NodeKind.Junction, "Tee")]);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        Assert.Equal(Shape.Circle, Assert.Single(result.Nodes).Attr.Shape);
    }

    [Fact]
    public void TerminalNode_MapsToDiamond()
    {
        var graph = BuildGraph("Test", [("T", 3, NodeKind.Terminal, "Diffuser")]);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        Assert.Equal(Shape.Diamond, Assert.Single(result.Nodes).Attr.Shape);
    }

    [Fact]
    public void InterfaceNode_MapsToDoubleCircle()
    {
        var graph = BuildGraph("Test", [("I", 4, NodeKind.Interface, "Cross-system")]);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        Assert.Equal(Shape.DoubleCircle, Assert.Single(result.Nodes).Attr.Shape);
    }

    [Fact]
    public void ModeledEdge_IsSolid()
    {
        var graph = BuildGraphWithEdge(EdgeKind.Modeled);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        var edge = Assert.Single(result.Edges);
        Assert.DoesNotContain(Style.Dashed, edge.Attr.Styles);
    }

    [Fact]
    public void LogicalEdge_IsDashed()
    {
        var graph = BuildGraphWithEdge(EdgeKind.Logical);

        var result = MsaglGraphAdapter.ToDrawingGraph(graph);

        var edge = Assert.Single(result.Edges);
        Assert.Contains(Style.Dashed, edge.Attr.Styles);
    }

    [Fact]
    public void LongLabel_IsTruncated()
    {
        var truncated = MsaglGraphAdapter.TruncateLabel("A Very Long Equipment Name Here");
        Assert.Equal(20, truncated.Length);
        Assert.EndsWith("…", truncated);
    }

    [Fact]
    public void ShortLabel_IsUnchanged()
    {
        var result = MsaglGraphAdapter.TruncateLabel("Short");
        Assert.Equal("Short", result);
    }

    [Fact]
    public void ExactLengthLabel_IsUnchanged()
    {
        var label = new string('X', 20);
        var result = MsaglGraphAdapter.TruncateLabel(label);
        Assert.Equal(label, result);
    }

    private static SystemGraph BuildGraph(
        string name,
        (string Id, long ElemId, NodeKind Kind, string Name)[] nodes)
    {
        var builder = new SystemGraphBuilder().SetSystem(1, name, Discipline.Piping);
        foreach (var (id, elemId, kind, nodeName) in nodes)
            builder.AddNode(id, elemId, kind, nodeName);
        return builder.Build();
    }

    private static SystemGraph BuildGraphWithEdge(EdgeKind edgeKind)
    {
        var builder = new SystemGraphBuilder()
            .SetSystem(1, "EdgeTest", Discipline.Piping)
            .AddNode("A", 100, NodeKind.Equipment, "Source")
            .AddNode("B", 200, NodeKind.Junction, "Target");
        builder.AddEdge("A", "B", edgeKind);
        return builder.Build();
    }
}
