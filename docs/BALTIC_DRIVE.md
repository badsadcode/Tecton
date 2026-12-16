# How Baltic Drive uses BadBuilding

Read from Baltic Drive's own code and docs on 16 December 2026 (its `main` at "Handoff: what's next, and what Godot 4.8
would mean for us"). This is what Tecton has to keep doing when it takes BadBuilding's place in the game (CONCEPT
§15a, ROADMAP Milestone 4). File and decision names are Baltic Drive's.

## The setup

- **Godot 4.7.2 with C#**, `net8.0` today, moving to .NET 10 (Tom). BadBuilding is referenced as source, the same way
  Tecton does: `../BadBuilding/src/BadBuilding.Core/BadBuilding.Core.csproj`, cloned beside the game (its D29).
- **All of Poland, nothing stored.** The map pack holds 17,830,273 building footprints (82,224 tiles). Buildings are
  generated as the map streams in, from a seed, and never saved.
- **On by default** since its D144 (15 December): `--buildings=classic` or F7 swaps back to the old plain extrusions.
  Measured then: a low flight over Warsaw at 30 m/s, median frame 16.7 ms.

## Where BadBuilding runs

- **Exteriors, on the map's worker threads**, one call per building, several at once (`Game/Map/MapMesher.cs` →
  `Game/Map/BadBuildingAdapter.cs`). Only in the near rings, LOD 0 and 1 (within about 600 m); far away (LOD 2) the
  game draws plain extrusions. Buildings over 42 m have a far copy in a skyline layer; near, BadBuilding draws
  apartment blocks up to 62 m and offices up to 330 m.
- **Which buildings** is the game's decision (`BadBuildingAdapter.Eligible`): generic, apartments, commercial, civic,
  house, farm, shed and industrial buildings, building parts with some size, and churches, chapels and mosques mapped
  as one outline. Not canopies, domes, wayside shrines or slivers of spires.
- **Interiors, on demand** (`Game/World/Interiors.cs`, its D81). For every building in the nearest ring the game keeps
  `Shell.Of(building)`, forgotten beyond 800 m. On foot within 22 m of one, `InteriorGenerator.Generate(shell, out why)`
  runs on a worker thread (7 to 10 ms for a block of flats when measured in D81); the interior is dropped beyond 45 m.
- **Fails soft.** An exception, or a building with no modules, and the game draws its old mesh instead. An interior that
  can't be planned just isn't there.

## What goes in: `BuildingRequest`

| Field | What the game passes |
|---|---|
| `Id` | `bd:{seed:x8}` |
| `Seed` | a hash of the tile and the building's index, or its group for the parts of one building (they share a look) |
| `Outer`, `Holes` | the footprint and its courtyards, around the building's own centre |
| `Type` | OSM's `building=*` value, or what it's used for (school, hospital, office, retail…), or the game's own kind |
| `StartYear`, `Heritage`, `Architecture`, `Material`, `Religion`, `Denomination`, `Levels` | from OSM tags when mapped |
| `Height` | the mapped height, or null where the importer only guessed (so the style decides) |
| `Roof`, `RoofHeight`, `MinHeight` | roof shape and height as mapped; a part's height off the ground |
| `Preset` | the region's (Podlasie's wooden houses), or a debug one (brutalist) |
| `StageSeeds` | `district` (300 m cells: a quarter decides together) and `look` (120 m cells: a school site shares colours) |
| `Neighbours` | footprints within 40 m, each with its `Top` height, or `PartMin`/`PartTop` for parts of the same building |
| `Streets` | street segments within reach, with their half widths |
| `Ground` | the ground's height under every corner of the outline |

## What comes out, and what the game reads

- **`Building.Modules`**: each module's `Mesh` (positions, normals, triangles grouped by **material role**), its `Lods`
  bits (1 near, 2 the next ring), its `Tier` (`Secondary` details are left out beyond the nearest ring) and its `Type`
  (`"mass"` is the collision shape, with gate passages cut through it).
- **Material roles are an interface.** The game's shader draws by role name: `glass`, `glass_block`, `shopfront`,
  `balcony_door`, `roof`, `cladding`, `plant`, `patch_sheet`, `door0`…`door7`, `curtain`, `timber`, `concrete_board`,
  `fin`, `boards`, `brick`, `chimney`, `roller`, `door`; anything else is a plain wall. `Materials[role].Color` gives
  the colour. Renaming a role silently changes how a building looks in the game.
- **`Building.Plan`**: its `Datum` (the floor level) and `RoofShape`; `Bounds()`.
- **`InteriorModel`**: its mesh by role, collision, `Rooms` (kind, storey, flat), `Doors`, `Markers`, `BalconySite`s,
  `Frame`, and `Furniture` (each item's `Id`, `Kind`, footprint and facing). The game swaps in its own furniture model
  for each `Kind`, chosen by `Rng.Fnv1a(item.Id)`, and seeds container loot the same way.
- **`Rng.Fnv1a`** is used by the game directly, so its values must never change.

## Promises the game relies on

1. **The same request gives the same building**, on any machine and every time it streams back in. Nothing is stored,
   so a building that changed between two visits would be a different building. Guarded since BadBuilding's D56: 368
   game-like buildings' fingerprints in a golden file; any change to any of them fails the tests until it's accepted on
   purpose.
2. **Shells survive a save.** A flat safehouse (its D88) saves the building's `Shell` as JSON (System.Text.Json, with
   fields) and plans the interior again from it after loading: the shell's shape must keep reading back, release to
   release.
3. **Thread safety.** Many buildings are generated at once on worker threads. No shared mutable state in generation.
   Tested since BadBuilding's D56 (many threads give the same buildings as one). Its static `InteriorGenerator.Furnish`
   is now only the default for the old overloads; `Generate(shell, out why, furnish)` says it per call, and Tecton no
   longer changes the static.
4. **Speed at streaming time.** Every building near the player is generated as the map streams. The game's HUD measures
   it (`BadBuildingAdapter.Stats`: milliseconds and triangles a building); Tecton's side has `badbuilding bench`
   (D56: exteriors 1.15 ms mean, interiors 8 ms median and 436 ms at worst, on a 4-core cloud machine).
5. **Room ids, room kinds and furniture kinds are stable.** The game names flats from them and picks models and loot by
   them.

## What Baltic Drive doesn't use (yet)

- **Authored plans** (BadBuilding's D48): the game always generates. Tecton's edited and hand-made buildings would need
  a way in. Baltic Drive's first design for BadBuilding (its `docs/BADBUILDING_RECON.md`) already pictured it:
  hand-made overrides and landmark models replacing the generator for chosen OSM ids.
- **Noor Interchange** exports and GLB files: the game bakes BadBuilding's meshes itself.

## For Tecton's move (Milestone 4)

The cheapest way across: Tecton takes over BadBuilding's library, keeping its public API (the types above) as it is, so
Baltic Drive moves by changing one project reference. **Done in Tecton (T42):** BadBuilding is in `BadBuilding/`,
unchanged, so Baltic Drive's reference becomes

```xml
<ProjectReference Include="../Tecton/BadBuilding/src/BadBuilding.Core/BadBuilding.Core.csproj" />
```

with Tecton cloned beside the game instead of BadBuilding (and its D29 and CLAUDE.md saying so). That edit is in
Baltic Drive's repository, Tom's call when; the steps for the Baltic Drive session that does it are in
[TECTON_BALTIC_HANDOFF.md](TECTON_BALTIC_HANDOFF.md). Then:

- Authored styles and buildings reach the game through that API: a request for an OSM id that has an authored building
  returns it.
- Determinism and shell round-trip tests become part of Tecton's test suite, with the requests above as fixtures.
- A benchmark of real Baltic Drive requests, a city's worth, run on every change to generation.

Still Tom's (and Noor's) call: whether authored styles and buildings reach the game as files it reads or compiled in.
