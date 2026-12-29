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
  and put back.

## Evaluation (human, ~20 min, in 2024 or 2025)

Use only new, unsaved projects and a copy of a family, never a real model: the families get the trial parameter.

What it must answer: does a symbol come along with its family without any other step, and can the hidden parameter stay the
way to carry it?

Make a symbol
1. New project from a mechanical template, **project A**. Load a pump or other equipment with pipe connectors, place it and
   connect a few pipes. Show the system in the pane.
2. In the pane's settings tick "Use symbols inside families (experimental)" and Apply.
3. Symbol Editor, pick the family, draw a symbol with lines (not from a picture) and edge ports, link the connectors, and
   press "Save to family".
   - [ ] The footer says "Saved to ..., n types". After Close the pane draws the symbol with its lines on the right ports.
   - [ ] Edit Type and the Family Editor do not show `SBPlus_Symbol_Trial`, and no other type value has changed.
   - [ ] Manage > Shared Parameters still names your own file, or none, as before.
   - [ ] One Undo takes the symbol out of the family, and Redo puts it back.

Take it elsewhere
4. In the settings, set "Your symbol folder" to a new, empty folder and Apply. From here the symbol can only come from the family.
5. Project Browser, right-click the family, Save, and keep the `.rfa` in a temporary folder.
6. **Project B**, new: load that `.rfa`, place it, connect pipes, show the system.
   - [ ] **The symbol is there, with its ports, and you did nothing else.**
7. **Project C**, new: copy the component in A and paste it here. Connect it and show the system.
   - [ ] The symbol is there.

Live with it
8. In B, duplicate the type and place the new type.
   - [ ] It has the symbol too.
9. In A, open the Symbol Editor for the family: it shows the carried symbol. "Change this symbol", change it visibly, "Save
   to family", save the `.rfa` again and load it into B, once with "Overwrite the existing version" and once with "...and its
   parameter values".
   - [ ] Write down which of the two brings the new symbol. Revit may keep the old one with the first.
10. Untick the setting and Apply, in B.
   - [ ] The component is drawn as without any of this, and the Symbol Editor has no "Save to family".
11. If you have both years: load an `.rfa` saved in 2024 into 2025.
   - [ ] The symbol is there.

What this does not show: symbols with a picture, which are refused with a message; how long a text Revit keeps, which the probe
below measures; changing a folder of families at once, which does not exist.

If 6 or 7 fails, hidden shared parameters are out and the plan has to change. If only 9 does, the add-in can point out that a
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
