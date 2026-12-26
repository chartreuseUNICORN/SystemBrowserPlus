using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

/// <summary>
/// Re-orienting edges away from the root is a display concern, but it must not detach an
/// endpoint from the node it describes.
/// </summary>
public class OrientEdgesFromRootTests
{
    private static EdgeEndpoint End(int id) => new() { ConnectorId = id };

    [Fact]
    public void FlippedEdge_KeepsEachEndpointOnItsOwnNode()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping).AddSystemId(1)
            .AddNode("R", 1, NodeKind.Equipment)
            .AddNode("A", 2, NodeKind.Equipment);
        builder.SetRootNodeId("R");
        // Stored pointing AT the root, so orientation has to flip it.
        builder.AddEdge("A", "R", EdgeKind.Modeled, null, null, End(11), End(22));

        var edge = Assert.Single(MsaglGraphAdapter.OrientEdgesFromRoot(builder.Build()));

        Assert.Equal("R", edge.SourceId);
        Assert.Equal("A", edge.TargetId);
        Assert.Equal(22, edge.SourceEnd!.ConnectorId);
        Assert.Equal(11, edge.TargetEnd!.ConnectorId);
    }

    [Fact]
    public void EdgeAlreadyPointingAwayFromRoot_IsLeftAlone()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping).AddSystemId(1)
            .AddNode("R", 1, NodeKind.Equipment)
            .AddNode("A", 2, NodeKind.Equipment);
        builder.SetRootNodeId("R");
        builder.AddEdge("R", "A", EdgeKind.Modeled, null, null, End(11), End(22));

        var edge = Assert.Single(MsaglGraphAdapter.OrientEdgesFromRoot(builder.Build()));

        Assert.Equal("R", edge.SourceId);
        Assert.Equal(11, edge.SourceEnd!.ConnectorId);
        Assert.Equal(22, edge.TargetEnd!.ConnectorId);
    }

    [Fact]
    public void EveryOrientedEdge_HasItsSourceEndOnItsSourceNode()
    {
        // Connector ids are chosen so an endpoint identifies the node it sits on: c<n> lives on
        // the node with ElementId n.
        var builder = new SystemGraphBuilder()
            .SetSystemType("Type A", Discipline.Piping).AddSystemId(1)
            .AddNode("R", 1, NodeKind.Equipment)
            .AddNode("A", 2, NodeKind.Junction)
            .AddNode("B", 3, NodeKind.Equipment)
            .AddNode("C", 4, NodeKind.Equipment);
        builder.SetRootNodeId("R");
        builder.AddEdge("A", "R", EdgeKind.Modeled, null, null, End(2), End(1));
        builder.AddEdge("A", "B", EdgeKind.Modeled, null, null, End(2), End(3));
        builder.AddEdge("C", "A", EdgeKind.Modeled, null, null, End(4), End(2));
        var graph = builder.Build();

        var elementIdByNode = graph.Nodes.ToDictionary(n => n.Id, n => (int)n.ElementId);

        foreach (var edge in MsaglGraphAdapter.OrientEdgesFromRoot(graph))
        {
            Assert.Equal(elementIdByNode[edge.SourceId], edge.SourceEnd!.ConnectorId);
            Assert.Equal(elementIdByNode[edge.TargetId], edge.TargetEnd!.ConnectorId);
        }
    }
}
