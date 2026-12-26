namespace SbPlus.Core.Editing;

/// <summary>
/// One physical run between two anchor nodes, as ordered graph node ids. The first and last
/// entries are the anchors; everything between is a pass-through segment or fitting.
/// </summary>
public sealed record ConductorRun
{
    public required IReadOnlyList<string> NodeIds { get; init; }

    public string FromId => NodeIds[0];

    public string ToId => NodeIds[^1];
}
