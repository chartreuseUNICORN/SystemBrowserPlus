using SbPlus.Core.Model;
using SbPlus.Core.Serialization;
using Xunit;

namespace SbPlus.Core.Tests.Serialization;

public class SerializationRoundTripTests
{
    private static void AssertRoundTrips(SystemGraph graph)
    {
        var json = SystemGraphSerializer.Serialize(graph);
        var roundTripped = SystemGraphSerializer.Deserialize(json);
        var roundTrippedJson = SystemGraphSerializer.Serialize(roundTripped);

        Assert.Equal(json, roundTrippedJson);
    }

    [Fact]
    public void SimpleGraphRoundTrip()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Hot Water Supply", Discipline.Piping).AddSystemId(12345)
            .AddNode("elem_67890", 67890, NodeKind.Equipment, "P-1", "Mechanical Equipment")
            .AddNode("elem_67891", 67891, NodeKind.Junction, "J-1", "Pipe Fittings");

        builder.AddEdge("elem_67890", "elem_67891", EdgeKind.Modeled);

        var graph = builder.Build();

        AssertRoundTrips(graph);
    }

    [Fact]
    public void GraphWithInlineComponentsRoundTrip()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Hot Water Supply", Discipline.Piping).AddSystemId(12345)
            .AddNode("elem_67890", 67890, NodeKind.Equipment, "P-1", "Mechanical Equipment")
            .AddNode("elem_67891", 67891, NodeKind.Terminal, "T-1", "Sprinklers");

        var edgeIndex = builder.AddEdge("elem_67890", "elem_67891", EdgeKind.Modeled);
        builder.AddInlineComponent(edgeIndex, "elem_67895", 67895, NodeKind.InlineComponent, "V-1", 0.35);

        var graph = builder.Build();

        AssertRoundTrips(graph);

        var json = SystemGraphSerializer.Serialize(graph);
        var roundTripped = SystemGraphSerializer.Deserialize(json);

        var edge = Assert.Single(roundTripped.Edges);
        var inline = Assert.Single(edge.InlineComponents);
        Assert.Equal("elem_67895", inline.Id);
        Assert.Equal(67895, inline.ElementId);
        Assert.Equal(NodeKind.InlineComponent, inline.Kind);
        Assert.Equal("V-1", inline.Name);
        Assert.Equal(0.35, inline.T);
    }

    [Fact]
    public void GraphWithMetadataRoundTrip()
    {
        var metadata = new Dictionary<string, object?>
        {
            ["size"] = "2 in",
            ["flow"] = 12.5,
            ["insulated"] = true,
            ["notes"] = null,
        };

        var graph = new SystemGraphBuilder()
            .SetSystemType("Hot Water Supply", Discipline.Piping).AddSystemId(12345)
            .AddNode("elem_67890", 67890, NodeKind.Equipment, "P-1", "Mechanical Equipment", metadata)
            .Build();

        AssertRoundTrips(graph);

        var json = SystemGraphSerializer.Serialize(graph);
        var roundTripped = SystemGraphSerializer.Deserialize(json);

        var node = Assert.Single(roundTripped.Nodes);
        Assert.Equal("2 in", node.Metadata["size"]);
        Assert.Equal(12.5, node.Metadata["flow"]);
        Assert.Equal(true, node.Metadata["insulated"]);
        Assert.Null(node.Metadata["notes"]);
    }

    [Fact]
    public void EmptyGraphRoundTrip()
    {
        var graph = new SystemGraphBuilder()
            .SetSystemType("Empty System", Discipline.Duct).AddSystemId(1)
            .Build();

        AssertRoundTrips(graph);

        var json = SystemGraphSerializer.Serialize(graph);
        var roundTripped = SystemGraphSerializer.Deserialize(json);

        Assert.Empty(roundTripped.Nodes);
        Assert.Empty(roundTripped.Edges);
    }

    [Fact]
    public void CyclicGraphRoundTrip()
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

        AssertRoundTrips(graph);

        var json = SystemGraphSerializer.Serialize(graph);
        var roundTripped = SystemGraphSerializer.Deserialize(json);

        Assert.Equal(3, roundTripped.Nodes.Count);
        Assert.Equal(3, roundTripped.Edges.Count);
        Assert.Equal("C", roundTripped.Edges[2].SourceId);
        Assert.Equal("A", roundTripped.Edges[2].TargetId);
    }

    [Fact]
    public void RoleAndClassificationsRoundTrip()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Chilled Water", Discipline.Piping).AddSystemId(555)
            .AddClassification("SupplyHydronic")
            .AddClassification("ReturnHydronic")
            .AddNode("elem_1", 1, NodeKind.Equipment, "CH-1", "Mechanical Equipment")
            .SetNodeRole("elem_1", NodeRole.Pump);

        var graph = builder.Build();

        AssertRoundTrips(graph);

        var json = SystemGraphSerializer.Serialize(graph);
        Assert.Contains("\"role\": \"Pump\"", json);

        var roundTripped = SystemGraphSerializer.Deserialize(json);

        Assert.Equal(NodeRole.Pump, Assert.Single(roundTripped.Nodes).Role);
        Assert.Equal(["SupplyHydronic", "ReturnHydronic"], roundTripped.Classifications);
    }

    [Fact]
    public void LegacyJsonWithoutRoleOrClassifications_DeserializesToDefaults()
    {
        const string json = """
            {
              "systemTypeName": "Hot Water Supply",
              "discipline": "Piping",
              "systemIds": [ 12345 ],
              "nodes": [
                { "id": "elem_1", "elementId": 1, "kind": "Equipment", "name": "P-1" }
              ],
              "edges": []
            }
            """;

        var graph = SystemGraphSerializer.Deserialize(json);

        Assert.Equal(NodeRole.None, Assert.Single(graph.Nodes).Role);
        Assert.Empty(graph.Classifications);
    }

    [Fact]
    public void VerifyJsonFormat()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Hot Water Supply", Discipline.Piping).AddSystemId(12345)
            .AddNode("elem_67890", 67890, NodeKind.Equipment, "P-1", "Mechanical Equipment")
            .AddNode("elem_67891", 67891, NodeKind.Terminal, "T-1", "Sprinklers");

        var edgeIndex = builder.AddEdge("elem_67890", "elem_67891", EdgeKind.Modeled);
        builder.AddInlineComponent(edgeIndex, "elem_67895", 67895, NodeKind.InlineComponent, "V-1", 0.35);

        var graph = builder.Build();
        var json = SystemGraphSerializer.Serialize(graph);

        Assert.Contains("\"systemTypeName\": \"Hot Water Supply\"", json);
        Assert.Contains("\"discipline\": \"Piping\"", json);
        Assert.Contains("\"systemIds\"", json);
        Assert.Contains("\"nodes\"", json);
        Assert.Contains("\"edges\"", json);
        Assert.Contains("\"id\": \"elem_67890\"", json);
        Assert.Contains("\"elementId\": 67890", json);
        Assert.Contains("\"kind\": \"Equipment\"", json);
        Assert.Contains("\"sourceId\": \"elem_67890\"", json);
        Assert.Contains("\"targetId\": \"elem_67891\"", json);
        Assert.Contains("\"inlineComponents\"", json);
        Assert.Contains("\"t\": 0.35", json);
    }
}
