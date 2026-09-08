namespace SbPlus.Core.Layout;

public readonly record struct SymbolColor(byte R, byte G, byte B, byte A = 255)
{
    public static readonly SymbolColor Black = new(0, 0, 0);
    public static readonly SymbolColor White = new(255, 255, 255);
    public static readonly SymbolColor Gray = new(180, 180, 180);
    public static readonly SymbolColor DarkGray = new(150, 150, 150);
}

public enum SymbolShape { Box, Diamond, Circle, DoubleCircle, RoundedBox, Ellipse }

public enum PortPlacement { Auto, Center, Cardinal }

public sealed record LabelDef
{
    public string Format { get; init; } = "[Name]";
    public string? FallbackFormat { get; init; }
    public double FontSize { get; init; } = 12;
    public bool Visible { get; init; } = true;
    public int MaxLength { get; init; } = 40;
}

/// <summary>
/// Shape/colour layer contributed by a <see cref="Model.NodeRole"/>, applied over the
/// kind default and under any category override.
/// </summary>
public readonly record struct RoleSymbolOverride(
    SymbolShape Shape, SymbolColor FillColor, SymbolColor OutlineColor);

public sealed record NodeSymbolConfig
{
    public required SymbolShape Shape { get; init; }
    public SymbolColor FillColor { get; init; } = SymbolColor.White;
    public SymbolColor OutlineColor { get; init; } = SymbolColor.Black;
    public int LabelMargin { get; init; } = 5;
    public PortPlacement Ports { get; init; } = PortPlacement.Auto;
    public LabelDef Label { get; init; } = new();

    /// <summary>When true the node is drawn as a bare symbol: label overrides are ignored and the label stays hidden.</summary>
    public bool SymbolOnly { get; init; } = false;
}
