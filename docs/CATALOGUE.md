# Furniture catalogues

Tecton adds furniture to interiors from **catalogues**: plain JSON files, one library each (DECISIONS T27). Nothing
is compiled in except the built-in library, so a new set of furniture is a new file, not a new Tecton.

## Where libraries come from

| Where | Who it's for |
|---|---|
| built in (`src/Tecton.Core/Catalogue/tecton.json`, library `tecton`) | everyone: 37 pieces, from beds to the Frania |
| your data folder: `%LOCALAPPDATA%\Tecton\catalogues\*.json` (Windows), `~/.local/share/Tecton/catalogues/*.json` (Linux) | you, in every project |
| `catalogues/*.json` beside the project's `.tct` | that project, and whoever you send it to |

Items are known as `library/item` (`tecton/kredens`). They are read in that order, so a later library with the same
name and item id replaces an item (your own `tecton/sofa`). A file that can't be read is listed (`tecton catalogue`,
and in the app's picker) and skipped; the others still load.

## The format

```json
{
  "format": "tecton.catalogue",
  "format_version": 1,
  "name": "bar",
  "description": "Things for the pub on Próżna",
  "items": [
    {
      "id": "jukebox",
      "name": "Jukebox",
      "name_pl": "Szafa grająca",
      "category": "leisure",
      "size": [0.8, 0.6, 1.5],
      "against_wall": true,
      "parts": [
        { "role": "f_wood_dark", "box": [0, 0.8, 0, 0.6, 0, 1.1] },
        { "role": "jukebox_glass", "color": "#e0a040", "box": [0.1, 0.7, 0.05, 0.55, 1.1, 1.5] }
      ]
    }
  ]
}
```

| Field | Meaning |
|---|---|
| `id` | lower case letters, digits and `_`; unique in the library. Games see it as the piece's `kind` |
| `name`, `name_pl` | what the picker shows; the Polish name is optional and searchable |
| `category` | groups the picker (`bedroom`, `living`, `kitchen`, `bathroom`, `office`, `decor`…; any word) |
| `size` | `[width, depth, height]` in metres: the piece's footprint and height |
| `against_wall` | `true` for things with a back (a wardrobe): they start against the nearest wall and snap to walls (DECISIONS T31); `false` for free-standing ones (a table), placed where you put them |
| `parts` | boxes, each `[a0, a1, d0, d1, y0, y1]`: across the width from the left, through the depth from the **back** (0) to the **front** (depth), and up from the floor. Handles and knobs may stick out of `size` by a few centimetres |
| `role` | the material. BadBuilding's furniture roles take the building's own look: `f_wood`, `f_wood_dark`, `f_fabric`, `f_fabric2`, `f_white`, `f_metal`, `f_black`, `f_kitchen`, `f_top`. Any other role uses `color` |
| `color` | `#rrggbb`, for your own roles (and as the fallback where a building has no furniture look) |

Boxes are the whole of it, on purpose: that is what BadBuilding's own pieces are (its D39 stand-ins), they read well
at game distances, and a game that wants better swaps in its own model for the `kind` (exports say which catalogue
item each added piece is).

## Using it

- In the app: Floor plan tab › **Add furniture…**, pick (search works in English and Polish), and the piece lands in
  the middle of the picked room, squared up with its walls. Drag it, **R** or ⟲ 90° turns it, ↺/↻ 15° turn it a
  little, Delete removes it. Everything is one undo step.
- From the command line:

```bash
tecton catalogue --project house.tct
```

```bash
tecton plan house.tct Dacha add tecton/christmas_tree --at -2,1.5 --angle 30
```

```bash
tecton plan house.tct Dacha furniture added/a1 --turn 1 --move 0.5,0
```
