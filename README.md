# Tecton

**An architectural authoring studio for game worlds.** Generate buildings, draw your own, bring in real ones from
OpenStreetMap, or mix all three, then export game-ready assets for any engine. One app for the human-built
environment, from the smallest shed to the deepest bunker. A [Bad Ideas Works](https://github.com/badsadcode) tool.

- **The plan:** [docs/CONCEPT.md](docs/CONCEPT.md) (the brief) and [docs/ROADMAP.md](docs/ROADMAP.md) (what's built, what's next)
- **The devlog:** [docs/devlog/index.html](docs/devlog/index.html), in plain words (served by GitHub Pages from `/docs`)
- **Why things are the way they are:** [docs/DECISIONS.md](docs/DECISIONS.md)

**Status: milestone 2, real places.** Import real buildings and streets from OpenStreetMap (File › Import, or
`tecton osm import`), refresh them later without losing edits, in Baltic Drive's projection or a local one, on real terrain. Blocks of flats and houses can have generated interiors: rooms, doors and furniture (plus your own from a catalogue), in a cutaway
and a floor plan, exported beside the exterior. A desktop app (Tecton Studio) with a 3D viewport, footprint drawing,
direct manipulation (corners, moving, turning), multi-selection, duplicate/copy/paste, reference pictures to trace,
a properties panel, undo/redo and autosave, on top of the project model, the `.tct` file, generation through
BadBuilding (all 16 of its styles; in this repository since T42, under `BadBuilding/`), game export and the `tecton`
command line.

## Getting started

Tecton needs the **.NET 10 SDK** (and the .NET 8 runtime for BadBuilding's own tests). BadBuilding, the generator
library games call, lives in this repository under `BadBuilding/` (T42): its library and tests build and run with the
rest.

```bash
dotnet build Tecton.slnx
dotnet test Tecton.slnx
dotnet run --project src/Tecton.Cli -- help
```

A game uses the generator as Baltic Drive does: a project reference to
`BadBuilding/src/BadBuilding.Core/BadBuilding.Core.csproj` (.NET 8 for now, no dependencies). See
[docs/BALTIC_DRIVE.md](docs/BALTIC_DRIVE.md).

## Try it

The desktop app:

```bash
dotnet run --project src/Tecton.App -- samples/ulica_prozna.tct
```

| | |
|---|---|
| click / Ctrl+click | select / add to the selection (also in the tree) |
| drag empty space | orbit (right or middle button: pan; wheel: zoom) |
| drag the selection | move it · the round handle turns it (Shift: 15° steps) |
| drag a yellow corner | reshape · drag an edge's dot: add a corner · Alt+click a corner: remove it |
| **B** | draw a new footprint: click the corners, click the first one again to finish |
| **T** / **P** / **F** | top view / perspective / frame the selection |
| Ctrl+D / Ctrl+Shift+D | duplicate / duplicate as variants (new seeds) |
| Ctrl+C, X, V · Ctrl+Z, Y | clipboard · undo, redo |
| **C** · Page Up/Down | cutaway: look inside buildings with interiors · change storey (the Floor plan tab follows) |
| **G** · double-click in the floor plan | walk in through the selected building's front door, or from that spot, at eye level (the plan shows where you are): W A S D (↑ ↓ too), ← → turn, drag to look, **E** opens and shuts the door ahead (or just walk into a shut one), Shift runs, Esc comes back |
| Floor plan tab | click a room to rename it or change its kind; drag furniture, **R** turns it, **Delete** removes it; **Add furniture…** picks from the catalogue ([docs/CATALOGUE.md](docs/CATALOGUE.md)), wardrobes and the like snap to walls (Alt: they don't); drag a wall between two rooms to move it, or the stairs; a picked room can be split, merged with a neighbour or get a doorway; a picked doorway goes with **Delete**, or gets a door (or loses it) and swings the other way |

Add › Reference image… lays a site plan or map screenshot on the ground to trace over. **Ctrl+I** imports a real
area from OpenStreetMap: pick it on the map or search a place, and tick "ground heights" to stand it on real terrain. On a machine without a GPU,
set `TECTON_SOFTWARE_GL=1` first.

The command line:

```bash
dotnet run --project src/Tecton.Cli -- generate samples/ulica_prozna.tct
dotnet run --project src/Tecton.Cli -- export samples/ulica_prozna.tct --out out/street
dotnet run --project src/Tecton.Cli -- render samples/ulica_prozna.tct --out street.png
```

Or build a street from nothing:

```bash
tecton new street.tct --name "Ulica Próżna"
tecton add building street.tct --name "Kamienica 12" --rect 22x14 --levels 5 --style kamienica
tecton add building street.tct --name "Kamienica 14" --rect 18x14 --at 20,0 --levels 4
tecton set street.tct "Kamienica 14" decay=0.4 start_year=1902
tecton export street.tct --out out/street
```

Each building is exported as [Noor Interchange](https://github.com/badsadcode/NoorEngine/blob/main/docs/interchange/NOOR_INTERCHANGE.md)
files (GLB with LODs, collision and door markers, plus manifests) and one `<project>.tecton-export.json` that says
where each model goes and, for OpenStreetMap buildings, which real building it replaces. Buildings with interiors add
an interior GLB and plan; their doors are nodes of their own with their hinges, so a game can open them
([project format](docs/PROJECT_FORMAT.md#doors-in-the-models)).

## Layout

| | |
|---|---|
| `src/Tecton.Core` | the project model, the `.tct` file, operations with undo/redo, validation. No dependencies |
| `src/Tecton.Procedural` | the bridge to BadBuilding: generation, styles, export, scene meshes, the software renderer |
| `src/Tecton.App` | the desktop app, Tecton Studio (Avalonia + OpenGL) |
| `src/Tecton.Cli` | the `tecton` command ([docs/CLI.md](docs/CLI.md)): `--json` everywhere, for scripts and AI agents |
| `tests/Tecton.Tests` | xUnit tests |
| `samples/` | example projects |
| `docs/` | concept, roadmap, decisions, [project format](docs/PROJECT_FORMAT.md), CLI, devlog |

## Conventions

Metres; +X east, +Y up, +Z south (glTF's axes, the same as BadBuilding and Baltic Drive). Every node has a
permanent id. Projects store decisions (footprints, facts, styles, seeds), never meshes: geometry is regenerated,
the same every time.

Licence: not chosen yet (Bad Ideas Works).
