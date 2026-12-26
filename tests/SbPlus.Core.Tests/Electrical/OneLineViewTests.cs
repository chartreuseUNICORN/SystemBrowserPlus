using Xunit;
using SbPlus.Core.Electrical;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;

namespace SbPlus.Core.Tests.Electrical;

public class OneLineViewTests
{
    // MSB feeds LP-1, a chiller, two spares and a space. LP-1 feeds three lights on two
    // circuits and one receptacle.
    private static SystemGraph Sample(bool power = true, Discipline discipline = Discipline.Electrical)
    {
        var b = new SystemGraphBuilder().SetSystemType("PowerCircuit", discipline).SetRootNodeId("msb");
        b.AddNode("msb", 1, NodeKind.Panel, "MSB");
        b.AddNode("lp", 2, NodeKind.Panel, "LP-1");
        b.AddNode("ch", 3, NodeKind.Equipment, "CH-1", "Mechanical Equipment");
        Feed("msb", "lp", 100);
        Feed("msb", "ch", 101);
        Load("l1", 10, "Lighting Fixtures", 102);
        Load("l2", 11, "Lighting Fixtures", 102);
        Load("l3", 12, "Lighting Fixtures", 103);
        Load("r1", 13, "Electrical Fixtures", 104);
        Unused("s1", 105, "Spare");
        Unused("s2", 106, "Spare");
        Unused("sp", 107, "Space");
        return b.Build();

        void Feed(string from, string to, long circuit) => b.AddEdge(from, to, EdgeKind.Modeled, null,
            power ? new() { [OneLineView.CircuitIdKey] = circuit } : null);
        void Load(string id, long element, string category, long circuit)
        {
            b.AddNode(id, element, NodeKind.Terminal, id, category);
            Feed("lp", id, circuit);
        }
        void Unused(string id, long element, string kind)
        {
            b.AddNode(id, element, NodeKind.CircuitSummary, kind, null, new() { [OneLineView.CircuitKindKey] = kind });
            b.AddEdge("msb", id, EdgeKind.Modeled);
        }
    }

    private static SystemGraph View(LoadDepth depth, SpareDisplay spares = SpareDisplay.Show) =>
        OneLineView.Apply(Sample(), new OneLineSettings { Depth = depth, Spares = spares });

    [Fact]
    public void Defaults_StopAtPanelsAndShowSpares()
    {
        var graph = OneLineView.Apply(Sample(), new OneLineSettings());

        Assert.Equal(["msb", "lp", "ch", "s1", "s2", "sp"], graph.Nodes.Select(n => n.Id));
        Assert.Equal(5, graph.Edges.Count);
    }

    [Fact]
    public void GroupLoads_CountsCircuitsAndCarriesEveryLoad()
    {
        var graph = View(LoadDepth.GroupLoads);

        var lights = Assert.Single(graph.Nodes, n => n.Name == "Lighting Fixtures, 2 circuits");
        Assert.Contains(graph.Nodes, n => n.Name == "Electrical Fixtures, 1 circuit");
        var edge = Assert.Single(graph.Edges, e => e.TargetId == lights.Id);
        Assert.Equal("lp", edge.SourceId);
        Assert.Equal([10L, 11L, 12L], edge.InlineComponents.Select(c => c.ElementId));
        Assert.All(edge.InlineComponents, c => Assert.InRange(c.T, 0, 1));
    }

    [Fact]
    public void EveryCircuitWithSparesShown_ReturnsTheSameGraph()
    {
        var source = Sample();

        Assert.Same(source, OneLineView.Apply(source, new OneLineSettings { Depth = LoadDepth.EveryCircuit }));
    }

    [Fact]
    public void CountedSpares_BecomeOneNotePerPanel()
    {
        var graph = View(LoadDepth.EveryCircuit, SpareDisplay.Count);

        Assert.Equal("2 spares, 1 space", Assert.Single(graph.Nodes, n => n.Kind == NodeKind.CircuitSummary).Name);
    }

    [Fact]
    public void HiddenSpares_AreRemoved()
    {
        Assert.DoesNotContain(View(LoadDepth.EveryCircuit, SpareDisplay.Hide).Nodes,
            n => n.Kind == NodeKind.CircuitSummary);
    }

    [Fact]
    public void NonPowerCircuits_KeepTheirDevices()
    {
        var graph = OneLineView.Apply(Sample(power: false), new OneLineSettings());

        Assert.Equal(4, graph.Nodes.Count(n => n.Kind == NodeKind.Terminal));
    }

    [Fact]
    public void OtherDisciplines_AreUntouched()
    {
        var source = Sample(discipline: Discipline.Piping);

        Assert.Same(source, OneLineView.Apply(source, new OneLineSettings()));
    }

    [Theory]
    [InlineData(LoadDepth.StopAtPanels, SpareDisplay.Show)]
    [InlineData(LoadDepth.GroupLoads, SpareDisplay.Count)]
    [InlineData(LoadDepth.EveryCircuit, SpareDisplay.Hide)]
    public void EveryView_ConvertsToADrawing(LoadDepth depth, SpareDisplay spares)
    {
        var graph = View(depth, spares);

        Assert.Equal(graph.Nodes.Count, MsaglGraphAdapter.ToDrawingGraph(graph).NodeCount);
    }
}
