using Autodesk.Revit.DB;

namespace SbPlus.Revit.Sync;

/// <summary>
/// Where everything connected to an edited line is, how big its connections are and whether they are joined.
/// Taken before an edit and compared after it, because Revit may adjust connected elements by itself.
/// </summary>
internal sealed class NetworkSnapshot
{
    private const double Tolerance = 1e-3;

    private sealed record Port(
        XYZ Origin, ConnectorProfileType Shape, double Width, double Height, bool IsConnected, ElementId? SystemId);

    private readonly Dictionary<ElementId, Dictionary<int, Port>> _ports = [];
    private readonly Domain _domain;

    /// <summary>Connections next to the edit that were in another system than what they are joined to.</summary>
    private readonly HashSet<(ElementId Owner, int Port)> _apart = [];
    private readonly List<XYZ> _outerEnds;

    /// <summary>Reads the network around <paramref name="edited"/>: the lines and the component about to
    /// change. Of those only the ends that lead to the rest of the network count.</summary>
    public NetworkSnapshot(IReadOnlyCollection<Element> edited, Domain domain)
    {
        _domain = domain;
        var seen = edited.Select(e => e.Id).ToHashSet();
        _outerEnds = edited.OfType<MEPCurve>().SelectMany(line => RunMeasurer.Ends(line, domain))
            .Where(c => !RunMeasurer.Neighbours(c).Any(n => seen.Contains(n.Owner.Id)))
            .Select(c => c.Origin).ToList();

        _apart.UnionWith(edited.SelectMany(OtherSystems));

        var stack = new Stack<Element>(edited);
        while (stack.Count > 0)
        {
            var element = stack.Pop();
            if (edited.All(e => e.Id != element.Id)) _ports[element.Id] = Read(element);
            foreach (var neighbour in RunMeasurer.Connectors(element, domain).SelectMany(RunMeasurer.Neighbours))
            {
                if (seen.Add(neighbour.Owner.Id)) stack.Push(neighbour.Owner);
            }
        }
    }

    /// <summary>The first element that moved, changed size, came apart or is gone, or null when all is
    /// as it was. <paramref name="lines"/> are the lines that take the place of the edited ones.</summary>
    public ElementId? FirstChange(Document doc, IEnumerable<ElementId> lines)
    {
        foreach (var (id, before) in _ports)
        {
            if (doc.GetElement(id) is not { } element) return id;
            var after = Read(element);
            if (before.Any(p => !after.TryGetValue(p.Key, out var now) || !Same(p.Value, now))) return id;
        }

        var parts = lines.ToList();
        var ends = parts.SelectMany(id => RunMeasurer.Ends(doc.GetElement(id), _domain)).Select(c => c.Origin).ToList();
        return _outerEnds.All(end => ends.Any(e => e.DistanceTo(end) < Tolerance)) ? null : parts[0];
    }

    /// <summary>Whether everything that shared a system still does, and separate systems are still
    /// separate. Revit may give a system a new id, so only the grouping counts.</summary>
    public bool SystemsKept(Document doc)
    {
        var now = new Dictionary<ElementId, ElementId>();
        foreach (var (id, before) in _ports)
        {
            if (doc.GetElement(id) is not { } element) return false;
            var after = Read(element);
            foreach (var (port, was) in before)
            {
                if (was.SystemId is not { } old) continue;
                if (!after.TryGetValue(port, out var current) || current.SystemId is not { } system) return false;
                if (now.TryGetValue(old, out var expected) && expected != system) return false;
                now[old] = system;
            }
        }

        return now.Values.Distinct().Count() == now.Count;
    }

    /// <summary>Whether an edited element is in the same system as whatever it is joined to, except
    /// where that was already not so.</summary>
    public bool SharesSystem(Element element) => OtherSystems(element).All(_apart.Contains);

    private IEnumerable<(ElementId Owner, int Port)> OtherSystems(Element element) =>
        from connector in RunMeasurer.Connectors(element, _domain)
        let system = connector.MEPSystem?.Id
        where system is not null
        from neighbour in RunMeasurer.Neighbours(connector)
        let other = neighbour.MEPSystem?.Id
        where other is not null && other != system
        select (neighbour.Owner.Id, neighbour.Id);

    private Dictionary<int, Port> Read(Element element) =>
        RunMeasurer.Connectors(element, _domain).ToDictionary(c => c.Id, c =>
        {
            var (width, height) = c.Shape switch
            {
                ConnectorProfileType.Round => (2 * c.Radius, 2 * c.Radius),
                ConnectorProfileType.Rectangular or ConnectorProfileType.Oval => (c.Width, c.Height),
                _ => (0.0, 0.0),
            };
            return new Port(c.Origin, c.Shape, width, height, c.IsConnected, c.MEPSystem?.Id);
        });

    private static bool Same(Port a, Port b) =>
        a.Origin.DistanceTo(b.Origin) < Tolerance
        && a.Shape == b.Shape
        && Math.Abs(a.Width - b.Width) < Tolerance
        && Math.Abs(a.Height - b.Height) < Tolerance
        && a.IsConnected == b.IsConnected;
}
