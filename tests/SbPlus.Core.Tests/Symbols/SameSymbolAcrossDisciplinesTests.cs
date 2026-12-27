using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using Xunit;

namespace SbPlus.Core.Tests.Symbols;

public class SameSymbolAcrossDisciplinesTests
{
    private static SymbolPlacement Draw(
        Discipline discipline, NodeRole role, string family, string name, CategorySymbolConfig? config = null)
    {
        var unit = new SysNode
        {
            Id = "u", ElementId = 1, Kind = NodeKind.Equipment, Name = name, Category = "Mechanical Equipment", Role = role,
            Metadata = new Dictionary<string, object?> { [SymbolResolver.FamilyKey] = family, ["Mark"] = "3-19" },
        };
        var graph = new SystemGraph
        {
            SystemTypeName = "T", Discipline = discipline, RootNodeId = "u",
            Nodes = [unit, new SysNode { Id = "x", ElementId = 2, Kind = NodeKind.Segment }],
            Edges = [new SysEdge { SourceId = "u", TargetId = "x", Kind = EdgeKind.Modeled }],
        };
        var settings = new DisciplineSettings();
        if (config is not null) settings = settings with { CategoryOverrides = new() { ["Mechanical Equipment"] = config } };

        var drawing = MsaglGraphAdapter.ToDrawingGraph(graph, settings);
        SymbolComposer.Attach(drawing, graph, settings);
        return SymbolPlacement.Of(drawing.FindNode("u"))!;
    }

    [Fact]
    public void AirHandler_LooksTheSame_OnAirPipingAndPower()
    {
        // The settings that made it a plain box on air: Box is the shape equipment has anyway.
        var box = new CategorySymbolConfig { Shape = SymbolShape.Box, LabelFormat = "{Mark}" };
        var air = Draw(Discipline.Duct, NodeRole.None, "_MDSK_BuiltUpAHU", "_MDSK_BuiltUpAHU", box);
        var piping = Draw(Discipline.Piping, NodeRole.Load, "_MDSK_BuiltUpAHU", "_MDSK_BuiltUpAHU");
        var power = Draw(Discipline.Electrical, NodeRole.None, "_MDSK_BuiltUpAHU", "_MDSK_BuiltUpAHU");

        foreach (var other in new[] { air, power })
        {
            Assert.Equal(nameof(SymbolKind.AirHandler), other.Symbol);
            Assert.Equal(piping.Symbol, other.Symbol);
            Assert.Equal(piping.Fill, other.Fill);
            Assert.Equal(piping.Stroke, other.Stroke);
        }
    }

    [Fact]
    public void Chiller_KeepsItsColors_WithoutARole()
    {
        var piping = Draw(Discipline.Piping, NodeRole.HeatTransfer, "_AirCooledScrollChiller_2017", "80 Tons");
        var power = Draw(Discipline.Electrical, NodeRole.None, "_AirCooledScrollChiller_2017", "80 Tons");

        Assert.Equal(nameof(SymbolKind.Chiller), power.Symbol);
        Assert.Equal(piping.Fill, power.Fill);
        Assert.Equal(piping.Stroke, power.Stroke);
    }

    [Fact]
    public void CategoryColor_WinsOverTheSymbolsOwn()
    {
        var unit = Draw(Discipline.Duct, NodeRole.None, "AHU", "AHU", new CategorySymbolConfig { FillColor = new SymbolColor(1, 2, 3) });

        Assert.Equal((1, 2, 3), (unit.Fill.R, unit.Fill.G, unit.Fill.B));
    }

    [Theory]
    [InlineData("Lighting Fixtures")]
    [InlineData("Electrical Fixtures")]
    [InlineData("Fire Alarm Devices")]
    public void ElectricalTerminal_IsNotAnAirDiffuser(string category)
    {
        var node = new SysNode { Id = "n", ElementId = 1, Kind = NodeKind.Terminal, Category = category };

        Assert.Equal(SymbolKind.Plain, SymbolResolver.BuiltIn(node));
    }
}
