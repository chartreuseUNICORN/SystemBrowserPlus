---
description: "Fixture RVT catalog, snapshot JSON schema, and phase acceptance criteria"
---

# Test Fixtures

## Fixture Catalog

| Fixture | Contents | Exercises |
|---|---|---|
| `small-hydronic.rvt` | Pump + 2 gate valves + coil in a loop | Basic connector walk, inline t computation, cycle handling |
| `multi-branch.rvt` | Supply header with 3 branches, each with valve + terminal | Branch ordering, multiple inline components, tree layout |
| `degenerate-unconnected.rvt` | System with elements assigned but not connected | Logical edge fallback, mixed modeled/logical |
| `electrical-panel.rvt` | Panel + 4 circuits + devices | Electrical tree extraction, circuit path ordering |
| `empty-system.rvt` | System object with no elements | Edge case: empty graph |
| `large-system.rvt` | 500+ element piping system | Performance testing (Phase 7) |

Fixtures live in `tests/fixtures/`. Each `.rvt` file has a corresponding `.expected.json` snapshot.

## Snapshot JSON Schema

The `SystemGraph` serialization format:

```json
{
  "systemId": 12345,
  "systemName": "Hot Water Supply",
  "discipline": "Piping",
  "nodes": [
    {
      "id": "elem_67890",
      "elementId": 67890,
      "kind": "Equipment",
      "name": "P-1",
      "mark": "P-1",
      "category": "Mechanical Equipment",
      "metadata": {}
    }
  ],
  "edges": [
    {
      "sourceId": "elem_67890",
      "targetId": "elem_67891",
      "kind": "Modeled",
      "inlineComponents": [
        {
          "id": "elem_67895",
          "t": 0.35,
          "kind": "InlineComponent",
          "name": "V-1"
        }
      ]
    }
  ]
}
```

### Node fields:
- `id`: string key used in edges (format: `elem_{elementId}`)
- `elementId`: Revit ElementId integer
- `kind`: `Equipment` | `InlineComponent` | `Terminal` | `Junction` | `Interface`
- `name`: element Name parameter
- `mark`: element Mark parameter (may be null)
- `category`: Revit category name
- `metadata`: bag of additional properties (size, flow, level, etc.)

### Edge fields:
- `sourceId`, `targetId`: node id references
- `kind`: `Modeled` | `Logical`
- `inlineComponents`: ordered list of components along this edge, each with parameter `t`

## Adding a Fixture

1. Create a minimal RVT model exercising the target scenario
2. Run the extractor against it to produce the graph
3. Review the graph JSON for correctness
4. Save the RVT to `tests/fixtures/{name}.rvt`
5. Save the expected graph to `tests/fixtures/{name}.expected.json`
6. Add an entry to `tests/fixtures/README.md` describing the fixture

## Regenerating Snapshots

A dedicated test method extracts graphs from fixtures and overwrites the expected JSON files. Mark this test with `[Explicit]` (or equivalent) so it does not run in CI:

```csharp
[Fact(Skip = "Snapshot regeneration — run manually")]
public void RegenerateSnapshots()
{
    // Open fixture RVT, extract, write to .expected.json
}
```

Run manually when extraction logic changes and snapshots need updating.

## Phase Acceptance Criteria

| Phase | Criteria |
|---|---|
| **Phase 0** | Clean clone -> `dotnet build` succeeds; pane opens in Revit; CI green |
| **Phase 1** | Fixture RVTs produce expected-graph JSON snapshots in unit tests; cycles and disconnected members handled without crash |
| **Phase 2** | Pick any piping system in a real project -> correct graph appears in < 2s for <= 300-element systems |
| **Phase 3** | Round-trip selection works both directions; no API-context exceptions under rapid clicking; pane survives doc switch |
| **Phase 4** | Side-by-side of a reference hydronic loop vs. generated schematic is "readable as a P&ID sketch" |
| **Phase 5** | Engineer can answer "what's the flow at this valve and what size is the branch" without leaving the pane |
| **Phase 6** | Exported SVG opens in Inkscape/browser matching on-screen schematic; JSON round-trips through Core deserializer |
| **Phase 7** | 1k-element system renders < 5s; installer clean-installs on a fresh machine; docs complete |
