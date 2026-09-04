namespace SbPlus.Core.Settings;

public sealed record DisciplineSettings
{
    public LayoutDirection Layout { get; init; } = LayoutDirection.SugiyamaLeftToRight;
    public Dictionary<string, CategorySymbolConfig> CategoryOverrides { get; init; } = new();

    /// <summary>
    /// When true and the graph is hydronic, the layout adapter picks
    /// <see cref="LayoutDirection.ProcessLoop"/> automatically.
    /// </summary>
    public bool AutoProcessLayout { get; init; } = true;
}
