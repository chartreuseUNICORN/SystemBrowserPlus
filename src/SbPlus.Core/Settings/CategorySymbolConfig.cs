using SbPlus.Core.Layout;

namespace SbPlus.Core.Settings;

public sealed record CategorySymbolConfig
{
    public SymbolShape? Shape { get; init; }
    public SymbolColor? FillColor { get; init; }
    public SymbolColor? OutlineColor { get; init; }
    public string? LabelFormat { get; init; }
    public string? LabelFallbackFormat { get; init; }
    public string? InspectFormat { get; init; }
}
