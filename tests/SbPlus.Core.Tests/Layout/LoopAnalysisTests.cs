using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

/// <summary>
/// Golden-set tests for <see cref="LoopAnalysis"/> against synthetic industry archetypes:
/// a single loop with headered parallel pumps (the live-verified base case shape),
/// primary/secondary with a decoupler, variable primary flow with an end bypass, and a
/// three-stage series chain. Positions are hand-computed from hop counts, so a disagreement
/// means the implementation drifted, not the expectation.
/// </summary>
public class LoopAnalysisTests
{
    /// <summary>
    /// The recon shape: two chillers, two headered parallel pumps, three loads, tee junctions
    /// and a closing edge. <paramref name="withSources"/> false drops the heat-transfer nodes.
    /// </summary>
    internal static SystemGraph BuildRecon(bool withSources = true)
    {
        var b = new SystemGraphBuilder()
            .SetSystemType("Chilled Water", Discipline.Piping)
            .AddSystemId(1)
            .AddClassification("SupplyHydronic")
            .AddClassification("ReturnHydronic");

        if (withSources)
        {
            b.AddNode("S1", 101, NodeKind.Equipment, NodeRole.HeatTransfer, "Chiller 1");
            b.AddNode("S2", 102, NodeKind.Equipment, NodeRole.HeatTransfer, "Chiller 2");
        }

        b.AddNode("P1", 201, NodeKind.Equipment, NodeRole.Pump, "Pump 1");
        b.AddNode("P2", 202, NodeKind.Equipment, NodeRole.Pump, "Pump 2");
        b.AddNode("J1", 301, NodeKind.Junction, "Tee 1");
        b.AddNode("J2", 302, NodeKind.Junction, "Tee 2");
        b.AddNode("J3", 303, NodeKind.Junction, "Tee 3");
        b.AddNode("L1", 401, NodeKind.Terminal, NodeRole.Load, "AHU 1");
        b.AddNode("L2", 402, NodeKind.Terminal, NodeRole.Load, "AHU 2");
        b.AddNode("L3", 403, NodeKind.Terminal, NodeRole.Load, "AHU 3");
        b.AddNode("R1", 501, NodeKind.Junction, "Return tee 1");
        b.AddNode("R2", 502, NodeKind.Junction, "Return tee 2");
        b.AddNode("R3", 503, NodeKind.Junction, "Return tee 3");

        if (withSources)
        {
            b.AddEdge("S1", "P1", EdgeKind.Modeled);
            b.AddEdge("S2", "P2", EdgeKind.Modeled);
            b.SetRootNodeId("S1");
        }
        else
        {
            b.SetRootNodeId("P1");
        }

        b.AddEdge("P1", "J1", EdgeKind.Modeled);
        b.AddEdge("P2", "J1", EdgeKind.Modeled);
        b.AddEdge("J1", "J2", EdgeKind.Modeled);
        b.AddEdge("J2", "J3", EdgeKind.Modeled);
        b.AddEdge("J1", "L1", EdgeKind.Modeled);
        b.AddEdge("J2", "L2", EdgeKind.Modeled);
        b.AddEdge("J3", "L3", EdgeKind.Modeled);
        b.AddEdge("L1", "R1", EdgeKind.Modeled);
        b.AddEdge("L2", "R2", EdgeKind.Modeled);
        b.AddEdge("L3", "R3", EdgeKind.Modeled);
        b.AddEdge("R1", "R2", EdgeKind.Modeled);
        b.AddEdge("R2", "R3", EdgeKind.Modeled);
        b.AddEdge(withSources ? "S1" : "P1", "R1", EdgeKind.Modeled);

        return b.Build();
    }

    /// <summary>
    /// Primary/secondary pumping with a decoupler: S1 → PP1/PP2 → Ha —decoupler— Hb → R1 → S1,
    /// with the secondary loop Ha → PS1/PS2 → Ja → L1/L2 → Jb → Hb. Hand-computed positions:
    /// PP dS=1 dL=4 → 0.2; PS dS=3 dL=2 → 0.6.
    /// <paramref name="reversed"/> adds every node in reverse order and every edge in reverse
    /// order with its endpoints swapped, which must not change the result.
    /// </summary>
    internal static SystemGraph BuildPrimarySecondary(bool reversed = false)
    {
        (string Id, long ElementId, NodeKind Kind, NodeRole Role, string Name)[] nodes =
        [
            ("S1", 101, NodeKind.Equipment, NodeRole.HeatTransfer, "Chiller"),
            ("PP1", 201, NodeKind.Equipment, NodeRole.Pump, "Primary pump 1"),
            ("PP2", 202, NodeKind.Equipment, NodeRole.Pump, "Primary pump 2"),
            ("PS1", 211, NodeKind.Equipment, NodeRole.Pump, "Secondary pump 1"),
            ("PS2", 212, NodeKind.Equipment, NodeRole.Pump, "Secondary pump 2"),
            ("Ha", 301, NodeKind.Junction, NodeRole.None, "Decoupler header A"),
            ("Hb", 302, NodeKind.Junction, NodeRole.None, "Decoupler header B"),
            ("Ja", 303, NodeKind.Junction, NodeRole.None, "Secondary supply tee"),
            ("Jb", 304, NodeKind.Junction, NodeRole.None, "Secondary return tee"),
            ("L1", 401, NodeKind.Terminal, NodeRole.Load, "AHU 1"),
            ("L2", 402, NodeKind.Terminal, NodeRole.Load, "AHU 2"),
            ("R1", 501, NodeKind.Junction, NodeRole.None, "Return tee"),
        ];

        (string From, string To)[] edges =
        [
            ("S1", "PP1"), ("S1", "PP2"), ("PP1", "Ha"), ("PP2", "Ha"),
            ("Ha", "Hb"), ("Hb", "R1"), ("R1", "S1"),
            ("Ha", "PS1"), ("Ha", "PS2"), ("PS1", "Ja"), ("PS2", "Ja"),
            ("Ja", "L1"), ("Ja", "L2"), ("L1", "Jb"), ("L2", "Jb"), ("Jb", "Hb"),
        ];

        var b = new SystemGraphBuilder()
            .SetSystemType("Chilled Water", Discipline.Piping)
            .AddSystemId(1)
            .AddClassification("SupplyHydronic")
            .SetRootNodeId("S1");

        foreach (var n in reversed ? Enumerable.Reverse(nodes) : nodes)
            b.AddNode(n.Id, n.ElementId, n.Kind, n.Role, n.Name);

        foreach (var e in reversed ? Enumerable.Reverse(edges).Select(e => (From: e.To, To: e.From)) : edges)
            b.AddEdge(e.From, e.To, EdgeKind.Modeled);

        return b.Build();
    }

    /// <summary>
    /// Variable primary flow with an end bypass: the bypass adds a cycle but no stage, so both
    /// plant pumps stay at dS=1, dL=2 → 1/3.
    /// </summary>
    internal static SystemGraph BuildVpf()
    {
        var b = new SystemGraphBuilder()
            .SetSystemType("Chilled Water", Discipline.Piping)
            .AddSystemId(1)
            .AddClassification("SupplyHydronic")
            .AddNode("S1", 101, NodeKind.Equipment, NodeRole.HeatTransfer, "Chiller")
            .AddNode("P1", 201, NodeKind.Equipment, NodeRole.Pump, "Pump 1")
            .AddNode("P2", 202, NodeKind.Equipment, NodeRole.Pump, "Pump 2")
            .AddNode("J1", 301, NodeKind.Junction, "Supply tee 1")
            .AddNode("J2", 302, NodeKind.Junction, "Supply tee 2")
            .AddNode("J3", 303, NodeKind.Junction, "Supply tee 3")
            .AddNode("L1", 401, NodeKind.Terminal, NodeRole.Load, "AHU 1")
            .AddNode("L2", 402, NodeKind.Terminal, NodeRole.Load, "AHU 2")
            .AddNode("R1", 501, NodeKind.Junction, "Return tee 1")
            .AddNode("R2", 502, NodeKind.Junction, "Return tee 2")
            .AddNode("R3", 503, NodeKind.Junction, "Return tee 3")
            .AddNode("B", 601, NodeKind.Junction, "Bypass valve")
            .SetRootNodeId("S1");

        b.AddEdge("S1", "P1", EdgeKind.Modeled);
        b.AddEdge("S1", "P2", EdgeKind.Modeled);
        b.AddEdge("P1", "J1", EdgeKind.Modeled);
        b.AddEdge("P2", "J1", EdgeKind.Modeled);
        b.AddEdge("J1", "J2", EdgeKind.Modeled);
        b.AddEdge("J2", "J3", EdgeKind.Modeled);
        b.AddEdge("J1", "L1", EdgeKind.Modeled);
        b.AddEdge("J2", "L2", EdgeKind.Modeled);
        b.AddEdge("J3", "B", EdgeKind.Modeled);
        b.AddEdge("B", "R3", EdgeKind.Modeled);
        b.AddEdge("L1", "R1", EdgeKind.Modeled);
        b.AddEdge("L2", "R2", EdgeKind.Modeled);
        b.AddEdge("R1", "R2", EdgeKind.Modeled);
        b.AddEdge("R2", "R3", EdgeKind.Modeled);
        b.AddEdge("R3", "S1", EdgeKind.Modeled);

        return b.Build();
    }

    /// <summary>
    /// Algorithm stress rather than an industry archetype: three pumps in series on a nine-hop
    /// supply chain with a nine-hop return, giving positions 1/9, 4/9 and 7/9.
    /// </summary>
    internal static SystemGraph BuildThreeStages()
    {
        var b = new SystemGraphBuilder()
            .SetSystemType("Chilled Water", Discipline.Piping)
            .AddSystemId(1)
            .AddClassification("SupplyHydronic")
            .AddNode("S1", 101, NodeKind.Equipment, NodeRole.HeatTransfer, "Chiller")
            .AddNode("P1", 201, NodeKind.Equipment, NodeRole.Pump, "Pump 1")
            .AddNode("a1", 301, NodeKind.Junction, "Tee a1")
            .AddNode("a2", 302, NodeKind.Junction, "Tee a2")
            .AddNode("P2", 202, NodeKind.Equipment, NodeRole.Pump, "Pump 2")
            .AddNode("b1", 303, NodeKind.Junction, "Tee b1")
            .AddNode("b2", 304, NodeKind.Junction, "Tee b2")
            .AddNode("P3", 203, NodeKind.Equipment, NodeRole.Pump, "Pump 3")
            .AddNode("c1", 305, NodeKind.Junction, "Tee c1")
            .AddNode("L1", 401, NodeKind.Terminal, NodeRole.Load, "AHU 1")
            .SetRootNodeId("S1");

        for (int i = 1; i <= 8; i++)
            b.AddNode($"r{i}", 500 + i, NodeKind.Junction, $"Return tee {i}");

        string[] supply = ["S1", "P1", "a1", "a2", "P2", "b1", "b2", "P3", "c1", "L1"];
        for (int i = 1; i < supply.Length; i++)
            b.AddEdge(supply[i - 1], supply[i], EdgeKind.Modeled);

        string[] returns = ["L1", "r1", "r2", "r3", "r4", "r5", "r6", "r7", "r8", "S1"];
        for (int i = 1; i < returns.Length; i++)
            b.AddEdge(returns[i - 1], returns[i], EdgeKind.Modeled);

        return b.Build();
    }

    /// <summary>Re-assigns a role to the named nodes of an already-built graph.</summary>
    private static SystemGraph WithRole(SystemGraph graph, NodeRole role, params string[] nodeIds) =>
        graph with
        {
            Nodes = [.. graph.Nodes.Select(n => nodeIds.Contains(n.Id) ? n with { Role = role } : n)],
        };

    private static string[] Ids(PumpGroup group) => [.. group.Pumps.Select(p => p.Id)];

    [Fact]
    public void ParallelPumpsOnOneLoop_CollapseToASingleGroup()
    {
        var groups = LoopAnalysis.GroupPumps(BuildRecon());

        var group = Assert.Single(groups);
        Assert.Equal(0, group.Index);
        Assert.True(group.IsAnchored);
        Assert.Equal<string[]>(["P1", "P2"], Ids(group));
        Assert.Equal(1.0 / 3.0, group.Position, 9);
    }

    [Fact]
    public void PrimaryAndSecondaryPumps_ProduceTwoGroupsOrderedFromTheSource()
    {
        var groups = LoopAnalysis.GroupPumps(BuildPrimarySecondary());

        Assert.Equal(2, groups.Count);
        Assert.Equal<string[]>(["PP1", "PP2"], Ids(groups[0]));
        Assert.Equal<string[]>(["PS1", "PS2"], Ids(groups[1]));
        Assert.Equal(0, groups[0].Index);
        Assert.Equal(1, groups[1].Index);
        Assert.Equal(0.2, groups[0].Position, 9);
        Assert.Equal(0.6, groups[1].Position, 9);
        Assert.True(groups[0].Position < groups[1].Position);
        Assert.All(groups, g => Assert.True(g.IsAnchored));
    }

    [Fact]
    public void VariablePrimaryFlowWithEndBypass_KeepsPlantPumpsInOneGroup()
    {
        var groups = LoopAnalysis.GroupPumps(BuildVpf());

        var group = Assert.Single(groups);
        Assert.Equal<string[]>(["P1", "P2"], Ids(group));
        Assert.Equal(1.0 / 3.0, group.Position, 9);
        Assert.True(group.IsAnchored);
    }

    [Fact]
    public void ThreeStagesInSeries_ProduceThreeOrderedPumpGroups()
    {
        var groups = LoopAnalysis.GroupPumps(BuildThreeStages());

        Assert.Equal(3, groups.Count);
        Assert.Equal<string[]>(["P1"], Ids(groups[0]));
        Assert.Equal<string[]>(["P2"], Ids(groups[1]));
        Assert.Equal<string[]>(["P3"], Ids(groups[2]));
        Assert.Equal(1.0 / 9.0, groups[0].Position, 9);
        Assert.Equal(4.0 / 9.0, groups[1].Position, 9);
        Assert.Equal(7.0 / 9.0, groups[2].Position, 9);
        Assert.All(groups, g => Assert.True(g.IsAnchored));
    }

    [Fact]
    public void PumpWithNoPathToASource_IsReturnedAsAnUnanchoredTrailingGroup()
    {
        var recon = BuildRecon();
        var graph = recon with
        {
            Nodes =
            [
                .. recon.Nodes,
                new SysNode { Id = "PX", ElementId = 299, Kind = NodeKind.Equipment, Role = NodeRole.Pump },
                new SysNode { Id = "JX", ElementId = 399, Kind = NodeKind.Junction },
            ],
            Edges = [.. recon.Edges, new SysEdge { SourceId = "PX", TargetId = "JX", Kind = EdgeKind.Modeled }],
        };

        var groups = LoopAnalysis.GroupPumps(graph);

        Assert.Equal(2, groups.Count);
        Assert.True(groups[0].IsAnchored);
        Assert.Equal<string[]>(["P1", "P2"], Ids(groups[0]));
        Assert.False(groups[1].IsAnchored);
        Assert.Equal<string[]>(["PX"], Ids(groups[1]));
        Assert.Equal(1, groups[1].Index);
    }

    [Fact]
    public void GraphWithNoPumps_ReturnsNoGroups()
    {
        var graph = WithRole(BuildRecon(), NodeRole.None, "P1", "P2");

        Assert.Empty(LoopAnalysis.GroupPumps(graph));
        Assert.Empty(LoopAnalysis.ComputePumpPositions(graph));
    }

    [Fact]
    public void SingleLoopWithOnePump_ReturnsOneGroupOfOne()
    {
        var graph = WithRole(BuildRecon(), NodeRole.None, "P2");

        var group = Assert.Single(LoopAnalysis.GroupPumps(graph));
        Assert.Equal<string[]>(["P1"], Ids(group));
        Assert.True(group.IsAnchored);
    }

    [Fact]
    public void SourcelessLoop_StillCollapsesParallelPumpsToOneGroup()
    {
        var graph = BuildRecon(withSources: false);
        Assert.DoesNotContain(graph.Nodes, n => n.Role == NodeRole.HeatTransfer);

        var group = Assert.Single(LoopAnalysis.GroupPumps(graph));
        Assert.Equal<string[]>(["P1", "P2"], Ids(group));
        Assert.True(group.IsAnchored);
    }

    [Fact]
    public void PumpsWithNoLoads_AreStillOrderedByDistanceFromTheSource()
    {
        var graph = WithRole(BuildPrimarySecondary(), NodeRole.None, "L1", "L2");
        Assert.DoesNotContain(graph.Nodes, n => n.Role == NodeRole.Load);

        var groups = LoopAnalysis.GroupPumps(graph);

        Assert.Equal(2, groups.Count);
        Assert.Equal<string[]>(["PP1", "PP2"], Ids(groups[0]));
        Assert.Equal<string[]>(["PS1", "PS2"], Ids(groups[1]));
        Assert.True(groups[0].Position < groups[1].Position);
    }

    [Fact]
    public void PumpsSeparatedByLessThanTheTolerance_StayInOneGroup()
    {
        var b = new SystemGraphBuilder()
            .SetSystemType("Chilled Water", Discipline.Piping)
            .AddSystemId(1)
            .AddNode("S1", 101, NodeKind.Equipment, NodeRole.HeatTransfer, "Chiller")
            .AddNode("P1", 201, NodeKind.Equipment, NodeRole.Pump, "Pump 1")
            .AddNode("P2", 202, NodeKind.Equipment, NodeRole.Pump, "Pump 2")
            .AddNode("e1", 301, NodeKind.Junction, "Extra elbow")
            .AddNode("J1", 302, NodeKind.Junction, "Header tee")
            .AddNode("L1", 401, NodeKind.Terminal, NodeRole.Load, "AHU 1")
            .AddNode("R1", 501, NodeKind.Junction, "Return tee")
            .SetRootNodeId("S1");
        b.AddEdge("S1", "P1", EdgeKind.Modeled);
        b.AddEdge("P1", "J1", EdgeKind.Modeled);
        b.AddEdge("S1", "e1", EdgeKind.Modeled);
        b.AddEdge("e1", "P2", EdgeKind.Modeled);
        b.AddEdge("P2", "J1", EdgeKind.Modeled);
        b.AddEdge("J1", "L1", EdgeKind.Modeled);
        b.AddEdge("L1", "R1", EdgeKind.Modeled);
        b.AddEdge("R1", "S1", EdgeKind.Modeled);
        var graph = b.Build();

        var positions = LoopAnalysis.ComputePumpPositions(graph);
        Assert.Equal(1.0 / 3.0, positions.Single(p => p.Pump.Id == "P1").Position, 9);
        Assert.Equal(0.5, positions.Single(p => p.Pump.Id == "P2").Position, 9);

        var group = Assert.Single(LoopAnalysis.GroupPumps(graph));
        Assert.Equal<string[]>(["P1", "P2"], Ids(group));
    }

    [Fact]
    public void NodeAndEdgeInsertionOrderReversed_ProducesTheSameGrouping()
    {
        var forward = LoopAnalysis.GroupPumps(BuildPrimarySecondary());
        var reversed = LoopAnalysis.GroupPumps(BuildPrimarySecondary(reversed: true));

        Assert.Equal(forward.Count, reversed.Count);
        for (int i = 0; i < forward.Count; i++)
        {
            Assert.Equal<string[]>(Ids(forward[i]), Ids(reversed[i]));
            Assert.Equal(forward[i].Position, reversed[i].Position, 9);
            Assert.Equal(forward[i].Index, reversed[i].Index);
            Assert.Equal(forward[i].IsAnchored, reversed[i].IsAnchored);
        }
    }

    [Fact]
    public void ComputePumpPositions_ReportsHopDistancesToBothAnchors()
    {
        var positions = LoopAnalysis.ComputePumpPositions(BuildPrimarySecondary());

        var primary = positions.Single(p => p.Pump.Id == "PP1");
        Assert.Equal(1, primary.DistanceFromSource);
        Assert.Equal(4, primary.DistanceToLoad);
        Assert.Equal(0.2, primary.Position, 9);
        Assert.True(primary.IsAnchored);

        var secondary = positions.Single(p => p.Pump.Id == "PS1");
        Assert.Equal(3, secondary.DistanceFromSource);
        Assert.Equal(2, secondary.DistanceToLoad);
        Assert.Equal(0.6, secondary.Position, 9);
        Assert.True(secondary.IsAnchored);
    }
}
