using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using SbPlus.Core.Layout;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Revit.App;

namespace SbPlus.Revit.Extraction;

public sealed class PipingExtractor(LevelResolver levels) : ISystemExtractor
{
    private TraversalState _state = null!;
    private long _systemId;

    public SystemGraph Extract(MEPSystem system, Document doc, IReadOnlyDictionary<long, NodeRole>? roles = null)
    {
        ComponentMetadata.ForgetColors();
        var builder = new SystemGraphBuilder();
        builder.SetSystemType(system.Name ?? "Unnamed", Discipline.Piping).AddSystemId(system.Id.Value);
        if (system is PipingSystem pipingSystem)
            builder.AddClassification(pipingSystem.SystemType.ToString());

        _systemId = system.Id.Value;
        _state = new TraversalState(builder, roles, "PipingExtractor")
        {
            Side = system is PipingSystem piping ? PipeFacts.SideOf(piping) : null,
        };

        var allElements = CollectAllSystemElements(system);
        DebugLog.Write("PipingExtractor", $"System '{system.Name}' (Id:{system.Id.Value}): {allElements.Count} elements");

        var root = FindRoot(system, allElements, roles);
        if (root == null)
        {
            DebugLog.Write("PipingExtractor", "No root element found; returning empty graph");
            return builder.Build();
        }

        var rootId = root.Id.Value;
        var rootNodeId = $"elem_{rootId}";
        builder.SetRootNodeId(rootNodeId);
        DebugLog.Write("PipingExtractor", $"Root: {root.Name} (Id:{rootId}, Category:{root.Category?.Name})");

        var visited = new HashSet<long>();
        var queue = new Queue<(Element Element, string ParentNodeId, long ParentElementId, FlowSense Flow, EdgeEnds Ends)>();

        var rootConnCount = CountAllPhysicalConnectors(root);
        var rootKind = NodeClassifier.Classify(root, rootConnCount);
        _state.AddNode(rootNodeId, rootId, rootKind,
            GetElementName(root), root.Category?.Name, BuildMetadata(root, rootKind));
        visited.Add(rootId);

        EnqueueNeighbors(root, rootNodeId, rootId, visited, allElements, queue);
        RunBfs(queue, visited, allElements);

        var mainReached = visited.Count;
        AddDisconnectedComponents(allElements, visited, queue);

        DebugLog.Write("PipingExtractor",
            $"Extraction complete. Root={rootNodeId}, main component={mainReached}, total visited={visited.Count}, closing edges={_state.ClosingEdgeCount}");
        return CompleteFlow(builder.Build());
    }

    private static SystemGraph CompleteFlow(SystemGraph graph)
    {
        static int Known(SystemGraph g) => g.Edges.Count(e => EdgeFlow.Get(e) != FlowSense.Unknown);

        var completed = FlowInference.Complete(graph);
        DebugLog.Write("PipingExtractor",
            $"Flow direction: {Known(graph)} of {graph.Edges.Count} edges from connectors, {Known(completed)} after inference");
        return completed;
    }

    private void RunBfs(
        Queue<(Element Element, string ParentNodeId, long ParentElementId, FlowSense Flow, EdgeEnds Ends)> queue,
        HashSet<long> visited,
        Dictionary<long, Element> allElements)
    {
        while (queue.Count > 0)
        {
            var (element, parentNodeId, parentElementId, flow, ends) = queue.Dequeue();
            var elemId = element.Id.Value;

            if (visited.Contains(elemId))
                continue;
            visited.Add(elemId);

            if (NodeClassifier.ShouldSkip(element))
                continue;

            var connCount = CountAllPhysicalConnectors(element);

            if (connCount >= 3 && NodeClassifier.IsRunSegment(element))
            {
                var tapResult = TapParameterizer.Parameterize(element, parentElementId);
                if (tapResult != null)
                {
                    ProcessTappedElement(element, tapResult, parentNodeId, parentElementId, flow, ends,
                        visited, allElements, queue);
                    continue;
                }
            }

            var nodeId = $"elem_{elemId}";
            var kind = NodeClassifier.Classify(element, connCount);
            _state.AddNode(nodeId, elemId, kind, GetElementName(element), element.Category?.Name, BuildMetadata(element, kind));
            _state.AddEdge(parentNodeId, nodeId, EdgeKind.Modeled, ends, flow);

            EnqueueNeighbors(element, nodeId, parentElementId, visited, allElements, queue);
        }
    }

    private void ProcessTappedElement(
        Element element,
        TapParameterizer.Result tapResult,
        string parentNodeId,
        long parentElementId,
        FlowSense arrivalFlow,
        EdgeEnds arrivalEnds,
        HashSet<long> visited,
        Dictionary<long, Element> allElements,
        Queue<(Element, string, long, FlowSense, EdgeEnds)> queue)
    {
        var elemId = element.Id.Value;
        var taps = tapResult.OrderedTaps;
        var junctionIds = new string[taps.Count];
        var tapEnds = new EdgeEndpoint?[taps.Count];

        // Register which junction each neighbour hangs off before linking anything, so this
        // element's own arrival edge and any later closing edge land on the right junction.
        for (int i = 0; i < taps.Count; i++)
        {
            junctionIds[i] = $"elem_{elemId}_j{i}";
            tapEnds[i] = ConnectorEndpointReader.Read(taps[i].TapConnector);
            _state.AddNode(junctionIds[i], elemId, NodeKind.Junction,
                GetElementName(element), element.Category?.Name,
                levels.AddLevelMetadata(new Dictionary<string, object?>
                {
                    ["TapIndex"] = i,
                    ["TapCount"] = taps.Count,
                    [DuctTreeLayout.TapConnectorKey] = tapEnds[i]?.ConnectorId,
                    ["TapT"] = taps[i].T,
                    ["TapConnectorId"] = taps[i].TapConnector.Id,
                }, element));

            _state.RegisterTap(junctionIds[i], tapEnds[i]?.ConnectorId);

            if (taps[i].ConnectedElement is { } tapped)
                _state.RegisterPort(elemId, tapped.Id.Value, junctionIds[i]);
        }

        Dictionary<string, object?>? Piece(double from, double to) =>
            element is MEPCurve pipe ? PipeFacts.OfPipe(pipe, to - from) : null;

        var downNeighbor = TapParameterizer.FindConnectedNeighbor(tapResult.DownstreamEnd, elemId);
        if (downNeighbor != null)
        {
            _state.RegisterPort(elemId, downNeighbor.Id.Value, junctionIds[^1]);
            if (Piece(taps[^1].T, 1) is { } piece) _state.RegisterPiece(elemId, downNeighbor.Id.Value, piece);
        }

        var upNeighbor = TapParameterizer.FindConnectedNeighbor(tapResult.UpstreamEnd, elemId);
        if (upNeighbor != null)
        {
            _state.RegisterPort(elemId, upNeighbor.Id.Value, junctionIds[0]);
            if (Piece(0, taps[0].T) is { } piece) _state.RegisterPiece(elemId, upNeighbor.Id.Value, piece);
        }

        var arrival = Math.Max(0, Array.IndexOf(junctionIds, _state.FindPort(elemId, parentElementId)));
        _state.AddEdge(parentNodeId, junctionIds[arrival], EdgeKind.Modeled,
            arrivalEnds with { Target = ConnectorEndpointReader.AtJunction(arrivalEnds.Target, tapResult, arrival) },
            arrivalFlow);

        // Junction-to-junction links point away from where we arrived; no connector sits between
        // them, so their flow is left to FlowInference and each end names the junction's own tap.
        var (runSystemId, runClassification) = ConnectorEndpointReader.ReadSystem(tapResult.UpstreamEnd);
        for (int i = 1; i < junctionIds.Length; i++)
        {
            var piece = Piece(taps[i - 1].T, taps[i].T);
            if (i <= arrival)
                _state.AddEdge(junctionIds[i], junctionIds[i - 1], EdgeKind.Modeled,
                    new EdgeEnds(tapEnds[i], tapEnds[i - 1], runSystemId, runClassification), piece: piece);
            else
                _state.AddEdge(junctionIds[i - 1], junctionIds[i], EdgeKind.Modeled,
                    new EdgeEnds(tapEnds[i - 1], tapEnds[i], runSystemId, runClassification), piece: piece);
        }

        for (int i = 0; i < taps.Count; i++)
        {
            if (taps[i].ConnectedElement is { } tapped)
                HandOffNeighbor(tapped, junctionIds[i], elemId, parentElementId,
                    FlowReader.AcrossTo(taps[i].TapConnector, elemId),
                    ConnectorEndpointReader.AcrossTo(taps[i].TapConnector, elemId), visited, allElements, queue);
        }

        if (downNeighbor != null)
            HandOffNeighbor(downNeighbor, junctionIds[^1], elemId, parentElementId,
                FlowReader.AcrossTo(tapResult.DownstreamEnd, elemId),
                ConnectorEndpointReader.AcrossTo(tapResult.DownstreamEnd, elemId), visited, allElements, queue);

        if (upNeighbor != null)
            HandOffNeighbor(upNeighbor, junctionIds[0], elemId, parentElementId,
                FlowReader.AcrossTo(tapResult.UpstreamEnd, elemId),
                ConnectorEndpointReader.AcrossTo(tapResult.UpstreamEnd, elemId), visited, allElements, queue);
    }

    /// <summary>
    /// Enqueues an unvisited neighbour, or — when it has already been visited and is not
    /// the element we arrived from — records a closing edge so the loop survives the BFS.
    /// </summary>
    private void HandOffNeighbor(
        Element neighbor,
        string currentNodeId,
        long elemId,
        long parentElementId,
        FlowSense flow,
        EdgeEnds ends,
        HashSet<long> visited,
        Dictionary<long, Element> allElements,
        Queue<(Element, string, long, FlowSense, EdgeEnds)> queue)
    {
        var neighborId = neighbor.Id.Value;
        if (neighborId == elemId || !allElements.ContainsKey(neighborId))
            return;

        if (!visited.Contains(neighborId))
        {
            queue.Enqueue((neighbor, currentNodeId, elemId, flow, ends));
            return;
        }

        if (neighborId == parentElementId)
            return;

        _state.AddClosingEdge(currentNodeId, elemId, neighborId, flow, ends);
    }

    private void AddDisconnectedComponents(
        Dictionary<long, Element> allElements,
        HashSet<long> visited,
        Queue<(Element, string, long, FlowSense, EdgeEnds)> queue)
    {
        var componentCount = 0;
        foreach (var (elemId, _) in allElements)
        {
            if (visited.Contains(elemId) || NodeClassifier.ShouldSkip(allElements[elemId]))
                continue;

            var component = DiscoverComponent(elemId, allElements, visited);
            if (component.Count == 0) continue;

            var root = FindComponentRoot(component);
            componentCount++;
            DebugLog.Write("PipingExtractor",
                $"Disconnected component {componentCount}: {component.Count} elements, root={root.Name} (Id:{root.Id.Value}, Category:{root.Category?.Name})");

            var rootId = root.Id.Value;
            visited.Add(rootId);
            var rootNodeId = $"elem_{rootId}";
            var connCount = CountAllPhysicalConnectors(root);
            var rootKind = NodeClassifier.Classify(root, connCount);
            _state.AddNode(rootNodeId, rootId, rootKind,
                GetElementName(root), root.Category?.Name, BuildMetadata(root, rootKind));

            EnqueueNeighbors(root, rootNodeId, rootId, visited, allElements, queue);
            RunBfs(queue, visited, allElements);
        }

        if (componentCount > 0)
            DebugLog.Write("PipingExtractor", $"{componentCount} disconnected component(s) not reachable from main root");
    }

    private List<Element> DiscoverComponent(
        long startId,
        Dictionary<long, Element> allElements,
        HashSet<long> mainVisited)
    {
        var component = new List<Element>();
        var localVisited = new HashSet<long>();
        var localQueue = new Queue<long>();

        localVisited.Add(startId);
        localQueue.Enqueue(startId);

        while (localQueue.Count > 0)
        {
            var currentId = localQueue.Dequeue();
            var current = allElements[currentId];

            if (NodeClassifier.ShouldSkip(current))
                continue;

            component.Add(current);

            foreach (var connector in ConnectorIterator.Iterate(GetElementConnectors(current)))
            {
                if (!IsPipingPhysicalConnector(connector) || !connector.IsConnected)
                    continue;
                foreach (var refCon in ConnectorIterator.Iterate(connector.AllRefs))
                {
                    if (!IsPipingPhysicalConnector(refCon)) continue;
                    var neighborId = refCon.Owner.Id.Value;
                    if (mainVisited.Contains(neighborId) || !allElements.ContainsKey(neighborId))
                        continue;
                    if (!localVisited.Add(neighborId)) continue;
                    localQueue.Enqueue(neighborId);
                }
            }
        }

        return component;
    }

    private static Element FindComponentRoot(List<Element> component)
    {
        Element? best = null;
        int bestScore = -1;

        foreach (var element in component)
        {
            var score = ScoreAsComponentRoot(element);
            if (score > bestScore)
            {
                bestScore = score;
                best = element;
            }
        }

        return best ?? component[0];
    }

    private static int ScoreAsComponentRoot(Element element)
    {
        var hasOpen = HasOpenPipingConnector(element);
        var connCount = CountAllPhysicalConnectors(element);

        int kindScore;
        if (NodeClassifier.IsRunSegment(element))
            kindScore = connCount >= 3 ? 100 : 80;
        else
        {
            var cat = element.Category?.BuiltInCategory;
            kindScore = cat switch
            {
                BuiltInCategory.OST_MechanicalEquipment => 90,
                BuiltInCategory.OST_PlumbingFixtures => 90,
                BuiltInCategory.OST_PipeFitting => 60,
                _ => 10,
            };
        }

        return (hasOpen ? 1000 : 0) + kindScore;
    }

    private static bool HasOpenPipingConnector(Element element)
    {
        foreach (var c in ConnectorIterator.Iterate(GetElementConnectors(element)))
        {
            if (IsPipingPhysicalConnector(c) && !c.IsConnected)
                return true;
        }
        return false;
    }

    private void EnqueueNeighbors(
        Element element,
        string nodeId,
        long parentElementId,
        HashSet<long> visited,
        Dictionary<long, Element> allElements,
        Queue<(Element, string, long, FlowSense, EdgeEnds)> queue)
    {
        var elemId = element.Id.Value;
        foreach (var connector in ConnectorIterator.Iterate(GetElementConnectors(element)))
        {
            if (!IsPipingPhysicalConnector(connector) || !connector.IsConnected)
                continue;

            foreach (var refCon in ConnectorIterator.Iterate(connector.AllRefs))
            {
                if (!IsPipingPhysicalConnector(refCon)) continue;
                var neighbor = refCon.Owner;
                HandOffNeighbor(neighbor, nodeId, elemId, parentElementId,
                    FlowReader.Across(connector, refCon), ConnectorEndpointReader.Across(connector, refCon),
                    visited, allElements, queue);
            }
        }
    }

    private static Element? FindRoot(
        MEPSystem system,
        Dictionary<long, Element> allElements,
        IReadOnlyDictionary<long, NodeRole>? roles)
    {
        var heatTransfer = HydronicRoleClassifier.FindLowestIdWithRole(allElements, roles, NodeRole.HeatTransfer);
        if (heatTransfer != null)
        {
            DebugLog.Write("PipingExtractor",
                $"HeatTransfer root: {heatTransfer.Name} (Id:{heatTransfer.Id.Value}, Category:{heatTransfer.Category?.Name})");
            return heatTransfer;
        }

        var baseEquip = system.BaseEquipment;
        if (baseEquip != null && allElements.ContainsKey(baseEquip.Id.Value))
            return baseEquip;

        DebugLog.Write("PipingExtractor",
            baseEquip != null
                ? $"BaseEquipment '{baseEquip.Name}' (Id:{baseEquip.Id.Value}) not in collected elements; falling back to flow direction analysis"
                : "BaseEquipment is null; falling back to flow direction analysis");

        var byFlow = FindRootByFlowDirection(system.Id.Value, allElements);
        if (byFlow != null)
        {
            DebugLog.Write("PipingExtractor", $"Flow direction root: {byFlow.Name} (Id:{byFlow.Id.Value}, Category:{byFlow.Category?.Name})");
            return byFlow;
        }

        DebugLog.Write("PipingExtractor", "Flow analysis inconclusive; falling back to first Equipment");
        foreach (var element in allElements.Values)
        {
            var cat = element.Category?.BuiltInCategory;
            if (cat is BuiltInCategory.OST_MechanicalEquipment or BuiltInCategory.OST_PlumbingFixtures)
                return element;
        }

        return allElements.Values.FirstOrDefault();
    }

    private static Element? FindRootByFlowDirection(long systemId, Dictionary<long, Element> allElements)
    {
        Element? best = null;
        int bestScore = 0;

        foreach (var element in allElements.Values)
        {
            var cat = element.Category?.BuiltInCategory;
            if (cat is not (BuiltInCategory.OST_MechanicalEquipment or BuiltInCategory.OST_PlumbingFixtures))
                continue;

            var connectors = GetElementConnectors(element);
            if (connectors is null) continue;

            int inCount = 0, outCount = 0;
            foreach (var c in ConnectorIterator.Iterate(connectors))
            {
                if (!IsPipingPhysicalConnector(c)) continue;
                if (c.MEPSystem?.Id.Value != systemId) continue;
                if (c.Direction == FlowDirectionType.In) inCount++;
                else if (c.Direction == FlowDirectionType.Out) outCount++;
            }

            var score = Math.Abs(outCount - inCount);
            if (score > bestScore)
            {
                bestScore = score;
                best = element;
            }
        }

        return best;
    }

    private static Dictionary<long, Element> CollectAllSystemElements(MEPSystem system)
    {
        var all = new Dictionary<long, Element>();
        var systemId = system.Id.Value;

        foreach (Element e in system.Elements)
            if (e is not null) all[e.Id.Value] = e;

        if (system is PipingSystem ps)
        {
            foreach (Element e in ps.PipingNetwork)
                if (e is not null) all.TryAdd(e.Id.Value, e);
        }

        var stack = new Stack<Element>(all.Values);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            var connectors = GetElementConnectors(current);
            if (connectors is null) continue;

            foreach (var connector in ConnectorIterator.Iterate(connectors))
            {
                if (!IsPipingPhysicalConnector(connector) || !connector.IsConnected)
                    continue;

                foreach (var refCon in ConnectorIterator.Iterate(connector.AllRefs))
                {
                    if (!IsPipingPhysicalConnector(refCon)) continue;
                    var neighbor = refCon.Owner;
                    if (neighbor is null || !all.TryAdd(neighbor.Id.Value, neighbor))
                        continue;

                    if (ElementBelongsToSystem(neighbor, systemId))
                        stack.Push(neighbor);
                    else
                        all.Remove(neighbor.Id.Value);
                }
            }
        }

        return all;
    }

    private static bool ElementBelongsToSystem(Element element, long systemId)
    {
        var connectors = GetElementConnectors(element);
        if (connectors is null) return false;

        foreach (var connector in ConnectorIterator.Iterate(connectors))
        {
            if (IsPipingPhysicalConnector(connector) && connector.MEPSystem?.Id.Value == systemId)
                return true;
        }

        return false;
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

    private static int CountAllPhysicalConnectors(Element element)
    {
        var count = 0;
        foreach (var connector in ConnectorIterator.Iterate(GetElementConnectors(element)))
        {
            if (connector.ConnectorType != ConnectorType.Logical && connector.IsConnected)
                count++;
        }
        return count;
    }

    private static string? GetElementName(Element element)
    {
        var name = element.Name;
        if (!string.IsNullOrEmpty(name))
            return name;
        return element.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
    }

    private static string? GetMark(Element element)
    {
        return element.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
    }

    private static string? GetTypeMark(Element element)
    {
        var typeId = element.GetTypeId();
        if (typeId == ElementId.InvalidElementId) return null;
        var type = element.Document.GetElement(typeId);
        return type?.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_MARK)?.AsString();
    }

    private Dictionary<string, object?>? BuildMetadata(Element element, NodeKind kind)
    {
        Dictionary<string, object?>? meta = null;

        if (kind is NodeKind.Equipment or NodeKind.Apparatus)
        {
            var mark = GetMark(element);
            if (mark != null)
            {
                meta ??= new();
                meta["Mark"] = mark;
            }
        }
        else if (kind == NodeKind.Terminal)
        {
            var typeMark = GetTypeMark(element);
            if (typeMark != null)
            {
                meta ??= new();
                meta["TypeMark"] = typeMark;
            }
        }

        if (element is MEPCurve pipe)
        {
            meta ??= new();
            foreach (var (key, value) in PipeFacts.OfPipe(pipe)) meta[key] = value;
        }
        else if (kind == NodeKind.Equipment && element is FamilyInstance equipment)
        {
            PipeFacts.AddEquipment(meta ??= new(), equipment, _systemId, levels);
        }

        // Equipment got its level above, by the rules of the hydronic riser drawing.
        if (kind != NodeKind.Equipment) meta = levels.AddLevelMetadata(meta, element);

        return ComponentMetadata.AddTo(meta, element);
    }
}
