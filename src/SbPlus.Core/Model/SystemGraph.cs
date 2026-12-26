using SbPlus.Core.Riser;

namespace SbPlus.Core.Model;

public sealed record SystemGraph
{
    public required string SystemTypeName { get; init; }
    public required Discipline Discipline { get; init; }
    public IReadOnlyList<long> SystemIds { get; init; } = [];
    public string? RootNodeId { get; init; }
    public IReadOnlyList<SysNode> Nodes { get; init; } = [];
    public IReadOnlyList<SysEdge> Edges { get; init; } = [];
    public CriticalPathInfo? CriticalPath { get; init; }

    /// <summary>
    /// Revit MEPSystemClassification names contributing to this graph
    /// (e.g. "SupplyHydronic", "ReturnHydronic", "OtherPipe"). Distinct, order preserved.
    /// </summary>
    public IReadOnlyList<string> Classifications { get; init; } = [];

    /// <summary>
    /// The building levels of the source document, ascending by
    /// <see cref="LevelInfo.Elevation"/>. Empty when extraction could not read any (or for
    /// graphs built by hand in tests). A node names its own level through the
    /// <see cref="PipeData.Level"/> / <see cref="PipeData.LevelElevation"/> metadata keys; this
    /// list is the grid those elevations sit on, including levels no node happens to be on.
    /// </summary>
    public IReadOnlyList<LevelInfo> Levels { get; init; } = [];
}
