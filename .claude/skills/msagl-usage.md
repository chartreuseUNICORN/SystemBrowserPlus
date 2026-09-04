---
description: "MSAGL package setup, graph building, layout settings, and rendering modes"
---

# MSAGL Usage

## NuGet Packages

| Package | Purpose |
|---|---|
| `AutomaticGraphLayout` | Layout engine (core algorithms: Sugiyama, MDS, etc.) |
| `AutomaticGraphLayout.Drawing` | Drawing model (`Graph`, `Node`, `Edge`, `Color`, styles) |
| `AutomaticGraphLayout.WpfGraphControl` | WPF viewer control (Phase 2 prototype — swap out in Phase 4) |

## Building a Graph

```csharp
using Microsoft.Msagl.Drawing;

var graph = new Graph("systemName");

// Add nodes
var node = graph.AddNode("elementId_123");
node.LabelText = "V-101\nGate Valve";
node.Attr.Shape = Shape.Box;       // Box, Circle, Diamond, Ellipse, etc.
node.Attr.FillColor = Color.White;

// Add edges
var edge = graph.AddEdge("sourceId", "targetId");
edge.LabelText = "2\" Pipe";

// Dashed edge for logical-only connections
var logicalEdge = graph.AddEdge("sourceId", "logicalTargetId");
logicalEdge.Attr.AddStyle(Style.Dashed);
```

## Layout Algorithms

### SugiyamaLayoutSettings (layered/hierarchical)

Best for: distribution trees, electrical panel trees, supply-return hierarchies.

```csharp
var settings = new Microsoft.Msagl.Layout.Layered.SugiyamaLayoutSettings();
settings.Transformation = PlaneTransformation.Rotation(Math.PI / 2); // top-to-bottom
settings.NodeSeparation = 40;
settings.LayerSeparation = 60;
graph.LayoutAlgorithmSettings = settings;
```

### MdsLayoutSettings (force-directed / multidimensional scaling)

Best for: cyclic process loops, networks without clear hierarchy.

```csharp
var settings = new Microsoft.Msagl.Layout.MDS.MdsLayoutSettings();
graph.LayoutAlgorithmSettings = settings;
```

### Choosing an Algorithm

- Tree-like topology (panels, supply trees) -> Sugiyama
- Hydronic/process loops: the project now uses **Sugiyama + layer constraints**
  (`ProcessLoopLayout`), not MDS — constraints pin sources/pumps/loads to specific layers, which MDS
  cannot express. Keep MDS as a fallback for topologies with no natural source/pump/load ordering.

## Sugiyama layer constraints (verified with headless tests, MSAGL 1.1.12)

Verified by `tests\SbPlus.Core.Tests\Layout\MsaglLayerConstraintSpikeTests.cs` (headless, no Revit).

- Constraints live on the DRAWING graph: `graph.LayerConstraints.PinNodesToMinLayer` /
  `PinNodesToMaxLayer` / `PinNodesToSameLayer`, `AddUpDownConstraint`,
  `AddUpDownVerticalConstraint`, `AddLeftRightConstraint`, `AddSameLayerNeighbors` — all take
  `Drawing.Node`. `Graph.CreateGeometryGraph()` transfers them into the geometry
  `SugiyamaLayoutSettings`, so the WPF viewer honours them.
- Geometry facts (untransformed settings, i.e. no `Transformation` set): layers stack along
  **geometry Y**, each layer `LayerSeparation + nodeHeight` apart; X is the within-layer axis.
  Geometry "up" is **+Y** (the WPF viewer flips Y for the screen). With edges oriented away from
  sources, sources land naturally at MAX Y. Consequently `PinNodesToMaxLayer` pins to the
  **first** layer (the source end) and `PinNodesToMinLayer` pins to the **last** layer.
  `AddLeftRightConstraint(l, r)` gives `l` the smaller X.
- `AddUpDownConstraint` is reliable alone but produces an unstable, process-dependent result when
  it fights an opposing pin. **Contradictory constraints never throw** — MSAGL silently resolves
  them (either direction, non-deterministically) — so never emit a contradictory constraint set.
- Determinism holds only WITHIN a process (MSAGL keeps a process-wide `Random` in
  `Point.rnd`, drawn from by layered layout regardless of `RandomSeedForOrdering`); layouts are not
  byte-identical across sessions/processes.
- Recommended recipe for a source-first process layout: `PinNodesToMaxLayer` on sources,
  `PinNodesToSameLayer` on pumps (one shared layer), `PinNodesToMinLayer` on loads, then
  `AddLeftRightConstraint` to chain within-layer order. See `src\SbPlus.Core\Layout\ProcessLoopLayout.cs`
  (may still be in progress — referenced here by name only).
- Headless layout for tests: `graph.CreateGeometryGraph()`, set each
  `node.GeometryNode.BoundaryCurve = CurveFactory.CreateRectangle(w, h, new Point())`, then
  `LayoutHelpers.CalculateLayout(graph.GeometryGraph, graph.LayoutAlgorithmSettings, null)`, and
  read `GeometryNode.Center`. `EdgeRoutingMode.Rectilinear` works headless too.
- **UNVERIFIED — confirm at the next live UI check:** the repo's `LayoutDirection.SugiyamaLeftToRight`
  (no `Transformation` applied) produces layers stacked along geometry Y, which suggests it actually
  renders top-to-bottom on screen — the two enum labels may be swapped relative to what they render.
  `ProcessLoopLayout` therefore sets its own explicit rotation rather than trusting the enum name.
  This is a hypothesis from the spike tests, not confirmed against the live WPF viewer.

## Rectilinear Edge Routing

```csharp
graph.LayoutAlgorithmSettings.EdgeRoutingSettings.EdgeRoutingMode =
    Microsoft.Msagl.Core.Routing.EdgeRoutingMode.Rectilinear;
```

## Custom Node Boundary Curves (Phase 4)

For rendering custom symbol glyphs instead of standard shapes:

```csharp
node.Attr.Shape = Shape.DrawFromGeometry;
// After layout, access the geometry node:
var geomNode = graph.GeometryGraph.FindNodeByUserData(node.Id);
geomNode.BoundaryCurve = CurveFactory.CreateRectangle(width, height, center);
// Or create custom ICurve for symbol outlines
```

## Layout-Only Mode (Phase 4 Migration)

Run MSAGL purely as a layout engine, then render with your own WPF canvas:

```csharp
// 1. Build the graph normally
var graph = new Graph("system");
// ... add nodes and edges ...

// 2. Run layout
var geometryGraph = graph.GeometryGraph;
var settings = graph.LayoutAlgorithmSettings;
Microsoft.Msagl.Miscellaneous.LayoutHelpers.CalculateLayout(
    geometryGraph, settings, cancelToken: null);

// 3. Read computed positions
foreach (var gnode in geometryGraph.Nodes)
{
    var center = gnode.Center;       // Point { X, Y }
    var bbox = gnode.BoundingBox;    // Rectangle
    // Render your own symbol at this position
}

foreach (var gedge in geometryGraph.Edges)
{
    var curve = gedge.Curve;         // ICurve (LineSegment, CubicBezierSegment, Polyline)
    // Render your own line/path from this curve
}
```

## SVG Export

```csharp
using (var stream = File.Create("output.svg"))
{
    var svgWriter = new Microsoft.Msagl.Drawing.SvgGraphWriter(stream, graph);
    svgWriter.Write();
}
```

## Dynamic Label Updates After Initial Render

`GraphViewer.Invalidate()` (parameterless) is a **documented no-op** in MSAGL's own
source (`WpfGraphControl/GraphViewer.cs`):

```csharp
public void Invalidate() {
    //todo: is it right to do nothing
}
```

The per-object overload, `Invalidate(IViewerObject)`, exists but only repositions
the already-built label `FrameworkElement` (`VNode.Invalidate()` calls
`Common.PositionFrameworkElement(FrameworkElementOfNodeForLabel, ...)`); it never
re-renders the TextBlock's text. `FrameworkElementOfNodeForLabel` is `internal` to
MSAGL's assembly, so consuming code has no public way to touch it directly either.

Mutating `node.LabelText` on an already-rendered graph and calling `Invalidate()`
(either overload) will **not** make the new text visible. Verified against
`microsoft/automatic-graph-layout` source — do not assume otherwise from memory.

**The only reliable way to refresh rendered label text** is to let MSAGL rebuild
the node's visual from scratch by reassigning `GraphViewer.Graph` (same `Graph`/
`Node` object references are fine — this preserves `Attr.FillColor` and other
Drawing-model state like highlighting). This triggers `ProcessGraph()`, which
reconstructs every `VNode` from the current model, including corrected label text.

The cost: reassigning `.Graph` calls `SetInitialTransform()`, resetting pan/zoom.
Save and restore the public `Transform` property (`PlaneTransformation`, get/set)
around the reassignment to avoid that:

```csharp
var transform = viewer.Transform;
viewer.Graph = graph; // same graph reference, with updated node.LabelText values
viewer.Transform = transform;
```

## Performance Notes

For large graphs (1000+ nodes):
- Consider incremental layout (re-layout only changed subgraph)
- Virtualize label rendering (only render visible labels at current zoom)
- Run layout on a background thread, then marshal results to UI thread
- MSAGL layout itself is CPU-bound — for very large graphs, consider caching layout results
