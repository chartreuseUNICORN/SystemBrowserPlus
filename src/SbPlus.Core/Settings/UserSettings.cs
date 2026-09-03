using SbPlus.Core.Model;

namespace SbPlus.Core.Settings;

public sealed record UserSettings
{
    public ColorSchemeMode ColorScheme { get; init; } = ColorSchemeMode.InheritFromRevit;
    public Dictionary<Discipline, DisciplineSettings> Disciplines { get; init; } = new();

    public DisciplineSettings GetDiscipline(Discipline d) =>
        Disciplines.GetValueOrDefault(d) ?? new DisciplineSettings();
}
