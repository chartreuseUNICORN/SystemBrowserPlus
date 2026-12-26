using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Model;

public class EdgeEndpointTests
{
    private static EdgeEndpoint End(int id, FlowDirection direction = FlowDirection.Unknown) =>
        new()
        {
            ConnectorId = id,
            Direction = direction,
            WorldOrigin = new Vector3(id, 0, 0),
            WorldNormal = new Vector3(1, 0, 0),
        };

    [Fact]
    public void Reversed_SwapsIdsAndTheirEndpointsTogether()
    {
        var edge = new SysEdge
        {
            SourceId = "A",
            TargetId = "B",
            Kind = EdgeKind.Modeled,
            SourceEnd = End(1, FlowDirection.Out),
            TargetEnd = End(2, FlowDirection.In),
        };

        var reversed = edge.Reversed();

        Assert.Equal("B", reversed.SourceId);
        Assert.Equal("A", reversed.TargetId);
        Assert.Equal(2, reversed.SourceEnd!.ConnectorId);
        Assert.Equal(FlowDirection.In, reversed.SourceEnd.Direction);
        Assert.Equal(1, reversed.TargetEnd!.ConnectorId);
        Assert.Equal(FlowDirection.Out, reversed.TargetEnd.Direction);
    }

    [Fact]
    public void Reversed_Twice_IsTheOriginalEdge()
    {
        var edge = new SysEdge
        {
            SourceId = "A",
            TargetId = "B",
            Kind = EdgeKind.Modeled,
            SourceEnd = End(1),
            TargetEnd = null,
            SystemId = 42,
            SystemClassification = "SupplyHydronic",
        };

        var twice = edge.Reversed().Reversed();

        // Records compare Metadata by reference, and Reversed() copies it.
        Assert.Equal(edge, twice with { Metadata = edge.Metadata });
        Assert.Equal(edge.Metadata, twice.Metadata);
    }

    [Theory]
    [InlineData(FlowSense.Forward, FlowSense.Reverse)]
    [InlineData(FlowSense.Reverse, FlowSense.Forward)]
    [InlineData(FlowSense.Unknown, FlowSense.Unknown)]
    public void Reversed_InvertsFlowSoItKeepsItsPhysicalDirection(FlowSense stored, FlowSense expected)
    {
        var edge = EdgeFlow.With(
            new SysEdge { SourceId = "A", TargetId = "B", Kind = EdgeKind.Modeled }, stored);

        Assert.Equal(expected, EdgeFlow.Get(edge.Reversed()));
        Assert.Equal(stored, EdgeFlow.Get(edge));
        Assert.Equal(stored, EdgeFlow.Get(edge.Reversed().Reversed()));
    }

    [Fact]
    public void Reversed_CarriesNullEndsAcross()
    {
        var edge = new SysEdge
        {
            SourceId = "A",
            TargetId = "B",
            Kind = EdgeKind.Modeled,
            SourceEnd = End(7),
        };

        var reversed = edge.Reversed();

        Assert.Null(reversed.SourceEnd);
        Assert.Equal(7, reversed.TargetEnd!.ConnectorId);
    }

    [Fact]
    public void Builder_AddEdge_CarriesEndsAndSystemTagsOntoTheBuiltEdge()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping)
            .AddNode("A", 1, NodeKind.Equipment)
            .AddNode("B", 2, NodeKind.Equipment);

        builder.AddEdge("A", "B", EdgeKind.Modeled, null, null,
            End(3, FlowDirection.Out), End(4, FlowDirection.In), 99, "SupplyHydronic");

        var edge = Assert.Single(builder.Build().Edges);
        Assert.Equal(3, edge.SourceEnd!.ConnectorId);
        Assert.Equal(FlowDirection.Out, edge.SourceEnd.Direction);
        Assert.Equal(4, edge.TargetEnd!.ConnectorId);
        Assert.Equal(99, edge.SystemId);
        Assert.Equal("SupplyHydronic", edge.SystemClassification);
    }

    [Fact]
    public void Builder_AddEdge_WithoutEnds_LeavesThemNull()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping)
            .AddNode("A", 1, NodeKind.Equipment)
            .AddNode("B", 2, NodeKind.Equipment);

        builder.AddEdge("A", "B", EdgeKind.Modeled);

        var edge = Assert.Single(builder.Build().Edges);
        Assert.Null(edge.SourceEnd);
        Assert.Null(edge.TargetEnd);
        Assert.Null(edge.SystemId);
        Assert.Null(edge.SystemClassification);
    }

    [Fact]
    public void Builder_SetEdgeEnds_OverwritesAnAlreadyAddedEdge()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping)
            .AddNode("A", 1, NodeKind.Equipment)
            .AddNode("B", 2, NodeKind.Equipment);

        var index = builder.AddEdge("A", "B", EdgeKind.Modeled, null, null, End(3), End(4));
        builder.SetEdgeEnds(index, End(5), null);

        var edge = Assert.Single(builder.Build().Edges);
        Assert.Equal(5, edge.SourceEnd!.ConnectorId);
        Assert.Null(edge.TargetEnd);
    }
}
