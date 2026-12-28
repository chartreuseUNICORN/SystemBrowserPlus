# Electrical one-line placement

`OneLineLayout` (`src/SbPlus.Core/Layout/Constructive/`) computes where the nodes of an electrical
one-line go, from drafting rules instead of an optimiser. It is an `INodePlacer`: it returns node
centres and no lines. The pane draws electrical graphs with it unless the user switches it off.

This note is the rule set. Keep it in step with the code.

## How it is drawn

1. `LayoutSelector.Resolve` returns `LayoutDirection.ElectricalOneLine` when the discipline is
   electrical, `OneLineSettings.ArrangeByCircuit` and `DisciplineSettings.UseComponentSymbols` are on,
   and the graph has at least one edge or panel. Otherwise the chosen layout direction is used. The value is
   never offered in the pane's list. A settings file that names it for another graph gets
   `SugiyamaLeftToRight`.
2. `MsaglGraphAdapter` puts a `ConstructivePlan` with this placer on the drawing graph. There are no
   floor lines.
3. `SchematicLayoutEngine` measures the components, asks the placer for positions and routes the lines.
   `ConstructivePlan.LinesFollowRows` makes every line leave the bottom of a board and enter the top of
   what it feeds, however far to the side that is. A dragged component stays where it is dropped, and
   only the lines are routed again.

The settings are in the flyout for electrical graphs:

| Setting (`OneLineSettings`) | Flyout | Default |
|---|---|---|
| `ArrangeByCircuit` | Arrange by circuit number | on |
| `SlotOrder` | Circuit order | `Numeric` |
| `Detail` | Detail | `Protection` |
| `Outline` | Board outline | `Solid` |
| `Breaker` | Breaker symbol | `CircuitBreaker` (arc); `CircuitBreakerSquare` or a symbol file |
| `BreakerLabel` | Breaker label | `{Rating}` |

Compact layout changes nothing here. `GraphCompactor` folds only pipe and duct segments and inline
fittings, and electrical graphs have none, so feeds and circuit numbers reach the placer unchanged.

## Input

The graph of `ElectricalGraphAssembler`, reduced or not by `OneLineView`, and the size of every node.
Edges run from the feeding board to what it feeds.

| Read from | What | Written by |
|---|---|---|
| Edge metadata `CircuitNumber` | Free text, such as `"2,4,6"` | `ElectricalExtractor.BuildCircuitEdgeMetadata`, power circuits only; the assembler copies it to the edge |
| Edge metadata `CircuitId` (`OneLineView.CircuitIdKey`) | Keeps loads of one circuit together when numbers are missing or repeated | The same |
| Node metadata `CircuitKind` (`OneLineView.CircuitKindKey`) | Tells a spare or space from a summary; both are `NodeKind.CircuitSummary` | `ElectricalGraphAssembler`, on the node and its edge |
| Edge `InlineComponents` | Tells a count note (its members are spares and spaces) from grouped loads | `OneLineView` |

| Edge metadata `BreakerCount` (`OneLineView.BreakerCountKey`) | How many breakers a summary stands for | `OneLineView` |
| Edge metadata `Rating`, `ConnectionType`; node metadata `MainsType`, `MainBreakerRating`, `Family`, `PartType` | What sits on each way, the main, and what the equipment is | `ElectricalExtractor` |

## Boards

With `Detail = Protection`, `Switchboard` (`src/SbPlus.Core/Symbols/`) draws each board as its main, its bus
and one way per circuit. `Connections` keeps plain boxes.

- **One way per circuit**, however many loads it has. A summary is one way with its count in brackets.
- **On a way**: a breaker with its label, lugs for `FeedThruLugs`, or a gap for a space. A line that is not a
  power circuit goes straight through.
- **Main**: lugs when `MainsType` says MLO or lugs, else a breaker when there is a rating or the type says MCB or
  breaker, else only a line.
- A board that feeds nothing on the drawing shows its main above its name. Without a main it stays a plain box.
- A way is directly above what it feeds, so the bus is as long as the drawing needs. `OneLineLayout` returns the
  positions in `Placement.Ways` and the board is drawn again with them.
- Every line is tied to its own way by connection point name (`LineEnd.Port`), never by direction.
- Spares and spaces hang `SpareGap` below the board, without the rating in their name and without a flow arrow.
  With `StopAtPanels`, a fed board whose circuits are all left out does not show its spares either.
- A second feed arrives beside the first and joins it above the main. Revit does not say which source is the
  normal one, so on a transfer switch it is the feed that comes from straightest above.
- Every device is a catalog symbol: a file named `CircuitBreaker.json` or `Lugs.json` replaces it in every board, and
  `Switchboard.json` replaces whole boards.
- What equipment is (`SymbolResolver.ElectricalEquipment`) comes from the Revit part type, then the family name:
  transformer, transfer switch, disconnect, generator, breaker, otherwise a board.

## Rules

Y is up. Sources are at `y = 0` and rows go down.

### Rows and parents

- A **source** is a board that nothing feeds. A node that is not a panel but feeds something, such
  as a circuit without a panel, counts as a board.
- A node with **several feeds** is placed once, below the feeder that is lowest in the drawing, so it
  is below everything that feeds it. Between feeders in the same row, the lowest `ElementId` wins.
  The other feeds are only lines.
- A feed that **closes a cycle** is ignored for placement. The walk starts at the real sources. When
  boards only feed each other, it starts at `RootNodeId`, then at the lowest `ElementId`.
- Rows are `RowSpacing` apart, or the tallest box plus `MinClearance` if that is more. Where the lines
  of several second feeds pass over the same spot between two rows, those two rows move further apart:
  the room below the boards and their spares is then `MinClearance` plus `TrackSpacing` for each of
  these lines, up to `MaxTracks`. `LineSeparator` then gives each line a height of its own. Drawings
  with more lines than `ObstacleRoutingLimit` get no extra room, because their lines are not separated.

### Order below a board

1. Numbered circuits, with spares and spaces at their own number. The number is the last run of
   digits of the first pole: 2 for `"2,4,6"`, 10 for `"LP1-10,12"`.
2. Circuits without a readable number, including all data and fire alarm circuits.
3. Grouped loads, by category.
4. The count note for spares and spaces.

`SlotOrder.Numeric` (the default) gives 1, 2, 3, 4. `SlotOrder.OddEven` gives 1, 3, 2, 4, like the
columns of a panel schedule. Ties end at `ElementId`, then the node id. A load on two circuits of one
board takes the first of them.

### Columns

- A board is midway between the first and the last node below it.
- A board and everything below it own a band that no neighbour enters. A band is as wide as its
  widest part, counting a board that is wider than its circuits.
- Neighbours are `SlotSpacing` apart, plus `SubtreeGap` if either fans out. Separate sources stand
  side by side, `RootGap` apart, by `ElementId`.
- Below a board drawn with its breakers a column is one way, `WaySpacing` from the next. The loads of one
  circuit share it, and it is empty when what it feeds is placed below another board. The board is midway
  between its first and last way.
- Nodes on no circuit at all are stacked in a column to the right.

## Limits

- Every load of a circuit has its own column, so a full panel in `LoadDepth.EveryCircuit` is very wide.
- With `Connections`, the lines of a full panel share the narrow space below the board, so many of them lie on
  top of each other and read as one bus.
- The second feed of a node may cross other lines. Placement does not try to avoid that. With many
  of them, short stretches of two lines can still lie on each other, mostly when breakers are not drawn.
- A graph merged from several systems keeps one edge per pair of nodes (`GraphMerger`), so a load on
  two circuits is ordered by whichever circuit was kept, and the other breaker is missing.
- A panel prefix that ends in a digit, with no separator, is read as part of the number: `"LP110"` is 110.
- The walk recurses once per level of boards.
- It has only run on graphs built in tests, never on a Revit model. Live checklist:
  `docs/PROJECT-STATUS.md` item 26.
