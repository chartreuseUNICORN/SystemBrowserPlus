using SbPlus.Core.Serialization;

namespace SbPlus.Core.Symbols;

/// <summary>The drawing of every <see cref="SymbolKind"/>. Add a symbol by adding an entry.</summary>
public static class SymbolLibrary
{
    private const string Bowtie = "M -12 -7 L -12 7 L 12 -7 L 12 7 Z";

    private static readonly GlyphPort[] ValvePorts = Inline(12);

    private static readonly Dictionary<SymbolKind, SymbolGlyph> Glyphs = new()
    {
        [SymbolKind.Run] = Line(16, 8, Inline(8), "M -8 0 L 8 0"),
        [SymbolKind.Junction] = new SymbolGlyph
        {
            Width = 7, Height = 7, IsLine = true, HideDefaultLabel = true,
            Paths = [new("M -3.5 0 A 3.5 3.5 0 1 1 3.5 0 A 3.5 3.5 0 1 1 -3.5 0 Z", GlyphFill.Solid)],
            Ports =
            [
                new(3.5, 0, Side.Right), new(0, 3.5, Side.Bottom),
                new(-3.5, 0, Side.Left), new(0, -3.5, Side.Top),
            ],
        },
        [SymbolKind.Elbow] = Line(16, 16,
            [new(-8, 0, Side.Left), new(0, 8, Side.Bottom)],
            "M -8 0 L -4 0 A 4 4 0 0 1 0 4 L 0 8 M -6 -4 L -6 4 M -4 6 L 4 6"),
        [SymbolKind.Tee] = Line(16, 16,
            [new(-8, 0, Side.Left), new(8, 0, Side.Right), new(0, 8, Side.Bottom)],
            "M -8 0 L 8 0 M 0 0 L 0 8 M -6 -4 L -6 4 M 6 -4 L 6 4 M -4 6 L 4 6"),
        [SymbolKind.Cross] = Line(16, 16,
            [new(-8, 0, Side.Left), new(8, 0, Side.Right), new(0, 8, Side.Bottom), new(0, -8, Side.Top)],
            "M -8 0 L 8 0 M 0 -8 L 0 8 M -6 -4 L -6 4 M 6 -4 L 6 4 M -4 6 L 4 6 M -4 -6 L 4 -6"),
        // The nut between its two halves.
        [SymbolKind.Union] = Line(16, 14, Inline(8), "M -8 0 L 8 0 M -3 -4.5 L -3 4.5 M 0 -7 L 0 7 M 3 -4.5 L 3 4.5"),
        [SymbolKind.Coupling] = Line(16, 10, Inline(8), "M -8 0 L 8 0 M -1.5 -5 L -1.5 5 M 1.5 -5 L 1.5 5"),
        [SymbolKind.Cap] = Line(12, 12, [new(-6, 0, Side.Left)], "M -6 0 L 0 0 M 0 -6 A 6 6 0 0 1 0 6 Z"),
        // The U that holds the water seal.
        [SymbolKind.Trap] = Line(20, 18, Inline(10), "M -10 0 L -4.5 0 L -4.5 4.5 A 4.5 4.5 0 0 0 4.5 4.5 L 4.5 0 L 10 0"),
        [SymbolKind.Cleanout] = new SymbolGlyph
        {
            Width = 18, Height = 18, Ports = Inline(9), HideDefaultLabel = true, Texts = [new("CO", Size: 9)],
            Paths = [new(Circle(9), GlyphFill.Body)],
        },
        [SymbolKind.Reducer] = new SymbolGlyph
        {
            Width = 16, Height = 14, IsLine = true, HideDefaultLabel = true,
            Paths = [new("M -8 -7 L 8 -4 L 8 4 L -8 7 Z", GlyphFill.Body)],
            Ports = Tapered(8),
        },

        [SymbolKind.GateValve] = Valve(14, new GlyphPath(Bowtie, GlyphFill.Body)),
        [SymbolKind.BallValve] = Valve(14, new GlyphPath(Bowtie, GlyphFill.Solid)),
        [SymbolKind.GlobeValve] = Valve(14,
            new GlyphPath(Bowtie, GlyphFill.Body),
            new GlyphPath("M -3.5 0 A 3.5 3.5 0 1 1 3.5 0 A 3.5 3.5 0 1 1 -3.5 0 Z", GlyphFill.Solid)),
        [SymbolKind.ButterflyValve] = Valve(16,
            new GlyphPath("M -12 -8 L -12 8 M 12 -8 L 12 8 M -9 7 L 9 -7"),
            new GlyphPath("M -2.5 0 A 2.5 2.5 0 1 1 2.5 0 A 2.5 2.5 0 1 1 -2.5 0 Z", GlyphFill.Solid)),
        [SymbolKind.CheckValve] = Directional(24, 18, 12,
            new GlyphPath(Bowtie, GlyphFill.Body),
            new GlyphPath("M -12 -7 L -12 7 L 0 0 Z", GlyphFill.Solid),
            new GlyphPath("M 12 -9 L 12 9")),
        [SymbolKind.ControlValve] = Valve(32,
            new GlyphPath(Bowtie, GlyphFill.Body),
            new GlyphPath("M 0 0 L 0 -9"),
            new GlyphPath("M -7 -9 A 7 7 0 0 1 7 -9 Z", GlyphFill.Body)),
        [SymbolKind.BalancingValve] = Valve(26,
            new GlyphPath(Bowtie, GlyphFill.Body),
            new GlyphPath("M 0 0 L 0 -11 M -6 -11 L 6 -11 M -4 7 L -4 12 M 4 7 L 4 12 M -7.5 4.4 L -4 7 M 7.5 4.4 L 4 7")),
        [SymbolKind.ReliefValve] = Valve(30,
            new GlyphPath(Bowtie, GlyphFill.Body),
            new GlyphPath("M 0 0 L 0 -14 M -4 -4 L 4 -6 M -4 -8 L 4 -10 M -4 -12 L 4 -14")),
        [SymbolKind.ThreeWayValve] = new SymbolGlyph
        {
            Width = 24, Height = 24,
            Paths = [new(Bowtie, GlyphFill.Body), new("M 0 0 L -7 12 L 7 12 Z", GlyphFill.Body)],
            Ports = [.. ValvePorts, new(0, 12, Side.Bottom)],
        },
        [SymbolKind.Strainer] = Directional(24, 26, 12,
            new GlyphPath("M -12 0 L 12 0 M -12 -5 L -12 5 M 12 -5 L 12 5 M -4 0 L 5 11 M 1 13 L 8.5 8")),
        [SymbolKind.FlowMeter] = Instrument("FM"),
        [SymbolKind.TemperatureInstrument] = Instrument("TI"),
        [SymbolKind.PressureInstrument] = Instrument("PI"),
        [SymbolKind.Accessory] = new SymbolGlyph
        {
            Width = 20, Height = 14, Ports = Inline(10),
            Paths = [new("M -10 -7 L 10 -7 L 10 7 L -10 7 Z", GlyphFill.Body)],
        },

        [SymbolKind.Pump] = Directional(32, 32, 16,
            new GlyphPath(Circle(16), GlyphFill.Body),
            new GlyphPath("M -8 -13.86 L 16 0 L -8 13.86")),
        [SymbolKind.Fan] = Directional(32, 32, 16,
            new GlyphPath(Circle(16), GlyphFill.Body),
            new GlyphPath("M -8 -13.86 L 14.8 -6 M -8 13.86 L 14.8 6")),
        [SymbolKind.Chiller] = Equipment(68, 48, "CH",
            "M -26 -18 L 26 -18 A 4 4 0 0 1 26 -10 L -26 -10 A 4 4 0 0 1 -26 -18 Z",
            "M -26 10 L 26 10 A 4 4 0 0 1 26 18 L -26 18 A 4 4 0 0 1 -26 10 Z"),
        [SymbolKind.Boiler] = Equipment(48, 52, "B",
            "M -10 21 A 12 12 0 0 1 -4 9 A 8 8 0 0 0 1 14 A 8 8 0 0 0 4 8 A 13 13 0 0 1 10 21 Z"),
        [SymbolKind.CoolingTower] = Equipment(56, 52, "CT",
            "M -16 -26 L -16 -18 L 16 -18 L 16 -26",
            "M -12 -21.5 L 12 -21.5",
            "M -28 12 L -18 18 M -28 18 L -18 24 M 28 12 L 18 18 M 28 18 L 18 24"),
        [SymbolKind.HeatExchanger] = Equipment(56, 36, null,
            "M -28 0 L -18 0 L -12 -11 L 0 11 L 12 -11 L 18 0 L 28 0"),
        [SymbolKind.Coil] = Equipment(40, 32, null, "M -20 16 L 20 -16"),
        [SymbolKind.Tank] = Equipment(36, 56, null,
            "M -18 -18 A 26 26 0 0 1 18 -18", "M -18 18 A 26 26 0 0 0 18 18"),
        [SymbolKind.AirHandler] = Equipment(96, 48, null,
            "M -36 -24 L -30 -16 L -36 -8 L -30 0 L -36 8 L -30 16 L -36 24",
            "M -18 -24 L -18 24 M 2 -24 L 2 24 M -18 24 L 2 -24",
            "M 14 0 A 13 13 0 1 1 40 0 A 13 13 0 1 1 14 0 Z",
            "M 20.5 -11.3 L 39 -5 M 20.5 11.3 L 39 5"),
        [SymbolKind.VavBox] = Equipment(32, 32, "TU"),
        [SymbolKind.Equipment] = Equipment(56, 36, null, "M -23 -13 L 23 -13 L 23 13 L -23 13 Z"),

        // Duct fittings follow the single-line drawing of Revit's own families, where elbows and
        // unions are bare lines. A line across a duct would read as a damper.
        [SymbolKind.DuctElbow] = Line(16, 16,
            [new(-8, 0, Side.Left), new(0, 8, Side.Bottom)], "M -8 0 L -4 0 A 4 4 0 0 1 0 4 L 0 8"),
        [SymbolKind.DuctTee] = Line(16, 16,
            [new(-8, 0, Side.Left), new(8, 0, Side.Right), new(0, 8, Side.Bottom)], "M -8 0 L 8 0 M 0 0 L 0 8"),
        [SymbolKind.DuctCross] = Line(16, 16,
            [new(-8, 0, Side.Left), new(8, 0, Side.Right), new(0, 8, Side.Bottom), new(0, -8, Side.Top)],
            "M -8 0 L 8 0 M 0 -8 L 0 8"),
        [SymbolKind.DuctUnion] = Line(16, 10, Inline(8), "M -8 0 L 8 0"),
        [SymbolKind.DuctCap] = new SymbolGlyph
        {
            Width = 8, Height = 14, IsLine = true, HideDefaultLabel = true,
            Paths = [new("M -4 0 L -1 0 M 4 -7 L -1 -7 L -1 7 L 4 7")],
            Ports = [new(-4, 0, Side.Left)],
        },
        // SMACNA CAD Standard DS036: a 45 degree entry on one side, here the upper one.
        [SymbolKind.Takeoff] = TakeoffBoot("M -7 -10 L -1 -4 L -1 4 L -7 4 Z"),
        // A piece of duct with the blade across it, as in SMACNA CAD Standard DS032 to DS048.
        [SymbolKind.Damper] = InDuct(OpenBlade, ["M 0 -6 L 0 -8 L 7 -10"], text: new GlyphText("VD", -7, -12, 7)),
        [SymbolKind.MotorizedDamper] = InDuct(OpenBlade, ["M -5 -16 L 5 -16 L 5 -6 L -5 -6 Z"], text: new GlyphText("M", 0, -11, 8)),
        [SymbolKind.BackdraftDamper] = InDuct(OpenBlade, [], text: new GlyphText("BDD", 0, -14, 7), height: 42),
        [SymbolKind.FireDamper] = InDuct(Blade, [], solid: "M -4 -12 L 4 -12 L 0 -6 Z"),
        [SymbolKind.SmokeDamper] = InDuct(Blade, ["M -4 -12 L 4 -12 L 0 -6 Z"]),
        [SymbolKind.FireSmokeDamper] = InDuct(Blade, ["M -4 -11 L 4 -11 L 0 -6 Z"], solid: "M -4 -16 L 4 -16 L 0 -11 Z"),
        [SymbolKind.SupplyDiffuser] = Terminal("M -10 -10 L 10 10 M -10 10 L 10 -10"),
        [SymbolKind.ReturnGrille] = Terminal("M -10 -10 L 10 10"),
        [SymbolKind.Sprinkler] = new SymbolGlyph
        {
            Width = 16, Height = 16, Ports = [new(-8, 0, Side.Left)],
            Paths = [new(Circle(8), GlyphFill.Body), new(Circle(2.5), GlyphFill.Solid)],
        },

        // One-line devices, supply on the left. Layouts that run down turn them clockwise.
        [SymbolKind.CircuitBreaker] = Contacts(10, "M -7.5 0 A 9 9 0 0 1 7.5 0"),
        [SymbolKind.CircuitBreakerSquare] = new SymbolGlyph
        {
            Width = 14, Height = 14, Ports = Inline(7),
            Paths = [new("M -7 -7 L 7 -7 L 7 7 L -7 7 Z", GlyphFill.Body)],
        },
        [SymbolKind.Lugs] = new SymbolGlyph
        {
            Width = 6, Height = 6, Ports = Inline(3),
            Paths = [new("M -3 -3 L 3 -3 L 3 3 L -3 3 Z", GlyphFill.Solid)],
        },
        [SymbolKind.DisconnectSwitch] = Contacts(18, "M 7.5 0 L -7 8"),
        [SymbolKind.TransferSwitch] = new SymbolGlyph
        {
            Width = 34, Height = 48, Texts = [new("TS", 0, 14, 9)],
            Ports = [new(-17, 0, Side.Left, Name: "feed.1"), new(-17, -16, Side.Left, Name: "feed.2"), new(17, 0, Side.Right, Name: "load")],
            Paths =
            [
                new("M -17 -24 L 17 -24 L 17 24 L -17 24 Z", GlyphFill.Body),
                new("M -17 0 L -9 0 M -17 -16 L -9 -16 M 17 0 L 9 0 M 7.5 0 L -6 0"),
                new("M -9 -1.5 L -6 -1.5 L -6 1.5 L -9 1.5 Z M -9 -17.5 L -6 -17.5 L -6 -14.5 L -9 -14.5 Z M 6 -1.5 L 9 -1.5 L 9 1.5 L 6 1.5 Z", GlyphFill.Solid),
            ],
        },
        [SymbolKind.Transformer] = new SymbolGlyph
        {
            Width = 20, Height = 24, Ports = Inline(10),
            Paths =
            [
                new("M -10 0 L -5 0 M 10 0 L 5 0"),
                new("M -5 12 A 3 3 0 0 0 -5 6 A 3 3 0 0 0 -5 0 A 3 3 0 0 0 -5 -6 A 3 3 0 0 0 -5 -12"),
                new("M 5 12 A 3 3 0 0 1 5 6 A 3 3 0 0 1 5 0 A 3 3 0 0 1 5 -6 A 3 3 0 0 1 5 -12"),
            ],
        },
        [SymbolKind.Generator] = new SymbolGlyph
        {
            Width = 32, Height = 32, CanRotate = false, Texts = [new("G", Size: 14)],
            Ports = [new(0, 16, Side.Bottom), new(0, -16, Side.Top), new(-16, 0, Side.Left), new(16, 0, Side.Right)],
            Paths = [new(Circle(16), GlyphFill.Body)],
        },
    };

    /// <summary>
    /// An elbow whose neighbours lie straight ahead of each other. A schematic straightens the
    /// real run, so drawing the bend there would only add a jog; the end ticks still mark it.
    /// </summary>
    internal static readonly SymbolGlyph StraightElbow =
        Line(16, 10, Inline(8), "M -8 0 L 8 0 M -5 -4 L -5 4 M 5 -4 L 5 4");

    private static readonly SymbolGlyph StraightDuctElbow =
        Line(16, 10, Inline(8), "M -8 0 L 8 0");

    private static readonly SymbolGlyph MirroredTakeoff = TakeoffBoot("M -7 10 L -1 4 L -1 -4 L -7 -4 Z");

    /// <summary>
    /// The bent and straight drawings of a built-in elbow, given either one; null for any other
    /// glyph, including a user symbol that replaces the elbow.
    /// </summary>
    internal static (SymbolGlyph Bend, SymbolGlyph Straight)? ElbowForms(SymbolGlyph? glyph)
    {
        if (glyph is null) return null;
        SymbolGlyph pipe = Glyphs[SymbolKind.Elbow], duct = Glyphs[SymbolKind.DuctElbow];
        if (glyph == pipe || glyph == StraightElbow) return (pipe, StraightElbow);
        if (glyph == duct || glyph == StraightDuctElbow) return (duct, StraightDuctElbow);
        return null;
    }

    /// <summary>
    /// The built-in takeoff with its slope on the upper or on the lower side, given either one;
    /// null for any other glyph.
    /// </summary>
    internal static (SymbolGlyph Upper, SymbolGlyph Lower)? TakeoffForms(SymbolGlyph? glyph)
    {
        var upper = Glyphs[SymbolKind.Takeoff];
        return glyph is not null && (glyph == upper || glyph == MirroredTakeoff) ? (upper, MirroredTakeoff) : null;
    }

    /// <summary>The glyph for a kind, or null for <see cref="SymbolKind.Plain"/>.</summary>
    public static SymbolGlyph? Get(SymbolKind kind) => Glyphs.GetValueOrDefault(kind);

    private static GlyphPort[] Inline(double half) =>
        [new(-half, 0, Side.Left), new(half, 0, Side.Right)];

    /// <summary>In-line connection points of a symbol whose left end is the wide one.</summary>
    private static GlyphPort[] Tapered(double half) =>
        [new(-half, 0, Side.Left, Wide: true), new(half, 0, Side.Right, Wide: false)];

    private static SymbolGlyph Line(double w, double h, GlyphPort[] ports, string data) => new()
    {
        Width = w, Height = h, Ports = ports, IsLine = true, HideDefaultLabel = true,
        Paths = [new(data)],
    };

    private static SymbolGlyph Valve(double height, params GlyphPath[] paths) =>
        new() { Width = 24, Height = height, Ports = ValvePorts, Paths = paths };

    private static SymbolGlyph Directional(double w, double h, double half, params GlyphPath[] paths) => new()
    {
        Width = w, Height = h, Paths = paths,
        Ports = [new(-half, 0, Side.Left, PortFlow.In), new(half, 0, Side.Right, PortFlow.Out)],
    };

    /// <summary>A device that breaks the line between two contacts.</summary>
    private static SymbolGlyph Contacts(double height, string blade) => new()
    {
        Width = 18, Height = height, Ports = Inline(9),
        Paths =
        [
            new(blade),
            new("M -9 -1.5 L -6 -1.5 L -6 1.5 L -9 1.5 Z M 6 -1.5 L 9 -1.5 L 9 1.5 L 6 1.5 Z", GlyphFill.Solid),
        ],
    };

    private static SymbolGlyph Instrument(string text) => new()
    {
        Width = 24, Height = 24, Ports = Inline(12), Texts = [new(text)],
        Paths = [new(Circle(12), GlyphFill.Body)],
    };

    /// <summary>A ceiling outlet seen from below, as in SMACNA CAD Standard DS082 and DS087.</summary>
    private static SymbolGlyph Terminal(string diagonals) => new()
    {
        Width = 20, Height = 20, Ports = [new(-10, 0, Side.Left)],
        Paths = [new("M -10 -10 L 10 -10 L 10 10 L -10 10 Z", GlyphFill.Body), new(diagonals)],
    };

    private const string Blade = "M 0 -6 L 0 6";
    private const string OpenBlade = "M 0 -6 L 0 -3 M 0 -1.5 L 0 1.5 M 0 3 L 0 6";

    /// <summary>A short piece of duct with a blade across it and marks above it.</summary>
    private static SymbolGlyph InDuct(string blade, string[] marks, string? solid = null, GlyphText? text = null, double height = 32) => new()
    {
        Width = 24, Height = height, Ports = ValvePorts, Texts = text is { } t ? [t] : [],
        Paths =
        [
            new("M -12 -6 L 12 -6 L 12 6 L -12 6 Z", GlyphFill.Body), new(blade),
            .. marks.Select(m => new GlyphPath(m)),
            .. solid is null ? Array.Empty<GlyphPath>() : [new GlyphPath(solid, GlyphFill.Solid)],
        ],
    };

    private static SymbolGlyph TakeoffBoot(string boot) => new()
    {
        Width = 14, Height = 20, IsLine = true, HideDefaultLabel = true, Ports = Tapered(7),
        Paths = [new(boot, GlyphFill.Body), new("M -1 0 L 7 0")],
    };

    private static SymbolGlyph Equipment(double w, double h, string? text, params string[] details)
    {
        FormattableString box =
            $"M {-w / 2} {-h / 2} L {w / 2} {-h / 2} L {w / 2} {h / 2} L {-w / 2} {h / 2} Z";
        return new SymbolGlyph
        {
            Width = w, Height = h, Texts = text is null ? [] : [new(text)],
            Paths = [new(NumberText.Invariant(box), GlyphFill.Body), .. details.Select(d => new GlyphPath(d))],
        };
    }

    private static string Circle(double r) =>
        NumberText.Invariant($"M {-r} 0 A {r} {r} 0 1 1 {r} 0 A {r} {r} 0 1 1 {-r} 0 Z");
}
