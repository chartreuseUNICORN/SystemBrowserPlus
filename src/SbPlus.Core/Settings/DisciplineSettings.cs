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

    /// <summary>
    /// When true, chains of two-connector pipe/duct segments and fittings are collapsed
    /// into single edges before layout (P&amp;ID conductor abstraction); the collapsed
    /// elements ride along as the edge's <c>InlineComponents</c>.
    /// </summary>
    public bool CompactLayout { get; init; } = false;

    public OneLineSettings OneLine { get; init; } = new();
}
