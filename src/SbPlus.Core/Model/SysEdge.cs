namespace SbPlus.Core.Model;

public sealed record SysEdge
{
    public required string SourceId { get; init; }
    public required string TargetId { get; init; }
    public required EdgeKind Kind { get; init; }
    public string? ColorHex { get; init; }
    public IReadOnlyList<InlineComponent> InlineComponents { get; init; } = [];
    public IReadOnlyDictionary<string, object?> Metadata { get; init; } = new Dictionary<string, object?>();
}
