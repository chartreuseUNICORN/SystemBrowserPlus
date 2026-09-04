---
description: "MEP system traversal, connector walk recipes, and inline-component parameterization"
---

# Revit MEP Domain

## Enumerate Systems by Discipline

```csharp
// Piping
new FilteredElementCollector(doc).OfClass(typeof(PipingSystem)).Cast<PipingSystem>();

// Mechanical / Duct
new FilteredElementCollector(doc).OfClass(typeof(MechanicalSystem)).Cast<MechanicalSystem>();

// Electrical
new FilteredElementCollector(doc).OfClass(typeof(ElectricalSystem)).Cast<ElectricalSystem>();
```

## Connector Walk (Cycle-Safe)

```
1. Start from system's BaseEquipment (or any element in the system)
2. Get element's connectors:
   - FamilyInstance: element.MEPModel.ConnectorManager.Connectors
   - Pipe/Duct/Conduit: ((MEPCurve)element).ConnectorManager.Connectors
3. For each Connector:
   a. Check Domain matches (DomainPiping, DomainHvac, DomainElectrical)
   b. Check IsConnected == true
4. If connected: iterate connector.AllRefs
   - Each ref connector → ref.Owner is the connected element
5. Track visited ElementIds in a HashSet — process loops ARE cyclic
6. Build graph edges as you traverse
```

**Critical:** Always use a visited set. Hydronic/process loops are cyclic by design — naive tree traversal will infinite-loop.

## Connector Classification

| ConnectorType | Meaning |
|---|---|
| `End` | Endpoint connector (pipe/duct end, equipment port) |
| `Curve` | Along a run (midpoint of pipe/duct segment) |
| `Logical` | System membership only (no physical connection modeled) |

## Flatten a Run into a Polyline

Collect pipe/duct segments and fittings along a connected chain:

1. For `MEPCurve` elements (Pipe, Duct): `((LocationCurve)element.Location).Curve` gives start/end points
2. For fittings: `((LocationPoint)element.Location).Point` gives center point
3. Build ordered point list from connected sequence
4. Total run length = sum of segment lengths

## Inline-Component Parameter t

For components inline on a run (valves, dampers, instruments):

```
t = (distance from run start to component center) / (total run length)
```

- `t` is in `[0, 1]`
- Used by the renderer to place the component symbol along the schematic edge
- Compute distance by summing segment lengths from run start up to the component's position

## Electrical System Specifics

- **Panel → Circuits:** `ElectricalSystem` represents a circuit. `system.Elements` gives circuit members (devices).
- **Circuit path:** when modeled, provides ordering hints for device placement. Access via the circuit's path elements.
- **Conduit:** NOT part of the `ElectricalSystem` object model. Trace conduit connectivity separately via connector walk on conduit elements.
- **Distribution tree:** Panel → Circuits → Devices. Render as a hierarchical tree (Sugiyama layout).

## Category to NodeKind Mapping

Source of truth: `src\SbPlus.Revit\Extraction\NodeClassifier.cs`.

| Category | NodeKind |
|---|---|
| Mechanical Equipment, Plumbing Fixtures | `Equipment` |
| Sprinklers, Duct Terminal | `Terminal` |
| Pipe Accessory, Duct Accessory | `Apparatus` |
| Pipe Fitting, Duct Fitting with >=3 connected connectors | `Junction` |
| Pipe Fitting, Duct Fitting with <=2 connected connectors | `InlineComponent` |
| Pipe Curves, Duct Curves, Flex Duct Curves with >=3 connectors | `Junction` |
| Pipe Curves, Duct Curves, Flex Duct Curves with <=2 connectors | `Segment` |
| anything else | `Apparatus` |

To distinguish valve fittings from junction fittings: use connector count/arrangement (the rule
above), not `PartType`.

## Hydronic systems (verified live, Revit 2025, 2026-09-03)

Recon against `_MEP_TechDemo_R25_Matt.Clough` (14 `PipingSystem`s); full notes in
`docs\recon\hydronic-sample-model-2026-09-03.md`.

- **`MEPSystem.BaseEquipment` was `null` on EVERY system** in the sample model — never rely on it
  alone. Root selection order, `PipingExtractor.FindRoot`: lowest-id HeatTransfer-role element
  (`HydronicRoleClassifier.FindLowestIdWithRole`) → `system.BaseEquipment` → flow-direction
  heuristic (`FindRootByFlowDirection`, scores by `|outCount - inCount|`) → first
  Mechanical/PlumbingFixture equipment → first element.
- **`MEPSystem.Elements` = terminal equipment only.** Inline equipment (pumps) shows up ONLY in
  `PipingSystem.PipingNetwork`. Walk both (`HydronicRoleClassifier.CollectMechanicalEquipment`
  does exactly this).
- **`PipingSystem.GetPumpSets()` returned an empty `HashSet` even with two modelled pumps.**
  Fall back to a heuristic: Mechanical Equipment whose piping connectors are all in one system with
  exactly one `In` and one `Out`, or whose family name contains "pump".
- Role signatures from connector `Direction` + `PipeSystemType`: source/HeatTransfer = `Out` on
  SupplyHydronic + `In` on ReturnHydronic (or is BaseEquipment); load = `In` on SupplyHydronic +
  `Out` on ReturnHydronic; pump = one `In` + one `Out` in the same system. Wrap `Connector.Direction`
  / `PipeSystemType` reads in try/catch — unsolved flow can throw.
- **Supply/return pairs do NOT share numbering** (e.g. CHWS 1 ↔ CHWR 4). Pair them through shared
  equipment `ElementId`s — the same trick that merges a supply graph and its return graph into one
  closed loop.
- Loops are real inside single systems (parallel pumps, bypasses). A single-parent BFS drops the
  loop-closing edge; `TraversalState.AddClosingEdge` adds a `Metadata["Closing"]=true` edge when the
  walk meets an already-visited neighbour. Which edge of a cycle gets labelled "closing" depends on
  root/BFS order — the cyclomatic number `E - N + C` is the stable invariant. A tapped pipe is
  represented by its first virtual junction, `elem_{id}_j0`.
- Cheap read-only recon recipes (`tools\rvtharness-snippets\`, run via `rvtharness query --file`,
  each executes in a rolled-back sandbox transaction):
  - `systems-overview.cs` — per-`PipingSystem` summary: type, base equipment, element/network
    counts, `GetPumpSets()` raw contents, and loop metrics (nodes/edges/components/cyclomatic
    number) over the undirected connector graph.
  - `hydronic-equipment.cs` — connector signatures (direction/PipeSystemType/system/connected) for
    terminal equipment only (`MEPSystem.Elements`).
  - `loop-closing.cs` — for a given list of system ids: terminal `[T]` vs network-only `[N]`
    equipment with connector signatures, BFS loop-closing edges, and branch points (fittings/pipes
    with >=3 connectors).

## Known API Gotchas

1. **Orphaned system members:** Elements can appear in `MEPSystem.Elements` but have no connected connectors. These are logically assigned but not physically connected. Emit as logical (dashed) edges.

2. **Insulation and lining elements:** These appear during connector traversal as connected elements. Filter them out by checking `element.Category` — skip `BuiltInCategory.OST_PipeInsulations`, `OST_DuctInsulations`, `OST_DuctLinings`, `OST_PipeLinings`.

3. **Multiple connector sets:** Some fittings have multiple `ConnectorManager` instances (e.g., multi-port equipment). Iterate all connector managers on the element.

4. **Revit 2025+ / .NET 8:** API types and signatures are unchanged from .NET Framework era, but assembly loading and runtime behavior differ. Test thoroughly on target version.

5. **System with no BaseEquipment:** Some systems have no designated base equipment. Fall back to iterating `system.Elements` and starting the walk from any element.
