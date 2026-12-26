---
description: "Visual language for schematics: line styles, symbols, labels, color-by rules"
---

# Schematic Style Guide

Hydronic systems are drawn as risers: `docs/riser-layout.md` holds the rules the user approved and wins over this page.

## Edge Styles

| Style | Meaning |
|---|---|
| **Solid line** | Modeled connectivity (verified by connector traversal) |
| **Dashed line** | Logical association only (system membership without modeled run) |

- Main runs: heavier line weight
- Branch runs: lighter line weight

## Symbol Map

| Category | Symbol | Description |
|---|---|---|
| Pump | Circle with arrow | Centrifugal pump symbol |
| Valve (gate) | Bowtie | Two triangles meeting at point |
| Valve (ball) | Bowtie with fill | Filled triangle pair |
| Valve (check) | Bowtie with bar | One-way indicator |
| Heat Exchanger / Coil | Rectangle with diagonal lines | Coil/HX symbol |
| Air Handling Unit | Large rectangle | AHU box |
| Air Terminal | Triangle | Diffuser/grille |
| Damper | Bowtie (duct variant) | Duct accessory |
| Panel / Panelboard | Rectangle with bus | Electrical panel |
| Breaker | Rectangle notch | Circuit breaker |
| Receptacle | Parallel lines | Electrical fixture |
| Instrument | Circle with letters | Instrument bubble (e.g., "TI" for temp indicator) |
| Junction (tee/wye) | Dot | Branch point, no label |
| Duct elbow, tee, cross | Plain bend or crossing | No flange ticks (those are piping) |
| Duct end cap | Flat plate across the line | |
| Duct takeoff | Boot, wide on the main | |
| Transition / reducer | Trapezoid | Wide end at the larger connection |

Symbol glyphs live in `src/SbPlus.Core/Symbols/SymbolLibrary.cs` as path data shared by the WPF pane and SVG
export; `SymbolResolver` maps components to them. To add a symbol, add a `SymbolKind` and its library entry.

## Inline Component Placement

Inline components (valves, dampers, instruments) are rendered **at parameter t** along their parent schematic edge.

- `t` is computed by the extractor: `(distance along run to component) / (total run length)`
- `t` ranges from 0.0 (at source end) to 1.0 (at target end)

Example: if `t = 0.3` on a horizontal edge from `(0, 0)` to `(100, 0)`, the component symbol centers at `(30, 0)`.

The edge is visually split at each inline component: source → component₁ → component₂ → target.

## Label Rules

| Element Type | Label Content |
|---|---|
| Equipment | Mark (preferred) or Name, plus system abbreviation |
| Inline Component | Mark (preferred) or Type Name |
| Terminal | Mark or Name |
| Edge (optional) | Pipe/duct size at midpoint |

- Truncate labels longer than 20 characters with ellipsis ("...")
- Labels should not overlap — the layout engine handles spacing; if overlap occurs, hide lower-priority labels at current zoom

## Color-By Modes

| Mode | Behavior |
|---|---|
| **Default** | All elements rendered in the system's accent color |
| **By size** | Gradient from cool (small) to warm (large) |
| **By system type** | Predefined color per system classification (e.g., hot water = red, chilled water = blue) |
| **By level** | Distinct color per level |
| **By parameter value** | User-selected parameter; gradient (continuous) or discrete (categorical) coloring |

## Legend

When any color-by mode is active (not "Default"), display a legend in the bottom-right corner of the viewer:
- Color swatch + label for each value/range
- Compact layout, semi-transparent background
- Dismissable by user
