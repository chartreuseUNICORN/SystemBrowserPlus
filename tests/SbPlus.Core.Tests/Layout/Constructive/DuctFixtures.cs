using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using SbPlus.Core.Tests.Riser;

namespace SbPlus.Core.Tests.Layout.Constructive;

/// <summary>Duct systems with connectors placed and directed the way Revit reports them.</summary>
internal static class DuctFixtures
{
    /// <summary>
    /// Supply system SA 1 of the MEP TechDemo model, read from Revit 2025 with plain duct and
    /// fittings folded: one trunk with eight VAV boxes tapped into it, a duct with diffusers behind
    /// each, end caps on nearly all of them. Heights are left out. "#j0" is the first tap on a duct;
    /// connectors 0 and 1 are a duct's ends. T is an air terminal, E equipment, C an end cap.
    /// Lines are: node, node, then connector@origin@direction at each.
    /// </summary>
    private const string Sa1 = """
        1024476j0|1024476j1|4@163.9 -56.8@0 1|6@163.9 -51.7@0 1
        1025405j0|1025405j1|2@151.4 -56.8@0 1|3@151.4 -62.7@0 1
        1025463j0|1025463j1|2@134.4 -56.8@0 1|4@134.4 -52.7@0 1
        1025526j0|1025526j1|4@119 -51.8@0 1|2@119 -56.8@0 1
        1025589j0|1025589j1|2@105.2 -56.8@0 1|3@105.2 -62.7@0 1
        1025652j0|1025652j1|4@92.9 -51.2@0 1|2@92.9 -56.8@0 1
        1025652j1|1025652j2|2@92.9 -56.8@0 1|3@92.9 -62.7@0 1
        1025713j0|1025713j1|7@73.4 -52.7@0 1|5@73.4 -56.8@0 1
        1025774j0|1025774j1|16@44.4 -51.2@0 1|17@44.4 -53.5@0 1
        1028113j0|1028113j1|5@40.4 -58.3@-1 0|4@37.1 -58.3@-1 0
        1045534j0|1045534j1|9@44.4 -62.7@0 1|7@44.4 -60.9@0 1
        1045534j1|1045534j2|7@44.4 -60.9@0 1|8@44.4 -59.3@0 1
        1045534j2|1045534j3|8@44.4 -59.3@0 1|6@44.4 -58.3@0 1
        1023490j0|C1023648|1@165.1 -70.6@1 0|1@165.1 -70.6@-1 0
        1024476j1|C1024503|1@163.9 -50.1@0 1|1@163.9 -50.1@0 -1
        1025405j0|C1025406|1@151.4 -55.6@0 1|1@151.4 -55.6@0 -1
        1025463j1|C1025464|1@134.4 -51.6@0 1|1@134.4 -51.6@0 -1
        1025526j0|C1025527|1@119 -50.2@0 1|1@119 -50.2@0 -1
        1025589j0|C1025590|1@105.2 -55.6@0 1|1@105.2 -55.6@0 -1
        1025652j0|C1025653|1@92.9 -50.3@0 1|1@92.9 -50.3@0 -1
        1025713j0|C1025714|1@73.4 -50.3@0 1|1@73.4 -50.3@0 -1
        1025774j0|C1025775|1@44.4 -50.6@0 1|1@44.4 -50.6@0 -1
        1026781j0|C1028081|1@27 -58.3@-1 0|1@27 -58.3@1 0
        E1025588|1025589j1|2@105.2 -65.1@0 1|0@105.2 -65.1@0 -1
        E1024437|1044913j0|2@163.9 -65.1@0 1|0@163.9 -65.1@0 -1
        E1025462|1044869j0|2@134.4 -65.1@0 1|0@134.4 -64.7@0 -1
        E1025525|1045030j0|2@119 -65.1@0 1|0@119 -64.7@0 -1
        E1025712|1045339j0|2@73.4 -65.1@0 1|0@73.4 -65@0 -1
        E1025404|1025405j1|2@151.4 -65.1@0 1|0@151.4 -64.7@0 -1
        E1025651|1025652j2|2@92.9 -65.1@0 1|0@92.9 -64.7@0 -1
        E1025773|1045534j0|2@44.4 -65@0 1|0@44.4 -64.8@0 -1
        1025463j0|1044869j0|0@134.4 -61.6@0 -1|1@134.4 -61.6@0 1
        1024476j0|1044913j0|0@163.9 -61.6@0 -1|1@163.9 -61.6@0 1
        1025526j1|1045030j0|0@119 -61.1@0 -1|1@119 -61.1@0 1
        1025713j1|1045339j0|0@73.4 -61@0 -1|1@73.4 -61@0 1
        1028113j0|1045534j3|0@43.3 -58.3@1 0|6@44.4 -58.3@0 1
        1025774j1|1045534j3|0@44.4 -55.9@0 -1|1@44.4 -56.7@0 1
        1026781j0|1028113j1|0@35.9 -58.3@1 0|1@36.1 -58.3@-1 0
        E1023011|1026642j0|18@16.6 -70.6@0 0|0@17.3 -70.6@-1 0
        1023490j0|1026321j0|0@152.6 -70.6@-1 0|1@152.4 -70.6@1 0
        1026321j0|1026360j0|0@136.1 -70.6@-1 0|1@135.9 -70.6@1 0
        1026360j0|1026398j0|0@120.6 -70.6@-1 0|1@120.4 -70.6@1 0
        1026398j0|1026459j0|0@106.6 -70.6@-1 0|1@106.4 -70.6@1 0
        1026459j0|1026571j0|0@94.6 -70.6@-1 0|1@94.4 -70.6@1 0
        1026571j0|1026623j0|0@76.6 -70.6@-1 0|1@76.4 -70.6@1 0
        1026623j0|1026642j0|0@46.4 -70.6@-1 0|1@45.5 -70.6@1 0
        1026321j0|E1025404|3@151.4 -70.6@1 0|1@151.4 -66.8@0 -1
        1026360j0|E1025462|8@134.4 -70.6@1 0|1@134.4 -66.8@0 -1
        1026398j0|E1025525|3@119 -70.6@1 0|1@119 -66.8@0 -1
        1026571j0|E1025651|3@92.9 -70.6@1 0|1@92.9 -66.8@0 -1
        E1024437|1023490j0|1@163.9 -66.8@0 -1|2@163.9 -70.6@1 0
        E1025712|1026623j0|1@73.4 -66.8@0 -1|4@73.4 -70.6@1 0
        E1025588|1026459j0|1@105.2 -66.8@0 -1|6@105.2 -70.6@1 0
        E1025773|1026642j0|1@44.4 -66.9@0 -1|3@44.4 -70.6@1 0
        1025589j0|T1025586|2@105.2 -56.8@0 1|0@110.3 -56.8@0 0
        T1025587|1025589j1|0@110.3 -66.7@0 0|3@105.2 -62.7@0 1
        1026781j0|T1026697|4@27.6 -58.3@-1 0|0@27.6 -61.6@0 0
        1028113j1|T1026673|4@37.1 -58.3@-1 0|0@37.1 -61.6@0 0
        T1022856|1024476j0|0@169.4 -56.8@0 0|4@163.9 -56.8@0 1
        T1022913|1044913j0|0@169.4 -66.7@0 0|2@163.9 -62.7@0 1
        T1025402|1025405j0|0@156.9 -56.8@0 0|2@151.4 -56.8@0 1
        T1025403|1025405j1|0@156.9 -66.7@0 0|3@151.4 -62.7@0 1
        T1025460|1025463j0|0@139.9 -56.8@0 0|2@134.4 -56.8@0 1
        T1025461|1044869j0|0@139.9 -66.7@0 0|2@134.4 -62.7@0 1
        T1025523|1025526j1|0@124.5 -56.8@0 0|2@119 -56.8@0 1
        T1025524|1045030j0|0@124.5 -66.7@0 0|2@119 -62.7@0 1
        T1025649|1025652j1|0@98.4 -56.8@0 0|2@92.9 -56.8@0 1
        T1025650|1025652j2|0@98.4 -66.7@0 0|3@92.9 -62.7@0 1
        T1025710|1025713j1|0@80.4 -56.8@0 0|5@73.4 -56.8@0 1
        T1025711|1045339j0|0@80.4 -66.7@0 0|2@73.4 -62.7@0 1
        T1025771|1025774j1|0@49.9 -56.8@0 0|17@44.4 -53.5@0 1
        T1025772|1045534j0|0@49.9 -66.7@0 0|9@44.4 -62.7@0 1
        T1025842|1045534j2|0@63.4 -56.8@0 0|8@44.4 -59.3@0 1
        T1025843|1045534j1|0@63.4 -66.7@0 0|7@44.4 -60.9@0 1
        T1044525|1024476j1|0@165.9 -44.7@0 0|6@163.9 -51.7@0 1
        T1044587|1028113j0|0@32.9 -44.7@0 0|5@40.4 -58.3@-1 0
        T1044625|1025463j1|0@143.7 -44.7@0 0|4@134.4 -52.7@0 1
        T1044628|1025526j0|0@121.5 -44.7@0 0|4@119 -51.8@0 1
        T1044631|1025652j0|0@99.4 -44.7@0 0|4@92.9 -51.2@0 1
        T1044634|1025713j0|0@77.2 -44.7@0 0|7@73.4 -52.7@0 1
        T1044637|1025774j0|0@55 -44.7@0 0|16@44.4 -51.2@0 1
        """;

    public static SystemGraph SupplyAir() => Read(Sa1, "E1023011");

    public static SystemGraph Read(string lines, string root)
    {
        var edges = lines.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split('|')).ToList();
        var taps = new Dictionary<string, int>();
        foreach (var e in edges)
        {
            foreach (var (id, end) in new[] { (e[0], End(e[2])), (e[1], End(e[3])) })
                if (IsTapped(id) && end.ConnectorId > 1) taps[id] = end.ConnectorId;
        }

        return new SystemGraph
        {
            SystemTypeName = "Supply Air", Discipline = Discipline.Duct, RootNodeId = root, Classifications = ["SupplyAir"],
            Nodes = edges.SelectMany(e => e.Take(2)).Distinct().Select(id => new SysNode
            {
                Id = id,
                ElementId = long.Parse(id.Split('j')[0].TrimStart('T', 'E', 'C', 'F')),
                Kind = id[0] switch
                {
                    'T' => NodeKind.Terminal, 'E' => NodeKind.Equipment, 'C' => NodeKind.InlineComponent, _ => NodeKind.Junction,
                },
                Name = id[0] == 'C' ? "Standard" : id,
                Category = id[0] switch { 'T' => "Air Terminals", 'E' => "Mechanical Equipment", 'C' => "Duct Fittings", _ => "Ducts" },
                Metadata = Metadata(id),
            }).ToList(),
            Edges = edges.Select(e => new SysEdge
            {
                SourceId = e[0], TargetId = e[1], Kind = EdgeKind.Modeled, SourceEnd = End(e[2]), TargetEnd = End(e[3]),
            }).ToList(),
        };

        static bool IsTapped(string id) => char.IsDigit(id[0]);

        Dictionary<string, object?> Metadata(string id)
        {
            if (IsTapped(id)) return new() { ["TapIndex"] = 0, [DuctTreeLayout.TapConnectorKey] = taps[id] };
            return id[0] switch
            {
                'C' => new() { ["PartType"] = "Cap", ["Family"] = "Rectangular Endcap" },
                'E' when id != root => new() { ["Family"] = "VAV Terminal Unit", ["Mark"] = "VAV" },
                'F' => new() { ["PartType"] = "Tee" },
                'T' => new() { ["TypeMark"] = "A" },
                _ => [],
            };
        }
    }

    private static EdgeEndpoint End(string text)
    {
        var parts = text.Split('@');
        return new EdgeEndpoint { ConnectorId = int.Parse(parts[0]), WorldOrigin = Vector(parts[1]), WorldNormal = Vector(parts[2]) };
    }

    private static Vector3 Vector(string text)
    {
        var xy = text.Split(' ').Select(n => double.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return new Vector3(xy[0], xy[1], 0);
    }

    public static Graph Draw(SystemGraph system, DisciplineSettings? settings = null)
    {
        settings ??= new DisciplineSettings();
        var graph = MsaglGraphAdapter.ToDrawingGraph(system, settings);
        SymbolComposer.Attach(graph, system, settings);
        SchematicLayoutEngine.Layout(graph, Plant.Measure);
        return graph;
    }
}
