namespace SbPlus.Core.Model;

public sealed record SystemGraph
{
    public required long SystemId { get; init; }
    public required string SystemName { get; init; }
    public required Discipline Discipline { get; init; }
    public IReadOnlyList<SysNode> Nodes { get; init; } = [];
    public IReadOnlyList<SysEdge> Edges { get; init; } = [];
}
