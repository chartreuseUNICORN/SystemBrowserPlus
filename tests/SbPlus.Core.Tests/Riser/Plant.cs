using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;

namespace SbPlus.Core.Tests.Riser;

/// <summary>Builds hydronic systems the way the extractor reports them, one pipe per connection.</summary>
internal sealed class Plant
{
    private readonly List<SysNode> _nodes = [];
    private readonly List<SysEdge> _edges = [];
    private long _next = 1;

    private Plant Node(string id, NodeKind kind, NodeRole role, Dictionary<string, object?> metadata)
    {
        _nodes.Add(new SysNode { Id = id, ElementId = _next++, Kind = kind, Role = role, Name = id, Metadata = metadata });
        return this;
    }

    public Plant Chiller(string id) => Node(id, NodeKind.Equipment, NodeRole.HeatTransfer,
        new() { ["Mark"] = id, [PipeData.Flow] = "240 GPM", [PipeData.Z] = 3.0 });

    public Plant Pump(string id) => Node(id, NodeKind.Equipment, NodeRole.Pump,
        new() { ["Mark"] = id, [PipeData.Flow] = "240 GPM", ["Family"] = "Inline Pump" });

    public Plant Load(string id, int level, NodeRole role = NodeRole.Load, double z = 10) => Node(id, NodeKind.Equipment, role,
        new() { ["Mark"] = id, [PipeData.Flow] = "160 GPM", [PipeData.Level] = $"Level {level}", [PipeData.LevelElevation] = 12.0 * level, [PipeData.Z] = 12.0 * level + z });

    public Plant Valve(string id) => Node(id, NodeKind.Apparatus, NodeRole.None, new() { ["PartType"] = "ValveNormal", ["Family"] = "Gate Valve" });
    public Plant Tee(params string[] ids)
    {
        foreach (var id in ids) Node(id, NodeKind.Junction, NodeRole.None, new() { ["PartType"] = "Tee" });
        return this;
    }

    public Plant Supply(string path, double length = 10, string size = "4\"") => Pipe(path, PipeData.Supply, "#0A4FC4", length, size, 0);
    public Plant Return(string path, double length = 10, string size = "4\"") => Pipe(path, PipeData.Return, "#CF5A12", length, size, 0);

    /// <summary>A line of two pipes, the second dropping (or rising) to the equipment named last.</summary>
    public Plant Drop(string path, bool isReturn, double height, double pipeZ)
    {
        var ends = path.Split(' ');
        return Pipe(path, isReturn ? PipeData.Return : PipeData.Supply, isReturn ? "#CF5A12" : "#0A4FC4", 10, "3\"", height, pipeZ, ends[^1]);
    }

    private Plant Pipe(string path, string side, string color, double length, string size, double drop, double pipeZ = 0, string? _ = null)
    {
        var ends = path.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 1; i < ends.Length; i++)
        {
            var chain = new List<string> { ends[i - 1] };
            Segment(length, 0, 0);
            if (drop > 0) Segment(drop, drop, pipeZ);
            chain.Add(ends[i]);
            for (var j = 1; j < chain.Count; j++)
            {
                _edges.Add(new SysEdge
                {
                    SourceId = chain[j - 1], TargetId = chain[j], Kind = EdgeKind.Modeled, ColorHex = color,
                    Metadata = new Dictionary<string, object?> { [PipeData.Side] = side },
                });
            }

            void Segment(double l, double rise, double z)
            {
                var id = $"pipe{_next}";
                Node(id, NodeKind.Segment, NodeRole.None,
                    new() { [PipeData.Length] = l, [PipeData.Rise] = rise, [PipeData.Z] = z, [PipeData.Size] = size });
                chain.Add(id);
            }
        }

        return this;
    }

    public SystemGraph Build() => new()
    {
        SystemTypeName = "CHW", Discipline = Discipline.Piping, RootNodeId = _nodes[0].Id,
        Nodes = _nodes, Edges = _edges, Classifications = ["SupplyHydronic", "ReturnHydronic"],
    };

    /// <summary>
    /// The same system as a model with known flow gives it. The fixtures name every line in the
    /// direction of the water, so that is the default; other choices give flow that makes no sense.
    /// </summary>
    public static SystemGraph WithFlow(SystemGraph system, Func<SysEdge, FlowSense>? sense = null) =>
        system with { Edges = system.Edges.Select(e => EdgeFlow.With(e, sense?.Invoke(e) ?? FlowSense.Forward)).ToList() };

    public Graph Draw() => Draw(Build());

    public static Graph Draw(SystemGraph system, SymbolCatalog? catalog = null)
    {
        system = GraphCompactor.Compact(system);
        var settings = new DisciplineSettings();
        var graph = MsaglGraphAdapter.ToDrawingGraph(system, settings);
        SymbolComposer.Attach(graph, system, settings, catalog);
        SchematicLayoutEngine.Layout(graph, Measure);
        return graph;
    }

    public static (double, double) Measure(string text, double size)
    {
        var lines = text.Split('\n');
        return (lines.Max(l => l.Length) * size * 0.55, lines.Length * size * 1.17);
    }

    // ------------------------------------------------------------ systems from the approved rules

    private static Plant TwoChillers() => new Plant().Chiller("CH-1").Chiller("CH-2");

    public static Plant OneLoop() => TwoChillers().Pump("P-1").Pump("P-2").Load("AHU-1", 1).Tee("a", "b", "c", "r")
        .Supply("CH-1 a").Supply("CH-2 a").Supply("a b").Supply("b P-1").Supply("b P-2")
        .Supply("P-1 c").Supply("P-2 c", 25).Supply("c AHU-1")
        .Return("AHU-1 r").Return("r CH-1").Return("r CH-2", 25);

    public static Plant PrimarySecondary() => TwoChillers()
        .Pump("P-1").Pump("P-2").Pump("P-3").Pump("P-4").Load("AHU-1", 1).Load("AHU-2", 2).Load("AHU-3", 3)
        .Tee("a", "b", "c", "d", "e", "f", "s1", "s2", "r1", "r2", "x", "r0")
        .Supply("CH-1 a").Supply("CH-2 a", 25).Supply("a b").Supply("b P-1").Supply("b P-2", 25)
        .Supply("P-1 c").Supply("P-2 c", 25).Supply("c d").Supply("d e").Supply("e P-3").Supply("e P-4", 25)
        .Supply("P-3 f").Supply("P-4 f", 25).Supply("f s1").Supply("s1 AHU-1").Supply("s1 s2").Supply("s2 AHU-2").Supply("s2 AHU-3", 25)
        .Return("AHU-3 r2", 25).Return("AHU-2 r2").Return("r2 r1").Return("AHU-1 r1").Return("r1 x").Return("x r0").Return("r0 CH-1").Return("r0 CH-2", 25)
        .Supply("d x");

    public static Plant ReverseReturn() => new Plant().Chiller("CH-1").Load("AHU-1", 1).Load("AHU-2", 2).Load("AHU-3", 3)
        .Tee("s1", "s2", "r1", "r2")
        .Supply("CH-1 s1").Supply("s1 AHU-1").Supply("s1 s2").Supply("s2 AHU-2").Supply("s2 AHU-3", 25)
        .Return("AHU-1 r1", 25).Return("AHU-2 r1").Return("r1 r2").Return("AHU-3 r2").Return("r2 CH-1", 40);

    /// <summary>Four pumps: the suction header feeds P-1 first; the discharge leaves at the given end or in the middle.</summary>
    public static Plant FourPumps(string kind)
    {
        var p = new Plant().Chiller("CH-1").Pump("P-1").Pump("P-2").Pump("P-3").Pump("P-4").Load("AHU-1", 1).Load("AHU-2", 2)
            .Tee("a", "b", "c", "x", "y", "z", "s", "r");
        _ = kind switch
        {
            "direct" => p.Supply("CH-1 a P-1").Supply("a b P-2").Supply("b c P-3").Supply("c P-4", 25)
                .Supply("P-1 x").Supply("P-2 y x").Supply("P-3 z y").Supply("P-4 z", 25).Supply("x s"),
            "reverse" => p.Supply("CH-1 a P-1").Supply("a b P-2").Supply("b c P-3").Supply("c P-4", 25)
                .Supply("P-1 x", 25).Supply("P-2 x").Supply("x y").Supply("P-3 y").Supply("y z").Supply("P-4 z").Supply("z s"),
            _ => p.Supply("CH-1 a b").Supply("a c").Supply("b P-1").Supply("b P-2").Supply("c P-3").Supply("c P-4")
                .Supply("P-1 x").Supply("P-2 x").Supply("P-3 y").Supply("P-4 y").Supply("x z").Supply("y z").Supply("z s"),
        };
        return p.Supply("s AHU-1").Supply("s AHU-2", 25).Return("AHU-1 r").Return("AHU-2 r", 25).Return("r CH-1");
    }

    public static Plant LoopOffLoop() => TwoChillers().Pump("P-1").Pump("P-2").Pump("P-3")
        .Load("HX-1", 1, NodeRole.HeatTransfer).Load("AHU-1", 2).Load("AHU-2", 3).Load("FCU-1", 1).Load("FCU-2", 2).Load("FCU-3", 3)
        .Tee("a", "b", "c", "s1", "s2", "r1", "r2", "r0", "t1", "t2", "u1", "u2")
        .Supply("CH-1 a").Supply("CH-2 a", 25).Supply("a b").Supply("b P-1").Supply("b P-2", 25).Supply("P-1 c").Supply("P-2 c", 25)
        .Supply("c s1").Supply("s1 HX-1").Supply("s1 s2").Supply("s2 AHU-1").Supply("s2 AHU-2", 25)
        .Return("AHU-2 r2", 25).Return("AHU-1 r2").Return("r2 r1").Return("HX-1 r1").Return("r1 r0").Return("r0 CH-1").Return("r0 CH-2", 25)
        .Supply("HX-1 P-3 t1").Supply("t1 FCU-1").Supply("t1 t2").Supply("t2 FCU-2").Supply("t2 FCU-3", 25)
        .Return("FCU-3 u2", 25).Return("FCU-2 u2").Return("u2 u1").Return("FCU-1 u1").Return("u1 HX-1");

    /// <summary>
    /// Boilers with a circulator each, raised above its boiler, on the return or the supply side.
    /// The other side is left out, or has two pumps of its own that serve all boilers.
    /// </summary>
    public static Plant BoilerPumps(int boilers, bool onReturn, bool otherSide, int perBoiler = 1, int without = 0)
    {
        var p = new Plant();
        for (var i = 1; i <= boilers; i++) p.Chiller($"B-{i}");
        p.Load("AHU-1", 1).Load("AHU-2", 2);
        Side(onReturn);
        if (otherSide) Side(!onReturn);
        return p;

        void Side(bool isReturn)
        {
            Plant Line(string path, double length = 10) => isReturn
                ? p.Return(string.Join(' ', Enumerable.Reverse(path.Split(' '))), length) : p.Supply(path, length);
            var s = isReturn ? "r" : "s";
            for (var i = 1; i <= boilers; i++)
            {
                if (i < boilers) p.Tee($"{s}{i}");
                var tee = $"{s}{Math.Min(i, boilers - 1)}";
                if (i > 1 && i < boilers) Line($"{tee} {s}{i - 1}");
                if (isReturn != onReturn || i > boilers - without) Line($"B-{i} {tee}", 5 + 5 * i);
                else if (perBoiler == 1)
                {
                    p.Pump($"P-{i}");
                    if (isReturn) p.Return($"{tee} P-{i}").Drop($"P-{i} B-{i}", true, 6, 9);
                    else p.Drop($"B-{i} P-{i}", false, 6, 9).Supply($"P-{i} {tee}");
                }
                else
                {
                    p.Tee($"{s}x{i}", $"{s}y{i}").Pump($"P-{i}a").Pump($"P-{i}b");
                    Line($"B-{i} {s}x{i}");
                    Line($"{s}x{i} P-{i}a {s}y{i}");
                    Line($"{s}x{i} P-{i}b {s}y{i}", 25);
                    Line($"{s}y{i} {tee}");
                }
            }

            var main = $"{s}1";
            if (isReturn != onReturn)
            {
                p.Tee($"{s}p", $"{s}q").Pump($"HWP-1{s}").Pump($"HWP-2{s}");
                Line($"{main} {s}p");
                Line($"{s}p HWP-1{s} {s}q");
                Line($"{s}p HWP-2{s} {s}q", 25);
                main = $"{s}q";
            }

            p.Tee($"{s}l");
            Line($"{main} {s}l");
            Line($"{s}l AHU-1");
            Line($"{s}l AHU-2", 25);
        }
    }

    /// <summary>One unit on the floor under its pipes with a valve on the branch, one hung beside them.</summary>
    public static Plant FloorAndCeiling() => new Plant().Chiller("CH-1").Pump("P-1").Load("AHU-1", 1, z: 2).Load("FCU-1", 2).Valve("V-1").Tee("s", "r")
        .Supply("CH-1 P-1 s").Drop("s V-1", false, 0, 0).Drop("V-1 AHU-1", false, 6, 19).Supply("s FCU-1", 25)
        .Drop("r AHU-1", true, 6, 19).Return("FCU-1 r", 25).Return("r CH-1");
}
