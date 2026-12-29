# SystemBrowserPlus

Revit add-in: schematic graph viewer (MSAGL) in a dockable pane with bidirectional model selection, exposed system data, and export.

## Architectural Invariants

1. **Core purity.** `SbPlus.Core` never references `RevitAPI.dll`. All graph logic, ordering, parameterization math, and layout prep is unit-testable without Revit. Extractors in `SbPlus.Revit/Extraction/` are the only Revit-coupled data code.

2. **ExternalEvent-only.** Every model read/write from the dockable pane goes through `ExternalEvent` handlers in `SbPlus.Revit/Sync/`. No direct Revit API calls from WPF event handlers or code-behind.

3. **Sync layer owns the ID map.** Node/edge to `ElementId` bidirectional index lives exclusively in the Sync layer. UI and Core never hold raw ElementIds.

4. **MSAGL two-tier consumption.** Prototype: host `WpfGraphControl` directly. Refinement (Phase 4): MSAGL as layout engine only + custom WPF renderer. The Core-to-MSAGL adapter is written so the renderer swaps without touching extraction.

## Current Status

**Phase 1 — Extraction** (complete)
PipingExtractor walks connector topology, classifies nodes, flattens runs to edges, records inline components. Tested on CHWS 2 system.

**Phase 2 — MSAGL Graph Layout** (complete)
WpfGraphControl hosted in dockable pane with system picker, discipline filter, and solid/dashed edge styling. MVVM architecture with AsyncRequestExternalEvent for Revit thread marshaling. Integration tested in Revit.

**Phase 3 — Interaction & Selection Sync** (complete, pending Revit integration test)
Multi-system graph model (all systems of same SystemType merged). SystemType picker replaces Discipline filter. Edge coloring from MEPSystemType.LineColor. Bidirectional selection sync (Graph→Model via click + ExternalEvent; Model→Graph via DispatcherTimer polling). Tooltips on hover. Document event handling (open/close/view switch). Parameter polling for dynamic labels (2s timer, Mark/TypeMark). 52 unit tests pass.

**Phase 4 — Electrical Systems** (complete, pending Revit integration test)
ElectricalExtractor walks panel→circuit→child topology. NodeKind.Panel with steel-blue styling. Panel picker: second combobox shows panels (not circuits) with `<All>` for building-wide network. Supports all ElectricalSystemType subclasses (PowerCircuit, Data, Telephone, FireAlarm, etc.). Top-to-bottom Sugiyama layout for electrical trees.

**Phase 5 — Inspect Mode & Critical Path** (complete, pending Revit integration test)
Inspect toggle button changes cursor to Help, displays element analysis data on hover via floating overlay. IInspectDataProvider interface for extensibility. DuctInspectDataProvider reads flow, velocity, velocity pressure, static pressure from BuiltInParameters; connector flow for components. PipingInspectDataProvider at parity. Critical path toggle extracts MEPSystem.GetCriticalPathSectionNumbers(), highlights path elements with red outline/edges, shows per-element pressure drops in inspect overlay. Works for both duct and piping systems.

**Phase 6 — User Settings** (complete, pending Revit integration test)
Per-discipline settings with category-level overrides. Settings model in SbPlus.Core (pure .NET): `UserSettings`, `DisciplineSettings`, `CategorySymbolConfig`, `EffectiveConfigResolver`. Layout direction (Sugiyama LR/TB) configurable per discipline. Symbol shape (Box, RoundedBox, Ellipse) configurable per category. Label and inspect format strings (`{placeholder}` patterns) editable per category. Dark mode: `ThemeService` wraps `UIThemeManager.CurrentTheme` + `ThemeChanged` event; Light/Dark ResourceDictionary swap. All control styles live in `UI/Themes/ControlStyles.xaml` (set no colors, padding or font size on a control in the pane); theme files hold colors only and `ThemeContrastTests` checks their contrast. Graphs keep paper colors; the pane maps them for display with `DrawingPalette`/`GraphColors` (Core), and exports always use paper colors. Settings persisted to `%APPDATA%\SystemBrowserPlus\settings.json`. Gear icon (top-right) opens right-side flyout panel with color scheme picker, layout direction, and per-category overrides (shape, label pattern, inspect pattern). Live apply-on-change. 65 unit tests pass.

**Phase 7 — Graph Capture & Export** (complete, pending Revit integration test)
Save graph as PNG (WPF `RenderTargetBitmap` on GraphPanel, 2x DPI) or SVG (`SvgGraphWriter`). "Save" button opens `SaveFileDialog` with PNG/SVG filter. "To Sheet" button captures PNG to temp file and inserts on the active `ViewSheet` via `ImageType.Create` + `ImageInstance.Create` in an ExternalEvent transaction. Both buttons sit in the wrapping toolbar, which packs to the pane width. 65 unit tests pass (no Core changes).

**Phase 8 — Multi-system selection & hydronic process layout** (complete, pending Revit integration test)
System picker is now a checkbox dropdown (`MultiSelectDropDown`, in-house WPF) fed by `SystemSelectionSet` (Core, Revit-free) — the SystemType combobox only filters what is listed, the checked set persists across filter changes, single discipline at a time, "Check all listed"/"Clear" replace the removed `<All>` sentinel; electrical panels use the same control via `EnumeratePanelCatalogue`. `RevitSystemService.ExtractSystems(ids)` classifies roles once (`HydronicRoleClassifier`: HeatTransfer / Pump / Load from connector Direction + PipeSystemType, pump heuristic because `GetPumpSets()` is empty and `BaseEquipment` is null in the sample model), extracts each system with its own Revit line colour and merges (`GraphMerger` now unions `Classifications`, dedupes edges undirected, keeps roles). Extractors preserve loops via `TraversalState` closing edges (`Metadata["Closing"]`); root prefers the HeatTransfer element. New `LayoutDirection.ProcessLoop` (Sugiyama + MSAGL layer constraints: sources first column/top, pumps grouped next, loads last, rectilinear edges) auto-selected for SupplyHydronic/ReturnHydronic/OtherPipe graphs when `DisciplineSettings.AutoProcessLayout` (default on, exposed in the settings flyout). Role-aware symbols via `NodeSymbolCatalog.GetRoleOverride`. Live-verified through `rvtharness reload-run extract-system` on the MEP TechDemo model (CHWS 1: 66 edges incl. 1 closing edge, chillers HeatTransfer, inline pumps Pump, AHU Load); pane UI live-confirmed 2026-09-03 after redeploy (CHWS 1 + CHWR 4 render as one loop, chillers top-left, pumps top-right) — remaining checklist items in `docs\PROJECT-STATUS.md` item 1. Recon record: `docs\recon\hydronic-sample-model-2026-09-03.md`; read-only query snippets: `tools\rvtharness-snippets\`. 162 unit tests pass.

**Phase 9 — Loop-aware pump columns** (complete, live-verified 2026-09-07)
`LoopAnalysis` (`src/SbPlus.Core/Layout/LoopAnalysis.cs`) groups pumps into ordered process stages from multi-source BFS hop distances to the nearest HeatTransfer and Load nodes (process position, single-linkage split at tolerance 0.2, never reads `Metadata["Closing"]`); `ProcessLoopLayout` emits one pinned MSAGL column per stage ordered with `AddUpDownConstraint`, and with <=1 stage emits exactly the previous constraints so single-loop plants render unchanged; proven by archetype fixtures (headered parallel pumps, primary/secondary with decoupler, VPF with end bypass, three stages in series); base case CHWS 1 + CHWR 4 confirmed unchanged in the pane. 176 unit tests pass.

**Component symbols, snapping and run-in** (complete, pending Revit integration test)
`src/SbPlus.Core/Symbols/`: `SymbolResolver` picks a `SymbolKind` per node (user `ComponentRules`, then part type / family name / role; mechanical equipment that matches nothing gets `Equipment`; a category shape override only shapes nodes without a symbol, and a rule with the symbol `Plain` takes a symbol away); `SymbolLibrary` holds the glyphs as M/L/A/Z path data readable by both SVG and WPF, with connection points; `SymbolComposer.Attach` puts a `SymbolPlacement` on `Node.UserData`; `SchematicLayoutEngine` runs the MSAGL layout, turns symbols to face their neighbours and routes every line orthogonally between connection points with a straight run-in. The pane then sets `GraphViewer.NeedToCalculateLayout = false` and draws symbols through `RegisterLabelCreator` (`SymbolVisual`). `DisciplineSettings.UseComponentSymbols` (default on) = false restores the viewer's own layout. A straight run keeps opposite connection points and its branch gets the stem (`LineEnd.StraightOnTo`); the riser drawing turns tees to its drawn lines (`RiserEngine.TurnToLines`). Glyphs are read per node, so a glyph may be computed for one node. Directional symbols follow `SysEdge.Metadata["FlowReversed"]`. Duct fittings have their own kinds (`DuctElbow`, `DuctCap`, `Takeoff`, ...) without the piping flange ticks. `ComponentMetadata` stamps `WideConnector` so that transitions and takeoffs (`GlyphPort.Wide`) face the right way. Extractors stamp `Family` and `PartType` metadata, and `TypeImageFile` (type image copied to a temp PNG, since drawing happens outside the API context). User symbols: `SymbolCatalog.Load(folder)` reads `*.json` symbol files (`SymbolFile`, format in `docs/symbol-files.md`; default folder `%APPDATA%\SystemBrowserPlus\symbols`, setting `UserSettings.SymbolFolder`), so symbols are referred to by NAME (string), not `SymbolKind`; `SettingsStore.Symbols` holds the catalog and reloads on Apply. `GlyphAssembly.Combine` builds one glyph from pieces (switchboards). Text slots in glyphs are filled by `SymbolPlacement.UpdateTexts` and join the parameter polling. Live checklist: `docs\PROJECT-STATUS.md` item 20.
Edge ports: a symbol file's ports take one line each (`SymbolGlyph.OneLinePerPort`), can sit inside the symbol and can be limited to a system; other lines stop at the drawn outline (`GlyphOutline`). `FamilyLinks` (`families.links` in the symbol folder) ties Revit connector ids to ports per family or type, and wins over component rules. The riser leads lines around equipment to its ports with `PortDetour`. Default colours of custom symbols come from Object Styles (`ComponentMetadata`). Live checklist: item 34.
Symbol window: a modal ribbon command. `SymbolSession` (`src/SbPlus.Core/Symbols/Editing/`) holds all state and rules, `IFamilySource` supplies families, and the window only shows them: `docs/design/symbol-window.md`. Users start from the family, not from the symbol library. 96 drawing units are 1 inch on paper (`PaperLength`), also for To Sheet. Live checklists: items 35 and 36.

**Symbols inside families** (experimental, setting `UseFamilySymbols`, off by default; built, never tried in Revit)
A family carries its symbol as JSON in a hidden type parameter: "Save to family" in the Symbol Editor writes it (`FamilySource.Embed`), extraction reads it, and `SymbolCatalog.WithEmbedded` puts it before the user's symbols. The parameter's id is a trial one. `EmbeddedSymbol`/`EmbeddedSymbolChecker` in `src/SbPlus.Core/Symbols/`; design and the evaluation steps: `docs/design/family-symbols.md`.

**Phase 10 — Compact layout (P&ID conductor abstraction)** (complete; pane render live-confirmed 2026-09-07, selection-sync bullets pending)
Per-discipline setting `DisciplineSettings.CompactLayout` (default off, settings.json key `compactLayout`, flyout checkbox "Compact layout" under "Auto process layout for hydronic systems"). Core transform `src/SbPlus.Core/Layout/GraphCompactor.cs` `Compact(SystemGraph)` collapses degree-2 `Segment`/`InlineComponent` chains with `Role == None` (never the root) into a single edge carrying the folded nodes as `SysEdge.InlineComponents`, `Metadata["Compact"]=true`, `Closing` propagated, Logical wins; parallel runs between the same anchor pair (including a direct anchor-anchor edge) merge with `Metadata["ParallelRuns"]` set to the run count, order-independent; anchorless cycles are left untouched; a graph with nothing collapsible is returned unchanged, and compaction is idempotent. `LayoutSelector`/`ProcessLoopLayout`/`LoopAnalysis` run on the compacted graph unmodified (hop distances count branch points, so pump staging can legitimately differ from non-compact mode); chain-padded archetype tests prove all four Phase 9 archetypes compact back to identical staging. `MsaglGraphAdapter.IsCriticalPathEdge` also flags an edge when any inline component's ElementId is on the critical path. `SystemBrowserViewModel` keeps the raw graph in `_sourceGraph` and derives the display graph in `RefreshDisplayGraph`, which now rebuilds `ElementIdMap` on every settings change (previously never rebuilt — a latent bug fixed as part of this work); edge lookups go through `FindEdgeUndirected`; clicking a compact edge selects every folded element in Revit; category/parameter lists still read the raw graph so folded categories stay listed; compact tooltip reads "Run: N elements". `SystemBrowserPane.xaml.cs` node and edge highlighting now call `GraphViewer.Invalidate(IViewerObject)` over `GraphViewer.Entities` instead of the parameterless (no-op) `Invalidate()` — Model→Graph node highlighting was almost certainly dead since Phase 3 and is repaired here, pending live confirmation. `ExtractSystemCommand`/`ExtractDuctCommand` diagnostics gained a `=== COMPACT SUMMARY ===` section (before/after counts, folded elements, run-length histogram). 209 unit tests pass; a fresh-context verifier pass first REFUTED the increment (a pass-through edge after a parallel chain was not merged, order-dependent), which was then fixed and re-probed. Pane render and junction sizing live-confirmed by the user 2026-09-07; selection-sync, critical-path and rvtharness COMPACT SUMMARY bullets of PROJECT-STATUS item 15 still to confirm. Follow-up "symbol-only junctions" fix landed on the same branch: `NodeSymbolCatalog` marks `NodeKind.Junction` symbol-only (`NodeSymbolConfig.SymbolOnly`, `LabelMargin` 4→2), `EffectiveConfigResolver` ignores category label overrides for symbol-only kinds (shape/colour overrides still apply), and `MsaglGraphAdapter` sets `graph.Attr.MinNodeWidth/MinNodeHeight = 3` so label-less diamond junctions render ≈8×8 instead of the WPF viewer's clamped 27×18 default.

**Phase 11 — Flow arrows** (complete, pending Revit integration test)
Edge orientation is a layout concern and never means flow. Real direction lives in `SysEdge.Metadata["FlowReversed"]`, read and written only through `EdgeFlow` (absent = unknown, never assume forward). Sources: `FlowReader` (Revit connector directions), then `FlowInference` (continuity, never guesses). `FlowArrows` puts one arrow per run in the middle of its line in every discipline and layout (MSAGL's own arrowheads are off); no arrow when unknown, circuits point to what they feed. Every line is drawn at `MsaglGraphAdapter.LineWidth`; colour alone marks the critical path. Live checklist: `docs\PROJECT-STATUS.md` item 8. 226 unit tests pass.

**Riser layout** (complete, pending Revit integration test)
Default drawing for hydronic systems, by floor: plant bottom left, supply and return risers side by side, headers in their installed order, fed loops growing right from the linking equipment. `src/SbPlus.Core/Riser/`; rules and design in `docs/riser-layout.md`, which wins over the general style guide. `LayoutDirection.Riser` is picked by `LayoutSelector` when `AutoProcessLayout`, `RiserLayout` and `UseComponentSymbols` are on; `RiserLayout = false` restores ProcessLoop. The view model always compacts the graph for it. Extractor facts use the keys in `PipeData`. Every tee keeps its shape (run straight, branch square): `JunctionRun` decides which lines are the run, `RiserLayout` and `TeeShape` draw it. Floor lines, crossings and sizes live in `RiserDiagram` (`graph.UserData`), drawn by `RiserOverlay` and `RiserSvg`. Live checklist: `docs\PROJECT-STATUS.md` item 23.
Plumbing, vent and fire protection systems have their own riser drawing (`LayoutDirection.PlumbingRiser`): straight pipe along each floor, square branches, vertical risers, starting at the drain outlet or supply source (`SystemStart`): `docs/design/plumbing-riser-layout.md`, live checklist item 25.
Both drawings by floor always fold pipe and two-ended fittings (`LayoutSelector.Fold`, the only place that decides folding). A fitting stays visible when the user gave it a symbol or it is on the list `DisciplineSettings.ShownFittings` (traps, cleanouts and unions by default); `ShownFittings.Mark` puts that on the graph so that lines end there in Edit and Inspect too. Live checklist item 36. In every discipline the pane opens at a readable size around the root (`StartView`), "Fit" shows everything, and a component nothing is known about is a labelled box (`SymbolKind.Plain`), never another component's symbol.
Electrical graphs are drawn as a one-line arranged by circuit number (`LayoutDirection.ElectricalOneLine`), each board with its main, bus and one breaker per circuit (`Switchboard`): `docs/design/electrical-one-line-layout.md`, live checklist item 26.

**Duct layout** (complete, pending Revit integration test)
Duct systems keep the straight duct in line at every junction and turn branches off square, to their side in plan. `RunTree` decides straight or branch (shared with the plumbing riser), `DuctTreeLayout` places; rules in `docs/design/duct-layout.md`. Revit gives a tap connector the direction of its duct, so a branch is known by the tap's connector id (`TapConnectorKey`), never by direction. `DisciplineSettings.StraightDucts = false` restores the ordinary layout. Live checklist: `docs\PROJECT-STATUS.md` item 27.

## Current Objectives (as of 2026-09-07)

1. **Finish the Compact layout live checklist.** Live-confirmed render; remaining item-15 bullets (selection-sync, critical path, rvtharness COMPACT SUMMARY) still to confirm on `feat/compact-layout` (209 tests). See `docs\PROJECT-STATUS.md` item 15.
2. **Finish the Phase 8 live UI checklist.** Extraction/layout are live-verified via `rvtharness` and the pane's headline behaviour (merged supply+return loop, ProcessLoop orientation) was confirmed in Revit on 2026-09-03; the remaining items (re-entrancy under rapid toggles, filter persistence header, electrical switch, settings persistence, dropdown feel) are listed as `docs\PROJECT-STATUS.md` item 1.
3. **Clear the Revit-integration-test backlog.** Phases 3-7 are each marked "complete, pending Revit integration test" above and have not been re-verified since their respective commits; none has a known regression, this is unpaid verification debt, not a bug list.

## Open Items

The authoritative, task-level list (discrete changes, files, verification, external references) is
`docs\PROJECT-STATUS.md` — update it first and keep this summary in sync.

1. **Verify Phase 8 pane UI in live Revit.** Open the dockable pane in Revit 2025 against the MEP TechDemo model (or another), select CHWS 1 + CHWR 4 via the checkbox picker, and confirm: checked-set persists across `SystemType` filter changes, "Check all listed"/"Clear" behave, and `LayoutDirection.ProcessLoop` renders the merged multi-system graph correctly. Files: `src/SbPlus.Revit/UI/Controls/MultiSelectDropDown.xaml(.cs)`, `src/SbPlus.Revit/UI/SystemBrowserViewModel.cs`, `src/SbPlus.Revit/UI/SystemSelectionItemViewModel.cs`, `src/SbPlus.Core/Layout/ProcessLoopLayout.cs`. Last touched by commit `74687d9`.
2. **Orientation-label naming may not match on-screen output.** The untransformed Sugiyama layout stacks layers along geometry Y, so `LayoutDirection.SugiyamaLeftToRight`/`SugiyamaTopToBottom` (`src/SbPlus.Core/Settings/LayoutDirection.cs`, consumed by `src/SbPlus.Core/Layout/MsaglGraphAdapter.cs`) may be swapped relative to their names. `ProcessLoop`'s own `Rotation(+π/2)` was confirmed correct live 2026-09-03 (heat-transfer equipment top-left, pumps top-right), but the plain Sugiyama LR/TB modes (used by duct/electrical layouts) haven't been rechecked since. Action: open a duct or electrical system in the pane, compare rendered direction to the enum name, rename if inverted.
3. **Linked-model elements: in or out of scope for traversal?** Open since project-plan §1.3 (`systembrowser-plus-project-plan.md`). No extractor currently walks `RevitLinkInstance` connectors — `src/SbPlus.Revit/Extraction/PipingExtractor.cs` and `ElectricalExtractor.cs` only traverse the host document's `ConnectorManager`. Needs a product decision before scoping any implementation.
4. **Export destination: files only, or generate a native Revit drafting view?** Phase 7 shipped PNG/SVG file export and an image-based "To Sheet" placement (`ImageType.Create`/`ImageInstance.Create`, in `src/SbPlus.Revit/Sync/`), but not the drafting-view/detail-line generator floated as a stretch goal in `systembrowser-plus-project-plan.md` §3 Phase 6. Decide whether that stretch goal is still wanted or the shipped image export is sufficient.
5. **Compact layout live checklist.** On CHWS 1 + CHWR 4: toggle Compact layout → Apply → status line shows "(compact; N elements)", chillers/pumps/AHU/tees remain, ProcessLoop orientation intact, clicking a compact edge selects the whole run in Revit, selecting a pipe in Revit highlights the folded edge, critical path still colours runs; repeat on a duct system with Sugiyama LR/TB; also run `rvtharness reload-run extract-system` (gate open) and read `=== COMPACT SUMMARY ===`. Full detail: `docs\PROJECT-STATUS.md` item 15.
6. **Product decision — dead-end pipe stubs in compact mode.** They stay as bare `Segment` nodes today; decide hide, keep, or fold into the anchor. `docs\PROJECT-STATUS.md` item 16.
7. **"Pipes"/"Pipe Fittings" category overrides are inert in compact mode** (no such nodes remain once folded) — consider a UI hint or applying the override to edge styling instead. `docs\PROJECT-STATUS.md` item 17.

**External resources:**
- RvtDevHarness — sibling repo `C:\Users\mattycakes\source\repos\vibe-coding\RvtDevHarness`; usage: `~/.claude/skills/rvtharness/SKILL.md`; design doc: `~/.claude/docs/revit-hot-reload-design.md`.
- Recon record: `docs/recon/hydronic-sample-model-2026-09-03.md`; read-only query snippets: `tools/rvtharness-snippets/*.cs`.
- GitHub repo: https://github.com/chartreuseUNICORN/SystemBrowserPlus (no open issues/PRs as of 2026-09-07).
- MSAGL (NuGet): `AutomaticGraphLayout`, `AutomaticGraphLayout.Drawing`, `AutomaticGraphLayout.WpfGraphControl` — see `.claude/skills/msagl-usage.md`.
- Nice3point Revit API NuGet packages (`Nice3point.Revit.Api.*`, `Nice3point.Revit.Toolkit`) for Revit-free CI builds.

## Solution Structure

```
SystemBrowserPlus.sln
├── src/
│   ├── SbPlus.Core/            # Pure .NET — graph model, layout, selection, serialization
│   ├── SbPlus.Revit/           # Add-in — app, extraction, sync, UI
│   └── SbPlus.Export/          # placeholder, no sources yet — export lives in the VM/pane
├── tests/
│   ├── SbPlus.Core.Tests/      # xUnit
│   └── fixtures/               # Sample .rvt + expected-graph JSON
├── deploy/                     # .addin manifest, installer
├── tools/rvtharness-snippets/  # Read-only rvtharness query snippets
├── docs/recon/                 # Live-Revit recon records
└── .claude/                    # Agents, skills, this file
```

## Build & Test

```powershell
dotnet build SystemBrowserPlus.sln
dotnet test tests/SbPlus.Core.Tests/
# while Revit is open: dotnet build SystemBrowserPlus.sln -p:SkipAddinDeploy=true  (skips the post-build deploy copy that MSB3021s on the loaded DLL)
```

Live loop against open Revit: `rvtharness` (repo `..\RvtDevHarness`; `hotreload.json` here) — `reload-run extract-system` hot-loads the extractor and writes `%APPDATA%\SystemBrowserPlus\logs\Extract_summary_*.txt`; it extracts the *selected* element's system when the Revit selection is non-empty (`ExtractSystemCommand.ResolveSystems`), otherwise it sweeps every `PipingSystem` whose network has >= 20 elements — press Esc in Revit first for the full sweep; `query --file tools\rvtharness-snippets\<name>.cs --using Autodesk.Revit.DB.Plumbing` for read-only model probes.

Targets: `net48` (Revit 2024) and `net8.0-windows` (Revit 2025 and 2026). `SbPlus.Core` and its tests build for `net48` and `net8.0`. The configuration picks the year: `Debug.R24`, `Debug.R25`, `Debug.R26`, and the same for `Release`. Needs the .NET 10 SDK, for C# 14. Uses Nice3point Revit API NuGet packages for CI builds without local Revit.

Rules for the two targets (details: `.claude/skills/build-deploy-debug.md`):
- Write numbers that go into a drawing, a file or a comparison with `NumberText`, and MSAGL's SVG with `GraphSvg`. .NET Framework rounds doubles to 15 digits.
- Library members that .NET Framework lacks go into `src/SbPlus.Core/Compatibility/`, so callers stay the same.
- Put `#if REVIT2026_OR_GREATER` only where the Revit API differs.
- Do not use `Nice3point.Revit.Toolkit` or `.Extensions` in code that 2024 compiles.

## Agents (`.claude/agents/`)

| Agent | Scope |
|---|---|
| `revit-api-engineer` | All RevitAPI-touching code: extractors, external events, pane registration, doc events |
| `graph-core-engineer` | `SbPlus.Core`: domain model, traversal, parameterization, serialization. No Revit refs. |
| `wpf-ui-engineer` | Dockable pane, MSAGL hosting, custom renderer, MVVM, property panel |
| `test-engineer` | xUnit suites, fixture catalog, snapshot tests, phase acceptance |
| `build-release-engineer` | csproj, CI, .addin manifests, deploy, installer |
| `code-reviewer` | Read-only diff review: API-context safety, Core purity, disposal, naming |
| `docs-writer` | README, user guide, CHANGELOG, App Store listing |

## Skills (`.claude/skills/`)

| Skill | Contents |
|---|---|
| `revit-addin-conventions` | Add-in anatomy, lifecycle, ribbon, DockablePane, transactions, ExternalEvent patterns |
| `revit-mep-domain` | System enumeration, connector walk, run flattening, inline-t computation, per-discipline API |
| `msagl-usage` | Packages, graph building, layout settings, edge routing, custom rendering, SVG output |
| `schematic-style` | Visual language: solid/dashed, symbol map, inline placement, labels, color-by legend |
| `build-deploy-debug` | Build commands, post-build copy, debug launch, journal forensics, CI, version pinning |
| `test-fixtures` | Fixture catalog, snapshot schema, adding fixtures, phase acceptance criteria |
