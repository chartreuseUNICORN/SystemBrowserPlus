using SbPlus.Core.Editing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using SbPlus.Core.Tests.Layout.Constructive;
using SbPlus.Core.Tests.Riser;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

public class ShownFittingsTests
{
    private static readonly DisciplineSettings Compact = new() { CompactLayout = true };

    private static SysNode Fitting(string family, string? part = null, string category = "Pipe Fittings", string id = "X")
    {
        var metadata = new Dictionary<string, object?> { [SymbolResolver.FamilyKey] = family };
        if (part is not null) metadata[SymbolResolver.PartTypeKey] = part;
        return new SysNode { Id = id, ElementId = 50, Kind = NodeKind.InlineComponent, Category = category, Name = "Standard", Metadata = metadata };
    }

    /// <summary>Equipment A, pipe p, the fitting X, pipe q, equipment B.</summary>
    private static SystemGraph Line(SysNode fitting, Discipline discipline = Discipline.Piping)
    {
        var b = new SystemGraphBuilder().SetSystemType("Test", discipline).SetRootNodeId("A");
        b.AddNode("A", 1, NodeKind.Equipment, "A").AddNode("p", 2, NodeKind.Segment, "p").AddNode("X", 50, NodeKind.InlineComponent, "X")
            .AddNode("q", 3, NodeKind.Segment, "q").AddNode("B", 4, NodeKind.Equipment, "B");
        foreach (var (from, to) in new[] { ("A", "p"), ("p", "X"), ("X", "q"), ("q", "B") }) b.AddEdge(from, to, EdgeKind.Modeled);
        var graph = b.Build();
        return graph with { Nodes = [.. graph.Nodes.Select(n => n.Id == "X" ? fitting : n)] };
    }

    private static bool IsDrawn(SysNode fitting, DisciplineSettings? settings = null, SymbolCatalog? catalog = null, Discipline discipline = Discipline.Piping) =>
        LayoutSelector.Fold(Line(fitting, discipline), settings ?? Compact, catalog).Nodes.Any(n => n.Id == "X");

    [Theory]
    [InlineData("P-Trap - PVC", "Elbow", true)]
    [InlineData("Cleanout - PVC", "Cap", true)]
    [InlineData("Union - Threaded", "Union", true)]
    [InlineData("Coupling - Generic", "Union", false)]
    [InlineData("Bend - PVC", "Elbow", false)]
    [InlineData("Reducer - PVC", "Transition", false)]
    [InlineData("Flange - Weld Neck", "PipeFlange", false)]
    [InlineData("Something nobody knows", null, false)]
    public void ByDefault_TrapsCleanoutsAndUnionsStay(string family, string? part, bool isDrawn) =>
        Assert.Equal(isDrawn, IsDrawn(Fitting(family, part)));

    [Fact]
    public void DuctUnions_AreDuct_UnlessTheyAreListed()
    {
        var union = Fitting("Rectangular Union", "Union", "Duct Fittings");

        Assert.False(IsDrawn(union, discipline: Discipline.Duct));
        Assert.True(IsDrawn(union, Compact with { ShownFittings = ["Union"] }, discipline: Discipline.Duct));
    }

    [Theory]
    [InlineData("Transition", true)]
    [InlineData(" transition ", true)]
    [InlineData("reducer", true)]
    [InlineData("Elbow", false)]
    [InlineData("", false)]
    public void TheList_NamesAPartType_OrAPartOfTheName(string entry, bool isDrawn) =>
        Assert.Equal(isDrawn, IsDrawn(Fitting("Concentric Reducer", "Transition"), Compact with { ShownFittings = [entry] }));

    [Fact]
    public void AnEmptyList_FoldsThemAll() => Assert.False(IsDrawn(Fitting("P-Trap"), Compact with { ShownFittings = [] }));

    [Fact]
    public void AFittingTheUserGaveASymbol_Stays()
    {
        var elbow = Fitting("Bend - PVC", "Elbow");
        DisciplineSettings Rule(string? symbol) => Compact with { ComponentRules = [new ComponentRule { Match = "Bend", Symbol = symbol }] };

        Assert.True(IsDrawn(elbow, Rule("Elbow")));
        Assert.False(IsDrawn(elbow, Rule(null)));
        Assert.False(IsDrawn(elbow, Rule("Plain")));
        Assert.False(IsDrawn(elbow, Rule("No such symbol")));
    }

    [Fact]
    public void AFamilyLink_IsASymbolToo()
    {
        var folder = Directory.CreateTempSubdirectory("sbplus");
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, FamilyLinks.FileName),
                """{ "families": [ { "family": "Bend - PVC", "symbol": "Elbow" } ] }""");
            var catalog = SymbolCatalog.Load(folder.FullName);

            Assert.True(IsDrawn(Fitting("Bend - PVC", "Elbow"), catalog: catalog));
            Assert.False(IsDrawn(Fitting("Bend - Steel", "Elbow"), catalog: catalog));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void AListedFittingWithoutASymbol_IsABox() =>
        Assert.Equal(nameof(SymbolKind.Plain), SymbolResolver.Resolve(Fitting("Widget"), Compact with { ShownFittings = ["widget"] }).Symbol);

    /// <summary>A click on the line beside a trap must find the pipe on that side and no more.</summary>
    [Fact]
    public void ALine_EndsAtAShownFitting_InEditToo()
    {
        var extracted = Line(Fitting("P-Trap"));
        var source = LayoutSelector.Prepare(extracted, Compact);
        var displayed = LayoutSelector.Fold(source, Compact);

        Assert.Equal(["A", "p", "X"], Assert.Single(DropResolver.OnEdge(source, displayed, "A", "X", 0.5)).Run.NodeIds);
        Assert.Equal(["X", "q", "B"], Assert.Single(DropResolver.OnEdge(source, displayed, "X", "B", 0.5)).Run.NodeIds);
    }

    [Fact]
    public void AChangedList_AlsoTakesTheMarkAway()
    {
        var marked = ShownFittings.Mark(Line(Fitting("P-Trap")), Compact);
        Assert.Same(marked, ShownFittings.Mark(marked, Compact));

        var none = ShownFittings.Mark(marked, Compact with { ShownFittings = [] });

        Assert.DoesNotContain(none.Nodes, ShownFittings.IsShown);
        Assert.Equal(4, none.Edges.Count);
    }

    [Fact]
    public void TheList_IsSaved_AndOldSettingsGetTheDefault()
    {
        UserSettings With(DisciplineSettings ds) => new() { Disciplines = new() { [Discipline.Piping] = ds } };
        List<string>? Saved(DisciplineSettings ds) =>
            SettingsSerializer.Deserialize(SettingsSerializer.Serialize(With(ds))).GetDiscipline(Discipline.Piping).ShownFittings;

        Assert.Equal(["Elbow", "FCO"], Saved(new() { ShownFittings = ["Elbow", "FCO"] })!);
        Assert.Empty(Saved(new() { ShownFittings = [] })!);
        Assert.Null(Saved(new()));
        Assert.Null(SettingsSerializer.Deserialize("""{ "disciplines": { "Piping": { "compactLayout": true } } }""")
            .GetDiscipline(Discipline.Piping).ShownFittings);
    }

    /// <summary>The system with a trap, a cleanout or a union in every line the seed picks.</summary>
    private static SystemGraph WithFittings(SystemGraph graph, int seed)
    {
        var random = new Random(seed);
        var nodes = graph.Nodes.ToList();
        var edges = new List<SysEdge>();
        foreach (var edge in graph.Edges)
        {
            if (random.Next(3) > 0)
            {
                edges.Add(edge);
                continue;
            }

            var id = $"X{nodes.Count}";
            var beside = nodes.First(n => n.Id == edge.SourceId);
            var fitting = Fitting(new[] { "P-Trap", "Cleanout", "Union" }[random.Next(3)], id: id);
            nodes.Add(fitting with
            {
                ElementId = 900_000 + nodes.Count,
                Metadata = beside.Metadata.Where(m => m.Key.StartsWith("Level", StringComparison.Ordinal))
                    .Concat(fitting.Metadata).ToDictionary(m => m.Key, m => m.Value),
            });
            edges.Add(edge with { TargetId = id, TargetEnd = null });
            edges.Add(edge with { SourceId = id, SourceEnd = null });
        }

        return graph with { Nodes = nodes, Edges = edges };
    }

    [Fact]
    public void APlumbingRiser_DrawsThemWithoutOverlaps()
    {
        for (var seed = 0; seed < 150; seed++)
        {
            var system = LayoutSelector.Fold(WithFittings(PlumbingDrawingTests.Any(seed, false), seed), new DisciplineSettings());
            if (LayoutSelector.Resolve(system, new DisciplineSettings()) != LayoutDirection.PlumbingRiser) continue;
            Assert.Contains(system.Nodes, ShownFittings.IsShown);
            PlumbingDrawingTests.AssertDrawn(PlumbingArchetypes.Draw(system));
        }
    }

    [Theory, MemberData(nameof(RiserLayoutTests.Systems), MemberType = typeof(RiserLayoutTests))]
    public void AHydronicRiser_DrawsThemWithoutOverlaps(string name)
    {
        for (var seed = 0; seed < 60; seed++)
        {
            var system = ShownFittings.Mark(WithFittings(RiserLayoutTests.Get(name).Build(), seed), new DisciplineSettings());
            var graph = Plant.Draw(system);
            Assert.Contains(graph.Nodes, n => n.Id.StartsWith('X'));
            Assert.True(RiserLayoutTests.FirstCollision(graph) is null, $"seed {seed}: {RiserLayoutTests.FirstCollision(graph)}");
            Assert.True(RiserLayoutTests.FirstOverlap(graph) is null, $"seed {seed}: {RiserLayoutTests.FirstOverlap(graph)}");
        }
    }

    [Fact]
    public void ADuctDrawing_DrawsThemWithoutOverlaps()
    {
        var settings = Compact with { ShownFittings = ["Trap", "Cleanout", "Union"] };
        for (var seed = 0; seed < 30; seed++)
        {
            var system = LayoutSelector.Fold(WithFittings(DuctFixtures.SupplyAir(), seed), settings);
            Assert.Contains(system.Nodes, ShownFittings.IsShown);
            PlumbingDrawingTests.AssertDrawn(DuctFixtures.Draw(system, settings));
        }
    }
}
