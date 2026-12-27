using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Settings;
using SbPlus.Core.Symbols;
using Xunit;

namespace SbPlus.Core.Tests.Riser;

/// <summary>
/// Extraction records a level on every node and the levels of the document on the graph. The
/// hydronic riser drawing was approved when only piped equipment had one, and must not notice.
/// </summary>
public class LevelsOnEveryNodeTests
{
    public static TheoryData<string> Systems => ["one", "primary", "loops", "drops", "loose"];

    private static SystemGraph Get(string name) => name switch
    {
        "one" => Plant.OneLoop().Build(),
        "primary" => Plant.PrimarySecondary().Build(),
        "loops" => Plant.LoopOffLoop().Build(),
        "drops" => Plant.FloorAndCeiling().Build(),
        _ => WithLooseParts(Plant.PrimarySecondary().Build()),
    };

    /// <summary>Adds parts connected to nothing, which the drawing puts beside their floor.</summary>
    private static SystemGraph WithLooseParts(SystemGraph graph) => graph with
    {
        Nodes =
        [
            .. graph.Nodes,
            // A terminal, a source that is no equipment, and equipment merged in from a duct system.
            new SysNode { Id = "T-1", ElementId = 901, Kind = NodeKind.Terminal, Name = "T-1" },
            new SysNode { Id = "HX-9", ElementId = 902, Kind = NodeKind.Apparatus, Role = NodeRole.HeatTransfer, Name = "HX-9" },
            new SysNode { Id = "VAV-1", ElementId = 903, Kind = NodeKind.Equipment, Name = "VAV-1" },
        ],
    };

    /// <summary>What extraction adds now: a level wherever piped equipment did not already decide its own.</summary>
    private static SystemGraph WithLevels(SystemGraph graph) => graph with
    {
        Levels = [.. Enumerable.Range(1, 3).Select(i => new LevelInfo { ElementId = i, Name = $"Level {i}", Elevation = 12.0 * i })],
        Nodes =
        [
            .. graph.Nodes.Select(n => n.Kind == NodeKind.Equipment && n.Id != "VAV-1"
                ? n
                : n with
                {
                    Metadata = new Dictionary<string, object?>((IDictionary<string, object?>)n.Metadata)
                    {
                        [PipeData.Level] = "Level 2",
                        [PipeData.LevelElevation] = 24.0,
                        [PipeData.LevelSource] = LevelSources.ReferenceLevel,
                    },
                }),
        ],
    };

    [Theory]
    [MemberData(nameof(Systems))]
    public void TheHydronicDrawing_IsTheSame(string system) =>
        Assert.Equal(Describe(Get(system)), Describe(WithLevels(Get(system))));

    [Fact]
    public void Compact_KeepsTheLevels() =>
        Assert.Equal(3, GraphCompactor.Compact(WithLevels(Get("one"))).Levels.Count);

    /// <summary>Everything the drawing shows: positions, labels, lines, floors and texts.</summary>
    private static List<string> Describe(SystemGraph system)
    {
        var settings = new DisciplineSettings();
        system = GraphCompactor.Compact(system);
        var graph = MsaglGraphAdapter.ToDrawingGraph(system, settings);
        SymbolComposer.Attach(graph, system, settings);
        SchematicLayoutEngine.Layout(graph, Plant.Measure);

        var diagram = RiserDiagram.Of(graph);
        Assert.NotNull(diagram);
        return
        [
            .. graph.Nodes.OrderBy(n => n.Id, StringComparer.Ordinal)
                .Select(n => $"{n.Id} {n.LabelText} {n.GeometryNode.Center} {n.GeometryNode.BoundingBox}"),
            .. graph.Edges.Select(e => $"{e.Source}-{e.Target} {e.GeometryEdge.Curve?.Start} {e.GeometryEdge.Curve?.End} {e.GeometryEdge.Curve?.Length:F6}"),
            .. diagram.Floors.Select(f => f.ToString()),
            RiserSvg.InsertBehind("<svg width=\"1\" height=\"1\"><g transform=\"translate(0,0)\"></g></svg>", diagram),
        ];
    }
}
