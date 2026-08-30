using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using SbPlus.Core.Model;

namespace SbPlus.Revit.Extraction;

/// <summary>
/// Extracts a <see cref="SystemGraph"/> from a piping <see cref="MEPSystem"/> by walking connectors,
/// flattening pipe runs between "significant" elements (equipment, terminals, junctions) into edges,
/// and recording inline components (valves, strainers) along those edges with a normalized t ∈ [0,1]
/// position.
/// </summary>
public sealed class PipingExtractor : ISystemExtractor
{
    public SystemGraph Extract(MEPSystem system, Document doc)
    {
        var builder = new SystemGraphBuilder();
        builder.SetSystem(system.Id.Value, system.Name ?? "Unnamed", Discipline.Piping);

        var visitedElements = new HashSet<long>();
        var addedNodes = new HashSet<long>();
        var significantElements = new Dictionary<long, Element>();

        // PASS 1: identify significant elements from system.Elements
        foreach (Element element in system.Elements)
        {
            if (element is null || NodeClassifier.ShouldSkip(element))
            {
                continue;
            }

            var connCount = CountConnectedConnectors(element);
            if (NodeClassifier.IsSignificantNode(element, connCount))
            {
                significantElements[element.Id.Value] = element;
            }
        }

        // If no significant elements found, treat all non-pipe elements as significant.
        if (significantElements.Count == 0)
        {
            foreach (Element element in system.Elements)
            {
                if (element is null || NodeClassifier.IsRunSegment(element))
                {
                    continue;
                }

                significantElements[element.Id.Value] = element;
            }
        }

        // Add nodes for significant elements.
        foreach (var (elementId, element) in significantElements)
        {
            var connCount = CountConnectedConnectors(element);
            var kind = NodeClassifier.Classify(element, connCount);
            var name = GetElementName(element);
            var category = element.Category?.Name;
            var nodeId = $"elem_{elementId}";
            builder.AddNode(nodeId, elementId, kind, name, category);
            addedNodes.Add(elementId);
            visitedElements.Add(elementId);
        }

        // PASS 2: walk runs between significant elements.
        var systemId = system.Id.Value;
        var processedEdges = new HashSet<(long Source, long Target)>();

        foreach (var (elementId, element) in significantElements)
        {
            foreach (var connector in ConnectorIterator.Iterate(GetElementConnectors(element)))
            {
                // Only start walks from connectors belonging to this system.
                if (!IsPipingPhysicalConnector(connector) || !connector.IsConnected)
                {
                    continue;
                }

                if (connector.MEPSystem?.Id.Value != systemId)
                {
                    continue;
                }

                foreach (var connectedConnector in ConnectorIterator.Iterate(connector.AllRefs))
                {
                    if (!IsPipingPhysicalConnector(connectedConnector))
                    {
                        continue;
                    }

                    var nextElement = connectedConnector.Owner;
                    if (nextElement.Id.Value == elementId)
                    {
                        continue;
                    }

                    var (endElement, pathLength, inlines) = WalkRun(
                        nextElement, connectedConnector, elementId, visitedElements, significantElements);

                    if (endElement is null)
                    {
                        continue;
                    }

                    var endElemId = endElement.Id.Value;
                    var edgeKey = (elementId, endElemId);
                    if (!processedEdges.Add(edgeKey))
                    {
                        continue;
                    }

                    // Dynamically add cross-system endpoints as Interface nodes.
                    if (!addedNodes.Contains(endElemId))
                    {
                        var endConnCount = CountConnectedConnectors(endElement);
                        var endKind = NodeClassifier.Classify(endElement, endConnCount);
                        if (endKind == NodeKind.Equipment || endKind == NodeKind.Terminal)
                        {
                            endKind = NodeKind.Interface;
                        }
                        builder.AddNode($"elem_{endElemId}", endElemId, endKind, GetElementName(endElement), endElement.Category?.Name);
                        addedNodes.Add(endElemId);
                    }

                    var sourceId = $"elem_{elementId}";
                    var targetId = $"elem_{endElemId}";
                    var edgeIdx = builder.AddEdge(sourceId, targetId, EdgeKind.Modeled);

                    foreach (var (inlineElem, distance) in inlines)
                    {
                        var t = pathLength > 0 ? distance / pathLength : 0.5;
                        t = Math.Clamp(t, 0.0, 1.0);
                        var inlineId = $"elem_{inlineElem.Id.Value}";
                        var inlineName = GetElementName(inlineElem);
                        builder.AddInlineComponent(
                            edgeIdx, inlineId, inlineElem.Id.Value, NodeKind.InlineComponent, inlineName, t);
                    }
                }
            }
        }

        // PASS 3: logical fallback for system members never reached by the physical walk.
        foreach (Element element in system.Elements)
        {
            if (element is null)
            {
                continue;
            }

            var elementId = element.Id.Value;
            if (visitedElements.Contains(elementId))
            {
                continue;
            }

            if (NodeClassifier.ShouldSkip(element) || NodeClassifier.IsRunSegment(element))
            {
                continue;
            }

            visitedElements.Add(elementId);

            var nodeId = $"elem_{elementId}";
            var connCount = CountConnectedConnectors(element);
            var kind = NodeClassifier.Classify(element, connCount);
            builder.AddNode(nodeId, elementId, kind, GetElementName(element), element.Category?.Name);
            addedNodes.Add(elementId);

            if (significantElements.Count > 0)
            {
                var firstSig = significantElements.Keys.First();
                builder.AddEdge(nodeId, $"elem_{firstSig}", EdgeKind.Logical);
            }
        }

        return builder.Build();
    }

    /// <summary>
    /// Walks a run of pass-through geometry (pipe segments, 2-connector fittings) starting from
    /// <paramref name="startElement"/> until another significant element is reached or the run
    /// dead-ends. Accumulates path length from pipe segment geometry and records the distance of any
    /// inline components (valves, strainers) encountered along the way.
    /// </summary>
    private static (Element? EndElement, double PathLength, List<(Element Element, double Distance)> Inlines) WalkRun(
        Element startElement,
        Connector startArrivalConnector,
        long fromSignificantId,
        HashSet<long> visitedElements,
        Dictionary<long, Element> significantElements)
    {
        var pathLength = 0.0;
        var inlines = new List<(Element Element, double Distance)>();
        var runVisited = new HashSet<long>();

        var currentElement = startElement;
        var arrivalConnector = startArrivalConnector;

        while (true)
        {
            var elemId = currentElement.Id.Value;

            // If we've reached a known significant element from this system, we're done.
            if (significantElements.ContainsKey(elemId) && elemId != fromSignificantId)
            {
                return (currentElement, pathLength, inlines);
            }

            // Also check if the element is significant by classification — catches
            // cross-system equipment that isn't in our pre-built dictionary.
            if (elemId != fromSignificantId && !significantElements.ContainsKey(elemId))
            {
                var connCount = CountConnectedConnectors(currentElement);
                if (NodeClassifier.IsSignificantNode(currentElement, connCount))
                {
                    return (currentElement, pathLength, inlines);
                }
            }

            if (!runVisited.Add(elemId))
            {
                return (null, pathLength, inlines);
            }

            visitedElements.Add(elemId);

            if (NodeClassifier.IsRunSegment(currentElement) && currentElement.Location is LocationCurve lc)
            {
                pathLength += lc.Curve.Length;
            }

            if (NodeClassifier.IsInlineComponent(currentElement))
            {
                inlines.Add((currentElement, pathLength));
            }

            var exitConnector = FindExitConnector(currentElement, arrivalConnector);
            if (exitConnector is null || !exitConnector.IsConnected)
            {
                return (null, pathLength, inlines);
            }

            Connector? nextConnector = null;
            Element? nextElement = null;
            foreach (var reference in ConnectorIterator.Iterate(exitConnector.AllRefs))
            {
                if (reference.Owner.Id != currentElement.Id && IsPipingPhysicalConnector(reference))
                {
                    nextConnector = reference;
                    nextElement = reference.Owner;
                    break;
                }
            }

            if (nextElement is null || nextConnector is null)
            {
                return (null, pathLength, inlines);
            }

            arrivalConnector = nextConnector;
            currentElement = nextElement;
        }
    }

    private static Connector? FindExitConnector(Element element, Connector arrivalConnector)
    {
        foreach (var connector in ConnectorIterator.Iterate(GetElementConnectors(element)))
        {
            if (connector.Id != arrivalConnector.Id
                && IsPipingPhysicalConnector(connector)
                && connector.IsConnected)
            {
                return connector;
            }
        }

        return null;
    }

    private static bool IsPipingPhysicalConnector(Connector connector)
    {
        return connector.Domain == Domain.DomainPiping
            && connector.ConnectorType != ConnectorType.Logical;
    }

    private static ConnectorSet? GetElementConnectors(Element element)
    {
        return element switch
        {
            FamilyInstance fi => fi.MEPModel?.ConnectorManager?.Connectors,
            MEPCurve curve => curve.ConnectorManager?.Connectors,
            _ => null,
        };
    }

    private static int CountConnectedConnectors(Element element)
    {
        var count = 0;
        foreach (var connector in ConnectorIterator.Iterate(GetElementConnectors(element)))
        {
            if (IsPipingPhysicalConnector(connector) && connector.IsConnected)
            {
                count++;
            }
        }

        return count;
    }

    private static string? GetElementName(Element element)
    {
        var name = element.Name;
        if (!string.IsNullOrEmpty(name))
        {
            return name;
        }

        return element.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
    }
}
