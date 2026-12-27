namespace SbPlus.Core.Settings;

public enum LayoutDirection
{
    SugiyamaLeftToRight,
    SugiyamaTopToBottom,

    /// <summary>
    /// Sugiyama left-to-right with layer constraints for process/hydronic loops:
    /// heat-transfer equipment first, pumps next, rectilinear edges.
    /// </summary>
    ProcessLoop,

    /// <summary>
    /// Plant at the bottom, loads on their own floors, supply and return risers side by side.
    /// Hydronic graphs only, and only with component symbols on; see <c>SbPlus.Core.Riser</c>.
    /// </summary>
    Riser,

    /// <summary>
    /// Every component on the row of its own level, risers as vertical columns. Chosen automatically
    /// for plumbing, vent and fire protection graphs, and never offered as a choice; see
    /// <see cref="SbPlus.Core.Layout.Constructive.PlumbingRiserLayout"/>.
    /// </summary>
    PlumbingRiser,

    /// <summary>
    /// Every board centred over what it feeds, circuits left to right by number. Chosen automatically
    /// for electrical graphs (<see cref="OneLineSettings.ArrangeByCircuit"/>), and never offered as a
    /// choice; see <see cref="SbPlus.Core.Layout.Constructive.OneLineLayout"/>.
    /// </summary>
    ElectricalOneLine,

    /// <summary>
    /// Straight duct stays in line and branches turn off square. Chosen automatically for duct
    /// graphs, and never offered as a choice; see <see cref="SbPlus.Core.Layout.Constructive.DuctTreeLayout"/>.
    /// </summary>
    DuctTree,
}
