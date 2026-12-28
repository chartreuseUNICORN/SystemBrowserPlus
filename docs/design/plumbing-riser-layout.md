# Plumbing riser layout

How domestic water, sanitary, vent and fire protection piping is drawn: every component on the row of its building
level, risers as vertical columns. Hydronic systems have their own drawing with other rules, see `docs/riser-layout.md`.

Code: `src/SbPlus.Core/Layout/Constructive/` (`PlumbingRiserLayout`, spacing in `PlumbingRiserOptions`), selection in
`src/SbPlus.Core/Layout/LayoutSelector.cs`. Tests: `tests/SbPlus.Core.Tests/Layout/Constructive/`.

Every coordinate is computed from a rule and none is searched for, so the same graph always gives the same drawing.
Y points up. The lowest level in `SystemGraph.Levels` has its row at `y = 0`, x grows to the right.

## How it is drawn

1. `LayoutSelector.Resolve` returns `LayoutDirection.PlumbingRiser`, and `MsaglGraphAdapter` puts a `ConstructivePlan`
   on the drawing graph (`graph.UserData`) with the graph and an `INodePlacer`, here `PlumbingRiserLayout`.
2. `SchematicLayoutEngine.Layout` measures every component with its label and asks the placer for positions, where it
   would otherwise ask MSAGL.
3. `SchematicLayoutEngine.Reroute` turns the symbols and routes the lines, as for every other drawing. A dragged
   component stays where it is dropped, and its lines snap back on.
4. The plan stretches the floor lines past everything on the drawing after each routing, so they follow a drag.
   `RiserOverlay` draws them in the pane and `RiserSvg` in the SVG.

Another drawing with rules of its own needs only another `INodePlacer`, and a case in the selector and the adapter.

## Inputs

| Input | Used for |
|---|---|
| `SystemGraph.Levels` (id, name, elevation in feet) | the rows, and one floor line per level |
| `SysNode.Metadata["LevelElevation"]` (`PipeData.LevelElevation`) | which row a node is on |
| `SysNode.Metadata["Level"]` (`PipeData.Level`) | the same, when only the name is there |
| `SysEdge` endpoints | finding risers, distances along a branch |
| `SystemGraph.RootNodeId` | order of the risers from left to right |
| `SystemGraph.Classifications` | selection only |
| size of each component with its label | every spacing |

Not read: `LevelSource`, the elevation of a component within its level, flow direction, critical path.

## Rules

### 1. Selection

The drawing is used when all of these hold:

- the discipline is Piping and no classification is hydronic (`SupplyHydronic`, `ReturnHydronic`, `OtherPipe`). A
  hydronic graph that knows its levels still gets the hydronic drawing;
- some classification starts with `Domestic`, `Sanitary`, `Vent` or `FireProtect`
  (`LayoutSelector.PlumbingClassificationPrefixes`, case-insensitive);
- the graph has at least two levels. With one it is a plan;
- at least half the nodes have a `LevelElevation`;
- the settings "Riser layout" and component symbols are on. With either off, the chosen layout direction applies.

Plain pipe, elbows and other two-ended fittings are folded into the lines, as in every drawing by floor
(`LayoutSelector.Fold`, `IsByFloor`), whatever "Compact layout" says. Without that, a building sanitary system came out
85 times as wide as high.

It does not depend on "Auto process layout", which is a hydronic setting. It is not offered in the layout direction
list, because it cannot be drawn for an arbitrary system; a settings file that names it gets left to right.

### 2. The level grid

Levels are sorted ascending by elevation (they arrive that way; the layout does not rely on it).
Level index `i` is drawn at `y = i * rowStep`, where

```
rowStep = max(LevelGap /* 120 */, tallest box in the graph + MinClearance /* 24 */)
```

— one uniform step for the whole drawing, because a building level is a straight line and a
per-column row height would bend it.

A node's level is, in order:

1. the `Levels` entry whose elevation is nearest `Metadata[LevelElevation]` (an exact hit when
   the extractor set it, which is the normal case);
2. the entry whose `Name` equals `Metadata[Level]`, when only the name survived;
3. the level of a levelled neighbour — the **lower** one when neighbours disagree, because a
   fitting between two floors belongs to the branch below it. This spreads outwards in waves
   (each round reads only what previous rounds decided), so the answer never depends on node
   order;
4. nothing: the node goes to the stack beside the drawing (rule 6).

### 3. Risers

A **riser edge** is an edge whose two ends sit on different levels. A **riser stack** is a
connected component of the sub-graph of riser edges plus the nodes they touch. Each stack gets
one column x, and every node of that stack is drawn on it — that is what makes a riser a straight
vertical line.

Columns run left to right in breadth-first discovery order from the root: `graph.RootNodeId` when
it names a real node, otherwise the busiest node on the lowest occupied level (the building drain
of a sanitary graph, the service entry of a supply one). Stacks the root cannot reach follow, in
element-id order.

A stack can have several nodes on one level — a riser segment plus the tee that leaves it. Levels
are exact, so they cannot be separated vertically; instead the **continuity node** (the one a
riser edge reaches from both above and below, so the vertical line runs through it) keeps the
column x and the rest stand side by side to its right, `InlineSpacing` (30, widened, see rule 4)
apart, in element-id order. With no continuity node the lowest element id holds the column.

### 4. Branches

Every node that is not on a riser is drawn on its own level, to the right of the riser it hangs
off, ordered by hop distance along **same-level** edges. That ordering is the whole reason
fixtures land at the far end: a fixture is always the last thing on a run.

For a level's connected component (over same-level edges only):

- **No riser in it** — a level island. It gets a column of its own to the right of every riser,
  seeded by its busiest node, and the rest hang off that seed by hops. Nothing is dropped for
  being unreachable from a riser.
- **One riser** — every other node hangs off it: desired x = riser x + extras span +
  `hop * BranchSpacing` (60).
- **Two or more risers** — a node is drawn *between* two of them only when it is genuinely on the
  run from one to the other, `d(A,n) + d(n,B) == d(A,B)`; those are spread evenly across the two
  columns in run-distance order. Everything else hangs off its nearest riser as above, so a
  fixture on a branch *past* the second riser is not dragged back between them.

Spacings are desired minimums. The gap between two adjacent columns is
`max(RiserSpacing /* 220 */, slots)`, where `slots` is the sum of the slots on the level that needs most, plus half
a slot for each of the two columns, and the slot of a box is `max(BranchSpacing, its own width + MinClearance)`. Each
gap is then swept left to right in desired-position order, every node half its own slot and half the previous one away
from the previous node, or further out at its desired position, capped so the slots still to come all fit before the
next column. Two consequences worth stating: **no two boxes on a level can overlap**, ever, by construction; and one
long label widens its own slot and no other.

### 5. Floors

Every level gets a line with its name at the left end, also a level nothing stands on: a missing floor is a drafting
error. The line runs just below the row, not through it, so it cannot be mistaken for a pipe and components stand
on it. It reaches past the drawing on both sides, and the names stay clear of the components. Floors keep their height
when a component is dragged, and only get longer or shorter.

### 6. Nodes without a level

They are stacked vertically to the right of the drawing, centred on it, in element id order. Nothing is ever dropped.

Every ordering ends in element id and then node id, so reversing the node and edge lists changes nothing.

## Examples

`PlumbingArchetypes.OneRiserThreeLevels()`: three levels, one domestic cold water riser, a tee per level feeding two
fixtures through a short run each, service entry on level 1. The order is that of the real placement:

```
Level 3 ──  R3      T3      S3a     S3b     F3a     F3b   ────────
Level 2 ──  R2      T2      S2a     S2b     F2a     F2b   ────────
Level 1 ──  R1      SVC     T1      S1a     S1b     F1a     F1b
            │
        riser column (x = 0 on every level)
```

`R*` riser segments, `T*` the tee off the riser, `S*` the branch runs, `F*` the fixtures. The
dashes are the floor lines. `TwoRisersSecondStartsOnLevelTwo()` adds a second
riser fed from riser A's level-2 tee through a horizontal main `M2`:

```
Level 3 ──  RA3    TA3    FA3            RB3    TB3    FB3  ──
Level 2 ──  RA2    TA2    FA2    M2      RB2    TB2    FB2  ──
Level 1 ──  RA1    SVC    TA1    FA1                        ──
            │                            │
         riser A                      riser B (starts on level 2)
```

`TA2` and `M2` are on the run between the two columns and are spread across it; `FA2` hangs off
riser A and `FB2` off riser B, neither dragged between them.

## Known limitations

1. **No plumbing drafting conventions.** Vents above the fixture, stacks through the roof and the isometric (30 degree)
   riser are not drawn. This is an orthogonal grid of levels and columns.
2. **A riser can jog at a pipe.** The columns are straight, and so is the line between tees. A pipe symbol has one
   connection point at each end, though, so the line goes around it where the pipe lies flat or has a third connection.
   Folding takes most pipes away.
3. **No shaft grouping.** Risers in one shaft are drawn in discovery order. Nothing keeps a hot and cold pair together.
4. **The level is the extractor's.** Without a level in Revit it is the highest one at or below the component, which
   suits sanitary piping but can be wrong for an overhead main.
5. **An inferred level is the lower one on a tie.** A fitting between two floors could as well belong above.
6. **Dead-end stubs stay as bare nodes**, as in every layout (PROJECT-STATUS item 16).
7. **A run on one level that reaches no riser gets a column of its own**, which can widen a drawing with much debris.

## Adding an example

Add a builder to `PlumbingArchetypes`, with element ids that make the intended order from left to right obvious. Assert
relations (same row, same column, further along the branch) and not coordinates, and add it to `NoTwoBoxesOverlap` and
to `PlumbingDrawingTests`.
