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
