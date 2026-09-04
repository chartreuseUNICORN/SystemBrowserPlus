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
}
