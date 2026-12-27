using System.Globalization;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Settings;

namespace SbPlus.Core.Layout;

public static class MsaglGraphAdapter
{
    internal static readonly Color CriticalPathColor = new(220, 50, 50);

    // The WPF viewer clamps any node whose text-derived size falls below GraphAttr's
    // default MinNodeWidth/MinNodeHeight (13.5 x 9), and Shape.Diamond doubles that
    // extent — so hidden-label symbols (junctions, segments) end up sized by that
    // clamp instead of by their LabelMargin. Labelled nodes are always wider than
    // this floor anyway, so lowering it only affects symbol-only/hidden-label nodes.
    private const double MinSymbolNodeSize = 3;

    public static Graph ToDrawingGraph(SystemGraph systemGraph, DisciplineSettings? settings = null)
    {
        var graph = new Graph(systemGraph.SystemTypeName);
        graph.Attr.MinNodeWidth = MinSymbolNodeSize;
        graph.Attr.MinNodeHeight = MinSymbolNodeSize;

        var edges = systemGraph.RootNodeId != null
            ? systemGraph.Edges
            : OrientEdgesFromRoot(systemGraph);

        var cpElements = systemGraph.CriticalPath?.ElementIds;
        var nodeElementMap = cpElements is not null
            ? systemGraph.Nodes.ToDictionary(n => n.Id, n => n.ElementId)
            : null;

        var ds = settings ?? DefaultSettingsFor(systemGraph.Discipline);

        var effective = LayoutSelector.Resolve(systemGraph, ds);
        if (effective == LayoutDirection.Riser)
            graph.UserData = new RiserDiagram
            {
                Graph = systemGraph,
                MinDrop = ds.RiserMinDrop,
                EqualLengthTolerance = ds.RiserEqualLengthPercent / 100,
            };
        else if (effective == LayoutDirection.PlumbingRiser)
            // Everything but the risers themselves runs along its floor.
            graph.UserData = new ConstructivePlan { Graph = systemGraph, Placer = new PlumbingRiserLayout(), Horizontal = true };
        else if (effective == LayoutDirection.ElectricalOneLine)
            graph.UserData = new ConstructivePlan
            {
                Graph = systemGraph,
                Placer = new OneLineLayout(new OneLineLayoutOptions { SlotOrder = ds.OneLine.SlotOrder }),
                Horizontal = false,
                LinesFollowRows = true,
            };

        else if (effective == LayoutDirection.DuctTree)
        {
            // The same way round as the ordinary layout draws these two settings.
            var horizontal = ds.Layout == LayoutDirection.SugiyamaTopToBottom;
            graph.UserData = new ConstructivePlan
            {
                Graph = systemGraph, Placer = new DuctTreeLayout(horizontal), Horizontal = horizontal, RunsTurn = true,
            };
        }

        foreach (var node in systemGraph.Nodes)
        {
            // With symbols on, a component looks the same in every discipline; roles exist on piping only.
            var config = EffectiveConfigResolver.Resolve(
                node.Kind, node.Category, ds, ds.UseComponentSymbols ? NodeRole.None : node.Role);
            var msaglNode = graph.AddNode(node.Id);
            msaglNode.LabelText = LabelResolver.Resolve(node, config.Label);
            if (effective == LayoutDirection.Riser)
                msaglNode.LabelText = PipeData.Label(node, msaglNode.LabelText, ds);
            ApplyNodeStyle(msaglNode, config);

            if (cpElements?.Contains(node.ElementId) == true)
            {
                msaglNode.Attr.Color = CriticalPathColor;
                msaglNode.Attr.LineWidth = 3;
            }
        }

        var passThroughNodes = systemGraph.Discipline == Discipline.Electrical
            ? null
            : FindPassThroughNodes(systemGraph);

        foreach (var edge in edges)
        {
            var msaglEdge = graph.AddEdge(edge.SourceId, edge.TargetId);
            if (passThroughNodes is not null)
            {
                ApplyFlowArrow(msaglEdge, edge, passThroughNodes);
            }

            if (edge.Kind == EdgeKind.Logical)
            {
                msaglEdge.Attr.AddStyle(Style.Dashed);
            }

            if (TryParseColorHex(edge.ColorHex, out var r, out var g, out var b))
            {
                msaglEdge.Attr.Color = new Color(r, g, b);
            }

            if (nodeElementMap is not null
                && IsCriticalPathEdge(edge, nodeElementMap, systemGraph.CriticalPath!))
            {
                msaglEdge.Attr.Color = CriticalPathColor;
                msaglEdge.Attr.LineWidth = 3;
            }

            msaglEdge.UserData = edge;
        }

        if (effective == LayoutDirection.ProcessLoop)
        {
            ProcessLoopLayout.Configure(graph, systemGraph);
            return graph;
        }

        var sugiyamaSettings = new Microsoft.Msagl.Layout.Layered.SugiyamaLayoutSettings();
        sugiyamaSettings.NodeSeparation = 30;
        sugiyamaSettings.LayerSeparation = 50;

        if (effective == LayoutDirection.SugiyamaTopToBottom)
            sugiyamaSettings.Transformation = PlaneTransformation.Rotation(-Math.PI / 2);

        graph.LayoutAlgorithmSettings = sugiyamaSettings;

        return graph;
    }

    /// <summary>
    /// Puts the arrowhead at the end the fluid actually flows to. MSAGL draws a head at every
    /// edge's target unless told otherwise, and edges point away from the root rather than along
    /// the flow, so both ends are always set explicitly; unknown flow gets no arrow at all.
    /// Edges flowing into plain pipe or a two-port fitting get none either, which leaves one
    /// arrow per run whether or not the graph is compacted.
    /// </summary>
    private static void ApplyFlowArrow(Edge msaglEdge, SysEdge edge, HashSet<string> passThroughNodes)
    {
        var flow = EdgeFlow.Get(edge);
        msaglEdge.Attr.ArrowheadAtTarget =
            flow == FlowSense.Forward && !passThroughNodes.Contains(edge.TargetId)
                ? ArrowStyle.Normal
                : ArrowStyle.None;
        msaglEdge.Attr.ArrowheadAtSource =
            flow == FlowSense.Reverse && !passThroughNodes.Contains(edge.SourceId)
                ? ArrowStyle.Normal
                : ArrowStyle.None;
    }

    private static HashSet<string> FindPassThroughNodes(SystemGraph graph)
    {
        var degree = new Dictionary<string, int>();
        foreach (var edge in graph.Edges)
        {
            degree[edge.SourceId] = degree.GetValueOrDefault(edge.SourceId) + 1;
            degree[edge.TargetId] = degree.GetValueOrDefault(edge.TargetId) + 1;
        }

        return graph.Nodes
            .Where(n => n.Kind is NodeKind.Segment or NodeKind.InlineComponent
                && degree.GetValueOrDefault(n.Id) == 2)
            .Select(n => n.Id)
            .ToHashSet();
    }

    private static DisciplineSettings DefaultSettingsFor(Discipline discipline) =>
        new()
        {
            Layout = discipline == Discipline.Electrical
                ? LayoutDirection.SugiyamaTopToBottom
                : LayoutDirection.SugiyamaLeftToRight,
        };

    private static void ApplyNodeStyle(Node msaglNode, NodeSymbolConfig config)
    {
        msaglNode.Attr.Shape = MapShape(config.Shape);
        msaglNode.Attr.FillColor = ToMsaglColor(config.FillColor);
        msaglNode.Attr.Color = ToMsaglColor(config.OutlineColor);
        msaglNode.Attr.LabelMargin = config.LabelMargin;

        if (config.Shape == SymbolShape.RoundedBox)
        {
            msaglNode.Attr.XRadius = 5;
            msaglNode.Attr.YRadius = 5;
        }

        if (!config.Label.Visible)
        {
            msaglNode.Label.FontSize = config.Label.FontSize;
            msaglNode.Label.FontColor = ToMsaglColor(config.FillColor);
            msaglNode.LabelText = " ";
        }
    }

    internal static Color ToMsaglColor(SymbolColor c) => new(c.A, c.R, c.G, c.B);

    private static Shape MapShape(SymbolShape shape) => shape switch
    {
        SymbolShape.Box => Shape.Box,
        SymbolShape.Diamond => Shape.Diamond,
        SymbolShape.Circle => Shape.Circle,
        SymbolShape.DoubleCircle => Shape.DoubleCircle,
        SymbolShape.RoundedBox => Shape.Box,
        SymbolShape.Ellipse => Shape.Ellipse,
        _ => Shape.Box,
    };

    /// <summary>Points every edge away from the root. Internal for tests.</summary>
    internal static IReadOnlyList<SysEdge> OrientEdgesFromRoot(SystemGraph graph)
    {
        if (graph.Edges.Count == 0 || graph.Nodes.Count == 0)
            return graph.Edges;

        var rootId = FindRootNodeId(graph);
        if (rootId is null)
            return graph.Edges;

        var adjacency = new Dictionary<string, List<(string neighbor, int edgeIndex)>>();
        foreach (var node in graph.Nodes)
            adjacency[node.Id] = [];

        for (int i = 0; i < graph.Edges.Count; i++)
        {
            var e = graph.Edges[i];
            if (adjacency.ContainsKey(e.SourceId))
                adjacency[e.SourceId].Add((e.TargetId, i));
            if (adjacency.ContainsKey(e.TargetId))
                adjacency[e.TargetId].Add((e.SourceId, i));
        }

        var visited = new HashSet<string>();
        var edgeDirection = new Dictionary<int, (string from, string to)>();
        var queue = new Queue<string>();
        queue.Enqueue(rootId);
        visited.Add(rootId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var (neighbor, edgeIndex) in adjacency.GetValueOrDefault(current, []))
            {
                if (!edgeDirection.ContainsKey(edgeIndex))
                    edgeDirection[edgeIndex] = (current, neighbor);
                if (visited.Add(neighbor))
                    queue.Enqueue(neighbor);
            }
        }

        var result = new List<SysEdge>(graph.Edges.Count);
        for (int i = 0; i < graph.Edges.Count; i++)
        {
            var edge = graph.Edges[i];
            if (edgeDirection.TryGetValue(i, out var dir))
            {
                // Reversed() carries the endpoints and the flow direction across with the ids.
                result.Add(dir.from == edge.SourceId ? edge : edge.Reversed());
            }
            else
            {
                result.Add(edge);
            }
        }

        return result;
    }

    private static string? FindRootNodeId(SystemGraph graph)
    {
        var degree = new Dictionary<string, int>();
        foreach (var node in graph.Nodes)
            degree[node.Id] = 0;
        foreach (var edge in graph.Edges)
        {
            if (degree.ContainsKey(edge.SourceId)) degree[edge.SourceId]++;
            if (degree.ContainsKey(edge.TargetId)) degree[edge.TargetId]++;
        }

        string? bestEquipment = null;
        int bestEquipmentDegree = -1;
        string? bestAny = null;
        int bestAnyDegree = -1;

        foreach (var node in graph.Nodes)
        {
            var d = degree.GetValueOrDefault(node.Id, 0);
            if (node.Kind == NodeKind.Equipment && d > bestEquipmentDegree)
            {
                bestEquipment = node.Id;
                bestEquipmentDegree = d;
            }
            if (d > bestAnyDegree)
            {
                bestAny = node.Id;
                bestAnyDegree = d;
            }
        }

        return bestEquipment ?? bestAny;
    }

    private static bool IsCriticalPathEdge(SysEdge edge, IReadOnlyDictionary<string, long> nodeElementMap, CriticalPathInfo cp)
    {
        if (nodeElementMap.TryGetValue(edge.SourceId, out var srcElem)
            && nodeElementMap.TryGetValue(edge.TargetId, out var tgtElem)
            && cp.ElementSections.TryGetValue(srcElem, out var srcSections)
            && cp.ElementSections.TryGetValue(tgtElem, out var tgtSections)
            && srcSections.Any(tgtSections.Contains))
        {
            return true;
        }

        foreach (var inline in edge.InlineComponents)
        {
            if (cp.ElementIds.Contains(inline.ElementId))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool TryParseColorHex(string? hex, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        if (hex is null || hex.Length != 7 || hex[0] != '#') return false;
        if (!byte.TryParse(hex.AsSpan(1, 2), NumberStyles.HexNumber, null, out r)) return false;
        if (!byte.TryParse(hex.AsSpan(3, 2), NumberStyles.HexNumber, null, out g)) return false;
        if (!byte.TryParse(hex.AsSpan(5, 2), NumberStyles.HexNumber, null, out b)) return false;
        return true;
    }
}
