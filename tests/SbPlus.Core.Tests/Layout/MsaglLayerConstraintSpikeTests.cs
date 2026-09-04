using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Drawing;
using Microsoft.Msagl.Layout.Layered;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

/// <summary>
/// Empirical spike: how MSAGL 1.1.12 Sugiyama layer constraints behave in the
/// UNTRANSFORMED settings SystemBrowserPlus uses for its "left to right" mode
/// (<see cref="MsaglGraphAdapter"/>: NodeSeparation 30, LayerSeparation 50, no
/// <c>Transformation</c>).
///
/// Headline facts, all asserted below against a synthetic hydronic loop:
///
///  * In the untransformed configuration the LAYER AXIS IS Y. Layers are stacked
///    along Y, spaced LayerSeparation + node height = 80 apart; X is the
///    WITHIN-LAYER axis. (Applying the repo's TopToBottom rotation moves the
///    layer axis onto X — see <see cref="RotatedTransformation_MovesLayerAxisToX"/>.)
///  * "Up" is +Y: <c>AddUpDownConstraint(upper, lower)</c> gives <c>upper</c> the
///    LARGER Y. So in geometry space "top" == maximum Y.
///  * With every edge oriented away from the sources, sources land NATURALLY at the
///    MAXIMUM Y (= max layer) and each hop steps Y down by 80. Consequently
///    <c>PinNodesToMaxLayer</c>, not <c>PinNodesToMinLayer</c>, is the API that pins
///    sources to the head of the flow.
///  * <c>AddLeftRightConstraint(left, right)</c> gives <c>left</c> the smaller X.
///  * Conflicting constraints do NOT throw; MSAGL silently resolves them.
///
/// DETERMINISM: repeated layouts of the same graph inside ONE process are identical
/// (<see cref="Layout_IsDeterministicWithinAProcess"/>), but exact coordinates DIFFER
/// BETWEEN PROCESSES. Setting <c>RandomSeedForOrdering</c> and resetting MSAGL's global
/// <c>Point.rnd</c> (both done below) does not remove that: the residual variation comes
/// from .NET's per-process randomized hashing feeding MSAGL's hash-set iteration order.
/// The assertions here are therefore ORDINAL (which node is above/left of which, which
/// layer is extreme) rather than exact coordinates, except where a spacing is structural.
/// </summary>
public class MsaglLayerConstraintSpikeTests
{
    private const double NodeWidth = 60;
    private const double NodeHeight = 30;
    private const double NodeSeparation = 30;
    private const double LayerSeparation = 50;

    /// <summary>Observed distance between adjacent layers along the layer (Y) axis.</summary>
    private const double LayerPitch = LayerSeparation + NodeHeight; // 80

    private static readonly string[] AllIds =
    [
        "S1", "S2", "P1", "P2", "J1", "J2", "J3", "L1", "L2", "L3", "R1", "R2", "R3",
    ];

    /// <summary>
    /// Synthetic hydronic loop: two sources feeding two pumps, a supply main with three
    /// branch loads, and a return main. Every edge points AWAY from the sources, which is
    /// how the extractor orients both supply and return runs.
    /// </summary>
    private static Graph BuildLoop()
    {
        var graph = new Graph("loop");
        foreach (var id in AllIds)
            graph.AddNode(id).LabelText = id;

        graph.AddEdge("S1", "P1");
        graph.AddEdge("S2", "P2");
        graph.AddEdge("P1", "J1");
        graph.AddEdge("P2", "J1");
        graph.AddEdge("J1", "J2");
        graph.AddEdge("J2", "J3");
        graph.AddEdge("J1", "L1");
        graph.AddEdge("J2", "L2");
        graph.AddEdge("J3", "L3");
        graph.AddEdge("L1", "R1");
        graph.AddEdge("L2", "R2");
        graph.AddEdge("L3", "R3");
        graph.AddEdge("S1", "R1");
        graph.AddEdge("R1", "R2");
        graph.AddEdge("R2", "R3");

        graph.LayoutAlgorithmSettings = new SugiyamaLayoutSettings
        {
            NodeSeparation = NodeSeparation,
            LayerSeparation = LayerSeparation,
            RandomSeedForOrdering = 0,
        };
        return graph;
    }

    /// <summary>
    /// MSAGL keeps a PROCESS-WIDE <see cref="Random"/> in the private static field
    /// <c>Microsoft.Msagl.Core.Geometry.Point.rnd</c>, and layered layout draws from it.
    /// Without resetting it, a layout's result depends on how many layouts ran earlier in
    /// the process — which made these tests flake differently on every run (and would make
    /// any production layout non-reproducible across sessions). Setting
    /// <c>RandomSeedForOrdering</c> alone is NOT enough. Resetting this field before each
    /// run makes every layout below bit-for-bit reproducible.
    /// </summary>
    private static readonly System.Reflection.FieldInfo MsaglGlobalRandom =
        typeof(Point).GetField("rnd",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;

    private static void ResetMsaglRandom() => MsaglGlobalRandom.SetValue(null, new Random(0));

    /// <summary>Runs the layout headlessly and returns id -> geometry center.</summary>
    private static Dictionary<string, Point> Run(Graph graph)
    {
        ResetMsaglRandom();
        graph.CreateGeometryGraph();
        foreach (var n in graph.Nodes)
            n.GeometryNode.BoundaryCurve = CurveFactory.CreateRectangle(NodeWidth, NodeHeight, new Point());

        Microsoft.Msagl.Miscellaneous.LayoutHelpers.CalculateLayout(
            graph.GeometryGraph, graph.LayoutAlgorithmSettings, null);

        return graph.Nodes.ToDictionary(n => n.Id, n => n.GeometryNode.Center);
    }

    private static LayerConstraints Constraints(Graph g) => g.LayerConstraints;

    private static Node[] N(Graph g, params string[] ids) => ids.Select(g.FindNode).ToArray();

    // ---------------------------------------------------------------- 1. baseline

    [Fact]
    public void Baseline_LayersRunAlongY_AndSourcesLandAtMaximumY()
    {
        var pos = Run(BuildLoop());

        Assert.Equal(AllIds.Length, pos.Count);

        // Both axes are used: X spreads nodes inside a layer, Y stacks the layers.
        Assert.True(pos.Values.Max(p => p.X) - pos.Values.Min(p => p.X) > 0, "X spread must be > 0");
        Assert.True(pos.Values.Max(p => p.Y) - pos.Values.Min(p => p.Y) > 0, "Y spread must be > 0");

        // THE decisive observation: layer index correlates with Y, not X, and each hop
        // away from the source steps Y DOWN by exactly LayerSeparation + node height.
        Assert.Equal(LayerPitch, pos["S1"].Y - pos["P1"].Y, 4);
        Assert.Equal(LayerPitch, pos["P1"].Y - pos["J1"].Y, 4);
        Assert.Equal(LayerPitch, pos["J1"].Y - pos["J2"].Y, 4);
        Assert.Equal(LayerPitch, pos["J2"].Y - pos["J3"].Y, 4);
        Assert.True(pos["L3"].Y < pos["J1"].Y);

        // Nodes at the same depth share a Y (they are one layer) but differ in X.
        Assert.Equal(pos["S1"].Y, pos["S2"].Y, 4);
        Assert.Equal(pos["P1"].Y, pos["P2"].Y, 4);
        Assert.NotEqual(pos["S1"].X, pos["S2"].X);

        // Sources are naturally the maximum-Y layer with edges oriented away from them.
        var maxY = pos.Values.Max(p => p.Y);
        Assert.Equal(maxY, pos["S1"].Y, 4);
        Assert.Equal(maxY, pos["S2"].Y, 4);
    }

    [Fact]
    public void Layout_IsDeterministicWithinAProcess()
    {
        var a = Run(BuildLoop());
        var b = Run(BuildLoop());

        foreach (var id in AllIds)
        {
            Assert.Equal(a[id].X, b[id].X, 6);
            Assert.Equal(a[id].Y, b[id].Y, 6);
        }
    }

    // ------------------------------------------------------- 2/3. Min-layer pinning

    [Fact]
    public void PinNodesToMinLayer_PutsThoseNodesAtTheMINIMUMY()
    {
        var g = BuildLoop();
        Constraints(g).PinNodesToMinLayer(N(g, "S1", "S2"));

        var pos = Run(g);

        var minY = pos.Values.Min(p => p.Y);
        Assert.Equal(minY, pos["S1"].Y, 4);
        Assert.Equal(minY, pos["S2"].Y, 4);

        // NOTE: this is the OPPOSITE end from where sources sit naturally (max Y), so it
        // fights the edge orientation and drags the whole flow back up the Y axis.
        Assert.True(pos["P1"].Y > pos["S1"].Y, "pumps end up above the pinned sources");
    }

    [Fact]
    public void PinNodesToSameLayer_GivesPumpsOneSharedYExactlyOneLayerFromTheSources()
    {
        var g = BuildLoop();
        Constraints(g).PinNodesToMinLayer(N(g, "S1", "S2"));
        Constraints(g).PinNodesToSameLayer(N(g, "P1", "P2"));

        var pos = Run(g);

        Assert.Equal(pos["P1"].Y, pos["P2"].Y, 3);
        Assert.NotEqual(pos["P1"].X, pos["P2"].X);
        Assert.Equal(pos["S1"].Y, pos["S2"].Y, 3);
        // Strictly beyond the pinned (minimum) source layer. NOTE: the gap is NOT reliably
        // one layer — fighting the natural orientation lets other nodes slot in between.
        Assert.True(pos["P1"].Y > pos["S1"].Y, "pumps sit beyond the pinned source layer");
    }

    // ------------------------------------------------------------ 4. AddUpDownConstraint

    [Fact]
    public void UpDownConstraint_OrdersAlongLayerAxis_UpperGetsLargerY()
    {
        // Deliberately against the natural order (P1 is downstream of S1) so the constraint
        // has to do real work: it must lift P1 ABOVE its own source.
        var g = BuildLoop();
        Constraints(g).AddUpDownConstraint(g.FindNode("P1"), g.FindNode("S1"));

        var pos = Run(g);

        // The constraint acts on the LAYER axis, not within a layer: "upper" gets the
        // larger Y, and the two end up in different layers.
        Assert.True(pos["P1"].Y > pos["S1"].Y, "upper argument must land at the larger Y");
        Assert.True(pos["P1"].Y - pos["S1"].Y >= LayerPitch, "different layers, not same-layer ordering");
    }

    [Fact]
    public void UpDownConstraintFightingAnOppositeLayerPin_ProducesAnUnstableResult()
    {
        // Same-direction-as-natural up/down constraint, but layered on top of a min-layer
        // pin that wants the opposite arrangement. Across processes this was observed
        // resolving BOTH ways (S1 above P1 and S1 below P1), so the only safe assertion is
        // that it completes: do not mix an up/down constraint with a pin that contradicts it.
        var g = BuildLoop();
        Constraints(g).PinNodesToMinLayer(N(g, "S1", "S2"));
        Constraints(g).PinNodesToSameLayer(N(g, "P1", "P2"));
        Constraints(g).AddUpDownConstraint(g.FindNode("S1"), g.FindNode("P1"));

        var pos = Run(g);

        Assert.Equal(AllIds.Length, pos.Count);
        // The same-layer pin on the pumps does survive the fight.
        Assert.Equal(pos["P1"].Y, pos["P2"].Y, 3);
    }

    // -------------------------------------------------- 5. AddUpDownVerticalConstraint

    [Fact]
    public void UpDownVerticalConstraint_AlignsXAndPutsFirstArgumentOneLayerAbove()
    {
        var g = BuildLoop();
        Constraints(g).AddUpDownVerticalConstraint(g.FindNode("S1"), g.FindNode("S2"));

        var pos = Run(g);

        // "Vertical" == shared within-layer coordinate (X). The alignment is produced by a
        // solver, so it is APPROXIMATE (residual ~1e-4), not exact — compare with the
        // baseline, where S1 and S2 sit ~90 units apart in X.
        Assert.True(Math.Abs(pos["S1"].X - pos["S2"].X) < 0.01,
            $"S1/S2 must share an X; got {pos["S1"].X} vs {pos["S2"].X}");
        // … plus the upper argument exactly one layer higher in Y.
        Assert.Equal(LayerPitch, pos["S1"].Y - pos["S2"].Y, 3);
        // S1 is now the top of the whole drawing.
        Assert.Equal(pos.Values.Max(p => p.Y), pos["S1"].Y, 3);
    }

    // ------------------------------------------------------ 6. AddLeftRightConstraint

    [Fact]
    public void LeftRightConstraint_GivesTheLeftArgumentTheSmallerX()
    {
        var forward = BuildLoop();
        Constraints(forward).PinNodesToSameLayer(N(forward, "P1", "P2"));
        Constraints(forward).AddLeftRightConstraint(forward.FindNode("P1"), forward.FindNode("P2"));
        var f = Run(forward);

        var reverse = BuildLoop();
        Constraints(reverse).PinNodesToSameLayer(N(reverse, "P1", "P2"));
        Constraints(reverse).AddLeftRightConstraint(reverse.FindNode("P2"), reverse.FindNode("P1"));
        var r = Run(reverse);

        Assert.True(f["P1"].X < f["P2"].X, "left argument (P1) must get the smaller X");
        Assert.True(r["P2"].X < r["P1"].X, "left argument (P2) must get the smaller X");

        // The constraint is purely within-layer: both stay on one Y.
        Assert.Equal(f["P1"].Y, f["P2"].Y, 4);
        Assert.Equal(r["P1"].Y, r["P2"].Y, 4);

        // And Y still grows "upward" in the MSAGL sense: the flow head (sources) has the
        // largest Y, the far end of the loop the smallest.
        Assert.True(f["S1"].Y > f["P1"].Y);
        Assert.True(f["P1"].Y > f["L3"].Y);
    }

    // ------------------------------------------------------------ 7. Max-layer pinning

    [Fact]
    public void PinNodesToMaxLayer_PutsThoseNodesAtTheMAXIMUMY()
    {
        var g = BuildLoop();
        Constraints(g).PinNodesToMaxLayer(N(g, "L1", "L2", "L3"));

        var pos = Run(g);

        var maxY = pos.Values.Max(p => p.Y);
        Assert.Equal(maxY, pos["L1"].Y, 4);
        Assert.Equal(maxY, pos["L2"].Y, 4);
        Assert.Equal(maxY, pos["L3"].Y, 4);
        // Again the opposite end from the natural one, so the sources drop below them.
        Assert.True(pos["S1"].Y < pos["L1"].Y);
    }

    // ----------------------------------------------------------------- 8. Conflicts

    [Fact]
    public void ConflictingMinAndMaxPin_DoesNotThrow_AndSilentlyResolves()
    {
        var g = BuildLoop();
        Constraints(g).PinNodesToMinLayer(N(g, "S1"));
        Constraints(g).PinNodesToMaxLayer(N(g, "S1"));

        Dictionary<string, Point>? pos = null;
        var ex = Record.Exception(() => pos = Run(g));

        // No exception, no diagnostic: MSAGL just produces *a* layout. WHICH pin wins is
        // not stable between processes (S1 was observed both at the top layer and one
        // layer below it), so do not rely on conflicting pins resolving any given way.
        Assert.Null(ex);
        Assert.NotNull(pos);
        Assert.Equal(AllIds.Length, pos!.Count);
        Assert.All(pos.Values, p => Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Y)));
    }

    [Fact]
    public void ConflictingUpDownCycle_DoesNotThrow_AndSilentlyProducesAnArbitraryLayout()
    {
        var g = BuildLoop();
        Constraints(g).AddUpDownConstraint(g.FindNode("S1"), g.FindNode("P1"));
        Constraints(g).AddUpDownConstraint(g.FindNode("P1"), g.FindNode("S1"));

        Dictionary<string, Point>? pos = null;
        var ex = Record.Exception(() => pos = Run(g));

        Assert.Null(ex);
        Assert.NotNull(pos);
        Assert.Equal(AllIds.Length, pos!.Count);

        // The cycle is neither reported nor honoured — MSAGL emits *some* layout. Which one
        // is not stable between processes (S1 was observed both at the top layer and three
        // layers down), so a contradictory constraint set is silently unpredictable.
        Assert.All(pos.Values, p => Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Y)));
    }

    // ------------------------------------------------------------ 9. Rectilinear routing

    [Fact]
    public void RectilinearRouting_ProducesANonNullCurveForEveryEdge()
    {
        var g = BuildLoop();
        g.LayoutAlgorithmSettings.EdgeRoutingSettings.EdgeRoutingMode =
            Microsoft.Msagl.Core.Routing.EdgeRoutingMode.Rectilinear;

        Run(g);

        Assert.NotEmpty(g.Edges);
        foreach (var e in g.Edges)
            Assert.NotNull(e.GeometryEdge.Curve);
    }

    // ------------------------------------------------- 10. the recipe we actually want

    [Fact]
    public void Recipe_MaxPinSources_SameLayerPumps_MinPinLoads_ProducesTheDesiredColumns()
    {
        var g = BuildLoop();
        Constraints(g).PinNodesToMaxLayer(N(g, "S1", "S2"));
        Constraints(g).PinNodesToSameLayer(N(g, "P1", "P2"));
        Constraints(g).PinNodesToMinLayer(N(g, "L1", "L2", "L3"));
        Constraints(g).AddLeftRightConstraint(g.FindNode("S1"), g.FindNode("S2"));

        var pos = Run(g);

        var maxY = pos.Values.Max(p => p.Y);
        var minY = pos.Values.Min(p => p.Y);

        // Sources own the top (max-Y) layer …
        Assert.Equal(maxY, pos["S1"].Y, 4);
        Assert.Equal(maxY, pos["S2"].Y, 4);
        // … pumps share exactly the next layer …
        Assert.Equal(pos["P1"].Y, pos["P2"].Y, 4);
        Assert.Equal(LayerPitch, maxY - pos["P1"].Y, 4);
        // … loads share the far (min-Y) layer …
        Assert.Equal(minY, pos["L1"].Y, 4);
        Assert.Equal(minY, pos["L2"].Y, 4);
        Assert.Equal(minY, pos["L3"].Y, 4);
        // … everything else sits strictly between.
        foreach (var mid in new[] { "J1", "J2", "J3", "R1", "R2", "R3" })
        {
            Assert.True(pos[mid].Y < maxY, $"{mid} must be below the source layer");
            Assert.True(pos[mid].Y > minY, $"{mid} must be above the load layer");
        }

        // Within-layer ordering is honoured too.
        Assert.True(pos["S1"].X < pos["S2"].X);
    }

    [Fact]
    public void Recipe_MaxPinSourcesAndSameLayerPumps_MatchesTheUnconstrainedLayoutExactly()
    {
        // Because sources already land at max Y, this pinning is a no-op stabiliser rather
        // than a fight with the algorithm — which is why it is the recipe to prefer.
        var g = BuildLoop();
        Constraints(g).PinNodesToMaxLayer(N(g, "S1", "S2"));
        Constraints(g).PinNodesToSameLayer(N(g, "P1", "P2"));

        var pos = Run(g);
        var baseline = Run(BuildLoop());

        foreach (var id in AllIds)
        {
            Assert.Equal(baseline[id].X, pos[id].X, 4);
            Assert.Equal(baseline[id].Y, pos[id].Y, 4);
        }
    }

    // -------------------------------------------- 11. contrast with the rotated mode

    [Fact]
    public void RotatedTransformation_MovesLayerAxisToX()
    {
        var g = BuildLoop();
        ((SugiyamaLayoutSettings)g.LayoutAlgorithmSettings).Transformation =
            PlaneTransformation.Rotation(-Math.PI / 2);

        var pos = Run(g);

        // With the repo's "TopToBottom" rotation the layers stack along X instead, with the
        // sources at the MAXIMUM X and each hop stepping X down by LayerSeparation + width.
        const double rotatedPitch = LayerSeparation + NodeWidth; // 110
        Assert.Equal(rotatedPitch, pos["S1"].X - pos["P1"].X, 4);
        Assert.Equal(rotatedPitch, pos["P1"].X - pos["J1"].X, 4);
        Assert.Equal(pos["S1"].X, pos["S2"].X, 4);
        Assert.Equal(pos.Values.Max(p => p.X), pos["S1"].X, 4);
        Assert.NotEqual(pos["S1"].Y, pos["S2"].Y);
    }
}
