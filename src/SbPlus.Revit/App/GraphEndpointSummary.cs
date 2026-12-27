using System.Text;
using SbPlus.Core.Model;

namespace SbPlus.Revit.App;

/// <summary>
/// The "=== ENDPOINTS ===" block of the extraction diagnostics: how much connector-level
/// detail extraction actually managed to record. Shared by the piping and duct commands so
/// both report it identically.
/// </summary>
internal static class GraphEndpointSummary
{
    private const int SampleCount = 5;

    public static void Append(StringBuilder sb, SystemGraph graph)
    {
        sb.AppendLine("=== ENDPOINTS ===");
        try
        {
            var edges = graph.Edges;
            var both = edges.Count(e => e.SourceEnd is not null && e.TargetEnd is not null);
            var none = edges.Count(e => e.SourceEnd is null && e.TargetEnd is null);
            var one = edges.Count - both - none;

            sb.AppendLine($"Edges: {edges.Count}; both ends: {both}; one end: {one}; no ends: {none}");
            sb.AppendLine($"  source direction: {DirectionHistogram(edges.Select(e => e.SourceEnd))}");
            sb.AppendLine($"  target direction: {DirectionHistogram(edges.Select(e => e.TargetEnd))}");
            sb.AppendLine(
                $"  with SystemId: {edges.Count(e => e.SystemId is not null)}; " +
                $"with SystemClassification: {edges.Count(e => e.SystemClassification is not null)}");
            sb.AppendLine(
                $"  with LocalNormal: source {edges.Count(e => e.SourceEnd?.LocalNormal is not null)}, " +
                $"target {edges.Count(e => e.TargetEnd?.LocalNormal is not null)}");

            var systems = edges
                .Where(e => e.SystemClassification is not null)
                .GroupBy(e => e.SystemClassification!)
                .OrderByDescending(g => g.Count())
                .Select(g => $"{g.Key}:{g.Count()}");
            sb.AppendLine($"  classifications: {Join(systems)}");

            sb.AppendLine("Samples:");
            foreach (var edge in edges.Where(e => e.SourceEnd is not null || e.TargetEnd is not null).Take(SampleCount))
            {
                sb.AppendLine(
                    $"  {edge.SourceId} src {Describe(edge.SourceEnd)} -> {edge.TargetId} tgt {Describe(edge.TargetEnd)} " +
                    $"sys={edge.SystemId?.ToString() ?? "-"}/{edge.SystemClassification ?? "-"}");
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine($"ERROR: {ex}");
        }
    }

    private static string DirectionHistogram(IEnumerable<EdgeEndpoint?> ends)
    {
        var list = ends.ToList();
        var missing = list.Count(e => e is null);
        var byDirection = list
            .Where(e => e is not null)
            .GroupBy(e => e!.Direction)
            .OrderBy(g => g.Key)
            .Select(g => $"{g.Key}={g.Count()}");
        return $"{Join(byDirection)} (no endpoint={missing})";
    }

    private static string Describe(EdgeEndpoint? end) =>
        end is null
            ? "(none)"
            : $"c{end.ConnectorId} dir={end.Direction} world={Describe(end.WorldOrigin)}/{Describe(end.WorldNormal)} " +
              $"local={Describe(end.LocalOrigin)}/{Describe(end.LocalNormal)}";

    private static string Describe(Vector3? v) =>
        v is null ? "-" : $"({v.Value.X:F2},{v.Value.Y:F2},{v.Value.Z:F2})";

    private static string Join(IEnumerable<string> parts)
    {
        var text = string.Join(" ", parts);
        return text.Length > 0 ? text : "(none)";
    }
}
