# Symbols carried by families

Experimental and off by default. A symbol can be saved into a family and is drawn wherever that family is loaded; it has not
been tried in Revit yet (see "Evaluation" below). The full plan, with the reasons, is
[Symbols carried by Revit families](https://claude.ai/artifact/2UXxjdm33EKPqQ2coRPcM3). In short:

- A family carries its symbol in one hidden, multi-line text type parameter, `SBPlus_Symbol`: JSON with the symbol file
  (vectors only, no pictures), its ports and the family's connector links. It arrives in a project with the family.
- "Use symbols inside families (experimental)" in the pane's settings (`useFamilySymbols` in `settings.json`) turns this on.
  With it off, no family is read and the Symbol Editor has no "Save to family".
- First match wins: the family's own symbol, the symbol folder and `families.links`, component rules, the built-in symbol.
- A checker in Core reads the text before it is used. What fails falls back to the next source and is named in the pane.

## Format and checker

`EmbeddedSymbol` writes the text and `EmbeddedSymbolChecker` reads it, both in `src/SbPlus.Core/Symbols/`:

    { "version": 1, "name": "AcmeChiller", "symbol": { ...symbol file... }, "connectors": [ ...links as in families.links... ] }

- The symbol file goes in as it is written, so a field this version does not know is not lost on the way.
- Bad JSON, an unknown field, a picture, a text over `MaxLength` or a point far off the symbol: the symbol is not used.
- A newer `version`: not used, and never to be overwritten.
- A bad connector link is left out and the rest stays. A link whose connector is gone is kept and reported.
- Run the checker on the result of `Write` too, before storing it.

## How it is connected

- Reading: extraction puts the text on the node (`ComponentMetadata`, `SymbolResolver.EmbeddedSymbolKey`), and
  `SymbolCatalog.WithEmbedded(graph)` makes a catalog in which each carried symbol has a name of its own, "Chiller (in Acme
  Chiller)", and a link for its family type. Layout and drawing use that catalog as any other, so they know nothing of this.
- Writing: "Save to family" saves to the symbol folder first, then `FamilySource.Embed` puts what the folder has for each
  type into the family. The family is loaded back without overwriting the values of the project's types, and the text is set
  on those types separately. It is one step to undo. Types without a symbol in the folder are left alone.
- The parameter is `EmbeddedSymbolParameter`. **Its name and id are for the evaluation only** (`SBPlus_Symbol_Trial`), because
  Revit never lets a shared parameter change. A release needs a new id, and does not read families made with this one.
- Revit takes a shared parameter only from the file in the user's settings, so that is set to a temporary file for a moment
  and put back. If Revit refuses that three times, the Symbol Editor says what to set.
- "Save to family" refuses when the project has two families of that name, because links go by name.

## Evaluation (human, ~20 min, in 2024 or 2025)

Use only new projects and a copy of a family, never a real model: the families get a trial parameter that a release will not
read. Close your real models first.

What it must answer: does a symbol come along with its family without any other step, and can the hidden parameter stay the
way to carry it?

Prepare
1. Make three empty folders, **1**, **2** and **3**, and a folder for families. Note what "Your symbol folder" in the pane's
   settings says now, so that you can put it back.
2. New project from a mechanical template, **project A**. Load a copy of a pump or other equipment with pipe connectors, place
   it and connect a few pipes. Show the system in the pane. In Edit Type, note the types and a few values.
3. In the pane's settings set "Your symbol folder" to folder 1, tick "Use symbols inside families (experimental)" and Apply.

Make a symbol
4. Symbol Editor, pick the family, draw a symbol with lines (not from a picture) and edge ports, link the connectors, and
   press "Save to family". It warns that this is a trial; continue.
   - [ ] The footer says "Saved to ..., n types". After Close the pane draws the symbol with its lines on the right ports.
   - [ ] The family has the same types as before, no new ones, and the values you noted have not changed.
   - [ ] Edit Type and the Family Editor do not show `SBPlus_Symbol_Trial`.
   - [ ] Manage > Shared Parameters still names your own file, or none, as before.

Take it elsewhere
5. In the settings, set "Your symbol folder" to folder 2 and Apply. From here the symbol can only come from the family.
   - [ ] Project A still draws it.
   - [ ] One Undo in A, and the pane goes back to the automatic symbol. Redo brings the symbol back.
6. If RvtDevHarness is loaded, click "Allow Save/Sync" on its ribbon first, or it stops Revit from saving. Switch that back
   when you are done. In the Project Browser right-click the family, Save, and keep the `.rfa` in the folder for families.
7. **Project B**, new: load that `.rfa`, place it, connect pipes, show the system.
   - [ ] **The symbol is there, with its ports, and you did nothing else.**
8. **Project C**, new: copy the component in A and paste it here. Connect it and show the system.
   - [ ] The symbol is there.

Live with it
9. In B, duplicate the type and place the new type.
   - [ ] It has the symbol too.
10. In A, open the Symbol Editor for the family: it shows the carried symbol. "Change this symbol", change it visibly, "Save
    to family", and save the `.rfa` again. Load it into B, once with "Overwrite the existing version" and once with "...and its
    parameter values".
    - [ ] Write down which of the two brings the new symbol. Revit may keep the old one with the first.
11. In B, set "Your symbol folder" to folder 3, because step 10 also saved the symbol to folder 2. Untick the setting and Apply.
    - [ ] The component gets its automatic symbol, and the Symbol Editor has no "Save to family".
12. If you have both years: load an `.rfa` saved in 2024 into 2025, with folder 3 and the setting ticked.
    - [ ] The symbol is there.

Afterwards put "Your symbol folder" back to what you noted, untick the setting, Apply, and delete the test families.

What this does not show: symbols with a picture, which are refused with a message; how long a text Revit keeps, which the probe
below measures; changing a folder of families at once, which does not exist.

If 7 or 8 fails, hidden shared parameters are out and the plan has to change. If only 10 does, the add-in can point out that a
family brought a newer symbol. Results that matter are in `%APPDATA%\SystemBrowserPlus\logs\Debug_*.log`, under
"FamilySource" and "EmbeddedSymbol".

## The probe

`FamilyParameterProbeCommand` finds out what the API reference does not say: whether hidden text arrives with a family,
how long it may be, and what reloading, duplicating and copying do to it. It has not been run yet. With Revit open and
any document active:

    rvtharness reload-run probe-family-parameters

It works in new documents that are never saved, because the harness blocks saving, and writes its answers to
`%APPDATA%\SystemBrowserPlus\logs\FamilyParameterProbe_<year>.txt`. It also tries an image parameter, which the plan
does not use. Still to check by hand: a family saved as `.rfa` and loaded from disk.
