using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

/// <summary>
/// Proves that <see cref="GraphCompactor.Compact"/> undoes synthetic chain padding of the
/// <see cref="LoopAnalysisTests"/> hydronic archetypes back to their original topology, and
/// that <see cref="LoopAnalysis"/> pump staging on the compacted graph reproduces the staging
/// asserted for the raw archetype. The archetype builders are reused from
/// <see cref="LoopAnalysisTests"/> (made <c>internal</c> there for this purpose).
/// </summary>
public class GraphCompactorLoopTests
{
    private static readonly int[] PaddingLengths = [2, 3];

    [Fact]
    public void HeaderedParallelPumps_CompactionUndoesPadding_AndStagingMatches() =>
        AssertRoundTrip(LoopAnalysisTests.BuildRecon());

    [Fact]
    public void PrimarySecondaryWithDecoupler_CompactionUndoesPadding_AndStagingMatches() =>
        AssertRoundTrip(LoopAnalysisTests.BuildPrimarySecondary());

    [Fact]
    public void VariablePrimaryFlowWithEndBypass_CompactionUndoesPadding_AndStagingMatches() =>
        AssertRoundTrip(LoopAnalysisTests.BuildVpf());

    [Fact]
    public void ThreeStagesInSeries_CompactionUndoesPadding_AndStagingMatches() =>
        AssertRoundTrip(LoopAnalysisTests.BuildThreeStages());

    /// <summary>
    /// The hop metric LoopAnalysis measures over is different on a padded-but-not-compacted
    /// graph (every original edge is now several hops), so no equality is asserted here — only
    /// that the call is safe and still finds stages for archetypes that have pumps.
    /// </summary>
    [Fact]
    public void PaddedButNotCompacted_DoesNotThrow_AndReturnsAtLeastOneStage()
    {
        SystemGraph[] archetypes =
        [
            LoopAnalysisTests.BuildRecon(),
            LoopAnalysisTests.BuildPrimarySecondary(),
            LoopAnalysisTests.BuildVpf(),
            LoopAnalysisTests.BuildThreeStages(),
        ];

        foreach (var archetype in archetypes)
        {
            foreach (var perEdge in PaddingLengths)
            {
                var padded = PadWithSegments(archetype, perEdge);

                var exception = Record.Exception(() => LoopAnalysis.GroupPumps(padded));

                Assert.Null(exception);
                Assert.True(LoopAnalysis.GroupPumps(padded).Count >= 1);
            }
        }
    }

    private static void AssertRoundTrip(SystemGraph archetype)
    {
        var expectedGroups = LoopAnalysis.GroupPumps(archetype);

        foreach (var perEdge in PaddingLengths)
        {
            var compacted = GraphCompactor.Compact(PadWithSegments(archetype, perEdge));

            Assert.Equal(archetype.Nodes.Select(n => n.Id), compacted.Nodes.Select(n => n.Id));
            Assert.Equal(UndirectedEdgePairs(archetype), UndirectedEdgePairs(compacted));
            Assert.All(compacted.Edges, e => Assert.Equal(perEdge, e.InlineComponents.Count));

            var actualGroups = LoopAnalysis.GroupPumps(compacted);

            Assert.Equal(expectedGroups.Count, actualGroups.Count);
            for (var i = 0; i < expectedGroups.Count; i++)
            {
                Assert.Equal(expectedGroups[i].Index, actualGroups[i].Index);
                Assert.Equal(expectedGroups[i].IsAnchored, actualGroups[i].IsAnchored);
                Assert.Equal(expectedGroups[i].Position, actualGroups[i].Position, 9);
                Assert.Equal(Ids(expectedGroups[i]), Ids(actualGroups[i]));
            }
        }
    }

    /// <summary>
    /// Returns a new graph where every edge A -> B is replaced by a chain
    /// A -> p1 -> p2 -> ... -> pk -> B of <paramref name="perEdge"/> new, unrelated, degree-2
    /// <see cref="NodeKind.Segment"/> nodes, so <see cref="GraphCompactor.Compact"/> collapses
    /// each chain back to a single edge. The original edge's Kind/ColorHex/Metadata (including
    /// any "Closing" flag) land on the first padded edge only, so exactly one edge of the run
    /// carries them. RootNodeId/Classifications/SystemIds/Discipline/SystemTypeName are carried
    /// through unchanged.
    /// </summary>
    private static SystemGraph PadWithSegments(SystemGraph graph, int perEdge)
    {
        var nodes = new List<SysNode>(graph.Nodes);
        var edges = new List<SysEdge>();
        var nextElementId = 100000L;

        foreach (var edge in graph.Edges)
        {
            var previous = edge.SourceId;

            for (var i = 1; i <= perEdge; i++)
            {
                var padId = $"{edge.SourceId}_{edge.TargetId}_p{i}";
                nodes.Add(new SysNode
                {
                    Id = padId,
                    ElementId = nextElementId++,
                    Kind = NodeKind.Segment,
                    Role = NodeRole.None,
                });

                edges.Add(i == 1
                    ? new SysEdge
                    {
                        SourceId = previous,
                        TargetId = padId,
                        Kind = edge.Kind,
                        ColorHex = edge.ColorHex,
                        Metadata = edge.Metadata,
                    }
                    : new SysEdge
                    {
                        SourceId = previous,
                        TargetId = padId,
                        Kind = EdgeKind.Modeled,
                    });

                previous = padId;
            }

            edges.Add(new SysEdge
            {
                SourceId = previous,
                TargetId = edge.TargetId,
                Kind = EdgeKind.Modeled,
            });
        }

        return graph with { Nodes = nodes, Edges = edges };
    }

    private static List<(string, string)> UndirectedEdgePairs(SystemGraph graph) =>
        [.. graph.Edges
            .Select(e => UndirectedPair(e.SourceId, e.TargetId))
            .OrderBy(p => p.Item1, StringComparer.Ordinal)
            .ThenBy(p => p.Item2, StringComparer.Ordinal)];

    private static (string, string) UndirectedPair(string a, string b) =>
        string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a);

    private static string[] Ids(PumpGroup group) => [.. group.Pumps.Select(p => p.Id)];
}
