using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;

namespace SbPlus.Core.Layout;

/// <summary>
/// Tells which two lines at a junction are one straight run, from how the model connects them. A
/// fitting's run is its two opposite connectors. A tap has the direction of the pipe or duct it is
/// cut into, so there the run is whatever is not on the tap's own connector.
/// </summary>
internal static class JunctionRun
{
    /// <summary>Cosine of 150 degrees: a run may be 30 degrees off straight, a lateral turns at least 45.</summary>
    private const double Straight = -0.86;

    public static string Far(SysEdge edge, string id) => edge.SourceId == id ? edge.TargetId : edge.SourceId;

    public static EdgeEndpoint? EndAt(SysEdge edge, string id) => edge.SourceId == id ? edge.SourceEnd : edge.TargetEnd;

    public static int? TapOf(SysNode node) => node.Metadata.GetValueOrDefault(DuctTreeLayout.TapConnectorKey) switch
    {
        int i => i,
        long l => (int)l,
        _ => null,
    };

    /// <summary>Whether a line is on the junction's own tap rather than part of the pipe or duct it is cut into.</summary>
    public static bool IsTap(SysNode node, SysEdge edge, SysNode far) =>
        far.ElementId != node.ElementId && EndAt(edge, node.Id) is { } end && end.ConnectorId == TapOf(node);

    public static bool IsStraight(Vector3 a, Vector3 b) => Dot(a, b) < Straight;

    /// <summary>Whether two lines run straight through a junction. False when the model does not say.</summary>
    public static bool Joins(SysNode node, SysEdge a, SysNode farA, SysEdge b, SysNode farB)
    {
        if (TapOf(node) is not null) return !IsTap(node, a, farA) && !IsTap(node, b, farB);
        // Of a tap whose connector was not found nothing is known: its direction would pass it off as the run.
        if (node.Metadata.ContainsKey("TapIndex")) return false;
        return EndAt(a, node.Id)?.WorldNormal is { } first && EndAt(b, node.Id)?.WorldNormal is { } second
            && IsStraight(first, second);
    }

    public static double Dot(Vector3 a, Vector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
}
