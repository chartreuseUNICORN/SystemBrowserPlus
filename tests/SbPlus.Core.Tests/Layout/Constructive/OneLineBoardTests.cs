using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Electrical;
using SbPlus.Core.Layout;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using SbPlus.Core.Tests.Riser;
using Xunit;

namespace SbPlus.Core.Tests.Layout.Constructive;

/// <summary>Boards drawn with their main, bus and breakers, and the lines that leave from each breaker.</summary>
public class OneLineBoardTests
{
    private const long Utility = 1, Main = 2, Panel = 3, StepDown = 4, Lighting = 5, Transfer = 6, Emergency = 7, Generator = 8, Pump = 9;

    private static CircuitRecord Circuit(long id, string number, string rating, params long[] elements) => new()
    {
        Id = id,
        ElementIds = elements,
        Metadata = new() { [OneLineView.CircuitIdKey] = id, ["CircuitNumber"] = number, ["Rating"] = rating, ["Poles"] = "3", ["ConnectionType"] = "Breaker" },
    };

    private static CircuitRecord Unused(long id, string number, string rating, CircuitKind kind) =>
        Circuit(id, number, rating) with { Kind = kind, Label = kind == CircuitKind.Spare ? $"Spare, {rating}" : null };

    private static readonly Dictionary<long, List<CircuitRecord>> Circuits = new()
    {
        [Utility] = [Circuit(100, "1", "1600 A", Main)],
        [Main] =
        [
            Circuit(201, "1", "225 A", Panel), Circuit(202, "2", "125 A", StepDown), Circuit(203, "3", "60 A", Pump),
            Unused(204, "4", "100 A", CircuitKind.Spare), Circuit(205, "5", "400 A", Transfer), Unused(206, "6", "", CircuitKind.Space),
        ],
        [Panel] = [Circuit(301, "1", "20 A", 30, 31), Unused(302, "2", "20 A", CircuitKind.Spare)],
        [StepDown] = [Circuit(401, "1", "225 A", Lighting)],
        [Lighting] = [Circuit(501, "1", "20 A", 32)],
        [Transfer] = [Circuit(601, "1", "400 A", Emergency)],
        [Emergency] = [Circuit(701, "1", "20 A", 33)],
        [Generator] = [Circuit(801, "1", "400 A", Transfer)],
    };

    private static ElectricalElement Describe(long id)
    {
        if (id >= 30) return new ElectricalElement(NodeKind.Terminal, $"Receptacle {id}", "Electrical Fixtures");
        if (id == Pump) return new ElectricalElement(NodeKind.Equipment, "Pump", "Mechanical Equipment");
        var (family, part, mains, rating) = id switch
        {
            Utility or StepDown => ("Dry Type", "Transformer", null, null),
            Transfer => ("Automatic Transfer Switch", "EquipmentSwitch", null, null),
            Generator => ("Diesel Generator", null, null, null),
            Panel => ("Panelboard", "PanelBoard", "MLO", "100 A"),
            _ => ("Switchboard", "SwitchBoard", "MCB", "1200 A"),
        };
        return new ElectricalElement(NodeKind.Equipment, $"E{id}", "Electrical Equipment", new()
        {
            [SymbolResolver.FamilyKey] = family, [SymbolResolver.PartTypeKey] = part, ["MainsType"] = mains, ["MainBreakerRating"] = rating,
        });
    }

    private static SystemGraph Building(params long[] roots) => GraphMerger.Merge(roots.Select(root =>
    {
        var builder = new SystemGraphBuilder().SetSystemType("PowerCircuit", Discipline.Electrical);
        ElectricalGraphAssembler.Assemble(builder, root, Circuits, Describe);
        return builder.Build();
    }).ToList());

    private static Graph Draw(OneLineSettings? view = null, params long[] roots)
    {
        var settings = new DisciplineSettings { OneLine = view ?? new OneLineSettings() };
        return PlumbingArchetypes.Draw(OneLineView.Apply(Building(roots.Length == 0 ? [Utility] : roots), settings), settings);
    }

    private static SymbolPlacement Symbol(Graph graph, long id) => SymbolPlacement.Of(graph.FindNode($"elem_{id}"))!;

    private static Point[] Route(Graph graph, string from, string to)
    {
        var curve = (Curve)graph.Edges.Single(e => e.Source == from && e.Target == to).GeometryEdge.Curve;
        return [curve.Start, .. curve.Segments.Select(s => s.End)];
    }

    [Theory]
    [InlineData(LoadDepth.StopAtPanels)]
    [InlineData(LoadDepth.EveryCircuit)]
    public void EveryCircuit_LeavesFromItsOwnBreaker_StraightDown(LoadDepth depth)
    {
        var graph = Draw(new OneLineSettings { Depth = depth });

        var board = graph.FindNode($"elem_{Main}").GeometryNode;
        var ports = Symbol(graph, Main).Glyph!.Ports.Where(p => p.Side == Side.Bottom).ToDictionary(p => p.Name!, p => p.X);
        Assert.Equal(["201", "202", "203", "204", "205", "206"], ports.OrderBy(p => p.Value).Select(p => p.Key));
        foreach (var edge in graph.Edges.Where(e => e.Source == $"elem_{Main}"))
        {
            var route = Route(graph, edge.Source, edge.Target);
            var circuit = Switchboard.KeyOf((SysEdge)edge.UserData);
            Assert.Equal(board.Center.X + ports[circuit], route[0].X, 1e-6);
            Assert.All(route, p => Assert.Equal(route[0].X, p.X, 1e-6));
        }
    }

    [Fact]
    public void ABoardWithManyCircuits_StillTiesEachLineToItsBreaker()
    {
        var circuits = new Dictionary<long, List<CircuitRecord>>
        {
            [Main] = Enumerable.Range(1, 42).Reverse().Select(n => Circuit(1000 + n, $"{n}", "20 A", 100 + n)).ToList(),
        };
        var builder = new SystemGraphBuilder().SetSystemType("PowerCircuit", Discipline.Electrical);
        ElectricalGraphAssembler.Assemble(builder, Main, circuits, Describe);
        var graph = PlumbingArchetypes.Draw(builder.Build());

        Assert.Equal(42, graph.Edges.Select(e => Math.Round(e.GeometryEdge.Curve.Start.X, 3)).Distinct().Count());
        Assert.All(graph.Edges, e => Assert.Equal(e.GeometryEdge.Curve.Start.X, e.GeometryEdge.Curve.End.X, 1e-6));
    }

    [Fact]
    public void LoadsOfOneCircuit_ShareItsBreaker()
    {
        var graph = Draw(new OneLineSettings { Depth = LoadDepth.EveryCircuit });

        Assert.Equal(Route(graph, "elem_3", "elem_30")[0], Route(graph, "elem_3", "elem_31")[0]);
        Assert.Single(Symbol(graph, Panel).Glyph!.Ports, p => p.Name == "301");
    }

    [Fact]
    public void RatingsAreShown_AndASpaceHasNone()
    {
        var graph = Draw();

        Assert.Equal(["1200 A", "225 A", "125 A", "60 A", "100 A", "400 A"], Symbol(graph, Main).Texts);
        Assert.Equal(["MLO"], Symbol(graph, Panel).Texts);

        Assert.Contains("225 A/3P", Symbol(Draw(new OneLineSettings { BreakerLabel = "{Rating}/{Poles}P" }), Main).Texts);
        Assert.Equal(["1200 A"], Symbol(Draw(new OneLineSettings { BreakerLabel = "{Rating} {Nothing}" }), Main).Texts);
    }

    [Fact]
    public void Spares_HangRightBelowTheirBreaker_NamedWithoutTheRating()
    {
        var graph = Draw();

        var board = graph.FindNode($"elem_{Main}").GeometryNode.BoundingBox;
        var spare = graph.FindNode("circuit_204");
        Assert.Equal("Spare", spare.LabelText);
        Assert.InRange(board.Bottom - spare.GeometryNode.BoundingBox.Top, 5, 20);
        Assert.Null(((SysEdge)graph.Edges.Single(e => e.Target == "circuit_204").UserData).Metadata.GetValueOrDefault("FlowReversed"));
        // Nothing else of this panel is on the drawing, so its spare is not either.
        Assert.Null(graph.FindNode("circuit_302"));
    }

    [Fact]
    public void ASecondSource_GoesToTheOtherSideOfTheTransferSwitch_AroundTheBoard()
    {
        var graph = Draw(null, Utility, Generator);

        var normal = Route(graph, "elem_2", "elem_6");
        var emergency = Route(graph, "elem_8", "elem_6");
        Assert.Equal(graph.FindNode("elem_6").GeometryNode.Center.X, normal[^1].X, 1e-6);
        Assert.Equal(16, emergency[^1].X - normal[^1].X, 1e-6);

        var inside = graph.FindNode("elem_2").GeometryNode.BoundingBox;
        inside.Pad(-1);
        Assert.All(emergency.Zip(emergency.Skip(1), (a, b) => new Rectangle(a, b)), leg => Assert.False(leg.Intersects(inside)));
    }

    [Theory]
    [InlineData(Utility, "Transformer")]
    [InlineData(StepDown, "Transformer")]
    [InlineData(Transfer, "TransferSwitch")]
    [InlineData(Main, "Switchboard")]
    [InlineData(Lighting, "Switchboard")]
    public void EquipmentWithCircuits_IsDrawnAsWhatItIs(long id, string symbol) =>
        Assert.Equal(symbol, Symbol(Draw(), id).Symbol);

    [Fact]
    public void AMergedDrawing_ShowsBothSourcesAsWhatTheyAre() =>
        Assert.Equal("Generator", Symbol(Draw(null, Utility, Generator), Generator).Symbol);

    [Fact]
    public void Connections_KeepsPlainBoxes()
    {
        var graph = Draw(new OneLineSettings { Detail = OneLineDetail.Connections });

        Assert.Null(Symbol(graph, Main).Glyph);
        Assert.Equal("Spare, 100 A", graph.FindNode("circuit_204").LabelText);
    }

    [Theory]
    [InlineData(BoardOutline.Solid)]
    [InlineData(BoardOutline.Dashed)]
    [InlineData(BoardOutline.BusOnly)]
    public void Outline_ChangesNothingButTheBox(BoardOutline outline)
    {
        var solid = Symbol(Draw(), Main).Glyph!;
        var glyph = Symbol(Draw(new OneLineSettings { Outline = outline }), Main).Glyph!;

        Assert.Equal((solid.Width, solid.Height), (glyph.Width, glyph.Height));
        Assert.Equal(outline == BoardOutline.Solid, glyph.Paths.Any(p => p.Fill == GlyphFill.Body));
    }

    [Fact]
    public void SymbolFiles_ReplaceTheBreakerOrTheWholeBoard()
    {
        var folder = Directory.CreateTempSubdirectory("sbplus-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "Acme.json"),
                """{ "width": 30, "height": 12, "paths": [ { "data": "M -15 0 L 15 6" } ], "ports": [ { "side": "Left" }, { "side": "Right" } ] }""");
            var settings = new DisciplineSettings { OneLine = new OneLineSettings { Breaker = "Acme" } };
            var system = OneLineView.Apply(Building(Utility), settings);
            var catalog = SymbolCatalog.Load(folder);

            var glyph = Attached(system, settings, catalog).Glyph!;
            // Supply on the left in the file, on top in the board.
            Assert.Equal(6, glyph.Paths.Count(p => p.Data == "M 0 -15 L -6 15"));

            File.Move(Path.Combine(folder, "Acme.json"), Path.Combine(folder, "Switchboard.json"));
            Assert.Equal(30, Attached(system, settings, SymbolCatalog.Load(folder)).Glyph!.Width);
        }
        finally
        {
            Directory.Delete(folder, true);
        }

        static SymbolPlacement Attached(SystemGraph system, DisciplineSettings settings, SymbolCatalog catalog)
        {
            var graph = MsaglGraphAdapter.ToDrawingGraph(system, settings);
            SymbolComposer.Attach(graph, system, settings, catalog);
            SchematicLayoutEngine.Layout(graph, Plant.Measure);
            return Symbol(graph, Main);
        }
    }

    [Fact]
    public void ALonePanel_ShowsItsMain()
    {
        var graph = Draw(null, Lighting);

        Assert.Empty(graph.Edges);
        Assert.Equal(["1200 A"], Symbol(graph, Lighting).Texts);
    }

    [Fact]
    public void ATallLabel_StaysBetweenTheBusAndTheBottomOfTheBoard()
    {
        var glyph = Symbol(Draw(new OneLineSettings { BreakerLabel = @"{Rating}\n{Poles}P\n{Rating}\n{Poles}P\n{Rating}" }), Main).Glyph!;

        // Labels are midway between the bus and the bottom, so room below is room above.
        var labels = glyph.Texts.Where(l => l.Format.Contains('\n')).ToList();
        Assert.Equal(5, labels.Count);
        Assert.All(labels, l => Assert.True(l.Y + Plant.Measure(l.Format, l.Size).Item2 / 2 < glyph.Height / 2 - 2));
    }

    [Theory]
    [InlineData("Switchboard")]
    [InlineData("Transformer")]
    public void Lines_ShowOnTheFillOfTheirSymbol_InBothThemes(string symbol)
    {
        var (fill, outline) = SymbolPalette.For(symbol)!.Value;
        foreach (var palette in new[] { DrawingPalette.Light, DrawingPalette.Dark })
        {
            var contrast = DrawingPalette.Contrast(
                palette.MapLine(MsaglGraphAdapter.ToMsaglColor(outline)), palette.MapFill(MsaglGraphAdapter.ToMsaglColor(fill)));
            Assert.True(contrast >= DrawingPalette.MinLineContrast, $"{contrast:0.00}");
        }
    }

    [Fact]
    public void ADataPanel_HasNoBreakers()
    {
        var circuits = new Dictionary<long, List<CircuitRecord>> { [50] = [new CircuitRecord { Id = 1, ElementIds = [51, 52] }] };
        var builder = new SystemGraphBuilder().SetSystemType("Data", Discipline.Electrical);
        ElectricalGraphAssembler.Assemble(builder, 50, circuits, Describe);

        Assert.Null(SymbolPlacement.Of(PlumbingArchetypes.Draw(builder.Build()).FindNode("elem_50"))!.Glyph);
    }
}
