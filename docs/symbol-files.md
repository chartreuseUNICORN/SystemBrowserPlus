# Your own symbols

A symbol is one `.json` file in the symbol folder. Its file name is its name: `AcmeValve.json` is the symbol
`AcmeValve`. In the settings flyout, under Component Symbols:

- **Your symbol folder**: blank uses `%APPDATA%\SystemBrowserPlus\symbols`. Enter a network folder to share symbols.
- **Open** opens the folder in use. When it is empty, an example is added to start from.
- **Apply** reloads the files. A file with a mistake is skipped and named in red, with the reason.

To use a symbol, add a component rule that matches the family, type or category and pick the symbol. A file named
after a built-in symbol, such as `Pump.json`, replaces that symbol everywhere without a rule.

The breakers inside electrical boards are symbols too: `CircuitBreaker.json` replaces them everywhere, and any other
file can be picked as the Breaker symbol of the one-line. Draw them with the supply on the left; boards turn them.

## Example

```json
{
  "width": 40,
  "height": 44,
  "paths": [
    { "data": "M -20 -12 L 20 12 L 20 -12 L -20 12 Z", "fill": "Body" }
  ],
  "ports": [
    { "name": "in", "side": "Left", "flow": "In" },
    { "name": "out", "side": "Right", "flow": "Out" }
  ],
  "texts": [
    { "text": "{Mark}", "y": -17, "size": 9 }
  ]
}
```

Positions are measured from the centre of the symbol: x to the right, y **down**.

## Fields

| Field | Meaning |
|---|---|
| `width`, `height` | Required. Size of the symbol; a built-in valve is about 24 wide. |
| `paths` | Line art. Give at least one path, image or text. |
| `images` | Pictures, drawn behind the paths. |
| `ports` | Connection points, one line each. Lines without a point of their own stop at the outline of the drawing. |
| `texts` | Upright text at fixed places. |
| `rotate` | `false` keeps the symbol upright. By default a symbol with ports turns to face its neighbours. |
| `usesLineColor` | `true` draws it in the colour of the pipe, duct or circuit. |
| `hideLabel` | `true` leaves out the label beside it, unless its category has a label pattern. |
| `outlineColor`, `fillColor` | Colours such as `"#1A2B3C"`. See Colours below. |
| `outline` | A closed path, written like `data`, where lines without a connection point stop. By default they stop at the drawing itself. |
| `anchors` | Named `[x, y]` points that are not connections, for symbols assembled from smaller ones. |

**Paths.** `data` uses `M x y` (move), `L x y` (line), `A rx ry angle large sweep x y` (arc) and `Z` (close), all in
capitals with the letter repeated before every point. `fill` is `None` (default), `Body` (the component's colour) or
`Solid` (the outline colour).

**Images.** Use `"file": "valve.png"` for a PNG or JPEG beside the symbol file, or `"typeImage": true` for the Type
Image of the component's family type in Revit. `width` and `height` default to the size of the symbol, `x` and `y` to
its centre. The picture keeps its proportions. `"recolor": true` draws a PNG with a
transparent background in the line colour of the component, whatever its own colours are. When a type has no image, the paths are drawn alone; without paths
either, a plain frame is drawn.

```json
{
  "width": 60, "height": 60, "rotate": false,
  "images": [ { "typeImage": true } ],
  "ports": [ { "side": "Left" }, { "side": "Right" } ]
}
```

**Ports.** `side` is `Left`, `Right`, `Top` or `Bottom`. `at` is the position along that side, measured from its middle
(default 0). `flow` is `Any` (default), `In` or `Out`, and turns the symbol to suit the direction of flow. In the
riser drawing, pumps, check valves and strainers follow the flow even when `flow` is left out; draw them with the inlet
on the left. For
a tapered fitting, `wide` is `true` on the larger end (on a takeoff, the end on the duct) and `false` on the other. `name` must
be unique within the symbol.

Use `x` and `y` in place of `at` for a point inside the symbol; its line then runs in from `side`. `system` limits a
point to one system classification, such as `"SupplyHydronic"`. Each point takes one line.

**Colours.** A symbol uses the first of these that is set: the colour of its category in the settings, its own
`outlineColor` and `fillColor`, then the category's line colour and material colour in the project's Object Styles.
The critical path is always red.

**Texts.** `text` uses the label syntax: `{Mark}` for a parameter, `[Name]` for a property of the component, anything
else as written. Values follow changes in the model. `size` defaults to 10. Text does not resize the symbol, so leave
room for it.

## Linking a family to a symbol

A file named `families.links` in the symbol folder gives a family its symbol and ties the family's connectors to the
connection points. It wins over component rules. The symbol window writes this file.

```json
{
  "families": [
    {
      "family": "Water Cooled Chiller",
      "symbol": "AcmeChiller",
      "connectors": [
        { "id": 2, "port": "chws", "system": "SupplyHydronic" },
        { "id": 3, "port": "chwr", "system": "ReturnHydronic" }
      ]
    }
  ]
}
```

`id` is the connector's id in Revit and `port` the name of a connection point. Add `"type"` to an entry to give one
family type a link of its own. A linked connector goes to its point even when the `system` or `flow` of the point says
otherwise. When a change to the family gives a connector a new id, it is found again by `origin` and `direction`
(`{ "x": 0, "y": 0, "z": 0 }`, in feet, in the family), or by `system` when only one connector has it. An `id` of -1 means that
it was not known, so the connector is always found that way.

`id` is required. A link to a symbol or port that does not exist, and a family or connector listed twice, is named in red
like a mistake in a symbol file. An entry or connector with a mistake is left out and the other links still work, but the
symbol window saves no links until the file is corrected.
