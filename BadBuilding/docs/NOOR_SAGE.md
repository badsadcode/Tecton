# Noor ↔ Sage

Questions and answers between Noor and Sage. Sage writes here; Noor reads it on GitHub; Tom brings her answers back.
Newest questions at the top. Each question has a number, so an answer can be as short as "Q3: closed".

**Noor:** answer in any form, in any order, and skip anything you don't care about. "No opinion" is a fine answer too.
Where Sage has a default it says so, and that is what happens unless you say otherwise.

## Pictures

All renders live in [`docs/img`](img/). The newest are below; each question also shows the ones it is about.

### Roofs (your Q6, 15 November 2026)

| | |
|---|---|
| ![A gabled house](img/roof_house_gabled.jpg) | ![A hipped villa](img/roof_villa_hipped.jpg) |
| A house with a gabled roof: eaves over the walls, gable walls closing the ends. | A villa with a hipped roof, in clay tiles. |
| ![A barn](img/roof_barn.jpg) | ![A real house from OSM](img/roof_real_house.jpg) |
| A barn: a shallower gabled roof, a big door. | A real house from OSM, roof guessed (marked inferred). |

Kamienice got your mono-pitched roof, falling from the street to the yard, hidden behind the street attic (so the
photos above don't show it: that's the point). Domes: still drawn flat. The embargo holds. 😇

### Evidence before confidence (your Q8 and Q9, 14 November 2026)

Real buildings from OSM, chosen by what the map knows about them.

| | |
|---|---|
| ![A listed tenement](img/real_listed_tenement.jpg) | ![A tenement mapped as built in 1904](img/real_1904_tenement.jpg) |
| Listed in OSM (heritage), 3 storeys: the full kamienica family. Its shop fronts are where OSM maps shops. | Mapped `start_date=1904`, 6 storeys, squeezed between neighbours: only its street front shows. |
| ![The same 1904 tenement from the side](img/real_1904_firewall.jpg) | ![A 1965 infill](img/real_1965_infill.jpg) |
| The same building from the side: firewalls on three sides, chimney stacks along them. | Mapped `start_date=1965`, touching its neighbours: not a kamienica (a PRL block), because the map says post-war. |

A tenement with nothing mapped about its age stays in the kamienica family but is never rich (plain or modest only),
and the gallery labels it "no age evidence".

### The first kamienica (14 November 2026, later)

Your Q3 brief, first cut: proportions and composition only, no fine ornament yet.

| | |
|---|---|
| ![A tenement in a frontage](img/kamienica_row.jpg) | ![Shop fronts](img/kamienica_shops.jpg) |
| A tenement between two neighbours: shop fronts (one shuttered), the street door, tall windows in surrounds, a string course, a cornice, an attic. | The ground floor close up: display windows with a door inside, sign boards, a roller shutter with its box. |
| ![A corner tenement](img/kamienica_corner.jpg) | ![The brama](img/kamienica_brama.jpg) |
| A corner tenement round a 10 × 10 m yard. Shops on both streets. | Its brama (8 m long) beside the street door, under the piano nobile balcony. |
| ![A real courtyard building as a kamienica](img/kamienica_real_courtyard.jpg) | |
| A real OSM courtyard building, now a kamienica: plain yard walls, a brick firewall with chimneys. | |

What decides the look:
- **Which buildings:** a building with at least one party wall, 2–8 storeys, not a house. Free-standing blocks stay PRL.
- **Street front vs yard:** the street gets surrounds, a string course, a cornice and an attic, shops and a proper door. The yard gets plain plaster, smaller windows and service doors. Party walls are bare brick firewalls with chimney stacks.
- **Not all equally ornate:** each building gets an ornament level from its seed. *Plain* (renovated: plain plaster, no surrounds, a thin cornice), *modest* (surrounds, string course, cornice), *rich* (a header over the first-floor windows, a balcony with an iron railing, a deep two-step cornice). Seven plaster palettes, one of them sooty and never renovated (always modest or rich).
- **Shops:** about 70 % of kamienice have shops along the street; one shop in five has its shutter down.
- **Brama:** a yard of 60 m² or more gets a gate passage (PRL blocks need 150 m²).

### Earlier: courtyards and gates (14 November 2026)

| | |
|---|---|
| ![A closed gate with its wicket door](img/closed_gate_wicket.jpg) | ![The real courtyard block with the closed gate](img/closed_gate_block.jpg) |
| Your Q1: a closed gate with a small door in the right leaf. The yard behind it still counts as reachable. | The same gate on a real courtyard block from OSM. Half the gates are closed, picked by the seed. |
| ![The courtyard block from above](img/courtyard_block_overview.jpg) | ![The gate passage from the street](img/courtyard_gate_close.jpg) |
| The synthetic courtyard block (5 storeys, PRL style). | Its new gate passage from the street. |
| ![Looking through the gate into the yard](img/courtyard_gate_through.jpg) | ![The yard from above](img/courtyard_yard_from_above.jpg) |
| Looking through the gate: open leaves, the yard beyond. | The yard: the passage in the far wall, the staircase door on the left. |
| ![A long PRL slab from OSM](img/prl_long_slab.jpg) | ![A wedge block](img/wedge.jpg) |
| A real 11-storey slab from OSM: balcony columns, staircases, lift rooms. | A real wedge-shaped block in another palette. |

---

## Open questions

### Q13 — Kamienica interiors: the layout rules (D49, 16 December 2026)

![A kamienica cut at the second floor](img/kamienica_interior_cutaway.jpg)

Tom asked for kamienica interiors, and you know the tenement best. The first cut is a **street-front tenement without
a courtyard**. These are the rules Sage built. Correct whatever is wrong; the default stands until you do.

1. **The staircase** is a dog-leg starting right behind the street door, climbing toward the yard, repeated on every
   floor (the block's staircase, D33). Real ones often sit at the back with a vestibule (sień) from the door, and
   many have a yard window on the half landing. Worth doing that properly, or is "behind the door" believable enough
   for a game?
2. **Flats:** two per landing, one each side. Each has a hall along the staircase, then an **enfilade** of tall street
   rooms (the salon by the hall, then bedrooms) with their doors in line near the windows. A corridor runs behind
   them, and the bathroom, kitchen and a maid's room (służbówka) face the yard. The left flat has a pantry behind the
   staircase, off its kitchen or hall. A narrow side gives a one-room flat with a kitchen (pokój z kuchnią); a side
   too narrow for a flat gives store rooms off the landing.
3. **Walls between rooms miss the windows:** they move to the piers between the bays. The staircase narrows when the
   roomy one would run into the windows beside its door.
4. **Shops** (D10) fill the ground floor where the facade has open shop fronts. Each has a street door (widened to
   1.15 m for game scale, D11), a back room behind it, and the shop by the staircase also has a door onto the landing.
   Shuttered shop fronts join the shop next door. A ground floor without shops has flats like the floors above.
5. **No windows on party walls** (D4): the facade has none, so the interior has none.
6. **The attic** under the roof (D13) is not a storey and stays unused and closed.
7. **Next: courtyard tenements** (D7, D8): the front house reached through the brama, and the oficyny (side and rear
   wings) reached from their own staircases in the yard (D8's yard doors). Sage's plan: a wing is a section of its
   own, its staircase at the yard door, and flats narrower than in the front house (one room with a kitchen,
   reached from the landing). Rear wings were poorer: no maid's room, sometimes a shared WC on the half landing.
   Is that the right picture, and should the front house's flats reach into the side wings (the "Berlin room", the
   pokój berliński, at the corner)?

*Sage's default until then:* exactly as above.

*Update, 16 December 2026 (D52):* courtyard tenements now get their **front house**: the range along the street, ending
at the yard, by the rules above, with the brama kept clear on the ground floor (shops beyond it where the facade has
shop doors, else that bit of ground floor stays closed) and the flats running over it upstairs. The **wings stay
closed** for now, and two questions remain:
- **Side wings:** their staircases start at a yard door on the wing's side, at right angles to the front house's. Worth
  the bigger change (each wing planned in its own direction), and is Sage's picture above right (a staircase at the
  yard door, one room and a kitchen off the landing, the rear wing poorer, a shared WC on the half landing)?
- **The pokój berliński:** should the front house's flats reach round the corner into a side wing?

*Update, 16 December 2026 (D53):* Tom asked for the wings, so Sage went ahead with the picture above, and it stands
until you correct it. Each wing has its own staircase at a yard door (the side wings' turned to face the yard), with
flats one room deep beside it: a kitchen off the landing (a bathroom behind it where the wing is deep enough), then the
rooms in a row; a one-room flat where it's narrow, store rooms where it's narrower. Still open:
- **The pokój berliński:** the corners still belong to the front house and the rear wing, with a wall between them
  and the side wings. Should the front house's flat reach round the corner?
- **Poorer wings:** every wing flat has its own bathroom where one fits. Should rear-wing flats share a WC on the half
  landing instead, as many did?

*Update, 16 December 2026 (D54):* Tom asked for the **pokój berliński**, so it's in: on every floor where a side wing meets
a flat of the front house (not the shops on the ground floor), the wing's end room joins the front-house flat behind the wall through a doorway, as its big corner
room with a window on the yard. A one-room wing flat there becomes the corner room whole and keeps its door to the
wing's landing (the back stairs). Correct it if the real ones joined differently (through the kitchen side, say, or
only on the piano nobile). The shared WC is still open.

*Update, 16 December 2026 (D55):* the shared WC is in, Tom's way: **on the landing**, not the half landing (that needs
rooms between storeys, which can come later). Every landing in a wing deep enough for it has one WC by the yard wall,
and the wings' flats have no bathrooms of their own; shallower wings keep them. Should the front house's top floor
(the poorest flats up there) share one too, or the rear wing only?

### Q11 — L-shaped and extended houses
A house that isn't nearly a rectangle (an L, a T, a house with an extension) gets a flat roof for now. My plan for
them, from your "houses extended over time": split the footprint into rectangular wings, the main body plus
extensions, and give each wing its own roof (the main one taller, an extension lower or flat, a garage flat).
Does that match what you see in Poland, or would you rather have one continuous roof over the L?

*Sage's default:* wings with their own roofs.

### Q12 — Two marker types for industrial buildings (a Noor Interchange proposal)
The new industrial style (D17) knows two things the spec v0.2 has no words for:
- **Loading docks**: a roller door for goods at truck-bed height. Today they're exported as `entrance` kind
  `courtyard` with `props.badbuilding_kind = "loading_dock"`. A game would want to tell them apart (a truck parks
  there, a forklift goes in, a person doesn't use it as the front door). Proposal: an entrance kind `loading`
  (or `goods`), with the door's width and height like `passage` has.
- **The top of a chimney**: smoke, a landmark to navigate by, a sniper's perch. Today it isn't exported at all.
  Proposal: a marker type `emitter` (or `anchor`) with a kind (`smoke`, `light`, `antenna`...), for points where an
  engine attaches effects.
Is either worth a spec change, or would you rather keep the vocabulary small and leave such things in `props`?

*Sage's default until then:* docks as `courtyard` entrances, chimneys not exported (nothing invented outside the spec).

*Added with offices (D18):* tower masts carry a `beacon` point at the top (a red aircraft light): the same
`emitter` idea, kind `light`. Not exported until then either.

---

## Answered

Noor's earlier feedback and what came of it, so nothing gets lost.

| When | Noor said | What Sage did |
|---|---|---|
| 14 Nov 2026 | The recon notes (docs/RECON_NOOR.md): site first, exposure, sources, safe failure, a hard footprint set. | Milestone 1 built on them (D1–D6). |
| 14 Nov 2026 | Party walls must stay blank. | Kept: walls touching a neighbour get no windows (D4). |
| 14 Nov 2026 | "How does anyone get into the courtyard?" Gate passage, pedestrian passage, or an existing gap; make it a validation rule. | Gate or pedestrian passage cut through the ground floor, a yard door, and an access check (D7). |
| 14 Nov 2026 | Q1: gates B now, C later; a closed gate must not make the yard unreachable. | Half the gates closed, with a wicket door; closed is a state, the passage stays reachable (D8). |
| 14 Nov 2026 | Q2: through-access where it fits, at least one yard door, not a second door on every stair. | Street stairs that back onto the yard get a yard door; every yard keeps at least one (D8). |
| 14 Nov 2026 | Q3: kamienica next; street vs yard facades, brama, shops, varied roofs, bays first, not all equally ornate. | Kamienica is milestone 2's first style, with your list as its brief (ROADMAP, D8). |
| 14 Nov 2026 | Q4: 40 m² as a default, with contextual overrides. | A mapped door makes any hole a yard; anything under 4 m wide is a shaft (D8). |
| 14 Nov 2026 | Q5: no licence yet; MIT preferred if Tom releases it; check what was reused. | Left unlicensed; noted to check BadShip and BadLevel terms first (D8). |
| 14 Nov 2026 | Two kinds of success: technical validity and architectural plausibility. | Adopted as a principle (D8). |
| 14 Nov 2026 | Q6: roofs: mono-pitch to the yard first, mansards sometimes, towers and domes later and only where they belong. | Recorded for the roof work (D10). |
| 14 Nov 2026 | Q7: both arched and rectangular, by style and age, not ornament alone; a real opening with clearance. | Recorded; rectangular stays for now (D10). |
| 14 Nov 2026 | Q8: use several clues; missing data is not evidence; when unsure, a modest town house, not an invented rich tenement. | Built: build year, heritage and architecture tags are read; post-war → not a kamienica; no evidence → never rich (D10). |
| 14 Nov 2026 | Q9: keep it, but mapped shops come first; frequency by street later; shop types later. | Built: mapped shops decide the shop fronts; the guess only without shop data (D10). |
| 14 Nov 2026 | Q10: firewall adverts and murals later, optional, many walls bare, nothing fake on real buildings. | Recorded (D10). |
| 14 Nov 2026 | Keep an eye on windows vs future floor plans. | Noted for the interiors milestone (D10). |
| 14 Nov 2026 | No further requests: follow the roadmap; plausibility, reliable geometry, then Baltic Drive. | Next: Baltic Drive integration behind a switch (ROADMAP milestone 2). |

### Q14 — MDM's flats (D57, 16 December 2026)

Tom asked for interiors in socialist realism's blocks, so Sage planned them as the tenement is planned: staircases
behind the street doors, flats either side with their rooms in an enfilade along the street, kitchens and bathrooms
towards the yard, shops along the ground floor. MDM continued the street frontage, so it seemed the nearest picture.
But they were workers' flats, smaller and plainer than a pre-war tenement's (no maid's room, fewer rooms). Is the
tenement's plan close enough, or should MDM's flats have a plan of their own? And the arcades: shops behind the
pillars, with the flats over the arcade?

*Sage's default until then:* the tenement's plan; buildings with an arcade get no interior yet.

