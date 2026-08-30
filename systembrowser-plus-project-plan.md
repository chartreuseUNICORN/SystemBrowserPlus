# SystemBrowser+ — Project Plan

A Revit add-in extending the built-in System Browser with a schematic graph viewer (MSAGL) in a dockable pane, bidirectional model selection, exposed system data, and export.

---

## 1. Brief Review

### 1.1 What the brief gets right
- **Real gap.** The stock System Browser is a flat tree: no topology, no inline components in order, no visibility into connector-level data, no export. Engineers routinely rebuild this mentally or in Visio/AutoCAD. A schematic view with live selection sync is a genuinely differentiated feature.
- **Sound core insight on data availability.** The split between *modeled connectivity* (traverse the connector network, order is knowable, inline positions are parameterizable) and *logical membership only* (system/circuit assignment without modeled runs → fall back to tree) is the correct architectural fork and should be a first-class concept in the domain model, not a special case.
- **Right prototyping strategy.** Point-nodes first, P&ID/one-line fidelity later, is the correct sequencing — layout and interaction risk retire early, symbology is additive.

### 1.2 Clarifications and corrections
| Item | Note |
|---|---|
| **"MSGAL"** | Assumed to mean **MSAGL** (Microsoft Automatic Graph Layout). Confirmed available on NuGet: `AutomaticGraphLayout` (layout engine), `AutomaticGraphLayout.Drawing`, `AutomaticGraphLayout.WpfGraphControl` (WPF viewer). The WPF control is thinly maintained; see risk R1. |
| **Target Revit versions** | Revit 2025/2026 are .NET 8 (Autodesk is migrating them to .NET 10); Revit 2024 and earlier are .NET Framework 4.8. Decision needed: 2025+ only (recommended for v1 — one runtime, SDK-style project, simpler) vs. multi-target (`net48;net8.0-windows`). |
| **Discipline scope** | "Systems" means different APIs per discipline: `PipingSystem`/`MechanicalSystem` (connector traversal), `ElectricalSystem` (circuit membership + optional circuit path; conduit is *not* part of the circuit object), cable tray/conduit (connectivity only, no system object). Recommend v1 order: **piping → duct → electrical one-line**, with the extractor layer designed per-discipline behind one interface. |
| **Selection sync direction** | Brief specifies graph→model. Model→graph (highlight graph node when user picks in canvas) is cheap once the ID map exists and is expected behavior — plan includes both. |
| **Export formats** | Unspecified. Plan assumes PNG + SVG + JSON-graph in v1 (MSAGL supports SVG writing; JSON enables downstream tooling), DWG/drafting-view export as a stretch phase. |
| **Unmodeled distribution rendering** | Brief says solid line = modeled. Implied complement: **dashed line = logical association only**. Adopted as convention. |

### 1.3 Open questions for the product owner (answer before Phase 1 closes)
1. Minimum Revit version to support? (Drives runtime targeting and whether we take a multi-target build.)
2. Discipline priority order for v1 — is piping/hydronic the flagship, or electrical one-lines?
3. Should the pane show one system at a time, or multi-system overlay (e.g., supply + return of the same loop)?
4. Are linked-model elements in scope for traversal, or host model only for v1?
5. Export destination: image/vector files only, or is "generate a Revit drafting view" a v1 requirement?

---

## 2. Architecture

```
SystemBrowserPlus.sln
├── src/
│   ├── SbPlus.Core/            # Pure .NET class lib. NO Revit references.
│   │   ├── Model/              # SystemGraph, SysNode, SysEdge, EdgeKind (Modeled|Logical),
│   │   │                       #   NodeKind (Equipment|InlineComponent|Terminal|Junction|Interface)
│   │   ├── Layout/             # Layout policies, MSAGL adapters (graph → MSAGL Graph)
│   │   └── Serialization/      # JSON graph schema (also the test-snapshot format)
│   ├── SbPlus.Revit/           # Revit add-in assembly
│   │   ├── App/                # IExternalApplication, ribbon, DockablePane registration
│   │   ├── Extraction/         # ISystemExtractor + PipingExtractor, DuctExtractor,
│   │   │                       #   ElectricalExtractor (connector walk, path parameterization)
│   │   ├── Sync/               # ExternalEvent handlers, selection bridge, doc event listeners
│   │   └── UI/                 # WPF dockable pane, MSAGL viewer host, property panel
│   └── SbPlus.Export/          # SVG/PNG/JSON writers (Core-only deps where possible)
├── tests/
│   ├── SbPlus.Core.Tests/      # xUnit: graph building, ordering, parameterization math
│   └── fixtures/               # Sample .rvt files + expected-graph JSON snapshots
├── deploy/                     # .addin manifest, post-build copy, installer script
└── .claude/                    # CLAUDE.md, agents/, skills/  (section 5)
```

**Key architectural rules**
- `SbPlus.Core` never references RevitAPI.dll. All graph logic, ordering, and layout prep is unit-testable without Revit. Extractors translate Revit → Core model and are the *only* Revit-coupled data code.
- The dockable pane is modeless: **every** model read/write from UI goes through `ExternalEvent` handlers. No direct API calls from WPF event handlers.
- Node/edge ↔ `ElementId` mapping lives in one bidirectional index owned by the Sync layer.
- MSAGL is consumed in two tiers: (a) prototype uses `WpfGraphControl` wholesale; (b) refinement keeps MSAGL as the **layout engine only** and renders on our own WPF canvas (symbols, line styles, hit-testing, export fidelity). The Core→MSAGL adapter is written so the renderer can be swapped without touching extraction.

**Extraction semantics (the heart of the product)**
- *Modeled runs:* walk `ConnectorManager` connectors from source equipment; each pipe/duct/conduit run becomes an edge (solid). Multi-segment runs (segments + fittings) are flattened into a **polyline path**; inline components (valves, dampers, instruments) found on the path get a **normalized parameter t ∈ [0,1]** = (distance along path to component) / (total path length). The renderer places the inline node at t along the schematic edge.
- *Logical-only:* if `MEPSystem.Elements` (or circuit membership) contains elements not reachable by connector walk, emit dashed edges from the system tree structure (base equipment → branch members), ordered by name/mark since physical order is indeterminate.
- *Electrical:* panel → circuits → devices as a distribution tree; use circuit path when available for ordering hints; conduit runs, when modeled and traceable, upgrade edges to solid.

---

## 3. Phased Plan

Each phase ends with a demo-able build and written acceptance criteria. Phases 1 and 2 can run partially in parallel (different agents, Core vs UI).

### Phase 0 — Scaffold & Harness (foundation)
- Solution + projects per architecture; SDK-style csproj targeting `net8.0-windows` (add `net48` only if multi-version support is confirmed). Use the Nice3point Revit API NuGet packages so CI builds without a local Revit install.
- `.addin` manifest, post-build copy to `%AppData%\Autodesk\Revit\Addins\<ver>`, debug profile launching Revit.
- Ribbon button toggling an empty registered dockable pane.
- CI: build + Core tests on push. `.claude/` harness committed (section 5).
- **Accept:** clean clone → one command builds; pane opens in Revit; CI green.

### Phase 1 — Core Graph Model & Extraction
- `SystemGraph` domain model incl. `EdgeKind.Modeled/Logical`, inline-component `t` parameter, node kinds, per-element metadata bag.
- `PipingExtractor` (first discipline): connector walk, cycle-safe traversal (process loops are cyclic — this is a graph, not a tree), path flattening, inline `t` computation, logical fallback.
- JSON serialization of graphs; snapshot tests against fixture models (small: pump + 2 valves + coil loop; medium: multi-branch; degenerate: unconnected assigned elements).
- **Accept:** fixture RVTs produce expected-graph JSON snapshots in unit tests; cycles and disconnected members handled without crash.

### Phase 2 — Viewer Prototype (point nodes)
- Host MSAGL `WpfGraphControl` in the dockable pane; render active graph with circle/box nodes labeled by name/mark.
- System picker (list of systems in doc, filter by discipline), refresh button, pan/zoom.
- Solid vs dashed edge styling per `EdgeKind`.
- **Accept:** pick any piping system in a real project model → correct graph appears in < 2 s for ≤ 300-element systems.

### Phase 3 — Interaction & Selection Sync
- Graph→model: node/edge click → `Selection.SetElementIds` via ExternalEvent; double-click → zoom/show element.
- Model→graph: poll selection on Idling (or SelectionChanged where available) → highlight corresponding graph items.
- Hover tooltip: key parameters (size, flow, system, level). Context menu: select in model, isolate in view, expand/collapse branch.
- Document event handling: doc closed/switched → clear or rebind pane; element deleted → stale-graph badge + refresh prompt.
- **Accept:** round-trip selection works both directions; no API-context exceptions under rapid clicking; pane survives doc switch.

### Phase 4 — Schematic Refinement (P&ID / one-line fidelity)
- Replace stock node rendering with **symbol glyphs** per category (pump, valve, instrument bubble, coil, panelboard, breaker, receptacle…), extensible symbol map.
- Rectilinear/orthogonal edge routing; layered (Sugiyama) layout for distribution trees; loop-aware layout for process systems (aspect-ratio settings, source-anchored ranking).
- Inline components rendered **at parameter t** along their edge; branch take-offs ordered by upstream position.
- Likely milestone to swap `WpfGraphControl` → MSAGL-layout + custom WPF renderer (see R1).
- **Accept:** side-by-side of a reference hydronic loop vs. its generated schematic is judged "readable as a P&ID sketch" by a target engineer; electrical panel renders as a recognizable one-line/tree.

### Phase 5 — Data Exposure & Filtering
- Dockable property panel for selected graph item: instance + type params, system calculated values (flow, pressure drop, connected load), connector data usually hidden from users.
- Search/filter within graph; color-by (size, system type, level, parameter value) with legend.
- **Accept:** an engineer can answer "what's the flow at this valve and what size is the branch" without leaving the pane.

### Phase 6 — Export
- PNG (render target bitmap) and SVG (MSAGL SVG writer or custom writer from our renderer) with styles preserved; JSON graph export (already exists from Phase 1 — expose in UI).
- Stretch: DXF writer or generation of a Revit **drafting view** with detail lines/annotation from the layout.
- **Accept:** exported SVG opens in Inkscape/browser matching on-screen schematic; JSON round-trips through Core deserializer.

### Phase 7 — Hardening, Performance, Packaging
- Large-system profiling (1k+ elements): incremental layout, virtualization of labels, background extraction with progress.
- Additional disciplines to parity per §1.2 priority answer; multi-version build if confirmed.
- Installer (MSI or bundle), versioning, user guide, App Store submission checklist.
- **Accept:** 1k-element system renders < 5 s; installer clean-installs on a fresh machine; docs complete.

### Risk register
| # | Risk | Mitigation |
|---|---|---|
| R1 | MSAGL WPF control is old/thinly maintained (net6-era build); styling & export limits | Architecture isolates it; plan assumes migration to "MSAGL layout engine + own renderer" in Phase 4. Prototype cheaply first. |
| R2 | Revit API context/threading from modeless pane | ExternalEvent-only rule from Phase 0; sync layer owns all API access; reviewer agent enforces. |
| R3 | Electrical connectivity is logical, not topological | Treated as designed behavior (dashed/logical tree), not a bug; circuit path used as ordering hint. |
| R4 | .NET target churn (Autodesk migrating 2025/26 to .NET 10) | SDK-style project, no runtime-fragile deps, pin per Autodesk guidance; re-test on preview builds. |
| R5 | Cyclic process loops break naive tree code | Core model is a graph from day one; cycle tests in Phase 1 fixtures. |
| R6 | Layout quality never reaches "real P&ID" | Phase 4 acceptance is "readable schematic," not drafting-grade; export to editable SVG/DXF is the escape valve. |

---

## 4. Claude Code Agent Profiles (`.claude/agents/`)

| Agent | Role | Tools | Notes |
|---|---|---|---|
| `revit-api-engineer` | All code touching RevitAPI/RevitAPIUI: extractors, external events, dockable pane registration, doc events | Read, Edit, Bash | System prompt encodes: transaction discipline, ExternalEvent-only rule, connector traversal recipes, per-discipline API quirks, "never call API from WPF thread." |
| `graph-core-engineer` | `SbPlus.Core`: domain model, traversal/ordering algorithms, parameterization math, serialization | Read, Edit, Bash | Forbidden from adding Revit references. Owns snapshot-test schema. TDD-first. |
| `wpf-ui-engineer` | Dockable pane XAML, MSAGL hosting, custom renderer (Phase 4), symbol glyphs, property panel | Read, Edit, Bash | Knows MSAGL packages/settings; MVVM; no business logic in code-behind; talks to Revit only via the Sync layer's interfaces. |
| `test-engineer` | xUnit suites, fixture RVT catalog + expected-graph snapshots, Revit smoke-test scripts (journal/RevitTestFramework) | Read, Edit, Bash | Gatekeeper for phase acceptance criteria; maintains `tests/fixtures/README` describing each model. |
| `build-release-engineer` | csproj/multi-targeting, CI, .addin manifests, post-build deploy, installer | Read, Edit, Bash | Owns R4 (runtime churn); keeps CI Revit-free via Nice3point API packages. |
| `code-reviewer` | Reviews diffs against conventions: API-context safety, Core purity, disposal of Revit objects, naming | Read only | Runs at end of each task; blocks merge on ExternalEvent violations and Core→Revit references. |
| `docs-writer` | README, user guide with screenshots, CHANGELOG, App Store listing copy | Read, Edit | Engaged from Phase 2 onward so docs track features. |

Orchestration: main Claude Code session acts as tech lead — decomposes phase tasks, dispatches to agents, requires `test-engineer` + `code-reviewer` sign-off per task. Phases 1 (graph-core) and 2 (wpf-ui against a mocked graph) run concurrently.

## 5. Harness Skills (`.claude/skills/`)

| Skill | Contents |
|---|---|
| `revit-addin-conventions` | Add-in anatomy: `.addin` manifest fields, load paths per version, `IExternalApplication` lifecycle, ribbon setup, DockablePane registration timing (must register at startup), transaction/subtransaction rules, `ExternalEvent` + handler pattern with code template, Idling-event etiquette. |
| `revit-mep-domain` | Recipes: enumerate systems per discipline; connector walk with visited-set (cycle-safe); classify connectors (End/Curve/Logical); flatten a run into a polyline and compute inline-component `t`; `ElectricalSystem`/circuit-path notes; category → NodeKind mapping table; known API gotchas (elements in system but connector-orphaned, insulation/lining elements to skip). |
| `msagl-usage` | Package matrix (`AutomaticGraphLayout`, `.Drawing`, `.WpfGraphControl`); building a `Graph`; `SugiyamaLayoutSettings` vs MDS; rectilinear edge routing settings; custom node boundary curves for glyphs; using layout-only mode with your own renderer; SVG output paths. |
| `schematic-style` | The product's visual language: solid = modeled, dashed = logical; symbol map (category → glyph) with SVG sources; inline placement at `t`; label rules; color-by legend spec. Keeps all agents rendering consistently. |
| `build-deploy-debug` | One-command build; where the post-build copy goes; launching Revit under debugger; reading journal files for crash forensics; Revit-free CI via API stub packages; version-pinning guidance while Autodesk migrates runtimes. |
| `test-fixtures` | Catalog of fixture RVTs (what each contains, what it exercises), snapshot JSON schema, how to add a fixture + regenerate snapshots, definition of done per phase (mirrors §3 acceptance criteria). |

**`CLAUDE.md` (project root) should carry:** the two architectural invariants (Core purity, ExternalEvent-only), current phase + open questions from §1.3, build/test commands, and pointers to the skills above.

---

## 6. Suggested Immediate Next Steps
1. Answer §1.3 questions (10 minutes, unblocks targeting + discipline order).
2. `claude` in a fresh repo → execute Phase 0 with `build-release-engineer` + `revit-api-engineer`.
3. In parallel, have `test-engineer` start the fixture-model catalog spec — fixtures are the long pole for Phase 1 acceptance.
