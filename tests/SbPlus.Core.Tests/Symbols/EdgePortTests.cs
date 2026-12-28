using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using SbPlus.Core.Tests.Riser;
using Xunit;
using Edge = Microsoft.Msagl.Drawing.Edge;

namespace SbPlus.Core.Tests.Symbols;

/// <summary>Connection points of the user's own symbols, and the family links that tie connectors to them.</summary>
public sealed class EdgePortTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sbplus-ports").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private const string Box = "\"width\": 60, \"height\": 48, \"rotate\": false, \"paths\": [ { \"data\": \"M -30 -24 L 30 -24 L 30 24 L -30 24 Z\" } ]";

    private SymbolCatalog Catalog(string symbol, params FamilyLink[] links)
    {
        File.WriteAllText(Path.Combine(_folder, "Unit.json"), symbol);
        new FamilyLinks(links).Save(_folder);
        var catalog = SymbolCatalog.Load(_folder);
        Assert.Empty(catalog.Problems);
        return catalog;
    }

    private static FamilyLink Link(params (int Id, string Port)[] connectors) =>
        new("Acme", "Unit") { Connectors = connectors.Select(c => new ConnectorLink(c.Id, c.Port)).ToList() };

    /// <summary>One unit with a valve on each connector; the number of a line is its connector id.</summary>
    private static SystemGraph Unit(params string?[] systems) => new()
    {
        SystemTypeName = "S", Discipline = Discipline.Piping, RootNodeId = "u",
        Nodes =
        [
            new SysNode
            {
                Id = "u", ElementId = 1, Kind = NodeKind.Equipment, Category = "Mechanical Equipment", Name = "Type A",
                Metadata = new Dictionary<string, object?> { [SymbolResolver.FamilyKey] = "Acme", [SymbolResolver.FamilyTypeKey] = "Type A" },
            },
            .. systems.Select((_, i) => new SysNode { Id = $"v{i + 1}", ElementId = 10 + i, Kind = NodeKind.Apparatus, Category = "Pipe Accessories", Name = "Gate Valve" }),
        ],
        Edges = systems.Select((s, i) => new SysEdge
        {
            SourceId = "u", TargetId = $"v{i + 1}", Kind = EdgeKind.Modeled, SystemClassification = s,
            SourceEnd = new EdgeEndpoint { ConnectorId = i + 1 },
        }).ToList(),
    };

    private static Graph Draw(SystemGraph system, SymbolCatalog catalog)
    {
        var settings = new DisciplineSettings { AutoProcessLayout = false };
        var graph = MsaglGraphAdapter.ToDrawingGraph(system, settings);
        SymbolComposer.Attach(graph, system, settings, catalog);
        SchematicLayoutEngine.Layout(graph, Plant.Measure);
        return graph;
    }

    /// <summary>Where the line of a connector ends on the unit, from its centre, Y down.</summary>
    private static (double X, double Y) End(Graph graph, string other, string unit = "u")
    {
        var edge = graph.Edges.Single(e => (e.Source, e.Target) == (other, unit) || (e.Source, e.Target) == (unit, other));
        var curve = edge.GeometryEdge.Curve;
        var at = (edge.Source == unit ? curve.Start : curve.End) - graph.FindNode(unit).GeometryNode.Center;
        return (Math.Round(at.X, 2), Math.Round(-at.Y, 2));
    }

    [Fact]
    public void LinkedConnectors_ReachTheirOwnPorts_WhereverTheNeighboursAre()
    {
        var catalog = Catalog($$"""{ {{Box}}, "ports": [ { "name": "a", "side": "Left", "at": -8 }, { "name": "b", "side": "Top" }, { "name": "c", "side": "Right", "at": 10 } ] }""",
            Link((1, "b"), (2, "C"), (3, "a")));
        var graph = Draw(Unit(null, null, null), catalog);
        Assert.Equal((0, -24), End(graph, "v1"));
        Assert.Equal((30, 10), End(graph, "v2"));
        Assert.Equal((-30, -8), End(graph, "v3"));
    }

    [Fact]
    public void APortTakesOneLine_AndTheOthersEndOnTheOutline()
    {
        var catalog = Catalog($$"""{ {{Box}}, "ports": [ { "name": "a", "side": "Bottom" } ] }""", Link());
        var graph = Draw(Unit(null, null, null), catalog);
        var ends = new[] { "v1", "v2", "v3" }.Select(v => End(graph, v)).ToList();
        Assert.Equal(3, ends.Distinct().Count());
        Assert.Single(ends, (0.0, 24.0));
        Assert.All(ends, e => Assert.True(Math.Abs(e.X) == 30 || Math.Abs(e.Y) == 24, $"{e} is not on the outline"));
    }

    [Fact]
    public void APortWithASystem_OnlyTakesLinesOfIt_UnlessTheConnectorIsLinked()
    {
        var symbol = $$"""{ {{Box}}, "ports": [ { "name": "a", "side": "Bottom", "system": "SupplyHydronic" } ] }""";
        Assert.NotEqual((0, 24), End(Draw(Unit("ReturnHydronic"), Catalog(symbol, Link())), "v1"));
        Assert.Equal((0, 24), End(Draw(Unit("SupplyHydronic"), Catalog(symbol, Link())), "v1"));
        Assert.Equal((0, 24), End(Draw(Unit("ReturnHydronic"), Catalog(symbol, Link((1, "a")))), "v1"));
    }

    [Fact]
    public void APortInsideTheSymbol_GetsAStraightLead()
    {
        var catalog = Catalog($$"""{ {{Box}}, "ports": [ { "name": "a", "side": "Top", "x": 5, "y": -4 } ] }""", Link((1, "a")));
        var graph = Draw(Unit([null]), catalog);
        Assert.Equal((5, -4), End(graph, "v1"));
        var edge = graph.Edges.Single();
        var points = ((Curve)edge.GeometryEdge.Curve).Segments.SelectMany(s => new[] { s.Start, s.End }).ToList();
        var top = graph.FindNode("u").GeometryNode.BoundingBox.Top;
        Assert.All(points.Where(p => p.Y < top - 0.01 && p.Y > top - 47),
            p => Assert.Equal(graph.FindNode("u").GeometryNode.Center.X + 5, p.X, 2));
    }

    [Fact]
    public void WithoutPorts_LinesReachARoundOutline()
    {
        var catalog = Catalog("""{ "width": 60, "height": 60, "paths": [ { "data": "M -30 0 A 30 30 0 1 1 30 0 A 30 30 0 1 1 -30 0 Z" } ] }""", Link());
        var graph = Draw(Unit(null, null, null), catalog);
        foreach (var v in new[] { "v1", "v2", "v3" })
        {
            var (x, y) = End(graph, v);
            Assert.InRange(Math.Sqrt(x * x + y * y), 29.8, 30.1);
        }
    }

    [Theory]
    [InlineData(Side.Right, 10, 0)]
    [InlineData(Side.Left, 20, 0)]
    [InlineData(Side.Top, 5, 12)]
    public void Outline_IsUsedInPlaceOfThePicture(Side side, double inset, double along)
    {
        var glyph = new SymbolGlyph
        {
            Width = 60, Height = 40, Paths = [], Images = [new GlyphImage(null, 60, 40)],
            Outline = "M -10 -15 L 20 -15 L 20 20 L -10 20 Z",
        };
        var upright = side is Side.Left or Side.Right;
        var (ox, oy) = PortAssigner.Outward(side);
        for (var turns = 0; turns < 4; turns++)
        {
            // The same place on the symbol, turned with it.
            var (x, y) = upright ? (ox * 30, along) : (along, oy * 20);
            for (var i = 0; i < turns; i++) (x, y) = (-y, x);
            Assert.Equal(inset, GlyphOutline.Reach(glyph, turns, new Attachment(x, y, PortAssigner.Turn(side, turns))).Inset, 6);
        }
    }

    [Fact]
    public void ALink_FindsItsConnector_AfterTheFamilyChanged()
    {
        var glyph = new SymbolGlyph { Width = 10, Height = 10, Paths = [], Ports = [new(5, 0, Side.Right, Name: "a"), new(-5, 0, Side.Left, Name: "b")] };
        var link = new FamilyLink("Acme", "Unit")
        {
            Connectors =
            [
                new(1, "a", System: "SupplyHydronic", Origin: new(1, 0, 0), Direction: new(1, 0, 0)),
                new(2, "b", System: "ReturnHydronic", Origin: new(-1, 0, 0), Direction: new(-1, 0, 0)),
            ],
        };
        EdgeEndpoint End(int id, double x, double facing) => new() { ConnectorId = id, LocalOrigin = new(x, 0, 0), LocalNormal = new(facing, 0, 0) };
        Assert.Equal("a", link.PortFor(End(1, 1, 1), null, glyph));
        Assert.Equal("a", link.PortFor(End(1, 3, 1), null, glyph)); // A larger type.
        Assert.Equal("b", link.PortFor(End(1, -1, -1), null, glyph)); // The ids changed places.
        Assert.Equal("b", link.PortFor(End(9, -4, -1), "ReturnHydronic", glyph));
        Assert.Null(link.PortFor(End(9, -4, -1), null, glyph));
        Assert.Null(link.PortFor(null, "ReturnHydronic", glyph));
    }

    [Fact]
    public void Links_AreReadBack_AndATypeGoesBeforeItsFamily()
    {
        var links = FamilyLinks.None
            .With(new FamilyLink("Acme", "Old")).With(Link((1, "a")))
            .With(new FamilyLink("Acme", "Big", "Type B") { Connectors = [new(3, "x", "CHW inlet", "ReturnHydronic", new(1, 2.5, 3), new(0, 0, 1))] });
        var read = FamilyLinks.Parse(links.Write());
        Assert.Equal(2, read.Families.Count);
        Assert.Equal("Unit", read.Find("acme", "Type A")!.Symbol);
        Assert.Equal(links.Find("Acme", "Type B")!.Connectors, read.Find("Acme", "type b")!.Connectors);
        Assert.Null(read.Find("Other", null));
    }

    [Theory]
    [InlineData("{ \"families\": [ { \"family\": \"A\" } ] }")]
    [InlineData("{ \"families\": [ { \"family\": \"A\", \"symbol\": \"Unit\", \"connectors\": [ { \"id\": 1 } ] } ] }")]
    [InlineData("not json")]
    public void ABrokenLinkFile_IsReported_AndTheSymbolsStillLoad(string text)
    {
        Catalog($$"""{ {{Box}} }""");
        File.WriteAllText(Path.Combine(_folder, FamilyLinks.FileName), text);
        var catalog = SymbolCatalog.Load(_folder);
        Assert.StartsWith(FamilyLinks.FileName, Assert.Single(catalog.Problems));
        Assert.Equal(["Unit"], catalog.CustomNames);
    }

    [Theory]
    [InlineData("\"side\": \"Left\", \"at\": 3, \"x\": 1", "use one of them")]
    [InlineData("\"side\": \"Left\", \"x\": 31", "off the symbol")]
    public void AMisplacedPort_IsRefused(string port, string message) => Assert.Contains(message,
        Assert.Throws<FormatException>(() => SymbolFile.Parse($$"""{ {{Box}}, "ports": [ { {{port}} } ] }""", _folder)).Message);

    [Fact]
    public void PortsColorsAndOutline_SurviveBeingWrittenAndRead()
    {
        var glyph = SymbolFile.Parse($$"""
            { {{Box}}, "outline": "M -9 0 L 9 0 L 0 9 Z", "outlineColor": "#102030", "fillColor": "#FFEEDD",
              "ports": [ { "name": "a", "side": "Top", "x": 5, "y": -4, "system": "SupplyHydronic" }, { "name": "b", "side": "Left", "at": 6, "flow": "In" } ] }
            """, _folder);
        var read = SymbolFile.Parse(SymbolFile.Write(glyph), _folder);
        Assert.Equal(glyph.Ports, read.Ports);
        Assert.Equal((glyph.Outline, "#102030", "#FFEEDD"), (read.Outline, read.OutlineColor, read.FillColor));
        Assert.Throws<FormatException>(() => SymbolFile.Parse($$"""{ {{Box}}, "fillColor": "red" }""", _folder));
    }

    [Fact]
    public void Colors_ComeFromTheOverrideThenTheSymbolThenObjectStyles()
    {
        (string Line, string Fill) Colors(string symbolColors, DisciplineSettings settings, string symbol = "Unit")
        {
            var system = Unit([null]);
            var unit = system.Nodes[0];
            unit = unit with
            {
                Metadata = new Dictionary<string, object?>(unit.Metadata.ToDictionary(m => m.Key, m => m.Value))
                {
                    [SymbolResolver.StyleOutlineKey] = "#111111", [SymbolResolver.StyleFillKey] = "#222222",
                },
            };
            system = system with { Nodes = [unit, system.Nodes[1]] };
            var catalog = Catalog($$"""{ {{Box}} {{symbolColors}} }""", new FamilyLink("Acme", symbol));
            var graph = MsaglGraphAdapter.ToDrawingGraph(system, settings);
            SymbolComposer.Attach(graph, system, settings, catalog);
            var placement = SymbolPlacement.Of(graph.FindNode("u"))!;
            string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            return (Hex(placement.Stroke), Hex(placement.Fill));
        }

        var plain = new DisciplineSettings();
        Assert.Equal(("#111111", "#222222"), Colors("", plain));
        Assert.Equal(("#111111", "#333333"), Colors(", \"fillColor\": \"#333333\"", plain));
        var own = plain with
        {
            CategoryOverrides = new() { ["Mechanical Equipment"] = new CategorySymbolConfig { FillColor = new SymbolColor(0x44, 0x44, 0x44) } },
        };
        Assert.Equal(("#111111", "#444444"), Colors(", \"fillColor\": \"#333333\"", own));
        // Built-in symbols keep their own colours.
        Assert.NotEqual("#222222", Colors("", plain, "Chiller").Fill);
    }

    // ------------------------------------------------------------ riser drawing

    private static readonly string[] Shapes =
    [
        """{ "name": "s", "side": "Right", "at": -8 }, { "name": "r", "side": "Right", "at": 8 }""",
        """{ "name": "s", "side": "Left", "at": -8 }, { "name": "r", "side": "Left", "at": 8 }""",
        """{ "name": "s", "side": "Left", "at": 8 }, { "name": "r", "side": "Left", "at": -8 }""",
        """{ "name": "s", "side": "Top", "at": 12 }, { "name": "r", "side": "Bottom", "at": -12 }""",
        """{ "name": "s", "side": "Left" }, { "name": "r", "side": "Right", "x": 20, "y": 5 }""",
    ];

    public static TheoryData<string, int> Risers()
    {
        var data = new TheoryData<string, int>();
        foreach (var system in RiserLayoutTests.SystemNames)
            for (var shape = 0; shape < Shapes.Length; shape++)
                data.Add(system, shape);
        return data;
    }

    /// <summary>All equipment is one family whose connector 1 is supply and 2 is return.</summary>
    private Graph DrawRiser(string name, int shape)
    {
        var catalog = Catalog($$"""{ {{Box}}, "ports": [ {{Shapes[shape]}} ] }""", Link((1, "s"), (2, "r")));
        return Plant.Draw(Riser(name), catalog);
    }

    private static SystemGraph Riser(string name)
    {
        var system = RiserLayoutTests.Get(name).Build();
        var units = system.Nodes.Where(n => n.Kind == NodeKind.Equipment && n.Role != NodeRole.Pump).Select(n => n.Id).ToHashSet();
        EdgeEndpoint? At(string id, SysEdge e) => units.Contains(id)
            ? new EdgeEndpoint { ConnectorId = Equals(e.Metadata[PipeData.Side], PipeData.Supply) ? 1 : 2 } : null;
        return system with
        {
            Nodes = system.Nodes.Select(n => !units.Contains(n.Id) ? n : n with
            {
                Metadata = new Dictionary<string, object?>(n.Metadata.ToDictionary(m => m.Key, m => m.Value)) { [SymbolResolver.FamilyKey] = "Acme" },
            }).ToList(),
            Edges = system.Edges.Select(e => e with { SourceEnd = At(e.SourceId, e), TargetEnd = At(e.TargetId, e) }).ToList(),
        };
    }

    [Theory, MemberData(nameof(Risers))]
    public void Riser_LeadsEachConnectorToItsPort_WithoutTouchingAnythingElse(string system, int shape)
    {
        var graph = DrawRiser(system, shape);
        Assert.NotNull(RiserDiagram.Of(graph));
        var checkedEnds = 0;
        foreach (var node in graph.Nodes)
        {
            if (SymbolPlacement.Of(node) is not { Symbol: "Unit" } placement) continue;
            var used = new HashSet<string>();
            foreach (var edge in node.Edges)
            {
                var line = (SysEdge)edge.UserData;
                var port = placement.Glyph!.Ports[(edge.Source == node.Id ? line.SourceEnd : line.TargetEnd)!.ConnectorId - 1];
                // The heat exchanger of a loop off a loop has two of each, and a port takes one line.
                if (!used.Add(port.Name!) || node.Edges.Count() > 2) continue;
                var end = (edge.Source == node.Id ? edge.GeometryEdge.Curve.Start : edge.GeometryEdge.Curve.End) - node.GeometryNode.Center;
                Assert.True(Math.Abs(end.X - port.X) < 0.5 && Math.Abs(-end.Y - port.Y) < 0.5, $"{edge.Source}-{edge.Target} misses {port.Name} of {node.Id}");
                checkedEnds++;
            }
        }

        Assert.True(checkedEnds >= 4);
        Assert.All(graph.Edges.SelectMany(e => ((Curve)e.GeometryEdge.Curve).Segments),
            s => Assert.True(Math.Abs(s.Start.X - s.End.X) < 0.01 || Math.Abs(s.Start.Y - s.End.Y) < 0.01));
        Assert.Null(RiserLayoutTests.FirstOverlap(graph));
        Assert.Null(RiserLayoutTests.FirstLineThroughASymbol(graph));
        Assert.Null(RiserLayoutTests.FirstCollision(graph));
    }

    [Fact]
    public void Riser_RunsStraightIn_WhenThePortsFaceTheRiser()
    {
        var graph = DrawRiser("reverse return", 1);
        foreach (var edge in graph.FindNode("AHU-2").Edges)
        {
            var last = ((Curve)edge.GeometryEdge.Curve).Segments;
            var leg = edge.Target == "AHU-2" ? last[^1] : last[0];
            Assert.True(Math.Abs(leg.Start.X - leg.End.X) > 20, "the line bends just before the unit");
        }
    }

    private Graph ChilledWaterWith(string ports, bool named = true)
    {
        var system = ChilledWater.Read();
        system = system with
        {
            Nodes = system.Nodes.Select(n => n.Id != "AHU-1" ? n : n with
            {
                Name = named ? n.Name : "Unit",
                Metadata = new Dictionary<string, object?>(n.Metadata.ToDictionary(m => m.Key, m => m.Value)) { [SymbolResolver.FamilyKey] = named ? "Acme" : "Fan Powered Box" },
            }).ToList(),
        };
        return Plant.Draw(system, Catalog($$"""{ {{Box}}, "ports": [ {{ports}} ] }""", Link()));
    }

    /// <summary>Ways round the unit add bends to a line, which must not attract the tees of its header.</summary>
    [Fact]
    public void Riser_KeepsHeaderTeesInPlace_WhenLinesGoRoundTheUnit()
    {
        var plain = ChilledWaterWith("");
        foreach (var shape in Shapes)
        {
            var graph = ChilledWaterWith(shape);
            foreach (var id in new[] { "T1341028", "T1341067" })
            {
                // Measured from the unit, because the whole drawing may shift.
                var there = plain.FindNode(id).GeometryNode.Center - plain.FindNode("AHU-1").GeometryNode.Center;
                var here = graph.FindNode(id).GeometryNode.Center - graph.FindNode("AHU-1").GeometryNode.Center;
                Assert.True((there - here).Length < 12, $"{id} moved by {here - there} with {shape}");
            }

            TeeShapeTests.AssertShaped(graph, 9);
        }
    }

    /// <summary>The connection points of built-in symbols are for lines in a network drawing.</summary>
    [Fact]
    public void Riser_DrawsBuiltInEquipmentAsBefore()
    {
        var graph = ChilledWaterWith("", named: false);
        Assert.Equal("Fan", SymbolPlacement.Of(graph.FindNode("AHU-1"))!.Symbol);
        Assert.NotNull(RiserDiagram.Of(graph));
        Assert.Equal(-16, End(graph, "T1341028", "AHU-1").X);
        Assert.Equal(-16, End(graph, "T1341067", "AHU-1").X);
    }

    [Fact]
    public void Riser_KeepsTheSizesOfLinesThatGoRound()
    {
        var straight = RiserDiagram.Of(DrawRiser("one loop", 1))!.Texts.Select(t => t.Text).Order().ToList();
        Assert.NotEmpty(straight);
        for (var shape = 0; shape < Shapes.Length; shape++)
            Assert.Equal(straight, RiserDiagram.Of(DrawRiser("one loop", shape))!.Texts.Select(t => t.Text).Order());
    }

    [Fact]
    public void Riser_ReachesAPortInTheMiddle_AndTheOutlineWithoutPorts()
    {
        var middle = Plant.Draw(Riser("one loop"), Catalog($$"""{ {{Box}}, "ports": [ { "name": "s", "side": "Left", "x": 0, "y": 0 } ] }""", Link((1, "s"))));
        Assert.Equal((0, 0), End(middle, "c", "AHU-1"));

        var round = Plant.Draw(Riser("one loop"), Catalog("""{ "width": 48, "height": 48, "paths": [ { "data": "M -24 0 A 24 24 0 1 1 24 0 A 24 24 0 1 1 -24 0 Z" } ] }""", Link()));
        foreach (var other in new[] { "c", "r" })
        {
            var (x, y) = End(round, other, "AHU-1");
            Assert.InRange(Math.Sqrt(x * x + y * y), 23.8, 24.1);
        }
    }

    [Fact]
    public void AnUnnamedPort_KeepsToItsSystem() =>
        Assert.NotEqual((0, 24), End(Draw(Unit("ReturnHydronic"),
            Catalog($$"""{ {{Box}}, "ports": [ { "side": "Bottom", "system": "SupplyHydronic" } ] }""", Link())), "v1"));

    [Fact]
    public void LinesReachArtThatIsOffCentre()
    {
        var glyph = new SymbolGlyph { Width = 60, Height = 60, Paths = [new GlyphPath("M -30 10 L 0 10 L 0 25 L -30 25 Z")] };
        var at = GlyphOutline.Reach(glyph, 0, new Attachment(30, -12, Side.Right));
        Assert.Equal((0, 11.25, 30), (at.X, at.Y, at.Inset));
    }

    [Fact]
    public void AMistakeInOneLink_LeavesTheOthers()
    {
        Catalog($$"""{ {{Box}}, "ports": [ { "name": "a", "side": "Left" }, { "name": "b", "side": "Right" } ] }""");
        const string text = """
            { "families": [
              { "family": "Bad" }, null, { "family": "Odd", "symbol": "Unit", "colour": "red" },
              { "family": "F", "symbol": "Unit", "connectors": [ { "port": "a" }, { "id": 2, "port": "b", }, { "id": "x", "port": "a" }, { "id": 4 } ] }, // comment
              { "family": "G", "symbol": "plain" },
            ] }
            """;
        File.WriteAllText(Path.Combine(_folder, FamilyLinks.FileName), text);
        var catalog = SymbolCatalog.Load(_folder);

        Assert.Equal(["F", "G"], catalog.Links.Families.Select(l => l.Family));
        Assert.Equal([(2, "b")], catalog.Links.Families[0].Connectors.Select(c => (c.Id, c.Port)));
        Assert.Collection(catalog.Problems,
            p => Assert.Contains("entry 1 ", p),
            p => Assert.Contains("entry 2 ", p),
            p => Assert.Contains("entry 3 has an unknown field \"colour\"", p),
            p => Assert.Contains("connector 1 of \"F\" needs \"id\"", p),
            p => Assert.Contains("connector 3 of \"F\" has a wrong value at \"id\"", p),
            p => Assert.Contains("connector 4 of \"F\"", p));
        Assert.Throws<FormatException>(() => FamilyLinks.Load(_folder)); // Saving would lose the entries that were left out.
    }

    [Theory]
    [InlineData("""{ "families": [ { "family": "F", "symbol": "Nope" } ] }""", "\"Nope\", which does not exist")]
    [InlineData("""{ "families": [ { "family": "F", "symbol": "Unit", "connectors": [ { "id": 1, "port": "z" } ] } ] }""", "port \"z\"")]
    [InlineData("""{ "families": [ { "family": "F", "symbol": "Unit" }, { "family": "f", "symbol": "Unit" } ] }""", "listed twice")]
    [InlineData("""{ "families": [ { "family": "F", "symbol": "Unit", "connectors": [ { "id": 1, "port": "a" }, { "id": 1, "port": "a" } ] } ] }""", "connector 1 twice")]
    [InlineData("""{ "families": [ { "family": "F", "symbol": "Unit", "connectors": [ { "port": "a" } ] } ] }""", "id")]
    public void MistakesInTheLinks_AreReported(string links, string expected)
    {
        Catalog($$"""{ {{Box}}, "ports": [ { "name": "a", "side": "Left" } ] }""");
        File.WriteAllText(Path.Combine(_folder, FamilyLinks.FileName), links);
        Assert.Contains(expected, Assert.Single(SymbolCatalog.Load(_folder).Problems));
    }
}
