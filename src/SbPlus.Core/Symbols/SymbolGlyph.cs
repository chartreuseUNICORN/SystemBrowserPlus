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
public readonly record struct GlyphImage(string? File, double Width, double Height, double X = 0, double Y = 0);

/// <summary>A connection point, in the symbol's unrotated coordinates.</summary>
/// <param name="Wide">
/// Which end of the fitting this is: true for the larger end of a transition or the duct side of
/// a takeoff, false for the other end, null when the ends are alike.
/// </param>
public readonly record struct GlyphPort(double X, double Y, Side Side, PortFlow Flow = PortFlow.Any, string? Name = null, bool? Wide = null);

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

    /// <summary>Only a symbol with fixed connection points has a reason to turn.</summary>
    internal bool Rotates => CanRotate && Ports.Count > 0;
}
