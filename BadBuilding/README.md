# BadBuilding

> **BadBuilding lives in [Tecton](../README.md) now** (16 December 2026, Tecton's T42). This folder is the whole of
> github.com/badsadcode/BadBuilding as of its pull request #7 (e697b72), history included, and its development goes on
> here: same library, same namespaces, same API, its decisions still numbered D in [docs/DECISIONS.md](docs/DECISIONS.md).
> Games reference `BadBuilding/src/BadBuilding.Core/BadBuilding.Core.csproj` inside a Tecton checkout.

A procedural **building generator** library: a footprint plus a few facts in, a whole building out, deterministic from a
seed. Engine-agnostic C# (.NET 8, no dependencies), built for Baltic Drive's Mazowsze first and meant to become a
reusable DLL for other Bad Ideas Works tools. Ideas and code lifted from
[BadShip](https://github.com/badsadcode/BadShip) and [BadLevel](https://github.com/badsadcode/BadLevel).

**Status: milestones 2 and 3 of [the roadmap](docs/ROADMAP.md) under way.** Exteriors for most of Mazowsze's
building types; interiors on demand for blocks of flats, houses and street-front tenements, from generated or authored
floor plans.

## What it does now

- **Footprint + context in:** outer ring and holes, levels, height, type, roof, mapped entrances, house number, plus
  neighbouring footprints, street lines and ground heights round the outline.
- **Reads the site first:**
  - every wall edge is classified as *street*, *side*, *courtyard*, *party* (a neighbour abuts it: no windows) or
    *sliver* (a gap too narrow to look into);
  - the ground floor sits on the high side of a sloped lot and the plinth reaches the low side.
- **Styles with grammar, not random greeble:**
  - **PRL panel block:** panel joints, one window per bay, balconies stacked in columns, glass-block staircase strips
    over each entrance, entrance canopies, flat roof with parapet and lift machine rooms.
  - **Kamienica:** the pre-war tenement in a frontage: a dressed street front (surrounds, string course, cornice,
    attic, shop fronts, a brama) against a plain yard side, brick firewalls with chimneys, three ornament levels.
  - **Plain:** the fallback for everything else.
- **Courtyards can be reached:** every courtyard gets a gate passage (brama przejazdowa) or a pedestrian passage cut
  through the ground floor, plus a staircase door; validation flags any yard nobody can get into.
- **Honest about what it guessed:** every attribute is marked `osm`, `request` or `inferred`.
- **Fails safely:** degenerate, self-intersecting, tiny or too-thin footprints are reported with a reason and a fallback,
  never built outside the outline.
- **Out, in [Noor Interchange v0.2](https://github.com/badsadcode/NoorEngine/blob/main/docs/interchange/NOOR_INTERCHANGE.md):**
  - `<name>.glb` (LOD0): origin at the bottom centre of the footprint; parts and markers described in node
    `extras.noor`; street, courtyard and shop doors, wickets and roof access are `entrance` markers, the two ends of
    a gate passage are paired `passage` markers; the bare mass is a `-colonly` collision node;
  - `<name>.lod1.glb` and `<name>.lod2.glb` (the bare mass), listed in the manifest as role `lod`;
  - `<name>.noor.json`, the manifest (validates against `docs/interchange/noor.asset.schema.json`);
  - `<name>.recipe.json`, with a stable UUID `id`, the `seed` and the `version`. Unless the request or an earlier
    recipe gives one, the id is a UUID v5 of the building id under BadBuilding's namespace
    `6f1d6a52-2c1e-4b8e-9a43-5b0d2e7c9f10` (fixed: never change it);
  - `<name>.metadata.json` (in building space) and `<name>.validation.json`.
- **Godot importer:** [`godot/addons/noor_interchange`](godot/addons/noor_interchange/README.md), a post-import script
  for any Noor Interchange GLB: collision nodes become hidden static bodies, markers become `Marker3D`s with their data,
  and the asset id goes on the scene root. Tested headlessly by `tools/godot_import_test.py`.

## Interiors (milestone 3)

`Shell.Of(building)` then `InteriorGenerator.Generate(shell, out why)` gives an `InteriorModel`:
- a mesh by material, physics boxes, rooms, doorways, markers and furniture;
- archetypes: staircase blocks (`prl_block`, `apartments`, D33), houses (D45) and, new, street-front **kamienice**
  (D49).

The kamienica's interior: the staircase behind the street door, two flats per landing with an enfilade of tall street
rooms, and the kitchen, bathroom and maid's room on the yard. Shops with back rooms sit on the ground floor, and no
wall runs into a window.

Its limits: no courtyard tenements yet (a building with holes gets no shell); one section 8.5–20 m deep; doors off
the front wall stay shut.

![A kamienica cut away at the second floor](docs/img/kamienica_interior_cutaway.jpg)

### Authored floor plans (D48), the API Tecton calls

```csharp
var shell = Shell.Of(building);                                 // as before
var model = InteriorGenerator.Generate(shell, out var why);      // as before: plan, then build
AuthoredPlan plan = model.ToAuthoredPlan();                      // or InteriorGenerator.Plan(shell, out why)
string json = plan.ToJson();                                     // keep it in a project file
plan = AuthoredPlan.FromJson(json);                              // ...edit rooms, doors, kinds...
ValidationReport report = InteriorGenerator.Check(shell, plan);  // plan.* codes: errors and warnings
InteriorModel? built = InteriorGenerator.Generate(shell, plan, out why);   // null, and why, if the plan has errors
```

What a plan holds:
- `Archetype` (`block`, `house`, `kamienica`), the `Frame` and `Levels`;
- `Sections`, each with a `Box`, its `Entrances` (an exterior door by id → the room it opens into), its `Stairs`
  (`dogleg` or `straight`) and its `Storeys`;
- per storey, `Rooms` (id, kind, flat, rectangles in the frame) and `Doors` (two rooms, the wall line, the position
  along it, width, height, leaf).

Building a plan gives walls between its rooms, door openings, the outer walls with the facade's windows, floors,
ceilings, stairs, colliders, markers, decay, furniture for each room's kind, and `KeepOut`.

The check refuses:
- rooms outside the footprint, or overlapping;
- rooms no way in reaches;
- doors not on a wall between their two rooms, or under 1.1 × 2.2 m (D11);
- doors into a staircase off its landing;
- broken staircases;
- unknown doors used as ways in.

A wall run into a window is a warning (`plan.window_blocked`). The round trip is exact: generate → plan → JSON →
generate gives the same meshes, float for float.

## Quick start

```bash
dotnet run --project src/BadBuilding.Cli -- gallery --out out/gallery
python -m http.server --directory out/gallery 8766    # then open http://localhost:8766
dotnet run --project src/BadBuilding.Cli -- generate --case l_block --out out/one
dotnet run --project src/BadBuilding.Cli -- generate --case synthetic_slab --stage-seed look=5 --out out/one
dotnet run --project src/BadBuilding.Cli -- stress --count 1000
dotnet run -c Release --project src/BadBuilding.Cli -- bench
dotnet test BadBuilding.slnx
```

**Every change to a building is a change in the games that use it** (they store none: D56). The tests fingerprint 368
game-like buildings against `tests/BadBuilding.Tests/Golden/buildings.json`, and fail on any building that changed,
saying which. When the change is meant, accept it and commit the golden file with it:

```bash
BADBUILDING_GOLDEN=accept dotnet test --filter Every_building_is_the_same
```

The gallery shows each building in 3D beside its plan. The plan includes:
- the footprint, neighbours and streets;
- wall exposure, colour-coded;
- doors (mapped or inferred);
- the attributes with their sources;
- validation warnings.

## Test footprints

- **`samples/warsaw.json`:** real buildings from central Warsaw with their context, cut from OSM by `tools/osm_samples.py`:
  long PRL slabs, PRL blocks, L-blocks, courtyards, touching rows, wedges, houses, outbuildings and a tiny one.
  *Map data © OpenStreetMap contributors, ODbL 1.0.*
- **Synthetic stress shapes** (labelled in the gallery): a slab, an L, a courtyard block, a 25° wedge, a deep recess, the
  middle of a touching row, a wall facing a 2.5 m gap, a house on a 3 m slope, a 1.5 m strip, a bowtie and a 1 m² square.

## Conventions

- **Units and axes:** metres, +Y up, +X east, +Z south (north is −Z). The GLBs are shifted so the footprint's
  bottom centre is the origin (`pivot_in_building_space` in the manifest and on the root node puts them back).
- **Lifted, not referenced:** `Rng`, `Mesh`, `Aabb` and the GLB writer come from BadShip 0.31 (see
  [docs/DECISIONS.md](docs/DECISIONS.md)).
- **Questions for Noor:** [docs/NOOR_SAGE.md](docs/NOOR_SAGE.md), open questions and her answers.
- **Background:** the recon documents [docs/RECON_SAGE.md](docs/RECON_SAGE.md) and
  [docs/RECON_NOOR.md](docs/RECON_NOOR.md).

Licence: not chosen yet (Bad Ideas Works).
