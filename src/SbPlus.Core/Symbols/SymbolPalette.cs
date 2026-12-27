using SbPlus.Core.Layout;
using SbPlus.Core.Model;

namespace SbPlus.Core.Symbols;

/// <summary>
/// The colours of equipment symbols. They follow from the symbol alone, because the role of a
/// component is only known on piping: an air handler would change colour between drawings.
/// </summary>
internal static class SymbolPalette
{
    /// <summary>The colours for a symbol, or null when it has none of its own.</summary>
    public static (SymbolColor Fill, SymbolColor Outline)? For(string symbol)
    {
        // Pale, because ratings and names are read on top of it.
        if (symbol is nameof(SymbolKind.Switchboard) or nameof(SymbolKind.TransferSwitch) or nameof(SymbolKind.Transformer)
            or nameof(SymbolKind.DisconnectSwitch) or nameof(SymbolKind.CircuitBreaker) or nameof(SymbolKind.CircuitBreakerSquare)
            or nameof(SymbolKind.Generator) or nameof(SymbolKind.Lugs))
            return (new SymbolColor(240, 246, 251), NodeSymbolCatalog.Get(NodeKind.Panel).OutlineColor);

        var role = symbol switch
        {
            nameof(SymbolKind.Chiller) or nameof(SymbolKind.Boiler) or nameof(SymbolKind.CoolingTower)
                or nameof(SymbolKind.HeatExchanger) => NodeRole.HeatTransfer,
            nameof(SymbolKind.Pump) => NodeRole.Pump,
            nameof(SymbolKind.AirHandler) or nameof(SymbolKind.VavBox) or nameof(SymbolKind.Coil) => NodeRole.Load,
            _ => NodeRole.None,
        };
        return NodeSymbolCatalog.GetRoleOverride(role) is { } colors ? (colors.FillColor, colors.OutlineColor) : null;
    }
}
