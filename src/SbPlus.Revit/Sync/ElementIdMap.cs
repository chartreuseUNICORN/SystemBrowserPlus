using SbPlus.Core.Model;

namespace SbPlus.Revit.Sync;

public sealed class ElementIdMap
{
    private readonly Dictionary<string, long> _graphToElement = new();
    private readonly Dictionary<long, List<string>> _elementToGraph = new();

    public static ElementIdMap Build(SystemGraph graph)
    {
        var map = new ElementIdMap();

        foreach (var node in graph.Nodes)
        {
            map.Add(node.Id, node.ElementId);
        }

        foreach (var edge in graph.Edges)
        {
            foreach (var inline in edge.InlineComponents)
            {
                map.Add(inline.Id, inline.ElementId);
            }
        }

        return map;
    }

    public bool TryGetElementId(string graphId, out long elementId)
    {
        return _graphToElement.TryGetValue(graphId, out elementId);
    }

    public bool TryGetGraphIds(long elementId, out IReadOnlyList<string> graphIds)
    {
        if (_elementToGraph.TryGetValue(elementId, out var list))
        {
            graphIds = list;
            return true;
        }
        graphIds = [];
        return false;
    }

    public IEnumerable<long> GetElementIds(IEnumerable<string> graphIds)
    {
        foreach (var graphId in graphIds)
        {
            if (_graphToElement.TryGetValue(graphId, out var elementId))
                yield return elementId;
        }
    }

    public IEnumerable<string> GetGraphIds(IEnumerable<long> elementIds)
    {
        foreach (var elementId in elementIds)
        {
            if (_elementToGraph.TryGetValue(elementId, out var graphIds))
            {
                foreach (var graphId in graphIds)
                    yield return graphId;
            }
        }
    }

    private void Add(string graphId, long elementId)
    {
        _graphToElement[graphId] = elementId;

        if (!_elementToGraph.TryGetValue(elementId, out var list))
        {
            list = [];
            _elementToGraph[elementId] = list;
        }
        list.Add(graphId);
    }
}
