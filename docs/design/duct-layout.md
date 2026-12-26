# Duct layout

How duct systems are drawn. Asked for by the user on 2026-12-26 after seeing splits drawn as equal leaves.
Code: `src/SbPlus.Core/Layout/Constructive/DuctTree.cs` (what is straight, what is a branch) and
`DuctTreeLayout.cs` (where it goes). Tests: `DuctTreeLayoutTests`, on supply system SA 1 of the TechDemo model.

## Rules

- At every junction the duct that goes straight on stays in line, up to its end cap. Branches turn off square.
- A branch is itself a straight duct with branches, so the same rule repeats on it.
- A branch is drawn on the side it is on in plan, looking along the duct. Where plan does not say, such as a drop
  or a riser, it goes where there is more room.
- Elbows, transitions and in-line equipment such as VAV boxes do not turn the line.
- A duct fed through its own tap splits both ways and neither way counts as straight.
- Equipment that starts several ducts has them side by side. Parts that are not connected stand beside the rest.
- Lines of a system without loops are straight and never cross. A line that closes a loop is routed around the rest.

## Telling straight from branch

- **Tap on a duct:** the branch is whatever is on the tap's own connector (`DuctTreeLayout.TapConnectorKey`, written
  by `DuctExtractor`). The connector's direction must not be used: Revit gives a tap the direction of the duct,
  confirmed live on 2026-12-26 (SA 1, Revit 2025). The side comes from where the connected parts are.
- **Tee, wye or cross fitting:** straight is the connector within 30 degrees of opposite the one the duct came in by.
  The test model has no such fittings, so this is covered by unit tests only.
- **No connector data:** other taps on the same duct first, then the largest part of the system, a terminal last.

## Settings

`DisciplineSettings.StraightDucts` (flyout "Keep straight duct in line", on by default) picks
`LayoutDirection.DuctTree`; it needs component symbols. Off gives the ordinary layout. The main duct runs down, or
to the right when the layout setting is `SugiyamaTopToBottom`, as those settings already look on screen.
