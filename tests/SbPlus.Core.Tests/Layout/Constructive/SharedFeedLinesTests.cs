using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using SbPlus.Core.Electrical;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using Xunit;

namespace SbPlus.Core.Tests.Layout.Constructive;

/// <summary>Second feeds whose paths cross. Lying on each other, they would not tell which breaker feeds which board.</summary>
public class SharedFeedLinesTests
{
    /// <summary>
    /// Main board 1 feeds the sources. The first source feeds every fed board, and each other source
    /// is the second feed of one of them.
    /// </summary>
    private static SystemGraph CrossFed(int seconds, bool withMain)
    {
        long id = 1000;
        CircuitRecord Way(int number, long to) => new()
        {
            Id = ++id, ElementIds = [to],
            Metadata = new() { [OneLineView.CircuitIdKey] = id, ["CircuitNumber"] = $"{number}", ["Rating"] = "50 A" },
        };
        var fed = Enumerable.Range(0, seconds).Select(i => 100L + i).ToList();
        var circuits = new Dictionary<long, List<CircuitRecord>> { [2] = fed.Select((f, i) => Way(i + 1, f)).ToList() };
        for (var i = 0; i < seconds; i++)
        {
            circuits[10 + i] = [Way(1, fed[i])];
            circuits[fed[i]] = [];
        }

        var sources = new long[] { 2 }.Concat(Enumerable.Range(0, seconds).Select(i => 10L + i)).ToArray();
        circuits[1] = sources.Select((s, i) => Way(i + 1, s)).ToList();
        ElectricalElement Board(long n) => new(NodeKind.Equipment, $"S{n}", "Electrical Equipment",
            new() { ["MainsType"] = "MCB", ["MainBreakerRating"] = "225 A" });
        return GraphMerger.Merge((withMain ? [1] : sources).Select(root =>
        {
            var builder = new SystemGraphBuilder().SetSystemType("PowerCircuit", Discipline.Electrical);
            ElectricalGraphAssembler.Assemble(builder, root, circuits, Board);
            return builder.Build();
        }).ToList());
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(6, false)]
    public void LinesToDifferentBoards_DoNotLieOnEachOther(int seconds, bool withMain)
    {
        var graph = PlumbingArchetypes.Draw(CrossFed(seconds, withMain), new DisciplineSettings());

        var edges = graph.Edges.ToList();
        for (var i = 0; i < edges.Count; i++)
        {
            foreach (var other in edges.Skip(i + 1))
            {
                var shared = Across(edges[i]).SelectMany(a => Across(other), (a, b) =>
                    Math.Abs(a.Y - b.Y) > 3 ? 0 : Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left)).DefaultIfEmpty(0).Max();
                Assert.True(shared <= 0.01,
                    $"{edges[i].Source} to {edges[i].Target} and {other.Source} to {other.Target}: {shared:0.0} on top of each other");
            }
        }
    }

    private static List<(double Left, double Right, double Y)> Across(Edge edge) =>
        ((Curve)edge.GeometryEdge.Curve).Segments
            .Where(s => Math.Abs(s.Start.X - s.End.X) > 0.01)
            .Select(s => (Math.Min(s.Start.X, s.End.X), Math.Max(s.Start.X, s.End.X), s.Start.Y)).ToList();
}
