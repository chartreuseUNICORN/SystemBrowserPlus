using Autodesk.Revit.DB;
using SbPlus.Revit.App;

namespace SbPlus.Revit.Extraction;

public static class TapParameterizer
{
    public record TapInfo(Connector TapConnector, double T, Element? ConnectedElement);

    public record Result(
        Connector UpstreamEnd,
        Connector DownstreamEnd,
        IReadOnlyList<TapInfo> OrderedTaps);

    /// <summary>
    /// Parameterizes tap connectors along a duct/pipe axis.
    /// Returns null if the element can't be split (not exactly 2 End connectors, or no taps).
    /// </summary>
    public static Result? Parameterize(Element element, long arrivalElementId)
    {
        var connectors = GetPhysicalConnectors(element);

        var ends = new List<Connector>();
        var taps = new List<Connector>();
        foreach (var c in connectors)
        {
            if (c.ConnectorType == ConnectorType.End)
                ends.Add(c);
            else
                taps.Add(c);
        }

        if (ends.Count != 2)
        {
            DebugLog.Write("TapParameterizer", $"Element {element.Id.Value}: {ends.Count} End connectors (expected 2), skipping split");
            return null;
        }

        if (taps.Count == 0)
            return null;

        var upstreamEnd = DetermineUpstreamEnd(ends[0], ends[1], arrivalElementId);
        var downstreamEnd = upstreamEnd.Id == ends[0].Id ? ends[1] : ends[0];

        var axisStart = upstreamEnd.Origin;
        var axisVector = downstreamEnd.Origin - axisStart;
        var axisLength = axisVector.GetLength();

        if (axisLength < 1e-9)
        {
            DebugLog.Write("TapParameterizer", $"Element {element.Id.Value}: degenerate axis (length={axisLength}), skipping split");
            return null;
        }

        var axisNormalized = axisVector.Normalize();

        var tapInfos = new List<TapInfo>(taps.Count);
        foreach (var tap in taps)
        {
            var offset = tap.Origin - axisStart;
            var t = offset.DotProduct(axisNormalized) / axisLength;
            t = Math.Clamp(t, 0.0, 1.0);

            var connected = FindConnectedNeighbor(tap, element.Id.Value);
            tapInfos.Add(new TapInfo(tap, t, connected));
        }

        tapInfos.Sort((a, b) => a.T.CompareTo(b.T));

        DebugLog.Write("TapParameterizer",
            $"Element {element.Id.Value}: split into {tapInfos.Count} taps at t=[{string.Join(", ", tapInfos.Select(t => t.T.ToString("F3")))}]");

        return new Result(upstreamEnd, downstreamEnd, tapInfos);
    }

    private static Connector DetermineUpstreamEnd(Connector end0, Connector end1, long arrivalElementId)
    {
        if (ConnectsToElement(end0, arrivalElementId))
            return end0;
        if (ConnectsToElement(end1, arrivalElementId))
            return end1;

        // Arrival wasn't via an End connector (unusual — e.g., arrived via a tap).
        // Fall back to end0 as upstream.
        DebugLog.Write("TapParameterizer", $"Arrival element {arrivalElementId} not connected to either End; defaulting end0 as upstream");
        return end0;
    }

    private static bool ConnectsToElement(Connector connector, long elementId)
    {
        if (!connector.IsConnected) return false;
        foreach (var rc in ConnectorIterator.Iterate(connector.AllRefs))
        {
            if (rc.Owner.Id.Value == elementId)
                return true;
        }
        return false;
    }

    internal static Element? FindConnectedNeighbor(Connector connector, long ownerId)
    {
        if (!connector.IsConnected) return null;
        foreach (var rc in ConnectorIterator.Iterate(connector.AllRefs))
        {
            if (rc.ConnectorType != ConnectorType.Logical && rc.Owner.Id.Value != ownerId)
                return rc.Owner;
        }
        return null;
    }

    internal static Connector? FindArrivalConnectorOnNeighbor(Connector sourceConnector, long ownerId)
    {
        if (!sourceConnector.IsConnected) return null;
        foreach (var rc in ConnectorIterator.Iterate(sourceConnector.AllRefs))
        {
            if (rc.ConnectorType != ConnectorType.Logical && rc.Owner.Id.Value != ownerId)
                return rc;
        }
        return null;
    }

    private static List<Connector> GetPhysicalConnectors(Element element)
    {
        ConnectorSet? connSet = element switch
        {
            FamilyInstance fi => fi.MEPModel?.ConnectorManager?.Connectors,
            MEPCurve curve => curve.ConnectorManager?.Connectors,
            _ => null,
        };

        var result = new List<Connector>();
        foreach (var c in ConnectorIterator.Iterate(connSet))
        {
            if (c.ConnectorType != ConnectorType.Logical)
                result.Add(c);
        }
        return result;
    }
}
