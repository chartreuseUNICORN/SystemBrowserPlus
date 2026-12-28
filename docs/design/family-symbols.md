# Symbols carried by families

The format, the checker and the setting are built; nothing reads or writes a family yet. The full plan, with the reasons, is
[Symbols carried by Revit families](https://claude.ai/artifact/2UXxjdm33EKPqQ2coRPcM3). In short:

- A family carries its symbol in one hidden, multi-line text type parameter, `SBPlus_Symbol`: JSON with the symbol file
  (vectors only, no pictures), its ports and the family's connector links. It arrives in a project with the family.
- `useFamilySymbols` in `settings.json` turns this on; it is off by default.
- First match wins: the family's own symbol, the symbol folder and `families.links`, component rules, the built-in symbol.
- A checker in Core reads the text before it is used. What fails falls back to the next source and is named in the pane.

## Format and checker

`FamilySymbol` writes the text and `FamilySymbolChecker` reads it, both in `src/SbPlus.Core/Symbols/`:

    { "version": 1, "name": "AcmeChiller", "symbol": { ...symbol file... }, "connectors": [ ...links as in families.links... ] }

- The symbol file goes in as it is written, so a field this version does not know is not lost on the way.
- Bad JSON, an unknown field, a picture, a text over `MaxLength` or a point far off the symbol: the symbol is not used.
- A newer `version`: not used, and never to be overwritten.
- A bad connector link is left out and the rest stays. A link whose connector is gone is kept and reported.
- Run the checker on the result of `Write` too, before storing it.

## Before reading families: the probe

`FamilyParameterProbeCommand` finds out what the API reference does not say: whether hidden text arrives with a family,
how long it may be, and what reloading, duplicating and copying do to it. It has not been run yet. With Revit open and
any document active:

    rvtharness reload-run probe-family-parameters

It works in new documents that are never saved, because the harness blocks saving, and writes its answers to
`%APPDATA%\SystemBrowserPlus\logs\FamilyParameterProbe_<year>.txt`. It also tries an image parameter, which the plan
does not use. Still to check by hand: a family saved as `.rfa` and loaded from disk.
