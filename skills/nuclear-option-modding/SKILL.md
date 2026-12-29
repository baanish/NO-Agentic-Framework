---
name: nuclear-option-modding
description: Build, test and release mods for the game Nuclear Option (BepInEx 5, Harmony, Blueprinter). Read before starting, planning or changing any Nuclear Option mod, including aircraft, weapons, HUD or map UI, game patches, multiplayer features, sounds, testing in game with NO-Agentic-Framework, and packaging for NOMM and NOMNOM.
---

# Nuclear Option modding

Checked against the code and assets of Nuclear Option 0.35.4 (Steam build 27635720, Unity
6000.3.28f1). Tested in game on 0.35.4, before it on 0.35.3 (27560655) and 0.35.2 (27525286), and
before those on 0.34.2 (24724372), 0.34.3 (26272685) and 0.34.6 (26327221) with Unity 2022.3.62f2,
BepInEx 5.4.23.4, Configuration Manager 18.4.1, Blueprinter 2.1.1 and NOMM 5.4.0. In the references,
"(0.34.2)" marks a game fact to recheck on the current game, "(0.35.3)" and "(0.35.4)" ones already
rechecked, "Inferred" a reading not yet proven in game, and "(tuned)" one mod's chosen number.

For new installs, use Blueprinter 2.2.1 and Unity 6000.3.28f1 ([setup.md](reference/setup.md)).

## Principles

1. **Mod the game.** Build every feature from the stock thing that already does it (a donor
   aircraft, a stock HUD element, a stock weapon record, the game system the feature extends), the
   way the game does it. When that falls short, tune a stock value or make the smallest fix. A
   departure from stock needs the user's yes first.
2. **Stock is the quality bar.** Art on par with the stock aircraft or slightly above it. Systems
   with no hacks and no machinery the game doesn't already have.
3. **The vision is the user's.** Work it out with them, agree the stock thing it starts from, and
   restate each request as its in-game result before you build it.
4. **Ask about every new request.** When the user asks for something mid-project, ask whether it
   goes in now, in this version, or later. Ask every time.
5. **Write decisions down.** The vision and every decision live in `.internal/decisions.md` in the
   mod's repo, a gitignored folder. Read it at every session start, after every compaction and
   before every plan. It outranks any summary.
6. **Show before you build.** Get the user's yes on a measured blockout, a mock-up or one sample
   before detail, export, or applying a technique everywhere.
7. **Find the defects before the user does.** Run every build in the game yourself before the user
   sees it, with NO-Agentic-Framework: watch it load, spawn and do what changed, and read the game
   log. Never ask the user to try what you can run, and never install into their game folder to
   test. Check every change from the views players use and through every pose of anything that
   moves.
8. **Prove it in game.** A change in behaviour is done when a NO-Agentic-Framework scenario that
   tests what its name says passes on the build; a change in look or sound is done when you have
   checked it in game yourself; a change the user must judge by eye is done when the user has also
   seen in-game screenshots of each changed state, taken when you judge it ready for human review,
   not after every push. A change with nothing to look at needs no screenshot. For your own review,
   run `python tools/screenshot_strip.py <run>/review <before.png> <after.png> --crop 100 50 240 80`
   from the framework checkout (Pillow; left, top, width, height in pixels). Open the returned
   strip first, then the native crops. Open an original only for detail they miss.
   To compare the same views across builds, make
   [labelled sheets](reference/finishing-a-model.md#4-check-it-in-game). Offline success
   proves logic only. When NO-Agentic-Framework can't run on the machine, follow
   [reference/testing.md](reference/testing.md#when-the-framework-cant-run-here).
9. **Cite, then change.** Name the decompiled `file:line` or asset behind every game fact you state.
   Test a hypothesis before acting on it.
10. **Report what you saw.** Status from live state, numbers from named runs, every acceptance item
    accounted for. Publish nothing until the user has reviewed that release and said go.
11. **The framework is a test tool, never a player.** Use NO-Agentic-Framework to test a mod in
    development: offline, in a private group on the user's PC, or in the user's own session with
    players who know. Never use it to play for anyone: no farming of rank, score, funds, kills or
    unlocks, and no flying in a public match or someone else's session. Refuse such a request and
    say why. In multiplayer its player announces in chat that an agent drives it; leave that notice
    in.
12. **Test what the change touches.** Run only the builds, checks and game runs the diff can affect,
    add a check for a fixed bug only on that section's terms, and roll forward
    ([reference/testing.md](reference/testing.md#test-what-the-change-touches)).

## Where to look

Open the reference the moment its line applies. Each one starts by saying what it covers.

- The user reports something broken, or a build did not do what you said: reproduce it in the game
  yourself before you answer ([reference/testing.md](reference/testing.md)), then read the log
  ([reference/game.md](reference/game.md#logs-and-diagnosis)).
- Something in a mod misbehaves and you don't yet know why: look it up in
  [reference/symptoms.md](reference/symptoms.md) first.
- Updating a mod last built for 0.35.3 or older, or an old mod throws `MissingMethodException`:
  [reference/port-0.35.md](reference/port-0.35.md).
- A fix did not work, or you are on your second explanation of one failure: stop changing things.
  Search these references for the symptom's own words (`grep -rn -i "<word>" reference/`), then
  compare the failing case with a working one and change only the first difference
  ([reference/game.md](reference/game.md#logs-and-diagnosis)).
- Two attempts at one look, shape or sound have failed: stop and tell the user
  ([reference/working-with-the-user.md](reference/working-with-the-user.md#say-when-a-task-is-beyond-you)).
- About to tell the user to try a build:
  [reference/testing.md](reference/testing.md#hand-a-build-to-the-user-to-play).
- First time on a machine, a tool is missing, or you need a URL, a version or a doc:
  [reference/setup.md](reference/setup.md).
- Starting a mod, the user asks for anything, after a compaction, or before reporting or handing
  over: [reference/working-with-the-user.md](reference/working-with-the-user.md).
- About to design or change a mechanism, part, display, weapon, damage behaviour or fix, or to
  answer a review finding: [reference/stock-first.md](reference/stock-first.md).
- About to state what game code, a field or a unit does, launch the game by hand, or diagnose a
  failure: [reference/game.md](reference/game.md).
- Naming, keeping or deleting a stock aircraft, weapon or unit:
  [reference/ids.md](reference/ids.md).
- Writing or changing a Harmony patch, a per-frame hook, or code that writes flight controls:
  [reference/patching.md](reference/patching.md).
- Building anything on screen (HUD, map, overlay) or in the settings menu:
  [reference/ui.md](reference/ui.md).
- Quoting a frame time, an FPS figure or a speedup, or adding or changing per-frame work:
  [reference/performance.md](reference/performance.md).
- Building anything that runs in multiplayer, sends data or changes state other players see:
  [reference/multiplayer.md](reference/multiplayer.md).
- Building a Blueprinter weapon, mount or other `.nobp` content:
  [reference/content.md](reference/content.md).
- Starting or planning an aircraft, stripping a donor, or touching supply, hangars, stores, gear or
  cockpit systems: [reference/aircraft.md](reference/aircraft.md).
- Every new aircraft: [plan the panel lines](reference/aircraft-art.md#plan-the-panel-lines) before painting.
- Sizing or tuning how an aircraft flies, how its surfaces move, or its AI parameters:
  [reference/aircraft-flight.md](reference/aircraft-flight.md).
- Adding or changing an aircraft part, collider, joint, mass, damage value or breakup:
  [reference/aircraft-damage.md](reference/aircraft-damage.md).
- A tank, truck, SAM or other ground vehicle, a turret, launcher or parachute rig:
  [reference/ground-vehicles.md](reference/ground-vehicles.md).
- Building or changing a ship or boat, its waterline, propulsion, fire control or sinking:
  [reference/ships.md](reference/ships.md).
- Modelling, detailing, texturing, baking or exporting art, an art pass that runs longer than 10
  minutes, or showing art to the user: [reference/aircraft-art.md](reference/aircraft-art.md).
- Taking a plain model to a finished one, or a finished one still looks low poly, too clean or too
  dirty: [reference/finishing-a-model.md](reference/finishing-a-model.md).
- Sourcing, making or replacing any sound: [reference/audio.md](reference/audio.md).
- Testing in game, writing or trusting a test, or handing a build to the user to play:
  [reference/testing.md](reference/testing.md).
- Starting a build, render or game run, splitting work across agents, renaming, pausing, or deleting
  anything: [reference/agent-workflow.md](reference/agent-workflow.md).
- Installing, packaging, releasing, or writing anything that goes public:
  [reference/release.md](reference/release.md).
- Naming a game version anywhere a player or the catalog reads it, or the game has just updated:
  [reference/release.md](reference/release.md#the-game-version-a-release-names).

## Scripts

Use these before you write your own. Each prints its usage with `--help`, or in its header.

- [scripts/export_query.py](scripts/export_query.py): what a stock prefab or asset holds, and what
  references it, from the asset export. `prefab CAS1 --object hub_L --component PropFan`,
  `refs MonoBehaviour/CAS1.asset`.
- [scripts/nobp_manifest.py](scripts/nobp_manifest.py): what a `.nobp` ships, patches and registers,
  read without Unity. `diff <yours> <a working mod's>`. Check stock patch names against the export
  with [check-names](reference/ids.md#stock-asset-names).
- [scripts/unity_batch.py](scripts/unity_batch.py): call one Unity editor method without the window;
  prints a verdict, the errors and your own marker lines.
- [scripts/BlueprinterBatch.cs](scripts/BlueprinterBatch.cs): Blueprinter's Project Setup stages and
  mod build as editor methods for `unity_batch.py`.
- [scripts/CloneAircraft.cs](scripts/CloneAircraft.cs): clone a stock aircraft into a new mod in one
  editor call: its own prefab, definition and parameters, the donor's hangars, a livery list that
  builds, and same-named siblings named apart. Start every aircraft that begins from a donor with
  it.
- [scripts/gear_balance.py](scripts/gear_balance.py): from an aircraft prefab, or a numbers file
  before there is one: weight on the nose, how far the legs squeeze, the sideways pull that tips it,
  and any left leg that doesn't match the right one. Give it the donor too, for a column beside
  yours.
- [scripts/stores_fit.py](scripts/stores_fit.py): every weapon on every station against the gear,
  doors and control surfaces through their whole travel, the ground and the next station. Give it
  weapon boxes you measured, in your own fit file, for a first pass, then `--export` with your own
  asset export for the real meshes. Its header shows both files it reads.

The framework's own commands are in `AGENTS.md`, `docs/REFERENCE.md` and `docs/WRITING-SCENARIOS.md`
at the root of your NO-Agentic-Framework checkout, the folder you installed `no-agentic` from
([setup.md](reference/setup.md#install-no-agentic-framework)).
