using SbPlus.Core.Electrical;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using Xunit;

namespace SbPlus.Core.Tests.Model;

/// <summary>A live refresh must redraw when symbols or one-line load groups change.</summary>
public class LiveRefreshCombinationTests
{
    static SystemGraph Pipe(string family, string cls = "DomesticColdWater") => new()
    {
        SystemTypeName = "S", Discipline = Discipline.Piping, SystemIds = [1], RootNodeId = "elem_1",
        Classifications = [cls],
        Nodes = [
            new SysNode { Id = "elem_1", ElementId = 1, Kind = NodeKind.Equipment, Name = "HX", Category = "Mechanical Equipment", Role = NodeRole.HeatTransfer },
            new SysNode { Id = "elem_2", ElementId = 2, Kind = NodeKind.Apparatus, Name = "Standard", Category = "Pipe Accessories",
                Metadata = new Dictionary<string, object?> { [SymbolResolver.FamilyKey] = family } }],
        Edges = [new SysEdge { SourceId = "elem_1", TargetId = "elem_2", Kind = EdgeKind.Modeled }],
    };

    [Fact]
    public void FamilySwap_SameTypeName()
    {
        var a = Pipe("Gate Valve"); var b = Pipe("Check Valve");
        var ds = new DisciplineSettings();
        var sa = SymbolResolver.Resolve(a.Nodes[1], ds).Symbol; var sb = SymbolResolver.Resolve(b.Nodes[1], ds).Symbol;
        Assert.NotEqual(sa, sb);
        Assert.False(SystemGraphComparer.DrawsTheSame(a, b));
    }

    static SystemGraph Elec(long l1Circuit)
    {
        var builder = new SystemGraphBuilder();
        builder.SetSystemType("Power", Discipline.Electrical);
        CircuitRecord C(long id, params long[] els) => new() { Id = id, ElementIds = els, Metadata = new() { [OneLineView.CircuitIdKey] = id } };
        var a = l1Circuit == 100 ? C(100, 11, 13) : C(100, 13);
        var b = l1Circuit == 100 ? C(200, 12) : C(200, 12, 11);
        ElectricalGraphAssembler.Assemble(builder, 1, new Dictionary<long, List<CircuitRecord>> { [1] = [a, b] },
            id => id == 1 ? new ElectricalElement(NodeKind.Panel, "P1", "Electrical Equipment")
                : new ElectricalElement(NodeKind.Terminal, "x", id == 13 ? "Electrical Fixtures" : "Lighting Fixtures"));
        return builder.Build();
    }

    [Fact]
    public void LoadMovedBetweenCircuits_GroupLoads()
    {
        var s = new OneLineSettings { Depth = LoadDepth.GroupLoads };
        string N(SystemGraph g) => string.Join(" | ", OneLineView.Apply(g, s).Nodes.Select(n => n.Name));
        var a = Elec(100); var b = Elec(200);
        Assert.NotEqual(N(a), N(b));
        Assert.False(SystemGraphComparer.DrawsTheSame(a, b));
    }

    [Fact]
    public void RenamedOrMovedLevel_Differs()
    {
        static SystemGraph On(string name, double elevation) => Pipe("Gate Valve") with
        {
            Levels = [new LevelInfo { ElementId = 5, Name = name, Elevation = elevation }],
        };

        Assert.True(SystemGraphComparer.DrawsTheSame(On("Level 1", 0), On("Level 1", 0)));
        Assert.False(SystemGraphComparer.DrawsTheSame(On("Level 1", 0), On("Ground", 0)));
        Assert.False(SystemGraphComparer.DrawsTheSame(On("Level 1", 0), On("Level 1", 1)));
    }

    [Fact]
    public void NodeOnAnotherLevel_Differs()
    {
        static SystemGraph At(string level, double elevation)
        {
            var graph = Pipe("Gate Valve");
            var metadata = new Dictionary<string, object?>((IDictionary<string, object?>)graph.Nodes[1].Metadata)
            {
                [PipeData.Level] = level, [PipeData.LevelElevation] = elevation,
            };
            return graph with { Nodes = [graph.Nodes[0], graph.Nodes[1] with { Metadata = metadata }] };
        }

        Assert.True(SystemGraphComparer.DrawsTheSame(At("Level 1", 0), At("Level 1", 0)));
        Assert.False(SystemGraphComparer.DrawsTheSame(At("Level 1", 0), At("Level 2", 12)));
    }

    [Fact]
    public void RenumberedCircuit_Differs()
    {
        static SystemGraph Numbered(string number)
        {
            var graph = Elec(100);
            return graph with
            {
                Edges = graph.Edges.Select(e => e with
                {
                    Metadata = new Dictionary<string, object?>((IDictionary<string, object?>)e.Metadata) { ["CircuitNumber"] = number },
                }).ToList(),
            };
        }

        Assert.True(SystemGraphComparer.DrawsTheSame(Numbered("1"), Numbered("1")));
        Assert.False(SystemGraphComparer.DrawsTheSame(Numbered("1"), Numbered("3")));
    }

    [Fact]
    public void OtherClassification_Differs() =>
        Assert.False(SystemGraphComparer.DrawsTheSame(Pipe("Gate Valve", "Sanitary"), Pipe("Gate Valve", "OtherPipe")));

    [Fact]
    public void ReversedFeeder_Differs_ButAPipeStoredTheOtherWayDoesNot()
    {
        static SystemGraph Flip(SystemGraph g) => g with { Edges = g.Edges.Select(e => e.Reversed()).ToList() };

        Assert.False(SystemGraphComparer.DrawsTheSame(Elec(100), Flip(Elec(100))));
        Assert.True(SystemGraphComparer.DrawsTheSame(Pipe("Gate Valve"), Flip(Pipe("Gate Valve"))));
    }
}
