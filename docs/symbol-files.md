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
| `paths` | Line art. Give at least one path or image. |
| `images` | Pictures, drawn behind the paths. |
| `ports` | Connection points. Without any, lines share out the sides evenly. |
| `texts` | Upright text at fixed places. |
| `rotate` | `false` keeps the symbol upright. By default a symbol with ports turns to face its neighbours. |
| `usesLineColor` | `true` draws it in the colour of the pipe, duct or circuit. |
| `hideLabel` | `true` leaves out the label beside it, unless its category has a label pattern. |
| `anchors` | Named `[x, y]` points that are not connections, for symbols assembled from smaller ones. |

**Paths.** `data` uses `M x y` (move), `L x y` (line), `A rx ry angle large sweep x y` (arc) and `Z` (close), all in
capitals with the letter repeated before every point. `fill` is `None` (default), `Body` (the component's colour) or
`Solid` (the outline colour).

**Images.** Use `"file": "valve.png"` for a PNG or JPEG beside the symbol file, or `"typeImage": true` for the Type
Image of the component's family type in Revit. `width` and `height` default to the size of the symbol, `x` and `y` to
its centre. The picture keeps its proportions. When a type has no image, the paths are drawn alone; without paths
either, a plain frame is drawn.

```json
{
  "width": 60, "height": 60, "rotate": false,
  "images": [ { "typeImage": true } ],
  "ports": [ { "side": "Left" }, { "side": "Right" } ]
}
```

**Ports.** `side` is `Left`, `Right`, `Top` or `Bottom`. `at` is the position along that side, measured from its middle
(default 0). `flow` is `Any` (default), `In` or `Out`, and turns the symbol to suit the direction of flow. For
a tapered fitting, `wide` is `true` on the larger end (on a takeoff, the end on the duct) and `false` on the other. `name` must
be unique within the symbol.

**Texts.** `text` uses the label syntax: `{Mark}` for a parameter, `[Name]` for a property of the component, anything
else as written. Values follow changes in the model. `size` defaults to 10. Text does not resize the symbol, so leave
room for it.
