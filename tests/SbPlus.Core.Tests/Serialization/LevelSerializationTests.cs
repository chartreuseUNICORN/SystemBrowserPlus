using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Serialization;
using Xunit;

namespace SbPlus.Core.Tests.Serialization;

public class LevelSerializationTests
{
    private static SystemGraph BuildGraph()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("CHWS 1", Discipline.Piping).AddSystemId(12345)
            .AddLevel(new LevelInfo { ElementId = 30, Name = "Roof", Elevation = 26.25 })
            .AddLevel(new LevelInfo { ElementId = 10, Name = "Level 1", Elevation = 0.0 })
            .AddNode("elem_1", 1, NodeKind.Equipment, "P-1", "Mechanical Equipment",
                new Dictionary<string, object?>
                {
                    ["Mark"] = "P-1",
                    [PipeData.Level] = "Level 1",
                    [PipeData.LevelElevation] = 0.0,
                    [PipeData.LevelSource] = LevelSources.FamilyLevelParam,
                })
            .AddNode("elem_2", 2, NodeKind.Terminal, "AHU-1", "Mechanical Equipment",
                new Dictionary<string, object?>
                {
                    [PipeData.Level] = "Roof",
                    [PipeData.LevelElevation] = 26.25,
                    [PipeData.LevelSource] = LevelSources.Geometry,
                });

        builder.AddEdge("elem_1", "elem_2", EdgeKind.Modeled);
        return builder.Build();
    }

    [Fact]
    public void LevelsRoundTrip()
    {
        var graph = BuildGraph();

        var restored = SystemGraphSerializer.Deserialize(SystemGraphSerializer.Serialize(graph));

        Assert.Equal(2, restored.Levels.Count);
        Assert.Equal(graph.Levels, restored.Levels);
        // Still ascending after the round trip — order is part of the contract, not incidental.
        Assert.Equal(new[] { "Level 1", "Roof" }, restored.Levels.Select(l => l.Name));
    }

    [Fact]
    public void LevelsSerializeUnderACamelCaseKey()
    {
        var json = SystemGraphSerializer.Serialize(BuildGraph());

        Assert.Contains("\"levels\"", json);
        Assert.Contains("\"elevation\"", json);
        Assert.Contains("\"Roof\"", json);
    }

    [Fact]
    public void NodeLevelMetadataRoundTrips()
    {
        var restored = SystemGraphSerializer.Deserialize(SystemGraphSerializer.Serialize(BuildGraph()));

        var node = restored.Nodes.Single(n => n.Id == "elem_2");
        Assert.Equal("Roof", node.Metadata[PipeData.Level]);
        // JSON narrows every number to double, which is why consumers must convert rather than
        // pattern-match a numeric type.
        Assert.Equal(26.25, Convert.ToDouble(node.Metadata[PipeData.LevelElevation]));
        Assert.Equal(LevelSources.Geometry, node.Metadata[PipeData.LevelSource]);
    }

    [Fact]
    public void GraphWithoutLevelsRoundTripsToAnEmptyList()
    {
        var graph = new SystemGraphBuilder().SetSystemType("CHWS 1", Discipline.Piping).Build();

        var restored = SystemGraphSerializer.Deserialize(SystemGraphSerializer.Serialize(graph));

        Assert.Empty(restored.Levels);
    }

    /// <summary>
    /// Graphs written before levels existed must still load — the reader has to tolerate the
    /// property being absent, not just empty.
    /// </summary>
    [Fact]
    public void JsonWithoutALevelsPropertyDeserializes()
    {
        const string json = """
        {
          "systemTypeName": "CHWS 1",
          "discipline": "Piping",
          "systemIds": [1],
          "nodes": [],
          "edges": []
        }
        """;

        var restored = SystemGraphSerializer.Deserialize(json);

        Assert.Empty(restored.Levels);
    }
}
