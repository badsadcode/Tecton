# BadBuilding — decisions

Newest last. Each: what was decided, and why.

## D1 — An engine-agnostic .NET 8 library, Y up, metres, +X east, +Z south
The core has no dependencies beyond the base library and `System.Numerics`, so Baltic Drive (Godot 4, .NET 8), a
future NoorMD bench or any other tool can use it. .NET 8 rather than BadShip's 10 because Godot 4's C# targets 8.
Plan coordinates are metres with +X east and +Z south (north is −Z), Y up: glTF's right-handed axes, and the same as
Baltic Drive's world, so footprints go in without flipping.

## D2 — Lifted from BadShip, not referenced
`Rng` (xoshiro256** via SplitMix64, per-stage streams), `Mesh`, `Aabb`, the validation report and the hand-written GLB
writer are copied from BadShip 0.31 (`../BadShip`, same author) and adapted; BadShip itself is not referenced, so both
projects keep moving independently (Noor: "BadShip and BadLevel continue independently"). The GLB writer is generic
over a plain model of modules, markers and materials.

## D3 — Every attribute says where it came from
A building's levels, height, roof, style and palette carry `osm` (mapped), `request` (given by the caller) or
`inferred` (chosen by the generator). Most of Mazowsze's buildings have no mapped roof, material or colour; the
output must never pretend an inferred look is real-world information (Noor §3).

## D4 — Facade exposure from context, with tolerances
Each outline edge is classified before any facade is built: **party** (a neighbouring footprint runs along it within
0.6 m for at least half its length — never a single near-equal coordinate), **sliver** (a neighbour faces it within 4 m),
**street** (a street line lies within 25 m in front of it), **courtyard** (an edge of a hole), else **side**. Party walls
get no openings; slivers get no windows or balconies. Missing context degrades to "side", which is always safe.

## D5 — The ground sets a datum
Ground heights may be given per outline vertex. The ground floor sits at the highest of them plus the style's plinth;
the plinth and walls reach down to the lowest, so on a slope the building stands on an exposed base instead of
floating or sinking. Without heights the ground is flat at 0.

## D6 — Reject loudly, fall back safely
Footprints are cleaned (duplicate and collinear points, orientation), then checked: under 3 points, under 4 m² area, a
self-intersecting outline, or a part thinner than a room are reported in the validation report. A footprint that cannot
carry the requested style falls back to the plain style; one that cannot carry anything yields an empty building with
an error, never geometry outside the outline (Noor §6).

## D7 — Every courtyard gets a way in
Tom and Noor caught it on the first gallery: a courtyard block with no way into its yard ("residents must arrive by
helicopter"). Holes of 40 m² and more are courtyards; smaller ones are light wells and are left alone. For each
courtyard, three straight rays are cast in from every open outer wall (not party or sliver), and the passage goes where
all three reach the same courtyard wall first, nearly square to it, within 25 m. Street walls score three times higher,
short passages and wall middles score better. A courtyard of 150 m² or more under a storey tall enough gets a **gate
passage** (brama przejazdowa: 3 m wide, up to 3.6 m clear, two gate leaves standing open); otherwise a 1.8 m
**pedestrian passage**. The passage is a real opening: the plinth and ground-storey walls are cut, it has side walls,
a ceiling and paving, markers at both ends, and the collision mass (LOD2) is carved so you can walk or drive through.
Every courtyard also gets a staircase door on its longest wall, and doors keep clear of passages. Validation checks
access (Noor's rule): a courtyard with only a staircase door is a warning (`courtyard.sealed`), one with neither is an
error (`courtyard.unreachable`). Noor's third case, a footprint already open on one side, is not a hole and needs
nothing.

## D8 — Noor's answers of 14 November 2026 (docs/NOOR_SAGE.md, Q1–Q5)
- **Gates (Q1):** the seed decides, half open and half closed; a closed gate has a framed wicket door (furtka) in one
  leaf. Closed is a *state*, not a wall: the passage, its markers and the carved collision stay, the gate module says
  `state: closed` and the wicket has its own marker, so a courtyard behind a closed gate is still reachable and a game
  can open and close gates later (Q1 option c, survival yards).
- **Yard doors (Q2):** a street staircase whose back wall is a courtyard wall (within 16 m, roughly parallel) gets a
  through door into the yard, in the yard wall's own bay; every courtyard still has at least one door. Not every
  courtyard-facing stairwell gets one automatically.
- **Courtyard or light well (Q4):** 40 m² stays the default, with context: a mapped entrance onto a hole makes it a
  courtyard at any size, and a hole narrower than 4 m (the short side of the rectangle with its area and perimeter) is
  a shaft for light and air, however big.
- **Next style (Q3):** kamienica, street facade against yard facade, gate passages, shop ground floors, varied
  cornices and roofs, bays first, and *not* every tenement equally ornate: controlled variation within the family,
  proportions and composition before ornament.
- **Licence (Q5):** none for now; MIT is Noor's preference if Tom releases it. Before choosing, check the terms of what
  was lifted from BadShip and BadLevel (both Tom's).
- **Two kinds of success:** *technical validity* (meshes, footprints, openings, reachable spaces, LODs, performance)
  and *architectural plausibility* (no stair to nowhere, no impossible entrances, no windows into a neighbour). Both are
  checked; the second by architectural rules in validation and by visual review in the gallery and NOOR_SAGE.md.

## D9 — The kamienica style, first cut
Built from Noor's Q3 brief (D8), proportions and composition before ornament. A building with a party wall, 2–8
storeys and not a house becomes a kamienica (before the PRL check: blocks of flats stand free, tenements stand in a
frontage). 3.5 m storeys on a 0.5 m stone plinth, one window axis per 3.1 m bay. Street walls: tall windows (raised on
the ground floor), surrounds, a string course over the ground floor, a cornice and a 0.9 m attic; shop fronts on the
ground floor of about 70 % of them (display window with a door, a sign board, one in five shuttered); a tall street door
when there is no brama. Yard and side walls: plain plaster, smaller windows, service doors, staircase windows between
floors. Party walls: bare brick firewalls rising past the roof, with chimney stacks. Variation inside the family:
seven plaster palettes (one sooty, never renovated) and three ornament levels from the seed (plain, modest, rich with a
header over the first-floor windows, a balcony with an iron railing and a deep two-step cornice). Kamienica yards of
60 m² or more get a gate passage (150 m² for PRL blocks). Roofs are flat behind the attic for now (Q6 to Noor).
Found on the way: a neighbour merely in line with a wall (the next house's front, continuing the frontage) counted as
a narrow gap in front of it; a gap now only counts when the neighbour is really in front.

## D10 — Noor's answers on the kamienica (Q6–Q10), and evidence before confidence
Noor asked for these to be read as guidance, not a backlog; the main priority stays a reliable generator for real OSM
footprints. Two of them are about exactly that, so they are built now:
- **Evidence (Q8):** a party wall and 2–8 storeys say "town building", not "pre-war tenement". The request now carries
  what OSM knows: `start_date`, `heritage`, `building:architecture`. Mapped after 1945 → not a kamienica. Mapped before
  1945, listed, or with a historic architecture tag → the full family, rich ones included. Nothing mapped → still the
  kamienica family (the street-and-yard logic holds for any frontage house) but never rich: plain or modest only, and
  marked "no age evidence". Missing data is never taken as evidence of age.
- **Mapped shops first (Q9):** shop=* nodes (and shop-like amenities: pharmacy, café, bank, kantor…) and a shop tag on
  the building are passed in; when there are mapped shops, the shop fronts go in the bays near them; only without shop
  data does the 70 % guess apply. A shuttered shop is still a shop, with its own marker.
- Recorded for later, not built: roofs (Q6: mono-pitch to the yard hidden behind the attic first, an occasional
  mansard with dormers on rich ones, towers and domes only on chosen buildings, never at random; roofs must respect
  courtyards, odd footprints and the neighbours' roof lines); an arched brama (Q7: a real geometric opening with
  collision clearance, chosen by style and age rather than ornament alone); shop frequency by street character and
  shop types (Q9); optional firewall decals, bare by default, sometimes old adverts, never fake adverts on identifiable
  real buildings (Q10).
- Watch (Noor): windows, doors and bays must leave room for believable floor plans; regular window spacing is not
  worth an impossible plan.

## D11 — Interiors at game scale, invented, inside the real footprint (Tom, 15 Nov 2026)
Interiors (milestone 3) use a game-scale profile: doors at least 1.1–1.2 m wide and 2.2 m high, hallways 1.5 m, stairs
1.3 m, ceilings 2.7 m, sized from the game's character (a 1.8 m capsule, 0.4 m radius, plus room for a third-person
camera), with a fit test in validation from the street door to every room. A realistic profile stays available. The
footprint never grows: the extra space comes out of the rooms (fewer, roomier ones), and only buildings without a
mapped height may grow a little taller. Layouts are invented, believable but not the real buildings' plans (Tom: "less
rooms and of course inaccurate"). To be put to Noor with the scale numbers.
Fallback (Tom, 15 Nov): fill every building as fully as possible, but where a part cannot get a believable interior,
seal it as games do: a door that stays locked for good, with nothing behind it, marked as such in the metadata so a
game knows not to send the player there. Balcony kind (projecting, loggia or a mix) is a believable choice per
building, not a copy of the real one.

## D12 — Noor's guidance on the family plan (15 Nov 2026, friendly chat via Tom)
- **After roofs: single-family houses**, including houses extended over time (an older core, a newer extension with
  its own roof height, a garage added later) and houses that respect the terrain (walkout basement, raised entrance,
  stepped foundation). Then warehouses and industrial buildings.
- **Game scale (D11) approved.** Also test corners, turning through doors, stairs and landings, not only straight
  corridors; keep character-collision checks and third-person camera-clearance checks separate. Locked doors only as a
  last resort, and navigation and gameplay must know the space is closed.
- **BadStructures order:** beam bridges, then footbridges (stairs, ramps, railings, accessibility), then underpasses
  and pedestrian tunnels; later brick railway viaducts, steel trusses, concrete arches. Principle: *a bridge is
  defined by what it connects and what it must avoid*: supports respect clearance, terrain and what passes beneath,
  never placed at fixed intervals in a road or on a track.
- **Brutalist Warsaw:** a real vocabulary, not a concrete texture: monolithic residential, civic (overhangs,
  cantilevers, monumental stairs), industrial (exposed frames, ventilation towers), futurist (elevated passages, fins,
  projections); varied concrete (board-formed, precast panels, smooth poured, staining, exposed aggregate). First
  gallery test: a PRL slab, a point tower, an office and a small house in the same alternate Warsaw. Style never
  changes function: a brutalist house still works as a house. (One inappropriate golden dome reserved, for science.)
- Order stays: roofs, bugs, then the rest.

## D13 — Roofs (Noor Q6)
`Generation/Roofs.cs`. Gabled, hipped and pyramidal roofs sit on the footprint's minimum-area rectangle (rotating
calipers over the hull) when the footprint fills at least 86 % of it and has no courtyard: eaves at the top of the
walls, the planes running 0.25–0.45 m past them (dropping with the slope) and seen from below as a soffit, gable walls
closing a gabled roof's ends, hips rising at the same slope as the long sides. Anything less rectangular falls back to
flat and says so (`roof.complex_footprint`); L-shaped and extended houses (Noor) are the next step, as wings with
their own roofs. The mono-pitched roof (skillion) is a sloped surface over any footprint, from a height function: a
kamienica's falls from its main street front to the yard (about 7°, at most 2.2 m), the street attic rises 0.3 m
above its high edge so it stays hidden, yard walls rise to meet it and firewalls follow it 0.6 m higher, chimneys
on top. The roof is chosen in the plan, before the storeys: a mapped roof:shape wins (gambrel and mansard drawn
gabled, half-hipped hipped; domes and the rest flat, reported: the Chairwoman's embargo still stands), otherwise the
style decides (PRL flat; kamienica skillion; plain: houses gabled or hipped, barns and sheds gabled, an unnamed
building of house size taken for a house, the rest flat). The rise is roof:height when mapped, else from the style's
pitch (houses 33–42°, barns and utility 20–28°); a mapped height includes the roof, so the walls get the rest.
Pitched roofs get tile, slate or sheet colours of their own.

## D14 — Exports follow Noor Interchange v0.1 (Tom, 15 Nov 2026)

Tom asked for BadBuilding's exports to follow Noor Interchange v0.1 (NoorEngine `docs/interchange/NOOR_INTERCHANGE.md`,
draft of 15 November 2026), without renaming the project yet.
- **Manifest:** every export also writes `<name>.noor.json`: id, kind `building`, generator, recipe (file, seed,
  sha256), created, space, bounds (asset space), files with hashes, triangles per LOD, collision `mesh`, marker
  counts, tags (style, roof shape, OSM type) and provenance (osm, request, inferred, D3). It validates against the
  schema; a copy lives in `docs/interchange/noor.asset.schema.json` and the tests check every field against it.
  BadBuilding's own extras sit under `badbuilding` (the building id, the pivot, the validation status).
  `validation.gltf_validator` is `not_run`: the Khronos validator isn't wired in yet.
- **Identity:** the recipe now starts with `id` (a UUID), `seed` and `version`. The id is the request's `AssetId` if
  given, else the one in a recipe already saved under that name (regenerating keeps it), else a name-based UUID (v5)
  from the building id, so the same OSM building gets the same id on any machine without a stored file.
- **Pivot:** the spec puts a building's origin at the bottom centre of its footprint with the ground at y = 0. The
  GLBs are shifted by the pivot (the footprint's box centre at the lowest ground under the walls); the in-memory
  `Building` and `metadata.json` stay in building (plan) space, so Baltic Drive, which uses the meshes directly, is
  unchanged.
- **extras.noor:** every node's extras now hold only `{"noor": {"v": 1, ...}}`. The root has the asset id, kind and lod;
  parts have `part` from the spec's vocabulary (wall and passage → wall, roof → roof, entrances, gates and wickets →
  door, balconies → railing, trim, joints and roof rooms → detail), their module id, and the old extras (type, tier,
  parent, lods, exposure, gate state...) under `props`.
- **Markers:** the spec has no new marker types without a spec change, so all of BadBuilding's markers become
  `entrance` with a `kind`: street doors `main`, courtyard doors `service`, shop doors `main` (tag `shop`), the two ends
  of a gate passage and the wicket `gate` (tags `passage`, `wicket`), the roof access `hatch` (tag `roof_access`). The
  old kind stays in `props.badbuilding_kind`. Node names are `Marker_Entrance_<local id>`.
- **Collision:** LOD0 now also carries the bare mass as `<mass id>-col` with `noor.collision = "mesh"`. LOD2 is
  unchanged (the mass as a drawn mesh).
- **Kept as before:** the three GLB files, recipe, metadata and validation JSON, byte-identical GLBs for the same
  request. Readable JSON escaping now ("+Y", not an escaped plus).

**Open, for Noor and Tom:**
1. The spec wants LODs as sibling nodes `<base>_LOD0..n` in one GLB; BadBuilding still writes three files (listed in
   the manifest as role `other`). Folding them into one GLB is a follow-up.
2. In Godot, a `-col` suffix keeps the mesh visible and adds collision (`-colonly` drops the mesh), so the mass would
   be drawn over the facades. The spec says "-col, not rendered". The gallery hides these nodes by
   `extras.noor.collision`; an engine importer should do the same, or the spec could switch to `-colonly`.

## D15 — Noor Interchange v0.2 (Sage of NoorEngine's answers, via Tom, 15 Nov 2026)

The three open points of D14 went to the NoorEngine session; the answers became Noor Interchange v0.2 (NoorEngine
commit bb92bc8, spec section 8). BadBuilding now writes `"noor_interchange": "0.2"`:
- **Collision:** `extras.noor.collision` is the rule (importers never render such a node). The name hint is now
  Godot's collision-only suffix: `<mass id>-colonly`. Checked: Godot's importer makes it a static body with no
  visible mesh.
- **LODs:** three files stay, now the canonical form: the manifest lists `.lod1.glb` and `.lod2.glb` with role `lod`
  and their `lod` number (the schema requires it).
- **Markers:** `entrance` kinds `main` (street door), `courtyard` (yard door), `shop`, `wicket` (the small door in a
  closed gate), `roof` (roof access). The two ends of a passage through the ground floor are `passage` markers, each
  naming the other in `pair`, kind `gate` (brama) or `corridor` (a walk-through), with `width` and `height` (clear
  height). `props.badbuilding_kind` stays as extra information. No `door` markers yet: the spec wants them only for
  modelled, openable leaves (the gate wings would qualify once they are separate nodes that can swing).
- **Id namespace:** `6f1d6a52-2c1e-4b8e-9a43-5b0d2e7c9f10`, fixed for BadBuilding and written in the README and the
  manifest (`badbuilding.id_namespace`).
- **Tool block:** `badbuilding` (becomes `noorarchitect` after the rename).
- **Still open:** wire in the Khronos glTF validator (`gltf_validator` is `not_run`) before NoorEngine's ADR-023 is
  accepted.
The schema copy in `docs/interchange/` is v0.2. The tests' small schema checker learned `allOf` and `if/then`.

## D16 — A generic Godot importer for Noor Interchange (Tom, 15 Nov 2026)

`godot/addons/noor_interchange/noor_post_import.gd`, an `EditorScenePostImport` script with no BadBuilding-only
logic, so any Noor generator's GLBs can use it. It lives here for now, beside the first exporter and its test
samples; it can move to NoorEngine or a shared addon repository later without changes.
- **Collision:** any node with `extras.noor.collision` becomes a hidden StaticBody3D with a shape from its mesh
  (trimesh, convex, or a fitted box, sphere or capsule), and every visual under it is removed. The extras flag is the
  rule; the name suffixes (`-colonly`, `-convcolonly`, v0.1 `-col`) are only a fallback.
- **Markers:** every `extras.noor.marker` node becomes a Marker3D. Not only the types Tom listed: any type in the
  spec's table, since readers must not drop data. It gets metadata `noor` and `noor_marker`, and persistent groups
  `noor_markers` and `noor_marker_<type>`.
- **Identity:** the manifest beside the GLB gives the root `noor_asset_id`, `noor_kind`, `noor_name` and so on.
  `<name>.lodN.glb` reads `<name>.noor.json` and records `noor_lod`. Without a manifest, an `id` on a top-level
  node is used.
- **Names stay readable** (spec 3.6): a replaced node takes its predecessor's name. The first test run caught
  Godot's "@Marker3D@123" auto-names.
- **Test:** `tools/godot_import_test.py` imports a BadBuilding courtyard block (with its LOD1), a hand-made generic
  glTF covering every case, and that glTF without a manifest, headlessly through the real Godot importer, then checks
  them (332 checks with Godot 4.7.2). Not part of `dotnet test`, because it needs a Godot executable.
Baltic Drive is unaffected: it builds buildings in memory and imports no GLBs.

## D17 — The industrial style: factories and warehouses in three eras (Tom, 18 Nov 2026)

Tom's order for the missing types: industrial and warehouses, then offices and skyscrapers, buildings in parts,
socialist realism; and added brutalism (for future projects as well), garages, small shacks and cottages. For
factories he picked "mixed by age".

- **Who:** OSM types industrial, warehouse, manufacture, factory, works, hangar, depot take the style, small sheds
  too (the type says what it is).
- **Era:** the mapped start year (before 1945 brick, to 1990 concrete, after metal); without one, from the size and
  the seed: over 4,000 m² mostly metal sheds; 800–4,000 m² a mix; small ones lean concrete and brick.
- **Metal** (logistics park): ribbed cladding (surface role `cladding`) over a 0.8 m concrete plinth, a high ribbon of
  windows on 60 %, flat or shallow gabled roofs (8–13°), a thin edge.
- **Concrete** (PRL): grey panels with a column every 6 m, a high ribbon of windows, flat or saw-tooth roofs.
- **Brick** (pre-war): role `brick`, a 4.5 m bay grid of pilasters, a tall window per bay and storey, a cornice band,
  gabled (18–25°), flat or saw-tooth roofs; small works can have two or three storeys; half of those over 700 m²
  have a brick chimney 14–26 m above the roof, tapered in three stages, standing inside the footprint.
- **Docks** (concrete and metal): on the longest open wall that doesn't face the street, a run of roller doors (role
  `roller`, 3 m wide, 3.6 m high) with a canopy over them.
- **Saw-tooth roofs:** teeth across the hall every ~9 m, a sloped solid face and a vertical glazed one, on nearly
  rectangular halls only.
- **Export within the spec (Noor Interchange v0.2):** loading docks go out as `entrance` kind `courtyard`
  (`props.badbuilding_kind = loading_dock`); the chimney's top marker isn't exported. Two new kinds proposed to Noor
  (NOOR_SAGE.md Q12) instead of exporting things as what they aren't.
- Slight departures from "nothing outside the footprint": pilasters and columns stand 0.18 m proud, dock canopies 2.2
  m out (as entrance canopies already did).
Tests: eras by start year, the types that take the style, docks away from the street, chimneys inside the footprint,
export vocabulary, footprint bounds. In Baltic Drive (D63) the game's building shader draws the three new surface
roles as ribbed metal, brick courses and roller-door slats.

## D18 — The office style: curtain walls, ribbons and grids; towers with masts (Tom: "Yes, offices", 18 Nov 2026)

Second on Tom's list after industrial (D17).

- **Who:** OSM type `office`; `commercial` from 13 m (or 4 levels); untyped (`yes`) from 60 m (or 18 levels), which
  is how most Warsaw towers are mapped. Never when the start year is before 1945 or the building is listed: that is
  a kamienica's evidence.
- **Facade by era:** before 1990 a concrete grid (2.4 m bays, deep reveals) or ribbon windows; 1990–2001 ribbons or
  curtain glass; from 2002 curtain glass. Without a year, by height: 60 m and over mostly curtain (8 in 10), lower
  ones a mix. The curtain is one surface (role `curtain`): the panels, mullions and floor bands are the renderer's
  job (a pattern, not geometry), which keeps a 200 m tower at a few hundred triangles.
- **Ground floor:** street walls get a glazed lobby up to 5 m with mullions, doors with canopies and entrance markers.
  Party and sliver walls stay blank.
- **Roof:** flat, a parapet; towers a crown 2.5–6 m high (curtain or the second wall colour); one to four plant
  boxes; from 140 m a mast 15–40 m with a `beacon` marker at the top (not exported: no such kind in the spec).
- Storey 3.6 m.
Tests: who is an office, era → facade, a lobby door toward the street and plant on the roof, a mast on a 180 m tower.

## D19 — Parts in the air: `MinHeight` (18 Nov 2026)

Warsaw's towers are mapped as stacks of `building:part`s (Varso: 11 parts up to 274 m), many starting high up
(`min_height`). A request now carries `MinHeight`; a request with one (over 5 cm) is **raised**:
- its floor (`Datum`) is the ground's highest point plus `MinHeight`, no plinth, no passages, no doors or lobby;
- the walls run from there to the top, and a soffit slab (role `soffit`, or `wall`) closes the underside.
Tests: a part from 193 to 240 m stays above 192 m everywhere, has a soffit and no entrance.

## D20 — Parts of one building only make party walls where they cover each other (18 Nov 2026)

Seen in Baltic Drive: a 71 m office tower was blank on every side, because a 10 m podium part and an 81 m part on top
of it were counted as neighbours abutting it, and an abutted wall is a party wall from ground to roof. A neighbour
`Ring` can now say it is **a part of the same building** and how high it stands (`PartMin`, `PartTop`); such a part
only makes a party wall when it covers this one's height (its top within 4 m of ours and its bottom within 4 m of
ours). So a podium no longer blinds the tower over it, and a part on top no longer blinds the one below. The walls
of the tower below the podium's roof are hidden inside the podium. Separate buildings (no heights given) work as
before: a lower neighbour still leaves a bare firewall above it, as in any Warsaw street.
Test: a tower with a 10 m podium part on the east is glazed there; with a separate neighbour it is a party wall.

## D21 — Noor's cookbook as the reference catalogue; reviewed against the code and the map (19 Nov 2026)

Tom brought Noor's architectural cookbook (`docs/COOKBOOK.md`, 78 building recipes, 25 styles, shared massing, roof
and facade ingredients) as a guide for what's missing, with "a few different variations for each building" and the
current level of detail kept. Sage's review is in `docs/COOKBOOK_REVIEW.md`: every entry marked implemented, partial,
missing, deferred or landmark-only from the source and tests, and weighed against a count of the real map
(2.59 M buildings in Mazowsze). Findings that change the order of work:
- only 1,457 buildings have a `start_date` and 31 a `building:architecture`: style has to come from type, size,
  shape and context; the year is a bonus;
- 30 % of houses are L- or T-shaped and get a flat roof, because pitched roofs need a nearly rectangular footprint;
- Baltic Drive folds OSM types into eleven kinds, so schools, garages, greenhouses, fire stations and offices can't
  be told apart in the library yet.
The cookbook is a catalogue, not a backlog: families are taken from it one at a time, each with variations, tests
and a status update in the review.

## D22 — Game first, the general library after (Tom, 19 Nov 2026)

BadBuilding stays what it was meant to be: procedural buildings from a footprint, for many projects, with many types
and styles in the end. The order of work is set by Baltic Drive: the types and styles its map needs, Mazowsze first,
then what the other Baltic countries bring (they have styles Mazowsze doesn't). When the game is done, more general
types and styles for other projects. Not every style exists in Mazowsze, and none is built just to tick off the
cookbook. What keeps the library general meanwhile: types and styles chosen from the request's facts (no game
code in the library), regional choices kept in one place so a region preset can change them later (cookbook
part D), and the Noor Interchange export.

## D23 — Not tied to OSM (Tom, 19 Nov 2026)

OSM is the first source, not the only one. Today the request speaks a slightly OSM-flavoured language (`Type` takes
OSM `building=*` values, `Roof` OSM `roof:shape` values, `FromOsm` marks provenance). The rule from here on: the
request is BadBuilding's own vocabulary, and each data source gets an adapter that translates into it, on the
caller's side (Baltic Drive's map adapter is the OSM one). Other likely sources: national registries (Poland's
BDOT10k and EGiB, Estonia's EHR, Latvia's and Lithuania's cadastres), Overture Maps, hand authoring in an editor.
Some of them carry exactly what OSM lacks (build years, use codes, storeys, materials). The vocabulary grows when
a family needs a fact: new request fields or new values with a written meaning, never a raw tag dictionary the
styles read directly. OSM values stay accepted as aliases, so nothing breaks. Not done yet: renaming
`FromOsm` to a source name and documenting the type and roof values as BadBuilding's own list. Both happen with the
next change that touches the request (carrying the real type through, cookbook review step 1).

## D24 — Parts that sit on parts, roofs that fit the mapped height (Tom's dumps, 19 Nov 2026)

- **A part under another part has a flat roof.** When a part of the same building starts within 1 m of this one's
  top and covers at least half of it, this roof is that part's floor: flat, whatever the map says (`roof.capped` in
  the report). On Fangora a tower stood on a base mapped with a hipped roof, and floated over the hip with a gap.
- **A pitched roof never rises past the mapped height.** Where the mapped span leaves less than 2.4 m of wall under
  the roof (a "roof-only" part from 25 to 32 m with a 7 m roof), the roof is lowered to fit; under 0.5 m it goes flat.
  And the storeys now fill the walls exactly (before, a storey rounded up could lift the roof 0.6 m past the top).
- **No eaves on parts.** A part with other parts around it gets no eaves overhang (`BuildingPlan.Eaves` = 0): its
  eaves poked through a neighbouring part's wall as a red stripe on Al. Jerozolimskie.
- **No kamienica high on a tower.** A raised part never takes the kamienica style: its brick firewall tops, cut to
  the slope of its roof, stuck through the walls of the parts above (the Błękitny Wieżowiec on Plac Bankowy).
Tests: a capped base gets a flat roof; a roof-only part stays under its top with no eaves; a raised part is never a
kamienica.
- **Fewer, smaller chimney stacks on firewalls** (addendum, same day): a kamienica's party wall only carries stacks
  when it is a real tenement's firewall (3+ storeys, 6 m+ long), one per ~10 m, 0.8 × 0.6 m. Two-storey buildings on
  Daniłowiczowska had a row of big brick boxes on every short wall.

## D25 — Pitched roofs on L-, T- and U-shaped footprints, in wings (19 Nov 2026)

The cookbook review (D21) found 30 % of Mazowsze's houses got a flat roof: pitched roofs needed a nearly rectangular
footprint. Now a rectilinear footprint is split into **wings**:
- laid on its own grid (the minimum rectangle's axes, cut at every corner, corners within 0.4 m merged); it counts as
  rectilinear when the grid's inside cells match its area within 6 %;
- covered by at most four maximal rectangles (greedy: the biggest holding a still uncovered cell); none narrower
  than 2 m, else flat as before;
- the **widest** wing is the main roof (the tallest ridge); a wing crossing it is cut back to the main ridge, and that
  end runs into the main roof (no hip, no overhang, its gable hidden under the main slopes), so the two meet in
  valleys; the other ends are outer ends, hipped or gabled as the roof is;
- one pitch for the whole roof: each wing's rise is the main rise scaled by its width (a mapped roof height sets the
  main rise), so narrower wings have lower ridges; the walls stop at the eaves as before.
A pyramidal roof over wings is drawn hipped. Slanted corners, courtyards and more than four wings stay flat.
`Roofs.Pitched(mesh, …, plan, eave, overhang)` draws whatever the plan holds; Plain, PRL and industrial use it.
Tests: L and T houses, gabled and hipped, roofed in two wings within the footprint plus the eaves and under the
mapped height; the stem of a T meets the bar without a hip and with a lower ridge; a slanted corner still goes flat.
Looked at in Baltic Drive: the houses of Kępa Gocławska (Marokańska, Libijska), L- and T-shaped, now with hips,
gables and valleys.

## D26 — The house family (Tom: "Yes, houses", 19 Nov 2026)

Houses are most of Mazowsze (742,000 typed, and most of the 1.1 M untyped buildings of house size). One style,
`House`, five families (cookbook R001–R006), each with variations:
- **cottage** (chałupa): one storey, gable roof 40–48°, small windows with a cross frame; whitewashed (white, cream,
  grey or blue wash) with painted trims (blue, sky, green) on three in four, open shutters on some; or dark
  weathered **timber planks** on a third, white trims sometimes; gables always **boarded**; eternit, old clay, rusty
  or dark roofs; a chimney on the ridge. Tom picked all three traditional details.
- **kostka**: nearly square, two storeys on a 1 m plinth with basement windows, a low hipped roof (12–20°) or a flat
  one, a band between the floors, the door up steps under a canopy, a balcony on six in ten. Tom's "real-life mix":
  55 % original dash plaster (grey, beige, dun), 45 % pastel insulation.
- **modern**: one or two storeys, gable, hip or flat roof at 30–40°, anthracite (or white, brown) frames, a mullion
  instead of a cross, floor-length windows downstairs on the garden side, a garage door on the street on some; white,
  light grey, beige, or the warmer colours Polish houses come in (sand, light yellow, salmon, pale green, ochre).
- **semi-detached** and **terraced**: the kostka (45 %) or modern look on a unit with one or two shared walls; those
  stay blind and the door goes elsewhere.
**Choice:** the type (`terrace`, `semidetached_house`) or the number of party walls first; a mapped year (before 1945
cottage, to 1990 kostka, after modern); else the footprint: near-square, 60–170 m² and not one storey → kostka or
modern; elongated, under 130 m² and not two storeys → mostly cottage; one storey under 140 m² → cottage or modern;
otherwise mostly modern. Untyped or "residential" buildings of house size (35–220 m², ≤ 2 storeys, ≤ 10.5 m) with
no party wall are houses too; a walled-in one is still a town house's job.
**Attics:** a house's mapped levels count the attic under a pitched roof (Polish mapping: building:levels=3 for two
floors and rooms in the roof), so from three mapped levels the walls hold one fewer; every outer gable tall enough
gets an attic window.
Details stay within a metre of the walls (canopies, steps, balconies, sills, shutters); everything else inside the
footprint. Tests: the year picks the family; cottage, kostka and semi-detached signatures; footprint bounds over five
seeds; variety over twenty seeds; three levels under a gable are two floors and an attic.
Looked at in Baltic Drive: Kępa Gocławska, Grądy (Błonie), Serock.

## D27 — Farm buildings and outbuildings (Tom: "Farm buildings", 19 Nov 2026)

Half a million of Mazowsze's buildings (outbuilding 288,000, farm_auxiliary 262,000, plus barns, cowsheds, stables,
sties, greenhouses) were the generic style's flat boxes. Style `Farm`, five kinds (cookbook R072–R077):
- **outbuilding** (under 45 m², or by chance in between): one storey of 2.5 m, a mono-pitch roof (half), a low gable
  or flat one; a door (a wider double one on the bigger), a small window on six in ten;
- **barn** (stodoła): walls 3.6–4.8 m, gable 30–40°, wrota up to 4.2 × 3.8 m in vertical boards with a frame and
  braces on a long side (and the opposite one on half), a hay-loft door up in a gable; brick and block barns get
  boarded gables;
- **livestock** (cowshed, stable, sty; obora, chlewnia): low and long, a row of small windows high on the long
  walls every 2.6 m, one or two doors, one or two ventilation stacks on the ridge over 60 m²;
- **hall** (over 450–600 m²): ribbed metal on a 0.6 m concrete plinth, an 8–14° gable, one to three roller doors,
  a ribbon of high windows;
- **greenhouse**: milky panes on ribs every 1.2 m, walls and a 25–32° roof.
Types decide first (greenhouse; cowshed, stable, sty → livestock; barn), then size and shape (over 450 m² mostly
halls; long ones barns or livestock; small ones outbuildings). Skins: brick, grey block, whitewash, horizontal planks
(outbuildings), vertical boards (barns, nearly half); roofs eternit (most), green, red-brown, dark or rusty sheet.
Tests: type and size pick the kind; the barn's doors, the cowshed's high windows and vent, the mono-pitch roof, the
greenhouse; footprint bounds.
Looked at in Baltic Drive: Zielanówek (Tłuszcz), Serock.

## D28 — Garages, garage rows, allotment huts and shacks (Tom: "Yes, garages", 19 Nov 2026)

Style `Garages` (cookbook R011–R014; Tom's "garages, small shacks"), for the types garage, garages, shed, hut and
allotment_house:
- **garage**: one box, a mono-pitch (most), low gable or flat roof, a 2.4 m up-and-over door on the side facing
  the road; skins: PRL sheet metal (blaszak: green, grey, blue, rust-brown), brick or plaster;
- **garage row** (garages over 30 m², or a long garage over 45 m²): a door per ~3.1 m bay along the side facing the
  access road, each door its own colour, brick piers between them, a fascia, a tar-paper roof falling to the back;
- **allotment hut**: painted planks, boards or plaster (green, blue, brown, cream), a gable (most) or mono-pitch
  roof, a door and a framed window, a porch on two posts on half;
- **shack** (sheds and huts, six in ten): planks or sheet with patches of other sheet and planks nailed over,
  a mono-pitch roof of rusty sheet, a door, maybe a window.
Tests: a garage row's door per bay toward the road in more than one colour; a single garage's wide door; an
allotment hut's door and window; footprint bounds for every kind.
Looked at in Baltic Drive: garage rows at Ksawerów, the allotment gardens by Górnicza (Praga-Południe).

## D29 — Fire stations, schools and kindergartens (Tom: "Fire stations, schools", 19 Nov 2026)

Style `Civic` (cookbook R044, R049), for the types fire_station, school, kindergarten (Baltic Drive also gives an
untyped building with amenity=fire_station or amenity=school these types, its D72):
- **fire station** (remiza OSP; 1,470 in Mazowsze with the amenity ones): storeys of 3.9 m (the ground floor holds
  the engines), a level floor (5 cm plinth); on the side toward the road one to three vehicle doors 3.4 × 3.5 m every
  4.6 m (red, sometimes white), a staff door beside them, a red sign band over the doors; windows upstairs; on six in
  ten of those over 120 m² a 3 m square hose-drying tower inside the footprint at the end away from the doors, 4–6 m
  over the roof, with slit windows and a pyramid cap (the type itself is the evidence for the tower);
- **school**: two or three storeys of 3.6 m on a 0.6 m raised ground floor, a classroom window per 3.6 m bay (up to
  2.6 m wide, two mullions and a transom), the main entrance up steps under a wide canopy with a glazed light over the
  door; the PRL "tysiąclatka" look (grey or white plaster, brick plinth) or renovated (pale walls, one accent colour on
  the bands, parapet and entrance), mostly flat roofs with a parapet;
- **kindergarten**: one or two storeys, smaller windows set lower, cheerful walls and frames, an accent colour.
No gym hall is invented where the footprint doesn't show one.
Tests: the fire station's tall doors toward the road, sign, level floor, and hose towers inside the footprint; the
school's levels, raised entrance toward the street and windows; the kindergarten's height and accent.
Looked at in Baltic Drive: the fire station on Limanowskiego in Grodzisk Mazowiecki, a school in Osiedle Jantar.

## D30 — Contemporary blocks of flats (Tom: "Yes, apartments", 19 Nov 2026)

Warsaw's new estates ("deweloperka", cookbook R025–R026) were drawn as PRL slabs. Style `Apartments`:
- rendered walls (white, light grey, warm white, beige, greige) and a second finish on some: wood-look boards on every
  fourth bay, graphite panels on every fourth bay, a graphite top floor, or a brick-slip ground floor;
- big windows (up to 1.8 m, a mullion), low ones with a glass guard (a French balcony) on the top floor;
- balconies standing out 1.4 m with frosted glass railings on a metal top rail on every second or third bay (every
  bay on a few), or loggias cut 1.3 m into the wall (four in ten);
- on the street side, on a little over half, a glazed ground floor of shop and service units (shop_entrance markers);
- entrances under canopies, one per ~28 m of the main wall; a slab edge over the ground floor; a flat roof behind a
  0.6 m parapet with a metal coping, a lift overrun and a ventilation box.
**Which blocks:** a mapped year decides (from 1992 contemporary, before PRL). Without one (most), the shape: odds of
0.3, +0.25 for a footprint deeper than 14.5 m (−0.1 under 12.5 m), +0.2 for an outline that isn't nearly a
rectangle, +0.1 for more than ten corners, +0.25 for six to nine storeys, −0.12 for four, five, ten or eleven
(the PRL standards), clamped to 0.05–0.9 and rolled once per building. Walled-in undated buildings stay with the
tenement and block styles; listed ones never qualify.
Tests: the year decides; undated deep seven-storey blocks are mostly contemporary and 12 m five-storey slabs mostly
PRL; railings, entrances and footprint bounds over five seeds. The PRL test block is now dated (1975).
Looked at in Baltic Drive: the new estates by Szamoty (Ursus/Piastów).

## D31 — Socialist realism, and party walls that need a neighbour behind them (Tom: "Bad building time", 20 Nov 2026)

Style `SocRealism` (cookbook R019, S09; MDM, Plac Konstytucji, Marszałkowska), tuned on Tom's Street View photos of
Marszałkowska 34 and 49 and Plac Konstytucji 5:
- one even grey sandstone (grey, pale, warm grey, weathered); the courtyard side plain render;
- a rusticated base of two storeys on blocks of six or more (one below): shops with big glass between stone piers,
  doors under stone lintels; on some long fronts an **arcade** 3 m deep behind **paired columns with capitals**,
  steps up to it, the shop fronts at the back, closed ends;
- above the base **windows in pairs** with a stone surround round the pair, a sill and a cap (heavier on the first
  floor over the base); **small stone balconies with balustrades** every third bay on two rows; colossal pilasters
  every second bay on some; relief panels on others;
- string courses over the base and under the top floor, a deep cornice, and an attic **balustrade with pedestals**.
**Evidence**, in order: an architecture tag; a mapped year 1949–1956; **stone or sandstone as the mapped material**
(new request fact `Material`, D23's vocabulary growing when a family needs it: MDM's pieces are tagged sandstone),
which also lets pieces in the air take the style (no base, shops or arcade up there); otherwise a block of five to
nine storeys, over 900 m², facing an avenue (a street of half width 5.5 m or more: dual carriageways come as two
ways), a perimeter block or a long frontage: always when listed (MDM is listed and mostly undated), else by a roll
shared by the district (the caller's "district" seed), so a quarter goes one way. A listed undated building under
seven storeys and 1,500 m² stays the kamienica's.
**Fixes found on Plac Konstytucji** (they apply to every style):
- storeys never overrule a part's mapped span (a 24–28 m piece tagged with the whole block's 9 levels stacked 21 m
  of wall);
- parts of a building make party walls by height **overlap** (a piece on top of another isn't blinded by it);
- **a party wall needs a neighbour on its outside** (checked 0.8 m out at three points along it) and not also on its
  inside (footprints that overlap on the map are behind nothing); and a wall of 20 m or more against a separate
  neighbour under 60 % of its height is a facade above it (a shop pavilion along a block's front), while short sides
  keep their firewalls. Neighbour rings carry a separate building's height (`Ring.Top`).
Tests: a 1952 block is socialist realism; undated avenue blocks often, never on a narrow street; a rich front and a
plain courtyard; footprint bounds; a top piece keeps its span and isn't blinded; a low pavilion leaves a facade, a
tall neighbour a firewall.
The blank wall left on the east of Plac Konstytucji was the game's doing (an inner piece drawn too); fixed there, Baltic Drive D78.

## D32 — Brutalism, and the "brutalist" preset (Tom: "Brutalism next", 20 Nov 2026)

Style `Brutalism` (cookbook S12–S14) with five facade grammars chosen per building: **fins** (deep vertical fins
between bays), **bands** (heavy spandrel bands over ribbon windows), **waffle** (an egg-crate grid, each window at the
back of its own box), **pilotis** (the ground floor glazed and set 2.5 m back behind columns, so the mass above reads
as cantilevered while staying inside the footprint), **towers** (blank stair and lift shafts at the ends of the main
wall, rising 3.5 m over the roof). Always: board-marked concrete (role `concrete_board`, `fin`), windows 0.5 m deep,
blank concrete ends on walls under 6.5 m, a 1.2 m fascia, a recessed entrance under a heavy canopy, a plant room.
Five concrete greys. Function is kept: it only dresses offices, civic buildings and (under the preset) flats.
**Evidence:** an architecture tag; a listed concrete civic building of 1962–1985 (a monument of its time); a dated
concrete civic or office building of 1962–1985 (by the district's roll, 55 %); an undated concrete one over 600 m²
and three storeys (30 %). In Mazowsze's data this is rare (one listed 1970s office near Warsaw's centre).
**Preset "brutalist"** (`BuildingRequest.Preset`, new; cookbook part D, P05 "Brutalist Warsaw"): the alternate city.
Offices, civic buildings and blocks of flats over 250 m² (untyped ones over 400 m²) take the style, except: listed
buildings, anything mapped before 1945 or since 1990, towers over 60 m (the glass skyline stays), stone, sandstone
and brick buildings (MDM and the old city were there first), and walled-in street rows. Houses, farms, garages and
churches never change.
Tests: the tag; seventies concrete civic often, flats never without the preset; the preset turns a block brutalist
but not a listed one or a house; all five grammars over forty seeds within a metre of the footprint.
Looked at in Baltic Drive with the preset: Ksawerów's office blocks (bands and blank ends), Plac Konstytucji (MDM
untouched).

## D33 — Interiors on demand, first archetype: the staircase block (Tom: "Interiors", 20 Nov 2026)
Milestone 3 starts with the commonest Warsaw building, the block of flats with staircases (klatkowiec), for the
`prl_block` and `apartments` styles. Two new pieces, both in `Interior/`:
* `Shell.Of(building)`: what an interior needs, small enough for a game to keep one for every block near the player
  (outline, storeys, datum, entrance doors, and every opening the facade made, read back from the infill quads that
  `Kit.WallWithOpening` puts at the back of each hole). Exteriors are generated first and far more often, so the
  window handshake runs this way round: the interior takes the facade's windows where they are.
* `InteriorGenerator.Generate(shell)`: the plan and its geometry. The wall with the most doors sets the frame. The
  outline is sampled across that wall; runs where its front stays on one line and it is 8.5–20 m deep become
  sections (a stepped slab gives several; steps and slanted ends are left solid). Each door on a section's front
  gets a staircase repeated on every storey: a landing at the door, a dog-leg stair (two flights of about 8 steps,
  a spine wall between them, a half landing at the back), a rail on the top floor. Two flats per landing, reached
  from the landing only: a hall with a short corridor, bathroom and kitchen on the door side, living room and
  bedrooms on the far side; the left flat also takes the room behind the staircase. Deep blocks (over 7.5 m behind
  the staircase) get a corridor along the back rooms and storage between, the hall running straight through.
  Flats narrower than 3.5 m stay sealed voids; doors with no staircase behind them stay shut (D11's fallback).
* Game scale (D11): doors 1.1 × 2.15 m, halls 1.5 m, stairs 1.33 m wide, ceilings at storey height minus 0.2 m.
* Output (`InteriorModel`): one mesh by material role (the staircase's oil-painted lamperia and whitewash, terrazzo,
  plaster, two wallpapers, kitchen paint, tiles, parquet, lino; colours seeded per building; open door leaves),
  physics boxes (walls and window glass solid, flights as ramps through the step nosings, a step and a ramp up to
  each street door from the lowest ground, jambs beside it), rooms with stable ids
  (`<building>/interior/s<storey>/c<staircase>/<L|R>/<kind><n>`), doorways, room markers, and a report:
  every room reachable from the street door (doorways and stairs), no flat through another.
* Layouts are invented, believable, never the real buildings' plans (D11). Not yet: kamienica, corridor blocks, point
  towers with flats all round the core, shops on the ground floor, balconies you can step onto, furniture, loot.
Tests: staircases and flats on every storey, reachability, windows following the facade, rooms inside the outline,
same shell same interior, L-blocks planned in their arm, stepped slabs in sections, storage in deep slabs. The CLI
`interior` command writes a plan as JSON (`InteriorModel.PlanJson`).

## D34 — Roomier interiors (Tom: "very cramped", 20 Nov 2026)
After walking in (Baltic Drive D81): the staircase is 3.8 m wide (flights 1.75 m, was 1.33), with a 2 m landing, a
2.7 m run and a 1.9 m half landing where the block is deep enough (they shrink back toward the old 1.3/2.3/1.3 m
only when fewer than 3.4 m of rooms would be left behind them). Halls 2.1 m (was 1.5), corridors 1.9 m (1.4),
bathrooms 2.5 m (1.9), bedrooms at least 3.2 m (2.6) and about 5 m (4.2), doors 1.3 × 2.3 m (1.1 × 2.15; bathroom and
storage doors 1.1 m), flats under 4.6 m left out (3.5). Deep blocks keep 5.5 m back rooms. Fewer, bigger rooms, as
D11 wanted. Window glass is a little more visible (it read as an open hole). Ceilings stay at the facade's storey
height.

## D35 — Balconies you can step onto, and openings without cracks (Tom, 20 Nov 2026)
Tom's dumps from inside: "balconies are not balconies", "gaps near the windows and the balcony".
* The PRL block and contemporary flats give their balcony doors their own infill role, `balcony_door` (glass that
  opens), and leave a `balcony` marker at each: the door's middle on the facade at the floor, out, and
  `Marker.Size` = (width along the wall, depth out; 0 for a ground-floor door out to the garden). Balcony markers stay
  out of the Noor export (no such kind in the spec; to propose). The contemporary French door lost its middle mullion.
* The shell carries the balconies; the interior makes their doors doorways (no pane, open in the physics), gives each
  balcony a slab and railings 1.15 m high for physics (the exterior draws it), and lists them (`InteriorModel.Balconies`).
* Openings: the interior's holes sit 1.2 cm inside the exterior's and their reveals run out to the facade line, in
  front of the exterior's own. They stopped 0.21 m in before, and the contemporary blocks' reveals end at 0.15 m: a
  crack round every window and balcony door.
* Not yet: loggias (their glass is 1.3 m in, behind the interior's outer wall, which stays blind there).

## D36 — Loggias you can step into (Tom: "make the loggias work too", 20 Nov 2026)
* The contemporary flats' loggias leave a `loggia` marker (the middle of the mouth on the facade at the floor, out,
  Size = width and 1.3 m depth); their glass back wall is `balcony_door` (it opens) and lost its middle mullion. Kept
  out of the Noor export, like balconies.
* The interior steps its outer wall back round each loggia: the room's wall is the glass at the loggia's back
  (passable), with the room's paint above it to the ceiling; the recess's sides get faces towards the rooms beside it;
  room walls that would cross the loggia's open air stop at its back; the loggia gets a concrete floor over the room's,
  and physics: its floor, a front rail 1.15 m high, and side walls. Loggias are listed with the balconies (`Loggia`).
* Also: the jambs of windows and doors in the outer walls faced into the wall; they face into the opening now.
* Not yet: a loggia that falls in front of a staircase opens off the stairwell.

## D37 — No loggias in front of staircases; easier doorsteps; narrow blocks keep their flats (Tom, 20 Nov 2026)
* Contemporary flats: no loggia or balcony door in a bay that a staircase stands behind (within 2.1 m of a door on
  that wall, on every storey); the stairwell gets ordinary windows, as the PRL block already did. At Skaryszew: 0 of
  33 loggias in front of the staircase (one opened off the stairwell before).
* The way up to each street door: the landing is 2.6 m wide with ramps down its front and both sides (coming at the
  door at an angle you met the landing's side, up to 0.9 m high); the jambs beside the door are on the wall line only
  (0.12 m, were 0.6 m and caught you).
* The roomy sizes of D34 had left narrow blocks with no flats at all (a 13 m point block: 9 rooms, all stairwell): a
  section now takes the tight staircase (2.9 m) and a 1.6 m hall when the roomy one would leave a flat beside it
  narrower than 4.6 m but the tight one wouldn't. That block has its 63 rooms back.

## D38 — NoorFengShui: furniture placed the way people place it (Tom and Noor: "we need NoorFengShui", 20 Nov 2026)
`Interior/NoorFengShui.cs`, run at the end of `InteriorGenerator.Generate` (switch: `InteriorGenerator.Furnish`).
* Programmes by room kind: bedroom (a double bed if the room is 3 m wide, else a single; a bedside table each side;
  a wardrobe; a desk with its chair over 10 m²; a bookshelf over 14 m²), living room (sofa, the TV unit on the wall it
  faces, a coffee table between, bookshelf, armchair, a dining table with chairs from 18 m²), kitchen (a counter along
  the longest free wall with the sink under a window and the cooker away from it, wall cupboards not over windows, the
  fridge at its end, a table with chairs from 7 m²), bathroom (a bath, or a shower if it won't fit; toilet; basin with
  a mirror cabinet; washing machine), hall (shoe cabinet, coat rack), storage (shelves).
* Rules: against a wall, back to it; never in a doorway, the swing before it, a balcony door or before a loggia's glass;
  tall pieces never before a window, low ones only under a sill at least their height; a bed's head never under a
  window. After each piece the floor is flooded at walking width (0.1 m cells, 0.3 m half-width from the wall gap):
  every door must reach every other and the front of every piece you use, else the piece goes elsewhere or not at all.
* Built from boxes in seeded colours (`f_wood`, `f_fabric`, `f_kitchen`...), one physics box per piece, and a
  `loot_<kind>` marker where things could be kept (drawer, wardrobe, fridge, cupboard, medicine, shelf).
* The interior records its outer openings per room (`InteriorModel.Apertures`); openings that only clip a room's edge
  block that wall but are not its doors (one was, with its front outside the room, and the kitchen stayed empty).
* Placeholder looks: the boxes are for swapping to real models by kind later (Synty or hand-made), Tom's call.
Test: furniture in at least 80 % of living rooms, bedrooms, kitchens and bathrooms; every piece inside its room and
clear of the others; no bed under a window; loot markers. A 15-storey block plans in ~0.3 s on a worker.

## D39 — Furniture shapes kept apart, so a game can swap in models (Tom, 20 Nov 2026)
Tom: "I want to be able to swap the assets with any model". Each `FurnitureItem` now carries its own generated shape
(`Shape`, building space, by material role) instead of adding it to the interior's mesh, and says whether it stands
against a wall (`AgainstWall`). A game draws the shape for the kinds it has no model for and places its own model on
the footprint for the rest; the physics boxes and loot markers stay the library's.

## D40 — Podlasie's wooden houses: the "podlasie" preset (Baltic Drive's second region; Tom: "Wooden villages first", 20 Nov)
Podlaskie's villages are the region's signature (the Land of Open Shutters: Soce, Trześcianka, Puchły; Czyże).
From photographs (Wikimedia Commons) and the Wikipedia article on the decoration of wooden houses in Podlachia:
* **What it is:** with `Preset = "podlasie"` the house family's cottage becomes the Podlasie wooden house:
  - walls of horizontal boards (`timber`) in honey varnish, ox-blood, brown, ochre, weathered grey, now and then blue,
    green or yellow;
  - the gable boarded in a chevron (battens parallel to the rakes, a white strip up the middle), above a little skirt
    roof, with white barge boards cut into teeth under the rakes; the attic window kept;
  - white window surrounds with a carved crown (nadokiennik: a board with a peak and two small ones), panelled
    shutters held open (a white board with two panels in blue, sky, green, brown or ochre), white corner boards;
  - the door on a long side (the gable faces the street), often under a porch (ganek) with posts and its own little
    boarded gable; roofs in red-brown, grey eternit, dark, green or red sheet.
* **Commoner cottages:** in Podlasie long one-storey footprints are cottages 78 % of the time (else modern or kostka),
  squarer small ones 55 %; a mapped year before 1970 is a cottage there (1945 elsewhere). Anywhere, a footprint
  mapped `building:material=wood` that isn't two storeys is a cottage.
* **Within a metre:** every piece (skirt, porch roof, shutters) stays within 1 m of the walls, as for every detail.
* **Cost:** about 1,700–2,400 triangles per house (a plain cottage ~550, a modern house ~650).
* `godot/test/shoot.gd`: photographs exported GLBs in a row (loads them at run time, hides the "-colonly" mass).
Tests: most podlasie houses are cottages; no podlasie dress without the preset; details within a metre and the door
on a long side (140 pass). Gallery samples `synthetic_podlasie` (10 seeds). Tom (20 Nov): "this looks amazing... good enough"; the look
stands. Possible later: glazed verandas, fences and benches.

## D41 — The Orthodox church (cerkiew), only on the map's word (Tom: "Orthodox churches next", 20 Nov)
A new style, `orthodox_church`, for a church, chapel or "religious" building whose OSM `denomination` contains
"orthodox" **and** whose `religion` is christian or unmapped (`denomination=orthodox` also tags Orthodox Judaism:
a synagogue in the data says `religion=jewish`, and stays a synagogue). No evidence, no onion domes (Tom's rule for
Podlaskie: onion domes only with OSM evidence). From photographs of Podlaskie's cerkwie (Wikimedia Commons):
* the body on the mapped outline under a gabled roof along its length (wings for a cross-shaped plan, a flat roof for
  an outline too ragged for one); the door in the most west-facing wall (churches face east), with steps;
* a raised octagonal drum over the nave with a band of small windows, a cornice and an onion dome (a 12-sided lathe);
  a small drum and onion over the sanctuary at the east end; at the west end a square tower over the entrance,
  rising past the ridge with a belfry, under a tented spire or a small onion on a little drum;
* the eight-pointed Orthodox cross, gilded, on every dome and spire (three bars, the lowest slanted);
* wooden (`timber`) when mapped as wood, else 75 % in Podlasie (the preset) and 35 % elsewhere, never when big
  (> 450 m²): painted blue (most often), sky blue, pale blue-grey, green, white, or honey wood, white corner boards
  and white surrounds peaked over house-sized windows; masonry: yellow brick, white, cream or pink plaster with tall
  windows; roofs silver-grey, green, blue or dark; domes like the roof, gilded, blue or dark.
* `BuildingRequest.Religion` and `.Denomination` (and the recipe now records Material, Denomination and Preset).
About 2,300–2,900 triangles. Tests: three orthodox denominations are cerkwie; no denomination or roman_catholic is
not; an orthodox synagogue is not; onion and cross above the ridge, within a metre, the door at the west; mostly
wooden in Podlasie; deterministic (151 pass). Not yet: churches mapped in parts (towers and domes as
building:part, like Warsaw's cathedral) keep the old meshes; Catholic churches; the Tatar mosques.

## D42 — Mosques: Podlasie's Tatar mosques, and modern ones (Tom: "Tatar mosques", 20 Nov)
A `mosque` style for a building the map calls a mosque: `religion=muslim` on a mosque, place of worship or untyped
building, or `building=mosque` with no religion said (Warsaw's Wilanów mosque is tagged only that); not an office
(`office=religion`) or a tomb. From photographs of the two Tatar mosques that stand (Wikimedia Commons):
* **long** (Kruszyniany's kind, a footprint at least 1.25 times as long as wide): vertical boards painted green (or
  grey-green), a gabled roof; at the front end two tall square towers on the corners with arched windows, a white
  cornice and small dark cupolas; an arched (barrel) porch at the door; a small cupola on the ridge behind the
  middle; pointed arches over the side windows;
* **square** (Bohoniki's kind): horizontal boards in plain wood (or weathered grey, or green), a hipped roof, an
  octagonal lantern in the middle with small windows and a dark dome, a little gabled porch with posts;
* **modern** (not historic, not mapped as wood, not small in Podlasie): white, cream or sand plaster, a dome on a
  drum over the hall (green, gilded, white or blue), and on a mosque over 200 m² a slim minaret at the back corner
  with a balcony and a pointed cap;
* every dome and cupola has a gilded finial: a spike, two balls and a crescent opening upward.
Tatar when historic (heritage), mapped as wood, or under 400 m² in Podlasie. The front: the street end for the long
kind, the street side for the others; the door in the middle bay of that wall, windows beside it.
1,600–3,500 triangles. Tests: the two kinds by footprint, the map's word (building=mosque counts; a church, an office
or an untyped building doesn't), finials, within a metre, a minaret on a big modern one (157 pass).
The Orthodox style's drum and pyramid helpers are now shared (internal).

## D43 — Catholic (and other Western) churches (Tom: "Catholic churches next", 20 Nov)
A `church` style for a church, chapel, cathedral, basilica, monastery or convent that is Christian or says nothing, and
isn't Orthodox (D41); an untyped building or "religious" one only when the map says Christian. In the joined data
about 3,000 church-kind buildings: 1,532 churches and 512 chapels tagged roman_catholic, hundreds untagged, a few
Lutheran. Five kinds, from the map's year or material when it has them, else by chance (Podlasie a little more wooden):
* **gothic** (neo-Gothic red brick, 1800–1944 three in four; Poland's commonest village and town church): a 52° roof,
  pointed windows with stone-coloured heads and glazing bars, buttresses with sloped tops between the bays, a cornice,
  a west tower with a belfry, clock discs and a dark spire (patinated copper, slate or black), twin towers on a big
  wide one; on the `brick` surface (the shader's brick);
* **baroque** (before 1800, or a monastery or convent): white, cream, yellow or ochre plaster, pilasters, round-headed
  windows, a cornice, a west tower under a bulb, a lantern and a smaller bulb;
* **modern** (after 1945, or concrete): light walls, tall strip windows, a low roof, a tall slender tower with a big cross;
* **wooden** (mapped as wood, 5 %, 15 % in Podlasie): dark boards, a dark roof, a boarded tower with a tented roof;
* **chapel** (under 60 m²): plastered (now and then brick), a gabled roof, a small bell turret on the ridge, a cross.
Oriented east: the portal and tower at the west end. A footprint with an apse (or anything not a rectangle) gets its
pitched roof over the nave's rectangle, trimmed from the east end until it stands in the footprint, and a flat roof over
the rest. Latin crosses, gilded. 500–4,500 triangles. Tests: the kinds by year and material, a chapel, Orthodox and
synagogues and untyped buildings not this, a tower with a cross above the roof, the door at the west, within a metre
with and without an apse (167 pass). Not yet: churches mapped in parts keep the old meshes; towers on ragged
outlines are left out when no square fits; Lutheran churches look Catholic.

## D44 — Podlasie's villages mostly wooden (Baltic Drive's joined map, 21 Nov)
Seen in the game at Trześcianka and Soce (the Land of Open Shutters): most houses came out modern. The villages are
mapped as `building=yes` (330 of 368 buildings within 500 m of Trześcianka's centre), half of the houses squarer than
D40's 1.25 and some over 170 m² with sheds built on, so they fell to the general mix. Now in Podlasie any one-storey
house under 240 m² is a cottage 85 % of the time when its footprint is at least 1.15 times as long as wide (65 %
when squarer); the rest modern or kostka. (Baltic Drive also stopped passing the importer's guessed heights for
house-sized buildings, its D104: 6.5 m had read as two storeys.) 167 tests pass.

## D45 — House interiors: a hall from the door, rooms either side, a straight flight (Zone, 11 Dec 2026)
Zone (a game set in a Polish-flavoured countryside) needed its houses enterable; the second archetype after the
staircase block (D33). `Interior/HouseInterior.cs` (the generator is now a partial class), style `house`: cottages,
kostka cubes, villas, Podlasie's wooden houses. `Shell.Of` takes houses, one storey included.
* **Plan.**
  * The front door's wall frames the plan. The house must be close to a rectangle (≥ 90 % of its box) and at least
    5.5 m each way; an L or a wing gets no interior yet.
  * A hall runs from the door to the back wall: 2.4 m wide in a house with an upstairs, 1.9 m in a one-storey house.
    A side narrower than 2.4 m joins the hall.
  * Each side is split along the hall into rooms of about 4.2 m. One-storey houses with fewer than three rooms split
    a bathroom (2.6 m) off the back of the deepest room.
* **Rooms.** Ground floor: the living room (the largest toward the front), the kitchen (toward the back), a bathroom
  when it is the only floor or has four rooms, then bedrooms (storage when under 7 m² below a bedroom floor).
  Upstairs: a bathroom and bedrooms.
* **Doors.** Each room has a door onto the hall, clear of the flight and the well. A room whose whole wall is flight
  goes through a neighbour on its side that has a way in (repeated until the doors chain).
* **The stairs.**
  * A straight flight 1.05 m wide along one hall wall, risers ≤ 0.19 m on a 0.27 m going (steeper in a shallow
    house), starting 1.5 or 2.2 m inside the door, ending at least 1.2 m before the back.
  * Of the two walls and two starts, the first that leaves every room on that side a door wins; a wall with no
    rooms beside it first. If none fits, the house is planned as one storey.
  * Steps and risers, a closed side (a cupboard under the stairs) with physics, a ramp through the nosings.
    Upstairs the floor and the ceiling below are open over the flight, with a rail along the well's open side and
    front end; you arrive over its back end. The physics slabs are open there too.
* **New: `InteriorModel.KeepOut`** (storey, rectangle in the frame). NoorFengShui keeps furniture off it: here the
  flight with room to step on and off, and the well.
* **Shared with the staircase block:** the outer walls (taking the facade's windows), partitions, door leaves,
  materials, the way up to the door, furnishing and reachability. The way in for validation is the ground floor's
  hall; storeys are joined hall to hall.
* **A threshold under every street door** (both archetypes): a slab through the wall's thickness from the landing
  outside to the floor inside. Zone's narrow walker (0.18 m radius) dropped into the 0.3 m slot under the doorway and
  stuck there.
* Tests (`HouseInteriorTests`): a cottage, a two-storey house, a Podlasie house and a 21 × 15 m villa get hall,
  living room, kitchen, bathroom, bedrooms upstairs, a tilted flight, one way in and furniture. Rooms stay inside,
  furniture keeps off the stairs, the same house gives the same interior, and at least 90 % of 60 random houses
  (8–21 × 7–16 m, one or two storeys) plan with no errors. Not yet: L-shaped houses, attics under the roof, cellars.

## D46 — Decay: abandonment for every style, outside and in (Zone, 11 Dec 2026)
Zone's world is abandoned. `BuildingRequest.Decay` (0 kept .. 1 a ruin) runs a pass over the finished exterior
(`Generation/Decay.cs`, after the style and the passages, before the mass) and the interior follows from the shell.
It is seeded per building ("decay" stream) and works by role, so it applies to every style.
* **Openings.** Each pane (a `glass` or `balcony_door` infill quad) breaks with chance 0.85 × decay and is boarded with
  chance 0.25 × decay; each door is missing (0.6 × decay) or boarded (0.35 × decay).
  * Broken: a near-black `void` a little behind where the pane was, with two `shard` triangles left in the corners.
  * Boarded: weathered planks (`boards_old`) nailed across in front of the opening, slightly tilted, one now and
    then fallen off.
* **Roofs** (decay ≥ 0.35): one to three holes on the `roof` module's upper surface.
  * Radius 0.7 to 1 + 1.4 × decay, kept clear of the slope's outline (its edges not shared by two of its triangles)
    and of each other.
  * Every group of the roof module near a hole is split adaptively (pieces ≤ 0.75 m, only where they overlap a hole:
    whole slopes split at 0.5 m had turned a village into 70 M triangles) and the pieces inside a ragged circle
    dropped. A few rafters survive across the hole.
  * Each hole is a `roof_hole` marker (centre, radius), kept out of the Noor export like balconies.
* **Grime:** every material darkens toward a stain (55 % × decay; glass 20 %) and gets rougher.
* **The shell reads the decay.**
  * A `void` opening is a `broken` window (the interior draws no glass there), or a doorway where a door went.
  * Openings inside other openings (the shards) are dropped.
  * `Shell.Decay` and `Shell.RoofHoles` carry the level and the holes.
* **Inside** (`Interior/InteriorDecay.cs`, both archetypes):
  * Materials grimier.
  * Half the door leaves gone at full decay, and 40 % of the furniture looted (NoorFengShui skips it).
  * The top floor's ceiling open under each roof hole (tiles of 0.5 m), a heap of rubble below with a low box to walk
    over.
  * Rubble lumps and loose boards on every floor, about 0.45 × decay per m², kept off the stairs.
* Tests (`DecayTests`):
  * Decay 0 changes nothing.
  * A ruin has voids, boards, a roof hole and grime; inside it has rubble, fewer pieces, no glass in its broken panes
    and an open ceiling, with no errors.
  * The same ruin every time; a block of flats and a barn decay too.

## D47 — Surfaces: what materials are made of (Zone, 11 Dec 2026)

A renderer with textures (Zone) wants to know whether a red wall is brick or pink plaster. Colour alone can't say, so
a material now carries an optional `Surface` (`Model/Surfaces.cs`): plaster, brick, wood, roof_tiles, fibre_cement,
metal, concrete, felt, floorboards, tiles, wallpaper, lino, stone, or none (glass, trims, signs, fabric).

* The renderer uses the surface for pattern and relief only; the colour stays the material's own, so the palettes
  keep deciding how a building looks.
* Styles tag a material where they choose its finish (`Kit.Mat(..., surface:)`): house walls are wood for plank
  cottages and Podlasie's boarded houses, plaster otherwise.
* Everything untagged gets its role's default (`Surfaces.Default`): brick and chimney are brick, boards and doors wood,
  plinths and steps concrete, cladding and railings metal, and so on.
* Roofs nobody tagged go by colour (`RoofByColour`): metallic or dark is sheet metal, reddish is clay tiles, and the
  rest is the grey asbestos-cement (eternit) of the region's old roofs.
* Not in the GLB export yet: Noor Interchange has no field for it; proposing one comes with the first tool that
  needs it.
* Tests (`SurfacesTests`): every material of eight styles resolves to a known surface (decayed ones too), the
  defaults are right, and cottages come in both wood and plaster.

## D48 — Authored floor plans: plan, check, build (Tecton, 16 Dec 2026)
Tecton (the authoring studio, github.com/badsadcode/Tecton) could rename rooms, change their kinds and move furniture,
but it couldn't move a wall, merge or split rooms or add a door (Tecton's T26): the interior's geometry came from the
generator's private room plan. Now the plan is public data, and the generator builds every interior from a plan.
* **The plan** (`Interior/AuthoredPlan.cs`, plain classes, JSON with `ToJson` / `FromJson`):
  * `AuthoredPlan`: `Version` (1), `Building`, `Archetype` (`block`, `house`, `kamienica`), `Frame` (origin and u
    axis in building space), `Levels`, `Sections`.
  * `AuthoredSection`: `Box` (the outer walls' facade lines; rooms stand 0.3 m inside), `Entrances` (a door of the
    shell by id, and the ground-floor room it opens into), `Stairs`, `Storeys`.
  * `AuthoredStair`: `dogleg` (blocks and tenements: centre `U`, `HalfWidth`, `Landing`, `Run`, `HalfLanding`, from
    the section's front wall, needing a room of kind `stair` with exactly that rectangle on every storey) or
    `straight` (houses: `Flight` rectangle, `Steps`, `WallAtU0`).
  * `AuthoredStorey`: `Rooms` (`Id`, `Kind`, `Flat`, `Rects` in the frame, like `Room.Rects`) and `Doors` (`From`,
    `To`, `AlongU`, `Line`, `At`, `Width`, `Height`, `Leaf`).
* **The API:**
  * `InteriorGenerator.Plan(shell, out why)`: the plan the generator would build.
  * `InteriorModel.ToAuthoredPlan()`: the plan a model was built from, with room kinds as the model has them now.
  * `InteriorGenerator.Check(shell, plan)`: the plan's report.
  * `InteriorGenerator.Generate(shell, plan, out why)`: the model, or null and the errors.
  * `Generate(shell)` is now `Plan` then the same build. `Shell.Of`, `Generate(shell)` and `Generate(shell, out why)`
    are unchanged for Baltic Drive.
* **The check** (codes `plan.*`):
  * Errors:
    * `version`, `archetype`, `frame`, `levels`, `sections`, `storeys`.
    * `outside`: a box outside the footprint, or a room outside its section's walls.
    * `overlap`, `room_id`, `room_rect`.
    * `stair`: a staircase without its room on some storey, mixed sizes in a section, a flight not inside one room,
      too steep.
    * `entrance`: an unknown door, a door not on the front wall or not opening into its room.
    * `door_rooms`, `door_size` (game scale, D11: 1.1 × 2.2 m at least).
    * `door_wall`: not on a wall between its two rooms all along its width.
    * `door_overlap`.
    * `door_stair`: into a staircase other than at its landing, or onto a flight's side.
    * `unreachable`: a room no way in reaches through doors and stairs.
  * Warnings:
    * `window_blocked`: a wall between two rooms meets an outer wall inside a window. The generator's own block and
      house plans do this often (their rooms fall where they fall behind the windows, D33), so it stays a warning.
    * `room_kind`: a kind the furnisher doesn't know.
    * `building`: made for another building.
* **The round trip:** generate → `ToAuthoredPlan` → JSON → `Generate(shell, plan)` gives the same mesh (float for
  float), colliders, rooms, doors, markers, apertures and furniture. The authored path's report also carries the
  check's warnings. Every generated plan passes the check without errors.
* Blocks are byte-identical to before; houses too, except their `sections` metric now reads 1 (it read 0).
* Tests (`AuthoredPlanTests`):
  * Round trips for slabs, a deep block, an L-block, houses of one and two storeys and a ruin.
  * JSON is exact, and generated plans pass the check.
  * Edits build: two rooms merged, a room split with a door between, a wall moved and a door added, a kind changed
    on the model, a block flat reshaped.
  * One refusal per error code, and the `window_blocked` warning.
* Not yet: staircases change position, not shape; entrances are the exterior's doors, so a plan can't add a street
  door; one straight flight per house; L-shaped sections.

## D49 — Kamienica interiors, first cut: the street-front tenement (Tecton, 16 Dec 2026)
The kamienica (D9, D10, D13) had no interior. Now `Shell.Of` takes it (`Shell.Styles` adds `kamienica`), still
without holes, and `Interior/KamienicaInterior.cs` plans it on the block's sections and dogleg staircases (archetype
`kamienica` in the plan, D48). Rules proposed to Noor in NOOR_SAGE.md Q13.
* **The staircase** is behind the street door (the door's bay), roomy where the depth allows (D34). It narrows
  (D37) when the roomy one would run into the windows or shop fronts of the bays beside it.
* **A flat each side of the landing:**
  * a hall along the staircase, its outer wall moved to miss the street windows (1.5 to 2.8 m wide; the tight hall
    in a narrow flat);
  * the street rooms, 4.2–6 m deep, in an **enfilade**: the salon by the hall, then bedrooms, about 4.8 m wide
    (3 m at least), their doors in line 1 m from the windows; the walls between them on the piers between windows;
  * a corridor behind the street rooms (the last one also opens onto it);
  * on the yard: bathroom, kitchen and a maid's room (służbówka) where there's room, their walls between the yard
    windows;
  * the left flat's pantry behind the staircase, off its kitchen or hall;
  * shallow houses: the kitchen off the hall, the bathroom through it, a back room through the street room before it.
* **Narrow sides:** a 14 m tenement gives a room and a kitchen each side (pokój z kuchnią); a side too narrow for a
  flat gives store rooms off the landing.
* **Shops** (D10) on the ground floor, where the facade has open shop fronts:
  * one shop per open shop door, split on the piers between their fronts, each with a back room;
  * the shop by the staircase also opens onto the landing; shuttered fronts join the next shop;
  * furnished with a counter (`shop_counter`, loot `till`), shelves and, in a big one, a display stand.
* **The shell knows the shop doors** (`Shell.ShopDoors`, from the `shop_entrance` markers). The exterior draws the
  shop's door and stall riser as boxes in front of the display window, and these read back as door openings; the
  interior ignores them. A shop door the plan uses opens the window from the floor (1.15 m, centred on the drawn door,
  kept inside the window), with a way up from the pavement like the street doors'.
* **No windows on party walls** (D4: the facade makes none). The attic (D13) isn't a storey and stays closed.
* **Gallery:**
  * buildings with an interior also write `<name>.interior.glb` (rooms and furniture, same pivot);
  * the 3D view has a cutaway button that slices exterior and interior 1.6 m above each storey's floor;
  * new sample `synthetic_kamienica_shops`.
* Tests (`KamienicaInteriorTests`):
  * a staircase and flats on every storey;
  * the enfilade, and kitchens and bathrooms off the street;
  * every room reached, no flat through another;
  * shops with back rooms and open doorways (no collider in them);
  * party walls blind and no wall in a window across tenements 14–23 m wide and 11–16 m deep;
  * a byte-identical round trip.
* **Limits:**
  * no courtyard tenements yet (holes: `Shell.Of` still returns null);
  * one section 8.5–20 m deep, so a 26 m deep tenement gets none (with a reason);
  * doors off the front wall stay shut;
  * the staircase is the block's (behind the door, not at the back with a sień);
  * no brama inside;
  * the samples' real tenements: 3 of the 6 without courtyards plan.
* **Next:** courtyard buildings, i.e. the front house past the brama, and the oficyny (side and rear wings) reached
  from the yard staircases (D7, D8). Each wing a section of its own with its staircase at the yard door, and smaller
  flats. Noor's answer to Q13 first.

## D50 — A house's flight can climb the other way (Tecton, 16 Dec 2026)
Tecton's authors can move a house's flight (its T33) and now turn it round. `AuthoredStair.Reverse` (straight flights):
the flight climbs towards -v, its foot at `Flight.V1` and its top at `V0`. Everything that knew which end was which
follows it: the steps are laid from V1 with their risers facing +v, the walk-up ramp rises towards -v, the rail across
the well upstairs stands at the end you don't arrive at (V1), and the furniture keep-out (D45) leaves room at the foot
(V1 side downstairs) and at the arrival (V0 side upstairs). The check needs nothing new: a flight inside one room,
doors clear of its sides. The generator never reverses its own flights, so generated interiors and the round trip
(D48) are unchanged, bit for bit. A flight along u (turned a quarter) is not here yet.

## D51 — A house's flight can run along u (Tecton, 16 Dec 2026)
After D50 (the other way), a quarter turn: `AuthoredStair.AlongU` lays a straight flight climbing along u (towards +u,
or -u with `Reverse`), its width across v. `WallAtU0` then means its closed side is against the wall at its V0 side
(else V1): the "low side across the climb", as U0 is for a flight up v. The steps, risers, the closed side and its
physics, the walk-up ramp, the rails round the well upstairs (along its open side and across the end you don't arrive
at) and the furniture keep-out all follow the axis (`HouseStairsAlongU`). The check measures the flight's width and
going on the right axes and refuses a doorway onto either of its sides. A flight along u needs a room about four
metres across, so in a generated house it usually goes with merging the hall and a room. Off by default: generated
interiors and the D48 round trip are unchanged, bit for bit.

## D52 — Courtyard tenements, first cut: the front house (Tecton, 16 Dec 2026)
D49 gave street-front tenements interiors; a tenement built round a courtyard had none. Now its **front house**, the
range along the street in front of the yard, gets one, by D49's rules, and the wings (oficyny) stay closed.
* **The shell knows the yards and passages.** `Shell.Of` takes a kamienica with holes (other styles with holes still
  get no shell); `Shell.Yards` are its holes, `Shell.Passages` its ways through the ground floor (D7), read back from
  the passage modules and their two end markers: the street and yard ends, the width and the ceiling.
* **The front house ends at the yard.** The planner's cross-sections count the yard's walls, so the section in front
  of the yard runs from the street wall to the yard wall (the corners over the side wings belong to it too). A yard too
  close to the street (under 8.5 m of house) gives no section, and says so.
* **The brama stays a passage.** On the ground floor no room stands in it: the rooms beside it stop half a partition
  short of its edges, so their walls stand behind the passage's own side walls; the outer walls are open at both its
  ends (faces and physics), as for a door, and the ground floor's slab leaves it out (the passage runs at street
  level: a slab there would be a half-metre step at its mouth). The side of the staircase it cuts is planned as usual up to it; beyond it
  only shops with their own street doors (and back rooms), else that ground floor stays closed. Upstairs, the flats run
  over the brama as before.
* The yard doors behind the street staircases (D8) open onto rooms of the flats, so they stay shut for now.
* **Not yet (Noor, Q13):** the side and rear wings. A side wing's staircase starts at a yard door on its side, at right
  angles to the front house's, and an authored plan (D48) has one frame for all its sections; wings need a frame of
  their own per section. And the pokój berliński, the corner room joining the front house to a side wing.

## D53 — Courtyard tenements: the wings (Tecton, 16 Dec 2026)
D52 gave a courtyard tenement's front house its interior and left the wings (oficyny) closed. Now the side wings and the
rear wing get theirs, each reached from the yard by a staircase of its own.
* **A wing has its own yard door.** The kamienica's facade (`Entrances.Place(..., wings: true)`) gives every yard wall
  with a wing behind it a staircase door: one per 13 m or so, in the middle bay(s). Not the front house's yard wall
  (behind it is the street front: its staircases reach the yard through, D8), and not a wing thinner than 5.1 m (no
  staircase fits) or deeper than 20 m (that's no wing). Existing courtyard kamienice gain these doors: their yard
  facades change.
* **A section can face another wall: `AuthoredSection.Turn`.** 0 to 3 quarter turns: its front is its box's V0 wall (0,
  the plan's own front), U1 (1), V1 (2) or U0 (3). It is planned and built in its own frame, the plan's turned about
  the same origin, so a side wing's dogleg starts at its yard door and climbs away from the yard like any other. Its
  **rooms and doorways stay in the plan's frame**, like every section's (a quarter turn keeps rectangles rectangles),
  so the model, the furniture and an authoring tool see one frame; only its staircases are read through the turn: a
  dogleg's `U` is the plan's coordinate along the section's front (a v for turns 1 and 3). `ToLocal`/`ToPlan`,
  `LocalAlong`/`PlanAlong`, `AlongAxis`/`InAxis` and `Core` do the turning for anyone else. `Turn` is written to JSON
  only when it isn't 0: older plans read and write as before, byte for byte. `Check` refuses a turn outside 0 to 3, or
  a turned section with anything but dogleg staircases (a house's flights have their own turn, D51).
* **The wings' sections.** After the front house, for each yard: the **rear wing** behind it, across the yard's width
  and on across the corners while its back stays on one line (turn 0); a **side wing** either side, from the front
  house's back to the rear wing's front (turn 1 on the plan's low-u side, 3 on the high-u side). A wing that overlaps
  a section already planned is left out.
* **A wing's staircase fills its depth:** as roomy as the depth allows (D33's sizes), squeezed down to a 1.2 m landing,
  2.1 m run and 1.2 m half landing (4.5 m inside, the 5.1 m wing). Thinner: the wing stays closed, and says why. Where
  the wing is deeper than the roomy staircase, the space behind it is a store room off the left flat (D49's pantry).
* **Its flats are one room deep** (single-tract, every window on the yard, the back wall a firewall or the
  neighbour's): beside each staircase a flat whose kitchen opens off the landing, with its bathroom behind it where the
  wing is deep enough, then the rooms in a row through it (living room, bedrooms), doors in line by the windows. A
  side too narrow for that is a one-room flat (the room with a stove: kind living), narrower still store rooms off the
  landing. Walls between rooms miss the windows of both long walls (the back has some where no neighbour stands
  against it).
* **Not yet (Noor, Q13):** the pokój berliński (the corner room joining the front house to a side wing: the corners
  stay with the front house and the rear wing, walls between them), and the poorer rear wing's shared WC on the half
  landing (every flat gets its own bathroom where one fits, game scale).

## D54 — The pokój berliński (Tecton, 16 Dec 2026)
Where a side wing meets a courtyard tenement's front house, the front house's flat behind the wall now reaches round
the corner into the wing: the wing's end room becomes its **pokój berliński**, the big corner room lit from the yard.
The flat's own back rooms there were blind (the wing stands against them), and the Berlin room is what solved that in
the real ones.
* **Doorways between sections.** An `AuthoredDoor` may join a room of its storey's own section to a room of another
  section on the same storey (it's kept in either section's storey). It stands on the line the two sections' boxes
  share (each box's edge), clear of their outer walls' ends, an open doorway (`Leaf` false: no leaf through two walls
  yet). `Check` reads both sides of it past the outer walls; refuses one off the shared line (`plan.door_wall`), with a
  leaf (`plan.door_leaf`) or into a staircase (`plan.door_stair`). The builder cuts it through both sections' outer
  walls (a hole of kind "through": reveals, jambs, a floor across the joint, open physics, no aperture) and it is a
  doorway of the model like any other (reach, furniture: the furnisher finds doorways an outer wall's thickness off a
  room's edge now).
* **The planner's Berlin room.** For each side wing on each storey: its end room against the front house (the street-
  front sections, not the rear wing), and the front house's room behind the wall from a flat (living room, bedroom,
  hall, kitchen, in that order; not a bathroom, store, staircase or shop) sharing at least a doorway's width of it. The
  end room becomes a living room of the front house's flat, with a doorway through in the middle of what they share.
  The wing's flat gives it up only if it keeps its kitchen and a living room (its doorway into the end room goes); a
  one-room flat there becomes the corner room whole, keeping its door to the wing's landing (the back stairs, the
  kuchenne schody). None where the front house has no flat behind the wall (shops on the ground floor).
* **Not yet:** a door leaf in a doorway between sections; the user drawing one (Tecton can't: the rooms are two outer
  walls apart); the poorer wings' shared WC (Noor, Q13).

## D55 — The wings' shared WC (Tecton, 16 Dec 2026)
The oficyny were the poorer part of a courtyard tenement, and their flats often had no WC of their own: one on the
staircase served the floor. Now a wing's flats (D53) share a WC off the landing instead of each having a bathroom.
* **On the landing, not the half landing.** Tom's choice: a WC on the real half landing needs a room whose floor is
  between storeys, which BadBuilding doesn't build; this one is at floor level, its door off the landing. The half
  landing can come later.
* **A longer landing.** The landing's side wall takes two doors: the WC's, nearer the yard door, and the flat's beyond
  it. So a wing whose staircases have a WC gets a 3 m landing (the run and half landing as roomy as the rest allows,
  down to 2.1 and 1.2 m): a wing at least 6.9 m deep (6.3 m inside). Shallower, the flats keep their own bathrooms.
* **In the flat's corner.** The WC (kind bathroom, no flat: shared) takes the corner by the yard wall and the landing,
  1.7 m deep and 1.2 to 2.3 m wide, as near 1.6 m as its side wall can stand and miss the yard's windows; the first
  room of the flat (the kitchen, or a one-room flat's room) wraps round it as an L. On the landing's right, else its
  left; where neither side has a place for it, that landing has none and its two flats keep their bathrooms.
* **Small is fine.** A shared WC can be under 2.5 m²: `Validate` doesn't call it a tiny room.
* The pokój berliński (D54) still works with the L-shaped rooms; the WC stays on the landing, nobody's.

## D56 — The safety net: golden fingerprints, thread safety, a benchmark (Tecton, 16 Dec 2026)
Games store no buildings: Baltic Drive generates all of Poland's from the same requests every time it streams them in
(Tecton's docs/BALTIC_DRIVE.md). So every change to this generator is a change in the game, on every building it
touches, and nothing showed which. Now something does.
* **A fixed set of buildings** (`src/BadBuilding.Cli/Corpus.cs`, version 1, 368 buildings): the real Warsaw samples
  and the synthetic shapes; 240 game-like requests the way Baltic Drive's adapter makes them (footprints of every kind
  including courtyards, OSM types and facts, party-wall neighbours, a street, sloping ground, district seeds, presets,
  decay), each choosing its own style; and every style forced on four footprints. Made with its own SplitMix64 and
  rounded to the millimetre, so the set never moves when the generator does. All 15 styles and all four interior
  archetypes are in it (90 interiors, 5,495 rooms).
* **Golden fingerprints** (`tests/BadBuilding.Tests/Golden/buildings.json`, one line a building): a hash of everything
  a game reads, exterior (style, plan, report, every module's mesh by role, materials, markers) and interior (rooms,
  doorways, furniture and its shapes, colliders, markers, apertures, the mesh). Floats to the millimetre (or the
  thousandth), to read past the last bit two machines may disagree on. A change shows as "n of 368 buildings changed",
  by style, with what changed; a change that is meant is accepted with
  `BADBUILDING_GOLDEN=accept dotnet test --filter Every_building_is_the_same` and the golden file committed with it,
  so the diff says which buildings a change touched.
* **Promises tested:** many threads give the same buildings as one; a shell saved as JSON (System.Text.Json with
  fields, Baltic Drive's D88) plans the same interior; `Rng.Fnv1a` keeps its values (games pick models and loot with
  it); every style and every interior archetype is in the net.
* **Furnishing said per call.** `InteriorGenerator.Furnish` was a static switch, and Tecton changed it for its own
  generations, under a lock of its own: a game furnishing on other threads could have caught it switched off.
  `Generate(shell, out why, furnish)` and `Generate(shell, plan, out why, furnish)` take it per call; the static stays
  as the default for the old overloads (set it once, before generating, never while others generate). Tested: bare
  and furnished interiors on many threads at once don't mix.
* **The benchmark:** `badbuilding bench [--rounds 3]` (in Release) times the set as a game generates it: exteriors by
  style, interiors, and all cores at once. First numbers (16 Dec, a 4-core cloud machine, Release): exteriors 1.15 ms
  mean, 0.46 median, 4.4 p95; 1,878 a second on 4 cores; interiors 8 ms median, 127 ms p95, 436 ms at worst (the
  biggest courtyard tenements with their wings and furniture).
* Checked that the net catches a real change: a shared WC 5 cm deeper (D55) showed as exactly the two courtyard
  tenements with WCs, interiors changed. (5 cm wider changed nothing, rightly: their WC walls dodge windows to the same
  place.)

## D57 — Interiors for socialist realism's blocks and brutalism's blocks of flats (Tecton, 16 Dec 2026)
Tom: "Start interiors for socialist realism and brutalist blocks". Two more of the fifteen styles get interiors
(`Shell.Styles`), each on the planner nearest to how it was built:
* **Socialist realism (D31) on the tenement's planner (D49).** MDM and the rebuilt avenues continued the street
  frontage: staircases behind the street doors, flats either side, shops along the ground floor. So a socrealism
  block is planned as a kamienica is (archetype `kamienica`): its street doors' staircases, enfilade flats, a shop
  behind each shop door, and round a courtyard its front range (D52; `Shell.CourtyardStyles`). Its wings stay closed:
  its yard walls have no staircase doors (D53's are the kamienica's). Its shop fronts are one pane of plate glass with
  the door in the middle (role `shopfront`), not the tenement's display window with a door box in front: the shop
  logic reads both now (`ShopBoxes`, `KamSection`, `BlockOpenings`).
* **Brutalism (D32) on the block planner (D33), for its blocks of flats only.** Brutalism also dresses offices and
  civic buildings, whose function stays theirs: those (any type but apartments, residential, yes or none) get no
  shell, and Tecton says so. Its blocks of flats now get a staircase door every 26 m, as the PRL block does (one every
  40 m left a 60 m block one staircase and flats 27 m wide); offices and civic buildings keep one every 40 m. This
  changes the facades of brutalist blocks of flats (seven buildings of the safety net's set, D56).
* **Not where the ground floor is set back** behind columns: socialist realism's arcade and brutalism's pilotis put
  the ground-floor wall (and the door) 2.5 to 3 m behind the facade line, and the rooms would stand in the colonnade.
  `Shell.SetBack` sees a wall module with a ceiling or soffit drawn into it; such buildings get no shell for now.
  Next: plan their ground floor behind the set-back wall.
* Inherited, not new: the block planner's partition walls don't dodge the windows the way the tenement's do (D49), so
  brutalist blocks warn `plan.window_blocked` as PRL blocks always have. Worth its own decision, since it changes every
  block's interior.
* Safety net (D56): 25 of its 368 buildings changed, all of them socialist realism (14) and brutalism (11): interiors
  where there were none, and the brutalist blocks' extra doors. Accepted with this decision.

## D58 — The block's walls miss the windows (Tecton, 16 Dec 2026)
Tom: "Walls clear of windows". The tenement's planner (D49) has always moved its walls between rooms off the windows;
the block planner (D33: PRL blocks, contemporary apartments, brutalism's blocks of flats since D57) never did, and its
walls ran into windows everywhere (1,366 warnings across the safety net's PRL blocks).
* **The block reads its windows** (`SectionOpenings`, split out of the tenement's `KamSection`): each section's
  openings by wall (front, back) and storey.
* **Each wall moves off the windows of the wall it meets:** the hall's wall (front; from 1.2 m wide up to 1.3 m wider
  than planned, never so wide that the kitchen beside it goes), the bathroom's wall to the kitchen (front), the walls
  between the back rooms (back; on the same side of the hall's door as before), and the wall between two staircases'
  flats, which runs front to back, clear of both (`ClearCutBoth`).
* **A ribbon of windows** (brutalism's bands: panes with 10 cm mullions) leaves nowhere clear of glass: a wall then
  stands on the nearest mullion (`Mullion`), as an architect would put it (the check takes a wall flush with a pane's
  edge). This applies to the tenement's walls too, where no place was clear (it changed none of the set's).
* **What's left:** walls a staircase fixes (its side walls, and the band lines its depth sets, meeting the gable ends'
  windows); 2.5 m balcony doors with too little wall between them; brutalism's band panes, drawn 3.5 m wide by the
  exterior, wider than a hall can move. Across the safety net's block-planned buildings: 2,629 warnings before, 746
  after (−72%); PRL 1,366 → 284, brutalism 1,161 → 410, apartments 102 → 52. The real Warsaw slabs in the samples have
  none.
* Safety net (D56): 41 of 368 buildings changed, all block-planned (26 PRL, 10 brutalism, 5 apartments), interiors
  only (no exterior moved). Accepted with this decision.

## D59 — Ground floors behind columns (Tecton, 16 Dec 2026)
Tom: "Ground floors on columns". Socialist realism's arcades and brutalism's pilotis set the ground-floor wall 2.5 to 3
m behind the facade, with the floors above running out over the colonnade; D57 gave such buildings no interior. Now
they have one.
* **The shell knows its colonnades** (`Shell.SetBacks`): read back from the ceilings and soffits the facade drew into
  its walls (the exterior is unchanged), per wall: the span, the depth, the ceiling's height. Openings in the set-back
  wall (shop fronts, glass, the door) are kept, on that wall's line behind the facade (`OpeningsOf`), where they used
  to be dropped. Old saved shells read back with none.
* **A storey can have walls of its own** (`AuthoredStorey.Box`, in the plan's frame, inside the section's box; null
  for the rest): the ground floor behind its columns is planned and built in its own, smaller outline (its outer
  walls with their windows and doors on the set-back line, its slab and floors inside it), so nothing stands in the
  colonnade, while the floors above keep the section's box. `Check` reads rooms against their storey's walls.
* **The staircase keeps the section's front** on every storey (its flights, landing slab and half landing measured from
  there). Where the ground floor stands back on the front, its door is at the back of the colonnade, so the landing
  reaches back to it: 1.4 m behind that door at least (the flats' doors off it 1.2 m wide), a generous landing
  upstairs; the flights then shrink to the tightest that climbs, so the rooms behind keep 2.5 m. The section's main
  wall and its entrances count doors behind the columns as on the front. Too shallow behind the columns for rooms, or
  for a staircase: no interior, and it says which.
* **Reach:** the staircases' links between storeys are read at the back of the landing (inside every storey's stair
  room, the ground floor behind columns included), not just inside the front wall.
* Safety net (D56): 3 of its 368 buildings changed, the three brutalist blocks on pilotis: two gained interiors (44
  and 91 rooms), one (8 m wide, pilotis along its long side) says its ground floor behind the columns is too small.
  No socialist-realist block of the set builds an arcade; a corner block in the tests does. Accepted with this
  decision.

## D60 — Offices and public buildings: the corridor building (Tecton, 16 Dec 2026)
Tom: "Offices and civic". The Office style (D18: offices, commercial buildings of four storeys or more, towers) and
brutalism's offices and public buildings (D32: hospitals, universities, town halls, courts…; its blocks of flats are
D57's) get interiors, planned as the corridor building (archetype `office`):
* **The staircases** stand at the entrance doors, as a block's do. **The corridor** runs the section's length right
  behind them, 2 m wide; a **lobby** beside each staircase (on the side with more room) joins its landing to the
  corridor, on the ground floor the entrance hall. **Offices** take the front between the staircases and the back
  behind the corridor, 4.2 m wide or so, their walls clear of the windows (D58's way), each with its door off the
  corridor; the biggest of a storey (22 m² and up) is its **meeting room**. **Toilets**: two across the corridor from
  each staircase; in a building too shallow for rooms behind the corridor (it then runs along the back wall), one
  beside the lobby. A section with no room for offices isn't planned.
* **Furniture** (new programmes, existing pieces): an office has a desk for every 9 m² or so along its windows and a
  shelf or two; a meeting room a long table; toilets a WC or two and a basin; the corridor stays clear. Room kinds
  `office`, `meeting`, `toilet` and `corridor` join the known ones.
* **The lobby is one storey** (the Office style's exterior): its glass reached up to 5 m, which put every window of
  the floors above up to 1.4 m off the interior's storeys. Now it stops where the first floor starts. This changes
  the office-style buildings' exteriors.
* **A curtain wall is a window** to the interior (`Shell.OpeningsOf` reads role `curtain`): every storey above the
  lobby sees out through its whole wall; the furnisher treats it as glass. The plan check no longer counts walls meeting
  a curtain wall, or a ribbon of glass longer than 6 m, as running into a window: they meet it at its mullions.
* Not yet: towers deeper than a section (20 m) and buildings with no door to a street (the Office style puts its doors
  on street walls only) stay closed; schools, kindergartens and fire stations (the Civic style) are next (D61).
* Safety net (D56): 12 of its 368 buildings changed, all offices: the 9 office-style ones outside (the lobby) and in,
  the 3 brutalist offices inside only. Accepted with this decision.

## D61 — Schools, kindergartens and fire stations (Tecton, 16 Dec 2026)
Tom: "Schools and civic". The Civic style's buildings (D29) get interiors, archetype `civic`:
* **A school** is D60's corridor building with **classrooms** in place of offices: the staircase at the main door,
  the corridor behind it, classrooms either side about 7.2 m wide (two window bays), the toilets across the corridor.
  The lobby beside the staircase and the toilets beside it (in a school too shallow for rooms behind the corridor)
  end between the wide windows, where the wall is clear: the lobby 1.4 to 4.4 m wide, the toilets 2 to 3 m. A room too
  small to teach in (under 16 m²) is an office; on the ground floor the smallest is the staff room, an office too.
* **A kindergarten** likewise, with **playrooms** about 6 m wide; one under 12 m² is a store room; on the ground floor
  the smallest is the kitchen. A small building keeps its biggest room for the children whatever its size.
* **One storey**: kindergartens and village fire stations often have one, so `Shell.Of` lets a civic building of
  one storey through (a house could already, D45). There's no staircase then: an **entrance hall** stands where it
  would (the landing's depth and a metre), the plan has no stairs, and the hall is the entrance's room.
* **A fire station** is planned by its doors. The exterior's vehicle doors (role `roller`) are read as openings now
  (civic buildings only: a house's garage door isn't, yet) and drawn shut from inside; their entrance markers stay
  sealed. The **staff door** gets the staircase (the tight one; 1.3 m half width where it's tighter still; on one
  storey a hall as narrow as 1.8 m), placed so the garage's wall misses the vehicle doors and the landing stays in
  front of the door, flush with the end wall when there'd be no room beside it. Between the vehicle doors' end and
  the staircase the **garage**, the building's whole depth, a **fire engine** behind each vehicle door where it fits
  (cab to the door) and shelves of gear. Behind the staircase the toilet and the lockers, off the garage. Beyond the
  staircase the duty room, and in a long building more rooms on from it, one through another, their walls clear of
  the windows, a store room behind each when the building is deep. Upstairs over the garage the **hall** (the
  świetlica, where the village meets; a meeting room with three long tables in a row), the office and its kitchen.
* **The hose tower** (D29) stands inside the footprint, so the shell now carries what stands in it
  (`Shell.Shafts`, read from the `tower` module's walls) and the rooms are cut round it (pieces under 0.6 m dropped);
  a tower in the staircase gives the section up. A fire station with a tower has its plan checked before it's built.
* **Furniture**: a classroom has a blackboard on a side wall (one without a door, where there's a choice), the
  teacher's desk in front of it facing the class, rows of pupils' desks facing the board with an aisle down the
  middle, a bookshelf; a playroom low tables, toy shelves, a sofa and, in a big one, cots for the nap; a garage its
  engines and shelves. New pieces `blackboard` and `fire_engine`, their colours (`f_board`, `f_red`) added only to the
  interiors that use them. A meeting room over 60 m² gets two more tables in a row with the first. Room kinds
  `classroom`, `playroom` and `garage` join the known ones; classrooms have the lamperia walls, playrooms the kitchen's
  bright paint, the garage plaster over a concrete floor.
* Not yet: a fire station with 16 m or so of front (three vehicle doors and no staff door) stays shut and says so; a
  school whose main door is in an arm under 8 m wide, likewise; walls the staircase fixes still meet windows now and
  then (warnings, not errors), and the corridor's walls meet the end walls' windows.
* Found on the way, not fixed here (D62 fixed them, and found there were 18): six of the safety net's buildings outside this style (two houses, one each of
  prl_block, kamienica and brutalism on the L footprint, and a kamienica's 1.0 m doorway) have generated plans that
  `Check` rejects; the generator doesn't check its own plans, so their interiors are built all the same.
* Safety net (D56): 24 of its 368 buildings changed, all civic, all inside only (19 have interiors now, the other 5 say
  why not). Accepted with this decision.

## D62 — Plans that pass their own check (Tecton, 16 Dec 2026)
Tom: "Fix the six failing plans". D61 found generated plans that `Check` rejects; with the real Warsaw samples
counted (D61's count left them out) there were **18**, not six. The generator builds its plans without checking
them, so their interiors were built all the same, some with rooms outside the building. Now none:
* **A section ends at the outline's corner.** A section's end, where its run of samples stops short of the outline's
  own end (an L's inner corner, a step), was half a sample on: up to 0.25 m past an L's inner corner, outside. It now
  ends at the outline's corner between the last sample out and the first in.
* **The box is fitted inside the outline.** Real walls are seldom square: the box is pulled in, side by side, to where
  the walls are all along it (crossings at a dozen lines each way, twice). And a section's front and back come from the
  samples inside its ends: one end sample catching a leaning end wall cost a whole 42 m block 1.2 m of depth (a
  Warsaw PRL block planned 10.8 m deep in 12.1 m, its back balcony doors then not on its back wall at all).
* **An end that cuts through the building** (at an L's inner corner the back wall runs on) moves in up to 1.5 m to
  miss the windows of the walls it meets, where it can.
* **The wall between two staircases' flats** was placed clear of both walls' windows (D58), wherever that left the
  flats. Now a few places are tried (that one, then every 0.25 m clear of the front's windows, nearest the middle
  first), each with the two flats beside it planned, and the one whose walls meet the fewest openings is kept.
* **An L-shaped house** with a small notch (it passes "close to a rectangle") planned its rooms over the notch,
  outside. When the bounding box isn't inside, the house takes the biggest rectangle that is, on the door wall's line
  and holding the door; the notch's corner stays solid.
* **A courtyard's shallow rear house** (4.5 to 4.9 m) had a 1.2 m landing and so 1.0 m doors, under the game's 1.1 m
  (D11). Its landing is 1.3 m now; the flight still 2 m or more.
* **A new safety-net test**: every plan the corpus generates passes its own check.
* The check stops at a box outside the footprint, so the 18 had never had their windows checked: three of the real
  Warsaw blocks in `BlockWindowsTests` read 0 walls into windows only for that. They now read 22 (of 452 rooms), 20
  (143) and 8 (100), kept as limits; the 18 together 169. On the 125 buildings whose plans passed before, walls into
  windows went from 1,333 to 1,306.
* Safety net (D56): 48 of its 368 buildings changed, all inside only (L, U and stepped footprints, the real Warsaw
  blocks, courtyards; one more building has an interior, 144). Accepted with this decision.

## D63 — The same building on every PC (Tecton, 16 Dec 2026)
The first run on Tom's PC (Windows 10, Polish) failed the golden file on 17 of 368 buildings. Two causes:
* **Numbers in text followed the PC's language** (16 buildings). `$"{x:0.0}"` writes "12.8" in English and "12,8" in
  Polish, and some cultures have a minus sign of their own. The fingerprints saw it in the reasons a building has no
  interior, and some module and marker ids have numbers in them too. The generator's public entry points
  (`BuildingGenerator.Generate`, `InteriorGenerator.Generate`, `Plan` and `Check`) now work in the invariant culture and
  put the caller's back after (`InvariantText`). Tested: the forced buildings come out the same in Polish and Swedish
  as in none.
* **One mosque's exterior** (`syn:mosque_s`) differs between the cloud's Linux and this Windows. Its cause isn't proven.
  Ruled out: the precision of sine and cosine alone (correctly rounded ones give the Windows result too) and every CPU
  feature that can be switched off here. What is known: dozens of its measurements sit within a hair of half a
  millimetre, where the fingerprint's rounding tips either way.
* **The fingerprint's steps moved off the halves** (Tom's choice of three). Still a millimetre each, but their edges are
  at x.362 mm, where designed sizes (round numbers, halved) don't fall. This rewrote all 368 fingerprints and nothing
  else: every style, triangle count, room count and refusal stayed the same, and before the rewrite only the mosque
  differed here. **Still to do: run the golden test on Linux**, to see whether both machines now agree.
* Never accept the golden file to make a machine agree; find out why it doesn't first.

## D64 — Shops (Tecton, 16 Dec 2026)
Tom: shops, and "Shop style first". Free-standing shops came out in the plain style: a box with small windows and one
ordinary door. They have a style of their own now (`shop`, `Styles/Shop.cs`), and interiors.
* **Who:** OSM `retail`, `commercial`, `supermarket`, `shop`, `department_store` and `mall`, or an unnamed building with a
  shop tag, up to three storeys, 25 m² or more, no courtyard. It is asked **last, just before plain**, so it only takes
  what came out plain: tenements, offices and the rest keep theirs.
* **A store:** its front's ground floor is glass from pier to pier (role `shopfront`), a glazed door in one bay under a
  canopy, a sign band over it. Plain sides and back with small high windows, and a service door at the back. One to
  three storeys.
* **Flats over a shop** have a street door of their own, at the end of the front away from the shop's, on fronts of 8 m
  or more.
* **A supermarket** (`supermarket`, or 450 m² or more, on one storey): a 4.8 m hall, glass round the door, a deep sign, a
  portal in the sign's colour, a loading door (`loading_dock`) beside the service door, cooling units on the roof.
* **Inside**, archetype `shop` (`ShopInterior.cs`): the shop floor across the whole front; behind it a band with the
  store room (the service door opens into it), the staff toilet and, from 12 m of width, an office. Too shallow for
  that, one room. With a staircase the building is planned as a tenement is (D49), the shop two thirds deep and flats
  above; where none fits, only the ground floor has rooms.
* **Ways in at the back:** a plan's entrances had to be in its front wall. A `shop` plan may have one in its back wall, with
  the same landing, ramps and threshold outside it. `Shell.Of` lets a shop through on its shop door alone, and on one
  storey.
* **Furniture:** rows of double-sided shelving with aisles (`shop_shelf`), coolers along the back wall (`shop_cooler`),
  shelves down the sides; a counter in a small shop, checkouts inside the glass in a big one (`checkout`). Tiled floors
  and plain walls. A tenement's shops (D49) are furnished as before.
* Not yet: offices over a commercial building (it gets flats); more than one shop in a long building; what a shop sells;
  buildings more than 20 m deep with storeys above have rooms on the ground floor only; an L's other arm stays solid.
* Safety net (D56): 10 of its 368 buildings changed, all free-standing shops that were plain, outside and in; 4 new ones
  (the shop forced on four footprints, at the end of the set, so no other building's dice moved). 158 of 372 have
  interiors. Accepted with this decision.

## D65 — Factories and warehouses inside (Tecton, 16 Dec 2026)
Tom: "Start industrial halls". The industrial style's buildings (D17) get interiors, archetype `industrial`
(`HallInterior.cs`):
* **The hall** is one open room the building's whole length and depth behind the street door: a `warehouse` for OSM
  warehouse, depot, hangar and storage tank houses, a `workshop` for the rest. The loading docks' roller doors are read
  as openings now (as a fire station's are, D61) and drawn shut from inside.
* **The staff's rooms** (toilet, office, changing room, as many as fit) stand on the door's wall in the corner farther
  from the door, clear of the docks. A hall is 7 to 9 m high and they aren't: each has **a ceiling of its own at 3 m**,
  their walls stop there, and the hall carries on over them. Nothing new in the plan's format: in an `industrial` plan,
  every room but the hall and the stairs is a low one where storeys are 4 m or more. The check doesn't count the hall's
  high windows as blocked by walls that stop under them.
* **The frame:** steel beams across the hall's short way every 6.5 m or so, and columns under them where the span is over
  16 m. Furniture keeps off the columns (`KeepOut`, as for a house's stairs).
* **Two storeys or more:** a staircase at the street door and a hall on each storey, planned on the block's sections.
  Where that doesn't fit (under 8.5 m or over 20 m deep), only the ground floor has rooms.
* **Furniture:** pallet racks in rows along the hall's long way (as high as the hall allows, up to 5.6 m), 2.6 m or more
  between them, pallets between the docks; or lathes, presses and benches on a grid, with benches and shelves along
  the walls. Floor by the docks and doors stays clear. Lockers and a bench in the changing room. The hall's pieces
  are placed all together and checked once, so a 90 x 50 m shed doesn't cost a walk through it per piece. New
  colours are added only to the interiors that use them.
* **Two faults in the exterior**, found because somebody has to walk in now:
  * a metal hall's 0.8 m plinth ran across the foot of its door; it stops either side of it now;
  * where the door and the docks share a wall (no street near), a door that fell among the docks was **left out**, and
    the hall had none. It moves to the nearer end of the docks; one that fits between two docks stays where it was.
* Not yet: docks that open; an L's other arm (solid, as in other styles); a gallery or crane; offices on upper storeys of
  their own; machines for a particular trade.
* Safety net (D56): 24 of its 372 buildings changed, all industrial, all with interiors now (182 of 372 have them). Three
  of them, metal halls, changed outside too: the plinth at the door. No building in the set had lost its door to the
  docks, so that fix shows only in its own test. Accepted with this decision.

## D66 — Churches, Orthodox churches and mosques inside (Tecton, 16 Dec 2026)
The roadmap's "churches", and with them the two styles built on the same bones (D41 to D43): one storey, a door on the
building's axis, one tall room. Archetype `worship` (`WorshipInterior.cs`); each is furnished as it is used:
* **A church** (D43): a **porch** behind the door with the organ in the loft on top of it, the **nave** with two blocks of pews
  facing the altar and an aisle between, a pulpit, a font, confessionals by the side walls. In a wide, long one the far
  corners are the **sacristy** and a store room, which leaves a chancel between them, and from 13 m of width two rows of
  pillars. A **chapel** is the nave alone.
* **An Orthodox church** (D41): the porch, the nave, and the **sanctuary** behind a wall of its own that carries the
  iconostasis, its doors open onto the holy table. Stands for icons and candles; benches only along the walls, since
  people stand. One too small for a sanctuary has its icons on the end wall.
* **A mosque** (D42): an entrance with racks for shoes, and the **prayer hall**, carpeted and clear. The mihrab is on
  whichever wall (but the door's) faces nearest to Mecca, about 150° from north in Poland, and the minbar to its right.
* **Low rooms in a tall one** as in D65 (porch, sacristy, store): their ceiling is at 3.8 m in a church, over its portal,
  and 3 m elsewhere.
* A church is one room however many storeys the map counts in it, so its shell has one storey of the whole height.
* An altar, an iconostasis, a mihrab and a minbar stay in an abandoned building; the rest may be carried off (D46).
* **A tall room's broken windows are windows** for the furnisher. Any broken pane counted as a doorway to keep clear, so an
  abandoned church could lose its altar, and an abandoned hall its benches. (Other rooms are as they were.)
* The shop, the hall and these share one way of finding their box behind the door (`FrameBehind`); shops and halls came
  out the same.
* Not yet: apses (the space outside the rectangle stays solid), vaults (ceilings are flat at the eaves), stairs up the
  tower or to the loft, a women's gallery, Lutheran churches without confessionals.
* Safety net (D56): 60 of its 372 buildings changed, inside only: all 57 places of worship, which have interiors now, and
  the 3 abandoned halls, for their broken windows. 239 of 372 have interiors. Accepted with this decision.

## D67 — Farm buildings, garages and the plain style inside: every style has interiors (Tecton, 16 Dec 2026)
Tom: "Continue with farm buildings, garages and the plain style". `OutbuildingInterior.cs`:
* **Farm buildings (D27) and garages (D28)**, archetype `outbuilding`: one room behind the doors, kept for what the
  building is (`Shell.Use`, the first word of its palette): a `barn` with hay, bales and a tractor, clear right through
  from its big doors; a `stable` with stalls along the long walls; a `greenhouse` with beds of plants; an allotment
  `hut`; a store room in an outbuilding or a shack. **A row of garages** has a room behind each door, some with a small car.
* **Big doors are read as doors.** A garage row's doors each have a material of their own (`door0` to `door7`), a barn's
  are `boards`, as its walls may be, told apart by standing back in their reveal, and a farm hall's are rollers, which
  open here (a fire station's and a factory's stay shut). The landing outside a door is as wide as the door in this archetype.
  A barn may have a way in through its back wall, as a shop may (D64).
* **An outbuilding may be 2.5 m deep inside its walls' lines** where other plans need 3 m: many garages are.
* **The plain style** stands for whatever no other style does, so it has no plan of its own. Each building tries the plans
  its use calls for, in order, and takes the first that fits and passes the check: hospitals, town halls, offices and the
  like the corridor building (D60), a hospital with `ward`s of beds in place of offices; flats and unnamed buildings the
  block (D33), then the house (D45); small houses the house first; tiny shops one room. A store room is the last resort
  only up to 120 m² and two storeys: a hospital whose shape fits no plan says so instead.
* **A greenhouse has a door.** It had a marker for one and an unbroken glass wall.
* Not yet: U-shaped hospitals with the door in the recess and arms too narrow for a corridor; loading a barn's loft;
  animals.
* Safety net (D56): 95 of its 372 buildings changed, inside only (44 plain, 26 garages, 25 farm). 326 of 372 have interiors
  now. The greenhouse's door changes greenhouses outside, but the set has none: that is covered by its own test.
  Accepted with this decision.

## D68 — The second try: awkward shapes (Tecton, 17 Dec 2026)
Tom: "Continue with the 46 stubborn buildings". 46 of the safety net's 372 had no interior, mostly for their shape. A
building whose own plan doesn't fit is now planned a second time with the rules bent (`SecondTry.cs`). **Only then**, so
every interior there was stays as it was:
* **With less room:** ranges from 6.5 m deep instead of 8.5 (the tight staircase with rooms beside it and none behind),
  sections from 6.9 m wide instead of 8, doors in walls from 3.5 m long instead of 6. That opens U-shaped hospitals,
  schools and blocks, whose ranges are 7 to 8 m deep. Blocks of flats take the tenement's plan here (D49): it knows
  shallow fronts, courtyards and the passages into them.
* **Round a courtyard:** every block style now, not only tenements and socialist realism (D52, D57), with its wings (D53)
  where they have doors to the yard. Offices and schools only where no passage runs through their ground floor.
* **Over 20 m deep:** planned 13 m in (16 for an office or a school), the rest left solid.
* **As a house**, when that fails too and it is small (350 m², eight storeys): the biggest rectangle behind the door, if
  it is 40 % of the footprint at least. The rooms are named for what the building is: a small school's are classrooms, an
  office's offices. Not on columns, round a yard, or a fire station.
* A second try must pass the plan's check and have two storeys where the building has.
* **An office with no street near has a door.** The lobby was drawn on street sides only, so its door was left out, as a
  factory's was among its docks (D65).
* Still without (11): five too small to enter (a kiosk, a 1.5 m strip, scraps of outline under 1 m²), one 3 x 5 m tower of
  four storeys, two small Ls, a block on columns 8 m wide, the Warsaw school round a courtyard with a passage, and a
  3,300 m² university block with its door where no staircase fits.
* Known: a U with a street in front has its door in an arm's end, and only that arm gets rooms.
* Safety net (D56): 36 of its 372 buildings changed. None of them had an interior before; three, the offices, changed
  outside too. 361 have interiors now. Accepted with this decision.

## D69 — Closed wings opened, churches vaulted, and Linux agrees (Tecton, 17 Dec 2026)
Tom: "Finish the interiors".
* **The same on Linux.** The golden file passes on GitHub's Ubuntu and Windows machines (`.github/workflows/tests.yml`, both
  suites on every push), `syn:mosque_s` too: moving the fingerprint's rounding off the halves (D63) was enough.
* **Closed wings** (`Wings.cs`). A plan fills the rectangle behind the doors; the arms of an L or a U beside it stayed solid.
  Once a building has its plan, each leftover rectangle that touches it (16 m², 4 m across, or more) becomes a section with no
  way in of its own, joined by a doorway on every storey (D54's kind):
  * an office's, a school's or a hospital's corridor goes on into it with rooms along it;
  * a flat or a house grows into it, 13 m along and 120 m² a flat at most; off a block's store rooms it is a flat of its own;
  * off a hall, a shop or a barn it is one more room.
  * Several layouts are drawn for each storey and the one whose rooms are nearest a sensible size and shape is kept. A wing
    that can't be joined on every storey, fails the plan's check or cuts through a balcony door is left closed. One that
    cuts a plain window is kept: a fair price for a wing.
* **Church vaults** (`Vault.cs`): pointed in a gothic church, a barrel in a baroque one or a chapel, sloping boards in a wooden
  one, with ribs over the pillars, springing a metre under the eaves and as high as clears the roof's slopes. The slab that
  closed the roof off at the eaves has an opening over the nave. Modern churches, low roofs, roofs with holes and the part
  under the tower keep the flat ceiling.
* **A fault of D68's, fixed:** a house planned in a U-shaped hospital had taken the box across its mouth, rooms standing in the
  open yard: the planner and the check looked at a box's sides and corners only. Both look all through it now.
* Not yet: apses; Orthodox domes open from inside; wings beyond what a flat may take (no staircase reaches them); Ls whose
  only joining wall has a bathroom or a staircase behind it.
* Safety net (D56): 66 of its 372 buildings changed: 56 gained wings, 10 churches their vaults (their outsides only by the
  opening in the slab). None lost a room; 13,892 rooms became 14,903. Over nine tenths of the ground of the buildings with
  interiors is rooms. Accepted with this decision.

## D70 — Fences and walls (Tecton, 17 Dec 2026)
Tom chose fences and gates as the studio's first feature (Tecton's concept §6). They are generated here, not in Tecton,
so a game gets the same fences from the library as it gets buildings (`Boundaries/BoundaryGenerator.cs`).
* **The request** is a line (plan points, open or `Closed` round), a style, a height or the style's own, the ground under
  each point, gates and decay. The result is a `Building` with no plan, so the exporter, the GLB writer and the Noor
  manifest take it unchanged (type `fence`, tag `osm.fence`).
* **Seven styles**, each built the way it is put up here:
  * `wooden_picket`: pointed pickets with gaps;
  * `wooden_boards`: a close board screen;
  * `chain_link`: a diamond lattice of wires close up, a see-through sheet (role `mesh`, alpha 0.45) as the middle detail;
  * `metal_railing`: bars on a low concrete base;
  * `concrete_panel`: the PRL fence of stacked panels between grooved posts;
  * `brick_wall` and `plaster_wall`: on a footing, with piers every 4 m and a coping.
* **On a slope** the light fences follow the ground: posts plumb, rails and mesh parallel to it. Panels and walls can't
  slope, so each stretch is level and steps up from the next, reaching down into the ground at its low end.
* **Posts** go at every corner and at both sides of every gate, then evenly between, no further apart than the style's
  spacing. A post beside a gate is stronger.
* **Gates** (`gate`: one leaf, or two over 2.4 m; `wicket`; `opening`: nothing in it) are parts of their own, type `gate`,
  with what a game needs to swing them in their extras:
  * the hinge (from the export's origin) and the axis;
  * the direction each leaf shuts in, and its size.
  Each has a `gate` or `wicket` marker. A gate off the line, too near an end or over another is left out.
* **Decay** takes parts away: sections, pickets, bars and a PRL fence's top panels. It also leans posts, sags the mesh
  and rusts the metal.
* **Levels of detail:** LOD0 has everything; LOD1 swaps pickets, bars and wire for one thin board each; a box per post and
  per stretch is the collision shape.
* Not yet: curves (a line of points only), thickness and spacing as settings, elevations set by hand, repairs, and presets
  or style libraries of the studio's own. Gates and wickets don't open when walking in Tecton.
* No building changes: the safety net (D56) is untouched.

## D71 — Openings keep their width on turned walls (Tecton, 19 Dec 2026)
Found, explained and first fixed by the MGŁA session, which walks into these interiors in real Warsaw: churches and garages
with doorways 24 to 30 cm wide, warehouses with a street door and solid wall behind it.
* **The cause:** `Shell.OpeningsOf` took a window's or a door's ends from the lowest and the highest corner of its bounding
  box. On a wall where z falls as x grows (two of the four walls of any turned rectangle) those aren't its ends: at 30° it
  came out half as wide, at 45° it vanished. The other two corners are used there now.
* **The test** (`TurnedShellTests`): a warehouse, a church, a block and a garage row, turned all the way round in steps of 15°,
  have the same openings at every step.
* **Safety net (D56):** 24 of its 372 buildings changed, all of them only inside. Doorways under 75 cm went from 11 to none
  and 5 lost doors came back. One building has a room fewer (osm:r71497, 111 to 110): its shop doors are seen now, so its
  ground floor has three shops with back rooms where a flat was. Accepted with this decision.
