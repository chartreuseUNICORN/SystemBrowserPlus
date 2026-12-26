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

    /// <summary>
    /// When true, automatic hydronic layout draws a riser diagram; when false it uses
    /// <see cref="LayoutDirection.ProcessLoop"/>.
    /// </summary>
    public bool RiserLayout { get; init; } = true;

    /// <summary>
    /// When true, components are drawn as schematic symbols and lines are routed to their
    /// connection points; when false the graph keeps the plain labelled nodes.
    /// </summary>
    public bool UseComponentSymbols { get; init; } = true;

    /// <summary>Where lines meet components, unless a <see cref="ComponentRules"/> entry says otherwise.</summary>
    public SnapMode Snap { get; init; } = SnapMode.ConnectionPoints;

    /// <summary>Length of the straight approach into a connection point, in diagram units.</summary>
    public double RunInLength { get; init; } = 14;

    /// <summary>Per-component symbol, snap and run-in rules; earlier rules win.</summary>
    public List<ComponentRule> ComponentRules { get; init; } = [];
}
