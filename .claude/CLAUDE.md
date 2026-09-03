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
Per-discipline settings with category-level overrides. Settings model in SbPlus.Core (pure .NET): `UserSettings`, `DisciplineSettings`, `CategorySymbolConfig`, `EffectiveConfigResolver`. Layout direction (Sugiyama LR/TB) configurable per discipline. Symbol shape (Box, RoundedBox, Ellipse) configurable per category. Label and inspect format strings (`{placeholder}` patterns) editable per category. Dark mode: `ThemeService` wraps `UIThemeManager.CurrentTheme` + `ThemeChanged` event; Light/Dark ResourceDictionary swap. Settings persisted to `%APPDATA%\SystemBrowserPlus\settings.json`. Gear icon (top-right) opens right-side flyout panel with color scheme picker, layout direction, and per-category overrides (shape, label pattern, inspect pattern). Live apply-on-change. 65 unit tests pass.

**Phase 7 — Graph Capture & Export** (complete, pending Revit integration test)
Save graph as PNG (WPF `RenderTargetBitmap` on GraphPanel, 2x DPI) or SVG (`SvgGraphWriter`). "Save" button opens `SaveFileDialog` with PNG/SVG filter. "To Sheet" button captures PNG to temp file and inserts on the active `ViewSheet` via `ImageType.Create` + `ImageInstance.Create` in an ExternalEvent transaction. Both buttons docked right in toolbar. 65 unit tests pass (no Core changes).

Open questions from plan §1.3:
1. Minimum Revit version? → 2025 (net8.0-windows)
2. Linked-model elements in scope?
3. Export: files only, or Revit drafting view generation?

## Solution Structure

```
SystemBrowserPlus.sln
├── src/
│   ├── SbPlus.Core/            # Pure .NET — graph model, layout, serialization
│   ├── SbPlus.Revit/           # Add-in — app, extraction, sync, UI
│   └── SbPlus.Export/          # SVG/PNG/JSON writers
├── tests/
│   ├── SbPlus.Core.Tests/      # xUnit
│   └── fixtures/               # Sample .rvt + expected-graph JSON
├── deploy/                     # .addin manifest, installer
└── .claude/                    # Agents, skills, this file
```

## Build & Test

```powershell
dotnet build SystemBrowserPlus.sln
dotnet test tests/SbPlus.Core.Tests/
```

Target: `net8.0-windows` (Revit 2025+). Uses Nice3point Revit API NuGet packages for CI builds without local Revit.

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
