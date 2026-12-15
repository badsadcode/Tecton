# Tecton

**An architectural authoring studio for game worlds.** Generate buildings, draw your own, bring in real ones from
OpenStreetMap, or mix all three, then export game-ready assets for any engine. One app for the human-built
environment, from the smallest shed to the deepest bunker. A [Bad Ideas Works](https://github.com/badsadcode) tool.

- **The plan:** [docs/CONCEPT.md](docs/CONCEPT.md) (the brief) and [docs/ROADMAP.md](docs/ROADMAP.md) (what's built, what's next)
- **The devlog:** [docs/devlog/index.html](docs/devlog/index.html), in plain words (served by GitHub Pages from `/docs`)
- **Why things are the way they are:** [docs/DECISIONS.md](docs/DECISIONS.md)

**Status: milestone 0, the foundation.** The project model, the `.tct` file, undo/redo, validation, generation
through [BadBuilding](https://github.com/badsadcode/BadBuilding) (all of its 15 styles), export, and the `tecton`
command line. The desktop app is next.

## Getting started

Tecton needs the **.NET 10 SDK** and **BadBuilding checked out beside it**:

```
some-folder/
├── BadBuilding/   ← git clone https://github.com/badsadcode/BadBuilding
└── Tecton/        ← this repository
```

```bash
dotnet build Tecton.slnx
dotnet test Tecton.slnx
dotnet run --project src/Tecton.Cli -- help
```

BadBuilding somewhere else? `dotnet build -p:BadBuildingRoot=/path/to/BadBuilding/`.

## Try it

```bash
dotnet run --project src/Tecton.Cli -- generate samples/ulica_prozna.tct
dotnet run --project src/Tecton.Cli -- export samples/ulica_prozna.tct --out out/street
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
where each model goes and, for OpenStreetMap buildings, which real building it replaces.

## Layout

| | |
|---|---|
| `src/Tecton.Core` | the project model, the `.tct` file, operations with undo/redo, validation. No dependencies |
| `src/Tecton.Procedural` | the bridge to BadBuilding: generation, styles, export |
| `src/Tecton.Cli` | the `tecton` command ([docs/CLI.md](docs/CLI.md)): `--json` everywhere, for scripts and AI agents |
| `tests/Tecton.Tests` | xUnit tests |
| `samples/` | example projects |
| `docs/` | concept, roadmap, decisions, [project format](docs/PROJECT_FORMAT.md), CLI, devlog |

## Conventions

Metres; +X east, +Y up, +Z south (glTF's axes, the same as BadBuilding and Baltic Drive). Every node has a
permanent id. Projects store decisions (footprints, facts, styles, seeds), never meshes: geometry is regenerated,
the same every time.

Licence: not chosen yet (Bad Ideas Works).
