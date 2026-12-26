# Electrical one-line placement

`OneLineLayout` (`src/SbPlus.Core/Layout/Constructive/`) computes where the nodes of an electrical
one-line go, from drafting rules instead of an optimiser. It is an `INodePlacer`: it returns node
centres and no lines. **Nothing uses it yet.** The pane still draws electrical graphs with the
Sugiyama layout.

This note is the rule set. Keep it in step with the code.

## Input

The graph of `ElectricalGraphAssembler`, reduced or not by `OneLineView`, and the size of every node.
Edges run from the feeding board to what it feeds.

| Read from | What | Written by |
|---|---|---|
| Edge metadata `CircuitNumber` | Free text, such as `"2,4,6"` | `ElectricalExtractor.BuildCircuitEdgeMetadata`, power circuits only; the assembler copies it to the edge |
| Edge metadata `CircuitId` (`OneLineView.CircuitIdKey`) | Keeps loads of one circuit together when numbers are missing or repeated | The same |
| Node metadata `CircuitKind` (`OneLineView.CircuitKindKey`) | Tells a spare or space from a summary; both are `NodeKind.CircuitSummary` | `ElectricalGraphAssembler`, on the node and its edge |
| Edge `InlineComponents` | Tells a count note (its members are spares and spaces) from grouped loads | `OneLineView` |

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
- All rows are the same distance apart: `RowSpacing`, or the tallest box plus `MinClearance` if that
  is more.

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
- Nodes on no circuit at all are stacked in a column to the right.

## Limits

- Every load of a circuit has its own column, so a full panel in `LoadDepth.EveryCircuit` is very wide.
- The second feed of a node may cross other lines. Placement does not try to avoid that.
- A graph merged from several systems keeps one edge per pair of nodes (`GraphMerger`), so a load on
  two circuits is ordered by whichever circuit was kept.
- A panel prefix that ends in a digit, with no separator, is read as part of the number: `"LP110"` is 110.
- The walk recurses once per level of boards.
- It has only run on graphs built in tests, never on a Revit model.
