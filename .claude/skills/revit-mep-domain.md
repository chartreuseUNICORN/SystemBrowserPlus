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

| Category | NodeKind |
|---|---|
| Mechanical Equipment, Plumbing Fixtures | `Equipment` |
| Pipe Fittings (valves), Duct Accessories (dampers) | `InlineComponent` |
| Sprinklers, Air Terminals, Electrical Fixtures | `Terminal` |
| Pipe Fittings (tees, elbows), Duct Fittings | `Junction` |
| Mechanical Equipment (at system boundary) | `Interface` |

To distinguish valve fittings from junction fittings: check the family's `PartType` parameter or the connector count/arrangement.

## Known API Gotchas

1. **Orphaned system members:** Elements can appear in `MEPSystem.Elements` but have no connected connectors. These are logically assigned but not physically connected. Emit as logical (dashed) edges.

2. **Insulation and lining elements:** These appear during connector traversal as connected elements. Filter them out by checking `element.Category` — skip `BuiltInCategory.OST_PipeInsulations`, `OST_DuctInsulations`, `OST_DuctLinings`, `OST_PipeLinings`.

3. **Multiple connector sets:** Some fittings have multiple `ConnectorManager` instances (e.g., multi-port equipment). Iterate all connector managers on the element.

4. **Revit 2025+ / .NET 8:** API types and signatures are unchanged from .NET Framework era, but assembly loading and runtime behavior differ. Test thoroughly on target version.

5. **System with no BaseEquipment:** Some systems have no designated base equipment. Fall back to iterating `system.Elements` and starting the walk from any element.
