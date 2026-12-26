using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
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

    public required SymbolKind Symbol { get; init; }
    public required SnapMode Snap { get; init; }
    public required double RunIn { get; init; }
    public Color Stroke { get; init; }
    public Color Fill { get; init; }
    public double LineWidth { get; init; } = 1.5;

    /// <summary>Clockwise quarter turns, as seen on screen.</summary>
    public int QuarterTurns { get; internal set; }

    /// <summary>Where the label sits relative to the symbol.</summary>
    public Side LabelSide { get; internal set; } = Side.Bottom;

    /// <summary>Whether the label is shown beside the symbol (plain nodes label themselves).</summary>
    public bool ShowLabel { get; init; }

    /// <summary>Measured size of the label at the last layout.</summary>
    public double LabelWidth { get; internal set; }
    public double LabelHeight { get; internal set; }

    public double DrawnWidth => Glyph is null ? 0 : QuarterTurns % 2 == 0 ? Glyph.Width : Glyph.Height;
    public double DrawnHeight => Glyph is null ? 0 : QuarterTurns % 2 == 0 ? Glyph.Height : Glyph.Width;

    /// <summary>Label centre relative to the symbol centre, Y down.</summary>
    public (double X, double Y) LabelOffset => LabelSide switch
    {
        Side.Top => (0, -(DrawnHeight + LabelHeight) / 2 - LabelGap),
        Side.Left => (-(DrawnWidth + LabelWidth) / 2 - LabelGap, 0),
        Side.Right => ((DrawnWidth + LabelWidth) / 2 + LabelGap, 0),
        _ => (0, (DrawnHeight + LabelHeight) / 2 + LabelGap),
    };

    internal const double LabelGap = 3;

    public static SymbolPlacement? Of(Node node) => node.UserData as SymbolPlacement;
}
