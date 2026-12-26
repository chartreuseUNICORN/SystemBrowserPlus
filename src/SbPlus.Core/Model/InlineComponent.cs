namespace SbPlus.Core.Model;

public sealed record InlineComponent
{
    public required string Id { get; init; }
    public required long ElementId { get; init; }
    public required NodeKind Kind { get; init; }
    public string? Name { get; init; }
    public required double T { get; init; }  // ∈ [0, 1]
    public IReadOnlyDictionary<string, object?> Metadata { get; init; } = new Dictionary<string, object?>();
}
