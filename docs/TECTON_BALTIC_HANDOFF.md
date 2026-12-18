# Handoff: Baltic Drive moves from BadBuilding to Tecton

> **Not yet (Tom, 17 December 2026, T55):** the switch waits until Tecton is finished, or at least more polished. This note is kept
> true until then.
>
> **Updated 16 December 2026 (T51): do the switch in two steps.** The generator *has* changed since the move, so the latest
> Tecton doesn't give the same buildings as the old BadBuilding.
> 1. Switch on Tecton commit **`5880c0f`** (`git checkout 5880c0f` in the clone beside the game). Its generator is the old
>    BadBuilding's, so step 5's "must match exactly" holds there.
> 2. Then update to the latest commit, as a decision of its own, and look before and after. Expect changes: facades of
>    brutalist blocks of flats (BadBuilding D57), office lobbies of one storey (D60), free-standing shops in a style of
>    their own (D64), doors of metal halls and of halls with no street near (D65), doors in greenhouses (D67) and in offices with no street near (D68), more buildings with interiors (D57 to
>    D69), and doors and windows of full width inside buildings turned against the map's axes (D71).
>
> Give the game a clone of its own. Don't point it at a folder where Tecton is being worked on.

For the Baltic Drive session that does the switch (Tom: "i will just point other session to this doc so it knows what
to do and later we will rely on tecton in baltic drive"). Written by Sage in a Tecton session, 16 December 2026.

## What happened, in one paragraph

Tom has decided that games, Baltic Drive first, will use **Tecton** for their buildings from now on, the way Baltic
Drive uses BadBuilding today (Tecton's `docs/CONCEPT.md` §15a). As the first step, **BadBuilding moved into Tecton**:
the whole of github.com/badsadcode/BadBuilding as of its pull request #7 (commit e697b72, the wings' shared WC),
all 80 commits of history, now lives in Tecton's `BadBuilding/` folder (Tecton's decision T42). **Nothing in it
changed at the move** (commit `5880c0f`; see the note above)**:** same folders, namespaces, classes and behaviour. So Baltic Drive switches by pointing one project reference
at Tecton's copy instead of the old repository. The game should come out exactly as it is now.

Tecton: https://github.com/badsadcode/Tecton (public; its default branch, `claude/jolly-fermat-s8555n`, has all of it).

## What to do

1. **Clone Tecton beside the game**, where `BadBuilding` sits now:
   ```
   some-folder/
   ├── BalticDrive/
   ├── BadBuilding/   ← the old one: no longer used after this
   └── Tecton/        ← git clone https://github.com/badsadcode/Tecton
   ```
   The game builds only Tecton's `BadBuilding/src/BadBuilding.Core` project, which is still .NET 8 with no
   dependencies. The rest of Tecton (.NET 10, the desktop app) is never touched by the game's build.

2. **Change the project reference** in `BalticDrive.csproj`:
   ```xml
   <!-- the building generator library, in Tecton cloned beside this folder (D29, D146) -->
   <ProjectReference Include="../Tecton/BadBuilding/src/BadBuilding.Core/BadBuilding.Core.csproj" />
   ```
   (was `../BadBuilding/src/BadBuilding.Core/BadBuilding.Core.csproj`)

3. **Update the game's notes** that say where BadBuilding lives:
   - `docs/HANDOFF.md`, "The game needs the BadBuilding library cloned beside it…" (around line 79): now Tecton, cloned
     beside it. That paragraph also still says `--buildings=bb` switches BadBuilding's buildings on; they're on by
     default since D144 (`--buildings=classic` or F7 for the plain ones). Worth fixing while there.
   - `Game/Map/BadBuildingAdapter.cs`, the class comment (line 12) names github.com/badsadcode/BadBuilding.
   - `CLAUDE.md`: add Tecton to what's cloned beside the game, and the rule below for changing it.
   - D29 in `docs/DECISIONS.md` stays as history; the new decision (next below) says what changed.

4. **Log it as the next decision** (D146 if nobody has taken it since D145): the game's building generator now comes
   from Tecton (its T42), unchanged from BadBuilding #7, and why (Tom: games will rely on Tecton). Note which Tecton
   commit was used.

5. **Check it's the same game.** Build (`dotnet build BalticDrive.csproj`), then compare before and after the switch:
   - the same views, screenshots side by side:
     `--views="68891:639700:60:0:-12;68891:639498:400:30:-35" --shots=…` (the Palace of Culture), plus a courtyard
     tenement street;
   - the HUD / F9 counters from `BadBuildingAdapter.Stats()` at the same spot: the number of buildings and the
     **triangles each** must match exactly (the milliseconds won't);
   - `--autotest=interior --start=68600,639300` (walking into a block of flats, D81) and `--autotest=fly --speed=40`.
   Any difference in buildings or triangles means the wrong Tecton commit or a stale build. Nothing in the generator
   changed, so stop and look before going on.

6. **Commit and push** to Baltic Drive's `main` as usual. Then tell Tom that the old badsadcode/BadBuilding repository
   can be archived on GitHub, with a note pointing to Tecton (Tom's click).

## Working with Tecton from now on

- **Where generator changes go:** into Tecton's `BadBuilding/` folder, logged as BadBuilding decisions
  (`BadBuilding/docs/DECISIONS.md`, D72 next), with BadBuilding's tests (`dotnet test` on Tecton's `Tecton.slnx` runs
  BadBuilding's and Tecton's together). Tecton's own rules apply there (its `docs/DECISIONS.md`, T numbers, for the
  studio; devlog; commits pushed to its default branch). If a Baltic Drive session can't push to Tecton, it describes
  the change and a Tecton session makes it.
- **Updating:** `git -C ../Tecton pull` brings Tecton's changes in. **Every update can change buildings across all of
  Poland**, because the game stores none and generates them from the same requests every time. So update on purpose,
  look before and after (step 5), and name the Tecton commit in the decision that takes it.
- **What Tecton promises the game** is written down in Tecton's `docs/BALTIC_DRIVE.md`: the same request gives the same
  building; material role names (`glass`, `curtain`, `brick`, `door`…) stay as the shader knows them; a `Shell` saved
  as JSON (flat safehouses, D88) keeps loading; room, furniture and loot kinds and `Rng.Fnv1a` stay stable; it's
  safe to generate on many worker threads at once. If the game starts relying on something else, add it there.

## What's coming (not part of the switch)

- **Authored buildings in the game.** Tecton edits and draws buildings by hand. Baltic Drive's own first design for
  BadBuilding (its `docs/BADBUILDING_RECON.md`) imagined hand-made buildings replacing generated ones for chosen OSM
  ids; how they reach the game (data files it reads, or compiled in) is Tom's and Noor's call.
- **.NET 10.** When Baltic Drive moves to .NET 10, the generator can follow (its own `Directory.Build.props` in
  Tecton's `BadBuilding/` keeps it on .NET 8 until then).
- **More styles and interiors for all of them**, from the Tecton side (Tecton's ROADMAP, Milestone 4).
