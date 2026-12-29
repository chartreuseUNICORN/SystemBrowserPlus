using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using SbPlus.Core.Editing;
using SbPlus.Revit.Extraction;

namespace SbPlus.Revit.Sync;

/// <summary>One entry of a run as the schematic knows it. <see cref="TapConnectorId"/> is set on a
/// junction that stands for a tap on a longer pipe.</summary>
public sealed record RunStop(long ElementId, int? TapConnectorId);

/// <summary>A <see cref="RunPiece"/> with its place in the model. Offsets run from Start to End.</summary>
public sealed record MeasuredPiece(RunPiece Piece, ElementId ElementId, XYZ Start, XYZ End);

/// <summary>Measures a schematic run of pipe or duct in the model by walking the connectors that join its
/// elements. <paramref name="domain"/> keeps to one kind where equipment has both.</summary>
internal sealed class RunMeasurer(Domain domain)
{
    private const double Tolerance = 1e-3;

    /// <summary>Null when the elements are gone or no longer connected in this order, which means the
    /// schematic is out of date.</summary>
    public static List<MeasuredPiece>? Measure(
        Document doc, IReadOnlyList<RunStop> stops, Domain domain = Domain.DomainPiping) =>
        new RunMeasurer(domain).Measure(doc, stops);

    private List<MeasuredPiece>? Measure(Document doc, IReadOnlyList<RunStop> stops)
    {
        var elements = stops.Select(s => doc.GetElement(new ElementId(s.ElementId))).ToList();
        if (elements.Any(e => e is null)) return null;

        var pieces = new List<MeasuredPiece>();
        Connector? entry = null;

        for (var i = 0; i < stops.Count; i++)
        {
            var element = elements[i];
            var isLast = i == stops.Count - 1;

            // Two taps of one pipe: the stretch between them.
            if (!isLast && stops[i + 1].ElementId == stops[i].ElementId)
            {
                var from = Tap(element, stops[i].TapConnectorId);
                var to = Tap(element, stops[i + 1].TapConnectorId);
                if (from is null || to is null) return null;
                Add(pieces, i, element, from.Origin, to.Origin);
                continue;
            }

            Connector? exit = null;
            Connector? nextEntry = null;
            if (!isLast)
            {
                (exit, nextEntry) = Joint(element, elements[i + 1], entry);
                if (exit is null) return null;
            }

            if (entry is not null && exit is not null)
            {
                Add(pieces, i, element, entry.Origin, exit.Origin);
            }
            else if (element is MEPCurve && (entry ?? exit) is { } only)
            {
                if (HasTaps(element))
                {
                    AddEndToTap(pieces, i, element, only, reverse: entry is null);
                }
                else if (Ends(element, domain).FirstOrDefault(c => c.Id != only.Id) is { } far)
                {
                    // A run that ends on a plain pipe, such as a dead-end stub, includes that pipe.
                    if (entry is null) Add(pieces, i, element, far.Origin, only.Origin);
                    else Add(pieces, i, element, only.Origin, far.Origin);
                }
            }

            entry = nextEntry;
        }

        return pieces;
    }

    public static IEnumerable<Connector> Connectors(Element element, Domain domain) =>
        Connectors(element).Where(c => c.Domain == domain);

    /// <summary>What an element is joined to outside <paramref name="domain"/>, such as the hot water
    /// pipes of a heating coil in a duct. Circuits are not included, because nothing is drawn between them.</summary>
    public static IEnumerable<Element> JoinedOutside(Element element, Domain domain) =>
        Connectors(element).Where(c => c.Domain != domain).SelectMany(Neighbours)
            .Select(c => c.Owner).Where(e => e is not MEPSystem);

    private static IEnumerable<Connector> Connectors(Element element)
    {
        var connectors = element switch
        {
            FamilyInstance fi => fi.MEPModel?.ConnectorManager?.Connectors,
            MEPCurve curve => curve.ConnectorManager?.Connectors,
            _ => null,
        };
        return ConnectorIterator.Iterate(connectors)
            .Where(c => c.ConnectorType != ConnectorType.Logical);
    }

    public static IEnumerable<Connector> Ends(Element element, Domain domain) =>
        Connectors(element, domain).Where(c => c.ConnectorType == ConnectorType.End);

    /// <summary>The physical connectors joined to this one on other elements.</summary>
    public static List<Connector> Neighbours(Connector connector) =>
        ConnectorIterator.Iterate(connector.AllRefs)
            .Where(r => r.ConnectorType != ConnectorType.Logical
                && r.Domain == connector.Domain
                && r.Owner.Id != connector.Owner.Id)
            .ToList();

    /// <summary>
    /// The straight stretch of a line around <paramref name="point"/>, between the nearest end or
    /// branch on each side. Null when the line is not straight or the point is not on it.
    /// </summary>
    public static MeasuredPiece? Stretch(MEPCurve line, XYZ point, Domain domain)
    {
        if (line.Location is not LocationCurve { Curve: Line axis }) return null;

        var measurer = new RunMeasurer(domain);
        double Along(XYZ p) => (p - axis.GetEndPoint(0)).DotProduct(axis.Direction);
        var stops = measurer.Taps(line).Select(t => Along(t.Origin)).Concat([0, axis.Length]).Order().ToList();
        var at = Along(point);
        for (var i = 1; i < stops.Count; i++)
        {
            if (at < stops[i - 1] - Tolerance || at > stops[i] + Tolerance) continue;
            if (stops[i] - stops[i - 1] < Tolerance) continue;
            var pieces = new List<MeasuredPiece>();
            var origin = axis.GetEndPoint(0);
            measurer.Add(pieces, 0, line, origin + axis.Direction * stops[i - 1], origin + axis.Direction * stops[i]);
            return pieces[0];
        }

        return null;
    }

    private (Connector? Exit, Connector? NextEntry) Joint(Element element, Element next, Connector? entry)
    {
        foreach (var connector in Connectors(element, domain))
        {
            if (!connector.IsConnected || connector.Id == entry?.Id) continue;
            var match = Neighbours(connector).FirstOrDefault(r => r.Owner.Id == next.Id);
            if (match is not null) return (connector, match);
        }

        return (null, null);
    }

    public bool HasTaps(Element element) => Taps(element).Any();

    private IEnumerable<Connector> Taps(Element element) =>
        Connectors(element, domain).Where(c => c.ConnectorType != ConnectorType.End && c.IsConnected);

    private Connector? Tap(Element element, int? connectorId) =>
        Connectors(element, domain).FirstOrDefault(c => c.Id == connectorId);

    /// <summary>
    /// On a tapped pipe, the stretch from an end to the nearest tap. The schematic hangs both ends of
    /// the pipe on its first tap when it closes a loop, so the tap is found here and not taken from it.
    /// Leaving through a tap covers no pipe.
    /// </summary>
    private void AddEndToTap(
        List<MeasuredPiece> pieces, int nodeIndex, Element element, Connector end, bool reverse = false)
    {
        if (end.ConnectorType != ConnectorType.End) return;
        var tap = Taps(element).OrderBy(t => t.Origin.DistanceTo(end.Origin)).FirstOrDefault();
        if (tap is null) return;
        if (reverse) Add(pieces, nodeIndex, element, tap.Origin, end.Origin);
        else Add(pieces, nodeIndex, element, end.Origin, tap.Origin);
    }

    /// <summary>
    /// How far branches at or beyond each end of a stretch reach into it. All of them count, because
    /// branches of different sizes can leave from opposite sides at one spot.
    /// </summary>
    private (double AtStart, double AtEnd) Taken(Element element, XYZ start, XYZ end)
    {
        var length = start.DistanceTo(end);
        if (length < Tolerance) return (0, 0);

        var direction = (end - start) / length;
        var (atStart, atEnd) = (0.0, 0.0);
        foreach (var tap in Taps(element))
        {
            var at = (tap.Origin - start).DotProduct(direction);
            if (at <= Tolerance) atStart = Math.Max(atStart, at + HalfWidth(tap));
            else if (at >= length - Tolerance) atEnd = Math.Max(atEnd, length - at + HalfWidth(tap));
        }

        return (atStart, atEnd);
    }

    private static XYZ OnAxis(Element element, XYZ point) =>
        element.Location is LocationCurve { Curve: { } curve } ? curve.Project(point)?.XYZPoint ?? point : point;

    /// <summary>How far a branch reaches along the line from its centre; the larger side of a
    /// rectangular one, because it may be turned either way.</summary>
    private static double HalfWidth(Connector tap)
    {
        // Read from the branch: the line's own connector there might report the line's size.
        var branch = Neighbours(tap).FirstOrDefault() ?? tap;
        return branch.Shape == ConnectorProfileType.Round ? branch.Radius : Math.Max(branch.Width, branch.Height) / 2;
    }

    private void Add(List<MeasuredPiece> pieces, int nodeIndex, Element element, XYZ start, XYZ end)
    {
        // A tap's connector sits on the pipe wall, and a pipe or duct can only be split on its centreline.
        (start, end) = (OnAxis(element, start), OnAxis(element, end));
        var canSplit = element is Pipe { IsPlaceholder: false } or Duct { IsPlaceholder: false }
            && element.Location is LocationCurve { Curve: Line };
        var (takenAtStart, takenAtEnd) = canSplit ? Taken(element, start, end) : (0, 0);
        pieces.Add(new MeasuredPiece(
            new RunPiece(nodeIndex, start.DistanceTo(end), canSplit)
            {
                TakenAtStart = takenAtStart, TakenAtEnd = takenAtEnd,
            },
            element.Id, start, end));
    }
}
