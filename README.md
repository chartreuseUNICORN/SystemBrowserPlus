# SystemBrowser+

SystemBrowser+ is a Revit add-in that draws the piping, duct and electrical systems of your model as schematic
diagrams, in a dockable panel beside your views. The diagram is linked to the model: select a component in one and it
is selected in the other.

> **Status:** in active development. There is no installer or release yet, so you build it from source. Some features
> have not been fully tested in Revit; [docs/PROJECT-STATUS.md](docs/PROJECT-STATUS.md) lists what is still to check.
> Try it on a copy of your model first, especially **Edit**, which changes the model.

## What it does

**Draws each kind of system in its own way**

| Systems | Drawing |
|---|---|
| Hydronic piping | Riser diagram by floor, with the plant at the bottom left and supply and return side by side |
| Plumbing, vent and fire protection | Riser diagram by floor, starting at the drain outlet or supply source |
| Duct | Straight duct stays in line, and branches turn off to the side they are on in plan |
| Electrical | One-line diagram, with each panel's main, bus and breakers, arranged by circuit number |

**Works with the model**

- Show several systems of one discipline in one drawing, such as a chilled water supply and its return.
- Select in the drawing to select in Revit, and the other way round.
- **Inspect** shows data such as flow, velocity and electrical load when you hover over a component or line.
- **Critical Path** highlights the path with the highest pressure loss, as calculated by Revit.
- **Edit** adds, moves, swaps or removes valves, dampers and other inline components in the model.
- Arrows show the direction of flow where the model gives it.

**Fits your standards**

- Schematic symbols for valves, fittings and equipment. Draw your own in the Symbol Editor, or write them as
  [symbol files](docs/symbol-files.md) and share them from a network folder.
- Settings per discipline for layout, labels, symbols and colors, with a light and a dark theme.
- Save a drawing as PNG or SVG, or place it on the active sheet.

## Requirements

- Windows with Revit 2024, 2025 or 2026
- To build: the .NET 10 SDK

You don't need Revit to build the add-in or run the tests.

## Install from source

1. Close Revit. It locks the add-in's files while it runs.
2. Clone the repository:

   ```powershell
   git clone https://github.com/chartreuseUNICORN/SystemBrowserPlus.git
   cd SystemBrowserPlus
   ```

3. Build for your Revit year: `Debug.R24`, `Debug.R25` or `Debug.R26`. A Debug build also installs the add-in in
   `%APPDATA%\Autodesk\Revit\Addins\<year>`.

   ```powershell
   dotnet build src/SbPlus.Revit/SbPlus.Revit.csproj -c Debug.R25
   ```

4. Start Revit and open a model that has MEP systems.

## Quick start

1. On the **Add-Ins** tab, click **SystemBrowser+** to open the panel.
2. Click **Load** to list the systems in the model.
3. Pick a system type, then check one or more systems. For electrical, check panels.
4. Click a component or line to select it in Revit. **Fit** shows the whole drawing.
5. Click **Save** for a PNG or SVG, or open a sheet and click **To Sheet**.

You can also start from the model: select a pipe, duct or device and click **Show in SystemBrowser+** on the
**Modify** tab. In Revit 2025 and 2026 it is in the right-click menu too.

Settings are behind the gear icon and are saved in `%APPDATA%\SystemBrowserPlus\settings.json`.

## Development

```powershell
# Build without installing, which also works while Revit is open
dotnet build src/SbPlus.Revit/SbPlus.Revit.csproj -c Debug.R25 -p:SkipAddinDeploy=true

# Run the tests
dotnet test tests/SbPlus.Core.Tests/SbPlus.Core.Tests.csproj
```

| Folder | Contents |
|---|---|
| `src/SbPlus.Core` | System graph, layouts, symbols and settings. Has no reference to the Revit API. |
| `src/SbPlus.Revit` | The add-in: reading and editing the model, selection sync and the user interface |
| `src/SbPlus.Export` | Placeholder, no code yet |
| `tests/SbPlus.Core.Tests` | Unit tests |
| `docs` | Design notes and project status |

The rules behind the drawings are in [riser layout](docs/riser-layout.md),
[plumbing riser](docs/design/plumbing-riser-layout.md), [duct layout](docs/design/duct-layout.md),
[electrical one-line](docs/design/electrical-one-line-layout.md) and [symbol window](docs/design/symbol-window.md).

## Built with

- [MSAGL](https://github.com/microsoft/automatic-graph-layout) for graph layout and display
- [.NET Community Toolkit](https://github.com/CommunityToolkit/dotnet) for MVVM
- [Nice3point](https://github.com/Nice3point) Revit SDK and API packages

## License

[MIT](LICENSE)

Revit is a registered trademark of Autodesk, Inc. This project is not affiliated with or endorsed by Autodesk.
