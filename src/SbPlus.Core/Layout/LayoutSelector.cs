using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Settings;

namespace SbPlus.Core.Layout;

/// <summary>
/// Decides which <see cref="LayoutDirection"/> a graph should actually be drawn with.
/// Hydronic piping graphs get the process-loop layout automatically unless the user
/// turned that off (<see cref="DisciplineSettings.AutoProcessLayout"/>). Plumbing, vent and fire
/// protection graphs that know their levels get a riser drawing of their own, electrical graphs a
/// one-line arranged by circuit number, and ducts a layout that keeps the straight duct in line.
/// </summary>
public static class LayoutSelector
{
    /// <summary>
    /// Revit <c>MEPSystemClassification</c> names that mark a piping graph as hydronic.
    /// Compared case-insensitively.
    /// </summary>
    public static readonly IReadOnlyCollection<string> HydronicClassifications =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SupplyHydronic",
            "ReturnHydronic",
            "OtherPipe",
        };

    /// <summary>
    /// How the <c>MEPSystemClassification</c> names of the systems that <see cref="LayoutDirection.PlumbingRiser"/>
    /// draws begin. Compared case-insensitively, so every kind of fire protection is covered.
    /// </summary>
    public static readonly IReadOnlyList<string> PlumbingClassificationPrefixes =
        ["Domestic", "Sanitary", "Vent", "FireProtect"];

    public static LayoutDirection Resolve(SystemGraph graph, DisciplineSettings settings)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.RiserLayout && settings.UseComponentSymbols && SuitsPlumbingRiser(graph))
            return LayoutDirection.PlumbingRiser;

        if (settings.OneLine.ArrangeByCircuit && settings.UseComponentSymbols
            && graph.Discipline == Discipline.Electrical
            && (graph.Edges.Count > 0 || graph.Nodes.Any(n => n.Kind == NodeKind.Panel)))
            return LayoutDirection.ElectricalOneLine;

        if (settings.StraightDucts && settings.UseComponentSymbols && graph.Discipline == Discipline.Duct)
            return LayoutDirection.DuctTree;

        // The riser drawing places symbols itself, so it needs them switched on.
        var canDrawRiser = settings.UseComponentSymbols && IsHydronic(graph) && RiserDiagram.Suits(graph);

        if (!settings.AutoProcessLayout || !IsHydronic(graph))
        {
            return settings.Layout is LayoutDirection.PlumbingRiser or LayoutDirection.ElectricalOneLine or LayoutDirection.DuctTree
                || (settings.Layout == LayoutDirection.Riser && !canDrawRiser)
                ? LayoutDirection.SugiyamaLeftToRight
                : settings.Layout;
        }

        return settings.RiserLayout && canDrawRiser ? LayoutDirection.Riser : LayoutDirection.ProcessLoop;
    }

    /// <summary>
    /// Whether levels say enough about a plumbing graph to draw it by floor: with one level it is a
    /// plan, and with most nodes on no level it would be a few of them on a grid and a heap beside it.
    /// Hydronic graphs never qualify, whatever else was merged into them.
    /// </summary>
    private static bool SuitsPlumbingRiser(SystemGraph graph)
    {
        if (graph.Discipline != Discipline.Piping || IsHydronic(graph)) return false;
        if (graph.Levels.Count < 2 || graph.Nodes.Count == 0) return false;

        var isPlumbing = graph.Classifications.Any(c => c is not null
            && PlumbingClassificationPrefixes.Any(p => c.StartsWith(p, StringComparison.OrdinalIgnoreCase)));

        return isPlumbing
            && graph.Nodes.Count(n => PipeData.Number(n.Metadata, PipeData.LevelElevation) is not null) * 2 >= graph.Nodes.Count;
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
