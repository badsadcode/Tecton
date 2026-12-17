# Icons for Tecton Studio

> **Delivered and wired in (16 December 2026, T45).** Tom's pack: 40 original SVGs to this spec in
> `src/Tecton.App/Assets/icons/`, the logo (SVG, 1024 px PNG, Windows .ico) in `src/Tecton.App/Assets/app/`, its
> README, manifest (with checksums) and contact sheet in [docs/icons](icons/). The app draws them itself
> (`Controls/Icon`): outlines in the button's own colour, so grey normally and green when a tool is on. The list below
> is the spec they were made to; a new icon follows it and goes in the same folder (the tests check the app names only
> icons that are there, and that the pack's files are unchanged).

Today the app's buttons use text symbols (⬉ ⬠ ▭ ↶ ✕ 🎲 🚶 …). They work, but they look different on every computer
and some don't exist in every font. Real icons would make the app look like one thing. This is the list, and how
they should be made so they all look like a family.

## How to make them

| | |
|---|---|
| **Format** | SVG, one file per icon |
| **Canvas** | `viewBox="0 0 24 24"`, the drawing inside a 2 px margin (so in 2..22) |
| **Style** | outline: strokes 1.75 px wide, round ends and round corners; no shadows, gradients or text |
| **Colour** | one colour only, written as `currentColor` (`stroke="currentColor"`, and `fill="currentColor"` for the odd small solid bit). The app colours them itself: grey normally, green when a tool is on, and they follow the theme |
| **Size** | must still read at 16 × 16 px on screen (the toolbar shows them at 18) |
| **Names** | exactly the file names below, lower case |
| **Where** | drop them in `src/Tecton.App/Assets/icons/` (or send them to me in the chat) and I'll wire them in |

**The easiest way:** take all of them from one free icon set, so the style matches without effort. Two good ones that
have nearly all of these and allow use in any project:

* **Tabler Icons** (tabler.io/icons), MIT licence, outline style, 24 px, 2 px stroke (fine: I can thin it).
* **Lucide** (lucide.dev), ISC licence, same idea.

If you take them from a set, keep its licence file with them (`Assets/icons/LICENSE`); the app's About box will
credit it. Mixing sets is OK only if they're the same style (outline, round ends).

## The list

### Toolbar

| File | Button | What it means | Idea |
|---|---|---|---|
| `select.svg` | Select | pick and move things | a mouse pointer arrow |
| `draw-footprint.svg` | Draw footprint | draw a building's outline corner by corner | a polygon with dots on its corners |
| `rectangle.svg` | Rectangle | drop a rectangular building | a rectangle with dots on its corners |
| `undo.svg` | Undo | | a curved arrow back (left) |
| `redo.svg` | Redo | | a curved arrow forward (right) |
| `duplicate.svg` | Duplicate | copy the selection | two overlapping squares |
| `delete.svg` | Delete | | a cross, or a bin |
| `reroll.svg` | Reroll | a new random variation (also beside the seed boxes) | a die |
| `perspective.svg` | Perspective | the 3D view | a cube in perspective |
| `top.svg` | Top | the plan from above | a square seen from above with a small compass N, or a grid |
| `frame.svg` | Frame | zoom to fit the selection | four corner brackets |
| `cutaway.svg` | Cutaway | slice the buildings to see inside | a house with its top cut off (a horizontal line through it) |
| `walk.svg` | Walk | walk inside at eye level | a walking person |

### The project tree (what kind of thing each line is)

| File | What | Idea |
|---|---|---|
| `node-building.svg` | a building | a house |
| `node-site.svg` | a site (a plot holding buildings) | a plot outline / a map pin on a square |
| `node-group.svg` | a group | a folder, or stacked squares |
| `node-reference.svg` | a reference picture to trace | a picture (mountain and sun in a frame) |
| `node-street.svg` | a street | a road with a dashed middle line |
| `node-terrain.svg` | ground heights | hills / contour lines |

### Floor plan: furniture

| File | Button | Idea |
|---|---|---|
| `add-furniture.svg` | Add furniture… | an armchair (or sofa) with a small + |
| `turn-90.svg` | Turn (a quarter) | a curved arrow going a quarter of a circle |
| `turn-left-15.svg` | ↺ 15° | a small curved arrow anticlockwise |
| `turn-right-15.svg` | ↻ 15° | a small curved arrow clockwise |
| `remove.svg` | Remove | a cross (the same as `delete.svg` is fine) |
| `put-back.svg` | Put it back as generated / Bring back removed | an arrow going back into a box, or a "restore" arrow |
| `against-wall.svg` | Against the wall | a box pushed against a thick vertical line, a small arrow towards it |

### Floor plan: rooms, walls and doors

| File | Button | Idea |
|---|---|---|
| `split-across.svg` | Split ▥ | a rectangle with a vertical line through the middle |
| `split-along.svg` | Split ▤ | a rectangle with a horizontal line through the middle |
| `merge.svg` | Merge | two rectangles becoming one (two boxes with an arrow, or a dashed line disappearing) |
| `add-doorway.svg` | + Doorway | a wall with a gap and a small + |
| `remove-doorway.svg` | Remove doorway | a wall with a gap and a small × |
| `door.svg` | Put a door in it / Open doorway | a door (the architect's symbol: a line and a quarter circle) |
| `door-swing.svg` | Swing into the other room | the architect's door symbol with a two-way arrow |
| `walk-here.svg` | Walk from here | a walking person with a map pin, or the same as `walk.svg` |
| `reset-plan.svg` | Back to the generated rooms / Reset plan edits | a circular "reset" arrow |

### Floor plan: stairs

| File | Button | Idea |
|---|---|---|
| `stairs-turn-round.svg` | Turn round | stairs with a two-way (up/down) arrow |
| `stairs-quarter-turn.svg` | Quarter turn | stairs with a quarter-circle arrow |

### Menus (nice to have)

| File | Menu | Idea |
|---|---|---|
| `import-osm.svg` | Import from OpenStreetMap | a folded map |
| `export.svg` | Export for games | a box with an arrow out of it |
| `terrain.svg` | Add › Terrain from elevation data | hills (the same as `node-terrain.svg` is fine) |

### Added since the pack

Drawn by Sage to the same spec when a feature needed one; Tom may replace any of them (keep the file name).

| File | Where | What it means | Drawn as |
|---|---|---|---|
| `draw-fence.svg` | toolbar, Add menu | draw a fence or a wall (T57) | two pickets on two rails, and a small plus |
| `node-fence.svg` | project tree | a fence or a wall | three pickets on two rails |

## The app's own icon (optional, a different job)

The icon on the taskbar and the window: **Tecton's logo**. This one is colour, not outline.

* A square picture, **1024 × 1024 px PNG** (I'll make the smaller sizes and the Windows `.ico` from it), plus the
  SVG if you have one.
* It should still read at 16 × 16 px: one simple shape, no text.
* Today the title bar shows a small cube next to the word TECTON; a cube or a stylised building block fits the name
  (Tecton: tectonic, a builder). Colours from the app's theme look at home: green `#a7c080`, sand `#dbbc7f`, dark
  `#2d353b`.
