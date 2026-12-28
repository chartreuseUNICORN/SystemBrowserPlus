# Symbols carried by families

Planned, not built yet. The full plan, with the reasons, is
[Symbols carried by Revit families](https://claude.ai/artifact/2UXxjdm33EKPqQ2coRPcM3). In short:

- A family carries its symbol in one hidden, multi-line text type parameter, `SBPlus_Symbol`: JSON with the symbol file
  (vectors only, no pictures), its ports and the family's connector links. It arrives in a project with the family.
- `useFamilySymbols` in `settings.json` turns this on; it is off by default.
- First match wins: the family's own symbol, the symbol folder and `families.links`, component rules, the built-in symbol.
- A checker in Core reads the text before it is used. What fails falls back to the next source and is named in the pane.

## First: the probe

`FamilyParameterProbeCommand` finds out what the API reference does not say: whether hidden text arrives with a family,
how long it may be, and what reloading, duplicating and copying do to it. It has not been run yet. With Revit open and
any document active:

    rvtharness reload-run probe-family-parameters

It works in new documents that are closed without saving, shows its answers and saves them to
`%APPDATA%\SystemBrowserPlus\logs\FamilyParameterProbe_<year>.txt`. It also tries an image parameter, which the plan
does not use.
