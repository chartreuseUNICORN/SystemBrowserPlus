using SbPlus.Core.Model;

namespace SbPlus.Core.Settings;

public sealed record UserSettings
{
    public ColorSchemeMode ColorScheme { get; init; } = ColorSchemeMode.InheritFromRevit;
    public Dictionary<Discipline, DisciplineSettings> Disciplines { get; init => field = value ?? new(); } = new();

    /// <summary>Folder holding the user's symbol files; null means the per-user default.</summary>
    public string? SymbolFolder { get; init; }

    /// <summary>
    /// Experimental: a symbol that a family carries itself goes before the symbol folder. See
    /// <see cref="Symbols.FamilySymbol"/>. Nothing reads this yet.
    /// </summary>
    public bool UseFamilySymbols { get; init; }

    public DisciplineSettings GetDiscipline(Discipline d) =>
        Disciplines.GetValueOrDefault(d) ?? new DisciplineSettings();
}
