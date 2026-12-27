using System.Globalization;
using SbPlus.Core.Editing;

namespace SbPlus.Core.Inspection;

/// <summary>What the model says about one piece of a run. Texts are in the units of the project.</summary>
public sealed record RunStretch
{
    public required RunPiece Piece { get; init; }
    public required string Title { get; init; }
    public string? Flow { get; init; }

    /// <summary>Null for fittings, which join sizes and have none of their own.</summary>
    public string? Size { get; init; }

    public IReadOnlyList<InspectProperty> Details { get; init; } = [];
}

/// <summary>A run read once, so that moving along its line needs no further trip to the model.
/// <paramref name="LastNode"/> is the index of the last entry of <see cref="ConductorRun.NodeIds"/>.</summary>
public sealed record RunReading(IReadOnlyList<RunStretch> Stretches, int LastNode, string Length);

/// <summary>Describes the spot on a schematic line that the user points at.</summary>
public static class RunInspection
{
    private const double Tolerance = 1e-6;

    /// <summary>More than one entry means the line stands for parallel runs, which are listed side by
    /// side. Null when there is nothing to show.</summary>
    public static InspectData? Describe(IReadOnlyList<(RunReading Run, DropPoint At)> runs)
    {
        if (runs.Count == 1)
            return DescribeOne(runs[0].Run, runs[0].At);
        if (runs.Count == 0)
            return null;

        return new InspectData
        {
            Title = $"{runs.Count} parallel runs",
            Properties = runs
                .Select((r, i) => new InspectProperty($"Run {i + 1}", Summary(StretchAt(r.Run, r.At))))
                .ToList(),
        };
    }

    /// <summary>
    /// The stretch at a point. On a joint between two of them the longer one is taken, which is the
    /// pipe and not the elbow.
    /// </summary>
    public static RunStretch? StretchAt(RunReading run, DropPoint at)
    {
        var distance = DistanceAt(run, at);
        RunStretch? best = null;
        var start = 0.0;
        foreach (var stretch in run.Stretches)
        {
            var end = start + stretch.Piece.Length;
            if (distance >= start - Tolerance && distance <= end + Tolerance
                && (best is null || stretch.Piece.Length > best.Piece.Length))
                best = stretch;
            start = end;
        }

        return best;
    }

    private static InspectData? DescribeOne(RunReading run, DropPoint at)
    {
        if (StretchAt(run, at) is not { } stretch)
            return null;

        var properties = new List<InspectProperty> { new("Flow", stretch.Flow ?? "not calculated") };
        if (stretch.Size is not null)
            properties.Add(new("Size", stretch.Size));
        properties.AddRange(stretch.Details);

        AddChanges(properties, "Flow along run", run.Stretches.Select(s => s.Flow));
        AddChanges(properties, "Size along run", run.Stretches.Select(s => s.Size));

        var total = run.Stretches.Sum(s => s.Piece.Length);
        if (total > Tolerance)
        {
            var percent = (DistanceAt(run, at) / total * 100).ToString("F0", CultureInfo.CurrentCulture);
            properties.Add(new("Position", $"{percent}% of {run.Length}"));
        }

        return new InspectData { Title = stretch.Title, Properties = properties };
    }

    private static double DistanceAt(RunReading run, DropPoint at) =>
        RunPlacement.DistanceAt(run.Stretches.Select(s => s.Piece).ToList(), at, run.LastNode);

    private static string Summary(RunStretch? stretch)
    {
        var parts = new[] { stretch?.Flow, stretch?.Size }.Where(p => p is not null).ToList();
        return parts.Count > 0 ? string.Join(", ", parts) : "not calculated";
    }

    /// <summary>Adds the values in the order they are met, but only when there is a change.</summary>
    private static void AddChanges(List<InspectProperty> properties, string label, IEnumerable<string?> values)
    {
        const int Most = 5;
        var changes = new List<string>();
        foreach (var value in values)
        {
            if (value is not null && (changes.Count == 0 || changes[^1] != value))
                changes.Add(value);
        }

        if (changes.Count < 2) return;
        if (changes.Count > Most)
            changes = [.. changes.Take(Most - 2), "…", changes[^1]];
        properties.Add(new(label, string.Join(" → ", changes)));
    }
}
