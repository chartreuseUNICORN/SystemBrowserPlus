using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;

namespace SbPlus.Core.Symbols;

/// <summary>
/// The drawing state of one component, stored on <c>Node.UserData</c>. The composer fills in
/// what is drawn; <see cref="SchematicLayoutEngine"/> fills in rotation and label side.
/// </summary>
public sealed class SymbolPlacement
{
    /// <summary>Null when the node keeps its plain labelled box.</summary>
    public SymbolGlyph? Glyph { get; internal set; }

    /// <summary>The component drawn here.</summary>
    internal SysNode? Component { get; init; }

    public required string Symbol { get; init; }
    public required SnapMode Snap { get; init; }
    public required double RunIn { get; init; }
    /// <summary>The symbol's texts with parameters filled in, in <see cref="SymbolGlyph.Texts"/> order.</summary>
    public IReadOnlyList<string> Texts { get; internal set; } = [];

    /// <summary>Picture file of the component's Revit type image, when it has one.</summary>
    public string? TypeImage { get; init; }

    /// <summary>Connector at the wide end of a transition or takeoff, when known.</summary>
    public int? WideConnector { get; init; }

    /// <summary>Which connector of the component goes to which connection point, when the user said so.</summary>
    internal FamilyLink? Link { get; init; }

    /// <summary>
    /// Whether the symbol shows which way the water runs: its connection points say so, or the built-in
    /// symbol of the same component or name does. A symbol file may leave the direction out, and is then
    /// drawn like the built-in one, with the inlet on the left.
    /// </summary>
    internal bool HasDirection => _hasDirection ??= ShowsFlow(Glyph)
        || (Component is not null && (Component.Role == NodeRole.Pump || ShowsFlow(SymbolLibrary.Get(SymbolResolver.BuiltIn(Component)))))
        || (Enum.TryParse<SymbolKind>(Symbol, ignoreCase: true, out var kind) && ShowsFlow(SymbolLibrary.Get(kind)));

    private bool? _hasDirection;

    private static bool ShowsFlow(SymbolGlyph? glyph) => glyph?.Ports.Any(p => p.Flow != PortFlow.Any) == true;

    /// <summary>What <see cref="Glyph"/> is drawn from, for an electrical board; it changes with the layout.</summary>
    internal Switchboard? Board { get; init; }

    /// <summary>Where the label goes when the symbol has a place for it inside, relative to its centre, Y down.</summary>
    internal (double X, double Y)? LabelInside { get; private set; }

    /// <summary>Draws the board with its ways at these distances from its centre.</summary>
    internal void ArrangeBoard(IReadOnlyDictionary<string, double> ways) => (Glyph, LabelInside) = Board!.Draw(ways);

    public Color Stroke { get; init; }
    public Color Fill { get; init; }
    public double LineWidth { get; init; } = 1.5;

    /// <summary>Clockwise quarter turns, as seen on screen.</summary>
    public int QuarterTurns { get; internal set; }

    /// <summary>Where the label sits relative to the symbol.</summary>
    public Side LabelSide { get; internal set; } = Side.Bottom;

    /// <summary>Extra distance to a label below the symbol, for lines that pass between the two.</summary>
    internal double LabelDrop { get; set; }

    /// <summary>The label the component shows when that is not the one of its kind, as on the box of an unknown junction.</summary>
    public LabelDef? OwnLabel { get; init; }

    /// <summary>Whether the label is shown beside the symbol (plain nodes label themselves).</summary>
    public bool ShowLabel { get; init; }

    /// <summary>Measured size of the label at the last layout.</summary>
    public double LabelWidth { get; internal set; }
    public double LabelHeight { get; internal set; }

    public double DrawnWidth => Glyph is null ? 0 : QuarterTurns % 2 == 0 ? Glyph.Width : Glyph.Height;
    public double DrawnHeight => Glyph is null ? 0 : QuarterTurns % 2 == 0 ? Glyph.Height : Glyph.Width;

    /// <summary>Label centre relative to the symbol centre, Y down.</summary>
    public (double X, double Y) LabelOffset => LabelInside ?? LabelSide switch
    {
        Side.Top => (0, -(DrawnHeight + LabelHeight) / 2 - LabelGap),
        Side.Left => (-(DrawnWidth + LabelWidth) / 2 - LabelGap, 0),
        Side.Right => ((DrawnWidth + LabelWidth) / 2 + LabelGap, 0),
        _ => (0, (DrawnHeight + LabelHeight) / 2 + LabelGap + LabelDrop),
    };

    internal const double LabelGap = 3;

    /// <summary>A point of the symbol after rotation, relative to its centre, Y down.</summary>
    public (double X, double Y) Rotated(double x, double y)
    {
        for (var i = 0; i < QuarterTurns; i++)
            (x, y) = (-y, x);
        return (x, y);
    }

    /// <summary>
    /// Fills the text slots from current parameter values and reports whether anything changed.
    /// The symbol's size does not depend on them, so a change needs no new layout.
    /// </summary>
    /// <param name="markMissing">Show a marker for unknown parameters rather than leaving the slot blank.</param>
    public bool UpdateTexts(SysNode node, bool markMissing)
    {
        if (Glyph is null || Glyph.Texts.Count == 0) return false;
        var texts = Glyph.Texts.Select(t =>
        {
            if (!markMissing && LabelResolver.ExtractParameterNames(t.Format).Any(p => !node.Metadata.ContainsKey(p)))
                return "";
            // An unset parameter leaves the slot blank instead of showing the element id.
            return LabelResolver.Resolve(node, new LabelDef { Format = t.Format, FallbackFormat = " " }).Trim();
        }).ToList();
        if (texts.SequenceEqual(Texts)) return false;
        Texts = texts;
        return true;
    }

    public static SymbolPlacement? Of(Node node) => node.UserData as SymbolPlacement;
}
