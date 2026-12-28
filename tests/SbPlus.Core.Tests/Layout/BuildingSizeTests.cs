using Microsoft.Msagl.Drawing;
using SbPlus.Core.Layout;
using SbPlus.Core.Layout.Constructive;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Settings;
using SbPlus.Core.Tests.Layout.Constructive;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

/// <summary>
/// A system as large as a building, with every pipe and bend a component of its own as the extractor
/// leaves them, still opens as a drawing that can be read.
/// </summary>
public class BuildingSizeTests
{
    private const double PaneWidth = 565, PaneHeight = 720;

    private static readonly SystemGraph Building = Sanitary(floors: 6, stacks: 6);

    /// <summary>One drain on the lowest floor with stacks off it, four fixtures on every floor of each.</summary>
    private static SystemGraph Sanitary(int floors, int stacks)
    {
        var b = new SystemGraphBuilder().SetSystemType("Building Sanitary", Discipline.Piping).AddSystemId(1)
            .AddClassification(PlumbingArchetypes.Sanitary);
        for (var i = 0; i < floors; i++) b.AddLevel(PlumbingArchetypes.Level(i));

        long next = 1000;
        string? drain = null;
        for (var s = 0; s < stacks; s++)
        {
            var foot = Add(NodeKind.Junction, "Tee", 0);
            if (drain is not null) Run(drain, 0, foot);
            drain = foot;

            var below = foot;
            for (var floor = 0; floor < floors; floor++)
            {
                var tee = Add(NodeKind.Junction, "Tee", floor);
                Run(below, floor, tee);
                below = tee;
                for (var i = 0; i < 4; i++)
                {
                    var branch = i < 3 ? Add(NodeKind.Junction, "Tee", floor) : tee;
                    if (i < 3) Run(tee, floor, branch);
                    var fixture = Add(NodeKind.Equipment, null, floor);
                    Run(branch, floor, fixture);
                    if (drain == foot && s == 0 && floor == 0 && i == 0) b.SetRootNodeId(fixture);
                    tee = branch;
                }
            }
        }

        return b.Build();

        string Add(NodeKind kind, string? part, int floor)
        {
            var id = $"elem_{++next}";
            var metadata = PlumbingArchetypes.On(floor);
            if (part is not null) (metadata["PartType"], metadata["Family"]) = (part, "PVC - DWV");
            b.AddNode(id, next, kind, "Standard", kind switch
            {
                NodeKind.Segment => "Pipes",
                NodeKind.Equipment => "Plumbing Fixtures",
                _ => "Pipe Fittings",
            }, metadata);
            return id;
        }

        void Run(string from, int floor, string to)
        {
            string[] pieces = [Add(NodeKind.Segment, null, floor), Add(NodeKind.InlineComponent, "Elbow", floor), Add(NodeKind.Segment, null, floor), to];
            foreach (var piece in pieces)
            {
                b.AddEdge(from, piece, EdgeKind.Modeled);
                from = piece;
            }
        }
    }

    private static (Graph Graph, SystemGraph System) Draw(DisciplineSettings settings)
    {
        var system = LayoutSelector.Fold(Building, settings);
        return (PlumbingArchetypes.Draw(system, settings), system);
    }

    [Fact]
    public void ADrawingByFloor_FoldsPipesAndBends_WithoutBeingAsked()
    {
        var settings = new DisciplineSettings();
        var folded = LayoutSelector.Fold(Building, settings);

        Assert.Equal(LayoutDirection.PlumbingRiser, LayoutSelector.Resolve(folded, settings));
        Assert.DoesNotContain(folded.Nodes, n => n.Kind is NodeKind.Segment or NodeKind.InlineComponent);
        // What is folded away can still be found on its line.
        Assert.Equal(
            Building.Nodes.Select(n => n.ElementId).Order(),
            folded.Nodes.Select(n => n.ElementId).Concat(folded.Edges.SelectMany(e => e.InlineComponents).Select(c => c.ElementId)).Order());
        Assert.Same(Building, LayoutSelector.Fold(Building, new DisciplineSettings { RiserLayout = false }));
    }

    [Fact]
    public void TheDrawing_IsNotAThinLine()
    {
        var box = Draw(new DisciplineSettings()).Graph.GeometryGraph.BoundingBox;
        // It was 85 times as wide as high.
        Assert.True(box.Width < 8 * box.Height, $"{box.Width:F0} x {box.Height:F0}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALargeDrawing_OpensReadable_WithTheRootInView(bool byFloor)
    {
        var (graph, system) = Draw(new DisciplineSettings { RiserLayout = byFloor, CompactLayout = true });

        var view = StartView.Of(graph, system, PaneWidth, PaneHeight)!.Value;

        Assert.True(StartView.Whole(graph, PaneWidth, PaneHeight)!.Value.Scale < StartView.ReadableScale);
        Assert.Equal(StartView.ReadableScale, view.Scale);
        var root = graph.FindNode(system.RootNodeId).GeometryNode.Center;
        Assert.InRange(root.X, view.Center.X - PaneWidth / 2 / view.Scale, view.Center.X + PaneWidth / 2 / view.Scale);
        Assert.InRange(root.Y, view.Center.Y - PaneHeight / 2 / view.Scale, view.Center.Y + PaneHeight / 2 / view.Scale);
    }

    [Fact]
    public void ASmallDrawing_OpensWhole()
    {
        var system = PlumbingArchetypes.TeesOnTheRiser();
        var graph = PlumbingArchetypes.Draw(system);

        var view = StartView.Of(graph, system, 1600, 900);

        Assert.Equal(StartView.Whole(graph, 1600, 900), view);
        Assert.Equal(graph.GeometryGraph.BoundingBox.Center, view!.Value.Center);
        Assert.Null(StartView.Of(graph, system, 0, 0));
    }
}
