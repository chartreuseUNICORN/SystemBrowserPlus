using Autodesk.Revit.DB;

namespace SbPlus.Revit.Sync;

/// <summary>
/// Where everything connected to a line is, how big its connections are and whether they are joined.
/// Taken before an edit and compared after it, because Revit may adjust connected elements by itself.
/// </summary>
internal sealed class NetworkSnapshot
{
    private const double Tolerance = 1e-3;

    private sealed record Port(XYZ Origin, ConnectorProfileType Shape, double Width, double Height, bool IsConnected);

    private readonly Dictionary<ElementId, Dictionary<int, Port>> _ports = [];
    private readonly Domain _domain;
    private readonly List<XYZ> _lineEnds;

    /// <summary>Reads the network around <paramref name="line"/>. The line itself is about to be cut,
    /// so of that only the two ends count.</summary>
    public NetworkSnapshot(MEPCurve line, Domain domain)
    {
        _domain = domain;
        _lineEnds = RunMeasurer.Ends(line, domain).Select(c => c.Origin).ToList();

        var seen = new HashSet<ElementId> { line.Id };
        var stack = new Stack<Element>([line]);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            if (element.Id != line.Id) _ports[element.Id] = Read(element);
            foreach (var neighbour in RunMeasurer.Connectors(element, domain).SelectMany(RunMeasurer.Neighbours))
            {
                if (seen.Add(neighbour.Owner.Id)) stack.Push(neighbour.Owner);
            }
        }
    }

    /// <summary>The first element that moved, changed size, came apart or is gone, or null when all is
    /// as it was. <paramref name="halves"/> are what the line was cut into.</summary>
    public ElementId? FirstChange(Document doc, IEnumerable<ElementId> halves)
    {
        foreach (var (id, before) in _ports)
        {
            if (doc.GetElement(id) is not { } element) return id;
            var after = Read(element);
            if (before.Any(p => !after.TryGetValue(p.Key, out var now) || !Same(p.Value, now))) return id;
        }

        var parts = halves.ToList();
        var ends = parts.SelectMany(id => RunMeasurer.Ends(doc.GetElement(id), _domain)).Select(c => c.Origin).ToList();
        return _lineEnds.All(end => ends.Any(e => e.DistanceTo(end) < Tolerance)) ? null : parts[0];
    }

    private Dictionary<int, Port> Read(Element element) =>
        RunMeasurer.Connectors(element, _domain).ToDictionary(c => c.Id, c =>
        {
            var (width, height) = c.Shape switch
            {
                ConnectorProfileType.Round => (2 * c.Radius, 2 * c.Radius),
                ConnectorProfileType.Rectangular or ConnectorProfileType.Oval => (c.Width, c.Height),
                _ => (0.0, 0.0),
            };
            return new Port(c.Origin, c.Shape, width, height, c.IsConnected);
        });

    private static bool Same(Port a, Port b) =>
        a.Origin.DistanceTo(b.Origin) < Tolerance
        && a.Shape == b.Shape
        && Math.Abs(a.Width - b.Width) < Tolerance
        && Math.Abs(a.Height - b.Height) < Tolerance
        && a.IsConnected == b.IsConnected;
}
