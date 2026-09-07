# SystemBrowserPlus — Project Status

Updated 2026-09-07 (loop-aware pump columns increment in progress). Living document: keep the
"Open items" list current; move finished items to "Recently completed" with the commit hash.

## Objectives

**North star.** Procedurally generated process & instrumentation diagrams (P&IDs) from the Revit model
configuration. The MSAGL graph pane is the stepping stone: it must show a hydronic plant as an engineer draws
it — heat-transfer equipment top-left, pumps grouped to the right of it, a main loop with branches to the
served equipment — for Hydronic Hot Water, Hydronic Chilled Water and Other (refrigerant) systems.

**Current objective (this increment, done).** Show several Revit `MEPSystem`s in one graph (a hydronic loop is
a supply system + a return system sharing equipment), preserve loops during extraction, classify equipment
roles, and lay hydronic graphs out as process loops.

**Current objective.** Primary/secondary pumping — loop-aware pump columns — is now proceeding on branch
`feat/loop-aware-pump-columns`, using the merged CHWS 1 + CHWR 4 loop as the base case and synthetic
industry-archetype fixtures for the multi-stage cases.

## Current state

- Branch `feat/multi-system-process-layout` (from `fix/label-format-resolution`), 3 commits, not pushed,
  not merged to `main`:
  - `c23f38f` Core — roles, classifications, `SystemSelectionSet`, `GraphMerger` fixes, `ProcessLoopLayout`
  - `355ccd5` Extraction — loop-closing edges, `HydronicRoleClassifier`, `ExtractSystems`, recon docs/snippets
  - `74687d9` UI — `MultiSelectDropDown` picker, ViewModel wiring, settings flyout, docs
- Branch `feat/loop-aware-pump-columns` (from `feat/multi-system-process-layout`), in progress; live recon
  2026-09-07 via read-only `rvtharness query`: merged CHWS 1 + CHWR 4 = V 92, E 94, 1 component, cyclomatic 3;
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
- Add-in deployed to `%APPDATA%\Autodesk\Revit\Addins\2025\SbPlus.Revit\` (build of 2026-09-03 20:25).
- Reference material produced this increment: `docs\recon\hydronic-sample-model-2026-09-03.md` (model facts),
  `tools\rvtharness-snippets\*.cs` (read-only probes), `.claude\skills\revit-mep-domain.md` and
  `.claude\skills\msagl-usage.md` (verified API/geometry facts), plan
  `C:\Users\mattycakes\.claude\plans\we-have-two-major-magical-cloud.md`.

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

### 2. Merge the increment
Open a PR `feat/multi-system-process-layout` → `main` (or fast-forward locally). Before merging, run
`dotnet build SystemBrowserPlus.sln` and `dotnet test tests\SbPlus.Core.Tests` once more on the merge result.
Done when: `main` contains `74687d9` and the deployed add-in is built from it.

### 3. Resolve the layout-direction label swap (CLAUDE.md open question 4)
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

### 4. Primary/secondary pumping — loop-aware pump columns (in progress; CLAUDE.md open item 3)
Today `ProcessLoopLayout` pins **all** pumps into one column (`PinNodesToSameLayer(pumps)`,
`src\SbPlus.Core\Layout\ProcessLoopLayout.cs`). With a decoupled secondary loop this would pull the
distribution pumps back beside the primary pumps.

Decision 2026-09-07: process-position clustering, **not** a cycle basis (rejects the original 4b plan).
Rejection rationale: (1) a cycle basis is non-unique and depends on node iteration order — the same
non-determinism as the `Closing` flag; (2) a pump can lie on several cycles, so "assign a pump to a cycle" is
ill-defined; (3) in the verified base case the cycle carrying both pumps is the bypass, which contains no
`HeatTransfer` node, so "primary = contains HeatTransfer" would mislabel the real primary pumps as secondary.

- 4a. Core `src\SbPlus.Core\Layout\LoopAnalysis.cs` (name kept for continuity; computes no cycles): undirected
  multi-source BFS hop distances to the nearest `HeatTransfer` node (`dSrc`) and the nearest `Load` node
  (`dLoad`); process position `dSrc/(dSrc+dLoad)` (fallback modes when only one anchor type exists); sort by
  `(position, ElementId, Id)`; single-linkage split at `DefaultPositionTolerance = 0.2`; unanchored pumps form
  a trailing group. Never reads `Metadata["Closing"]`.
- 4b. `ProcessLoopLayout.ApplyConstraints`: one `PinNodesToSameLayer` per pump group, groups ordered with
  `AddUpDownConstraint(earlier, later)` between representatives (anchored groups only); N ≤ 1 groups emits
  exactly today's constraint calls.
- 4c. Tests: `tests\SbPlus.Core.Tests\Layout\LoopAnalysisTests.cs` (12 tests) and two geometric tests in
  `ProcessLoopLayoutTests.cs`; archetype fixtures: single loop with headered parallel pumps (base case),
  primary/secondary with decoupler, variable primary flow with end bypass, three stages in series. Suite: 176
  (green 2026-09-07).
- 4d. Live check: CHWS 1 + CHWR 4 in the pane must render unchanged (one pump column) — both pumps share
  position, so grouping collapses to today's behaviour. **Observed 2026-09-07 (user-confirmed): pane
  rendering of CHWS 1 + CHWR 4 unchanged, one pump column; `rvtharness reload-run extract-system` 0 warnings,
  canary OK.**

Known limitation: undirected BFS can travel back up the return rail and compress (never invert) stage
separation; the proper measure is distance along supply-classified edges only, which needs per-edge system
tagging after `GraphMerger` — see item 13.

Done when: committed to `feat/loop-aware-pump-columns` (4a-4d all satisfied 2026-09-07); then merge with item 2.

### 5. Deterministic "Closing" edge labelling
Which edge of a cycle carries `Metadata["Closing"]=true` depends on BFS order and on Revit's `ElementSet`
enumeration order (observed `1351649↔1351656` vs `1351649↔1351653` on consecutive runs of CHWS 1).
Task: in `src\SbPlus.Revit\Extraction\TraversalState.cs` collect closing edges, then after traversal relabel
so the closing edge of each cycle is the one whose endpoint pair is lexicographically smallest. Update
`docs\recon\hydronic-sample-model-2026-09-03.md` expectations to cyclomatic numbers only. Item 4 no longer
depends on the Closing flag, so this item is independent of it. Done when: two consecutive
`reload-run extract-system` runs produce identical `Extract_summary_*.txt` closing-edge lines.

### 6. Verify `ALC leaks` on a clean session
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

### 7. Surface `GraphMerger` role-conflict warnings
`GraphMerger.Merge(graphs, out warnings)` exists but `RevitSystemService.ExtractSystems` calls the single-arg
overload (`src\SbPlus.Revit\Sync\RevitSystemService.cs`). Task: call the `out` overload and write each warning
via `DebugLog.Write("Service", …)`; optionally append a count to the status message. Done when: a synthetic
conflict (two graphs disagreeing on a node's role) appears in `Debug_*.log`.

### 8. Make the diagnostic sweep threshold configurable
`ExtractSystemCommand.MinPipingNetworkSize = 20` (`src\SbPlus.Revit\App\ExtractSystemCommand.cs`) is tuned to
the sample model — four systems sit at exactly 19. Task: read an optional `SBPLUS_SWEEP_MIN` environment
variable (fallback 20) or sweep every system that has ≥1 `OST_MechanicalEquipment` element. Done when: the
sweep on the TechDemo model still yields the four large systems and the constant is no longer hard-coded.

### 9. Remove dead service paths
`RevitSystemService.ExtractSystemType`, `ExtractSingleSystem`, `ExtractAllElectricalPanels` have no callers
after the picker rewrite. Task: delete them (and `EnumerateElectricalPanels` if `EnumeratePanelCatalogue` can
inline it), rebuild, grep for references in `tests\` and `src\`. Done when: build clean and `grep` finds no
callers.

### 10. Flow-direction rendering on return edges
Both supply and return graphs orient edges away from the heat-transfer source (so Sugiyama sees no directed
cycles); return flow therefore runs against edge direction. Task: (a) `TraversalState`/`PipingExtractor` stamp
`Metadata["FlowReversed"]=true` on edges of `ReturnHydronic` systems; (b) `MsaglGraphAdapter` sets
`edge.Attr.ArrowheadAtSource/ArrowheadAtTarget` accordingly (MSAGL `EdgeAttr`); (c) test in
`MsaglGraphAdapterTests`. Done when: arrowheads on CHWR 4 edges point toward the chillers.

### 11. Duct loops and roles — live check
`DuctExtractor` shares `TraversalState` (closing edges) and ignores roles by design. Task: run
`rvtharness reload-run extract-duct` (command in `hotreload.json`) on a looped duct system, confirm edge/loop
counts and that duct equipment renders with default (not hydronic-role) styling. Done when: the summary file
shows ≥1 closing edge on a looped duct system and no `role=` on duct nodes.

### 12. Hydronic snapshot fixtures
Add expected-graph JSON for CHWS 1, CHWR 4 and their merge to `tests\fixtures\` using
`SystemGraphSerializer` (`src\SbPlus.Core\Serialization\SystemGraphSerializer.cs`), generated from the
`Extract_*.txt` GRAPH JSON sections; add a round-trip + `GraphMerger` test over them in
`tests\SbPlus.Core.Tests\`. Follow `.claude\skills\test-fixtures.md`. Done when: fixtures exist and tests use them.

### 13. P&ID-fidelity layout (next phase, design only for now)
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
`GraphMerger`. Acceptance set = the archetype fixtures from item 4c plus dedicated-pump-per-chiller,
distributed/tertiary pumping, and HX-cascaded loops.

### 14. Harness dependencies (repo `..\RvtDevHarness`, branch `feat/query-eval-http-gates`)
- Uncommitted: `.claude\skills\rvtharness\SKILL.md` (stale-shim troubleshooting, PowerShell snippet tips, CLI
  argument-order row) — commit it; the user-level copy `%USERPROFILE%\.claude\skills\rvtharness\SKILL.md` is
  synced (backup beside it).
- Backlog: `rvtharness status` should hash the repo's built shim against the deployed copy and print
  "install pending — restart is not enough" (status command under `src\RvtDevHarness.Cli\Commands\`).
- Unverified live: `eval` returns exit 8 while the gate is closed; whether `SaveSyncGuard` also blocks a human
  Ctrl+S; `scripts\run-revit-tests.ps1` expecting 6 tests. Design register: `C:\Users\mattycakes\.claude\docs\revit-hot-reload-design.md` §18.
- Shim is installed for Revit 2025 with HTTP on port 51100; gate is CLOSED at every Revit start (ribbon
  "Open Gate" needed before `reload-run`).

### 15. Product decision — linked-model elements (open since plan §1.3)
No extractor walks `RevitLinkInstance` connectors; `src\SbPlus.Revit\Extraction\PipingExtractor.cs`,
`DuctExtractor.cs`, `ElectricalExtractor.cs` traverse only the host document's `ConnectorManager`s, and
`RevitSystemService.EnumerateSystems` collects `PipingSystem`/`MechanicalSystem`/`ElectricalSystem` from the
host `Document` only. Decide in/out of scope before any implementation; if in, the first change is a
`FilteredElementCollector(linkDoc)` pass per `RevitLinkInstance` plus ElementId disambiguation in
`src\SbPlus.Revit\Sync\ElementIdMap.cs` (link ids collide with host ids). Done when: the decision is recorded
here and in `.claude\CLAUDE.md`.

### 16. Product decision — export destination (plan §3 Phase 6 stretch)
Shipped: PNG/SVG files and image-on-sheet (`ImageType.Create` / `ImageInstance.Create`, Sync layer). Not
shipped: a native drafting view with detail lines/annotation generated from the layout. Decide whether the
image export is sufficient for the P&ID goal or the drafting-view generator is required; if required, the
layout coordinates from item 13 are the input. Done when: decided and recorded.

## Recently completed (this increment)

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
