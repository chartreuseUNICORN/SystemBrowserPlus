namespace SbPlus.Core.Model;

/// <summary>
/// Flow direction of a connector, mirroring Revit's <c>FlowDirectionType</c>.
/// <see cref="Unknown"/> covers both "not applicable" (electrical, logical connectors)
/// and "could not be read" (unsolved flow), which extraction cannot distinguish.
/// </summary>
public enum FlowDirection
{
    Unknown,
    In,
    Out,
    Bidirectional,
}
