using SbPlus.Core.Symbols;

namespace SbPlus.Core.Settings;

/// <summary>
/// One user rule: components whose category, family, type name or part type contains
/// <see cref="Match"/> (case-insensitive) take the values set here. Null values fall through
/// to the next matching rule, then to the discipline settings and the built-in symbol map.
/// </summary>
public sealed record ComponentRule
{
    public string Match { get; init => field = value ?? ""; } = "";
    /// <summary>A <see cref="SymbolKind"/> name or the name of a symbol file.</summary>
    public string? Symbol { get; init; }
    public SnapMode? Snap { get; init; }
    public double? RunIn { get; init; }
}
