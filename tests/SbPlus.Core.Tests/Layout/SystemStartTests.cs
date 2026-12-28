using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

public class SystemStartTests
{
    /// <summary>Pipes P and fixtures F as "from>to" with flow, or "from-to" without. The number of a node is its height.</summary>
    private static SystemGraph System(string classification, params string[] lines)
    {
        var b = new SystemGraphBuilder().SetSystemType("Test", Discipline.Piping).AddClassification(classification);
        var ends = lines.Select(l => l.Split('>', '-')).ToList();
        foreach (var id in ends.SelectMany(e => e).Distinct())
        {
            var kind = id[0] switch { 'P' => NodeKind.Segment, 'T' => NodeKind.Junction, _ => NodeKind.Equipment };
            var number = long.Parse(id[1..]);
            b.AddNode(id, number, kind, id, "Pipes", new Dictionary<string, object?> { [PipeData.Z] = (double)number });
        }

        foreach (var (line, end) in lines.Zip(ends, (l, e) => (l, e))) b.AddEdge(end[0], end[1], EdgeKind.Modeled);
        var graph = b.Build();
        return graph with
        {
            Edges = [.. graph.Edges.Zip(lines, (e, l) => l.Contains('>') ? EdgeFlow.With(e, FlowSense.Forward) : e)],
        };
    }

    [Fact]
    public void ADrain_StartsWhereAllOfItFlowsOut() =>
        Assert.Equal("P9", SystemStart.Find(System("Sanitary", "F1>T5", "F2>T5", "T5>P9")));

    [Fact]
    public void ASupply_StartsWhereAllOfItComesFrom() =>
        Assert.Equal("F9", SystemStart.Find(System("DomesticColdWater", "F9>T5", "T5>F1", "T5>F2")));

    [Theory]
    [InlineData("Sanitary", "P3")]
    [InlineData("Vent", "P8")]
    [InlineData("DomesticColdWater", "P3")]
    public void WithoutFlow_ItStartsAtAnOpenPipeEnd_TheHighestOfAVent(string classification, string start) =>
        Assert.Equal(start, SystemStart.Find(System(classification, "P3-T5", "T5-P8", "T5-F1")));

    [Fact]
    public void TheLargestPartCounts_NotALooseEndBesideIt() =>
        Assert.Equal("P9", SystemStart.Find(System("Sanitary", "F1>T5", "F2>T5", "T5>P9", "F4>P3")));

    [Fact]
    public void WhereNothingTells_TheRootIsKept()
    {
        var graph = System("Sanitary", "F1-T5", "F2-T5") with { RootNodeId = "F2" };

        Assert.Null(SystemStart.Find(graph));
        Assert.Same(graph, SystemStart.Apply(graph));
    }

    [Fact]
    public void AnEmptyGraph_HasNoStart() =>
        Assert.Null(SystemStart.Find(new SystemGraphBuilder().SetSystemType("Test", Discipline.Piping).Build()));
}
