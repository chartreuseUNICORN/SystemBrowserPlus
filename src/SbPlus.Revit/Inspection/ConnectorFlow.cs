using Autodesk.Revit.DB;
using SbPlus.Core.Inspection;
using SbPlus.Revit.Extraction;

namespace SbPlus.Revit.Inspection;

/// <summary>Reads flow at the connectors of pipes, ducts and the parts between them.</summary>
internal static class ConnectorFlow
{
    public static IEnumerable<Connector> Physical(Element element, Domain domain)
    {
        var connectors = element switch
        {
            FamilyInstance fi => fi.MEPModel?.ConnectorManager?.Connectors,
            MEPCurve curve => curve.ConnectorManager?.Connectors,
            _ => null,
        };
        return ConnectorIterator.Iterate(connectors)
            .Where(c => c.Domain == domain && c.ConnectorType != ConnectorType.Logical);
    }

    /// <summary>Flow at a connector, taken from the other side of the joint when this side has none.</summary>
    public static double? Of(Connector connector) =>
        OwnFlow(connector) ?? Neighbours(connector).Select(OwnFlow).FirstOrDefault(f => f is not null);

    /// <summary>The connector of <paramref name="element"/> that is joined to <paramref name="next"/>.</summary>
    public static Connector? Joining(Element element, Element next, Domain domain) =>
        Physical(element, domain).FirstOrDefault(c => Neighbours(c).Any(n => n.Owner.Id == next.Id));

    /// <summary>The flow at a point of a tapped pipe or duct. Null when it has no taps, or when Revit does
    /// not give the flow at one of its connectors.</summary>
    public static double? BetweenTaps(MEPCurve curve, XYZ point, Domain domain) =>
        Read(curve, domain) is { } ports
            ? TappedFlow.At(ports.A, ports.B, ports.Taps, ports.Along(point))
            : null;

    /// <summary>The flow that arrives at or leaves a tap's place on its pipe or duct, whichever is more.</summary>
    public static double? AtTap(MEPCurve curve, Connector tap, Domain domain)
    {
        const double Beside = 1e-6;
        if (Read(curve, domain) is not { } ports) return null;
        var t = ports.Along(tap.Origin);
        return Math.Max(
            TappedFlow.At(ports.A, ports.B, ports.Taps, t - Beside),
            TappedFlow.At(ports.A, ports.B, ports.Taps, t + Beside));
    }

    public static string? Format(Document doc, double? flow, Domain domain) => flow is { } value
        ? UnitFormatUtils.Format(
            doc.GetUnits(), domain == Domain.DomainHvac ? SpecTypeId.AirFlow : SpecTypeId.Flow, value, false)
        : null;

    private sealed record Ports(FlowPort A, FlowPort B, List<FlowPort> Taps, Func<XYZ, double> Along);

    private static Ports? Read(MEPCurve curve, Domain domain)
    {
        var connectors = Physical(curve, domain).ToList();
        var ends = connectors.Where(c => c.ConnectorType == ConnectorType.End).ToList();
        var taps = connectors.Where(c => c.ConnectorType != ConnectorType.End && c.IsConnected).ToList();
        if (taps.Count == 0 || ends.Count != 2) return null;

        var origin = ends[0].Origin;
        var axis = ends[1].Origin - origin;
        var lengthSquared = axis.DotProduct(axis);
        if (lengthSquared < 1e-12) return null;

        var tapPorts = taps.Select(Port).OfType<FlowPort>().ToList();
        return tapPorts.Count == taps.Count && Port(ends[0]) is { } a && Port(ends[1]) is { } b
            ? new Ports(a, b, tapPorts, Along)
            : null;

        double Along(XYZ point) => (point - origin).DotProduct(axis) / lengthSquared;

        FlowPort? Port(Connector connector)
        {
            // An open end has no other side to ask, and nothing flows out of it.
            if (!connector.IsConnected) return new FlowPort(Along(connector.Origin), OwnFlow(connector) ?? 0, IsInto(connector));
            return Of(connector) is { } flow
                ? new FlowPort(Along(connector.Origin), flow, IsInto(connector))
                : null;
        }
    }

    private static IEnumerable<Connector> Neighbours(Connector connector) =>
        connector.IsConnected
            ? ConnectorIterator.Iterate(connector.AllRefs).Where(r => r.ConnectorType != ConnectorType.Logical
                && r.Domain == connector.Domain
                && r.Owner.Id != connector.Owner.Id)
            : [];

    private static double? OwnFlow(Connector connector)
    {
        try
        {
            return Math.Abs(connector.Flow);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            // Not every connector carries a flow.
            return null;
        }
    }

    private static bool? IsInto(Connector connector)
    {
        // What leaves the neighbour comes in here.
        return Direction(connector) switch
        {
            FlowDirectionType.In => true,
            FlowDirectionType.Out => false,
            _ => Direction(Neighbours(connector).FirstOrDefault()) switch
            {
                FlowDirectionType.Out => true,
                FlowDirectionType.In => false,
                _ => null,
            },
        };
    }

    private static FlowDirectionType? Direction(Connector? connector)
    {
        try
        {
            return connector?.Direction;
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            // Throws while the flow is unsolved.
            return null;
        }
    }
}
