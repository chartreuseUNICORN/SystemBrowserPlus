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
}
