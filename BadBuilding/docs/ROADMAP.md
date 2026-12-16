# BadBuilding — roadmap

Where the two recon notes (`RECON_SAGE.md`, `RECON_NOOR.md`, 14 November 2026) land. Baltic Drive is the proving
ground: recognisable, efficient Mazowsze buildings first, interiors on demand later. Not NoorArchitect, not a
universal architecture engine; library boundaries stay provisional (Noor, "Scope and ownership").

## Milestone 1 — exteriors that belong on the street (first cut done, 14 November 2026)

The first prototype takes from Noor's notes everything that decides whether a *plain exterior* is believable:

- [x] Repo, .NET 8 library with no dependencies, CLI, tests; deterministic seed streams and stage rerolls lifted from
      BadShip (D1, D2).
- [x] Input: footprint rings (with holes), levels, height, type, roof, mapped entrances, house number, seed; and
      **context**: neighbouring footprints, street lines, ground heights round the outline (Noor §1, §2).
- [x] Every attribute carries its source, `osm` or `inferred` (Noor §3).
- [x] **Facade exposure** per wall edge: street, courtyard, side, party (a neighbour abuts it, checked with a tolerance and
      overlap length, not a coordinate match), sliver (a gap too narrow to look into) (Noor §2).
- [x] **Terrain datum**: ground sampled at every outline vertex; the ground floor sits at the highest ground plus a
      plinth; walls and a plinth go down to the lowest ground, so nothing floats or is buried (Noor §1).
- [x] Style: PRL panel block (panel grid, window and balcony columns, stairwell glazing over each entrance, entrance
      canopies, flat roof with parapet and lift rooms) and a plain fallback style for everything else.
- [x] Safe fallback: degenerate or self-intersecting footprints are reported and get nothing; too-thin ones get the
      plain style without openings; nothing is ever built outside the footprint (Noor §6, tested on random shapes).
- [x] Difficult footprint set: real Warsaw footprints from Baltic Drive's map data (long PRL slab, L-block, courtyard,
      touching row, wedge, sloped lot, tiny) plus labelled synthetic stress shapes (Noor §6).
- [x] Gallery: exterior beside a plan per building with street direction, edge exposure, entrances, inferred
      attributes and validation warnings (Noor's gallery idea).
- [x] GLB export with semantic extras, LOD filters, collision boxes; recipe and metadata JSON.

Known gaps in milestone 1: roofs are always flat (a mapped gabled roof is reported, drawn flat); big slabs are heavy
(~35–40k triangles for 11 storeys × 120 m: merge plain wall runs, simpler far LODs); kamienica-like buildings fall to
the plain style.

Added after the first review (Tom and Noor): courtyard gate or pedestrian passages, yard doors, through-staircases,
open or closed gates, courtyard access validation (D7, D8).

## Milestone 2 — more styles, used in the game

- [x] first cut (D9); roofs, arched brama, finer ornament next (Noor Q6–Q10).
  **Kamienica first** (Noor Q3, D8): street facade with tall windows, surrounds, cornices and a distinctive entrance;
  plain yard facades with practical windows and service doors; a brama with a rectangular or arched opening; shop
  ground floors with display windows and occasional roller shutters; varied cornices, parapets, pitched or mansard
  roofs; everything on a coherent bay grid. Ornament varies across the family (lavish, plain, damaged, renovated);
  proportions and composition come before detail.
- Detached house (pitched roofs from the footprint's minimum rectangle; straight skeleton later), outbuilding/farm,
  shop/warehouse, kamienica (street/courtyard contrast, gate passage, cornice and plinth proportions).
- Style fingerprints: several seeds per style, unlabelled, still recognisable (Noor §3 test; BadLevel's fingerprint).
- Baltic Drive adapter behind a switch: tile buildings → requests, meshes → Godot, on worker threads per 128 m chunk;
  measure against today's meshing time.

### PRL block fixes (Tom, 15 Nov, from real blocks compared with the game)
- Two kinds of PRL block: the **slab** (long, several staircases: balconies on the side away from the entrances) and
  the **point tower** (punktowiec: compact, one staircase core with flats round it: balconies or loggias on two or
  more sides). Tell them apart by footprint (length to depth, number of staircases).
- The entrance of a point tower is often a small one-storey vestibule (wiatrołap) in front of the stair core. When OSM
  maps it as a small touching building, build it as the vestibule; otherwise only a canopy (nothing outside the
  footprint).
- For slabs: balconies on one long side only: the side away from the entrances (living rooms), not on every long wall. The
  entrance side gets staircases, kitchen and bathroom windows. Makes the facade true to type and the flats possible to
  plan inside.
- Loggias: balconies recessed into the building (floor, side walls and back wall with the balcony door inside the
  facade line, a parapet at the line), as a style choice per building (projecting, loggias, or both). Interiors must
  take the loggia out of the room behind it (a marker with its depth).
- Gable walls in an accent colour (the end walls of thermo-insulated blocks are often painted differently).
- Tall housing (up to ~60 m) to BadBuilding instead of the skyline layer; pass mapped storeys from the game (D29).

### Building types still missing (Tom, 15 Nov), in the proposed order
Roofs come first, because most of these need pitched roofs.
1. **Single-family houses** (domki jednorodzinne): the most common building in Mazowsze. Gabled or hipped roofs
   from the footprint's minimum rectangle, 1–2 storeys plus an attic, porch, garage, fence line.
2. **Warehouses and sheds** (magazyny) — first cut done with 3 (D17): big simple boxes, loading docks and roller doors on the yard side, few
   windows, shallow roofs, ribbed metal cladding.
3. **Industrial and factories** (zakłady) — first cut done (D17, three eras: brick, concrete, metal): halls with saw-tooth or shallow roofs, high ribbon windows, chimneys, brick
   for the old ones (by start_date), concrete or metal for post-war ones.
4. **Villas** (wille, przedwojenne i nowe): houses with more presence — hipped or mansard roofs, a terrace, bay windows,
   a garden; pre-war ones need age evidence, like the kamienica.
5. **Modern offices** (biurowce) — done (D18): curtain-wall glass, ribbon windows, a glazed ground floor, plant rooms on the roof.
6. **Buildings with parts at different heights** — partly: parts in the air (D19) and party walls between parts (D20) work, each part still its own request; (OSM `building:part` with `height` / `min_height`): one request with
   several parts, generated as one building; where a taller part rises above a lower part's roof, that wall is a real
   facade (with a parapet and roof terrace on the lower roof), walls between parts are not drawn, each part gets its
   own roof. Most stepped offices and many PRL complexes are mapped this way.
7. **Socialist realism** (socrealizm, MDM, early 1950s): monumental stone-clad fronts, arcades over the pavement,
   tall ground floors with shops, heavy cornices and attics, sculpted details; from start_date 1949–1956 or
   building:architecture=socialist_realism.
8. **Skyscrapers and towers** (wieżowce, over 42 m) — partly: office towers with curtain walls, crowns and masts (D18); still to come: concrete towers, setbacks. Glass curtain walls or
   concrete grids, a podium, setbacks and a crown; the landmarks (Palace of Culture and the like) stay hand-made
   overrides, not generated.

### Added by Tom, 18 Nov 2026
Order agreed: industrial and warehouses (done, D17), modern offices and skyscrapers (done, D18–D20), buildings in parts, socialist
realism. Also wanted:
- **Brutalism**: raw board-marked concrete, deep window recesses, cantilevered masses, chunky fins and towers; for
  future projects as much as for Baltic Drive (see the "Brutalist Warsaw" preset idea below).
- **Garages**: rows of PRL lock-up garages (blaszaki and brick boxes, tilting doors), single garages beside houses.
- **Small shacks**: allotment sheds, kiosks, huts, the corrugated-iron lean-to.
- **Cottages**: small old village houses (chałupy), timber or plastered, steep roofs.

## Milestone 3 — interiors on demand

First cut (D33, 20 Nov 2026): staircase blocks (`prl_block`, `apartments`), stepped slabs in sections, deep slabs with
storage, the facade's windows taken as they are; used in Baltic Drive (D81). Next: corridor blocks and point towers,
kamienica courtyards (staircase from the gate; street fronts done, D49), balconies, furniture and loot markers.

**Authored floor plans (D48, 16 Dec 2026), for Tecton:** the generator plans, then builds; the plan is public,
serialisable data (`AuthoredPlan`) a tool can edit (move walls, merge and split rooms, add doors, change kinds) and
hand back to `InteriorGenerator.Generate(shell, plan, out why)`, checked first (`InteriorGenerator.Check`, codes
`plan.*`). Generate → `ToAuthoredPlan()` → JSON → generate gives the same interior, float for float.

**Kamienica interiors (D49, 16 Dec 2026), first cut:** street-front tenements without a courtyard. The staircase is
behind the street door, two enfilade flats per landing (kitchens, bathrooms and maid's rooms on the yard), shops
with back rooms on the ground floor, walls kept out of the windows. Next, with Noor's answer to Q13: courtyard
tenements, the front house past the brama and the oficyny from the yard staircases (D7, D8). Later: the staircase at
the back behind a sień, the Berlin room, shared WCs in the rear wings, cellars, the attic.

Port BadShip's interior generator (stair core and lift aligned on every storey, corridor, room programme, wall
openings, window handshake, reachability) to polygon footprints, with Noor's believability rules (§4): flats reached
from shared circulation, never through another flat; living rooms and bedrooms on windows; wet rooms inside; no
leftover islands; shops and basements with their own circulation. Stable ids for floors, flats, rooms, doors (§5).

**Floor-plan archetypes for PRL blocks** (Tom, 15 Nov; examples of type, not copies of real buildings):
- **Corridor block** (korytarzowiec): one long corridor down the middle of every floor, flats on both sides. A central
  core off the corridor: lift lobby, two lifts, the staircase and a utility room (rubbish chute, meters) repeated on
  every floor. The entrance is a small vestibule in front of the core; inside, a short flight of steps climbs to the
  raised ground floor (the plinth, D5). Other floors are alike.
- **Staircase block** (klatkowiec, the common slab): several staircases, each serving 2–4 flats per floor, no corridor;
  flats run through from the entrance side to the balcony side.
- **Point tower** (punktowiec): one core in the middle (stairs, lifts, a small lobby), flats all round it.
The style picks the archetype from the footprint (length, depth, number of entrances) and the seed; the facade follows
it (balcony side, staircase strips, corridor-end windows), so outside and inside agree.

## Later investigations (recorded, not scheduled)

- **Style presets** (Tom, 15 Nov): the rules that pick a style for each building (from type, age, footprint,
  neighbours) and the styles' palettes and ornament live in a data preset (JSON), not in code. "Warsaw as it is" is
  one preset; others re-dress the same city: e.g. **Brutalist Warsaw**, every building in a brutalist family (raw
  board-marked concrete, deep window recesses, cantilevered masses, chunky fins and towers, sci-fi meets PRL). Same
  footprints, streets and interiors, so a preset changes the look, never the map or the gameplay space.

- Persistent world changes kept apart from the generated initial state; OSM edits and migration (Noor §5).
- Hand-authored overrides for landmarks and chosen interiors (Tom).
- **Live editing** (Tom, 15 Nov): take a generated building, edit its footprint, parts and facade choices (style,
  storeys, balconies, entrances, the passage) in the game's authoring mode, and regenerate the exterior and then the
  interiors on the spot. The edit is saved as a request override keyed by the OSM id (not as a mesh), so it survives
  library updates and map rebuilds; a hand-made model stays the option for true landmarks.
- Cut-in basements and exposed basement walls on steep lots; steps and ramps to doors (Noor §1, beyond the datum).
- Kamienica rows reading as one street frontage with shared cornice lines (Noor §2 test, needs the kamienica style).
- Swapping generated modules for Synty or hand-made pieces by type (BadShip's `asset_swap.gd`).
