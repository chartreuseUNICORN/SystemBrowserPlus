using Xunit;
using SbPlus.Core.Electrical;
using SbPlus.Core.Model;

namespace SbPlus.Core.Tests.Electrical;

public class ElectricalGraphAssemblerTests
{
    private static CircuitRecord Power(long id, params long[] elements) => new()
    {
        Id = id,
        ElementIds = elements,
        Metadata = new() { [OneLineView.CircuitIdKey] = id },
    };

    private static SystemGraph Build(
        long root, Dictionary<long, List<CircuitRecord>> circuits, params long[] missing)
    {
        var builder = new SystemGraphBuilder().SetSystemType("PowerCircuit", Discipline.Electrical);
        ElectricalGraphAssembler.Assemble(builder, root, circuits,
            id => missing.Contains(id) ? null : new ElectricalElement(NodeKind.Terminal, $"E{id}", "Lighting Fixtures"));
        return builder.Build();
    }

    private static List<(string, string)> Pairs(SystemGraph g) =>
        g.Edges.Select(e => (e.SourceId, e.TargetId)).ToList();

    [Fact]
    public void LoadsOnOneCircuit_EachConnectToThePanel()
    {
        var graph = Build(1, new() { [1] = [Power(100, 10, 11, 12)] });

        Assert.Equal([("elem_1", "elem_10"), ("elem_1", "elem_11"), ("elem_1", "elem_12")], Pairs(graph));
    }

    [Fact]
    public void TransferSwitchFedByTwoBoards_KeepsBothFeedsAndOneNode()
    {
        // 1 = service board, 2 = normal board, 3 = emergency board, 4 = transfer switch, 5 = panel
        var graph = Build(1, new()
        {
            [1] = [Power(100, 2), Power(101, 3)],
            [2] = [Power(102, 4)],
            [3] = [Power(103, 4)],
            [4] = [Power(104, 5)],
        });

        Assert.Single(graph.Nodes, n => n.Id == "elem_4");
        Assert.Equal(["elem_2", "elem_3"],
            graph.Edges.Where(e => e.TargetId == "elem_4").Select(e => e.SourceId).Order());
        Assert.Single(graph.Edges, e => e.SourceId == "elem_4");
    }

    [Fact]
    public void LoadOnTwoCircuitsOfOnePanel_KeepsOneEdgePerCircuit()
    {
        var graph = Build(1, new() { [1] = [Power(100, 10), Power(101, 10)] });

        Assert.Equal([100L, 101L], graph.Edges.Select(e => e.Metadata[OneLineView.CircuitIdKey]));
    }

    [Fact]
    public void PanelsThatFeedEachOther_Terminate()
    {
        var graph = Build(1, new() { [1] = [Power(100, 2)], [2] = [Power(101, 1)] });

        Assert.Equal(2, graph.Nodes.Count);
        Assert.Equal(2, graph.Edges.Count);
    }

    [Fact]
    public void PanelListedOnItsOwnCircuit_GetsNoSelfLoop()
    {
        Assert.Equal([("elem_1", "elem_10")], Pairs(Build(1, new() { [1] = [Power(100, 1, 10)] })));
    }

    [Fact]
    public void MissingElement_IsSkippedOnEveryCircuit()
    {
        var graph = Build(1, new() { [1] = [Power(100, 10, 11), Power(101, 10)] }, missing: 10);

        Assert.Equal([("elem_1", "elem_11")], Pairs(graph));
    }

    [Fact]
    public void SparesAndSpaces_BecomeLabelledNodes()
    {
        var graph = Build(1, new()
        {
            [1] =
            [
                new CircuitRecord { Id = 100, Kind = CircuitKind.Spare, Label = "Spare, 20 A" },
                new CircuitRecord { Id = 101, Kind = CircuitKind.Space },
            ],
        });

        var unused = graph.Nodes.Where(n => n.Kind == NodeKind.CircuitSummary).ToList();
        Assert.Equal(["Spare, 20 A", "Space"], unused.Select(n => n.Name));
        Assert.Equal(["Spare", "Space"], unused.Select(n => n.Metadata[OneLineView.CircuitKindKey]));
        Assert.Equal(2, graph.Edges.Count);
    }
}
