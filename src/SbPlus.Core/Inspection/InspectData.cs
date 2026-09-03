namespace SbPlus.Core.Inspection;

public sealed record InspectProperty(string Label, string Value, string? Unit = null);

public sealed record InspectData
{
    public required string Title { get; init; }
    public IReadOnlyList<InspectProperty> Properties { get; init; } = [];
}
