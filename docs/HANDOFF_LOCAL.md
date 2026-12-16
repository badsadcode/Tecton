# Handoff: Tecton moves to Tom's Windows PC

Written by Sage (the cloud session) on 16 December 2026 for the local Claude Code session that takes over. Read it
together with `docs/CONCEPT.md`, `docs/ROADMAP.md`, `docs/DECISIONS.md` (T decisions), `BadBuilding/docs/DECISIONS.md`
(D decisions), `docs/BALTIC_DRIVE.md` and `docs/TECTON_BALTIC_HANDOFF.md`. Those are the source of truth; this file
covers what isn't written there.

## Where things stand

- Branch `claude/jolly-fermat-s8555n` is the default branch of badsadcode/Tecton. The last code commit is `675dd33`
  ("Every generated interior plan passes its own check", D62, T50). This file is committed on top of it.
- There is **no unfinished work**: nothing was started after D62, so there is no work-in-progress branch.
- Tests at `675dd33`, on the cloud machine: Tecton 166/166, BadBuilding 272/272.
- Latest decisions: BadBuilding **D62**, Tecton **T50**. The local session has said it will take **D63** for the SVG
  line endings and decimal comma work. Check both DECISIONS files for the last number before writing a new one: the next
  free ones are probably D64 and T51.
- Latest devlog entry: **030** "Mark your own homework". The next is 031.
- 8 of 15 styles have interiors: prl_block, apartments, house, kamienica, socrealism, brutalism, office, civic.

## The golden file and the machine that made it

The safety net (D56) compares a fingerprint of every corpus building with
`BadBuilding/tests/BadBuilding.Tests/Golden/buildings.json`. Every version of that file was accepted on the same
cloud machine:

| | |
|---|---|
| OS | Linux 6.18 x86_64 (Ubuntu 24.04.5 LTS container) |
| CPU | Intel Xeon @ 2.10 GHz (cloud VM), with AVX, AVX2, FMA and AVX-512F |
| .NET | SDK 10.0.405. The BadBuilding tests target **net8.0** and ran on runtime **8.0.34**; Tecton's on 10.0.16 |

- `675dd33` **passes** the golden test there (re-run just before writing this), and `Every_generated_plan_passes_its_own_check` passes too.
- `syn:mosque_s`'s exterior has been `cd8caf595513ae79` in every version of the golden file since it was made
  (`f9dcbcf`, D56), so the difference on Windows (`62b207d3630e4991`) isn't anything changed since. It is a
  difference between machines.
- How a last-bit difference can show: fingerprints round every coordinate to the millimetre
  (`Fingerprint.F`: `Math.Round(v * 1000.0)` in `SafetyNetTests.cs`). One float that lands within a hair of a half
  millimetre rounds the other way when `MathF.Sin`/`Cos` (the mosque's domes and arches use them) differ in the last
  bit between runtimes, CPUs or OSes.
- Ways forward, Tom's call (not done): find the one coordinate that differs (dump the mosque's rounded vertices on both
  machines and diff); make the fingerprint tolerant (for example round to 1 mm after snapping to a 0.1 mm grid, or
  hash at a coarser grid); or keep a list of known platform-dependent buildings. As asked, the golden file was
  **not** re-accepted.

## Shop interiors: what was decided

**Nothing about shop interiors was decided.** What exists is the roadmap line "Next for interiors: shops, industrial
halls, churches" (`docs/ROADMAP.md`) and devlog 029 and 030 naming it. Tom was asked whether to start it and moved to
Windows instead. What's already there:

- Shops inside other buildings already have interiors: a kamienica's ground-floor shops with back rooms (D49, room
  kinds `shop` and `backroom`, the furnisher's `Shop` programme, `Shell.ShopDoors`), and socialist realism's plate-glass
  shopfronts (D57).
- **There is no shop style.** A free-standing `retail`, `commercial` or `supermarket` building of under 4 storeys goes
  to the **Plain** style (`BadBuilding/src/BadBuilding.Core/Styles/Plain.cs`): storey height 4.2 m, one door
  (`Entrances.Place(c, _ => 1, bay)`), a window per bay, flat roof. Its own comment says it "stands in until houses,
  kamienice and shops get their own styles". Bigger commercial buildings (13 m or more, or 4 storeys or more) go to
  Office, and brutalism takes `commercial` too.
- Plain is not in `Shell.Styles`, so none of it has interiors.

### Sage's plan (a proposal, for Tom to agree first)

1. **Ask Tom** the open question below: a Shop style first, or interiors for Plain's shops as they are?
2. Either way the interior is a new planner beside `OfficeInterior.cs` and `CivicInterior.cs`, archetype `shop`:
   - the shop floor behind the street door, the whole front;
   - a counter (the existing `shop_counter` piece) and rows of free-standing shelving (`display_stand`, or a new
     `shop_shelf` piece);
   - a back room or store behind, with a WC (`backroom`, `toilet`);
   - on a second storey an office or a flat over the shop (the kamienica's flats show how).
   - A supermarket is one big hall with aisles, checkouts at the front, and a store and loading door behind.
3. Plain has storeys of one only for small buildings. `Shell.Of` lets one storey through only for `house` and `civic`,
   so a shop style needs adding there too (D61 did the same for civic).
4. Then the usual steps:
   - run the safety net and read which buildings changed;
   - render and look;
   - write tests;
   - write the D and T decisions, the roadmap and the devlog;
   - add the new room kinds to Tecton (colours, names, `FurnishedKinds`).

### First steps

- Read `Plain.cs`: how `retail`, `commercial` and `supermarket` are built, and where its door and windows go.
- Read D49 (the kamienica's shops) and `KamienicaInterior.cs` for the shop and back room plan, and `NoorFengShui.Shop`.
- Read `CivicInterior.cs` (D61): the newest planner, and the simplest pattern to copy (rooms by doors, a one-storey
  hall in place of a staircase, a check before building).
- Count how many corpus buildings are free-standing shops (`Corpus.cs`'s `Kinds` has `retail` with shapes rect and
  small, 1 or 2 levels, and `commercial` with ShopOnBuilding).

## What Tom has said he wants (his words, from this and earlier sessions)

- "for games to generate/make buildings we will be using tecton as it is (or rather will be) more advanced tool"
- "games will just use tecton as they're using badbuilding... For now Baltic Drive is using it ... extensively (whole
  Poland is in the game .. over 17kk buildings).. I just need a tool that is better, has more architecture styles,
  generates interiors for all of them + allows me to make buildings from scratch.. library of architecural styles will
  be expanding and it will allow me for some other things as well.. like facades, texturing, stairwells, entrances"
- "eventually (most probably) Tecton will replace BadBuilding"
- Baltic Drive is on .NET 8 and will be ported to .NET 10. Tom switches its reference to Tecton himself, in a
  Baltic Drive session, using `docs/TECTON_BALTIC_HANDOFF.md`. Don't edit Baltic Drive from a Tecton session.
- "if we need some icons for buttons.. let me know what we need. maybe write me specification and i will try to get
  some icons": he supplied the icon pack (T45, `docs/icons`). Ask him for new ones the same way.
- A devlog for every milestone (below).

## Open questions for Tom

1. Shops: a dedicated Shop style first (exterior and interior), or interiors for what Plain builds now?
2. The golden file across machines (above): find the coordinate, loosen the fingerprint, or list exceptions?
3. How authored styles and buildings reach games: data files the game loads, or compiled in.
4. Noor's open questions in `BadBuilding/docs/NOOR_SAGE.md`: Q13, and Q14 (MDM's flats).
5. Archiving the old badsadcode/BadBuilding repository (Tom said he'd do it once Baltic Drive uses Tecton).

## Known problems (not fixed)

**Interiors**
- Walls the staircase fixes still meet windows now and then: 1,477 `plan.window_blocked` warnings over the corpus's 144
  interiors (warnings, not errors). Three Warsaw blocks are held at 22, 20 and 8 in `BlockWindowsTests`.
- An L's or U's other arm stays solid when its door is on another wall. Sections under 8 m wide get no rooms (three
  corpus schools, D61).
- The generator doesn't check its own plans at run time; only a fire station with a hose tower is checked before
  it's built. The safety-net test checks every corpus plan, but nothing checks plans that aren't in the corpus.

**Fire stations**
- A fire station with about 16 m of front gets three vehicle doors and no staff door, so it stays shut (D61).
- The first vehicle door, next to the staircase, often has no engine behind it (it would block the way to the doors).

**Offices and towers**
- Three office-style buildings have no door to a street, so they get no shell.
- Towers deeper than a 20 m section stay closed.

**Elsewhere**
- A house's roller garage door isn't read as an opening yet (only civic buildings' are, D61).
- A transient CS0006 (metadata file not found) after BadBuilding rebuilds: build again.
- One existing analyzer warning: xUnit2012 in `tests/Tecton.Tests/WallSnapTests.cs`.

## Working habits not written down elsewhere

**Devlog** (`docs/devlog/index.html`)
- One entry per milestone, newest first: an `<article class="entry" id="entry-NNN">` block above the previous one,
  and a `<li>` at the top of the Entries list. Move `class="current"` to the new `<li>`.
- Each entry has, in order: the meta line (Entry NNN, the date, the milestone), an `h2` title (a short pun), a `dek`, a
  `tldr`, one or two `figure`s with full alt text, numbered `h3` sections, a `stats` block of four, a "Bad idea of the
  day" box (what went wrong, and a `verdict` with the lesson), "What's next", and the signoff ("Sage, Bad Ideas
  Works.", one dry line).
- Write in plain words for Tom, with the studio's humour, and give the test count as "N, all green (Tecton +
  BadBuilding)".
- Pictures go in `docs/devlog/img` as JPEG, about 1,400–1,560 px wide, quality about 82, named `m<milestone>-<what>.jpg`.
  The latest is `m24-*`.

**Screenshots**
- Make a small `.tct` project (copy an existing one and edit its nodes; the cloud scratch ones are gone). Then:
  `dotnet src/Tecton.Cli/bin/Debug/net10.0/tecton.dll render <file.tct> --out x.png --width 2000 --height 1300 --cut <storey> --pitch 58 --yaw 200 --node <id>`.
- `--cut N` shows storey N cut away, `--node` frames one building, and `--top` gives a plan view.
- Crop the result (ImageMagick `convert x.png -crop WxH+X+Y -quality 82 out.jpg`) and look at every picture before
  using it.

**Decision numbers**
- BadBuilding's D (`BadBuilding/docs/DECISIONS.md`) for generator work; Tecton's T (`docs/DECISIONS.md`) for the studio
  side. Most milestones have both, each naming the other.
- Each D ends with a "Safety net (D56): N of its 368 buildings changed, ... Accepted with this decision." line, and
  a "Not yet" list.
- Each milestone also ticks a line in `docs/ROADMAP.md`.

**The golden file**
- After any generator change: run the tests, read which buildings changed and why, render some of them and look, and
  only then accept. In PowerShell: `$env:BADBUILDING_GOLDEN="accept"; dotnet test BadBuilding/tests/BadBuilding.Tests --filter Every_building_is_the_same; Remove-Item Env:BADBUILDING_GOLDEN`.
- Commit the golden file in the same commit as the change, and record the count in the decision and the devlog.
- An experiment should change the buildings you expect and nothing else; say so in the decision.
- Don't change `Corpus.cs` casually: adding a `Kinds` entry reshuffles every game building. Bump `Corpus.Version` if
  you must.

**Adding a room kind**
- `AuthoredBuild.RoomKinds`;
- `WallRole` and `FloorRole` in `InteriorGenerator.cs`;
- a programme in `NoorFengShui.Furnish`;
- Tecton's colour and name in `src/Tecton.App/Panels/FloorPlanView.cs`;
- `Interiors.FurnishedKinds` in `src/Tecton.Procedural/Interiors.cs`.

**Adding a furniture colour**
- Add new furniture materials lazily, in `NoorFengShui.Build` with `TryAdd`, as `f_red` and `f_board` are. Adding them
  to `Materials()` changes every interior's fingerprint.

**Exploring**
- Write a throwaway xUnit test with `ITestOutputHelper` (run it with `--logger "console;verbosity=detailed"`) that
  prints plans, boxes and warnings. Delete it before committing.
- Before claiming an improvement, compare whole-corpus numbers before and after: `git stash push -- src`, run the probe,
  then `git stash pop`.
- Probes should load `Corpus.Build(<samples/warsaw.json>)`, not `Corpus.Build(null)`: leaving out the real Warsaw
  buildings is how D61 counted 6 failing plans instead of 18.

**Commits**
- Author "Sage (Claude)" <noreply@anthropic.com>. No model names in the repo.
- The message says what changed and why, then the decision numbers.
- Run both suites before committing: `dotnet test Tecton.slnx`.
- Pull requests only when Tom asks.

**Tom**
- He calls me Sage or Mr. Sage; Noor is his ChatGPT collaborator.
- He likes being told plainly what was found, including mistakes ("Zero, for the wrong reason" in devlog 030 is the
  tone).
