using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Core.Routing;
using Microsoft.Msagl.Drawing;
using Microsoft.Msagl.Layout.Layered;
using SbPlus.Core.Model;

namespace SbPlus.Core.Layout;

/// <summary>
/// Configures a drawing graph for the "process loop" reading of a hydronic system:
/// heat-transfer equipment in the first column, pumps grouped in the next, loads in
/// the last, with rectilinear edges.
///
/// AXIS MAPPING (empirically established — see <c>MsaglLayerConstraintSpikeTests</c>
/// and <c>ProcessLoopLayoutTests</c>): in UNTRANSFORMED Sugiyama settings the layer
/// axis is Y with the first layer at MAX Y, and X is the within-layer axis with
/// <c>AddLeftRightConstraint(l, r)</c> giving <c>l</c> the smaller X. With
/// <see cref="LayerAxisTransformation"/> = <c>Rotation(+PI/2)</c>, which maps
/// (x, y) -&gt; (-y, x), the layer axis moves onto X with the FIRST layer at MIN X
/// (columns read left-to-right: sources, pumps, ..., loads) and the within-layer axis
/// becomes +Y, so the RIGHTMOST node of a layer renders at the TOP.
/// </summary>
public static class ProcessLoopLayout
{
    /// <summary>
    /// Rectilinear routing is O(n^2)-ish in MSAGL; above this many edges fall back to
    /// the cheaper spline router.
    /// </summary>
    public const int RectilinearEdgeLimit = 400;

    /// <summary>
    /// The transformation that puts the layer axis on X with the first layer at MIN X.
    /// Single field so it can be flipped to <c>Rotation(-PI/2)</c> after live
    /// verification without touching the constraint logic (note that flipping it also
    /// flips which end of a layer is "top" — see <see cref="ChainWithinLayer"/>).
    /// </summary>
    internal static readonly PlaneTransformation LayerAxisTransformation =
        PlaneTransformation.Rotation(Math.PI / 2);

    public static void Configure(Graph msagl, SystemGraph graph)
    {
        ArgumentNullException.ThrowIfNull(msagl);
        ArgumentNullException.ThrowIfNull(graph);

        msagl.LayoutAlgorithmSettings = new SugiyamaLayoutSettings
        {
            NodeSeparation = 30,
            LayerSeparation = 70,
            Transformation = LayerAxisTransformation,
            EdgeRoutingSettings =
            {
                EdgeRoutingMode = graph.Edges.Count <= RectilinearEdgeLimit
                    ? EdgeRoutingMode.Rectilinear
                    : EdgeRoutingMode.SugiyamaSplines,
            },
        };

        ApplyConstraints(msagl, graph);
    }

    private static void ApplyConstraints(Graph msagl, SystemGraph graph)
    {
        var sources = NodesWithRole(msagl, graph, NodeRole.HeatTransfer);
        var pumps = NodesWithRole(msagl, graph, NodeRole.Pump);
        var loads = NodesWithRole(msagl, graph, NodeRole.Load);

        var constraints = msagl.LayerConstraints;

        // Edges are oriented away from the sources, so sources already land on the first
        // layer; pinning them there is a stabiliser rather than a fight with the algorithm.
        if (sources.Count > 0)
            constraints.PinNodesToMaxLayer([.. sources]);

        // A single pump needs no pin — grouping is only meaningful for two or more.
        if (pumps.Count >= 2)
            constraints.PinNodesToSameLayer([.. pumps]);

        // Without a source the graph may be a stub whose edge orientation is unrelated to
        // process flow; pinning loads to the far layer would then fight the orientation.
        if (loads.Count > 0 && sources.Count > 0)
            constraints.PinNodesToMinLayer([.. loads]);

        ChainWithinLayer(constraints, sources);
        ChainWithinLayer(constraints, pumps);

        // A within-layer chain is only meaningful for a group that shares a layer, so it is
        // emitted only when the loads were actually pinned above. Without a source the loads
        // are left free and their chain would be a cross-layer constraint: MSAGL cannot honour
        // it, and it perturbs the constrained ordering for no benefit.
        if (loads.Count > 0 && sources.Count > 0)
            ChainWithinLayer(constraints, loads);
    }

    /// <summary>
    /// Fixes the within-layer order of a role group so it is deterministic, with the
    /// LOWEST <c>ElementId</c> at the top. <paramref name="ordered"/> arrives sorted by
    /// ascending ElementId; because <see cref="LayerAxisTransformation"/> makes the
    /// rightmost node the top one, the left/right chain is emitted in DESCENDING order.
    /// A left/right chain only orders nodes that share a layer, so it is emitted only for
    /// groups the caller has also pinned to one layer — never for a group deliberately left
    /// free (sourceless loads), where the constraint spans layers and cannot be honoured.
    /// </summary>
    private static void ChainWithinLayer(LayerConstraints constraints, List<Node> ordered)
    {
        for (int i = ordered.Count - 1; i > 0; i--)
            constraints.AddLeftRightConstraint(ordered[i], ordered[i - 1]);
    }

    /// <summary>
    /// The msagl nodes for a role, ordered by ascending <c>ElementId</c>. Nodes missing
    /// from the drawing graph are skipped defensively.
    /// </summary>
    private static List<Node> NodesWithRole(Graph msagl, SystemGraph graph, NodeRole role)
    {
        var result = new List<Node>();
        foreach (var node in graph.Nodes.Where(n => n.Role == role).OrderBy(n => n.ElementId))
        {
            var msaglNode = msagl.FindNode(node.Id);
            if (msaglNode is not null)
                result.Add(msaglNode);
        }

        return result;
    }
}
