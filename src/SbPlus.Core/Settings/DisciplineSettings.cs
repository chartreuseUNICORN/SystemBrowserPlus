namespace SbPlus.Core.Settings;

public sealed record DisciplineSettings
{
    public LayoutDirection Layout { get; init; } = LayoutDirection.SugiyamaLeftToRight;
    public Dictionary<string, CategorySymbolConfig> CategoryOverrides { get; init; } = new();
}
