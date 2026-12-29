using SbPlus.Core.Layout;
using SbPlus.Core.Model;

namespace SbPlus.Core.Editing;

/// <summary>Where along a run the user pointed.</summary>
public abstract record DropPoint
{
    private DropPoint() { }

    /// <summary>A fraction of the run's real length, from <see cref="ConductorRun.FromId"/>.</summary>
    public sealed record Fraction(double Value) : DropPoint;

    /// <summary>Between the middle of one entry of <see cref="ConductorRun.NodeIds"/> and the middle of
    /// the next. The first and last entries count as the ends of the run, not as their own middle.
    /// <paramref name="Along"/> is 0 at the first of the two and 1 at the second.</summary>
    public sealed record BetweenNodes(int Index, double Along) : DropPoint;

    /// <summary>The middle of one entry of <see cref="ConductorRun.NodeIds"/>.</summary>
    public sealed record MiddleOfNode(int Index) : DropPoint;
}

public sealed record DropCandidate(ConductorRun Run, DropPoint At);

/// <summary>Works out which physical run, and where on it, a drop in the schematic refers to.</summary>
public static class DropResolver
{
    /// <summary>
    /// Candidates for a drop on a drawn edge. Pass the ids in drawn order and
    /// <paramref name="fraction"/> measured the same way. More than one candidate means the drawn
    /// edge stands for parallel runs; none means there is no modeled pipe behind it.
    /// </summary>
    public static IReadOnlyList<DropCandidate> OnEdge(
        SystemGraph source, SystemGraph displayed, string drawnFromId, string drawnToId, double fraction)
    {
        var folded = displayed.Edges.Any(e =>
            ((e.SourceId == drawnFromId && e.TargetId == drawnToId)
                || (e.SourceId == drawnToId && e.TargetId == drawnFromId))
            && e.Metadata.TryGetValue("Compact", out var compact) && compact is true);

        if (folded)
        {
            return RunResolver.BetweenAnchors(source, drawnFromId, drawnToId)
                .Select(run => new DropCandidate(run, new DropPoint.Fraction(fraction)))
                .ToList();
        }

        if (RunResolver.Containing(source, drawnFromId, drawnToId) is not { } containing)
            return [];

        // Between two anchors the edge IS the run (two taps of one pipe, say). Otherwise both ends are
        // elements drawn as nodes, and the line between them runs from the one's middle to the other's.
        return containing.NodeIds.Count == 2
            ? [new DropCandidate(containing, new DropPoint.Fraction(fraction))]
            : [new DropCandidate(containing, new DropPoint.BetweenNodes(JointIndex(containing, drawnFromId, drawnToId), fraction))];
    }

    /// <summary>The run through a pipe that is drawn as a node, aimed at the pipe's middle. Null for
    /// any node that is not a plain pipe or duct.</summary>
    public static DropCandidate? OnNode(SystemGraph source, string nodeId)
    {
        if (source.Nodes.FirstOrDefault(n => n.Id == nodeId) is not { Kind: NodeKind.Segment })
            return null;

        var edge = source.Edges.FirstOrDefault(e => e.SourceId == nodeId || e.TargetId == nodeId);
        if (edge is null || RunResolver.Containing(source, edge.SourceId, edge.TargetId) is not { } run)
            return null;

        return new DropCandidate(run, new DropPoint.MiddleOfNode(run.NodeIds.ToList().IndexOf(nodeId)));
    }

    /// <summary>
    /// Whether a node is a component that a line runs through, such as a valve, a damper or an inline
    /// pump, or a fitting that stays visible (<see cref="ShownFittings"/>). Other fittings belong to the
    /// shape of the line. Whether it is straight enough to move is only known in the model.
    /// </summary>
    public static bool IsInline(SystemGraph source, string nodeId)
    {
        if (source.Discipline == Discipline.Electrical
            || source.Nodes.FirstOrDefault(n => n.Id == nodeId) is not { } node
            || !(node.Kind is NodeKind.Apparatus or NodeKind.Equipment || ShownFittings.IsShown(node)))
            return false;

        var joined = source.Edges.Where(e => e.SourceId == nodeId || e.TargetId == nodeId).ToList();
        return joined.Count == 2 && joined.All(e => e.Kind == EdgeKind.Modeled && e.SourceId != e.TargetId);
    }

    private static int JointIndex(ConductorRun run, string fromId, string toId)
    {
        for (var i = 0; i < run.NodeIds.Count - 1; i++)
        {
            if (run.NodeIds[i] == fromId && run.NodeIds[i + 1] == toId)
                return i;
        }

        throw new InvalidOperationException($"{fromId} → {toId} is not in the run that was resolved from it.");
    }
}
