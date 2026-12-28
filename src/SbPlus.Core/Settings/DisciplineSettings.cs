namespace SbPlus.Core.Settings;

public sealed record DisciplineSettings
{
    public LayoutDirection Layout { get; init; } = LayoutDirection.SugiyamaLeftToRight;
    public Dictionary<string, CategorySymbolConfig> CategoryOverrides { get; init => field = value ?? new(); } = new();

    /// <summary>
    /// When true and the graph is hydronic, the layout adapter picks the riser drawing or
    /// <see cref="LayoutDirection.ProcessLoop"/> automatically (see <see cref="RiserLayout"/>).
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
    /// <see cref="LayoutDirection.ProcessLoop"/>. Also switches the riser drawing of plumbing, vent
    /// and fire protection systems, which does not depend on <see cref="AutoProcessLayout"/> and
    /// gives way to <see cref="Layout"/>.
    /// </summary>
    public bool RiserLayout { get; init; } = true;

    /// <summary>
    /// When true, duct systems are drawn with the straight duct in line and branches turning off it;
    /// when false they use <see cref="Layout"/> alone. Needs <see cref="UseComponentSymbols"/>.
    /// </summary>
    public bool StraightDucts { get; init; } = true;

    /// <summary>Riser drawing: a vertical run at equipment is drawn once it is longer than this, in feet.</summary>
    public double RiserMinDrop { get; init; } = 3;

    /// <summary>
    /// Riser drawing: header branches whose lengths differ by no more than this percentage are
    /// drawn as an even split.
    /// </summary>
    public double RiserEqualLengthPercent { get; init; } = 10;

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
    public List<ComponentRule> ComponentRules { get; init => field = value ?? []; } = [];

    /// <summary>
    /// Fittings that stay visible where fittings are folded into lines, even without a symbol from the user:
    /// Revit part types, parts of a family or type name, or "Trap", "Cleanout" and "Union". Null means the
    /// default list (see <see cref="SbPlus.Core.Layout.ShownFittings"/>); an empty list folds them all.
    /// </summary>
    public List<string>? ShownFittings { get; init; }

    public OneLineSettings OneLine { get; init => field = value ?? new(); } = new();
}
