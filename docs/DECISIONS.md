# Tecton — decisions

Newest last. Each one says what was decided and why. If code and this file disagree, one of them is a bug.
The product brief is [CONCEPT.md](CONCEPT.md); what is built and what comes next is in [ROADMAP.md](ROADMAP.md).

## T1 — .NET 10, C# 14, one shared build file (Tom, 15 Dec 2026)
Every Tecton project targets `net10.0` (current LTS, supported to November 2028), set once in `Directory.Build.props`.
BadBuilding stays on `net8.0` for now, because Baltic Drive (Godot 4.7) needs it; a .NET 10 project references a
.NET 8 library without any trouble. Baltic Drive moves to Godot 4.8, which needs .NET 10 anyway (Tom), so nothing
will need to target two frameworks. The solution is `Tecton.slnx` (the XML solution format, SDK 9.0.200 or later).

## T2 — BadBuilding is referenced, not copied
The concept says Tecton *builds on* BadBuilding, and every style BadBuilding learns should reach Tecton without
copying code across. So `Tecton.Procedural` has a `ProjectReference` to BadBuilding's source, checked out **beside
Tecton** (`../BadBuilding`), the same convention as Baltic Drive (its D29). The build stops with a clear message
when it's missing; `-p:BadBuildingRoot=...` points elsewhere. BadBuilding's own lifted-not-referenced rule (its D2)
was for unrelated projects that move independently; Tecton is a front end for BadBuilding, so it follows it.
Only `Tecton.Procedural` sees BadBuilding: `Tecton.Core` doesn't know any generator exists, so a second engine (or a
replacement) only touches that project.

## T3 — A project is one readable JSON file (.tct)
UTF-8 JSON, snake_case, indented, empty lists left out, points as `[x, z]` on one line, rings on one line. It is
documented in [PROJECT_FORMAT.md](PROJECT_FORMAT.md) and versioned with `format` and `format_version`. Why:
- AI agents and scripts can read and write it without Tecton; people can read it in a diff.
- The same project always writes the same bytes, so git history means something.
- A misspelt field is an error with a line number, not silently ignored (an agent learns about its typo at once).
- A newer file is refused by an older Tecton, never half-read.
Saving goes through a temporary file and a rename, so a crash never leaves half a project. Large binary data
(textures, reference photos, imported meshes) will live beside the .tct file and be referenced by relative path,
when it exists.

## T4 — Nodes with permanent ids; buildings store decisions, not meshes
A project is a tree of nodes (`site`, `group`, `building` so far). Every node has an id that never changes
(`b_3f9a01c2`: a kind letter plus 8 random hex digits, short enough to type) and keeps its **origin** for life
(`handcrafted`, `procedural`, `osm`, `imported`, with the OSM way or relation and its tags).
A building stores its footprint, its *facts* (levels, height, roof, type, year…) and its generator settings (seed,
style, preset, stage seeds). Its geometry is never stored, only regenerated: a fact that is set is the author's
decision and always wins; a fact left empty is the generator's to infer. This makes the concept's hybrid workflow
safe from day one: change the seed, the style or a fact, and nothing the author decided is lost.
Hand-made geometry and per-element overrides (move this window, delete that balcony) will come as *edits layered on
the generated result*, keyed by BadBuilding's stable module ids, so regeneration replays them instead of losing them.
Locked nodes refuse every change except unlocking.

## T5 — Units and axes: metres, +X east, +Y up, +Z south
The same as BadBuilding (D1) and Baltic Drive, and glTF's right-handed axes, so nothing is flipped anywhere.
A node's transform is a position and a turn about +Y in degrees, counter-clockwise seen from above. Geographic
placement is optional (`geo`): a PROJ string, the projection coordinates of the project's (0, 0), and the licence
attribution. Baltic Drive's projection is Lambert conformal conic `+proj=lcc +lat_1=53 +lat_2=67 +lat_0=58 +lon_0=20`.

## T6 — One set of operations for the desktop app, the CLI and agents
Every change is an `IOperation` (add, remove, move, set property, batch) applied through `History`, which gives
undo and redo. Properties are one table (`Operations/Properties.cs`) with a key, a type, a description and a text
format, which drives both the app's property panel and `tecton set`/`tecton properties`. So the CLI can never
drift from the app: an agent and a person make exactly the same edit the same way.
An operation either changes the project completely or throws and changes nothing; the CLI saves only after success.
The CLI's `--json` prints one JSON object per command, errors included, and uses stable exit codes (CLI.md).

## T7 — Exports: Noor Interchange per asset, plus a placement manifest
Each building is exported as BadBuilding writes it: Noor Interchange v0.2 (GLB with LOD files, collision, markers,
recipe, metadata, validation and a `.noor.json` manifest). Tecton adds one `<project>.tecton-export.json`: where
every model's origin goes in project space, its turn, its asset id, its origin, and for OSM buildings which feature
it **replaces** (`"replaces": "osm:way/123"`), plus the geo reference and attribution. A game needs nothing from
Tecton to use these files. For Baltic Drive specifically, the OSM id is already the key its own D33 reserves for an
override layer; nothing in Tecton depends on Baltic Drive.
Asset ids are UUID v5 of the project id and node id under Tecton's namespace `3c0f6e2a-9d41-5b7e-8a26-71e4c5d0b9a3`
(fixed: never change it), so a node exports with the same identity forever, from any machine.

## T8 — The desktop app: Avalonia 12 (Tom, 15 Dec 2026)
Cross-platform C# UI, an Everforest palette over the Fluent theme (`App.axaml`, `Styles.axaml`), Inter font. The
3D viewport is Avalonia's `OpenGlControlBase` driven through Silk.NET's GL bindings, with one shader source for
desktop GL 3.3 and GLES 3.0 (Windows uses ANGLE). The app sits on `Tecton.Core` and `Tecton.Procedural` only,
like the CLI, and changes projects only through operations. Panels are fixed with splitters for now; real docking
(Dock.Avalonia) is a later step, once the panel set settles.
Generation runs off the UI thread on a snapshot of the project, cached per building by `Scene.Key` (the building
itself, where it stands, and its neighbours' outlines), so an edit regenerates that building and its neighbours,
never the whole site.

## T9 — Software OpenGL only on request
Avalonia refuses Mesa's software renderer (llvmpipe) because it is slow. Machines without a GPU (VMs, CI, Sage's
container) start Tecton with `TECTON_SOFTWARE_GL=1`; otherwise the viewport says plainly that it needs OpenGL instead
of staying blank. `TECTON_DEBUG=1` prints Avalonia's warnings and the renderer in use.

## T10 — Two programs, two names: `tecton` and `TectonStudio`
The CLI is `tecton` (what people and agents type). The desktop app's assembly is `TectonStudio`: `Tecton` and
`tecton` are the same file name on Windows and macOS, and one silently replaced the other in a shared folder.

## T11 — Pictures without a GPU: `tecton render`
A small software rasteriser (`Tecton.Procedural/Renderer.cs`) draws a project with the viewport's camera, light
and colours, and writes a PNG with no dependencies. Agents can look at what they built; the devlog gets pictures;
it runs anywhere. The camera (`Camera.cs`) and the scene meshing (`Scene.cs`) live in `Tecton.Procedural` so the app
and the renderer share them.

## T12 — Overlapping buildings are a warning, touching ones are normal
Footprints that share area get `buildings.overlap` (warning: it may be intended, e.g. while drawing). Footprints
that only share a wall are what streets are made of and become party walls (T2, BadBuilding D4).

## T13 — Direct manipulation previews, then commits once
Dragging a building, a corner, an edge or the rotate handle changes nothing in the project while the mouse moves:
the viewport draws a ghost outline (and edge lengths), and on release turns the drag into one operation (one undo
step, the same `SetProperty` the CLI would send). Esc cancels a drag. Why: generation is too slow to rerun on every
mouse move, a half-finished drag must never be saved or autosaved, and an agent looking at the history sees "moved
Kamienica 14 by 0, 9 m", not two hundred nudges. Rules: empty space orbits, a selected thing moves when dragged
(so orbiting over a crowded street still works), snapping follows the grid and existing corners, turns snap to 5°
(15° with Shift). Handles are Avalonia shapes over the 3D view, so they stay crisp and the same size at any zoom.

## T14 — Copies are new things
Duplicate, copy and paste give every copied node a new id (T4), and the copy of an OpenStreetMap building stops
being that building: its OSM reference is dropped (two models must never claim to replace one real feature, T7)
and its note says where it came from. "Duplicate" keeps the seed (a row of identical houses); "duplicate as
variants" gives new seeds (the same house, new details). The clipboard carries plain JSON (`tecton.clipboard`), so
copying between projects, or out to a text editor, just works. `tecton duplicate` does the same from the CLI.

## T15 — Reference pictures are authoring aids, not content
A `reference` node lays a picture flat on the ground at a real width (site plans, map screenshots, scanned floor
plans; concept §10, §11). It is never exported and is nobody's neighbour. The path is stored relative to the
project file when the picture lives beside it, so a project folder can be moved or shared whole; a missing picture
is a warning, not an error, and draws as a crossed outline. Pictures are decoded with SkiaSharp (already part of
Avalonia), capped at 4096 px.

## T16 — "Unsaved" means "different from the file"
`History.Position` identifies the state of the project (the last applied edit), and the document remembers it
when saving: undoing back to the saved state clears the unsaved mark, redoing sets it again. Work recovered from an
autosave stays unsaved until it is saved.

## T17 — OpenStreetMap import: features keep their identity, parts are the building
`Tecton.Core/Geo`: an OSM XML reader, the importer, the refresher, the downloader (no dependencies). Buildings come
from closed ways and multipolygon relations (outer ways joined end to end, courtyards as holes); every one keeps
its OSM type, id, version and tags, and its facts are read from the tags (`OsmFacts`, in the property table's
keys and formats). An outline with `building:part` features inside becomes a group of those parts (each tagged
`osm:part_of`), as OSM 3D renderers do: the parts carry the real heights, and BadBuilding is told which parts
belong together (D20). `entrance=*` nodes become doors. Features count when their centroid is inside the area.
Seeds come from the OSM id, so the same building looks the same in every project. Attribution is added to the
project. Exports name the feature a model `replaces` and, for parts, the building it is `part_of`.
Downloads use the main OSM API's `map` call by default (fine for a site; Overpass is optional) and identify
themselves only as Tecton.

## T18 — Streets are context, not content
Highways (not footways, paths or areas) are imported as `street` nodes with a half width from `width=*` or the
road class, grouped under "Streets", drawn in the viewport and in renders, and passed to BadBuilding as street
lines: that is what makes a kamienica's dressed front, shop windows and main door face the real street. They are
never exported (roads are the game's, concept §16).

## T19 — Projections in Tecton, checked against PROJ
Tecton implements the two projections it needs, ellipsoidal WGS84, without PROJ: Lambert conformal conic (Baltic
Drive's `+proj=lcc +lat_1=53 +lat_2=67 +lat_0=58 +lon_0=20`) and transverse Mercator (Krüger series). Both match
pyproj to 2 mm in the tests; anything else is refused rather than approximated. A project without a projection gets
a local transverse Mercator centred on its first import. The project's (0, 0) is put on a round number (10 m) near
the site, because single-precision positions hundreds of kilometres from the origin lose centimetres. With Baltic
Drive's projection, a project point plus `geo.origin` is exactly a Baltic Drive world position (x east, z = −north).

## T20 — Refresh keeps the author's work
`tecton osm refresh` and File › Refresh compare three versions of each OSM building: what was imported (the tags
and an outline fingerprint stored on the node), what it is now, and what the new data says. A fact or outline the
author never touched follows OSM; one the author changed stays, and if OSM changed it as well that is reported as a
conflict. Buildings gone from OSM are reported, never deleted; new ones are reported and can be added. Per-field
sources are therefore implicit (a fact equal to what the tags said is "from OSM") rather than stored, which keeps
the file simple. The fingerprint covers exactly what is stored (position and outline, bit for bit), so it never
flickers on rounding. A refresh is one undo step, and the app shows the report before applying anything.

## T21 — Terrain informs buildings; it isn't sculpted or exported
A `terrain` node is a regular grid of heights (metres above the project's datum, `geo.elevation`, set to the lowest
height rounded down when the first terrain arrives). Buildings sample it under every outline corner and pass the
heights to BadBuilding (its D5: the ground floor on the high side, the plinth down to the low side); streets,
outlines, handles and the drawing tool follow it; it is drawn in the viewport and in renders. It is never exported
and Tecton has no tools to sculpt it (concept §5, §7, §16: terrain is the game's or another tool's). Heights live in
the project file on one line, to the centimetre, so a project stays a single readable file.
Heights are downloaded from OpenTopoData (EU-DEM 25 m in Europe, SRTM 30 m elsewhere; any compatible server can be
named). The public service takes 100 points a request and one request a second, so Tecton paces its requests and caps
a grid at 2,500 samples, widening the spacing when needed. The terrain covers the buildings plus a margin, not the
streets: imported roads run on for kilometres. A footprint too small to build is now a warning, not an error: real
map data always has a few kiosks, and they shouldn't block an export.

## T22 — The map picker uses OSM tiles politely
The import dialog shows an OpenStreetMap tile map to pick the centre (and a Nominatim search to find a place by
name). Following the OSM tile and Nominatim usage policies: Tecton identifies itself, caches tiles on disk for a
week, fetches only what is on screen (at most four at a time), never prefetches, and always shows "© OpenStreetMap
contributors". `TECTON_TILE_URL` points it at another tile server (a company's own, or a commercial one) for heavier
use. Drawn on Avalonia's own drawing context: no map library needed for a picker.

## T23 — Shops where the map has them
Shop nodes (`shop=*` and shop-like amenities: cafés, pharmacies, banks, kantors…) inside or within 4 m of an outline
become that building's `shops`, which BadBuilding uses to place shop fronts (its D10). Where an imported area has no
shop nodes at all, `shops` stays unset and BadBuilding keeps guessing; where it has some, a building without one
really has none.

## T24 — Interiors come from BadBuilding, chosen per building
A building is an exterior only unless its `interior` says otherwise (interiors are big, and a street seen from a car
doesn't need them). `interior: generated` asks BadBuilding for rooms, doorways and furniture through its own `Shell`
(the exterior's outline, storeys, doors and every window: the interior follows the facade, BadBuilding D33).
`interior_seed` rerolls the interior without touching the facade; in a block of flats the walls follow the windows
and the staircase, so it mostly rerolls the furniture and whatever the plan leaves free. `furnished: false` leaves the
rooms empty. Where BadBuilding has no interior archetype yet (it has blocks of flats and houses; not tenements,
churches or offices) or the building has a courtyard, the building says why instead of getting a fake one: those
belong in BadBuilding, not in a Tecton workaround.
The interior is turned into a plan in project space (`InteriorPlan`: rooms, doorways, furniture), so the app and the
CLI never handle BadBuilding's own frames. Furniture keeps its separate shapes (BadBuilding D39: stand-ins a game may
swap for its own models), drawn with the rest.
Exports write `<name>.interior.glb` (the exterior's origin, so both models go at the same position; furniture as
child nodes with their kind) and `<name>.interior.json` (`tecton.interior`: rooms as polygons, doorways, furniture,
in that same space). Doorways are not GLB markers: Noor Interchange has no doorway marker, and calling them entrances
would send a game's players through every bathroom door.

## T25 — Looking inside: a cutaway, and a plan
The view's cutaway (C, and the storey list; Page Up/Down) slices every building that has an interior 1.4 m above the
chosen storey's floor, as an architect's plan cut does, and shows the interior there; buildings without one stay
whole. The GPU does it with a discard above the cut; `tecton render --cut <storey>` does the same in software. The
floor-plan tab draws the selected building's storey north up: rooms coloured by kind with names and areas, doorways,
furniture, a scale bar; clicking a room names it. Editing rooms by hand (moving walls, changing kinds) is the next
step, as edits layered on the generated plan like T4's.

## T26 — Plan edits are layered on the generated plan
The author can rename a room, make it another kind, and move, turn (quarter turns) or remove furniture. These are
stored on the building's `interior` as edits keyed by BadBuilding's stable room and piece ids, never as a copy of
the plan: the plan is regenerated and the edits replayed, like T4 and T20. Order: the plan is made unfurnished, room
kinds are changed, NoorFengShui furnishes for those kinds (a bedroom made a kitchen gets a counter and a fridge), then
pieces are moved, turned or taken away. Offsets are in the building's own plan, so they stay right when the building
moves or turns. Edits whose room or piece no longer exists (another interior seed, a reshaped outline) are reported as
`interior.stale_edit` and kept, never silently dropped; "Reset plan edits" clears them. Every change is one
`SetInterior` operation (one undo step) in the app's floor-plan editor and in `tecton plan`.
Moving walls, merging or splitting rooms and adding doors are not here: BadBuilding builds the interior's geometry
from its own internal room plan and has no way to take an authored one. That is a BadBuilding change (an authored
plan as input to its geometry stage), proposed for its own session, not something to imitate in Tecton.

## T27 — Furniture from a catalogue
The author can add pieces of furniture from a catalogue to any storey of a building with an interior. A catalogue is
plain JSON (`tecton.catalogue`, docs/CATALOGUE.md): libraries of items, each a size and a few boxes with a material
role, which is all BadBuilding's own pieces are made of (D39). Libraries come from three places, read at run time so a
new one needs no new Tecton: the built-in `tecton` library (37 pieces, from the double bed to the Frania washing
machine and the meblościanka), the user's (Tecton's data folder, `catalogues/`) and the project's own (`catalogues/`
beside the .tct, so a project carries the pieces it uses). A later library replaces an item of the same
`library/item` id. Libraries that can't be read are reported, never fatal.
An added piece is stored on the building's `interior.added` as an edit like T26's: which item, which storey, where
(the building's own plan) and which way it faces (degrees, counter-clockwise from above; 0 faces +z). Never a copy of
the mesh: the piece is rebuilt from the catalogue every time, after the generated furniture is placed, moved, turned
or removed. It becomes a furniture item like the generated ones (`added/<id>`, kind = the item id, the room it stands
in, its footprint and facing), so the plan, the cutaway, renders and exports treat it the same; the interior plan
export adds `item` (`library/item`) so a game can put its own model there. BadBuilding's roles (`f_wood`, `f_fabric`…)
take the building's own furniture look; other roles use the part's colour. An item missing from every library is an
`interior.stale_edit` warning and the piece is kept, as T26's edits are.
New pieces go in the middle of the picked room (else the storey's biggest proper room) squared up with its walls;
the author drags them from there. No automatic fitting against walls or other furniture yet: that is NoorFengShui's
job, and the right place for "put it against a wall" is BadBuilding, which knows where the walls are.

## T28 — Walking around inside, on BadBuilding's own physics
View › Walk (G, or the toolbar's Walk) puts the camera at eye level (1.6 m) outside the selected building's front door
(else the nearest front door; with none, the middle of the view), facing it. W A S D or the arrows walk, dragging
looks around, Q and E turn, Shift runs, Esc puts the camera back where it was. The status bar says where you are
(building, storey, room).
Nothing is faked for it: the walker stands on and bumps into BadBuilding's colliders, the same boxes a game gets for
its physics (walls with their door and window openings, floor slabs, the front steps, stair flights as tilted boxes,
one box per piece of furniture). A 25 cm radius walker steps up to 35 cm (stairs, a kerb, a rug) and falls down
anything higher; anything taller is a wall. Buildings without an interior are solid blocks; outside, the ground is the
terrain. The walking code (`Walker`, `WalkWorld`) lives in Tecton.Procedural, so it is tested without a window.
That made one fix necessary first: furniture moved, turned or removed in the plan (T26) and pieces added from the
catalogue (T27) now take their physics boxes and loot markers with them. Before, a moved bed left an invisible bed
behind for games to bump into. The furnished pieces' own boxes are recognised (NoorFengShui gives each piece exactly
one box on its footprint) and rebuilt from the final pieces.
Not yet: doors are always open (the exterior's front door panel is walked through), no jumping or crouching, no
collision with neighbours' outlines beyond solid blocks.

## T29 — Drawn floor plans: BadBuilding's plan, Tecton's edits
The author can move walls, split and merge rooms, and add or remove doorways. The plan is BadBuilding's own (its D48,
`AuthoredPlan`: rooms as rectangles in the interior's frame, doorways on the walls between them, stairs, the ways
in), kept on the building's `interior.plan` as BadBuilding writes it, and `interior.mode` becomes `authored`. Until
the first wall edit there is no plan in the file: the generator's is used, and edits start from it (so a reroll of
the interior seed still changes the rooms until you draw). `interior=generated` (or "Back to the generated rooms")
drops the drawn plan; room names, kinds and furniture edits stay, as edits by id.
The edits (`PlanEdits`, Tecton.Procedural) only keep the plan tidy; whether it can be built is BadBuilding's call:
every edit goes through `InteriorGenerator.Check` and a plan with errors is refused, with BadBuilding's reason in
plain words (ids cut to `s0/living0`), and nothing changes. So Tecton never builds a broken interior, and the rules
(game-scale doorways, stairs entered at their landing, every room reachable) live in one place.
* **Moving a wall** moves the whole straight run of wall it is part of (a T-junction's far side too, so rooms stay
  rectangles), the doorways in it, and a house's flight standing against it, with the same wall on every storey.
  Outer walls stay where the facade is.
* **Splitting** puts a new wall across the room's biggest rectangle (across the longer side by default), slid clear of
  doorways in its walls, with a doorway between the parts; the old room's doorways and way in go to whichever part
  they open into. The new room is `<id>+1`.
* **Merging** joins the second room's rectangles to the first; doorways between them go.
* **Doorways** are added on the longest wall two rooms share, 1.3 m wide where that fits, else 1.1 m (D11's least).
BadBuilding's warnings that a wall runs into a window are shown only for walls the author made: the generator's own
plans have many (its D33), and showing them the moment a plan is drawn would blame the author for walls they didn't
draw. The floor plan shows the walls between rooms (hover: orange; drag: where it will go, in 5 cm steps) and
doorways can be picked and deleted.
Kamienice (street-front tenements without a courtyard) get interiors from the same BadBuilding work (its D49), so
they can be drawn too. Courtyard buildings still get none.
Not yet: drawing a room from nothing, moving a staircase, walls that aren't straight lines of the frame.

## T30 — Doors that open
BadBuilding bakes its door leaves into the interior's mesh, standing open against the wall (and a front door's panel
into the facade, shut), with no physics: a walk went through every door. Tecton now takes them out of the meshes and
draws them itself as `DoorLeaf`s, hinged boxes with an angle (0 shut, 90 open):
* inside: where BadBuilding puts a leaf (its plan's doorways with `leaf`, hinged at the far end of the opening, swung
  against the wall in the doorway's second room), recognised by its triangles, so a decayed building's missing doors
  stay missing;
* the front doors: the exterior's `door` panel at each way in, hinged at one side, swinging into the building.
Nobody walking: leaves stand as BadBuilding drew them (inside open, front doors shut), in the app, the CLI's renders
and exports, so pictures don't change. Walking (T28): a leaf is a solid box where it stands; **E** (or Space) opens
or shuts the door ahead, walking into a shut one pushes it open; leaves swing in about half a second. Turning moved
from Q/E to the ← → keys for it (A/D step sideways). Everything goes back to as-built when the walk ends.
Without terrain, a walk gets a plain ground and a pale sky, so a door opens onto something.
The floor plan draws doors the architect's way (the leaf open, a dashed quarter circle from where it shuts). A picked
doorway can have its door taken out or put in, and swing into the other room (`AuthoredDoor.Leaf`, and its rooms
swapped, as BadBuilding swings a leaf into the doorway's second room): drawn-plan edits (T29), also
`tecton plan … door leaf|swing`.
Not yet: exports still carry the leaves baked open (a game animating doors needs them as their own nodes, a
BadBuilding question); hinges at the other end; double doors open as one leaf.

## T31 — Furniture against the wall
Catalogue pieces that stand against a wall (`against_wall`, T27) go there by themselves: added, they start against the
nearest wall of the room instead of in its middle; dragged and dropped with their nearest corner within 40 cm of a
wall, they snap to it (the plan shows where they will land while dragging; Alt drops them as they are); "Against the
wall" (and `tecton plan … furniture added/<id> --against-wall`) puts one at the nearest wall it fits. Snapped: back
flush with the wall's face (half a partition in from the wall's line between rooms, the room's edge at an outer
wall), front into the room, slid along the wall as little as it takes to stay inside the room, clear of doorways (10
cm each side) and of the furniture already standing in that strip (rugs don't count). No wall it fits against: it
stays where it was put, and the CLI says why.
`WallSnap` works on the floor plan alone, in the interior's frame (rooms are rectangles there, so walls run along its
axes; `InteriorPlan` carries the frame and each room's rectangles now), fast enough to run on every pointer move.
Free-standing pieces (tables, the Christmas tree) never snap; generated furniture isn't snapped (its edits are moves
and quarter turns, T26). Windows aren't avoided: a meblościanka in front of the window is a Polish tradition.

## T32 — Doors for games
Exports give games doors they can open. Every leaf Tecton swings (T30) is taken out of the baked meshes in the
exported files too and written as a node of its own: front doors in the exterior's GLB (LOD0 and LOD1, at the top
level), doors between rooms in the interior's GLB under the interior's node. Each is a `door_leaf` part standing as
built, carrying what a game needs in its Noor properties (`door`): the hinge (the asset's space, origin at its pivot),
the axis (+y), which way about it opens (`open_sign`, right-handed), the angle it stands at, its size, and for doors
between rooms the two rooms and the one it swings into. `<name>.interior.json` lists them all as `doors`, with ids
and storeys.
Why in Tecton and not BadBuilding: BadBuilding's GLB writer puts a node's origin at its mesh's centre and has no
pivots, and its facades bake door panels in a dozen styles; Tecton already finds every leaf, for all styles, to swing
them (T30). The hinge goes in the data instead of the node's origin, which every engine can use. If BadBuilding
models leaves of its own one day (its D15 says it doesn't yet), Tecton's exports can take them from there.
Noor Interchange has no part for a door leaf yet: these are `detail` parts of type `door_leaf`, and the proposal for
a proper part (and a door marker) is Noor's call. Buildings Baltic Drive generates itself at run time get none of this
(they don't come through Tecton).

## T33 — Moving the staircase
Staircases can be moved in a drawn plan (T29), dragged in the floor plan or `tecton plan … stairs [n] --move dx,dz`,
and BadBuilding checks the result like any other edit.
* A house's flight (BadBuilding's `straight` stair) moves anywhere in its room, on every storey at once (the well
  above is made from the same flight). BadBuilding builds a flight with its closed side against a wall at one of its
  sides (`WallAtU0`), so a moved flight snaps sideways to the nearer wall of its room (within half a metre) and its
  closed side goes there; farther from both, the move is refused.
* A block's or tenement's staircase (a `dogleg` core from the front wall) slides along the front wall only: its two
  side walls move with it on every storey, as T29's wall moves do (the whole straight wall, the rooms and doorways
  along it). It must still be behind its street door (BadBuilding's check), so it moves by a little, not across the
  building.
Moving walls now also moves a doorway in a wall that meets the moved one when the move would reach it: it keeps its
distance from the corner instead of being cut by the wall (a flat's hall door beside the staircase).
The plan draws stairs: a flight with a line a step and an arrow the way it climbs, a core outlined.
Not yet: turning a flight round, adding or removing staircases.

## T34 — Walking from the floor plan
Double-click a spot in a room of the floor plan (or "Walk from here" on a picked room) and the walk (T28) starts
there: on that storey's floor (the walker is placed looking no higher than 10 cm over it, so a spot on a bed puts you
on the floor and the first step pushes you clear), looking towards the room's middle, or along its longer side from
the middle. Walking already, a double-click goes there. While walking, the plan follows: a dot and a view cone mark
the walker in the selected building, and the plan's storey (and the storey list) changes as you climb the stairs.
The 3D view gets the keyboard back after a double-click in the plan.

## T35 — Turning a flight round
A house's flight can be turned round: it climbs the other way from the same place ("Turn it round" on the picked
stairs, `tecton plan … stairs --turn-round`). BadBuilding builds flights only up its frame's v axis, so this needed a
BadBuilding change: `AuthoredStair.Reverse` (its D50: steps, the walk-up ramp, the rail upstairs and the furniture
keep-out all follow it), in BadBuilding's `main` since badsadcode/BadBuilding#2. The plan's arrow follows the
flight. A block's staircase can't be turned (its landing is at the street door); a quarter turn (a flight along the
other axis) isn't there yet.

## T36 — A quarter turn for a house's flight
"Quarter turn" on the picked stairs (`tecton plan … stairs --quarter-turn`) turns a house's flight a quarter about its
middle: up the plan's v, along u, down v, along −u, and round again. BadBuilding builds flights along u with its D51
(`AuthoredStair.AlongU`), in BadBuilding's `main` since badsadcode/BadBuilding#3. The turned flight slides along its
climb to stay inside its room and goes against the nearer wall across it (any distance: a quarter turn rarely lands
against a wall). A flight is about four metres long and a house's hall about two and a half wide, so a quarter turn
usually wants the hall merged with the rooms beside it first; refused, it says so. Moving a flight (T33) now snaps on
the right axis for its direction.
Merging rooms (T29) now joins their rectangles where two make one (sharing a whole side, again and again):
BadBuilding wants a flight inside one rectangle of a room, and a merged room reads as the one room it is.

## T37 — Courtyard tenements: the front house
BadBuilding's D52 (in its `main` since badsadcode/BadBuilding#4) gives a kamienica built round a courtyard the
interior of its front house: the range along the street, ending at the yard, with the brama (the gate passage, its
D7) kept clear on the ground floor and flats running over it upstairs. The wings (oficyny) stay closed: their
staircases face the yard sideways, which BadBuilding's plans can't say yet (Noor's Q13). In Tecton:
* Walking treats what the interior doesn't fill as solid building (`SolidBlock`: the footprint less its yards and the
  interior's sections), so you can walk in through the brama, stand in the yard, and not walk through a closed wing.
  Where an interior meets the yard, nothing is in the way.
* A brama's gate leaves (its own parts, `gate`, drawn in the doors' colours) aren't mistaken for front doors any more.
* Walks start at a building's own front door (its staircase), not a shop's.
* The message for other buildings round a courtyard says only tenements get interiors so far.

## T38 — Courtyard wings
BadBuilding's D53 (in its `main` since badsadcode/BadBuilding#5) gives a courtyard kamienica's wings (oficyny)
interiors: every yard wall with a wing behind it gets a staircase door, and each wing is a section of its own with a
staircase at that door and flats one room deep beside it. A side wing's section is turned a quarter
(`AuthoredSection.Turn`) so its staircase starts at the yard and climbs away from it. Its rooms and doorways stay in
the plan's one frame, so Tecton's room and door edits work on wings unchanged. Only a staircase reads through the
turn:
* The plan draws a dogleg from its section's own core rectangle (`AuthoredSection.Core`), its arrow climbing away from
  the section's front.
* Dragging a dogleg slides it along its own section's front (across its arrow), and `MoveStairs` moves its side
  walls along the plan's u or v to match (a turned section's `U` is a v).
* Splitting a room keeps a way in with the part just inside the door on the section's own front.
* The staircase's hint says it stays behind its door from the street or the yard.
Wing doors are front doors like any other (shut until opened, T30): you can walk in from the yard. Courtyard
tenements' yard facades change: they gain those doors.

## T39 — The pokój berliński
BadBuilding's D54 (in its `main` since badsadcode/BadBuilding#6) joins a courtyard tenement's front-house flat
to the side wing's end room behind it, through a doorway between the two sections (cut through both outer walls,
open, no leaf). Such a doorway is kept in one section's storey and names a room of the other, so Tecton's edits look
for doorways on every section's storey of the same number:
* finding a doorway (picking it, a leaf, which way it swings) and taking it out work from either of its rooms;
* splitting a room hands it to the part on its side (reading past the outer wall's thickness), merging renames it;
* a split slides off it like off any doorway of the room.
Adding one by hand isn't offered ("two outer walls apart"), and a leaf in one is refused by BadBuilding with its
reason. You can walk through it from the front flat into the wing.

## T40 — The wings' shared WC
BadBuilding's D55 (in its `main` since badsadcode/BadBuilding#7) gives each landing in a courtyard tenement's wings a
shared WC (a bathroom of no flat) by the yard wall, and the wings' flats lose their own bathrooms. Tom chose a WC on
the landing over one on the real half landing, which would need rooms whose floor is between storeys (in BadBuilding
and in Tecton's floor plan, which shows one storey at a time). Nothing changed in Tecton: the WC is a room like any
other, and the L-shaped room round it is a room of two rectangles, which the plan already draws and edits.

## T41 — Tecton is the generator games run
Tom, 16 December 2026: games will use Tecton the way Baltic Drive uses BadBuilding today, as the library that
generates their buildings (all of Poland, over 17 million of them), not only as a studio whose exports they load.
Tecton is to have more styles, interiors for all of them, buildings made from scratch, a growing style library and
facades, texturing, stairwells and entrances designed in the studio. CONCEPT §15a records it, ROADMAP Milestone 4 the
work. Until that milestone starts, everything built from now on keeps to what it needs:
* the generator side (Tecton.Core, Tecton.Procedural) takes no dependency on the app or its UI;
* generation stays deterministic: the same inputs give the same building (no clocks, no unseeded randomness, no
  dependence on the order things happen to be loaded in);
* generator rules go where a game will run them (BadBuilding, until it moves into Tecton), not in the app.

## T42 — BadBuilding moves into Tecton
Milestone 4's first step (Tom: "Start Milestone 4: move BadBuilding into Tecton"). BadBuilding, the generator library
Baltic Drive calls (docs/BALTIC_DRIVE.md), is in this repository under `BadBuilding/`, taken whole from
badsadcode/BadBuilding's `main` as of its pull request #7 (e697b72) with all 80 commits of history (a git subtree:
`git log HEAD^2` from the merge, or `git log -- BadBuilding/` since).
* **Nothing in it changed.** Same folders, namespaces, public API, tests, CLI and docs; its decisions go on as D55,
  D56… in `BadBuilding/docs/DECISIONS.md`, Tecton's as T. So Baltic Drive moves by changing one project reference
  (`../Tecton/BadBuilding/src/BadBuilding.Core/BadBuilding.Core.csproj`), and only when Tom says.
* **Its own build settings.** `BadBuilding/Directory.Build.props` is empty on purpose: MSBuild stops at the nearest one,
  so Tecton's net10.0, C# 14, product name and version don't leak into BadBuilding's projects, which stay on net8.0
  until Baltic Drive moves to .NET 10.
* **One build.** `Tecton.slnx` holds BadBuilding's library, CLI and tests; `dotnet test Tecton.slnx` runs both suites.
  Tecton.Procedural references the library in-repo; `BadBuildingRoot` and the "clone it beside Tecton" check are gone.
* **The old repository** stays as it was at #7 until Tom archives it; changes to the generator go here from now on.
* Not moved into Tecton's own projects (`src/`): BadBuilding keeps its own folder so its history, docs and decision
  numbers stay readable, and games keep referencing a library with no dependencies.

## T43 — The safety net
Tom: "Start with the safety net". Games store no buildings, so with Tecton as their generator (T41, T42) every
change to it redraws Poland. BadBuilding's D56 adds the net in `BadBuilding/`: a fixed set of 368 game-like
buildings (every style, 90 interiors), their fingerprints in a golden file that any change to any building fails
against until accepted on purpose (`BADBUILDING_GOLDEN=accept dotnet test --filter Every_building_is_the_same`, and
the golden file committed with the change), tests that many threads give the same buildings as one and that saved
shells plan the same interiors, and `badbuilding bench`. In Tecton: `Interiors` no longer changes BadBuilding's static
`Furnish` switch under a lock of its own; it says `furnish` per call. From now on, a change to the generator comes
with its golden file, and its devlog says which buildings it changed.

## T44 — Interiors for socialist realism and brutalism
Tom: "Start interiors for socialist realism and brutalist blocks". BadBuilding's D57: socialist realism's blocks are
planned as tenements (staircases behind the street doors, enfilade flats, shops on the ground floor, a courtyard
block's street front), brutalism's blocks of flats as PRL blocks (and get a staircase every 26 m, which changes their
facades). Brutalist offices and civic buildings, and buildings whose ground floor is set back behind columns (an
arcade, pilotis), get none yet. In Tecton the panel says which of those it is, and courtyard buildings of either
tenement style get their interiors. The safety net (T43) showed 25 of its 368 buildings changing, all of them these
two styles, and they were accepted with the change.

## T45 — Tom's icons
Tom sent the icon pack (docs/ICONS.md's spec): 40 original outline SVGs and the logo, a masonry block. Wired in:
* **Drawn natively, no new package.** `Controls/Icon` reads an SVG from the app's resources once and draws it with
  Avalonia's own geometry: path, circle, rounded rect and groups with a transform (all the pack uses), fill and stroke
  inherited down the tree. `currentColor` is the control's inherited foreground, so an icon takes its button's colour
  (grey, green when a tool is on, dimmed when disabled) and follows the theme; fixed colours (the logo) stay as drawn.
* **Where:** the toolbar (icon and label, undo/redo/duplicate/delete icon only), the menus that have one, the project
  tree (one per kind of node), the floor plan's buttons (furniture, stairs, doorways, walls, walk from here, the
  resets), the seed dice in Properties, and the logo in the title bar, the window and the Windows executable
  (`ApplicationIcon`). The two Split buttons, told apart only by their icons now, say which way in their tooltips.
* **Kept:** the pack's README, manifest and contact sheet in `docs/icons/`. Tests check every icon the app names
  exists, the SVGs use only what the loader reads (no links, no scripts), and the files still match the manifest.

## T46 — Walls clear of windows in blocks of flats
Tom: "Walls clear of windows". BadBuilding's D58: the block planner (PRL blocks, contemporary apartments, brutalist
blocks of flats) now moves its walls between rooms off the windows, as the tenement's always did, and onto a mullion
where a ribbon of windows leaves nowhere clear. Warnings of walls running into windows across the safety net's
blocks: 2,629 → 746. Nothing changed in Tecton; the safety net (T43) showed 41 buildings' interiors changing (no
exterior), all block-planned, accepted.

## T47 — Ground floors behind columns
Tom: "Ground floors on columns". BadBuilding's D59: buildings whose ground floor stands back behind columns
(socialist realism's arcades, brutalism's pilotis) get interiors, the ground floor planned in its own outline
(`AuthoredStorey.Box`) so the colonnade stays open, the staircase's landing reaching back to the door behind the
columns. In Tecton the "set back behind columns" refusal is gone. A plan's storey with walls of its own reads and
writes with the rest; Tecton's wall dragging still keeps to the section's box (a ground floor's own outer walls aren't
draggable yet). The safety net showed 3 buildings changing (the brutalist blocks on pilotis), accepted.

## T48 — Offices and public buildings
Tom: "Offices and civic". BadBuilding's D60: office-style buildings and brutalism's offices and public buildings get
the corridor building inside (offices either side of a corridor behind the staircases, toilets, a meeting room a
storey, furnished). In Tecton the new kinds (office, meeting room, toilet, corridor) have their colours in the floor
plan and can be picked for a room; the "brutalist offices don't get interiors" message is gone. The office lobby is
now one storey outside, so the safety net showed the office-style buildings' exteriors changing too (12 buildings in
all), accepted.


## T49 — Schools, kindergartens and fire stations
Tom: "Schools and civic". BadBuilding's D61: the Civic style's buildings get interiors. Schools are corridor buildings
of classrooms (blackboard, teacher's desk, rows of pupils' desks), kindergartens of playrooms with a kitchen (most of
one storey, an entrance hall in place of the staircase), fire stations a garage behind the vehicle doors with a fire
engine at each, the staircase at the staff door and the village hall upstairs; the hose tower is kept out of the
rooms. In Tecton the new kinds (classroom, playroom, garage) have their colours in the floor plan and are furnished
kinds. The safety net showed exactly the 24 civic buildings changing, inside only, accepted. 8 of 15 styles have
interiors.

## T50 — Plans that pass their own check
Tom: "Fix the six failing plans". BadBuilding's D62. There were 18 once the real Warsaw samples were counted, with rooms
up to 4 m outside the building in the worst (L-shaped houses) and 1.0 m doors in one courtyard's rear house. Sections
now end at the outline's corners and are fitted inside leaning walls; L-shaped houses take the biggest rectangle inside;
the wall between two flats is chosen by planning the flats beside it. A new safety-net test keeps every generated plan
passing its own check. 48 buildings changed inside, accepted.

## T51 — Shops, and the move to Windows
Tom: "start working on it locally", then shops, "Shop style first". BadBuilding's D63 and D64.
* **Shops** have a style and interiors. In Tecton `shop` is in the style list, the room kinds `shop` and `backroom` have
  their colours in the floor plan and can be picked for a room, and walking in goes through the customers' door: the
  service door at the back comes last. 9 of 16 styles have interiors.
* **Line endings:** a `.gitattributes` at the root keeps text files LF on every machine. Git on Windows had turned the
  icons' into CRLF, so they no longer matched their manifest's hashes (T45).
* **The command line** writes numbers the same on every PC ("5.7 m"; "1.5,2", not "1,5,2"), as it already read them.
* **The Baltic Drive handoff** said nothing in the generator had changed since the move. That stopped being true with D57,
  so it now says which commit matches the old BadBuilding exactly, and to check against that one first.

## T52 — Factories and warehouses
Tom: "Start industrial halls". BadBuilding's D65: industrial buildings get their halls, with racks or machines, a low
office box in the corner, and stairs in works of several storeys. In Tecton the kinds `workshop`, `warehouse` and `changing`
have their colours in the floor plan and can be picked for a room. 10 of 16 styles have interiors.
* **`--walk` opens doors.** The app's scripted walk (for screenshots) stopped at the first shut door; it pushes doors open
  now, as walking by hand does.
* The two tests that used industrial halls as a style without interiors use farm buildings now.

## T53 — Places of worship
BadBuilding's D66: churches, Orthodox churches and mosques get interiors, so 13 of 16 styles have them. In Tecton the
kinds `nave`, `porch`, `sacristy`, `sanctuary` and `prayer_hall` have their colours in the floor plan and can be picked for a
room. Left without interiors: farm buildings, garages and the plain style.

## T54 — Every style has interiors
Tom: "Continue with farm buildings, garages and the plain style". BadBuilding's D67: 16 of 16. In Tecton the kinds `barn`,
`stable`, `greenhouse`, `hut` and `ward` have their colours in the floor plan and can be picked for a room.
* **Big doors are leaves.** A garage row's doors, a barn's board doors and a farm hall's rollers open and shut when
  walking, as front doors do (T30): the panel is found by what each style makes its doors of.
* The tests that needed a building without an interior use a shed too small to turn round in.

## T55 — The stubborn ones, and Baltic Drive waits
BadBuilding's D68: 361 of the safety net's 372 buildings have interiors, up from 326, by planning awkward shapes a second
time with the rules bent.
* **Baltic Drive waits** (Tom, 17 December 2026): the game switches to Tecton when Tecton is finished, or at least more
  polished. The handoff note is kept true until then.

## T56 — Finishing the interiors
Tom: "Finish the interiors". BadBuilding's D69: closed wings opened and churches vaulted.
* **Tests on GitHub.** Both suites run on Linux and Windows for every push (`.github/workflows/tests.yml`), so the buildings
  are known to be the same on both without anyone's own machine.

## T57 — Fences and walls
Tom: "The studio itself", and fences and gates first (concept §6). BadBuilding's D70 makes them; Tecton places them.
* **A node of its own**, `fence`, with its own properties:
  * `path`: a line of points in its own space;
  * `closed`, `style`, `height`, `seed`, `decay`;
  * `gates`, written `at:width:kind; …` in metres along the line.
  `style`, `height`, `seed` and `decay` are the same keys a building has, so `tecton set` and the properties panel work
  the same. A fence's style list is its own.
* **Drawing one:** the toolbar's Fence tool (N), or Add → Fence or wall, clicks along a line. Double-click or Enter
  finishes it; clicking the first point again closes it round. It starts as chain link, the commonest here.
* **On the ground:** the ground under each point goes to the generator, so a fence follows a slope or steps down it; the
  ground is part of its cache key.
* **Walking:** a fence is solid, one upright box per straight stretch between its gaps. Gates are open for now.
* **Export:** beside the buildings, `kind: "fence"` in the `.tecton-export.json`, with the same Noor set. `tecton add
  fence <file> --path "x,z x,z …"` adds one.
* **From the map:** a new site from OpenStreetMap brings in its barrier ways:
  * `fence` (by `fence_type`, then `material`), `wall` and `city_wall` (brick or plaster), and `railing`;
  * a way's `height` becomes the fence's;
  * gates come from the barrier nodes on the line (`gate`, `swing_gate`, `sliding_gate`, `wicket_gate`, `kissing_gate`,
    `entrance`), with their `width` where tagged.
  Hedges, kerbs and bollards aren't ours to build.
* Two icons drawn to Tom's spec (`draw-fence`, `node-fence`, docs/ICONS.md): his to replace. The icon test now allows
  icons added after his pack of 40.
