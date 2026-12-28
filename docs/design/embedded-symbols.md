# Symbols embedded in families

Experimental, not built yet. The full plan, with the reasons, is
[Symbols embedded in Revit families](https://claude.ai/artifact/2UXxjdm33EKPqQ2coRPcM3). In short:

- Each family can carry its symbols, pictures and connector links in extensible storage: a master copy on `OwnerFamily`
  in the `.rfa`, and the copy the schematic reads on the `Family` element of the project.
- The setting `symbolStorage` picks the source: `Folder` (default, as today) or `Family` (embedded data first, then the
  folder). With `Folder` the add-in registers no schema and writes nothing to the model.
- The schema is small and never changes; contents that change often stay in the symbol file format. Everything read goes
  through a checker in Core, and what fails falls back to the folder.

## First: the probe

`FamilyStorageProbeCommand` finds out what Revit does with data on a family that is loaded, reloaded, edited or copied.
It has not been run yet. With Revit open and any document active:

    rvtharness reload-run probe-family-storage

It works in new documents that are closed without saving, shows its answers and saves them to
`%APPDATA%\SystemBrowserPlus\logs\FamilyStorageProbe_<year>.txt`. Run it in 2024, 2025 and 2026 before building on the
answers. Until Revit closes, the probe's own schema stays in memory.
