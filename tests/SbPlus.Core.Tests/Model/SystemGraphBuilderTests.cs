using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Model;

public class SystemGraphBuilderTests
{
    [Fact]
    public void BuildLinearGraph()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Test System", Discipline.Piping).AddSystemId(1)
            .AddNode("A", 100, NodeKind.Equipment)
            .AddNode("B", 200, NodeKind.Junction)
            .AddNode("C", 300, NodeKind.Terminal);

        builder.AddEdge("A", "B", EdgeKind.Modeled);
        builder.AddEdge("B", "C", EdgeKind.Modeled);

        var graph = builder.Build();

        Assert.Equal(3, graph.Nodes.Count);
        Assert.Equal(2, graph.Edges.Count);
        Assert.Equal("A", graph.Edges[0].SourceId);
        Assert.Equal("B", graph.Edges[0].TargetId);
        Assert.Equal("B", graph.Edges[1].SourceId);
        Assert.Equal("C", graph.Edges[1].TargetId);
    }

    [Fact]
    public void BuildCyclicGraph()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Cyclic System", Discipline.Piping).AddSystemId(2)
            .AddNode("A", 100, NodeKind.Equipment)
            .AddNode("B", 200, NodeKind.Junction)
            .AddNode("C", 300, NodeKind.Junction);

        builder.AddEdge("A", "B", EdgeKind.Modeled);
        builder.AddEdge("B", "C", EdgeKind.Modeled);
        builder.AddEdge("C", "A", EdgeKind.Modeled);

        var graph = builder.Build();

        Assert.Equal(3, graph.Nodes.Count);
        Assert.Equal(3, graph.Edges.Count);
        Assert.Equal("C", graph.Edges[2].SourceId);
        Assert.Equal("A", graph.Edges[2].TargetId);
    }

    [Fact]
    public void BuildGraphWithInlineComponents()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Inline Component System", Discipline.Piping).AddSystemId(3)
            .AddNode("A", 100, NodeKind.Equipment)
            .AddNode("B", 200, NodeKind.Terminal);

        var edgeIndex = builder.AddEdge("A", "B", EdgeKind.Modeled);
        builder
            .AddInlineComponent(edgeIndex, "V-1", 101, NodeKind.InlineComponent, "V-1", 0.3)
            .AddInlineComponent(edgeIndex, "V-2", 102, NodeKind.InlineComponent, "V-2", 0.7);

        var graph = builder.Build();

        var edge = Assert.Single(graph.Edges);
        Assert.Equal(2, edge.InlineComponents.Count);
        Assert.Equal(0.3, edge.InlineComponents[0].T);
        Assert.Equal(0.7, edge.InlineComponents[1].T);
    }

    [Fact]
    public void BuildEmptyGraph()
    {
        var graph = new SystemGraphBuilder()
            .SetSystemType("Empty System", Discipline.Piping).AddSystemId(4)
            .Build();

        Assert.Contains(4L, graph.SystemIds);
        Assert.Equal("Empty System", graph.SystemTypeName);
        Assert.Equal(Discipline.Piping, graph.Discipline);
        Assert.Empty(graph.Nodes);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void RejectDuplicateNodeId()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Duplicate Node System", Discipline.Piping).AddSystemId(5)
            .AddNode("A", 100, NodeKind.Equipment)
            .AddNode("A", 101, NodeKind.Terminal);

        Assert.Throws<ArgumentException>(() => builder.Build());
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    public void RejectInvalidT(double t)
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Invalid T System", Discipline.Piping).AddSystemId(6)
            .AddNode("A", 100, NodeKind.Equipment)
            .AddNode("B", 200, NodeKind.Terminal);

        var edgeIndex = builder.AddEdge("A", "B", EdgeKind.Modeled);
        builder.AddInlineComponent(edgeIndex, "V-1", 101, NodeKind.InlineComponent, "V-1", t);

        Assert.Throws<ArgumentOutOfRangeException>(() => builder.Build());
    }

    [Fact]
    public void AddClassification_DedupesAndIgnoresEmpty()
    {
        var graph = new SystemGraphBuilder()
            .SetSystemType("Chilled Water", Discipline.Piping).AddSystemId(8)
            .AddClassification("SupplyHydronic")
            .AddClassification("ReturnHydronic")
            .AddClassification("SupplyHydronic")
            .AddClassification("")
            .Build();

        Assert.Equal(["SupplyHydronic", "ReturnHydronic"], graph.Classifications);
    }

    [Fact]
    public void SetNodeRole_AppearsOnBuiltNode()
    {
        var graph = new SystemGraphBuilder()
            .SetSystemType("Chilled Water", Discipline.Piping).AddSystemId(9)
            .AddNode("A", 100, NodeKind.Equipment)
            .SetNodeRole("A", NodeRole.HeatTransfer)
            .AddNode("B", 200, NodeKind.Equipment, NodeRole.Pump)
            .Build();

        Assert.Equal(NodeRole.HeatTransfer, graph.Nodes[0].Role);
        Assert.Equal(NodeRole.Pump, graph.Nodes[1].Role);
    }

    [Fact]
    public void SetNodeRole_UnknownId_ThrowsAtBuild()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Chilled Water", Discipline.Piping).AddSystemId(10)
            .AddNode("A", 100, NodeKind.Equipment)
            .SetNodeRole("does-not-exist", NodeRole.Pump);

        Assert.Throws<InvalidOperationException>(() => builder.Build());
    }

    [Fact]
    public void NodeRole_DefaultsToNone()
    {
        var graph = new SystemGraphBuilder()
            .SetSystemType("Chilled Water", Discipline.Piping).AddSystemId(11)
            .AddNode("A", 100, NodeKind.Equipment)
            .Build();

        Assert.Equal(NodeRole.None, Assert.Single(graph.Nodes).Role);
        Assert.Empty(graph.Classifications);
    }

    [Fact]
    public void RejectDanglingEdge()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Dangling Edge System", Discipline.Piping).AddSystemId(7)
            .AddNode("A", 100, NodeKind.Equipment);

        builder.AddEdge("A", "does-not-exist", EdgeKind.Modeled);

        Assert.Throws<ArgumentException>(() => builder.Build());
    }
}
