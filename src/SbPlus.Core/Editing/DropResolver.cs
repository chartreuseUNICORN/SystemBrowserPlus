using SbPlus.Core.Model;

namespace SbPlus.Core.Editing;

/// <summary>Where along a run the user pointed.</summary>
public abstract record DropPoint
{
    private DropPoint() { }

    /// <summary>A fraction of the run's real length, from <see cref="ConductorRun.FromId"/>.</summary>
    public sealed record Fraction(double Value) : DropPoint;

    /// <summary>The joint between two neighbouring entries of <see cref="ConductorRun.NodeIds"/>.</summary>
    public sealed record AfterNode(int Index) : DropPoint;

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

        // Between two anchors the edge IS the run (two taps of one pipe, say). Otherwise it is only
        // the joint between two elements that are both drawn as nodes.
        return containing.NodeIds.Count == 2
            ? [new DropCandidate(containing, new DropPoint.Fraction(fraction))]
            : [new DropCandidate(containing, new DropPoint.AfterNode(JointIndex(containing, drawnFromId, drawnToId)))];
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
