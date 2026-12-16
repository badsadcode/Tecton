# The .tct project file (format version 1)

A Tecton project is one UTF-8 JSON file. Tecton reads and writes it; so can any script or AI agent. This page is the
contract. Decisions behind it: [DECISIONS.md](DECISIONS.md) T3–T5.

## Rules
- **snake_case** keys; **metres**; axes **+X east, +Y up, +Z south** (north is −Z).
- Plan points are `[x, z]`; 3D points `[x, y, z]`.
- Empty lists and maps, and unset (null) values, are left out. Missing means "empty" or "not given".
- **Unknown keys are an error** (with a line number). Comments (`//`) and trailing commas are accepted on reading,
  but Tecton doesn't write them back.
- A file whose `format_version` is newer than Tecton's is refused.
- The same project always serialises to the same bytes.

## Top level
| key | type | meaning |
|---|---|---|
| `format` | `"tecton.project"` | required |
| `format_version` | integer | `1` |
| `id` | UUID | the project's identity; part of every exported asset id |
| `name` | text | |
| `units`, `axes` | text | informational: always `"metres"`, `"+X east, +Y up, +Z south"` |
| `geo` | object | optional geographic placement (below) |
| `nodes` | list of nodes | the top level of the tree |

`geo`: `projection` (PROJ string), `origin` (`[x, z]` in projection metres of the project's (0, 0), +Z south),
`latitude`, `longitude` (of the same point), `elevation` (metres above sea level of the project's y = 0; terrain
heights are relative to it), `attribution` (list of text).

## Nodes
Every node has:

| key | type | meaning |
|---|---|---|
| `kind` | `site` \| `group` \| `building` \| `reference` \| `street` \| `terrain` | must come first in the object |
| `id` | text | permanent and unique in the project. Tecton makes `b_` / `s_` / `g_` + 8 hex digits; any unique text works |
| `name` | text | for people; not unique |
| `transform` | `{ "position": [x, y, z], "rotation": degrees }` | relative to the parent; rotation about +Y, counter-clockwise from above |
| `visible` | bool | hidden nodes are not exported and are no one's neighbours |
| `locked` | bool | refuses every change except unlocking |
| `source` | `{ "origin", "osm"?, "note"? }` | `origin`: `handcrafted`, `procedural`, `osm`, `imported`. `osm`: `{ "type": "way"\|"relation", "id", "version"?, "geometry"?, "tags": {…} }`; `geometry` fingerprints the outline as imported (DECISIONS T20) |
| `tags` | map text → text | the author's own metadata; Tecton never reads it |
| `children` | list of nodes | `site` and `group` only |

### `building`
| key | meaning |
|---|---|
| `footprint.outer` | the outline, `[[x, z], …]` in the building's own space, at least 3 points, last point not repeated |
| `footprint.holes` | courtyards and light wells, same form |
| `facts` | what is known: `type` (OSM building=*), `levels`, `height`, `min_height`, `roof` (OSM roof:shape), `roof_height`, `start_year`, `heritage`, `architecture`, `material`, `house_number`, `decay` (0–1). Unset = the generator infers it |
| `generator` | `engine` (`"badbuilding"`), `seed`, `style` (see `tecton styles`; unset = chosen from the facts), `preset`, `stage_seeds` (`{"facade": 7}` rerolls one stage) |
| `entrances` | `[{ "position": [x, z], "kind": "main" }]` doors on the outline |
| `shops` | `[[x, z], …]` shops mapped in or at the building; absent = unknown (the generator guesses), `[]` = none |
| `interior` | absent = an exterior only; `{ "mode": "generated" \| "authored", "seed"?, "furnished": true, "rooms"?, "furniture"?, "plan"? }`; `plan` (authored mode): the drawn floor plan, BadBuilding's own `AuthoredPlan` JSON as it is (its D48; camelCase keys, frame coordinates), so a newer BadBuilding reads it (DECISIONS T29); = rooms, doorways and furniture from BadBuilding (`seed` rerolls them without touching the facade). `rooms`: the author's edits, `[{ "id", "kind"?, "name"? }]`; `furniture`: `[{ "id", "offset": [x, z], "turns", "removed" }]`, the offset in the building's own plan (DECISIONS T26); `added`: pieces from the catalogue, `[{ "id": "a1", "item": "tecton/piano", "storey", "position": [x, z], "angle" }]`, the position (the piece's middle) in the building's own plan, the angle in degrees counter-clockwise from above, 0 = its front faces +z (T27, docs/CATALOGUE.md) |

The geometry is **not** in the file: it is generated from the above, the same every time.

### `reference`
A picture lying on the ground to trace over; never exported.

| key | meaning |
|---|---|
| `image` | the picture file, relative to the project file's folder (or absolute) |
| `width` | metres on the ground; the depth follows the picture's proportions |
| `opacity` | 0–1 (default 0.6) |

The picture's centre is the node's origin and its top edge faces north (−Z) before the node's rotation.

### `street`
A street's centre line, as context for the buildings beside it (they face it); never exported.

| key | meaning |
|---|---|
| `points` | `[[x, z], …]` in the node's own space, at least 2 |
| `half_width` | metres |

### `terrain`
The ground's shape under the site: a grid of heights the buildings stand on. Never exported.

| key | meaning |
|---|---|
| `corner` | `[x, z]` of the north-west sample, in the node's own space |
| `spacing` | metres between samples |
| `columns`, `rows` | grid size; columns run east, rows south |
| `heights` | `columns × rows` heights in metres above `geo.elevation`, row by row from the north, on one line |
| `dataset` | where the heights came from (informational) |

Between samples heights are bilinear; outside the grid the edge value carries on.

### Tags Tecton itself uses
| tag | on | meaning |
|---|---|---|
| `osm:part_of` | building | the OSM outline (`way/123`) this building:part belongs to; parts of one building stack |
| `osm:bbox` | site | the area it was imported from (`minlon,minlat,maxlon,maxlat`), for refreshes |

## Clipboard
Copying in the app puts `{"format": "tecton.clipboard", "nodes": [...]}` on the clipboard: the same node JSON as
above. Pasting gives every node a new id; copies of OSM buildings lose their OSM reference (DECISIONS T14).

## Example
```json
{
  "format": "tecton.project",
  "format_version": 1,
  "id": "25e07392-53dc-49f7-ba15-77aed80256e5",
  "name": "Ulica Próżna",
  "units": "metres",
  "axes": "+X east, +Y up, +Z south",
  "nodes": [
    {
      "kind": "site",
      "id": "s_a64691e7",
      "name": "Frontage",
      "transform": { "position": [0, 0, 0], "rotation": 0 },
      "visible": true,
      "locked": false,
      "source": { "origin": "handcrafted" },
      "children": [
        {
          "kind": "building",
          "id": "b_7e9e06ad",
          "name": "Kamienica 12",
          "transform": { "position": [0, 0, 0], "rotation": 0 },
          "visible": true,
          "locked": false,
          "source": { "origin": "handcrafted" },
          "footprint": { "outer": [[-11, 7], [11, 7], [11, -7], [-11, -7]] },
          "facts": { "levels": 5 },
          "generator": { "engine": "badbuilding", "seed": 1426496471, "style": "kamienica" }
        }
      ]
    }
  ]
}
```

## The export manifest (`<project>.tecton-export.json`)
Written by `tecton export` beside one folder per building (Noor Interchange files, see BadBuilding's README).
`format: "tecton.export"`, `format_version: 1`, `project`, `units`, `axes`, `geo`, `attribution`, and `assets`:
`node_id`, `name`, `kind`, `asset_id` (UUID v5, stable), `origin`, `replaces` (`"osm:way/123"` or absent), `part_of`
(`"osm:way/123"` for a building:part: the OSM building it belongs to), `status`
(`pass`/`warn`/`error`), `model` and `manifest` (relative paths), `position` (where the model's origin goes, project
space), `rotation` (degrees about +Y), `triangles`.

### Interiors in exports
A building with an interior also gets `interior: { "model", "plan" }` in its asset entry (or `interior: { "note" }`
saying why there is none): `<name>.interior.glb` has the same origin as the exterior's model, so it goes at the same
`position` and `rotation`. `<name>.interior.json` (`format: "tecton.interior"`) lists, in that same space (x east,
y up, z south, metres): `levels`, `storey_height`, `first_floor`; `rooms` (`id`, `kind`, `storey`, `flat`, `area`,
`floor`, `polygons`: `[[[x, z], …], …]`); `doorways` (`storey`, `position`, `normal`, `width`, `from`, `to` room ids or
"outside"); `furniture` (`storey`, `kind`, `room`, `footprint`, `facing`; pieces added from the catalogue have the id
`added/<id>` and `item`, the catalogue's `library/item`); `doors` (DECISIONS T32: every door leaf that swings,
front doors too: `id`, `storey`, `front`, `hinge` (`[x, y, z]`, the bottom of the hinge axis), `axis` (`[0, 1, 0]`),
`shut_direction` (from the hinge along the leaf when shut), `open_sign` (+1 or −1: the way about +y, right-handed,
that opens it), `angle` (how it stands in the model: 0 shut, 90 open), `open_angle` (90), `width`, `height`,
`thickness`, and for a door between rooms `from` and `to`, the room it swings into).

### Doors in the models
Door leaves are nodes of their own (T32), not part of the walls: the front doors in `<name>.glb` (and its LOD1),
the doors between rooms in `<name>.interior.glb`, under the interior's node. Each is a `door_leaf` part standing as
built (front doors shut, the rest open) with the same `door` object as in `doors` above in its Noor properties
(`extras.noor.props.door`, hinge in the asset's space). To swing one, turn the node about the vertical line through
`hinge` by `open_sign × (target − angle)` degrees.

### Placing exports in a game's world
`geo.projection` and `geo.origin` say where project space is: a point `(x, z)` is projection coordinates
`(x + origin.x, z + origin.z)` with z pointing south. With Baltic Drive's projection that sum **is** a Baltic
Drive world position (its X east, Z = −north), so `position + origin` places a model directly in that world.
