# Plumbing riser layout

How domestic water, sanitary, vent and fire protection piping is drawn: every component on the floor of its building
level, risers as vertical lines, and on each floor straight pipe with its branches turned off square, as in the duct
drawing (`docs/design/duct-layout.md`). Hydronic systems have their own drawing with other rules, see `docs/riser-layout.md`.

Code: `src/SbPlus.Core/Layout/Constructive/` (`PlumbingRiserLayout`, spacing in
`PlumbingRiserOptions`, straight or branch in `RunTree`), the start in `src/SbPlus.Core/Layout/SystemStart.cs`, selection in
`src/SbPlus.Core/Layout/LayoutSelector.cs`. Tests: `tests/SbPlus.Core.Tests/Layout/Constructive/`.

Every coordinate is computed from a rule and none is searched for, so the same graph always gives the same drawing.
Y points up and x grows to the right. The line of the lowest floor is at `y = 0`.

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
| `SystemGraph.Levels` (id, name, elevation in feet) | the floors, one line per level |
| `SysNode.Metadata["LevelElevation"]` (`PipeData.LevelElevation`) | which floor a node is on |
| `SysNode.Metadata["Level"]` (`PipeData.Level`) | the same, when only the name is there |
| `SysEdge` endpoints | what is connected, and the connector directions at a tee: which way is straight on |
| `SystemGraph.RootNodeId` | where the drawing starts |
| flow direction (`EdgeFlow`) | finding that start |
| `SystemGraph.Classifications` | selection; drain, vent or supply for the start |
| size of each component with its label | every spacing |

Not read: `LevelSource`, the elevation of a component within its level (except to choose between open ends), critical path.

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

Plain pipe and two-ended fittings, except those that stay visible (rule 7), are folded into the lines, as in every drawing by floor
(`LayoutSelector.Fold`, `IsByFloor`), whatever "Compact layout" says. Without that, a building sanitary system came out
85 times as wide as high.

It does not depend on "Auto process layout", which is a hydronic setting. It is not offered in the layout direction
list, because it cannot be drawn for an arbitrary system; a settings file that names it gets left to right.

### 2. Floors

Levels are sorted ascending by elevation. Each floor is as high as what stands on it needs:

```
floor height = max(LevelGap /* 100 */, height of everything on the floor + MinClearance /* 24 */)
```

Its line runs below everything on it, not through it, so it cannot be mistaken for a pipe. It has its name at the left
end and is also drawn for a level nothing stands on: a missing floor is a drafting error. It reaches past the drawing on
both sides. Floors keep their height when a component is dragged, and only get longer or shorter.

A node's level is, in order:

1. the `Levels` entry whose elevation is nearest `Metadata[LevelElevation]` (an exact hit when
   the extractor set it, which is the normal case);
2. the entry whose `Name` equals `Metadata[Level]`, when only the name survived;
3. the level of a levelled neighbour — the **lower** one when neighbours disagree, because a
   fitting between two floors belongs to the branch below it. This spreads outwards in waves
   (each round reads only what previous rounds decided), so the answer never depends on node
   order;
4. nothing: the node goes to the stack beside the drawing (rule 6).

### 3. Where the drawing starts

At the outlet of a drain, the source of a supply and the open end of a vent. `SystemStart.Find` looks at open pipe ends,
equipment that is not a fixture, and nodes all known flow runs out of (into, for a drain), in the largest connected part.
Of these it takes, in this order:

1. the one all flow runs out of, or into for a drain; flow says nothing in a vent. In hot water a heater comes before a
   pump, also when its return comes back to it;
2. equipment: any for a supply; for a drain only below, and for a vent only above all other candidates, such as a pit or a
   roof cap. Cold water can feed anything, so while its flow is unknown only a pump, tank, booster set, meter or backflow
   preventer counts;
3. for a vent, what is within 3 ft of the highest;
4. the largest pipe, because a main is larger than a stub left open. Skipped when the size of any of them is missing;
5. the lowest, or the highest for a vent.

Edit and Inspect look a drawn line up in the graph before folding. That graph gets the same start (`LayoutSelector.Prepare`),
because a line ends at the start and must stand for the same pipe in both.

When none is found, the root the extractor gave stays. The pane opens around the start.

### 4. Straight pipe and branches

`RunTree` reads the system outwards from the start, breadth first. Loops are cut where the search meets itself; the
closing line is still drawn. At a tee the straight way on is the connector opposite the one it arrives by. Without
connector directions it is guessed: the largest part of the system that stays on the floor.

- The pipe along a floor runs to the right in one straight line, `RunGap` (30) between components.
- Its branches turn off square, the first up and the second at the same component down. A branch is again a straight
  pipe, with branches of its own to the left and right, and so on.
- Whatever hangs on a component moves it along the pipe until there is `BranchGap` (14) around it.

### 5. Risers

A pipe between two floors is a vertical line at the component it leaves, and goes straight into the component on the
other floor. What it reaches there is drawn as its own straight pipe, with a second branch at the riser to the left. A
riser keeps its column free on every floor it passes, and what stands on a floor it reaches moves aside for it.

A line bends only where a square one is impossible: when the pipe itself turns up or down (it does so past the
component), when more lines go one way than a component has room for, and where a loop closes.

Separate parts of a system stand beside each other. So does what hangs on more than 100 branches in a row
(`RunTree.MaxDepth`); its line is still drawn.

### 6. Nodes without a level

They are stacked vertically to the right of the drawing, centred on it, in element id order. Nothing is ever dropped.

Every ordering ends in element id and then node id, so reversing the node and edge lists changes nothing.

### 7. Fittings that stay visible

This rule is the same for every drawing that folds, in every discipline (`ShownFittings`, applied by `LayoutSelector.Prepare`).
A fitting with two connections stays when the user gave it a symbol, by a component rule or a family link, or when it is on
the list "Fittings that stay visible" in the settings (`DisciplineSettings.ShownFittings`). Every other one is part of its
line, also when nothing is known about it: only components that are not fittings become a labelled box for that reason.

- An entry of the list is a Revit part type, part of a family or type name, or one of `Trap`, `Cleanout` and `Union`. Those
  three are told by name: Revit has no part type for a trap or cleanout, and calls couplings unions.
- By default the list has these three for piping and nothing for duct. A listed fitting without a symbol is a labelled box.
- Tees, crosses and other fittings with three or more lines are junctions and are always drawn. Pipe, duct, flex pipe and
  flex duct are never drawn by themselves.
- A line ends at a visible fitting, for Edit and Inspect too, because the mark is on the graph they look in.
- Drawings that do not fold, such as duct without "Compact layout", show every fitting as before.

## Example

One floor of a sanitary stack: the tee on the stack, three tees along the branch with a fixture each, and the last fixture
at the end of the pipe.

```
             [LAV]   [LAV]   [LAV]
               |       |       |
     tee ─────tee─────tee─────tee───── [WC]
      |
──────┼──────────────────────────────────────  Level 2
      |
```

## Known limitations

1. **No plumbing drafting conventions.** Vents above the fixture, stacks through the roof and the isometric (30 degree)
   riser are not drawn. This is an orthogonal grid of levels and columns.
2. **Up or down is not the side in plan.** The first branch goes up on the drawing, whichever side it is on in the
   building. The duct drawing does follow plan.
3. **No shaft grouping.** Risers in one shaft are drawn where their pipes meet the floor. Nothing keeps a hot and cold pair together.
4. **The level is the extractor's.** Without a level in Revit it is the highest one at or below the component, which
   suits sanitary piping but can be wrong for an overhead main.
5. **An inferred level is the lower one on a tie.** A fitting between two floors could as well belong above.
6. **Dead-end stubs stay as bare nodes**, as in every layout (PROJECT-STATUS item 16).
7. **Separate parts stand side by side**, which can widen a drawing with much debris.

8. **A folded fitting cannot be picked on the drawing.** Clicking its line selects all of the line, and selecting the
   fitting in Revit marks the line. Give its family a symbol, or list it, to see it (rule 7).
9. **A drain assigned to the floor below its fixtures gives a very wide drawing**, because every fixture is then a riser of
   its own.

10. **The start can still be wrong with unknown flow**: at a pit or drain pump with a lower stub or main, at a hot water
    return with a stub, and at a roof cap modelled as a fixture.
11. **Lines can run through boxes** in hot water loops, with drains assigned to the floor below, and where a separate part
    stands beside more than 100 nested branches.

## Adding an example

Add a builder to `PlumbingArchetypes`, with element ids that make the intended order from left to right obvious. Assert
relations (in line, square, further along the pipe) and not coordinates, and add it to `NoTwoBoxesOverlap` and
to `PlumbingDrawingTests`.
