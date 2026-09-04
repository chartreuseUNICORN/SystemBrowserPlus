namespace SbPlus.Core.Model;

public sealed record SysNode
{
    public required string Id { get; init; }
    public required long ElementId { get; init; }
    public required NodeKind Kind { get; init; }
    public string? Name { get; init; }
    public string? Category { get; init; }
    public NodeRole Role { get; init; } = NodeRole.None;
    public IReadOnlyDictionary<string, object?> Metadata { get; init; } =
        new Dictionary<string, object?>();
}
