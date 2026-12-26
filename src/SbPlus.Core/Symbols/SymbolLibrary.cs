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
        [SymbolKind.Union] = Line(16, 10, Inline(8), "M -8 0 L 8 0 M -1.5 -5 L -1.5 5 M 1.5 -5 L 1.5 5"),
        [SymbolKind.Cap] = Line(12, 12, [new(-6, 0, Side.Left)], "M -6 0 L 0 0 M 0 -6 A 6 6 0 0 1 0 6 Z"),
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
        [SymbolKind.Strainer] = Valve(26,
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
        [SymbolKind.VavBox] = Equipment(44, 28, "VAV", "M -18 10 L -10 -10"),

        // Duct fittings leave out the flange ticks, which are a piping convention.
        [SymbolKind.DuctElbow] = Line(16, 16,
            [new(-8, 0, Side.Left), new(0, 8, Side.Bottom)], "M -8 0 L -4 0 A 4 4 0 0 1 0 4 L 0 8"),
        [SymbolKind.DuctTee] = Line(16, 16,
            [new(-8, 0, Side.Left), new(8, 0, Side.Right), new(0, 8, Side.Bottom)], "M -8 0 L 8 0 M 0 0 L 0 8"),
        [SymbolKind.DuctCross] = Line(16, 16,
            [new(-8, 0, Side.Left), new(8, 0, Side.Right), new(0, 8, Side.Bottom), new(0, -8, Side.Top)],
            "M -8 0 L 8 0 M 0 -8 L 0 8"),
        [SymbolKind.DuctUnion] = Line(16, 10, Inline(8), "M -8 0 L 8 0 M 0 -5 L 0 5"),
        [SymbolKind.DuctCap] = new SymbolGlyph
        {
            Width = 8, Height = 14, IsLine = true, HideDefaultLabel = true,
            Paths = [new("M -4 0 L 2 0"), new("M 2 -7 L 4 -7 L 4 7 L 2 7 Z", GlyphFill.Solid)],
            Ports = [new(-4, 0, Side.Left)],
        },
        [SymbolKind.Takeoff] = new SymbolGlyph
        {
            Width = 14, Height = 14, IsLine = true, HideDefaultLabel = true,
            Paths = [new("M -7 -7 L -1 -3 L -1 3 L -7 7 Z", GlyphFill.Body), new("M -1 0 L 7 0")],
            Ports = Tapered(7),
        },
        [SymbolKind.Damper] = Valve(18,
            new GlyphPath("M -12 -9 L 12 -9 L 12 9 L -12 9 Z", GlyphFill.Body),
            new GlyphPath("M -8 -5 L -8 5 L 8 -5 L 8 5 Z")),
        [SymbolKind.FireDamper] = Valve(18,
            new GlyphPath("M -12 -9 L 12 -9 L 12 9 L -12 9 Z", GlyphFill.Body),
            new GlyphPath("M -2.5 -9 L 2.5 -9 L 2.5 9 L -2.5 9 Z", GlyphFill.Solid)),
        [SymbolKind.SupplyDiffuser] = Terminal(new GlyphPath("M -10 0 L 10 -11 L 10 11 Z", GlyphFill.Body)),
        [SymbolKind.ReturnGrille] = Terminal(
            new GlyphPath("M -10 0 L 10 -11 L 10 11 Z", GlyphFill.Body),
            new GlyphPath("M 0 -5.5 L 0 5.5 M 5 -8.2 L 5 8.2")),
        [SymbolKind.Sprinkler] = new SymbolGlyph
        {
            Width = 16, Height = 16, Ports = [new(-8, 0, Side.Left)],
            Paths = [new(Circle(8), GlyphFill.Body), new(Circle(2.5), GlyphFill.Solid)],
        },
    };

    /// <summary>
    /// An elbow whose neighbours lie straight ahead of each other. A schematic straightens the
    /// real run, so drawing the bend there would only add a jog; the end ticks still mark it.
    /// </summary>
    internal static readonly SymbolGlyph StraightElbow =
        Line(16, 10, Inline(8), "M -8 0 L 8 0 M -5 -4 L -5 4 M 5 -4 L 5 4");

    private static readonly SymbolGlyph StraightDuctElbow =
        Line(16, 10, Inline(8), "M -8 0 L 8 0 M -3 4 L 3 -4");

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

    private static SymbolGlyph Instrument(string text) => new()
    {
        Width = 24, Height = 24, Ports = Inline(12), Texts = [new(text)],
        Paths = [new(Circle(12), GlyphFill.Body)],
    };

    private static SymbolGlyph Terminal(params GlyphPath[] paths) =>
        new() { Width = 20, Height = 22, Ports = [new(-10, 0, Side.Left)], Paths = paths };

    private static SymbolGlyph Equipment(double w, double h, string? text, params string[] details)
    {
        FormattableString box =
            $"M {-w / 2} {-h / 2} L {w / 2} {-h / 2} L {w / 2} {h / 2} L {-w / 2} {h / 2} Z";
        return new SymbolGlyph
        {
            Width = w, Height = h, Texts = text is null ? [] : [new(text)],
            Paths = [new(FormattableString.Invariant(box), GlyphFill.Body), .. details.Select(d => new GlyphPath(d))],
        };
    }

    private static string Circle(double r) =>
        FormattableString.Invariant($"M {-r} 0 A {r} {r} 0 1 1 {r} 0 A {r} {r} 0 1 1 {-r} 0 Z");
}
