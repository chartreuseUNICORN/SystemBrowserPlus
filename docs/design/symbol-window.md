# Symbol window

Ribbon button, family list, drawing tools, picture import, connection points and the Connectors tab.

- `SymbolSession` (Core) holds all state and rules and is unit-tested. The window only shows it and calls it.
- `IFamilySource` (Core interface, Revit implementation in `Sync/`) supplies families. The window is modal and opened by a
  command, so its calls run in a valid API context; it never touches a Revit type itself.
- Families need not be placed: connectors come from a placed component, else from a temporary one that is rolled back, else
  from the family document, where ids are unknown (`FamilyConnector.UnknownId`) and links match by position and direction.
- Files: `Name.json`, `Name.png` beside it, `families.links`. Format: `docs/symbol-files.md`.
- Saving never replaces what the user has not seen: a symbol file that changed since it was opened, a picture another symbol
  file names, or a link file with a mistake. `Notice` tells what else a save changes, such as a built-in symbol it replaces.
- `FileSet` puts all files in place or none. An old file it cannot put back stays as `~Name.json.xxxxxxxx.bak`, named in the error.
- A recoloured picture (`GlyphImage.Recolor`, file field `recolor`) is a stencil: saved black with transparency, drawn in the
  component's line colour in the pane, PNG and SVG. It needs no white sheet in the dark theme.
- The window draws symbols with `GlyphDrawing`, as the pane does. While an option of a big picture changes it shows a small
  copy, worked out on another thread; the session gets the options once, 300 ms after the last change with the mouse released.

## Drawing tools (Core)

- `SymbolSession.Drawing.cs` is what the window calls. `SketchDrawing` holds the shapes and never changes; undo keeps old ones.
  `SketchEdit` moves shapes and the ends that meet them, `SketchSnap`, `SketchDimensions`, `SketchAlign` and `SketchLoops` (fills)
  each do one job, and `Curve` is the geometry under all of them.
- Drawing coordinates stay put; the symbol file is centred on its box. `Origin` is the difference. Paths are written anew from
  the drawing each time, so rounding does not add up. A path nobody touched keeps its text.
- All lines look alike, so only fills have an order that matters. A drawing is a list of parts, one per path: a fill, then lines.
- A fill refers to the lines around it. In the file it has to repeat them; reading finds the repeated ones again when the other
  line is the same or longer and drawn earlier. A longer one that is drawn later is a thing of its own (the bar of a check valve),
  unless the path of the fill has it too, without closing it: `... Z M 0 -30 L 0 30`. That encloses nothing. An arc is written
  there and back for the same reason.
- Taking the fill out of part of a filled area adds a loop that runs the other way, because SVG fills by direction and WPF by parity.

## Family first

- The user thinks of a family and wants its symbol. So families are listed on the left, outside the tabs, and picking one opens
  its symbol. A family without one shows a page that offers ways to give it one. The library is for symbols without a family.
- A new or picked symbol goes to the picked family (`AssignFamily`) when it is saved, also under another name. Opening a symbol
  from the library leaves the family, so nothing is assigned by accident.
- An automatic symbol depends on more than the family. So it is shown only when the open drawing has the family (`DrawnSymbolOf`).
  A fitting that is folded into its line has none there, and the page says so.

## Drawing (window)

- `SymbolCanvas` has three systems of coordinates: screen, drawing and symbol. The view is set in drawing coordinates, which stay
  put, so nothing jumps when the drawing grows. Ports are in symbol coordinates.
- The view model wraps the session, the canvas holds only what is begun: a line without its end, a drag, the view.
  Its parts: `.Drawing` mouse and keys, `.Dimensions` values and the field to type one, `.View` zoom, grid and rulers.
- Children of the canvas stay through a redraw, because one of them can have the focus.
- While a drag changes the drawing, `Refresh` updates only the drawing: the rest looks at the disk.
- Rulers start at the top left corner of the symbol. All lengths go through `PaperLength`.
- The title bar is #222933 in both themes (`SymbolEditorCaption`); Windows 10 only allows a dark one.
