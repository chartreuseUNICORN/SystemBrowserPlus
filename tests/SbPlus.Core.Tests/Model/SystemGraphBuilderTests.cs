using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Model;

public class SystemGraphBuilderTests
{
    [Fact]
    public void BuildLinearGraph()
    {
        var builder = new SystemGraphBuilder()
            .SetSystem(1, "Test System", Discipline.Piping)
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
            .SetSystem(2, "Cyclic System", Discipline.Piping)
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
            .SetSystem(3, "Inline Component System", Discipline.Piping)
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
            .SetSystem(4, "Empty System", Discipline.Piping)
            .Build();

        Assert.Equal(4, graph.SystemId);
        Assert.Equal("Empty System", graph.SystemName);
        Assert.Equal(Discipline.Piping, graph.Discipline);
        Assert.Empty(graph.Nodes);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void RejectDuplicateNodeId()
    {
        var builder = new SystemGraphBuilder()
            .SetSystem(5, "Duplicate Node System", Discipline.Piping)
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
            .SetSystem(6, "Invalid T System", Discipline.Piping)
            .AddNode("A", 100, NodeKind.Equipment)
            .AddNode("B", 200, NodeKind.Terminal);

        var edgeIndex = builder.AddEdge("A", "B", EdgeKind.Modeled);
        builder.AddInlineComponent(edgeIndex, "V-1", 101, NodeKind.InlineComponent, "V-1", t);

        Assert.Throws<ArgumentOutOfRangeException>(() => builder.Build());
    }

    [Fact]
    public void RejectDanglingEdge()
    {
        var builder = new SystemGraphBuilder()
            .SetSystem(7, "Dangling Edge System", Discipline.Piping)
            .AddNode("A", 100, NodeKind.Equipment);

        builder.AddEdge("A", "does-not-exist", EdgeKind.Modeled);

        Assert.Throws<ArgumentException>(() => builder.Build());
    }
}
