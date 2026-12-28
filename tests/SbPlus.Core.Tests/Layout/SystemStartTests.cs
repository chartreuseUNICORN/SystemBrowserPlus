using SbPlus.Core.Editing;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Riser;
using SbPlus.Core.Settings;
using SbPlus.Core.Tests.Layout.Constructive;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

public class SystemStartTests
{
    /// <summary>Pipes P, equipment E and fixtures F as "from>to" with flow, or "from-to" without. The number of a node is its height.</summary>
    private static SystemGraph System(string classification, params string[] lines)
    {
        var b = new SystemGraphBuilder().SetSystemType("Test", Discipline.Piping).AddClassification(classification);
        var ends = lines.Select(l => l.Split('>', '-')).ToList();
        foreach (var id in ends.SelectMany(e => e).Distinct())
        {
            var kind = id[0] switch { 'P' => NodeKind.Segment, 'T' => NodeKind.Junction, _ => NodeKind.Equipment };
            var number = long.Parse(id[1..]);
            var category = id[0] switch { 'P' => "Pipes", 'T' => "Pipe Fittings", 'E' => "Mechanical Equipment", _ => "Plumbing Fixtures" };
            b.AddNode(id, number, kind, id, category, new Dictionary<string, object?> { [PipeData.Z] = (double)number });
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

    private static SystemGraph With(SystemGraph graph, string id, string? name = null, string? size = null) => graph with
    {
        Nodes = [.. graph.Nodes.Select(n => n.Id != id ? n : n with
        {
            Name = name ?? n.Name,
            Metadata = size is null ? n.Metadata : n.Metadata.Append(new(PipeData.Size, size)).ToDictionary(m => m.Key, m => m.Value),
        })],
    };

    [Theory]
    [InlineData("Sanitary", "P9")]
    [InlineData("DomesticColdWater", "P9")]
    public void AStub_IsSmallerThanTheMain(string classification, string main)
    {
        var graph = System(classification, "P3-T5", "T5-P9", "T5-F1");
        graph = With(With(graph, main, size: "4\""), "P3", size: "1 1/2\"");

        Assert.Equal(main, SystemStart.Find(graph));
    }

    [Theory]
    [InlineData("3/4\"", "1/2\"")]
    [InlineData("1 1/4\"", "1\"")]
    [InlineData("2 1/2\"", "2\"")]
    [InlineData("100 mm", "50 mm")]
    [InlineData("12,5 mm", "12 mm")]
    [InlineData("0' - 6\"", "0' - 4\"")]
    [InlineData("1' - 0\"", "0' - 10 1/2\"")]
    [InlineData("1½\"", "1 1/4\"")]
    [InlineData("¾\"", "½\"")]
    [InlineData("1,000 mm", "900 mm")]
    [InlineData("1 000 mm", "900 mm")]
    [InlineData("ø150", "ø100")]
    public void Sizes_AreReadInAnyUnit(string larger, string smaller) =>
        Assert.Equal("P9", SystemStart.Find(With(With(System("Sanitary", "P3-T5", "T5-P9"), "P9", size: larger), "P3", size: smaller)));

    [Fact]
    public void AVent_EndsAtTheTop_WhateverItsSize() =>
        Assert.Equal("P40", SystemStart.Find(With(With(System("Vent", "P3-T5", "T5-P40", "T5-F6"), "P3", size: "6\""), "P40", size: "4\"")));

    [Fact]
    public void AMissingSize_IsNotASmallOne() =>
        Assert.Equal("P3", SystemStart.Find(With(System("Sanitary", "P3-T5", "T5-P9", "T5-F20"), "P9", size: "2\"")));

    [Fact]
    public void HotWater_StartsAtTheHeater_NotAtARecirculationPump()
    {
        var beside = System("DomesticHotWater", "E8>T5", "E4>T5", "T5>F1");
        Assert.Equal("E8", SystemStart.Find(With(With(beside, "E8", "Water heater"), "E4", "Recirculation pump")));

        var returning = System("DomesticHotWater", "E8>T5", "T6>E8", "E4>T6", "T5>T6", "T5>F1");
        Assert.Equal("E8", SystemStart.Find(With(With(returning, "E8", "Water heater"), "E4", "Recirculation pump")));
    }

    /// <summary>Cold water can feed anything, so nothing counts as its source but what is known to be one.</summary>
    [Theory]
    [InlineData("Calorifier")]
    [InlineData("Ice machine")]
    [InlineData("Washer extractor")]
    [InlineData("Water softener")]
    [InlineData("Water heater tank")]
    [InlineData("Expansion tank")]
    public void ColdWater_DoesNotStartAtWhatItFeeds(string name) =>
        Assert.Equal("P3", SystemStart.Find(With(System("DomesticColdWater", "E8-T5", "T5-P3", "T5-F1"), "E8", name)));

    [Fact]
    public void KnownFlow_CountsMoreThanAnOpenEnd() =>
        Assert.Equal("P9", SystemStart.Find(System("Sanitary", "F1>T5", "T5>P9", "T5-P3")));

    [Theory]
    [InlineData("DomesticHotWater", "E8", "Water heater")]
    [InlineData("DomesticColdWater", "E8", "Booster set")]
    [InlineData("DomesticColdWater", "P3", "Water heater")]
    [InlineData("FireProtectWet", "E8", "Fire pump")]
    [InlineData("Vent", "E8", "Roof cap")]
    // Condensate from a unit above the drain is not where the drain leaves.
    [InlineData("Sanitary", "P3", "Air handler")]
    public void Equipment_CountsMoreThanAnOpenEnd_WhereASystemCanStartAtIt(string classification, string start, string name) =>
        Assert.Equal(start, SystemStart.Find(With(System(classification, "E8-T5", "T5-P3", "T5-F1"), "E8", name)));

    [Fact]
    public void ADrain_CanStartAtAPitBelowIt() =>
        Assert.Equal("E2", SystemStart.Find(System("Sanitary", "T5-E2", "T5-P3", "F9-T5")));

    [Fact]
    public void AReturnToTheHeater_LeavesItTheSource() =>
        Assert.Equal("E8", SystemStart.Find(System("DomesticHotWater", "E8>T5", "T5>T6", "T6>E8", "T6-P3", "T5>F1")));

    /// <summary>The extractor started at a pipe in the middle, where the drawing starts at the outlet.</summary>
    [Fact]
    public void ParallelRuns_AreBothOffered_WhenTheDrawingStartsElsewhere()
    {
        var b = new SystemGraphBuilder().SetSystemType("Sanitary", Discipline.Piping).AddClassification(PlumbingArchetypes.Sanitary)
            .AddLevel(PlumbingArchetypes.Level(0)).AddLevel(PlumbingArchetypes.Level(1)).SetRootNodeId("s1");
        foreach (var (id, i) in new[] { "Out", "A", "s1", "s2", "B", "F" }.Select((id, i) => (id, i)))
            b.AddNode(id, i + 1, id switch { "Out" or "s1" or "s2" => NodeKind.Segment, "F" => NodeKind.Equipment, _ => NodeKind.Junction }, id, "Pipes", PlumbingArchetypes.On(0));
        foreach (var (from, to) in new[] { ("s1", "A"), ("s1", "B"), ("A", "s2"), ("s2", "B"), ("A", "Out"), ("B", "F") })
            b.AddEdge(from, to, EdgeKind.Modeled);
        var settings = new DisciplineSettings();
        var extracted = b.Build();

        var source = LayoutSelector.Prepare(extracted, settings);
        var displayed = LayoutSelector.Fold(extracted, settings);

        Assert.Equal("Out", source.RootNodeId);
        Assert.Equal(source.RootNodeId, displayed.RootNodeId);
        Assert.Equal(
            ["s1", "s2"],
            DropResolver.OnEdge(source, displayed, "A", "B", 0.5).Select(d => d.Run.NodeIds[1]).Order());
        // With the extractor's root, a run would end at it.
        Assert.Single(DropResolver.OnEdge(extracted, displayed, "A", "B", 0.5));
    }
}
