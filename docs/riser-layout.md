# Riser layout

How hydronic systems are drawn. Approved by the user from drawn examples. Plumbing, vent and fire protection systems
have a drawing of their own: `docs/design/plumbing-riser-layout.md`.
Code: `src/SbPlus.Core/Riser/`. Tests: `tests/SbPlus.Core.Tests/Riser/`.

## Rules

**Where things go**
- The plant is at the bottom left: sources stacked, pumps stacked to their right. It stays there even when it is
  really on the roof; its label then names its level.
- Supply and return risers stand side by side, supply on the left. Loads go right from the risers, on their own level.
- Several loads of one loop on a level get a row each. All rows are the same height.
- A loop fed by another loop starts at the equipment that links them, on that equipment's real level, and grows to
  the right on the same floor lines. Loops that need the same floors stand side by side.

- A pump that serves only some of the sources, such as the circulator of one boiler, stands on the line of that
  source, whatever its height in the model. Pumps that serve all sources get a column of their own.
- Supply leaves the plant on the right and return comes round to the left of it. Return shown without its supply
  comes in on the right.

**Headers are drawn as installed**
- Branches leave a header in the order they are connected, and pipe enters and leaves it at the end it does in the
  model. So direct return and reverse return look different, and reverse return on a riser shows as a third pipe.
- Where the model does not say which way a tee runs, a header is drawn as an even split only when its branch lengths
  match within 10 % (`RiserEqualLengthPercent`).

**Tees keep their shape, elbows do not matter**
- At every tee the straight run is drawn straight and the branch leaves square to it, as in the model. So a header
  runs in line up to its end cap, and a bullhead tee is entered from the side. Position and distance are not kept.
- The run is the pair of opposite connectors (`JunctionRun`), or for a tap everything but the tap's own connector.
  Connector numbers, Revit's primary and secondary flags, and flow do not tell.
- Units on one floor are stacked in the order the riser reaches them from below.

**Which turns are kept**
- Kept: risers between floors, and vertical pipe at equipment longer than 3 ft (`RiserMinDrop`).
- Straightened: sideways offsets, and jogs partway along mains and branches. Drops inside the plant are left out.

**Lines and text**
- Supply and return use their own Revit system colours, both solid. Dashed only ever means "no modelled pipe".
- Where lines cross without joining, the vertical one is broken. A dot is a real joint.
- Mains are heavy up to the last branch; a line to a single unit is light.
- Labels: tag, then flow. Pipe size is printed once on the supply unless the return differs.

## How it works

1. The graph is always compacted first (`GraphCompactor`), whatever the "Compact layout" setting says.
2. `RiserSkeleton` drops dead ends, joins edges into conductors, splits them into supply and return nets, and finds
   the circuits and the equipment that links them.
3. `RiserLayout` gives every load a row, places each circuit from left to right and routes its headers and risers.
   `TeeShape` then leads a line round to the free side of any tee whose run is not straight yet.
4. `RiserEngine` writes the result as MSAGL geometry and adds floor lines, crossings and sizes to `RiserDiagram`,
   which travels as the drawing graph's `UserData`. `RiserOverlay` (pane) and `RiserSvg` (export) draw those.

`LayoutSelector` picks it when the graph is hydronic, has a load and a source or pump, and "Auto process layout",
"Riser layout" and "Draw components as symbols" are all on. Otherwise the process loop layout is used as before.

## What it needs from the model

Recorded by the piping extractor under the keys in `PipeData`: supply or return per edge; length, rise, height and
size per pipe; level, connection height and flow per piece of equipment. Every one may be missing. Without
levels all loads share one unnamed floor; without lengths no header counts as equal and no drop is drawn.

## Limits

- Two or more pumps in parallel for one source of several get columns like shared pumps, and their lines then
  overlap with those of the next source.
- Valves and other in-line components go on a clear stretch of their line, between its tees. Where none is long
  enough the whole drawing is pulled apart there (`RiserLayout.Widen`), so rows can end up uneven.
- A dead end, with any valves on it, goes to the first spot where neither it nor its line meets anything else. Where
  tees, valves and equipment crowd together there may be none, and symbols or lines then overlap: 1 of 300 test
  drawings with up to three valves on every other line, 5 of 300 when tees are also connected at random.
- A valve turns its actuator to the free side of its line when a line or symbol is close on the other. Valves that show
  a direction, such as strainers, do not turn, so they can lie on a neighbouring line.
- A tee keeps its default shape when the model gives no connector directions, or when there is no room beside it. The
  second is rare: 2 % of tees in random systems where a third of the tees are connected at random, 1 in 3,300 otherwise.
- When the model gives no flow, a pump can point the wrong way at a coil on both the primary and the secondary loop, on
  a loop fed from two plants, with an extra boiler on a secondary loop, or at a coil on the secondary loop only.
- A dragged component goes back to its place, because position has a meaning here.
- Systems that are neither classified as hydronic supply or return, nor named "supply" or "return", count as supply.
- Pipework in linked models is not read.
