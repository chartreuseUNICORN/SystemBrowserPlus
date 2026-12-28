# Portable symbol libraries

Planned, not built yet. The full plan is
[Portable symbol libraries](https://claude.ai/artifact/2UXxjdm33EKPqQ2coRPcM3). In short:

- The symbol folder becomes a complete library: `library.json` adds the component rules, category styles and one-line
  breaker that are in each user's `settings.json` today. It applies to every project the user opens.
- With `useProjectSymbols` on (off by default), a copy of the library can be saved in a project, in one extensible
  storage record on a `DataStorage` element, for people without the library.
- First match wins: the user's own settings, the user's library, the copy in the project, the built-in symbol.
- One checker in Core reads the folder, an imported library and the project copy. What fails is left out and named.

## Data inside families: left out for now

`FamilyStorageProbeCommand` finds out what Revit does with data on a family that is loaded, reloaded, edited or copied.
The plan above does not depend on it, and it has not been run. If symbols inside families are taken up again, run it
first, with Revit open and any document active:

    rvtharness reload-run probe-family-storage

It works in new documents that are closed without saving, shows its answers and saves them to
`%APPDATA%\SystemBrowserPlus\logs\FamilyStorageProbe_<year>.txt`.
