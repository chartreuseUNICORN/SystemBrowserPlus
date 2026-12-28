using System.Globalization;
using SbPlus.Core.Serialization;

namespace SbPlus.Core.Symbols;

/// <summary>A side of a symbol as seen on screen.</summary>
public enum Side { Right, Bottom, Left, Top }

/// <summary>What a connection point is for; drives which way directional symbols point.</summary>
public enum PortFlow { Any, In, Out }

public enum GlyphFill
{
    /// <summary>Stroke only.</summary>
    None,
    /// <summary>Filled with the component's fill colour.</summary>
    Body,
    /// <summary>Filled with the stroke colour.</summary>
    Solid,
}

/// <summary>
/// One path of a symbol. <see cref="Data"/> uses only the M/L/A/Z commands that SVG and WPF's
/// <c>Geometry.Parse</c> read identically, so the pane and the export share one definition.
/// </summary>
/// <param name="X">Offset of the path, so symbols can be assembled without rewriting path data.</param>
/// <param name="Y">Offset of the path, Y down.</param>
public readonly record struct GlyphPath(string Data, GlyphFill Fill = GlyphFill.None, double X = 0, double Y = 0);

/// <summary>
/// Upright text centred on a point of the symbol. <see cref="Format"/> uses the label syntax:
/// <c>{Parameter}</c> for a Revit parameter, <c>[Name]</c> for a node property.
/// </summary>
public readonly record struct GlyphText(string Format, double X = 0, double Y = 0, double Size = 10);

/// <summary>A picture inside a symbol, centred on (X, Y).</summary>
/// <param name="File">Full path of the picture, or null to use the component's Revit type image.</param>
/// <param name="Recolor">Whether the picture is a stencil: what is not transparent is drawn in the stroke colour.</param>
public readonly record struct GlyphImage(string? File, double Width, double Height, double X = 0, double Y = 0, bool Recolor = false);

/// <summary>A connection point, in the symbol's unrotated coordinates.</summary>
/// <param name="Wide">
/// Which end of the fitting this is: true for the larger end of a transition or the duct side of
/// a takeoff, false for the other end, null when the ends are alike.
/// </param>
/// <param name="System">Revit classification a line must have to use it, such as "SupplyHydronic"; null for any.</param>
public readonly record struct GlyphPort(
    double X, double Y, Side Side, PortFlow Flow = PortFlow.Any, string? Name = null, bool? Wide = null, string? System = null);

/// <summary>
/// A symbol centred on (0, 0) with Y pointing DOWN (screen/SVG/WPF convention; MSAGL geometry
/// is Y-up, and <see cref="SchematicLayoutEngine"/> is the only place that converts).
/// The glyph is read per node, from <see cref="SymbolPlacement"/>, so a symbol whose size, contents
/// or connection points depend on what is connected can be built for one node at a time.
/// </summary>
public sealed record SymbolGlyph
{
    public required double Width { get; init; }
    public required double Height { get; init; }
    public required IReadOnlyList<GlyphPath> Paths { get; init; }

    /// <summary>Fixed connection points. Empty means lines share out the sides evenly.</summary>
    public IReadOnlyList<GlyphPort> Ports { get; init; } = [];

    public IReadOnlyList<GlyphText> Texts { get; init; } = [];

    public IReadOnlyList<GlyphImage> Images { get; init; } = [];

    /// <summary>Named points that are not connections, used to line pieces up in <see cref="GlyphAssembly"/>.</summary>
    public IReadOnlyDictionary<string, (double X, double Y)> Anchors { get; init; } =
        new Dictionary<string, (double X, double Y)>();

    /// <summary>True for symbols that are part of the line and so take the line's colour.</summary>
    public bool IsLine { get; init; }

    /// <summary>True when the default label is left out; a user label pattern still shows.</summary>
    public bool HideDefaultLabel { get; init; }

    /// <summary>False for symbols that must stay upright even though they have fixed connection points.</summary>
    public bool CanRotate { get; init; } = true;

    /// <summary>
    /// Whether each connection point takes a single line. Lines that find none free then end on the
    /// outline; otherwise lines share points.
    /// </summary>
    public bool OneLinePerPort { get; init; }

    /// <summary>
    /// Shape that lines run up to where no connection point takes them, as path data. Null uses the
    /// paths and pictures. A picture with a transparent background needs it, because Core cannot read pictures.
    /// </summary>
    public string? Outline { get; init; }

    /// <summary>The symbol's own colours, "#RRGGBB"; null follows the component.</summary>
    public string? OutlineColor { get; init; }
    public string? FillColor { get; init; }

    /// <summary>Only a symbol with fixed connection points has a reason to turn.</summary>
    internal bool Rotates => CanRotate && Ports.Count > 0;

    /// <summary>
    /// The symbol a quarter turn clockwise, as a symbol of its own, for use as a piece of another one.
    /// Texts and pictures move along but stay upright.
    /// </summary>
    internal SymbolGlyph QuarterTurned() => this with
    {
        Width = Height,
        Height = Width,
        Paths = Paths.Select(p => new GlyphPath(TurnData(p.Data), p.Fill, 0 - p.Y, p.X)).ToList(),
        Ports = Ports.Select(p => p with { X = 0 - p.Y, Y = p.X, Side = (Side)(((int)p.Side + 1) % 4) }).ToList(),
        Texts = Texts.Select(t => t with { X = 0 - t.Y, Y = t.X }).ToList(),
        Images = Images.Select(i => i with { X = 0 - i.Y, Y = i.X }).ToList(),
        Outline = Outline is null ? null : TurnData(Outline),
        Anchors = Anchors.ToDictionary(a => a.Key, a => (0 - a.Value.Y, a.Value.X)),
    };

    private static string TurnData(string data)
    {
        var words = data.Split(new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var result = new List<string>(words.Length);
        for (var i = 0; i < words.Length; i++)
        {
            result.Add(words[i]);
            if (words[i] == "A")
            {
                // The radii stay with the ellipse, which turns; which way the arc bends does not change.
                result.Add(words[i + 1]);
                result.Add(words[i + 2]);
                result.Add(NumberText.Invariant($"{Number(words[i + 3]) + 90}"));
                result.Add(words[i + 4]);
                result.Add(words[i + 5]);
                i += 5;
            }

            if (words[i] == "Z") continue;
            result.Add(NumberText.Invariant($"{0 - Number(words[i + 2])}")); // a minus sign alone would give "-0"
            result.Add(words[i + 1]);
            i += 2;
        }

        return string.Join(" ", result);

        static double Number(string word) => double.Parse(word, CultureInfo.InvariantCulture);
    }
}
