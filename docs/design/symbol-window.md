# Symbol window

Step 2 of the symbol editor: ribbon button, picture import, connection points and the Connectors tab. Drawing tools are step 3.

- `SymbolSession` (Core) holds all state and rules and is unit-tested. The window only shows it and calls it.
- `IFamilySource` (Core interface, Revit implementation in `Sync/`) supplies families. The window is modal and opened by a
  command, so its calls run in a valid API context; it never touches a Revit type itself.
- Families need not be placed: connectors come from a placed component, else from a temporary one that is rolled back, else
  from the family document, where ids are unknown (`FamilyConnector.UnknownId`) and links match by position and direction.
- Files: `Name.json`, `Name.png` beside it, `families.links`. Format: `docs/symbol-files.md`.
- A recoloured picture (`GlyphImage.Recolor`, file field `recolor`) is a stencil: saved black with transparency, drawn in the
  component's line colour in the pane, PNG and SVG. It needs no white sheet in the dark theme.
- The window draws symbols with `GlyphDrawing`, as the pane does. While an option of a big picture changes it shows a small
  copy, worked out on another thread; the session gets the options once, 300 ms after the last change with the mouse released.
