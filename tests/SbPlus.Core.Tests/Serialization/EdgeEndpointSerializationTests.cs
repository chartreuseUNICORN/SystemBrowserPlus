using SbPlus.Core.Model;
using SbPlus.Core.Serialization;
using Xunit;

namespace SbPlus.Core.Tests.Serialization;

public class EdgeEndpointSerializationTests
{
    private static SystemGraphBuilder TwoNodes() =>
        new SystemGraphBuilder()
            .SetSystemType("Chilled Water Supply", Discipline.Piping).AddSystemId(1)
            .AddNode("A", 100, NodeKind.Equipment, "CH-1", "Mechanical Equipment")
            .AddNode("B", 200, NodeKind.Equipment, "P-1", "Mechanical Equipment");

    private static SystemGraph RoundTrip(SystemGraph graph)
    {
        var json = SystemGraphSerializer.Serialize(graph);
        var back = SystemGraphSerializer.Deserialize(json);
        Assert.Equal(json, SystemGraphSerializer.Serialize(back));
        return back;
    }

    [Fact]
    public void EdgeWithBothEnds_RoundTripsEveryField()
    {
        var builder = TwoNodes();
        builder.AddEdge("A", "B", EdgeKind.Modeled, null, null,
            new EdgeEndpoint
            {
                ConnectorId = 3,
                Direction = FlowDirection.Out,
                WorldOrigin = new Vector3(1.5, -2.25, 3),
                WorldNormal = new Vector3(0, 0, 1),
                LocalOrigin = new Vector3(0.5, 0, 0),
                LocalNormal = new Vector3(-1, 0, 0),
            },
            new EdgeEndpoint { ConnectorId = 1, Direction = FlowDirection.In },
            4321, "SupplyHydronic");

        var edge = Assert.Single(RoundTrip(builder.Build()).Edges);

        Assert.Equal(3, edge.SourceEnd!.ConnectorId);
        Assert.Equal(FlowDirection.Out, edge.SourceEnd.Direction);
        Assert.Equal(new Vector3(1.5, -2.25, 3), edge.SourceEnd.WorldOrigin);
        Assert.Equal(new Vector3(0, 0, 1), edge.SourceEnd.WorldNormal);
        Assert.Equal(new Vector3(0.5, 0, 0), edge.SourceEnd.LocalOrigin);
        Assert.Equal(new Vector3(-1, 0, 0), edge.SourceEnd.LocalNormal);

        Assert.Equal(1, edge.TargetEnd!.ConnectorId);
        Assert.Equal(FlowDirection.In, edge.TargetEnd.Direction);
        Assert.Null(edge.TargetEnd.WorldOrigin);
        Assert.Null(edge.TargetEnd.LocalNormal);

        Assert.Equal(4321, edge.SystemId);
        Assert.Equal("SupplyHydronic", edge.SystemClassification);
    }

    [Fact]
    public void EdgeWithOneEnd_RoundTripsAndKeepsTheOtherNull()
    {
        var builder = TwoNodes();
        builder.AddEdge("A", "B", EdgeKind.Modeled, null, null,
            null, new EdgeEndpoint { ConnectorId = 2, Direction = FlowDirection.Bidirectional });

        var edge = Assert.Single(RoundTrip(builder.Build()).Edges);

        Assert.Null(edge.SourceEnd);
        Assert.Equal(2, edge.TargetEnd!.ConnectorId);
        Assert.Equal(FlowDirection.Bidirectional, edge.TargetEnd.Direction);
    }

    [Fact]
    public void EdgeWithNoEnds_RoundTripsAsNulls()
    {
        var builder = TwoNodes();
        builder.AddEdge("A", "B", EdgeKind.Logical);

        var edge = Assert.Single(RoundTrip(builder.Build()).Edges);

        Assert.Null(edge.SourceEnd);
        Assert.Null(edge.TargetEnd);
        Assert.Null(edge.SystemId);
        Assert.Null(edge.SystemClassification);
    }

    [Fact]
    public void EdgeWithSystemTagsOnly_RoundTrips()
    {
        var builder = TwoNodes();
        builder.AddEdge("A", "B", EdgeKind.Modeled, null, null, null, null, 7, "ReturnHydronic");

        var edge = Assert.Single(RoundTrip(builder.Build()).Edges);

        Assert.Equal(7, edge.SystemId);
        Assert.Equal("ReturnHydronic", edge.SystemClassification);
    }

    [Fact]
    public void FlowDirection_IsWrittenAsAString_AndVector3AsXyz()
    {
        var builder = TwoNodes();
        builder.AddEdge("A", "B", EdgeKind.Modeled, null, null,
            new EdgeEndpoint
            {
                ConnectorId = 3,
                Direction = FlowDirection.In,
                WorldNormal = new Vector3(0, 1, 0),
            },
            null);

        var json = SystemGraphSerializer.Serialize(builder.Build());

        Assert.Contains("\"direction\": \"In\"", json);
        Assert.Contains("\"worldNormal\"", json);
        Assert.Contains("\"x\": 0", json);
        Assert.Contains("\"y\": 1", json);
    }
}
