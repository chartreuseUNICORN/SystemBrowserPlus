namespace SbPlus.Core.Model;

public sealed record SysEdge
{
    public required string SourceId { get; init; }
    public required string TargetId { get; init; }
    public required EdgeKind Kind { get; init; }
    public string? ColorHex { get; init; }

    /// <summary>The connector on the <see cref="SourceId"/> node's element. Null when unknown.</summary>
    public EdgeEndpoint? SourceEnd { get; init; }

    /// <summary>The connector on the <see cref="TargetId"/> node's element. Null when unknown.</summary>
    public EdgeEndpoint? TargetEnd { get; init; }

    /// <summary>Revit element id of the MEP system this edge belongs to, when known.</summary>
    public long? SystemId { get; init; }

    /// <summary>
    /// Revit system-type name for <see cref="SystemId"/> (e.g. "SupplyHydronic", "PowerCircuit") —
    /// the same strings <see cref="SystemGraph.Classifications"/> holds.
    /// </summary>
    public string? SystemClassification { get; init; }

    public IReadOnlyList<InlineComponent> InlineComponents { get; init; } = [];
    public IReadOnlyDictionary<string, object?> Metadata { get; init; } = new Dictionary<string, object?>();

    /// <summary>
    /// The same edge stored the other way round: source and target ids swap, and their
    /// endpoints swap with them so <see cref="SourceEnd"/> keeps describing <see cref="SourceId"/>.
    /// A known flow direction is relative to source and target, so it is inverted as well; callers
    /// must not invert it again.
    /// Inline component ordering (<see cref="InlineComponent.T"/>) is NOT reversed — callers that
    /// re-orient for display only (see the MSAGL adapter) never re-read T from the flipped copy.
    /// </summary>
    public SysEdge Reversed() => EdgeFlow.With(
        this with
        {
            SourceId = TargetId,
            TargetId = SourceId,
            SourceEnd = TargetEnd,
            TargetEnd = SourceEnd,
        },
        EdgeFlow.Invert(EdgeFlow.Get(this)));
}
