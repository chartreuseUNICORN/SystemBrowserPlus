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
}
