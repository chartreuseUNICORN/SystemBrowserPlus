using SbPlus.Core.Model;
using SbPlus.Core.Riser;

namespace SbPlus.Core.Tests.Riser;

/// <summary>
/// Systems CHWS 1 and CHWR 4 of the MEP TechDemo model, read from Revit 2025. Two chillers rise
/// into a header that is capped at one end, on supply and on return; two pumps sit between bullhead
/// tees, and the lines to the building and to the air handler each leave a tee that is capped too.
/// </summary>
internal static class ChilledWater
{
    /// <summary>
    /// Each line is side, node, node, the direction of the tee's connector at each ("-" for
    /// equipment and caps), and the pipes in between as length, or length^ for a riser. T is a tee,
    /// K a cap, V a valve; unit A2-1 is on level 2, one without a number there on level 1.
    /// </summary>
    private const string Lines = """
        S|CH-2|T1352038|-|0 0 -1|5.9 7.2^
        S|CH-1|T1352085|-|0 0 -1|5.9 7.2^
        S|T1352038|K1351902|-1 0 0|-|1.4
        S|T1352038|T1352085|1 0 0|-1 0 0|11.1
        S|T1352085|T1351688|1 0 0|1 0 0|6.3 2.5 23.8
        S|T1351688|CHP-1|0 -1 0|-|1.2 6.8^ 0.7
        S|T1351688|CHP-2|0 1 0|-|1.2 6.8^ 0.7
        S|CHP-1|T1351649|-|0 -1 0|0.7 6.8^ 1.2
        S|CHP-2|T1351649|-|0 1 0|0.7 6.8^ 1.2
        S|T1351649|V1352559|0 0 1|-|0.8^ 0.1
        S|V1352559|T1351665|-|1 0 0|0.2
        S|T1351665|K1351213|0 1 0|-|0.4
        S|T1351665|T1341028|0 -1 0|-1 0 0|84.8 1.8^ 11.9 3.5
        S|T1341028|K1340710|1 0 0|-|3.3
        S|T1341028|AHU-1|0 0 -1|-|5.4^ 3.5
        R|AHU-1|T1341067|-|0 0 -1|3.2 3.1^
        R|T1341067|K1340708|1 0 0|-|3.7
        R|T1341067|T1352109|-1 0 0|-1 0 0|3.8 12.2 1.8^ 86.8 11
        R|T1352109|CH-2|0 0 -1|-|8.9^ 6.7
        R|T1352109|T1352151|1 0 0|-1 0 0|11.1
        R|T1352151|CH-1|0 0 -1|-|8.9^ 6.7
        R|T1352151|K1351873|1 0 0|-|5.1
        """;

    /// <param name="directions">False leaves out the connector directions, as for a model that lacks them.</param>
    public static SystemGraph Read(bool directions = true, string lines = Lines)
    {
        var nodes = new Dictionary<string, SysNode>();
        var edges = new List<SysEdge>();
        long next = 1;
        foreach (var line in lines.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var part = line.Split('|');
            var side = part[0] == "S" ? PipeData.Supply : PipeData.Return;
            var chain = new List<string> { part[1] };
            foreach (var pipe in part[5].Split(' '))
            {
                var length = Number(pipe.TrimEnd('^'));
                chain.Add($"pipe{next}");
                nodes[chain[^1]] = Node(chain[^1], NodeKind.Segment, NodeRole.None, new()
                {
                    [PipeData.Length] = length, [PipeData.Rise] = pipe.EndsWith("^", StringComparison.Ordinal) ? length : 0.0, [PipeData.Size] = "2\"",
                });
            }

            chain.Add(part[2]);
            foreach (var id in new[] { part[1], part[2] })
                if (!nodes.ContainsKey(id)) nodes[id] = Component(id);
            for (var i = 1; i < chain.Count; i++)
            {
                edges.Add(new SysEdge
                {
                    SourceId = chain[i - 1], TargetId = chain[i], Kind = EdgeKind.Modeled, ColorHex = side == PipeData.Supply ? "#0A4FC4" : "#CF5A12",
                    SourceEnd = i == 1 ? End(part[3]) : null, TargetEnd = i == chain.Count - 1 ? End(part[4]) : null,
                    Metadata = new Dictionary<string, object?> { [PipeData.Side] = side },
                });
            }
        }

        return new SystemGraph
        {
            SystemTypeName = "CHW", Discipline = Discipline.Piping, RootNodeId = "CH-1", Classifications = ["SupplyHydronic", "ReturnHydronic"],
            Nodes = [.. nodes.Values], Edges = edges,
        };

        SysNode Node(string id, NodeKind kind, NodeRole role, Dictionary<string, object?> metadata) =>
            new() { Id = id, ElementId = next++, Kind = kind, Role = role, Name = id, Metadata = metadata, Category = id[0] == 'V' ? "Pipe Accessories" : "" };

        SysNode Component(string id) => id[0] switch
        {
            'T' => Node(id, NodeKind.Junction, NodeRole.None, new() { ["PartType"] = "Tee" }),
            'K' => Node(id, NodeKind.InlineComponent, NodeRole.None, new() { ["PartType"] = "Cap" }),
            'V' => Node(id, NodeKind.Apparatus, NodeRole.None, new() { ["Family"] = "Control Valve" }),
            'A' => Node(id, NodeKind.Equipment, NodeRole.Load, new() { ["Mark"] = id, [PipeData.Level] = $"Level {Level(id)}", [PipeData.LevelElevation] = 12.0 * Level(id), [PipeData.Z] = 2.3 }),
            _ when id.StartsWith("CHP") => Node(id, NodeKind.Equipment, NodeRole.Pump, new() { ["Mark"] = id, ["Family"] = "Inline Pump" }),
            _ => Node(id, NodeKind.Equipment, NodeRole.HeatTransfer, new() { ["Mark"] = id, ["Family"] = "Air-Cooled Chiller", [PipeData.Z] = 1.6 }),
        };

        EdgeEndpoint? End(string direction)
        {
            if (!directions || direction == "-") return null;
            var xyz = direction.Split(' ').Select(Number).ToArray();
            return new EdgeEndpoint { ConnectorId = 0, WorldNormal = new Vector3(xyz[0], xyz[1], xyz[2]) };
        }

        static int Level(string id) => char.IsDigit(id[1]) ? id[1] - '0' : 1;
        static double Number(string text) => double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
    }
}
