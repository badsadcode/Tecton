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

## Milestone 1 — the window (next)
The desktop app's first real version: open, edit and save the same `.tct` files the CLI makes.
- Avalonia shell (T8, to confirm), Everforest theme, dockable panels: project tree, properties, 3D viewport.
- 3D viewport showing generated buildings (orbit, pan, zoom, perspective/orthographic, top view).
- Property panel driven by the property table; undo/redo; autosave and recovery.
- Draw a footprint in the top view with grid snapping and exact dimensions.
- Style picker with descriptions; regenerate on change, with the seed "reroll" button.
- `tecton render`: a headless picture of a project, for agents and the devlog.

## Milestone 2 — real places
- OSM import: a local `.osm`/`.pbf` file or an area downloaded online; select buildings on a map.
- Facts remember their source per field (mapped, author, inferred) so a refresh can tell an edit from old data.
- Refresh from OSM keeps edits and reports conflicts instead of overwriting.
- Neighbour context from outside the selection (streets, buildings not imported) and ground heights.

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
