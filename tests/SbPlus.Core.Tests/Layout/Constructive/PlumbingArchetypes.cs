using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using SbPlus.Core.Tests.Riser;

namespace SbPlus.Core.Tests.Layout.Constructive;

/// <summary>
/// Small plumbing graphs shaped the way the piping extractor emits them: the levels of the document
/// on the graph, and the level keys of <see cref="PipeData"/> on every node Revit could place.
/// <para>
/// The archetypes state the topology and which nodes belong to which riser; the coordinates are
/// free to move as spacing constants change, so the tests assert relations (same row, same
/// column, further out along the branch) rather than numbers.
/// </para>
/// </summary>
internal static class PlumbingArchetypes
{
    public const string ColdWater = "DomesticColdWater";
    public const string Sanitary = "Sanitary";

    /// <summary>Storey height in feet — the level grid the archetypes are built on.</summary>
    private const double Storey = 12;

    public static LevelInfo Level(int index) => new()
    {
        ElementId = 100 + index,
        Name = $"Level {index + 1}",
        Elevation = index * Storey,
    };

    /// <summary>The level metadata <c>LevelResolver</c> writes on a node it could place.</summary>
    public static Dictionary<string, object?> On(int levelIndex) => new()
    {
        [PipeData.Level] = Level(levelIndex).Name,
        [PipeData.LevelElevation] = Level(levelIndex).Elevation,
        [PipeData.LevelSource] = LevelSources.LevelId,
    };

    private static SystemGraphBuilder Builder(int levelCount, string classification)
    {
        var b = new SystemGraphBuilder()
            .SetSystemType("Domestic Cold Water", Discipline.Piping)
            .AddSystemId(1)
            .AddClassification(classification);

        for (int i = 0; i < levelCount; i++) b.AddLevel(Level(i));

        return b;
    }

    private static void AddRun(
        SystemGraphBuilder b, params (string From, string To)[] edges)
    {
        foreach (var (from, to) in edges)
            b.AddEdge(from, to, EdgeKind.Modeled);
    }

    /// <summary>
    /// The headline archetype and the one the design note sketches: three levels, one domestic
    /// cold water riser, and on every level a tee off the riser feeding two fixtures through a
    /// short run each. The service entry sits on the lowest level.
    /// <para>
    /// Per level <c>n</c> (1-based): <c>Rn</c> is the riser segment, <c>Tn</c> the tee off it,
    /// <c>Sna</c>/<c>Snb</c> the branch runs and <c>Fna</c>/<c>Fnb</c> the fixtures.
    /// </para>
    /// </summary>
    public static SystemGraph OneRiserThreeLevels()
    {
        var b = Builder(3, ColdWater)
            .AddNode("SVC", 1000, NodeKind.Equipment, "Water service entry", "Plumbing Equipment", On(0))
            .SetRootNodeId("SVC");

        for (int i = 0; i < 3; i++)
        {
            int n = i + 1;
            long id = 2000 + i * 100;

            b.AddNode($"R{n}", id, NodeKind.Segment, $"Riser {n}", "Pipes", On(i));
            b.AddNode($"T{n}", id + 1, NodeKind.Junction, $"Tee {n}", "Pipe Fittings", On(i));
            b.AddNode($"S{n}a", id + 2, NodeKind.Segment, $"Branch {n}a", "Pipes", On(i));
            b.AddNode($"S{n}b", id + 3, NodeKind.Segment, $"Branch {n}b", "Pipes", On(i));
            b.AddNode($"F{n}a", id + 4, NodeKind.Equipment, $"Lavatory {n}", "Plumbing Fixtures", On(i));
            b.AddNode($"F{n}b", id + 5, NodeKind.Equipment, $"Water closet {n}", "Plumbing Fixtures", On(i));

            AddRun(b,
                ($"R{n}", $"T{n}"), ($"T{n}", $"S{n}a"), ($"S{n}a", $"F{n}a"),
                ($"T{n}", $"S{n}b"), ($"S{n}b", $"F{n}b"));

            if (i > 0) AddRun(b, ($"R{n - 1}", $"R{n}"));
        }

        AddRun(b, ("SVC", "R1"));

        return b.Build();
    }

    /// <summary>
    /// The same riser as Revit models it and compaction leaves it: the tees are on the riser
    /// themselves, one per level, with a fixture off each.
    /// </summary>
    public static SystemGraph TeesOnTheRiser()
    {
        var b = Builder(4, ColdWater)
            .AddNode("SVC", 1000, NodeKind.Equipment, "Water service entry", "Plumbing Equipment", On(0))
            .SetRootNodeId("SVC");

        for (int n = 1; n <= 4; n++)
        {
            b.AddNode($"T{n}", 2000 + n * 100, NodeKind.Junction, $"Tee {n}", "Pipe Fittings", On(n - 1));
            b.AddNode($"F{n}", 2001 + n * 100, NodeKind.Equipment, $"Lavatory {n}", "Plumbing Fixtures", On(n - 1));
            AddRun(b, ($"T{n}", $"F{n}"));
            if (n > 1) AddRun(b, ($"T{n - 1}", $"T{n}"));
        }

        AddRun(b, ("SVC", "T1"));

        return b.Build();
    }

    /// <summary>
    /// Two risers on three levels, the second one starting at <em>Level 2</em>: it is fed by a
    /// horizontal main off the first riser's level-2 tee, and serves levels 2 and 3 only. The
    /// second riser must be drawn to the right of the first, and the main between them.
    /// </summary>
    public static SystemGraph TwoRisersSecondStartsOnLevelTwo()
    {
        var b = Builder(3, ColdWater)
            .AddNode("SVC", 1000, NodeKind.Equipment, "Water service entry", "Plumbing Equipment", On(0))
            .SetRootNodeId("SVC");

        // Riser A: levels 1-3, one fixture per level.
        for (int i = 0; i < 3; i++)
        {
            int n = i + 1;
            long id = 2000 + i * 100;

            b.AddNode($"RA{n}", id, NodeKind.Segment, $"Riser A {n}", "Pipes", On(i));
            b.AddNode($"TA{n}", id + 1, NodeKind.Junction, $"Tee A {n}", "Pipe Fittings", On(i));
            b.AddNode($"FA{n}", id + 2, NodeKind.Equipment, $"Fixture A {n}", "Plumbing Fixtures", On(i));

            AddRun(b, ($"RA{n}", $"TA{n}"), ($"TA{n}", $"FA{n}"));
            if (i > 0) AddRun(b, ($"RA{n - 1}", $"RA{n}"));
        }

        // Riser B: levels 2-3, fed from riser A's level-2 tee through a horizontal main.
        for (int i = 1; i < 3; i++)
        {
            int n = i + 1;
            long id = 3000 + i * 100;

            b.AddNode($"RB{n}", id, NodeKind.Segment, $"Riser B {n}", "Pipes", On(i));
            b.AddNode($"TB{n}", id + 1, NodeKind.Junction, $"Tee B {n}", "Pipe Fittings", On(i));
            b.AddNode($"FB{n}", id + 2, NodeKind.Equipment, $"Fixture B {n}", "Plumbing Fixtures", On(i));

            AddRun(b, ($"RB{n}", $"TB{n}"), ($"TB{n}", $"FB{n}"));
            if (i > 1) AddRun(b, ($"RB{n - 1}", $"RB{n}"));
        }

        b.AddNode("M2", 3500, NodeKind.Segment, "Level 2 main", "Pipes", On(1));
        AddRun(b, ("TA2", "M2"), ("M2", "RB2"), ("SVC", "RA1"));

        return b.Build();
    }

    /// <summary>
    /// <see cref="OneRiserThreeLevels"/> with the level metadata stripped off six of its
    /// nineteen nodes — the branch runs, which is exactly what a real model loses when a pipe's
    /// <c>ReferenceLevel</c> is unset and its geometry lands between floors. Every one of them
    /// has a levelled neighbour, so the layout must infer the same levels and draw the same
    /// picture as the fully levelled archetype.
    /// </summary>
    public static SystemGraph OneRiserWithMissingLevels()
    {
        var graph = OneRiserThreeLevels();
        var stripped = new HashSet<string>(
            ["S1a", "S1b", "S2a", "S2b", "S3a", "S3b"], StringComparer.Ordinal);

        return graph with
        {
            Nodes =
            [
                .. graph.Nodes.Select(n => stripped.Contains(n.Id)
                    ? n with { Metadata = new Dictionary<string, object?>() }
                    : n),
            ],
        };
    }

    /// <summary>
    /// A riser-classified plumbing graph in a document with only one level: there is no
    /// vertical axis to draw, so this is a plan, and the ordinary layout keeps it.
    /// </summary>
    public static SystemGraph OneLevelOnly()
    {
        var graph = OneRiserThreeLevels();

        return graph with
        {
            Levels = [Level(0)],
            Nodes = [.. graph.Nodes.Select(n => n with { Metadata = On(0) })],
        };
    }

    /// <summary>
    /// The same graph with its node list and its edge list reversed. Nothing about the drawing
    /// may change: the rules read the graph, never the order it was built in.
    /// </summary>
    public static SystemGraph Reversed(SystemGraph graph) => graph with
    {
        Nodes = [.. graph.Nodes.Reverse()],
        Edges = [.. graph.Edges.Reverse()],
    };

    /// <summary>The drawing the pane would show, laid out.</summary>
    public static Graph Draw(SystemGraph system, DisciplineSettings? settings = null)
    {
        settings ??= new DisciplineSettings();
        var graph = MsaglGraphAdapter.ToDrawingGraph(system, settings);
        SymbolComposer.Attach(graph, system, settings);
        SchematicLayoutEngine.Layout(graph, Plant.Measure);
        return graph;
    }
}
