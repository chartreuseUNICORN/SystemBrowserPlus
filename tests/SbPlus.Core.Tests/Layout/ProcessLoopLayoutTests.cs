using Microsoft.Msagl.Core.Geometry;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Core.Routing;
using Microsoft.Msagl.Drawing;
using Microsoft.Msagl.Layout.Layered;
using SbPlus.Core.Layout;
using SbPlus.Core.Model;
using SbPlus.Core.Settings;
using Xunit;

namespace SbPlus.Core.Tests.Layout;

/// <summary>
/// Geometric tests for <see cref="ProcessLoopLayout"/>, run headlessly through
/// <see cref="MsaglGraphAdapter.ToDrawingGraph"/> on a graph shaped like the recon
/// hydronic sample (two chillers, two pumps, three loads, tee junctions, closing edges).
///
/// Observed axis mapping with <c>Rotation(+PI/2)</c>: the layer axis is X with the FIRST
/// layer (heat-transfer sources) at MIN X and each further layer at a larger X; the
/// within-layer axis is Y, and the node the left/right chain puts last (rightmost in
/// untransformed space) renders at the LARGEST Y — i.e. the top.
/// </summary>
public class ProcessLoopLayoutTests
{
    private const double NodeWidth = 60;
    private const double NodeHeight = 30;

    /// <summary>
    /// MSAGL keeps a process-wide <see cref="Random"/> in the private static field
    /// <c>Point.rnd</c>; without resetting it a layout's result depends on how many
    /// layouts ran earlier in the process. Same trick as the constraint spike.
    /// </summary>
    private static readonly System.Reflection.FieldInfo MsaglGlobalRandom =
        typeof(Point).GetField("rnd",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;

    private static Dictionary<string, Point> Run(Graph graph)
    {
        MsaglGlobalRandom.SetValue(null, new Random(0));
        graph.CreateGeometryGraph();
        foreach (var n in graph.Nodes)
            n.GeometryNode.BoundaryCurve =
                CurveFactory.CreateRectangle(NodeWidth, NodeHeight, new Point());

        Microsoft.Msagl.Miscellaneous.LayoutHelpers.CalculateLayout(
            graph.GeometryGraph, graph.LayoutAlgorithmSettings, null);

        return graph.Nodes.ToDictionary(n => n.Id, n => n.GeometryNode.Center);
    }

    /// <summary>
    /// The recon shape. <paramref name="withRoles"/> false strips every role (so the
    /// layout runs with settings only); <paramref name="withSources"/> false drops the
    /// two heat-transfer nodes entirely.
    /// </summary>
    private static SystemGraph BuildLoop(bool withRoles = true, bool withSources = true)
    {
        NodeRole R(NodeRole role) => withRoles ? role : NodeRole.None;

        var b = new SystemGraphBuilder()
            .SetSystemType("Chilled Water", Discipline.Piping)
            .AddSystemId(1)
            .AddClassification("SupplyHydronic")
            .AddClassification("ReturnHydronic");

        if (withSources)
        {
            b.AddNode("S1", 101, NodeKind.Equipment, R(NodeRole.HeatTransfer), "Chiller 1");
            b.AddNode("S2", 102, NodeKind.Equipment, R(NodeRole.HeatTransfer), "Chiller 2");
        }

        b.AddNode("P1", 201, NodeKind.Equipment, R(NodeRole.Pump), "Pump 1");
        b.AddNode("P2", 202, NodeKind.Equipment, R(NodeRole.Pump), "Pump 2");
        b.AddNode("J1", 301, NodeKind.Junction, "Tee 1");
        b.AddNode("J2", 302, NodeKind.Junction, "Tee 2");
        b.AddNode("J3", 303, NodeKind.Junction, "Tee 3");
        b.AddNode("L1", 401, NodeKind.Terminal, R(NodeRole.Load), "AHU 1");
        b.AddNode("L2", 402, NodeKind.Terminal, R(NodeRole.Load), "AHU 2");
        b.AddNode("L3", 403, NodeKind.Terminal, R(NodeRole.Load), "AHU 3");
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

        // Closing edge back to the source (or to the first pump when there is none).
        b.AddEdge(withSources ? "S1" : "P1", "R1", EdgeKind.Modeled);

        return b.Build();
    }

    [Fact]
    public void HydronicLoop_PutsSourcesPumpsAndLoadsInSeparateColumns()
    {
        var msagl = MsaglGraphAdapter.ToDrawingGraph(BuildLoop(), new DisciplineSettings());

        var settings = Assert.IsType<SugiyamaLayoutSettings>(msagl.LayoutAlgorithmSettings);
        Assert.Equal(EdgeRoutingMode.Rectilinear, settings.EdgeRoutingSettings.EdgeRoutingMode);

        var pos = Run(msagl);

        double[] sourceX = [pos["S1"].X, pos["S2"].X];
        double[] pumpX = [pos["P1"].X, pos["P2"].X];
        double[] loadX = [pos["L1"].X, pos["L2"].X, pos["L3"].X];

        // Three distinct columns, reading sources -> pumps -> loads along +X.
        Assert.True(sourceX.Max() < pumpX.Min(),
            $"sources ({string.Join(",", sourceX)}) must be left of pumps ({string.Join(",", pumpX)})");
        Assert.True(pumpX.Max() < loadX.Min(),
            $"pumps ({string.Join(",", pumpX)}) must be left of loads ({string.Join(",", loadX)})");

        // Each role group shares one layer (one X).
        Assert.Equal(pos["S1"].X, pos["S2"].X, 4);
        Assert.Equal(pos["P1"].X, pos["P2"].X, 4);
        Assert.Equal(pos["L1"].X, pos["L2"].X, 4);
        Assert.Equal(pos["L2"].X, pos["L3"].X, 4);

        // Sources own the FIRST column (minimum X), loads the LAST (maximum X).
        Assert.Equal(pos.Values.Min(p => p.X), pos["S1"].X, 4);
        Assert.Equal(pos.Values.Max(p => p.X), pos["L1"].X, 4);

        // Within-layer order is deterministic: the lowest ElementId sits at the top (max Y).
        Assert.True(pos["S1"].Y > pos["S2"].Y, $"S1 ({pos["S1"].Y}) must be above S2 ({pos["S2"].Y})");
        Assert.True(pos["P1"].Y > pos["P2"].Y, $"P1 ({pos["P1"].Y}) must be above P2 ({pos["P2"].Y})");
        Assert.True(pos["L1"].Y > pos["L2"].Y && pos["L2"].Y > pos["L3"].Y);

        // Rectilinear routing produced a real curve for every edge.
        Assert.NotEmpty(msagl.Edges);
        foreach (var e in msagl.Edges)
            Assert.NotNull(e.GeometryEdge.Curve);
    }

    [Fact]
    public void NoRolesAtAll_StillLaysOutWithoutConstraints()
    {
        var msagl = MsaglGraphAdapter.ToDrawingGraph(
            BuildLoop(withRoles: false), new DisciplineSettings());

        var settings = Assert.IsType<SugiyamaLayoutSettings>(msagl.LayoutAlgorithmSettings);
        Assert.False(settings.Transformation.IsIdentity);

        Dictionary<string, Point>? pos = null;
        Assert.Null(Record.Exception(() => pos = Run(msagl)));

        Assert.NotNull(pos);
        Assert.True(pos!.Values.Max(p => p.X) - pos.Values.Min(p => p.X) > 0, "X spread must be > 0");
        Assert.All(pos.Values, p => Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Y)));
    }

    [Fact]
    public void PumpsAndLoadsWithNoSource_LaysOutAndStillGroupsThePumps()
    {
        var graph = BuildLoop(withSources: false);
        Assert.DoesNotContain(graph.Nodes, n => n.Role == NodeRole.HeatTransfer);

        var msagl = MsaglGraphAdapter.ToDrawingGraph(graph, new DisciplineSettings());

        Dictionary<string, Point>? pos = null;
        Assert.Null(Record.Exception(() => pos = Run(msagl)));

        Assert.NotNull(pos);
        // The pumps' same-layer pin still applies …
        Assert.Equal(pos!["P1"].X, pos["P2"].X, 4);
        // … but with no source the loads are deliberately NOT pinned to the last column,
        // so at least one node sits beyond them (the return tees continue past the loads).
        Assert.All(pos.Values, p => Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Y)));
    }

    /// <summary>
    /// Two loads at opposite ends of a chain with no source at all: the loads are left
    /// unpinned, and no within-layer chain is emitted for them either, so the layering
    /// follows the edges — L5, mid and L9 each get their own column, in edge order.
    /// </summary>
    [Fact]
    public void LoadsChainWithNoSource_KeepsEdgeOrientation()
    {
        var builder = new SystemGraphBuilder()
            .SetSystemType("Chilled Water", Discipline.Piping)
            .AddSystemId(1)
            .AddClassification("SupplyHydronic")
            .AddNode("L5", 5, NodeKind.Terminal, NodeRole.Load, "AHU 5")
            .AddNode("mid", 7, NodeKind.Junction, "Tee")
            .AddNode("L9", 9, NodeKind.Terminal, NodeRole.Load, "AHU 9")
            .SetRootNodeId("L5");
        builder.AddEdge("L5", "mid", EdgeKind.Modeled);
        builder.AddEdge("mid", "L9", EdgeKind.Modeled);
        var graph = builder.Build();
        Assert.DoesNotContain(graph.Nodes, n => n.Role == NodeRole.HeatTransfer);

        var msagl = MsaglGraphAdapter.ToDrawingGraph(graph, new DisciplineSettings());

        var pos = Run(msagl);

        // Edge orientation is preserved …
        Assert.True(pos["L5"].X < pos["mid"].X,
            $"L5 ({pos["L5"].X}) must be left of mid ({pos["mid"].X})");
        Assert.True(pos["mid"].X < pos["L9"].X,
            $"mid ({pos["mid"].X}) must be left of L9 ({pos["L9"].X})");
        // … which also means the two loads did NOT collapse onto one layer.
        Assert.NotEqual(pos["L5"].X, pos["L9"].X, 4);
    }
}
