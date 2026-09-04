# Hydronic recon — `_MEP_TechDemo_R25_Matt.Clough` (Revit 2025), 2026-09-03

Read-only `rvtharness query` snippets in `tools\rvtharness-snippets\` were run against the live model
(shim HTTP transport; every query executes in a rolled-back sandbox transaction). These facts drive the
discovery hardening, role classifier and process-loop layout (plan: multi-system picker + hydronic layout).

## Systems (14 `PipingSystem`s)

| Id | Name | SystemType | Type element | Elements | Network | Well-connected | Loops (cyclomatic) | Notes |
|---|---|---|---|---|---|---|---|---|
| 1061999 | CHWS 1 | SupplyHydronic | M_HS_ChilledWater | 3 | 66 | yes | **1** | 2 chillers, 2 inline pumps, AHU coil; 6 tees; closing edge tee 1351688 ↔ tee 1351694 (parallel pumps) |
| 1101803 | CHWR 4 | ReturnHydronic | M_HR_ChilledWaterReturn | 3 | 29 | yes | 0 | return side of CHWS 1 (same chillers + AHU); 3 tees |
| 1101805 | HWS 4 | SupplyHydronic | M_HS_HotWater | 1 | 29 | **no** | **1** | no boiler modelled (1 open end); bypass loop pipe 1340810 ↔ tee 1340823; 1 tapped pipe (1340810, 3 connectors) |
| 1101804 | HWR 4 | ReturnHydronic | M_HR_HotWaterReturn | 1 | 25 | **no** | **1** | closing edge pipe 1340866 ↔ tee 1340933 |
| 1046069 / 1046160 | CHWS 2 / CHWR 2 | Supply/Return | | 1 | 18 | yes | 0 | AHU `_MDSK_BuiltUpAHU` (1023011) coil stubs, 3 open ends each |
| 1059721 / 1059629 | HWS 2 / HWR 2 | Supply/Return | | 1 | 19 | yes | 0 | same AHU, hot-water coil stubs |
| 1062637 / 1062638 | CHWS 3 / CHWR 3 | Supply/Return | | 1 | 18 | yes | 0 | AHU 1062081 coil stubs |
| 1062640 / 1062639 | HWS 3 / HWR 3 | Supply/Return | | 1 | 19 | yes | 0 | AHU 1062081 coil stubs |
| 1143929 | CHWS 5 | SupplyHydronic | | 0 | 1 | no | 0 | a single pipe |
| 1341034 | CHWS 4 | SupplyHydronic | | 0 | 1 | no | 0 | one "Analytical Pipe Connections" element |

Key observations:

- **`BaseEquipment` is `null` on every system.** The extractor's `FindRoot` always falls through to
  `FindRootByFlowDirection`. Never rely on BaseEquipment alone.
- **`PipingSystem.GetPumpSets()` returns a `HashSet<…>` (runtime `HashSet\`1`) and is empty on every
  system**, including CHWS 1 which has two modelled pumps. Pumps must be found heuristically.
- **Supply/return pairs do not share numbering**: CHWS 1 ↔ CHWR 4 (bridged by the chillers), HWS 4 ↔ HWR 4
  (bridged by the AHU hot-water coil). Pairing must come from shared equipment, not names.
- `MEPSystem.Elements` lists only *terminal* equipment. **Inline pumps appear only in `PipingNetwork`**
  (`[N]` below), so anything that walks `Elements` alone misses them.
- Branch points are `Tee - Generic` pipe fittings with 3 connected connectors; one tapped pipe exists (HWS 4).
- No pipe accessories (valves) in these systems; categories are Pipes / Pipe Fittings / Mechanical Equipment.

## Equipment connector signatures (CHWS 1 / CHWR 4 / HWS 4 / HWR 4)

`[T]` = in `MEPSystem.Elements`, `[N]` = only in `PipingNetwork`. Format: `Direction/PipeSystemType/sys=<system>/conn|open`.

| Element | Family | Role signature | Connectors |
|---|---|---|---|
| 1343969 `[T]` "80 Tons" | `_AirCooledScrollChiller_2017` | **HeatTransfer** | `Out/SupplyHydronic/sys=CHWS 1`, `In/ReturnHydronic/sys=CHWR 4`, `Out/Sanitary` open |
| 1344014 `[T]` "80 Tons" | `_AirCooledScrollChiller_2017` | **HeatTransfer** | same as above |
| 1347022 `[N]` "120 GPM - 10.85 Foot Head" | `Inline Pump - Vertical` | **Pump** | `In/SupplyHydronic/sys=CHWS 1`, `Out/SupplyHydronic/sys=CHWS 1` (both in ONE system) |
| 1347128 `[N]` "120 GPM - 10.85 Foot Head" | `Inline Pump - Vertical` | **Pump** | same as above |
| 1061443 `[T]` `_ME_BuiltUpAHU_R24` | `_ME_BuiltUpAHU_R24` | **Load** (in two loops) | `In/SupplyHydronic/sys=CHWS 1`, `Out/ReturnHydronic/sys=CHWR 4`, `In/SupplyHydronic/sys=HWS 4` ×2, `Out/ReturnHydronic/sys=HWR 4` ×2 |
| 1023011 / 1062081 `[T]` `_MDSK_BuiltUpAHU` | | Load (stub loops) | `In/SupplyHydronic` + `Out/ReturnHydronic` per coil, some open |

Derived rules (implemented in `HydronicRoleClassifier`):

1. **Pump** — `GetPumpSets()` membership ∪ Mechanical Equipment whose piping connectors are all in one selected
   system with exactly one `In` and one `Out` ∪ family name containing "pump".
2. **HeatTransfer (source)** — `Out` on a SupplyHydronic/OtherPipe connector and (`In` on ReturnHydronic or is
   BaseEquipment).
3. **Load (served equipment)** — `In` on SupplyHydronic and `Out` on ReturnHydronic.
4. Connector `Direction` was authored on every equipment family here; treat `Bidirectional`/exceptions as
   unknown and fall back to BaseEquipment → HeatTransfer.

## Consequences for the graph model

- The existing single-parent BFS (`PipingExtractor.RunBfs` / `EnqueueNeighbors`) drops the closing edges
  listed above → loops render as trees. Fix: add a closing edge when a visited neighbour is met.
- A supply graph and its return graph share the chiller and AHU nodes (same `ElementId`) → merging them by
  ElementId closes the hydronic loop for free; each system's edges keep their own `MEPSystemType.LineColor`.
- HWS 4 / HWR 4 have no source equipment → layout must tolerate "no HeatTransfer node" (no min-layer pin).

## Baseline before the change (for regression comparison)

`rvtharness reload-run extract-system` with an element of CHWS 1 selected yields 65 edges (tree); after the
closing-edge fix it must yield 66 and include `1351688 ↔ 1351694`. HWS 4: 28 → 29 edges (`1340810 ↔ 1340823`).
