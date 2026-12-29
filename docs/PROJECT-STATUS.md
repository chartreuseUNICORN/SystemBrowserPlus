# SystemBrowserPlus — Project Status

Updated 2026-09-07 (Compact layout, `feat/compact-layout`, uncommitted). Living document: keep the
"Open items" list current; move finished items to "Recently completed" with the commit hash.

## Objectives

**North star.** Procedurally generated process & instrumentation diagrams (P&IDs) from the Revit model
configuration. The MSAGL graph pane is the stepping stone: it must show a hydronic plant as an engineer draws
it — heat-transfer equipment top-left, pumps grouped to the right of it, a main loop with branches to the
served equipment — for Hydronic Hot Water, Hydronic Chilled Water and Other (refrigerant) systems.

**Current objective (this increment, done).** Show several Revit `MEPSystem`s in one graph (a hydronic loop is
a supply system + a return system sharing equipment), preserve loops during extraction, classify equipment
roles, and lay hydronic graphs out as process loops.

**Current objective (done 2026-09-07).** Primary/secondary pumping — loop-aware pump columns — landed via
process-position clustering; see Recently completed.

**Current objective (in progress).** Compact layout — fold degree-2 Segment/InlineComponent chains into a
single "conductor" edge per run, so a hydronic loop reads as equipment + pumps joined by pipe runs instead of
every fitting and stub; complete on `feat/compact-layout`, pane render and junction sizing live-confirmed
2026-09-07, remaining live checklist bullets outstanding (item 15).

**Next objective.** Open — candidates: item 2 (layout-direction label swap), item 11 ladder-layout design note,
or the product decisions (items 13-14, 16-17).

## Current state

- `main` now contains the Phase 8 increment (`c23f38f`, `355ccd5`, `74687d9`) and the loop-aware pump columns
  increment (`5791e29`, `8fe4481`, plus the close-out docs commit) via fast-forward merges on 2026-09-07;
  feature branches `feat/multi-system-process-layout`, `feat/loop-aware-pump-columns` and
  `fix/label-format-resolution` are fully contained in `main` and can be deleted.
- Live recon 2026-09-07 via read-only `rvtharness query`: merged CHWS 1 + CHWR 4 = V 92, E 94, 1 component, cyclomatic 3;
  pumps 1347022/1347128 both at BFS distance 17 from chillers 1343969/1344014, AHU 1061443 at 18. Code landed
  uncommitted 2026-09-07: `LoopAnalysis.cs` (new), `ProcessLoopLayout.cs` (stage-aware constraints),
  `LoopAnalysisTests.cs` (12), `ProcessLoopLayoutTests.cs` (+2); build 0 warnings; 176 tests pass; verifier
  CONFIRMED and live pane check passed 2026-09-07; committing.
- `dotnet build SystemBrowserPlus.sln` clean (0 warnings); `dotnet test tests\SbPlus.Core.Tests` → 176 passed.
  Build with `-p:SkipAddinDeploy=true` while Revit is open — the post-build deploy copy otherwise fails with
  MSB3021 on the loaded add-in DLL.
- Live-verified in Revit 2025 on `C:\Users\mattycakes\Documents\RevitLocal\_MEP_TechDemo_R25_Matt.CloughR7H2R.rvt`:
  extractor via `rvtharness reload-run extract-system` (CHWS 1: 66 nodes / 66 edges / 1 closing edge, chillers
  HeatTransfer, inline pumps Pump, AHU Load); pane after redeploy: CHWS 1 + CHWR 4 render as one loop, chillers
  top-left, pumps top-right (user-confirmed 2026-09-03).
- Add-in deployed to `%APPDATA%\Autodesk\Revit\Addins\2025\SbPlus.Revit\` (build of 2026-09-07 17:05, from the
  loop-aware pump columns tip).
- Reference material produced this increment: `docs\recon\hydronic-sample-model-2026-09-03.md` (model facts),
  `tools\rvtharness-snippets\*.cs` (read-only probes), `.claude\skills\revit-mep-domain.md` and
  `.claude\skills\msagl-usage.md` (verified API/geometry facts), plan
  `C:\Users\mattycakes\.claude\plans\we-have-two-major-magical-cloud.md`.
- Compact layout is uncommitted on branch `feat/compact-layout`: `GraphCompactor.cs` (new), settings/flyout
  plumbing for `CompactLayout`, `MsaglGraphAdapter.IsCriticalPathEdge` inline-component check,
  `SystemBrowserViewModel` `_sourceGraph`/`RefreshDisplayGraph` split (also fixes a latent
  never-rebuilt-`ElementIdMap` bug), `SystemBrowserPane.xaml.cs` highlighting switched to
  `GraphViewer.Invalidate(IViewerObject)`, `=== COMPACT SUMMARY ===` diagnostics section.
  `dotnet test tests\SbPlus.Core.Tests\` → 209 passed (was 176); build 0 warnings. A fresh-context verifier
  first REFUTED it (a pass-through edge after a parallel chain wasn't merged — order-dependent output); fixed
  and re-probed. Follow-up "symbol-only junctions" fix also landed: `NodeSymbolCatalog`/`EffectiveConfigResolver`
  suppress category label overrides on symbol-only kinds (`NodeKind.Junction`), and `MsaglGraphAdapter` sets
  `MinNodeWidth`/`MinNodeHeight` so label-less junctions no longer render oversized; two tests added. Pane
  render and junction sizing live-confirmed by the user 2026-09-07 (rebuilt, redeployed, opened Revit 2025 on
  the MEP TechDemo model, duct system "looks pretty good", junctions "look good now" after the fix). Still
  outstanding: selection-sync (compact edge click/select), critical path on compact edges, and the
  `rvtharness reload-run extract-system` `=== COMPACT SUMMARY ===` read (gate never opened) — see Open item 15.
- Note: `src\SbPlus.Export` is a placeholder project with no source files; graph export (PNG/SVG/To Sheet)
  currently lives in the ViewModel and pane, not a dedicated Export layer.

## Open items

Ordered roughly by value. Each is one discrete change with the files it touches and what proves it.

### 1. Finish the live UI checklist (human, ~15 min)
Confirmed so far: merged supply+return loop, orientation. Still to confirm in the pane:
- Rapid check/uncheck while "Extracting…" is showing settles correctly (re-entrancy guard,
  `src\SbPlus.Revit\UI\SystemBrowserViewModel.cs` — `_revitRequestInFlight`, `DrainLatchedRequestsAsync`); the
  debug log `%APPDATA%\SystemBrowserPlus\logs\Debug_*.log` should show `latched a re-extract` →
  `DrainLatchedRequests: re-running extraction`.
- Type-filter switch keeps the checked set and the header shows `(+N not listed)`
  (`src\SbPlus.Core\Selection\SystemSelectionSet.cs` `Summary`).
- Checking an electrical panel clears the hydronic set (single-discipline rule) and draws the panel graph.
- Settings flyout lists `ProcessLoop` and the "Auto process layout for hydronic systems" checkbox; both persist
  after **Apply** (`%APPDATA%\SystemBrowserPlus\settings.json`).
- Dropdown feel: 250 ms re-open suppression window, Escape, empty state, Light/Dark
  (`src\SbPlus.Revit\UI\Controls\MultiSelectDropDown.xaml.cs`).
Done when: each bullet observed; failures become new items here.

### 2. Resolve the layout-direction label swap (CLAUDE.md open question 4)
Evidence: MSAGL's untransformed Sugiyama stacks layers along geometry **Y** (first layer at max Y), so the
enum member `LayoutDirection.SugiyamaLeftToRight` (no transformation) probably renders **top-to-bottom** on
screen and `SugiyamaTopToBottom` (`Rotation(-π/2)`) renders sideways with sources on the right
(`tests\SbPlus.Core.Tests\Layout\MsaglLayerConstraintSpikeTests.cs`).
Task: (a) visually confirm with a duct or electrical system in the pane; (b) if swapped, fix
`src\SbPlus.Core\Layout\MsaglGraphAdapter.cs` (lines ~65-72: apply `Rotation(+π/2)` for the LR member, none
for TB, matching `ProcessLoopLayout.LayerAxisTransformation`) rather than renaming the enum — renaming breaks
saved `settings.json` because `SettingsSerializer` writes enum names (`src\SbPlus.Core\Settings\SettingsSerializer.cs`);
(c) update the existing adapter tests (`tests\SbPlus.Core.Tests\Layout\MsaglGraphAdapterTests.cs`,
`TopToBottomLayout_AppliesRotation`) to assert the actual transformation; (d) correct the note in
`.claude\skills\msagl-usage.md` and remove open question 4 from `.claude\CLAUDE.md`.
Done when: both enum members render as named, tests assert it, docs no longer flag it.

### 3. Deterministic "Closing" edge labelling
Which edge of a cycle carries `Metadata["Closing"]=true` depends on BFS order and on Revit's `ElementSet`
enumeration order (observed `1351649↔1351656` vs `1351649↔1351653` on consecutive runs of CHWS 1).
Task: in `src\SbPlus.Revit\Extraction\TraversalState.cs` collect closing edges, then after traversal relabel
so the closing edge of each cycle is the one whose endpoint pair is lexicographically smallest. Update
`docs\recon\hydronic-sample-model-2026-09-03.md` expectations to cyclomatic numbers only. The loop-aware pump
columns work no longer depends on the Closing flag, so this item is independent of it. Done when: two
consecutive `reload-run extract-system` runs produce identical `Extract_summary_*.txt` closing-edge lines.

### 4. Verify `ALC leaks` on a clean session
`rvtharness reload-run` reported `ALC leaks: 4` once (healthy steady state is 1). Suspects: the pane's
`DispatcherTimer`s (`StartSelectionPolling` 500 ms, `StartParameterPolling` 2 s in
`src\SbPlus.Revit\UI\SystemBrowserViewModel.cs`) holding references while the hot-loaded command runs.
Task: with the pane closed, run `reload-run extract-system` three times and read the `ALC leaks` line; repeat
with the pane open. If it climbs, audit hot-loaded code for statics/event subscriptions
(`src\SbPlus.Revit\App\ExtractSystemCommand.cs`, `Extraction\*`). Reference: harness skill section
"Payload semantics (net48 vs net8)" in `..\RvtDevHarness\.claude\skills\rvtharness\SKILL.md`.
Measured 2026-09-07 (pane OPEN showing CHWS 1 + CHWR 4, gate open, Revit freshly started, selection = a
CHWR 4 element so the command extracted CHWR 4 only): three consecutive `rvtharness run extract-system` →
`ALC leaks: 2`, `3`, `3`. One step up then flat — not a runaway climb, but not the healthy steady 1 either;
the pane-closed comparison run is still outstanding.
Done when: three consecutive runs show a non-growing count.

### 5. Surface `GraphMerger` role-conflict warnings
`GraphMerger.Merge(graphs, out warnings)` exists but `RevitSystemService.ExtractSystems` calls the single-arg
overload (`src\SbPlus.Revit\Sync\RevitSystemService.cs`). Task: call the `out` overload and write each warning
via `DebugLog.Write("Service", …)`; optionally append a count to the status message. Done when: a synthetic
conflict (two graphs disagreeing on a node's role) appears in `Debug_*.log`.

### 6. Make the diagnostic sweep threshold configurable
`ExtractSystemCommand.MinPipingNetworkSize = 20` (`src\SbPlus.Revit\App\ExtractSystemCommand.cs`) is tuned to
the sample model — four systems sit at exactly 19. Task: read an optional `SBPLUS_SWEEP_MIN` environment
variable (fallback 20) or sweep every system that has ≥1 `OST_MechanicalEquipment` element. Done when: the
sweep on the TechDemo model still yields the four large systems and the constant is no longer hard-coded.

### 7. Remove dead service paths
`RevitSystemService.ExtractSystemType`, `ExtractSingleSystem`, `ExtractAllElectricalPanels` have no callers
after the picker rewrite. Task: delete them (and `EnumerateElectricalPanels` if `EnumeratePanelCatalogue` can
inline it), rebuild, grep for references in `tests\` and `src\`. Done when: build clean and `grep` finds no
callers.

### 8. Flow arrows: live check
Implemented for piping and duct. Edges still point away from the root for layout; the real direction is stored
in `SysEdge.Metadata["FlowReversed"]` (`EdgeFlow`: true = target to source, false = known forward, absent =
unknown). `FlowReader` reads it from the connector directions on both sides of each connection,
`FlowInference` fills gaps by continuity through pipes, fittings, tees and valves, and `GraphCompactor` carries
it onto compact edges. `FlowArrows` draws one arrow per run in the middle of its line, off corners, in every
discipline and layout, and none where the direction is unknown; circuits point to what they feed. The pane draws
them with `FlowArrowOverlay`, the SVG export with `FlowArrows.Svg`; MSAGL's own arrowheads are off. Every line has
the one weight `MsaglGraphAdapter.LineWidth`; the critical path is set apart by colour only.
Task: on CHWS 1 + CHWR 4 confirm that return arrows point toward the chillers and supply arrows away from them,
through the pumps to the AHU, with Compact layout on and off; then one supply and one return duct system. Read
the `Flow (full)` / `Flow (compact)` lines in `Extract_summary_*.txt` for the unknown count. Also check a tapped
pipe or duct that is reached through a tap: its junction links were corrected as part of this work
(`TraversalState.RegisterPort`). Done when: each bullet observed.

### 9. Duct loops and roles — live check
`DuctExtractor` shares `TraversalState` (closing edges) and ignores roles by design. Task: run
`rvtharness reload-run extract-duct` (command in `hotreload.json`) on a looped duct system, confirm edge/loop
counts and that duct equipment renders with default (not hydronic-role) styling. Done when: the summary file
shows ≥1 closing edge on a looped duct system and no `role=` on duct nodes.

### 10. Hydronic snapshot fixtures
Add expected-graph JSON for CHWS 1, CHWR 4 and their merge to `tests\fixtures\` using
`SystemGraphSerializer` (`src\SbPlus.Core\Serialization\SystemGraphSerializer.cs`), generated from the
`Extract_*.txt` GRAPH JSON sections; add a round-trip + `GraphMerger` test over them in
`tests\SbPlus.Core.Tests\`. Follow `.claude\skills\test-fixtures.md`. Done when: fixtures exist and tests use them.

### 11. P&ID-fidelity layout
**Built as the riser layout** (rules and design: `docs\riser-layout.md`; live check: item 23). It replaces the ladder
rules below: the user chose risers by floor over left-to-right rails. Kept for the viewer findings.

When Sugiyama+constraints is judged insufficient: Core computes node coordinates itself (bus + branches),
sizes nodes from label metrics, sets `GeometryNode.BoundaryCurve`/`Center`, routes edges with
`LayoutHelpers.RouteAndLabelEdges`, and the pane sets `GraphViewer.NeedToCalculateLayout = false` before
assigning `Graph` (`src\SbPlus.Revit\UI\SystemBrowserPane.xaml.cs` `OnMsaglGraphUpdated`). Verified viewer
behaviour: with `NeedToCalculateLayout=false` the viewer skips `CreateGeometryGraph`,
`PopulateGeometryOfGeometryGraph` and `CalculateLayout`. Sources:
https://raw.githubusercontent.com/microsoft/automatic-graph-layout/master/GraphLayout/tools/WpfGraphControl/GraphViewer.cs ,
https://raw.githubusercontent.com/microsoft/automatic-graph-layout/master/GraphLayout/Drawing/GeometryGraphCreator.cs ,
https://raw.githubusercontent.com/microsoft/automatic-graph-layout/master/GraphLayout/MSAGL/Miscellaneous/LayoutHelpers.cs .
Done when: a design note exists in `docs\` with the coordinate rules and the human has approved it.

**Ladder rules (captured 2026-09-07):** a hydronic plant schematic is a ladder: supply and return rails
running left→right from the plant, rungs = anything connecting the two rails (loads, decoupler/bypass,
chillers/HXs), in-line elements (pumps, valves) placed by distance along the supply rail, parallel elements
stacked on the within-layer axis; pump stages fall out as in-line elements between consecutive rungs; sub-loops
with their own pumps are rungs that are themselves ladders; loops cascaded through heat exchangers are ladders
stacked vertically sharing the HX. Prerequisite: per-edge system/classification tagging surviving
`GraphMerger`. Acceptance set = the archetype fixtures from the loop-aware pump columns work plus
dedicated-pump-per-chiller, distributed/tertiary pumping, and HX-cascaded loops.

### 12. Harness dependencies (repo `..\RvtDevHarness`, branch `feat/query-eval-http-gates`)
- Uncommitted: `.claude\skills\rvtharness\SKILL.md` (stale-shim troubleshooting, PowerShell snippet tips, CLI
  argument-order row) — commit it; the user-level copy `%USERPROFILE%\.claude\skills\rvtharness\SKILL.md` is
  synced (backup beside it).
- Backlog: `rvtharness status` should hash the repo's built shim against the deployed copy and print
  "install pending — restart is not enough" (status command under `src\RvtDevHarness.Cli\Commands\`).
- Unverified live: `eval` returns exit 8 while the gate is closed; whether `SaveSyncGuard` also blocks a human
  Ctrl+S; `scripts\run-revit-tests.ps1` expecting 6 tests. Design register: `C:\Users\mattycakes\.claude\docs\revit-hot-reload-design.md` §18.
- Shim is installed for Revit 2025 with HTTP on port 51100; gate is CLOSED at every Revit start (ribbon
  "Open Gate" needed before `reload-run`).

### 13. Product decision — linked-model elements (open since plan §1.3)
No extractor walks `RevitLinkInstance` connectors; `src\SbPlus.Revit\Extraction\PipingExtractor.cs`,
`DuctExtractor.cs`, `ElectricalExtractor.cs` traverse only the host document's `ConnectorManager`s, and
`RevitSystemService.EnumerateSystems` collects `PipingSystem`/`MechanicalSystem`/`ElectricalSystem` from the
host `Document` only. Decide in/out of scope before any implementation; if in, the first change is a
`FilteredElementCollector(linkDoc)` pass per `RevitLinkInstance` plus ElementId disambiguation in
`src\SbPlus.Revit\Sync\ElementIdMap.cs` (link ids collide with host ids). Done when: the decision is recorded
here and in `.claude\CLAUDE.md`.

### 14. Product decision — export destination (plan §3 Phase 6 stretch)
Shipped: PNG/SVG files and image-on-sheet (`ImageType.Create` / `ImageInstance.Create`, Sync layer). Not
shipped: a native drafting view with detail lines/annotation generated from the layout. Decide whether the
image export is sufficient for the P&ID goal or the drafting-view generator is required; if required, the
layout coordinates from item 11 are the input. Done when: decided and recorded.

### 15. Compact layout live checklist (human, ~15 min)
On CHWS 1 + CHWR 4 in the pane: toggle "Compact layout" in the settings flyout → **Apply** → the status line
shows "(compact; N elements)"; chillers, pumps, AHU and tee/branch nodes remain visible; `ProcessLoop`
orientation is unchanged; clicking a compact edge selects every folded element in Revit; selecting a pipe in
Revit highlights the compact edge it folded into; critical path still colours the runs it passes through.
Repeat on a duct system with plain Sugiyama LR/TB to confirm compaction composes with that layout too. Also
run `rvtharness reload-run extract-system` (gate open) and read the new `=== COMPACT SUMMARY ===` section of
`Extract_summary_*.txt` (before/after counts, folded elements, run-length histogram). Done when: each bullet
observed; failures become new items here.

**Done (2026-09-07):** pane render on a duct system confirmed "looks pretty good"; after the symbol-only
junction fix, junction rendering confirmed "looks good now". **Still outstanding:** selection-sync bullets
(click a compact edge selects the run; selecting a pipe in Revit highlights the edge), critical path on
compact edges, and the `rvtharness reload-run extract-system` COMPACT SUMMARY read (gate never opened).

### 16. Product decision — dead-end pipe stubs in compact mode
A dead-end run (no anchor at the far end) stays as a bare `Segment` node today because `GraphCompactor` only
collapses chains between two anchors. Decide: hide stub nodes, keep them as-is, or fold them into their anchor
as a zero-length inline component. Done when: the decision is recorded here and in `.claude\CLAUDE.md`.

### 17. Category overrides go inert in compact mode
The "Pipes"/"Pipe Fittings" category symbol/label overrides in the settings flyout have no effect once
compaction is on, because no `Segment`/`InlineComponent` nodes of those categories remain — they're folded
into edges. Task: either surface a UI hint that per-category node overrides don't apply while compact, or
extend the override resolver to apply matching overrides to compact edge styling instead. Done when: decided
and, if implemented, covered by a test.

### 18. Edge endpoints and system tags: live check
Piping and duct edges record the connector at each end (`SysEdge.SourceEnd`/`TargetEnd`: connector id, flow
direction, world and family-local origin and normal) and their system (`SystemId`, `SystemClassification`).
`SysEdge.Reversed()` swaps ids and ends and inverts `FlowReversed` together; use it for every flip. An end stays
null when it is not known, including a closing edge that lands on a tapped run anywhere but the junction's own
tap. `ElectricalExtractor` records no ends yet; `RevitSystemService.ExtractSystems` fills missing system tags only.
**Not yet run in Revit.** Task: run `tools\rvtharness-snippets\connector-endpoint-probe.cs`, then
`reload-run extract-system` and `extract-duct`, and read `=== ENDPOINTS ===`. Questions to answer:
`docs\recon\connector-endpoints-2026-09-08.md`. Done when: the note's "Observed" column is filled in and edge
counts are unchanged.

### 20. Component symbols live checklist (human, ~10 min)
Built and unit-tested without Revit; the pane itself has not been seen running. On CHWS 1 + CHWR 4, then a duct
system: valves, fittings, pumps and equipment draw as symbols; lines end on their connection points; dragging a
component re-snaps its lines when the mouse is released; selecting an element in Revit tints its symbol; hover,
click and critical path still work on symbols; PNG, SVG and To Sheet include them; settings flyout "Component
Symbols" (on/off, snap mode, run-in, rules) applies and persists. Watch the pause on graphs near 400 lines:
routing took about 2.5 s for 385 lines on a Linux test machine. Code: `src\SbPlus.Core\Symbols\`,
`src\SbPlus.Revit\UI\Controls\SymbolVisual.cs`. On SA 1: end caps are brackets, takeoffs are boots with
the wide end on the main and the slope on the air side, transitions narrow towards the smaller duct, terminal units show
"TU", supply diffusers are crossed squares (also with a shape set for Air Terminals). 3-19 is the same air handler symbol on SA 1, CHWS 2 and its power circuit. Every tee on CHWS 1 lines up with its lines, both at the pumps too. Then the user's own symbols (`docs\symbol-files.md`): "Open" creates the
folder with `ExampleValve.json`; a rule using it draws it after Apply; an edited file shows after the next Apply; a
broken file is named in red in the flyout; a symbol with `"typeImage": true` shows the family's type image (check
the picture's quality and background); a `{Mark}` text slot follows a change of Mark in Revit. Done when: each bullet observed; failures become new items here.

### 23. Riser layout live checklist (human, ~15 min)
Built, compiled and unit-tested without Revit; not yet seen in the pane. On CHWS 1 + CHWR 4: plant bottom left, floors
named and in order, supply riser left of return, headers in the order they are piped, each tee's straight run
drawn straight with its end cap in line and the branch square to it, equipment labels with flow in
project units, sizes on supply lines, breaks where lines cross. Then: selecting a pipe in Revit highlights its line and
the crossing pieces on it; dragging a component puts it back; critical path still colours runs; PNG, SVG and To Sheet
include floor lines and sizes; settings "Riser layout", drop height and equal length apply and persist, and switching
it off gives the process loop layout as before. Check two readings of the model in particular: `RBS_CALCULATED_SIZE`
text, and the level of equipment hung from the floor above. On the boiler loop (HWR 2, then with HWS 2): each
circulator stands on its own boiler's line and points at the boiler. Rules: `docs\riser-layout.md`. Done when: each bullet
observed; failures become new items here.

### Electrical one-line: live check of the data and settings (human, ~10 min)
Loads now connect straight to their panel, a panel or transfer switch fed by two boards keeps both feeds, and
circuit rating/frame/poles, spares, spaces and main breaker ratings are read (`ElectricalGraphAssembler`,
`OneLineView`, `OneLineSettings`, `ElectricalExtractor`). Not yet run in Revit. To confirm on a model with
panel schedules:
- Hovering a feeder shows Rating, Frame and Poles; hovering a panel shows MainBreakerRating. Blank values mean
  the parameter is unset in the model or the wrong one is being read.
- Spares and spaces from the panel schedule appear on their panel (assumes `BaseEquipment` is set on them).
- A panel or transfer switch with two sources shows two incoming lines.
- The flyout's Loads and Spares and Spaces choices apply and persist.
Boards are drawn as main, bus and one way per circuit (`Switchboard`); see item 26. Next: adding meters, disconnects
and starters as real families, on the insert tool of item 18.

### 18. Two-way editing: insert, then move/swap/remove inline components
Design: https://claude.ai/artifact/VNhcqed7uYuSG6Wi8Vxrhj . All four edits are behind the Edit button.
A drop changes the model at once, as one undo step. In place: live refresh (`ModelChangeWatcher`), drop mapping
(`src\SbPlus.Core\Editing\`), the pipe edit (`RunMeasurer`, `InlineInserter` in `src\SbPlus.Revit\Sync\`) and the
palette (`SystemBrowserPane.Insert.cs`). Pipe and duct share one implementation, told apart by connector domain and shape.
A point on a drawn line is a share of the real run between the two drawn nodes (`DropPoint`). Drawn lengths stay free:
the drawing keeps the shape of the system, not its distances, so a short run may be drawn long.
Seen in Revit 2025 on 2026-12-27: a control valve dropped on CHWS 1 was trimmed and connected on both sides and stayed
in its system. It moved 9 in., because the drop fell on a pipe too short for it. A split leaves the new half without a
`MEPSystem`; `InlineInserter.EnsureSystem` repairs that or rolls back, and the debug log (`Insert`) says what it did.
Task: drop on the long riser of CHWS 1 and check that it lands at the same share of that run; one-step undo;
a vertical pipe, the tapped pipe (HWS 4, 1340810) and a parallel run; a pipe that is too short and an elbow, where
nothing may be added and the status line says why (`RunPlacement.Locate` never goes to another pipe); that no neighbour
moves (`NetworkSnapshot` compares the network before and after, and rolls back on any change); then a damper on a round
and on a rectangular duct, level and vertical. TechDemo has no duct accessories loaded, so load one first.
The user confirmed insertion on a pipe and a duct in Revit on 2026-12-28.
Move, swap and remove (`InlineInserter.Edit.cs`) keep the element with its parameters and tags. A component slides between
the lines beside it when no branch is in between; otherwise the gap is closed (one half is deleted, the other extended) and
the component is put into the new line. Refused, with the reason: another model is active than the one drawn; no room; a
neighbour or a system would change, split or merge; a component also joined to something of another discipline (a coil's
hot water pipes), or on a circuit when it is removed; the two sides differ in type, size, insulation, lining, pipe segment, phase, workset or design option; something mounted on a
line that would move or be left past its end; branches
tapped into both sides (remove, or move past them); something placed on the deleted half; a swap across categories. Tags,
dimensions and anything else lost with a deleted half are listed in the status line. Fittings that stay visible
(`ShownFittings`) can be edited like valves; one whose ends are not in line, such as a trap, is refused. **Not run in Revit.** Task, on a copy of the model: slide a valve along its pipe, move one to another line and
another level, swap a valve for one of another length, remove one; the same with a damper; one undo each; then a component
against a fitting, on a tapped line, and with a tag, which should stay on it.
Also: a model and its copy both open, where an edit must be refused after switching to the other; remove a duct coil with
its pipes connected (refused); remove a pump on a circuit (refused) and slide it (stays on the circuit); swap a valve with
under 1 in. of pipe beside it (stays put); move a valve between risers that flow opposite ways; a tag on the shorter half;
move, remove and swap a union, and try a trap (refused).
Done when: each case behaves as the design says.

### 35. Large systems and components without a symbol: live check (human, ~5 min)
Built and unit-tested without Revit. Open Sanitary, Building Sanitary: the drawing opens at a readable size around its root,
with pipes and elbows folded into the lines; "Fit" shows all of it; selecting an element in Revit that is out of view brings
it into view, but To Sheet, a refresh or a settings change does not move the view; Edit on a line of a plumbing drawing
changes the pipe that was pointed at, also where two pipes run in parallel; resizing the pane before moving the drawing keeps it readable. A large duct and electrical system open readable as
well (`StartView`, Core). An air terminal or fixture that nothing is known about is a labelled box; flex pipe folds
like pipe. Done when: each bullet observed; failures become new items here.

### 36. Fittings that stay visible: live check (human, ~5 min)
- [ ] A sanitary system shows its P-traps, cleanouts and unions; elbows, couplings and reducers are part of the lines.
- [ ] A click on a trap selects that trap in Revit, and a click on the line beside it only the pipe up to the trap.
- [ ] Settings, "Fittings that stay visible": add `Transition`, Apply: reducers appear. Clear the list, Apply: all fold.
- [ ] A component rule that gives an elbow family a symbol makes its elbows appear; removing the rule folds them again.
- [ ] With something selected in Revit, open a system: the view stays at the start. Select something out of view: it moves there.
Rules: `docs/design/plumbing-riser-layout.md` rule 7; code: `ShownFittings` (Core).

### 24. Building levels live check (human, ~10 min)
Extraction records the document's levels on the graph and a level on every piping and duct node; it compiles, but
nobody has run it in Revit. Run `rvtharness query --file tools\rvtharness-snippets\level-probe.cs` and fill in the
"Observed" column of `docs\recon\levels-2026-09-09.md`; run `rvtharness reload-run extract-system` and read
`=== LEVELS ===` in `Extract_*.txt`: few nodes without a level, few from `Geometry`, lowest and highest node on the
right floor. Then check that the riser drawing of CHWS 1 + CHWR 4 has every unit on the same floor as before.
Electrical nodes have no level yet, only the graph does. Done when: each bullet observed; failures become new items
here.

### 25. Plumbing riser live checklist (human, ~15 min)
Domestic water, sanitary, vent and fire protection systems on two or more levels are drawn by floor. Built, compiled
and unit-tested without Revit; not yet seen in the pane. On a domestic water and a sanitary system: components on the
right floors, risers vertical, pipe along a floor straight with its branches square off it, the drawing starting at the
drain outlet or the water service, floor lines and names behind the pipes and clear of the components; dragging a component
leaves it where it is dropped, its lines snap back on and the floor lines reach past it; PNG, SVG and To Sheet include
the floor lines; settings "Riser layout" off gives the chosen layout direction, also with "Auto process layout" off;
the layout direction list does not offer it. Try it with and without compact layout, and watch the width of a
drawing with long labels. CHWS 1 + CHWR 4 is drawn as before. Rules: `docs\design\plumbing-riser-layout.md`. Done when:
each bullet observed; failures become new items here.

### 26. Electrical one-line layout live checklist (human, ~10 min)
Electrical graphs are now arranged by circuit number (`OneLineLayout`). Built, compiled and unit-tested; it has not been
run in Revit. On a panel that feeds other panels: every board above what it feeds and centred over it, circuits left to
right by number, spares and spaces at their own number, lines leaving the bottom of a board and entering the top of what
it feeds; several panels checked at once stand side by side; dragging a component leaves it where it is dropped, its
lines snap back on and nothing else moves; PNG, SVG and To Sheet show the whole drawing without floor lines. In the
flyout: "Arrange by circuit number" off gives the chosen layout direction, "Circuit order" OddEven puts the odd circuits
first, both apply and persist, and the layout direction list does not offer the one-line. Compact layout makes no
difference. Try Loads at EveryCircuit on a full panel and watch the width and the lines below the board. A piping system
is drawn as before. Boards drawn with their breakers (`Detail` Protection, the default): every line leaves from its own
breaker, ratings match the panel schedule, the main reads MLO or its breaker rating as in the panel's properties,
spares and spaces hang below the board, transformers and transfer switches are drawn as such, and with a generator
panel checked as well its line reaches the transfer switch. Try Dashed and BusOnly outlines, the square breaker, a
breaker label such as `{Rating}/{Poles}P`, and light and dark. Rules: `docs\design\electrical-one-line-layout.md`. Done when: each bullet observed; failures become
new items here.

### 27. Duct layout live checklist (human, ~5 min)
Rules checked against connector data read live from SA 1; the drawing itself has not been seen in the pane. On SA 1:
the trunk runs straight to its end cap with the VAV branches square off it, each branch runs straight to its own end
cap with diffusers off the side, and left and right match a plan view. Repeat with Compact layout on and off, with a
return or exhaust system, and with a duct that has a real tee fitting. "Keep straight duct in line" off gives the old
drawing. Rules: `docs\design\duct-layout.md`. Done when: each bullet observed; failures become new items here.

### 28. Selection border live check (human, ~5 min)
One effect for every discipline, decided in Core by `SelectionMarks`: a component gets a border, a pipe, duct or
circuit gets coloured lines. The dots where branches tap a duct take the line's colour and get no border of their own.
SA 1: select the trunk duct, it reads as one coloured line like a pipe on CHWS 1. AHU 3-19 is drawn as the same air
handler in the same colours on SA 1, CHWS 2 and its power circuit (`SymbolPalette`: colour follows the symbol, not the
piping role). Saved PNG, SVG and To Sheet show no selection. Selected components get a border in Revit's selection colour (`ColorOptions.SelectionColor`) instead of the pale
yellow fill, in every discipline (`SelectionOverlay`). Compiled, not seen in the pane. Select a duct elbow, a valve, a
VAV box and a panel, in Revit and by clicking the schematic: each gets the border within a second; a pipe folded into a
run colours its line; clicking a circuit's line colours that line; the border follows a drag, stays visible zoomed out,
and is not in PNG or To Sheet; changing Options > Colors > Selection recolours it. Done when: each bullet observed.

### 29. Revit 2024 and 2026: live check (human, ~20 min each)
The add-in now builds for Revit 2024 (`net48`), 2025 and 2026 (`net8.0-windows`) from one code base. It has not been run
in Revit 2024 or 2026. The core tests run on both targets, and a console program loaded the 2024 build next to other
versions of System.Text.Json. What differs:

- Wire size: 2026 shows the name of the cable size, because `ElectricalSystem.WireSizeString` is obsolete there. 2024
  and 2025 still show `WireSizeString`. The two texts may read differently.
- 2024 has no Nice3point toolkit. `AsyncRequestExternalEvent` is our own there, and `DependencyResolver` finds the
  libraries of the add-in.
- Numbers in drawings, SVG files, settings, symbol files, tooltips and inspector values do not differ.
- A symbol file or symbol folder with a mistake is reported in the log and skipped. It does not stop the start of Revit.

In each year: the pane opens and the ribbon button works; the add-in loads together with the other add-ins you normally
use; a piping, a duct and an electrical system are drawn; selection works in both directions; Insert places a component
on a pipe and one Undo takes it back; critical path and Inspect show values; Save as PNG and SVG and To Sheet work;
settings survive a restart; the dark theme and the selection colour follow Revit. In 2026 also compare the wire size of
a circuit with its Wire Size property, and check a circuit without one. Done when: each bullet observed in both years.

### 30. Toolbar packing live check (human, ~2 min)
The toolbar wraps onto more rows as the pane narrows, Settings stays top right, and the Settings and Insert panels are
never wider than the pane. Rendered from the real XAML outside Revit at 200 to 1000 px; not seen in Revit. Drag the
pane from wide to its narrowest: every button stays visible and usable, and the graph keeps the space below. Done when:
observed docked and floating.

### 31. Show the selected systems from Revit: live check (human, ~10 min each year)
`ShowSelectedSystemsCommand` opens the pane with the systems of the selected elements, for ducts, pipes and electrical
alike. It has two places:

- A button on the Modify tab, in every year, shown while the selection has a system (`ModifyTabPanel`). The API cannot
  add to that tab, so the panel is moved there with `AdWindows`, which Autodesk does not support. When that fails, the
  panel stays on the Add-Ins tab. Never run in Revit. The log says whether the move worked.
- The right-click menu, from Revit 2025 on; the 2024 API cannot extend it (`ShowSystemsContextMenu`). Seen in 2025.

- One drawing holds one discipline. The discipline of most selected elements wins; a tie goes to duct, piping,
  electrical in that order (`SystemChoice`). The status line names what was left out.
- Electrical shows panels: a device or circuit gives its panel, a panel gives itself.

In each year, with a pipe, a duct, a light, a panel and an air handler, and with a system picked with Tab: the entry
shows, opens the pane when it was closed, and replaces the checked systems with the right ones; several selected
systems are drawn together; the selected elements are marked in the drawing. With a wall or nothing selected the entry
does not show. The button shows in "Modify | Duct Systems", "Modify | Piping Systems" and "Modify | Electrical Circuits"
when the system itself is selected. In 2025 and 2026 also right-click an element that was not selected before. Done when: each bullet observed.

### 32. Inspect on lines: live check (human, ~10 min)
Inspect shows the flow behind a line for piping, duct and electrical (`RunInspector`, `CircuitInspector`). Pipe and duct
lines use the same position mapping as Insert. Compiled for all three years; the Revit reads have not been run. In
Inspect mode:

- Move along a pipe line and a duct line: the type, flow, size and velocity match the Revit properties of the element at
  that share of the run, and a change of size or flow along the run is listed.
- On a tapped duct or pipe, check a line between two taps. Its flow must be the main's flow less the branches in
  between (plus, on a return). This is worked out from the connectors (`TappedFlow`), not read from one parameter.
- The tee at a tap shows the same flow as the line on its larger side, and the branch flow.
- Repeat with Compact layout on and off, and on a line that stands for parallel runs.
- On an electrical line: current, load and voltage match the circuit's properties. Where several circuits share a line,
  and on grouped loads, all of them are listed. Repeat on a data or fire alarm panel.

Done when: each bullet observed.

### 33. Light and dark theme live check (human, ~5 min)
Every control in the pane takes its look from `UI/Themes/ControlStyles.xaml`, with colors from `LightTheme.xaml` or
`DarkTheme.xaml`. The drawing goes through `DrawingPalette` (black and white swap, other hues kept); PNG, SVG and To
Sheet always use paper colors. Rendered from the real XAML outside Revit in both themes; not seen in Revit.

- Switch Revit between its light and dark theme with a system on screen: controls and drawing follow, and pan, zoom,
  selection and moved components stay.
- In the dark theme, hover in Inspect mode near each edge of the pane: the bubble is readable and never cut off.
- In the dark theme, Save as PNG and SVG and use To Sheet: all three are dark lines on white, and the pane is dark again.
- Tab through the toolbar and the Settings panel: the focused control has a clear outline.
- Open a system whose symbols use Revit type images: they sit on a white backing in the dark theme.

Done when: each bullet observed.

### 34. Connection points and family links: live check (human, ~10 min)

First step of the symbol editor: symbol files only, no window yet. Format: `docs/symbol-files.md`.

- [ ] Put a symbol with four named ports and a `families.links` entry for a chiller in the symbol folder, then Apply.
      Each pipe ends at its own point, in the riser drawing and with Riser layout off.
- [ ] Remove the ports from the symbol, Apply: pipes stop at the visible outline, not at an invisible box around it.
- [ ] Without colours in the symbol file, the symbol has the line colour and material colour of its category in
      Object Styles. Check a material with "Use Render Appearance" on: the fill is the render colour. Only the Generic
      appearance is read; others use the shading colour.
- [ ] Reload the family with a moved connector: its pipe still goes to the same point.

### 35. Symbol window: live check (human, ~20 min, in 2024 and 2025)

Second step of the symbol editor. The window has been opened outside Revit only, driven by code: mouse, keyboard and
the file picker are untried.

- [ ] The ribbon button opens the window. With a chiller selected, Connectors shows that family and type.
- [ ] Import a JPEG and a BMP of line art. The background goes away, the slider updates the previews, and Recolor
      follows the line colour in the pane, in dark mode, on the critical path, and in PNG and SVG.
- [ ] Place ports on the edge and inside, drag one, give one a system. Save: the open drawing redraws.
- [ ] Link every connector and save. Each pipe ends at its port.
- [ ] Pick a family that is loaded but not placed: its connectors are listed, and the model has no new undo entry.
      Do the same with a family that needs a host.
- [ ] After a family document was read in the background, the pane still shows its drawing.
- [ ] Type a wrong size, then Ctrl+S: the message stays and nothing is saved. Cancel on the unsaved changes question
      keeps the symbol selected in the list.
- [ ] Delete a port with the mouse and undo it.
- [ ] Change an open symbol's file in a text editor, then save in the window: it refuses and suggests another name.
- [ ] Name a symbol Pump: the footer says that it replaces the built-in symbol.
- [ ] Electrical families without pipe or duct connectors show no connectors: a circuit is not tied to one, so a link
      would do nothing.

### 36. Symbol window, families first and drawing tools: live check (human, ~30 min, in 2024 and 2025)

None of this has run on Windows yet. Check in the light and the dark theme.

Families
- [ ] The title bar is #222933 with white text on Windows 11, and dark on Windows 10.
- [ ] With a component selected, its family is picked, scrolled into view and its symbol is open. Search works, and typing
      in it does not switch tools. Cancel on the unsaved question puts the list back.
- [ ] For a family without a symbol, try drawing, a picture, a copy and an existing symbol, then save: the name under the
      family changes and the drawing in the pane uses it. Automatic asks, then takes it away. Repeat for one type.
- [ ] Open a copy of the model beside it. Leave the menu "Edit symbol of ..." open, have the copy drawn, then click it: it
      refuses and says why.
- [ ] Pick an elbow family without a symbol while its system is open: the page says that it is part of its line. Give it a
      symbol and save: its elbows show. Automatic folds them again.
- [ ] Modify tab: Symbol Editor shows only while a component with connectors is selected, "Show in SystemBrowser+" only
      while the selection has a system. Neither comes back after changing between selections.
- [ ] Right-click a component in the pane, choose "Edit symbol of ...": the window opens with its family and type. After a
      save the pane redraws. A right-click on a pipe or on nothing shows no menu.

Drawing
- [ ] Draw a chain of lines, and end it with Enter, Esc, a double click, a right-click and by closing it. Undo in mid-chain.
- [ ] While drawing type `3/4`, Tab, `45`, Enter. Type a radius for a circle, then a wrong value: it says why.
- [ ] Click a dimension: Enter applies, Esc cancels, a click elsewhere applies. The focus returns to the drawing.
- [ ] Move shapes and drag grips; Esc or Alt+Tab in mid-drag. Each drag is one undo step.
- [ ] Window selection both ways, Ctrl+click, arrow keys, Delete, every align button, fills and text with `{Mark}`.
- [ ] The wheel zooms at the cursor, the middle button pans, a double click fits. Drawing past the edge does not move the
      view. Rulers and grid look right at 125% and 150% display scaling.
- [ ] Select an edge port by its arrow, turn it by the grip at the tip, move it by the dot.
- [ ] Lengths are metric in a metric project, and follow Windows without a project.
- [ ] To Sheet places the drawing at full size: a symbol of 1 inch measures 1 inch on the sheet. A large one says so.

### 38. Errors in the pane: live check (human, ~5 min, in 2024 and 2025)

Revit must stay open through all of this, and `Debug_*.log` must have no `UNHANDLED ERROR`:
- Untick the last system while turning the wheel, and again while panning with the button held down.
- Turn the wheel and drag over the empty panel.
- With two projects open, draw a system, switch project, untick it, and close the project it came from.

### 39. Symbols inside families: evaluation (human, ~20 min, in 2024 or 2025)

Experimental, off by default. The steps are under "Evaluation" in `docs/design/family-symbols.md`. Only in new projects with a
copied family, because the families get a trial parameter.

## Recently completed

- Compact layout: `GraphCompactor` chain/parallel-run folding, settings + flyout checkbox, `ProcessLoop`/
  `LoopAnalysis` composition, critical-path inline-component check, ViewModel raw/display graph split
  (fixes a latent `ElementIdMap` rebuild bug), pane highlighting fix (`Invalidate(IViewerObject)`),
  `COMPACT SUMMARY` diagnostics; 31 new tests; verifier REFUTED once (parallel-run merge order
  bug) then CONFIRMED after the fix. Follow-up symbol-only-junctions fix (`NodeSymbolCatalog`,
  `EffectiveConfigResolver`, `MsaglGraphAdapter` min node size) added 2 more tests (209 total). Pane render
  and junction sizing live-confirmed by the user 2026-09-07. Uncommitted on `feat/compact-layout`.
- Loop-aware pump columns: `LoopAnalysis` process-position clustering, stage-aware `ProcessLoopLayout`, 14 new
  tests, live check passed (`5791e29`, `8fe4481`).
- Phase 8 + loop-aware pump columns fast-forward merged to `main` (2026-09-07).
- Multi-select checkbox picker with persistent selection across the type filter; `<All>` removed (`74687d9`).
- Loop-preserving extraction, hydronic role classification, per-system colours, merged graphs (`355ccd5`).
- `ProcessLoop` layout with MSAGL layer constraints, auto-selected for hydronic classifications (`c23f38f`).
- Verifier pass: 7 defects fixed (GraphMerger node loss on tap junctions, ViewModel re-entrancy, loads chain
  guard, role-conflict warnings, duct role leak, `SystemInfo.Classification`, summary pluralisation).

## External references

- Repository: https://github.com/chartreuseUNICORN/SystemBrowserPlus (no open issues/PRs as of 2026-09-03);
  feature branch `feat/multi-system-process-layout` is local only.
- MSAGL packages: `AutomaticGraphLayout` / `.Drawing` / `.WpfGraphControl` 1.1.12 (NuGet); source
  https://github.com/microsoft/automatic-graph-layout .
- Revit API stubs: `Nice3point.Revit.Api.RevitAPI` 2025.4.60 (reference assembly only — return types are not
  inspectable offline; use a live `rvtharness query` with `.GetType().Name`), `Nice3point.Revit.Toolkit` 2025.2.0
  (`AsyncRequestExternalEvent<TArg,TResult>` is single-slot — never overlap two `RaiseAsync` calls).
- Revit API reference (local): `C:\Users\mattycakes\.claude\skills\revit-api\references\2024\*.md`; gotchas in
  `C:\Users\mattycakes\.claude\skills\revit-api\gotchas.md` ("MEP systems" section).
- Harness: `C:\Users\mattycakes\source\repos\vibe-coding\RvtDevHarness` (skill `.claude\skills\rvtharness\SKILL.md`;
  logs `%LOCALAPPDATA%\RvtDevHarness\logs\shim.log`; sessions `%LOCALAPPDATA%\RvtDevHarness\sessions\<pid>.json`).
- Add-in logs: `%APPDATA%\SystemBrowserPlus\logs\Debug_*.log`, `Extract_*.txt`, `Extract_summary_*.txt`;
  settings `%APPDATA%\SystemBrowserPlus\settings.json`.
- Sample model: `C:\Users\mattycakes\Documents\RevitLocal\_MEP_TechDemo_R25_Matt.CloughR7H2R.rvt`
  (systems of interest: CHWS 1 = 1061999, CHWR 4 = 1101803, HWS 4 = 1101805, HWR 4 = 1101804).
