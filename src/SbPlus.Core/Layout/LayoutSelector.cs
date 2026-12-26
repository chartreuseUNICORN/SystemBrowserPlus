using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Settings;

namespace SbPlus.Core.Layout;

/// <summary>
/// Decides which <see cref="LayoutDirection"/> a graph should actually be drawn with.
/// Hydronic piping graphs get the process-loop layout automatically unless the user
/// turned that off (<see cref="DisciplineSettings.AutoProcessLayout"/>).
/// </summary>
public static class LayoutSelector
{
    /// <summary>
    /// Revit <c>MEPSystemClassification</c> names that mark a piping graph as hydronic.
    /// Compared case-insensitively.
    /// </summary>
    public static readonly IReadOnlySet<string> HydronicClassifications =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SupplyHydronic",
            "ReturnHydronic",
            "OtherPipe",
        };

    public static LayoutDirection Resolve(SystemGraph graph, DisciplineSettings settings)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(settings);

        // The riser drawing places symbols itself, so it needs them switched on.
        var canDrawRiser = settings.UseComponentSymbols && IsHydronic(graph) && RiserDiagram.Suits(graph);

        if (!settings.AutoProcessLayout || !IsHydronic(graph))
        {
            return settings.Layout == LayoutDirection.Riser && !canDrawRiser
                ? LayoutDirection.SugiyamaLeftToRight
                : settings.Layout;
        }

        return settings.RiserLayout && canDrawRiser ? LayoutDirection.Riser : LayoutDirection.ProcessLoop;
    }

    private static bool IsHydronic(SystemGraph graph)
    {
        if (graph.Discipline != Discipline.Piping) return false;

        foreach (var classification in graph.Classifications)
        {
            if (classification is not null && HydronicClassifications.Contains(classification))
                return true;
        }

        return false;
    }
}
