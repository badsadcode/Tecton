# Tecton — roadmap

The full wish list is [CONCEPT.md](CONCEPT.md). This file says what is built, what is next, and in which order.
The order follows one rule: **every milestone ends with something Tom can use**, and the GUI and the CLI stay level.

## Milestone 0 — the foundation (done, 15 December 2026)
- [x] Solution on .NET 10 (T1), BadBuilding referenced from `../BadBuilding` (T2).
- [x] The project model: sites, groups, buildings with permanent ids, origins, facts and generator settings (T4).
- [x] The `.tct` file: readable, stable, strict, versioned, saved atomically (T3, PROJECT_FORMAT.md).
- [x] Operations with undo/redo, locking and atomic batches; one property table for app and CLI (T6).
- [x] Validation of the model (footprints, holes, facts, ids).
- [x] BadBuilding bridge: every BadBuilding style, the project's other buildings as neighbours (party walls work
      across sites and rotations), OSM identity carried through.
- [x] Export: Noor Interchange per building plus a placement manifest with `replaces` (T7).
- [x] The `tecton` CLI: new, info, project, add, set, get, remove, move, validate, generate, export, styles,
      properties; `--json` everywhere, stable exit codes (CLI.md).
- [x] 44 tests; devlog page started.

## Milestone 1 — the window (done, 15 December 2026)
The desktop app's first real version: open, edit and save the same `.tct` files the CLI makes.
- [x] Avalonia 12 app (T8), Everforest theme; project tree, 3D viewport, properties and problems panels with splitters.
- [x] OpenGL viewport: orbit, pan, zoom, perspective and top (orthographic) views, framing, click to select,
      selection highlight, footprint outlines, grid; generation in the background, cached per building.
- [x] Properties panel from the property table (T6): text, toggles, style and roof pickers, inline refusals.
- [x] Undo/redo, delete, reroll seed; New/Open/Save/Save As; unsaved-changes prompts; autosave every 30 s and
      recovery on the next open (also for never-saved projects).
- [x] Draw a footprint: grid snap, corner snap, 15° steps with Shift, live length and angle, Backspace and Esc.
- [x] Export from the app; problems list including overlapping buildings (T12).
- [x] `tecton render`: a picture of a project without a GPU (T11).
- [x] Tested end to end by a robot mouse on a virtual screen (Xvfb + xdotool); 56 tests.
- [ ] Not yet: dockable/rearrangeable panels and saved layouts; customisable shortcuts.

## Milestone 1½ — hands on (done, 16 December 2026)
- [x] Drag corners to reshape, drag an edge's middle to add a corner, Alt+click to remove one (T13).
- [x] Drag the selection to move it; a rotate handle with 5°/15° snapping; Esc cancels; one undo step per drag.
- [x] Edge lengths in the top view and while reshaping.
- [x] Multi-selection (Ctrl+click in the view or the tree, Ctrl+A); the properties panel edits shared properties of
      everything selected ("mixed" where they differ); delete, reroll, move and duplicate work on the selection.
- [x] Duplicate (Ctrl+D), duplicate as variants with new seeds (Ctrl+Shift+D), cut, copy and paste between
      projects through the clipboard (T14); `tecton duplicate`.
- [x] Reference pictures at real scale to trace over (T15); `tecton add reference`.
- [x] Undoing back to the saved state clears "unsaved" (T16).
- [x] 68 tests, and every feature above driven by a robot mouse on a virtual screen.

## Milestone 2 — real places (first cut done, 16 December 2026)
- [x] OSM import from a local `.osm` file or downloaded (OSM API or Overpass) around a point (T17).
- [x] Buildings, multipolygons with courtyards, building parts grouped under their outline, entrances, facts from
      tags, OSM identity, attribution; streets as context that facades face (T18).
- [x] Projections: Lambert conformal conic (Baltic Drive) and transverse Mercator, checked against PROJ; project
      origin near the site (T19). `tecton geo` converts between latitude/longitude and project coordinates.
- [x] Refresh that keeps edits and reports conflicts, gone and new buildings (T20).
- [x] Exports say which OSM feature each model replaces, and which building a part belongs to.
- [x] App: File › Import from OpenStreetMap (Ctrl+I) and Refresh, with a report before applying. 97 tests.
- [x] Pick the area on a map in the app, with place search (T22).
- [x] Terrain: heights downloaded (OpenTopoData: EU-DEM, SRTM), buildings standing on slopes, everything following
      the ground in the viewport and renders (T21); `tecton terrain`, `osm import --terrain`, Add › Terrain.
- [x] Shops from the map decide shop fronts (T23). 108 tests.
- [ ] Next: `.osm.pbf` files; terrain from a local DEM (GeoTIFF/ASCII grid) or from Baltic Drive's own heights;
      neighbours outside the imported area; picking streets in the viewport.

## Milestone 3 — making it yours
- Edits layered on generated buildings (T4): move, hide, replace or add an element; survives regeneration.
- Floor plans: a 2D plan per floor, rooms, interior walls and doors, using BadBuilding's interior generator.
- Façade view with per-wall pattern control.
- Fences, walls and gates along paths; ground surfaces (paving, slabs).

## Later, in roughly this order
External style and component libraries (concept §8), materials and texturing (§9), handcrafted geometry tools
(§2), underground levels (§5), standalone structures (§6), sites and compounds at scale (§7), more export formats
and per-engine profiles (§14), reference images and photos (§10).

## Not Tecton's job
Terrain, landscape, gameplay, traffic, NPCs (concept §16). Changes inside Baltic Drive happen in Baltic Drive's
own sessions; Tecton only promises files it can read.
