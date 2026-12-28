using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using Xunit;

namespace SbPlus.Core.Tests.Symbols;

public class SymbolResolverTests
{
    private static SysNode Node(NodeKind kind, string? category, string? family = null, string? partType = null,
        NodeRole role = NodeRole.None, string? name = null)
    {
        var metadata = new Dictionary<string, object?>();
        if (family is not null) metadata[SymbolResolver.FamilyKey] = family;
        if (partType is not null) metadata[SymbolResolver.PartTypeKey] = partType;
        return new SysNode
        {
            Id = "n", ElementId = 1, Kind = kind, Category = category, Name = name, Role = role, Metadata = metadata,
        };
    }

    [Theory]
    [InlineData("Elbow", SymbolKind.Elbow)]
    [InlineData("Transition", SymbolKind.Reducer)]
    [InlineData("Union", SymbolKind.Union)]
    [InlineData("Cap", SymbolKind.Cap)]
    public void Fittings_FollowThePartType(string partType, SymbolKind expected) =>
        Assert.Equal(expected, SymbolResolver.BuiltIn(
            Node(NodeKind.InlineComponent, "Pipe Fittings", "Anything", partType)));

    [Theory]
    [InlineData("Coupling - Generic", "Union", SymbolKind.Coupling)]
    [InlineData("Union Coupling", "Union", SymbolKind.Union)]
    [InlineData("P-Trap - PVC", "Elbow", SymbolKind.Trap)]
    [InlineData("Cleanout - PVC", "Cap", SymbolKind.Cleanout)]
    public void WhatRevitHasNoPartTypeFor_IsKnownByName(string family, string partType, SymbolKind expected) =>
        Assert.Equal(expected, SymbolResolver.BuiltIn(Node(NodeKind.InlineComponent, "Pipe Fittings", family, partType)));

    [Theory]
    [InlineData("Tee - Generic", SymbolKind.Tee)]
    [InlineData("M_Elbow", SymbolKind.Elbow)]
    [InlineData("SteelTee", SymbolKind.Tee)]
    [InlineData("Steelwork", SymbolKind.Plain)]
    [InlineData("P-Trap - PVC", SymbolKind.Trap)]
    [InlineData("PTrap", SymbolKind.Trap)]
    [InlineData("S_TRAP DWV", SymbolKind.Trap)]
    [InlineData("Pipe Strap", SymbolKind.Plain)]
    [InlineData("STRAP", SymbolKind.Plain)]
    [InlineData("Trap Adapter", SymbolKind.Plain)]
    [InlineData("Two-Way Cleanout", SymbolKind.Cleanout)]
    [InlineData("Clean-Out Plug", SymbolKind.Cleanout)]
    [InlineData("FCO_4in", SymbolKind.Cleanout)]
    [InlineData("Dielectric Union", SymbolKind.Union)]
    [InlineData("Flanged Joint", SymbolKind.Coupling)]
    public void Fittings_WithoutPartType_FollowTheName(string family, SymbolKind expected) =>
        Assert.Equal(expected, SymbolResolver.BuiltIn(Node(NodeKind.InlineComponent, "Pipe Fittings", family)));

    [Theory]
    [InlineData("Ball Valve - 2-6 Inch", SymbolKind.BallValve)]
    [InlineData("Swing Check Valve", SymbolKind.CheckValve)]
    [InlineData("Control Valve - 3-Way", SymbolKind.ThreeWayValve)]
    [InlineData("Pressure Reducing Valve", SymbolKind.ControlValve)]
    [InlineData("Plug Valve", SymbolKind.GateValve)]
    [InlineData("Flow Meter", SymbolKind.FlowMeter)]
    [InlineData("Thermometer", SymbolKind.TemperatureInstrument)]
    [InlineData("Flexible Hose 2in Diameter", SymbolKind.Accessory)]
    public void PipeAccessories_FollowTheFamilyName(string family, SymbolKind expected) =>
        Assert.Equal(expected, SymbolResolver.BuiltIn(Node(NodeKind.Apparatus, "Pipe Accessories", family)));

    [Theory]
    [InlineData("_AirCooledScrollChiller_2017", NodeRole.HeatTransfer, SymbolKind.Chiller)]
    [InlineData("_ME_BuiltUpAHU_R24", NodeRole.Load, SymbolKind.AirHandler)]
    [InlineData("Inline Pump - Vertical", NodeRole.None, SymbolKind.Pump)]
    [InlineData("ME_SingleDuctTerminalUnit_R24", NodeRole.None, SymbolKind.VavBox)]
    [InlineData("Unnamed circulator", NodeRole.Pump, SymbolKind.Pump)]
    [InlineData("ExhaustFan_2", NodeRole.None, SymbolKind.Fan)]
    [InlineData("Infant Incubator", NodeRole.None, SymbolKind.Equipment)]
    [InlineData("Water Source Heat Pump", NodeRole.None, SymbolKind.Equipment)]
    [InlineData("FCU_2Pipe", NodeRole.None, SymbolKind.AirHandler)]
    [InlineData("Energy Recovery Unit", NodeRole.None, SymbolKind.AirHandler)]
    public void Equipment_FollowsRoleAndFamilyName(string family, NodeRole role, SymbolKind expected) =>
        Assert.Equal(expected, SymbolResolver.BuiltIn(
            Node(NodeKind.Equipment, "Mechanical Equipment", family, role: role)));

    [Theory]
    [InlineData("Elbow", SymbolKind.DuctElbow)]
    [InlineData("Cap", SymbolKind.DuctCap)]
    [InlineData("TapAdjustable", SymbolKind.Takeoff)]
    [InlineData("Transition", SymbolKind.Reducer)]
    [InlineData("Union", SymbolKind.DuctUnion)]
    public void DuctFittings_HaveTheirOwnSymbols(string part, SymbolKind expected)
    {
        var node = Node(NodeKind.InlineComponent, "Duct Fittings", "Family") with
        {
            Metadata = new Dictionary<string, object?> { [SymbolResolver.PartTypeKey] = part },
        };
        Assert.Equal(expected, SymbolResolver.BuiltIn(node));
    }

    [Theory]
    [InlineData("Volume Damper", SymbolKind.Damper)]
    [InlineData("Volume Control Damper", SymbolKind.Damper)]
    [InlineData("Motorized Control Damper", SymbolKind.MotorizedDamper)]
    [InlineData("Back Draft Damper", SymbolKind.BackdraftDamper)]
    [InlineData("Fire Damper - Rectangular", SymbolKind.FireDamper)]
    [InlineData("Smoke Damper", SymbolKind.SmokeDamper)]
    [InlineData("Combination Fire Smoke Damper", SymbolKind.FireSmokeDamper)]
    [InlineData("Smoke Detector - Duct", SymbolKind.Accessory)]
    public void DuctAccessories_FollowTheFamilyName(string family, SymbolKind expected) =>
        Assert.Equal(expected, SymbolResolver.BuiltIn(Node(NodeKind.Apparatus, "Duct Accessories", family)));

    [Theory]
    [InlineData(NodeKind.Junction, "Pipe Fittings", "Manifold", "MultiPort")]
    [InlineData(NodeKind.InlineComponent, "Duct Fittings", "Special Piece", null)]
    [InlineData(NodeKind.Equipment, "Plumbing Fixtures", "Water Closet - Flush Tank", null)]
    [InlineData(NodeKind.Equipment, "Plumbing Fixtures", "Toilet-Domestic-Tank", null)]
    [InlineData(NodeKind.Equipment, "Plumbing Fixtures", "Lavatory - Wall", null)]
    public void AComponentNothingIsKnownAbout_IsNotDrawnAsAnother(NodeKind kind, string category, string family, string? partType) =>
        Assert.Equal(SymbolKind.Plain, SymbolResolver.BuiltIn(Node(kind, category, family, partType)));

    [Fact]
    public void AJunctionWithoutASymbol_IsALabelledBox()
    {
        var node = Node(NodeKind.Junction, "Pipe Fittings", "Manifold", "MultiPort");
        var system = new SystemGraph { SystemTypeName = "DCW", Discipline = Discipline.Piping, Nodes = [node], Edges = [] };
        var graph = MsaglGraphAdapter.ToDrawingGraph(system, new DisciplineSettings());

        SymbolComposer.Attach(graph, system, new DisciplineSettings());

        var drawn = graph.FindNode("n");
        Assert.Equal(Microsoft.Msagl.Drawing.Shape.Box, drawn.Attr.Shape);
        Assert.Equal("(1)", drawn.LabelText);
        Assert.True(drawn.Label.FontSize > 5);
        Assert.NotEqual(drawn.Attr.FillColor, drawn.Label.FontColor);
    }

    [Fact]
    public void TapJunction_IsADot_EvenThoughItsCategoryIsPipes()
    {
        var node = Node(NodeKind.Junction, "Pipes", name: "Tee-jointed pipe") with
        {
            Metadata = new Dictionary<string, object?> { ["TapIndex"] = 0 },
        };
        Assert.Equal(SymbolKind.Junction, SymbolResolver.BuiltIn(node));
    }

    [Fact]
    public void Rules_FirstMatchWinsPerField_AndBlankFieldsFallThrough()
    {
        var settings = new DisciplineSettings
        {
            RunInLength = 20,
            ComponentRules =
            [
                new ComponentRule { Match = "ACME", Symbol = nameof(SymbolKind.GlobeValve) },
                new ComponentRule { Match = "pipe accessories", Symbol = nameof(SymbolKind.Accessory), Snap = SnapMode.SideCenters },
                new ComponentRule { Match = " ", RunIn = 99 },
            ],
        };

        var style = SymbolResolver.Resolve(Node(NodeKind.Apparatus, "Pipe Accessories", "Acme V200"), settings);

        Assert.Equal(new ComponentStyle(nameof(SymbolKind.GlobeValve), SnapMode.SideCenters, 20), style);
    }

    [Fact]
    public void CategoryShape_NeverHidesASymbol_ButARuleCan()
    {
        var node = Node(NodeKind.Equipment, "Mechanical Equipment", "Chiller");
        var settings = new DisciplineSettings
        {
            CategoryOverrides = new()
            {
                ["Mechanical Equipment"] = new CategorySymbolConfig { Shape = SymbolShape.Ellipse },
                ["Air Terminals"] = new CategorySymbolConfig { Shape = SymbolShape.RoundedBox },
            },
        };
        Assert.Equal(nameof(SymbolKind.Chiller), SymbolResolver.Resolve(node, settings).Symbol);
        Assert.Equal(nameof(SymbolKind.SupplyDiffuser),
            SymbolResolver.Resolve(Node(NodeKind.Terminal, "Air Terminals", "_AT_SupplyDiffuser"), settings).Symbol);

        settings = settings with { ComponentRules = [new ComponentRule { Match = "chiller", Symbol = nameof(SymbolKind.Plain) }] };
        Assert.Equal(nameof(SymbolKind.Plain), SymbolResolver.Resolve(node, settings).Symbol);
    }

    [Theory]
    [InlineData("Linear Grille", "SupplyAir", SymbolKind.SupplyDiffuser)]
    [InlineData("Square Diffuser", "ReturnAir", SymbolKind.ReturnGrille)]
    [InlineData("Square Diffuser", "ExhaustAir", SymbolKind.ReturnGrille)]
    [InlineData("M_Exhaust Grill", null, SymbolKind.ReturnGrille)]
    public void AirTerminal_FollowsItsConnector_ThenItsName(string family, string? air, SymbolKind expected)
    {
        var node = Node(NodeKind.Terminal, "Air Terminals", family);
        node = node with { Metadata = new Dictionary<string, object?>(node.Metadata.ToDictionary(m => m.Key, m => m.Value)) { [SymbolResolver.AirSystemKey] = air } };
        Assert.Equal(expected, SymbolResolver.BuiltIn(node));
    }

    [Fact]
    public void EverySymbolButPlain_HasAGlyph_WithPortsOnItsEdge()
    {
        foreach (var kind in Enum.GetValues<SymbolKind>())
        {
            var glyph = SymbolLibrary.Get(kind);
            // A switchboard is drawn for one board at a time.
            if (kind is SymbolKind.Plain or SymbolKind.Switchboard)
            {
                Assert.Null(glyph);
                continue;
            }

            Assert.NotNull(glyph);
            Assert.NotEmpty(glyph.Paths);
            foreach (var port in glyph.Ports)
            {
                var onEdge = port.Side is Side.Left or Side.Right
                    ? Math.Abs(Math.Abs(port.X) - glyph.Width / 2) < 1e-9
                    : Math.Abs(Math.Abs(port.Y) - glyph.Height / 2) < 1e-9;
                Assert.True(onEdge, $"{kind} {port}");
            }
        }
    }

    [Fact]
    public void Settings_RoundTripRulesAndDefaultOldFiles()
    {
        var settings = new UserSettings
        {
            Disciplines = new()
            {
                [Discipline.Piping] = new DisciplineSettings
                {
                    Snap = SnapMode.AnywhereOnSide,
                    ComponentRules = [new ComponentRule { Match = "x", Symbol = nameof(SymbolKind.Pump), RunIn = 8 }],
                },
            },
        };
        var piping = SettingsSerializer.Deserialize(SettingsSerializer.Serialize(settings)).GetDiscipline(Discipline.Piping);
        Assert.Equal(SnapMode.AnywhereOnSide, piping.Snap);
        Assert.Equal(new ComponentRule { Match = "x", Symbol = nameof(SymbolKind.Pump), RunIn = 8 }, Assert.Single(piping.ComponentRules));

        var old = SettingsSerializer.Deserialize("""{"disciplines":{"Piping":{"compactLayout":true}}}""")
            .GetDiscipline(Discipline.Piping);
        Assert.True(old.UseComponentSymbols);
        Assert.Empty(old.ComponentRules);
    }

    [Fact]
    public void WhatRevitKnowsTheKindOf_KeepsItsSymbol()
    {
        Assert.Equal(SymbolKind.Coupling, SymbolResolver.BuiltIn(Node(NodeKind.InlineComponent, "Pipe Fittings", "Grooved Joint", "PipeMechanicalCoupling")));
        Assert.Equal(SymbolKind.SupplyDiffuser, SymbolResolver.BuiltIn(Node(NodeKind.Terminal, "Air Terminals", "Displacement Unit")));
        Assert.Equal(SymbolKind.Tank, SymbolResolver.BuiltIn(Node(NodeKind.Equipment, "Mechanical Equipment", "Self-flushing Tank")));
        Assert.Equal(SymbolKind.Tank, SymbolResolver.BuiltIn(Node(NodeKind.Equipment, "Plumbing Fixtures", "Flush Tank - Concealed")));
    }

    [Fact]
    public void TheBoxOfAnUnknownJunction_KnowsItsLabel()
    {
        var node = Node(NodeKind.Junction, "Pipe Fittings", "Thingamajig");
        var system = new SystemGraph { SystemTypeName = "Test", Discipline = Discipline.Piping, SystemIds = [], RootNodeId = node.Id, Nodes = [node], Edges = [] };
        var settings = new DisciplineSettings
        {
            CategoryOverrides = new() { ["Pipe Fittings"] = new CategorySymbolConfig { LabelFormat = "{Mark}" } },
        };
        var drawing = MsaglGraphAdapter.ToDrawingGraph(system, settings);
        SymbolComposer.Attach(drawing, system, settings);

        // The pane fills in the mark later, with this label and not the hidden one of a junction.
        Assert.Equal("{Mark}", SymbolPlacement.Of(drawing.FindNode(node.Id))!.OwnLabel!.Format);
    }
}
