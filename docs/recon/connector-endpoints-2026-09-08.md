# Connector endpoints recon — 2026-09-08 (NOT RUN: Revit was not open)

Recording connector endpoints on edges calls for a live probe **before** trusting the guards in
`src/SbPlus.Revit/Extraction/ConnectorEndpointReader.cs`, and a post-implementation
`rvtharness reload-run extract-system` to read the `=== ENDPOINTS ===` section for CHWS 1.

**Neither leg ran: no `Revit` process was running on 2026-09-08** (checked at the start and again at the
end of the session), so `rvtharness query` / `reload-run` had nothing to attach to, and the probe has never been run. Everything below is
the question list and the guard that currently stands in for the answer. Run the probe and fill in the
"Observed" column the next time Revit is open with the TechDemo model.

## How to run it

```powershell
# 1. read-only probe (select a chiller/pump first, or leave the selection empty for auto-pick)
rvtharness query --file tools\rvtharness-snippets\connector-endpoint-probe.cs `
  --using Autodesk.Revit.DB.Plumbing --using Autodesk.Revit.DB.Electrical

# 2. after the probe, press Esc in Revit (empty selection = full sweep) and re-extract
rvtharness reload-run extract-system
#    then read %APPDATA%\SystemBrowserPlus\logs\Extract_CHWS 1_*.txt, section "=== ENDPOINTS ==="
```

## Open LIVE-CHECK questions and the guard that assumes the answer

| # | Question | Assumption baked into `ConnectorEndpointReader` | Observed |
|---|---|---|---|
| 1 | Does `Connector.Direction` throw on `Domain.DomainElectrical`? | Never read outside `DomainPiping`/`DomainHvac`; electrical endpoints therefore always report `FlowDirection.Unknown`. Safe either way. (`ElectricalExtractor` does not record endpoints yet.) | (not run) |
| 2 | Does `Connector.Direction` throw on `ConnectorType.Logical`? | Read is inside a `try/catch`; a throw degrades to `Unknown`. Safe either way. | (not run) |
| 3 | Is `Connector.CoordinateSystem` readable on electrical **End** connectors? | Read for every non-`Logical` connector inside a `try/catch`; if it throws, world/local values stay null. | (not run) |
| 4 | Does `FamilyInstance.GetTransform().HasReflection` equal the `Mirrored` parameter? | Not relied on. Local values are computed with `GetTransform().Inverse`, so mirroring is inside the transform whichever way `HasReflection` reads. The probe records both so symbol ports can decide later. | (not run) |
| 5 | What `ConnectorType` is `MEPSystem.BaseEquipmentConnector`, and a device's connector on the circuit? | Both are read through the same guarded `Read`; a `Logical` type simply means no geometry, only an id and `Unknown` direction. | (not run) |
| 6 | Does every physical connector on a hydronic system report a non-null `MEPSystem`? | `ReadSystem` returns `(null, null)` when it does not, and `RevitSystemService.ExtractSystems` fills the gap with the system being extracted. | (not run) |

Because every one of these is read inside a `try/catch` that degrades to null/`Unknown`, a surprising
answer costs data, never an exception — but it may mean a whole column of the `=== ENDPOINTS ===`
histogram comes back empty, which is the signal to revisit the guard rather than the data.

## `=== ENDPOINTS ===` for CHWS 1

Not run. Paste the section here verbatim when the harness next runs, and compare the edge count against
the Phase 8 baseline (CHWS 1: 66 edges including 1 closing edge) — endpoint recording must not change
any count.
