using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using SbPlus.Core.Tests.Layout.Constructive;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

public class LayoutSelectorTests
{
    private static SystemGraph Graph(Discipline discipline, params string[] classifications)
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Test", discipline)
            .AddSystemId(1)
            .AddNode("A", 1, NodeKind.Equipment, "Chiller");
        foreach (var c in classifications)
            builder.AddClassification(c);
        return builder.Build();
    }

    [Theory]
    [InlineData("SupplyHydronic")]
    [InlineData("ReturnHydronic")]
    [InlineData("OtherPipe")]
    public void HydronicPipingWithAutoOn_ResolvesToProcessLoop(string classification)
    {
        var result = LayoutSelector.Resolve(
            Graph(Discipline.Piping, classification), new DisciplineSettings());

        Assert.Equal(LayoutDirection.ProcessLoop, result);
    }

    [Fact]
    public void ClassificationMatchIsCaseInsensitive()
    {
        var result = LayoutSelector.Resolve(
            Graph(Discipline.Piping, "supplyHYDRONIC"), new DisciplineSettings());

        Assert.Equal(LayoutDirection.ProcessLoop, result);
    }

    [Fact]
    public void AutoProcessLayoutOff_UsesSettingsLayout()
    {
        var settings = new DisciplineSettings
        {
            AutoProcessLayout = false,
            Layout = LayoutDirection.SugiyamaTopToBottom,
        };

        var result = LayoutSelector.Resolve(Graph(Discipline.Piping, "SupplyHydronic"), settings);

        Assert.Equal(LayoutDirection.SugiyamaTopToBottom, result);
    }

    [Fact]
    public void NonPipingDisciplineWithHydronicStrings_UsesSettingsLayout()
    {
        var settings = new DisciplineSettings { Layout = LayoutDirection.SugiyamaLeftToRight, StraightDucts = false };

        var result = LayoutSelector.Resolve(Graph(Discipline.Duct, "SupplyHydronic"), settings);

        Assert.Equal(LayoutDirection.SugiyamaLeftToRight, result);
    }

    [Fact]
    public void EmptyClassifications_UsesSettingsLayout()
    {
        var settings = new DisciplineSettings { Layout = LayoutDirection.SugiyamaTopToBottom };

        var result = LayoutSelector.Resolve(Graph(Discipline.Piping), settings);

        Assert.Equal(LayoutDirection.SugiyamaTopToBottom, result);
    }

    [Fact]
    public void NonHydronicPipingClassification_UsesSettingsLayout()
    {
        var settings = new DisciplineSettings { Layout = LayoutDirection.SugiyamaLeftToRight };

        var result = LayoutSelector.Resolve(
            Graph(Discipline.Piping, "DomesticColdWater"), settings);

        Assert.Equal(LayoutDirection.SugiyamaLeftToRight, result);
    }

    // ------------------------------------------------------------ plumbing riser

    [Theory]
    [InlineData("DomesticColdWater")]
    [InlineData("DomesticHotWater")]
    [InlineData("sanitary")]
    [InlineData("Vent")]
    [InlineData("FireProtectWet")]
    [InlineData("FireProtectOther")]
    public void PlumbingWithLevels_ResolvesToThePlumbingRiser(string classification)
    {
        var graph = PlumbingArchetypes.OneRiserThreeLevels() with { Classifications = [classification] };

        Assert.Equal(LayoutDirection.PlumbingRiser, LayoutSelector.Resolve(graph, new DisciplineSettings()));
        // That switch is for hydronic systems.
        Assert.Equal(LayoutDirection.PlumbingRiser,
            LayoutSelector.Resolve(graph, new DisciplineSettings { AutoProcessLayout = false }));
    }

    [Fact]
    public void PlumbingRiser_NeedsItsSettingAndSymbols()
    {
        var graph = PlumbingArchetypes.OneRiserThreeLevels();
        var chosen = new DisciplineSettings { Layout = LayoutDirection.SugiyamaTopToBottom };

        Assert.Equal(chosen.Layout, LayoutSelector.Resolve(graph, chosen with { RiserLayout = false }));
        Assert.Equal(chosen.Layout, LayoutSelector.Resolve(graph, chosen with { UseComponentSymbols = false }));
    }

    [Fact]
    public void PlumbingRiser_NeedsTwoLevelsAndHalfTheNodesOnThem()
    {
        var graph = PlumbingArchetypes.OneRiserThreeLevels();
        SystemGraph Levelled(int count) => graph with
        {
            Nodes = [.. graph.Nodes.Select((n, i) => i < count ? n : n with { Metadata = new Dictionary<string, object?>() })],
        };
        LayoutDirection Resolve(SystemGraph g) => LayoutSelector.Resolve(g, new DisciplineSettings());

        Assert.Equal(19, graph.Nodes.Count);
        Assert.Equal(LayoutDirection.PlumbingRiser, Resolve(Levelled(10)));
        Assert.Equal(LayoutDirection.SugiyamaLeftToRight, Resolve(Levelled(9)));
        Assert.Equal(LayoutDirection.SugiyamaLeftToRight, Resolve(PlumbingArchetypes.OneLevelOnly()));
    }

    [Theory]
    [InlineData(Discipline.Piping, "SupplyHydronic")]
    [InlineData(Discipline.Duct, "Vent")]
    [InlineData(Discipline.Piping, "OtherPipe")]
    public void OtherSystemsWithLevels_NeverGetThePlumbingRiser(Discipline discipline, string classification)
    {
        var graph = PlumbingArchetypes.OneRiserThreeLevels() with
        {
            Discipline = discipline,
            Classifications = discipline == Discipline.Piping ? [classification, "Sanitary"] : [classification],
        };
        // Also when a settings file names it.
        var settings = new DisciplineSettings { Layout = LayoutDirection.PlumbingRiser };

        Assert.NotEqual(LayoutDirection.PlumbingRiser, LayoutSelector.Resolve(graph, settings));
        Assert.Equal(LayoutDirection.SugiyamaLeftToRight,
            LayoutSelector.Resolve(graph, settings with { AutoProcessLayout = false, StraightDucts = false }));
    }

    // ------------------------------------------------------------ electrical one-line

    private static SystemGraph Feeder(Discipline discipline = Discipline.Electrical)
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("PowerCircuit", discipline)
            .AddNode("P", 1, NodeKind.Panel, "Panel")
            .AddNode("L", 2, NodeKind.Terminal, "Load");
        builder.AddEdge("P", "L", EdgeKind.Modeled);
        return builder.Build();
    }

    [Fact]
    public void ElectricalWithCircuits_ResolvesToTheOneLine()
    {
        Assert.Equal(LayoutDirection.ElectricalOneLine, LayoutSelector.Resolve(Feeder(), new DisciplineSettings()));
        Assert.Equal(LayoutDirection.ElectricalOneLine,
            LayoutSelector.Resolve(Feeder(), new DisciplineSettings { Layout = LayoutDirection.SugiyamaTopToBottom }));
    }

    [Theory]
    [InlineData(LayoutDirection.SugiyamaTopToBottom, LayoutDirection.SugiyamaTopToBottom)]
    // A settings file may name it, but it cannot be chosen.
    [InlineData(LayoutDirection.ElectricalOneLine, LayoutDirection.SugiyamaLeftToRight)]
    public void OneLine_NeedsItsSettingAndSymbolsAndAnEdge(LayoutDirection chosen, LayoutDirection expected)
    {
        var settings = new DisciplineSettings { Layout = chosen };

        Assert.Equal(expected, LayoutSelector.Resolve(Feeder(), settings with { OneLine = new() { ArrangeByCircuit = false } }));
        Assert.Equal(expected, LayoutSelector.Resolve(Feeder(), settings with { UseComponentSymbols = false }));
        Assert.Equal(expected, LayoutSelector.Resolve(Feeder() with { Edges = [], Nodes = Feeder().Nodes.Where(n => n.Kind != NodeKind.Panel).ToList() }, settings));
    }

    [Theory]
    [InlineData(Discipline.Piping, true, LayoutDirection.SugiyamaLeftToRight)]
    [InlineData(Discipline.Duct, true, LayoutDirection.DuctTree)]
    [InlineData(Discipline.Duct, false, LayoutDirection.SugiyamaLeftToRight)]
    public void OtherDisciplines_NeverGetTheOneLine(Discipline discipline, bool straightDucts, LayoutDirection expected)
    {
        Assert.Equal(expected,
            LayoutSelector.Resolve(Feeder(discipline), new DisciplineSettings { StraightDucts = straightDucts, Layout = LayoutDirection.ElectricalOneLine }));
    }
}
