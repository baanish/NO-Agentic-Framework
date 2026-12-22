# Writing scenarios

How to write a `<check>.scenario.jsonc` whose verdict means what it says. `no-agentic lint --list`
has every step, condition, path and event; `docs/REFERENCE.md` has every command and step's
behaviour; `examples/` has scenarios to copy; `docs/DESIGN.md` decision 4 is the format's full
reference. This page covers what lint can't check: what a check depends on, where opponents start,
how long a reaction takes, and how to measure a mod's cost per frame. A mod keeps its scenarios in
its own repo, by convention under `tests/agentic/`; a scenario's paths (plugins, a mission file,
checks) are relative to it.

An agent in an MCP client drives the same commands as tools through `no-agentic mcp`. This repo
registers its own `.cache/tools` copy for itself (`README.md`, the intended flow); with a global
install, register it in a mod repo's `.mcp.json` for Claude Code
(`"command": "no-agentic", "args": ["mcp"]`), or with `codex mcp add no-agentic -- no-agentic mcp`
for Codex, and run folders land under the server's working directory. A run outlasts a tool call, so
`run` answers that it is still running and `result` returns the digest once it ends.

Keep each game command within 2,048 UTF-8 bytes, including JSON and escapes. If `lint` or `call`
reports an oversized command, shorten its arguments or split a long list of UI names across `watch`
steps.

Use `no-agentic queue checks.queue --rerun` to repeat a queue after changing a scenario or its
flags. Omit `--rerun` to resume instead.

## Run longer than ten minutes

Set `"timeout"` in wall seconds, including boot and settling time, up to 18,000 s, five hours.
Groups with a bare peer remain capped at 540 s. While the interpreter waits, it sends an internal
no-op `ping` to every launched framework peer every 240 wall seconds. The plugin's 600 s idle
watchdog still ends an abandoned run, launch or computer-use session; a `launch --input` session,
where a person flies, never idle-quits. `-closeafter` follows the scenario timeout with 60 s of
cleanup margin for framework peers.

Use `"sample_hz": 1` for a long observation that can tolerate missing changes between samples.
`examples/observation/long_run.scenario.jsonc` holds a 700 s window at 1 Hz. The timeout and
keepalives do not remove the 5 s stalled-sim check or sample-gap checks. A game exit, a failed setup
requirement, owner takeover, cancellation, or a command delivery failure can still end the scripted
steps early.

A run already plays at 4x by default (the next section), so a long flight usually needs no `time`
step. A scenario with `time` steps of its own keeps its timing exactly as written: the runner
injects nothing. To set the scale yourself, add a `time` step before its wait or check. `scale`
takes any number from 0 to 4: 0 pauses, 1 is normal speed, and 4 requests four sim seconds per wall
second through the game's camera-tool time control. Give the player's jet to its AI first, for
example:

```jsonc
{ "fly": { "mode": "ai" } },
{ "time": { "scale": 4 } },
{ "check": { "path": "own.alive", "eq": true }, "for": 1800, "label": "alive for 30 sim minutes" },
{ "time": { "scale": 1 } },
```

The 1,800 sim seconds request about 450 wall seconds at 4x, plus boot and setup time.
`examples/observation/accelerated_flight.scenario.jsonc` runs these steps with a 600 wall-second
timeout. Keep `timeout` large enough for those costs and for the game running slower than requested.
Lint's minimum budget follows the requested acceleration, resumes and restarts; it does not predict
boot time or achieved speed. Waits, holds and step deadlines still use sim seconds; the run timeout
and the stalled-sim check still use wall seconds. A wait while paused still ends INCONCLUSIVE after
five wall seconds without sim progress. Between a `freeze` and its `unfreeze` they count wall
seconds instead, for setting up a screenshot (`docs/REFERENCE.md`, "Freeze time for a capture"). In
a launch session, use `no-agentic call time scale=4`. Groups refuse `time` at every scale.

Sampling stays on wall time. Gap checks divide each sim-time segment by its traced scale when above
1, including scale changes between samples. At 10 Hz, a 0.4 sim-second gap at 4x is valid; a gap
over 1.2 sim seconds at steady 4x ends INCONCLUSIVE. Below 10 Hz the limit is three requested sample
periods, and above it the limit remains 0.3 seconds before acceleration correction. Scales below 1
keep the existing sim-time gap limit. Acceleration makes brief sim-time changes easier to miss, so
raise `sample_hz` for checks that need them.

## Act between physics steps

Use `lockstep` in offline single player when a decision needs the state at a stop. For example:

```jsonc
{ "time": { "lockstep": 1 } },
{ "record": { "path": "mission.step" } },
{ "fly": { "mode": "hold", "alt_msl_m": 3000, "hdg_deg": 90, "throttle": 0.8 } },
{ "time": { "lockstep": 7 } },
{ "record": { "path": "mission.step" } },
{ "time": { "lockstep": "off" } }
```

The second reading is seven steps after the first, however long the decision takes. The first
command starts when it arrives, not at mission step zero. While stopped, a `check` with `for`
counts wall seconds. Don't wait for motion or stamp a scenario command with `at_step` there:
advance again, or use `"off"` to resume at 1x before changing `scale`. See
`examples/determinism/lockstep.scenario.jsonc` and `REFERENCE.md`, "Advance by physics steps",
for the limits of `--seed` and what still runs while stopped.

## Play at 4x, and when to run `--realtime`

`no-agentic run` plays a scenario at 4x sim speed. It starts at 1x, switches to 4x once the first
`wait` step completes (with no `wait`, at mission ready), drops to 1x for every `perf` bracket (an
unlabeled `perf` through the labeled one that closes it), `screenshot`, `slices` step and `restart`,
and restores 4x after. From a `freeze` through its `unfreeze` it switches nothing. Each switch is a
`time` command, so the story tells it and the verdict ignores it. `sample_hz` is multiplied by the
speed at launch (within 1 to 100), so samples stay as far apart in sim time as you wrote, except in
a scenario with a `perf` bracket or `slices`: the rate is fixed at launch, so it keeps the written
rate and its frame-time windows pay the same sampling cost as a 1x baseline. `story.md`'s header and
`verdict.json` give the speed asked for, every switch and the speed the run really played at
(`docs/REFERENCE.md`, "Time and sampling").

- `--realtime` (MCP `realtime: true`) is `--speed 1`. Use it for a mod's final check, to debug a
  step, and for breakup distributions: after a missile hit, 4x matched 1x up to the first breaks but
  the later tumble diverged within noise. `--speed <n>` takes any speed above 0 up to 4.
- `"speed": 2` at the top of a scenario sets its own speed, and the command line beats it. Lint
  refuses it beside your own `time` steps, which the runner never overrides, and in a group, which
  refuses `time`.
- A scenario with `fly mode=ai`, an `ai` command, a held or reaction-window `act` (`fire`, `flares`,
  `chaff`, `jammer`, `hold`) or `peers` defaults to 1x, because an AI gun pass failed at 4x: the
  command and sample timing run on wall time, so a reaction window shrinks fourfold in sim time. Set
  `"speed": 4` once you have checked it holds.
- Steps run on wall time, so each step after a `wait` lands about four times further along in sim
  time at 4x (about 0.4 s a step against 0.1 s). A `check` or `record` of a value that is still
  changing a few steps after its `wait` (a speed just after liftoff) reads it later and further off:
  read it in the `wait`'s own condition, or set `"speed": 1`.
- Outside a `freeze`, a `wait`'s `timeout` counts sim seconds at every speed, unlike the scenario's
  own `"timeout"`, which counts wall seconds. A wait that may last until mission time 600 needs a
  `timeout` above 600, though at 4x it ends in about 150 wall seconds.

## Let the game's AI do the work

Hand flying and fighting to the game's own AI wherever the check doesn't need a behaviour done one
exact way: `fly mode=taxi`, `takeoff`, `land` and `ai` for the player's jet, the opponents' own
combat AI (with `ai pin` or `ai path` only to set up the encounter), the game's guidance and release
logic for weapons. The game's AI is tuned to the game, so it takes realistic shots and survives
where a script would not. Script a behaviour (`fly mode=hold`, `act fire=`, a fixed geometry) only
when the check depends on it: a precise angle for a UI check, a timed input for an input-path check,
a line-up a later phase needs, or a value the check compares against.

## State preconditions as require

A check means something only while its preconditions hold. Write each one as a `require` before the
steps that depend on it, never as a `check`:

```jsonc
{ "require": { "path": "own.alive", "eq": true }, "label": "the player's aircraft is alive" },
```

A failed `require` ends the run INCONCLUSIVE `setup:`. Keep it before the check to catch a loss that
already happened. If the player gets shot down or ejects during the check and the check fails, the
result is INCONCLUSIVE `setup:` with the time of the loss.

To test survival itself, `check` `own.alive` or use `not` on the `destroyed` or `eject` event. A
check that names any of those, even as part of a larger condition, still gives a FAIL if it fails.
For a `custom` check, put the survival condition beside it in `all`. The runner cannot tell what the
C# body reads. Checks in `"measure": true` scenarios also keep their verdicts.

Put a survival `require` before each phase that needs a living aircraft: after a fight, before a
SAM, before a landing. Do the same for anything else a phase assumes, such as a contact being live
(`contacts.<name>.live`) or a station being selected (`own.station.name`).

To require that the sample has no contact for `S1` before a `track` step, use
`{ "require": { "path": "contacts.S1.live", "missing": true } }`. An outdated contact still has
`live: false`, so it fails this requirement. The sample normally lists only the 32 nearest contacts,
so absence alone does not prove the player's side has never spotted `S1`.

Require the state a phase reached, not the command that asked for it. Before each measured phase,
`require` what the check depends on: `own.type`, the station and its ammo, fuel fraction, speed,
altitude, configuration, the pilot alive, a live track, an AI aircraft deployed. When the state
takes time to arrive, reach it with a `wait` whose `timeout` comes from a measured run, then
`require` it.

## Require the test subject

When a check is about one aircraft, require that the player flies it before the first check:

```jsonc
{ "require": { "path": "own.type", "eq": "MyJet1" }, "label": "the player flies the mod's aircraft" },
```

`own.type` is the aircraft's jsonKey. Without it, a template that spawns a stock jet (every template
with a player aircraft flies a `Multirole1`) passes or fails a mod check on the wrong aircraft, and
an observer or another unit read as the subject reports on the wrong thing. Name the unit in every
AI check too: `truth.ai.<UniqueName>` and `truth.units.<UniqueName>`, never "the bandit".

## Measure the subject, not the setup

A verdict is about the mod only when the window it reads holds the mod's behaviour and nothing the
setup left behind.

- **Read settled windows.** A spawn dips, a pull builds up its g, an engine spools. Judge energy,
  ceilings and rates only once that has passed: `wait` for the settled condition (speed within a
  band, `load_g` steady), then open the window with a `mark`.
- **Derive every band, window and deadline from a measured run** of the current build under the
  scenario's own conditions: the AI's speed schedule, the steady part of a manoeuvre after its
  build-up, the fuel phase the window sits in. Record it once in a `"measure": true` run, then write
  the check from what it read. A guessed deadline fails a good build or passes a broken one.
- **Keep the setup out of the reading.** A runway test must not read a terrain drop past the
  runway's end as liftoff: radar altitude jumps there whether the jet climbed or not. Judge liftoff
  while the jet is still over the runway, or from sea-level altitude. Record radar altitude and
  sea-level altitude as separate values.
- **Ramp a mod probe that sets velocity.** A probe that sets the aircraft's velocity in one step can
  kill the pilot by G. Ramp it, or `require` `own.alive` after it.
- **Read a transient at the event.** At 4x, steps after a `wait` land late (the "Play at 4x"
  section). Read a value at the event in the `wait`'s own condition, or play at 1x.

## Confirm the stimulus happened

If a `track release` says the unit is no longer held, look for `track_end` in the trace. Filter on
`unit` and `reason` as in `examples/actions/track_end.scenario.jsonc`. A contact can stay live after
release, so check `contacts.<name>.live` separately.

A check on a reaction means something only when the thing it reacts to happened. A shooter that
missed, a pinned AI that never fired, a base that couldn't take the aircraft or a SAM that killed
the subject tests none of the mod.

1. Before queueing or handing over a mission with targets, run it alone once through the whole
   engagement from the test's player aircraft. Confirm in `truth.units` that each target is alive,
   on supported ground or sea, at the intended altitude and speed when the firing window opens.
2. In the scenario, `require` or `wait` on the stimulus before the check that judges the reaction:
   the `ai_launch`, the `missile_end` with `"result": "hit"` and its geometry, the `damage` event,
   the `kill` of the unit the check is about.
3. Count a damage assertion or comparison take only when the trace confirms the hit. A run with no
   stall, launch or hit tests none of them.
4. Reuse shooter geometry that has already produced hits, and count every attempt against one retry
   budget rather than retrying until one passes.

## Assert what the requirement names

- Read what the requirement names at the moment it names it: the event's own field, the interval
  between two events, the target the AI chose, the outcome the contract defines.
- Read from state that survives the event: a sample path, an event field, `AgenticState()`. A mod
  log line can be skipped by an exception at the moment of death, and a fatal break can suppress the
  diagnostic lines after it.
- When the game's AI picks its own target, check the selection rule the mod promises (any target of
  a kind, the nearest, a valid shot) or measure it. Never hard-code the target the AI happened to
  pick once.
- To assert a mod never shows a UI element, watch its name with `"absent_ok": true` and check
  `not visible` over the window. The check reads samples, so a flash between two can be missed
  (`docs/REFERENCE.md` lists this and the other limits). A plain watch refuses a name no graphic
  carries, as a typo (`examples/fixture/never_created.scenario.jsonc`).
- Fix or delete a known-bad assertion before the next acceptance run.

## A PASS covers only its checks

A scenario needs at least one `check` to earn a PASS. Use a `check` for what the run is meant to
prove. A `require` never counts toward PASS.

A PASS says that the checks in that scenario held, nothing more. A circuit that passes says nothing
about the HUD, the icons, an ejection or the art it never looked at.

- Every behaviour a report or a scenario's header claims is an executed check or record in a run,
  named in the report with its run folder.
- Show each new check failing once on a broken input (the setting off, the mod left out, a known-bad
  build), since a check that can't fail passes for the wrong reason.
  `examples/fixture/held_throttle.scenario.jsonc` passes on the fixture mod's known-good reader and
  fails on its known-bad one.
- An automated run adds evidence; it never replaces a person's hands-on check of a behaviour change.

## Keep a mod's scenarios current

When an aircraft's engines, fuel, mass, stores or geometry change, rerun every scenario whose
numbers came from them, and derive new bands from a measured run of the current build. Change a
generated scenario through its generator, never by hand. Rerun the corrected scenario before you
call it validated.

After a game update, rerun a mod's scenarios on the new build before its next release, and set its
game version labels from `no-agentic game-version`, which reads the installed game's version and
fails on a label that names another ([REFERENCE.md](REFERENCE.md#install-and-run)).

## Name what loads: build folders, installed plugins, content addons

`"mods"` picks the tier, what loads beside the entries: `mirror` (the default) a copy of the
installed mod stack with each build in place of its installed copy, `clean` the framework and the
entries alone, `live` the install itself (below). `"plugins"` names a build folder for the fresh
build, `installed:<id>` for a plugin already in the install (its NOMM (Nuclear Option Mod Manager)
`meta.json` id, or its folder name when it has none), and
`content:<file> host=<guid> keys=<jsonKey>[,...]` for a content addon with no plugin of its own,
such as a Blueprinter `.nobp`:

```jsonc
"plugins": [
  "installed:com.nikkorap.blueprinter",
  "content:../../build/my-parts_1.0.0.nobp host=com.nikkorap.blueprinter keys=my_part",
],
```

The ready gate holds the host loaded and `catalog` listing every key, so a check on the addon's
content never runs against a game that lacks it; list the keys the steps use, and the host as an
entry of its own in `clean`, or in `mirror` when the install has it disabled (`clean` loads only the
entries, and `mirror` loads a `disabledPlugins` folder only when an entry names it). An installed
addon folder, which holds no plugin, is named by its file as a `content:` entry; `installed:`
refuses it. In `mirror` an enabled installed copy of the same addon (the same file name without its
version) is left out, so the entry's file is the one that loads; the host still scans every other
addon the install holds, and its errors about any of them count against the run, so use `clean` to
judge the addon alone. The host's startup makes the mission start a few seconds later than without
it, since the start waits for the main menu to finish starting up as well as for the keys
(`docs/REFERENCE.md`, "How the game is started").

`"mods": "live"` runs the real install as it is, to test what players have after a mod's own install
script, a NOMM install or a release: it takes only `installed:` entries enabled in `BepInEx/plugins`
and `content:` files already under it (the gate checks those in place; nothing is copied), adds the
framework for the run, and puts `LogOutput.log`, the configs and BepInEx's cache back afterwards.
`no-agentic smoke installed:<id> --live` is the quickest such check; without `--live`, smoke runs a
copy of the install in `mirror`. End a `live` launch session with `stop`: until then the install
keeps the framework, the scenario's seeds and NOBlackBox recording into the run folder. `live` also
refuses while a mod's `Build.ps1 -Install` waits for the game to exit to copy into the install; let
it finish first.

## Start on another map

The templates start on Heartland, the game's default map. To start on another, copy a template's
mission next to the scenario, set its `MapKey` to that map's path, and name the copy as the
scenario's `"mission"`: `{ "Type": "GameWorldPrefab", "Path": "Inland" }` for Inverno, or
`"Ignus Archipelago"` for Ignus Archipelago (`docs/REFERENCE.md`, "Lint", lists every path the
game accepts). Then move the units onto the new map: the template's positions and airbases are
Heartland's, so take the player's position from the new map, give it the height its terrain needs,
and replace the airbases with that map's, by the `UniqueName`s in its asset data, or leave them
out. [`examples/observation/inverno_airborne.scenario.jsonc`](../examples/observation/inverno_airborne.scenario.jsonc)
flies the airborne template's Ifrit over Inverno with no airbases.

## Test a new weapon

A weapon a mod adds, such as a Blueprinter `.nobp` that adds a mount to an aircraft's hardpoints, is
tested by giving the player's jet a loadout that carries it and firing it:

1. Copy a template mission beside the scenario (`templates/airborne.mission.json` for an airborne
   start) and name the copy in the header, `"mission": "my_weapon.mission.json"`. Load the addon as
   a `content:` entry with the mount's key, and its host as `installed:` (above):
   `"plugins": ["installed:com.nikkorap.blueprinter", "content:../../build/my-weapon_1.0.0.nobp host=com.nikkorap.blueprinter keys=my_weapon_double"]`.
2. Find the keys in the live game: `no-agentic launch` the scenario (a draft needs no steps) and
   `no-agentic call catalog kind=hardpoints type=Multirole1` (any aircraft's jsonKey from
   `catalog kind=aircraft`). It lists the aircraft's hardpoint sets in order, each with its `index`,
   `name`, the game's `default` mount and the `mounts` the loadout menu offers: each mount's `key`,
   `name`, `weapon`, `count` and, for a missile or bomb, `launches`, the type `own_launch` and
   `missile_end` carry. A mount's `count` is per pylon, and a set like the wing pylons spans both
   wings, so the station holds twice that (`AAM1_double` on the outer pylons is 4 MMR-S3). It reads
   the game's own data, so the addon's mount shows up under every set it was added to.
3. Set the player's `savedLoadout` in the copied mission: one `Key` per hardpoint set, in index
   order, `""` for an empty set. Give exactly as many entries as the aircraft has sets (7 on the
   Multirole1): the game would silently load the default loadout for any other length, so lint
   checks the structure and the ready gate refuses a mismatched count, naming both:

   ```jsonc
   "savedLoadout": {
     "Selected": [
       { "Key": "autocannon_27mm_internal" },
       { "Key": "AAM2_triple_internal" },
       { "Key": "AAM2_triple_internal" },
       { "Key": "AAM3_single_internal" },
       { "Key": "" },
       { "Key": "AAM1_double" },
       { "Key": "TailHook_Multirole1" }
     ]
   },
   ```

4. Fire it: `act station=<i>`, `act target=<UniqueName>[,<UniqueName>...]` (the whole target list in
   that order) or `act target=all:<kind>` (every HUD-marked live unit of kind `missiles`,
   `aircraft`, `vehicles`, `ships` or `all`, refused when none are marked; every named target also
   needs a HUD marker), `act fire=<s>`, then check `own_launch` with the mount's `launches` type and
   `missile_end` with `"result": "hit"`. Stations number each distinct weapon in hardpoint-set order
   from 0, a set whose weapon an earlier set already carries joining that station; every sample
   lists them under `own.stations` (`own.stations.3.weapon`, `own.stations.3.ammo`), so a check
   proves the loadout loaded before the shot without selecting a station or probing with
   `act station=99`.

`examples/actions/custom_loadout.scenario.jsonc` does this on the vanilla game: its mission is the
airborne template with the loadout above, MMR-S3 x2 on the outer wing pylons where the default has
none, and it fires one at a spawned aircraft.

A target beyond the player's sensors, such as a ship tens of kilometres out for a long-range weapon,
never becomes a contact on its own, so nothing can target it. Give the player's side its track with
`{ "track": { "unit": "S1" } }` after its spawn, then `require` `contacts.S1.live` with a short
`within` before targeting it. The track holds the contact live until
`{ "track": { "release": "S1" } }`, so a check after the launch still reads a live target.
`examples/actions/long_range_ship_track.scenario.jsonc` spawns a ship 55 km ahead, tracks it and
fires an anti-ship missile at it from a loadout like the one above.

A ship's own air defence shoots a single missile down, so a check on the hit, or on its time to
impact, needs the ship spawned with `"air_defence": false`. Its guns and SAMs then never fire at an
aircraft or a missile, and `missile_end` with `"result": "hit"` reads the hit, its `reason` whether
the missile went off striking armour (`impact`) or on its fuse (`proximity`), within 200 m of the
ship either way, its `struck` the unit whose armour it struck (empty on a fuse, or on a map
building), and its `flight_s` the time from launch.
`examples/actions/ship_air_defence_off.scenario.jsonc` tracks such a ship 30 km out and checks the
hit.

To check a time to impact a mod shows, read the missile on its way from the truth tier:
`truth.own_missiles.<launch number>` holds the player's missile's `pos`, its current `target`, its
`range_m` to that target and its `closing_mps`, so range over closing speed is the time to impact at
that record if nothing changes. Each `record` step reads its own truth record, so for a range and a
closing speed from one instant read that record's line with
`no-agentic trace <run folder> --kind truth --grep own_missiles`. The real time left at a record is
the `missile_end` event's `t` minus the record's `t`; `flight_s` is the whole time from launch
(`examples/truth/own_missile_range.scenario.jsonc`).

## Keep a target flying

A target left on the game's combat AI doesn't stay put. With no target for 15 s, the combat AI
switches to its landing state (`Joining Pattern`). An unarmed aircraft always does, since a mission
objective resets that count only for an aircraft with ammo. The landing state ejects the crew of an
intact jet when no runway of its side can take it, as over open sea. The aircraft's bravery plays no
part.

To keep the stock pilot and its reactions, give one intact airborne fixed-wing AI aircraft a route
within those 15 s:

```jsonc
{ "ai": { "unit": "Tour", "route": true, "points": "31342,-25500,3000;42000,-31000,3000" } }
```

The pilot follows the points in `No Target` and still evades. Check `truth.ai.Tour.points_reached`
alongside altitude and pilot state, as in [the three-minute
flight](../examples/ai/idle_route.scenario.jsonc). Damage or fuel at or below 20% ends the route. To
let the pilot head home, send `{ "ai": { "unit": "Tour", "route": false } }`.

For a target that ignores its surroundings, put it on `ai path` within the same 15 s instead:

1. `spawn` the target with a `name` and a `faction`, or use a mission unit's UniqueName. `ai path`
   flies an airborne fixed-wing aircraft or helicopter of a faction, and refuses a tiltwing.
2. `ai path=<name> points=x,z,alt_m` flies it to the point, then round it, for as long as the run
   lasts. Give more points for a route; it circles the last.
3. `require` `truth.ai.<name>.state` `eq` `"agentic path"`, so a target that isn't on its path reads
   INCONCLUSIVE `setup:` and not FAIL against the weapon.

A helicopter on a path flies at its own speed, so its points take no speed. It reaches each point
within 100 m and hovers at the last one, which holds it low behind terrain for a masking test. Its
height at a point varies with the game's autopilot, so record it rather than check it, as [the
helicopter path](../examples/ai/helicopter_path.scenario.jsonc) does.

A target on a path never lands, and it ejects only as the combat AI would for a crippled jet. It
doesn't fight or evade either, so it suits a shot that should hit, not a test of a missile against a
target that evades. `examples/actions/fire_at_target.scenario.jsonc`,
`examples/actions/custom_loadout.scenario.jsonc` and `examples/ai/scripted_path.scenario.jsonc` use
it.

## Start opponents just outside their reach

Place an opponent just outside the range it first fires from, about 2 nm beyond it, and let the
game's AI choose when to fire. Against a jet its sensors see from afar, that is its longest weapon's
launch range; against the KR-67, whose radar return is small, it is where the opponent's radar first
finds the jet, well short of its weapon's reach. Two things go wrong otherwise:

- **Too close**, and the opponent fires before anything is ready. A Fighter1 placed 16 km out from a
  player in a Fighter1 was in its missile attack 2 s in, and its missile hit while the player was
  still turning away from it.
- **Too far**, and the run waits. Two jets closing at 450 to 500 m/s cover 10 nm in about 40 s, all
  of it dead air.

The templates follow this rule for the player's KR-67, and their first launches, measured with the
player in a KR-67 flying straight at them, are in each mission's description:

| Template | Opponent | Starts | First launch (measured) |
| --- | --- | --- | --- |
| `hostile_fighter` | Bandit1, a Fighter1 with AAM-29s (`AAM2`, ARH, about 35 km reach), whose radar finds the KR-67 at 15.7 km | 9.2 nm (17.0 km) | 8.3 nm (15.3 km), 0.2 s after its radar first found the jet; from its start, 4 to 8 s after mission start (its radar scans every 4 s) |
| `ground_threats` | SAM1, a RadarSAM1 (`SAM_Radar1`), whose radar finds the KR-67 at 9.8 km slant | 5.6 nm (10.3 km), 350 m off the track | 8.1 km slant, 8.4 s after the jet came inside 9.8 km (its turret takes the target at the radar's next scan, then 0.7 s on it); from its start, 10 to 14 s after mission start |
| `ground_threats` | AAA1, a SPAAG1 gun, on the player's track | 3.8 km ahead, 4.8 km slant range (its first hit plus 1 nm) | first hit at 3.08 km slant range, 20 s after mission start, once the KR-67 flying over it at 3,000 m was 1 km past it (2.95 km on a Fighter1); it launches no missile, so there is no `ai_launch` |

Two start closer than 2 nm out: Bandit1, since a Fighter1 whose radar has not found the player turns
for its nearest airbase and loses the player from its radar's cone about 10 s in, and SAM1, so that
its warning comes before AAA1's gun first hits the KR-67.

`tools/make_missions.py` writes these and the other templates from
`templates/airborne.mission.json`, with the player in a KR-67 Ifrit (`Multirole1`) in every one that
places a player aircraft, and each distance's measurement beside it: change a number there and rerun
`python tools/make_missions.py` rather than editing a mission by hand (`--out <dir> --bandit-m <m>`
writes a tuning copy of `hostile_fighter` elsewhere).

Medium and long-range missiles normally launch around 10 to 15 nm; the Fighter1's AI fires its
AAM-29 from near its full reach at a target its radar sees that far, and at the KR-67 about 8 nm
out, as soon as its radar finds it. When a test cares about the launch range, read it from the
truth-tier event `ai_launch` instead of guessing: it gives the shooter, the missile type, the target
and the range at launch, and a number field takes a comparator.

```jsonc
{ "check": { "event": "ai_launch", "shooter": "Bandit1", "range_nm": { "between": [6, 10] } }, "within": 30,
  "label": "Bandit1 launches from its own firing solution, 6 to 10 nm out" },
```

A condition on `ai_launch` makes the run record truth, as a `truth.ai` path does. Keep `ai pin` for
holding an AI's target, not for forcing when it fires. A pin never gives the AI's side a track, so
it is refused until that side has an accurate one: pin after its side has found the player, on a
`wait` for `truth.seen_by_enemy`, as `examples/ai/pinned_bandit` does, and the AI fires on its own
sensors' track. Keep opponents no sharper than the check needs, since the framework's own flying is
no match for the game's AI at its best: a check that needs one launch gets one opponent.

## Budget seconds for a scripted reaction

Work out how long the reaction takes before deciding where the threat starts. A beam turn takes
several seconds at 3,000 m; a `wait` for the turn, a `watch` and two UI checks take a few more. An
air-to-air missile seen by the game's warning (`warning_on`) is often only 8 to 10 s from impact.
Start the reaction on the warning itself, with the command steps right after the `wait`, and give
the threat enough distance that the reaction finishes before the missile does.

Leave breathing room between phases, such as a `wait` with a `hold` of a few seconds, so one phase's
missile or turn doesn't land inside the next phase's window. After a `restart`, the template's
opponents start again from their original places and fight again, but not on a fixed schedule: with
the player in a Fighter1, Bandit1's first launch came 26 s after one restart, against 11 s on the
fresh mission, so start a post-restart phase on a `wait` for `ai_launch` or `warning_on`, never on a
fixed time.

## Match the countermeasure to the seeker

| Seeker | Countermeasure |
| --- | --- |
| IR (`AAM1`, the MMR-S3) | Flares: `act flares=<s>` |
| Radar, ARH or SARH (`AAM2`, the AAM-29; `SAM_Radar1`) | A beam turn plus the radar jammer (`act jammer=<s>`) or chaff (`act chaff=<s>`) |

Flares do nothing against a radar seeker. The templates' Multirole1 carries IR flares and a Radar
ECM station, and no chaff; `act chaff` on it is refused with what it carries. Bandit1's AAM2 is ARH,
so against it a scenario beams and jams. An IR seeker looking straight up an exhaust shrugs flares
off, so a flare test shoots from the side
(`examples/actions/flares_decoy_ir_missile.scenario.jsonc`).

A SARH missile (`SAM_Radar1`, the RAM-45; `SAM_Radar2`, the StratoLance R9) homes on the radar of
the unit that launched it, so one spawned alone detonates at once. Spawn a radar unit first, such as
`{ "spawn": { "kind": "vehicle", "type": "HLT-R", "faction": "Boscali", "back_m": -8000, "name": "R1" } }`
on land, and name it as the missile's `"guide": "R1"`. A beam turn then counts against that
radar's view, not the missile's
(`examples/actions/semi_active_radar_missile.scenario.jsonc`).

## Hold an input when the input path is the subject

`act fire`, `flares`, `gear` and the rest call what the game's own controls call, which is all a
flight, weapon or HUD check needs. A mod that reads the controls itself, as Throttle Detents reads
`GetAxisRaw("Throttle")` and `GetCurrentInputSources`, needs the input to arrive through Rewired:
`act hold=Throttle dir=+ seconds=3` holds a button on the framework's Rewired controller bound to
that action, which the game and every mod read as a physical button, from the next frame until the
frame after the hold ends. Any of the game's actions holds this way, and Pitch, Roll, Yaw and the
view axes also hold as an axis at a deflection: `act hold=Roll value=0.5 seconds=2`. A control a mod
adds to Rewired holds as a button too, by its action name:
`act hold="Some Mod: Open Menu" dir=+ seconds=0.2`. An act step doesn't wait out its hold, and a
hold is refused while an earlier one is still down, so separate taps need a wait between them (a
check on the mod's release).

```jsonc
{ "mark": { "label": "hold" } },
{ "act": { "hold": "Throttle", "dir": "+", "seconds": 3 } },
{ "check": { "log": "^Fixture throttle held 1 s$", "source": "NO Agentic Fixture", "since": "hold" }, "within": 2, "label": "the mod reads the hold as held" },
```

Check what the mod did with it (a log line, a UI element, a config it saves) and, where it matters,
what the game did (`own.inputs.throttle`; it reads an idle just above 0 and a closed throttle both
as 0, but only the closed one opens the air brake, which `own.airbrake` reads). Leave
`fly mode=hold` off meanwhile: Fly pins the throttle every frame. The source reads as a `Custom`
controller's `Button`, which Detents counts as a key; a check that needs a keyboard or an analog
axis specifically can't be made this way. `examples/fixture/held_throttle.scenario.jsonc` PASSes
against the fixture mod's known-good reader and FAILs against its known-bad one, which reads a held
axis as one tap.

A mod that reads the keyboard or mouse itself (a hotkey through `Input.GetKeyDown`, a cursor tool, a
UI it builds) takes an `input` step instead: a key or combo, a mouse button, a pointer placed on a
UI element by name or on a unit's icon on the full map (`unit:<UniqueName>`), a drag, scroll notches
or typed text, each reaching the mod as from a person's keyboard and mouse with the game unfocused.
A tap or a drag step ends once its keys or button are up, so the next step's input never lands
mid-press; give the check after it a `within` for the mod's reaction, and end with
`pointer=off` when a later step needs the cursor back.

For a map tooltip, point at another unit's unselected icon
(`examples/actions/map_tooltip.scenario.jsonc`). The player's own icon and selected icons
ignore pointer hits.

```jsonc
{ "mark": { "label": "key" } },
{ "input": { "key": "Space", "press": "tap", "frames": 3 } },
{ "check": { "log": "^Fixture input Space up at frame \\d+ after 3 frames held$", "source": "NO Agentic Fixture", "since": "key" }, "within": 2, "label": "a three frame tap reads as held three frames" },
```

A double tap goes in one step, since any step between two taps can push their gap past a mod's
window: `{ "input": { "key": "Space", "press": "tap", "frames": 2, "taps": 2, "gap": 3 } }` taps
Space twice with the key up for 3 frames between, and the step ends after the second release. Size
the gap in frames to sit well inside the mod's window at the run's frame rate and speed.

`examples/fixture/input_keys_and_pointer.scenario.jsonc` drives a key, a double tap, a combo read by
name, a hover, scroll, a drag and typed text against the fixture mod.

For a TextMeshPro or Unity UI input field, click it first and name it in `field`. Plain `text`
feeds `Input.inputString`, which these fields don't read. Watch the text child to check what
the field actually shows. TextMeshPro adds a zero-width space at the end of the label, so use
`with_text_contains` or include `\u200b` in an exact match.

```jsonc
{ "watch": { "ui": "SearchLabel" } },
{ "act": { "click": "Search" } },
{ "input": { "field": "Search", "text": "Falcon" } },
{ "check": { "visible": "SearchLabel", "with_text_contains": "Falcon" }, "within": 2 }
```

`examples/fixture/input_field.scenario.jsonc` also checks the value the field sent to its listener.

When a mod makes several graphics of one name, aim at one by its path as `call ui` prints it
(`Strip/Option`). When they share that whole path too, as a row of buttons made in one loop does,
count them from 1 in hierarchy order: `Option[2]` or `Strip/Option[2]` is the second active one,
the order Unity's Hierarchy window lists them in, for `pointer`, `drag`, `from` and `act click`
alike. A `watch` takes the bare name, since it reads every graphic of it. Never read the pixel from a trace instead: a count follows the button when the layout moves
(`examples/fixture/click_by_count.scenario.jsonc`).

## Capture a setting's tooltip

Use `{ "config_menu": { "show": true, "search": "agenticfixture BusyMs", "hover": "BusyMs" } }`. The
virtual pointer from `input` does not reach this IMGUI window. Search by plugin and setting to bring
the label into view, then give the menu time to draw before `screenshot`. Inspect the picture:
opening the window does not prove the label matched or had a tooltip. See
`examples/fixture/config_menu_hover.scenario.jsonc`.

## Click a setting in Configuration Manager

Open the window with a search that brings the setting up, then flip it with `click`:
`{ "config_menu": { "show": true, "search": "agenticfixture centre" } }`, then
`{ "config_menu": { "show": true, "click": "Button" } }`. It does what a click on that setting's
toggle does, through Configuration Manager's own setting, and is refused unless the window lists the
setting by that label. Check the mod's reaction, and take a `screenshot` to show the toggle's new
state. The `input` pointer can't press IMGUI controls. Use `config` when the window isn't under
test. See `examples/fixture/config_menu_click.scenario.jsonc`.

## Drive a UI no command reaches with computer use

Some interactions have no command: a mod's mouse-driven map tool, an IMGUI window such as
NO-Autopilot's F8 window, a menu or settings flow. Look for an in-process seam first (`config` sets
what a Configuration Manager window would); for the rest, run a computer-use session, in which
Codex's own computer use drives that one interaction and the framework sets up and judges. Never use
it for flight or timed input: OS input arrives as taps rather than held keys, and Escape and the
lock screen stop it.

1. Write the scenario as for `launch`: mission, plugins, config and `ui`. A launch ignores the
   steps.
2. Run `no-agentic launch <check>.scenario.jsonc --computer-use` (MCP: `launch` with
   `computer_use: true`). It boots the mission with physical input on, in a 1920x1080 borderless
   window brought to the front once the mission is ready (on a smaller screen,
   `--resolution 1600x900`), and prints the allowlist entries and a prompt on stderr before the
   usual `{"pid", "port", "run"}`. When Windows keeps the window behind, `run.json`'s `focus` counts
   a refusal: click the window once.
3. Codex asks before it uses an app. The person chooses Always allow at that prompt, or merges the
   printed lines into `$CODEX_HOME/config.toml`:
   ```toml
   [computer_use.windows]
   always_allowed_app_ids = ["NuclearOption.exe"]
   ```
   A mod that opens a window of its own adds it with `--allow-apps ModTool.exe` (MCP: `allow_apps`):
   an executable name for a desktop app, an app user model ID for a packaged one, comma-separated.
   An agent prints these lines and never edits a Codex config. Codex's computer-use docs place them
   in the user's `$CODEX_HOME/config.toml` and don't say whether a project's `.codex/config.toml`
   can carry them, so don't rely on one.
4. Prompt Codex in the ChatGPT desktop app, in Codex mode with the Computer Use plugin on, using the
   printed prompt with the interaction filled in. Start with a cheaper model, and step up to a
   stronger one when it misses on-screen targets: computer-use accuracy differs widely between
   models, and so does cost.
5. Judge what changed the way any session does, between Codex's actions: `call state`,
   `call ui filter=<name>`, `call config`. Codex's clicks send no command, and the plugin quits a
   game that gets none for 600 s, so the prompt has Codex call something after each action.
6. Run `no-agentic stop` and read `story.md`. Its header says `window computer use`, and every key
   or mouse press in the game is a `human_input` line in time order, beside the events it caused:
   Codex's own input, never a spoiler.

On Windows, computer use runs on the active desktop: it takes over the pointer and the foreground
and needs the PC unlocked, so leave the PC alone while it runs, or run the whole thing in a virtual
machine. A scripted `run` keeps input locked: a press in its window is a `human_input` line in its
story and never decides the verdict, since the lock keeps it off the aircraft.

### Borrow Codex's computer use from Claude Code (unofficial)

Codex's installed `cua_repl` is a local stdio MCP server, and an MCP client other than Codex can
drive native Windows windows through it while the Codex app runs (Codex app 26.930: a client outside
Codex listed windows, captured Calculator, clicked 12 x 12 = and read 144). Input goes through
SendInput: the real cursor moves and the target window comes to the front, so run it while nobody is
using the PC. `python tools/codex_cu_probe.py <code.js> --allow <app>` is a minimal client that runs
one `js` call this way, accepts the consent prompt only for the apps `--allow` names, and saves the
images it returns under `.cache/`.

1. Keep the Codex app running in Codex mode with Computer Use on: the entry's
   `SKY_CUA_NATIVE_PIPE_DIRECTORY` is a pipe the app owns, and a restart of the app changes it.
2. Read the newest version folder's entry under
   `%USERPROFILE%/.codex/plugins/cache/openai-bundled/unified-computer-use/<version>/.mcp.json`
   (`cua_repl`: its `command`, `args` and `env`) at run time; never commit it, since it holds
   machine paths and the app's pipe address.
3. Change three environment values: `CUA_REPL_ENABLED_SURFACES` to `computer` (the stock entry
   enables only `browser`); remove `NODE_REPL_TRUSTED_SERVICES`, so the launcher builds the computer
   surface's own service map; and leave `CODEX_WINDOWS_REGISTERED_CORE` unset, since with it set the
   kernel demands the installed app's own launch and exits with "registered Core launch requires an
   installed app".
4. The client must answer MCP elicitations: the first use of each app raises the app's consent
   prompt ("Allow Codex to use Calculator?") as a form elicitation, and nothing runs until it is
   accepted. A person approves the app; never accept prompts for apps nobody chose.
5. In `js`: `cua.listWindows({ emit: false })` returns window ids and titles,
   `cua.getApp({ windowId })` binds one, `app.getScreenshot()` captures it and sets the coordinate
   mapping, and `app.click([x, y])` clicks a point in that screenshot. Calculator, a Store app,
   exposed no accessibility tree, so screenshots and coordinates were the way; take a fresh
   screenshot before each round of clicks.

This is unofficial and may break with any Codex update. The framework never ships the server, its
runtime or its entry, only these instructions and the probe client, which read whatever Codex
installed.

## Let the game's AI fly: hold, ai, taxi, takeoff, land

For a low pass over hills, use `fly mode=path` on an airborne fixed-wing aircraft. Give it time
to descend before measuring. The [example](../examples/flight/terrain_path.scenario.jsonc) starts
its straight leg within 40 m of 150 m AGL, then asks for a right turn:

```json
{ "fly": { "mode": "path", "turn": "right", "bank_deg": 75, "max_g": 7,
           "agl_m": 150, "floor_m": 50, "throttle": 0.8 } }
```

Read the samples from `straight` until the turn for the height distribution. Compare
`own.alt_msl_m` minus `own.alt_agl_m` along the leg to check how much the ground changed.
From `banked`, sum successive `own.hdg_deg` changes wrapped to -180 through 180 and divide by
elapsed sim seconds. Check `own.roll_deg` over that same interval: the controller can give up
bank to clear a rise. Use `x` and `z` instead of `turn` to steer back toward a point.

To test a gun, aim it with `fly mode=gun` and fire it yourself. The
[example](../examples/flight/gun_aim.scenario.jsonc) selects the gun, names the target to
`analyze` for the gun's `max_range_m`, then hands the stick to the aim:

```json
{ "act": { "station": 0 } },
{ "fly": { "mode": "gun", "target": "T1", "throttle": 0.5, "bank_deg": 80,
           "max_g": 7, "floor_m": 500 } }
```

Measure the aim, don't check it: an AI target varies its flight run to run. From the `tracking`
mark, take `fly.boresight_err_deg` from the samples whose `contacts.T1.live` is true and whose
`contacts.T1.range_m` is within the gun's range, and report its quantiles. The aim flies into a
slower target, so the example climbs away once the range is under 300 m. To test hits, wait for a small error inside the range,
then `act fire=` a burst and check for its `kill` event.

`fly mode=hold` is for exact, repeatable flight: the same altitude, heading and throttle every run,
on a fixed-wing (`fly` refuses a helicopter or tiltwing). A helicopter takes one hold, `face`, which
points its nose at a unit or a ground point for a boresight shot (`docs/REFERENCE.md`, "Flight"). To
reverse course, give the hold a heading a few degrees off the exact reciprocal of the current one:
an exact reciprocal made one test singular. `fly mode=ai`, `taxi`, `takeoff` and `land` hand the
player's pilot to the game's own AI states, which fly like the game's AI pilots do and vary from run
to run, so check outcomes (alive, damage, `touchdown`, `fly.mode`), never a path.

- **Takeoff** starts on a runway: the `runway_start` template parks a Multirole1 on Sandrift
  Airbase's. The game's takeoff state lines up, runs and lifts off, and at 75 m above the ground the
  hold the step names takes over, gear coming up. A Multirole1 at throttle 0.8 is within 100 m of
  1,200 m about 75 s after the command (`examples/flight/takeoff.scenario.jsonc`). A hold turned 90
  degrees soon after takeoff zooms about 1,000 m and sinks back only slowly: below about 530 m above
  the ground and under the corner speed (180 m/s on the Multirole1 and the Fighter1) the game's
  AutoAim caps the bank, so aim such a hold low (`examples/flight/sortie.scenario.jsonc`).
- **Land** picks a runway of the nearest airbase of the player's side, or of the airbase or carrier
  `target=` names, by how well it lines up with the aircraft's heading, so point the jet at the
  runway from far out first. From 19 km out at 1,200 m, heading north, a Multirole1 touched down 98
  s later and stopped 13 s after that (`examples/flight/landing.scenario.jsonc`); from 7 km out at
  3,000 m the game's landing state once spiralled down and stalled away from the runway. Wait for
  `fly.mode` to read `off` with `own.gs_mps` near 0 (on a carrier `own.gs_mps` reads the ship's
  speed, so wait for `fly.mode` with `own.alt_agl_m` below 1 instead, which also tells a landing
  from a hand-back in the air when the side loses the carrier): the hand-off ends once the aircraft
  has stopped on the ground or on the deck, or once it is destroyed, so check `own.alive` and damage
  too. After a successful stop, the pilot stays in the game's parked state with zero throttle and
  full brakes, with `fly.mode` still `off`. A later `fly` command or `act hold=Throttle` releases
  parking; unrelated actions leave it braked. Owner takeover, eject, restart and the end of the run
  also release it. A crash that reaches the ground before the game disables the jet writes
  `touchdown` first, so `touchdown` alone never proves a landing. The landing AI turns final only on
  its 2 s tick, while the point it steers for lies behind the jet: from the extended centreline that
  lasts under 100 m of flight, so it turns final there only now and then and otherwise flies a
  circuit of about 50 s. Hand over with the jet flying straight at its aim point (3 turning radii
  before touchdown on the glideslope: 5.1 km out and 451 m up for a Multirole1) from 40 to 50
  degrees off the runway's course, 3.5 to 5 km short of it, and the next tick turns final there
  (`examples/flight/sortie.scenario.jsonc`).
- **Taxi** runs on the ground at an airbase of the player's side, with the game's taxi AI. Before
  the first takeoff it goes to the end of the takeoff runway nearest the jet and parks there, where
  `fly mode=takeoff` starts; the `hangar_start` template starts a Multirole1 where the game spawns
  one at Sandrift Airbase, in its first shelter, and the taxi opens the shelter's doors as a spawn
  does and holds its brakes 8 s while they open (42 to 46 s to the runway). After a landing it
  leaves the runway by the exit the landing rolled to and parks at the airbase's service point (25
  to 60 s at Sandrift, by where the landing stopped); send it from where the landing stopped. The
  framework holds the taxi to 12 m/s, under the 12.9 m/s (25 kt) past which a taxi is unsafe. Wait
  for `fly.mode` to read `off` with `own.gs_mps` near 0, and check where the jet stands;
  `truth.ai.own.state` reads `taxiing to takeoff` or `taxiing to resupply` meanwhile.
- **End the sortie** with `act eject=true` stopped at an airbase of the player's side: it is the
  game's Eject key there, which returns the aircraft to the side's inventory. Wait for the
  `returned` event, which follows the `eject` about 1.5 s after the act; `own` then leaves the
  sample.
- **AI** takes a `target` it holds as `ai pin` holds one, refused until the player's side tracks it
  (`contacts.<name>.live`). Without one it picks its own at once and again every 5 s, and with none
  to pick it flies toward the nearest objective or airbase; its turn home to land is refused, so it
  stays in combat. Its evasion of a missile starts on the game's warning plus a random 1 to 4 s
  reaction, which head-on at 18 nm left a Fighter1 about 6 s to beam: against Bandit1's AAM2 it
  dodged untouched in 1 of 5 runs and was hit in 4 (destroyed once, 21 to 65% damage otherwise),
  where the same shot did 84% and 87% to a jet held level. Don't count on it to dodge; count on it
  to fight. `examples/flight/survival.scenario.jsonc` measures that comparison rather than checking
  it (below).
- **Ejection** is refused while the AI flies, whoever starts it: the game's AI states, a mod, a
  mission's Remove Unit outcome, the radial menu's Eject. A Warning names the method that asked; the
  taxi's own disembark at its stop is logged as Info instead. A scenario that tests a mod's eject
  gives the pilot back first, with `fly mode=hold` or `off`, or ejects with `act eject=true`, which
  gives it back itself.
- **Read the AI's intent** in the truth tier: `truth.ai.own.state` (`taking off`, `Joining Pattern`,
  `Using Missiles`, `player controlled` once the pilot is back), `.target` and `.weapon`. A step on
  a truth path makes the run record truth, and `story.md` then tells each change.

## Set the wind

A check that needs wind, such as a crosswind landing or a drift-sensitive weapon, sets it in the
header instead of copying a template mission: `"wind": { "speed_mps": 10, "from_deg": 270 }` gives a
10 m/s wind from the west, blowing east. The bearing is where the wind comes from. In level flight,
hold a heading across it and `own.track_deg` drifts downwind of `own.hdg_deg`; fly straight into it
and `own.gs_mps` reads `own.tas_mps` less the wind. In a climb or a dive `own.gs_mps` counts only
the horizontal part of the speed, so it reads less.

## Debug an aircraft's handling with the flight fields

Every sample's `own` carries what a pitch loop or a takeoff needs (`docs/DESIGN.md` decision 5 has
each field's game source):

- `pitch_rate_dps`, `roll_rate_dps`, `yaw_rate_dps`, signed as `pitch_deg`, `roll_deg` and `hdg_deg`
  move; `aoa_deg` and `sideslip_deg`; `eas_mps`, equivalent airspeed; `load_g`, the load factor with
  gravity in (1 in level flight, where `g_kin` reads 0).
- `pilot`: what flies the pilot now, `player`, `hold`, `combat`, `takeoff`, `landing`, `taxi`,
  `parked` or `other`.
- `ctl.in.pitch` and `ctl.out.pitch` (and `roll`, `yaw`): what the pilot, the hold or the AI
  demanded, and what the fly-by-wire and stability filters sent to the surfaces. Positive pitch
  pushes the nose down, the game's own sign.
- `fbw.target_pitch_rate_dps` and `fbw.limit_factor`: the pitch rate the fly-by-wire steers to;
  compare it with `pitch_rate_dps`. Absent below 25 m/s or 1 m of radar altitude, where the filter
  does not run, so a takeoff roll has none.
- `ap.steer_climb_deg`, `ap.pitch_err_deg`, `ap.yaw_err_deg`, `ap.roll_err_deg`, `ap.aim_alt_msl_m`,
  `ap.aim_range_m`: the autopilot the hold and every AI state fly with, its steering target and the
  errors its PID gets, as target minus current.
- `land.lateral_m`, `land.glideslope_m`, `land.to_touchdown_m`: while the game's landing AI flies
  the jet, how far it is right of the centreline of the runway it picked, above its glideslope and
  short of its touchdown point, negative left, below and past.
- `engines.<index>`: `type`, `part`, `thrust_n`, `max_thrust_n`, `rpm_frac` and `throttle` per
  engine, from index 0 (`own.engines.0.thrust_n`; `own.engines.count` counts them).
- The `part_detached` event names each part torn off
  (`{ "event": "part_detached", "part": "wing_L" }`), after `destroyed` too. It names the part that
  broke away, not the child parts riding on it. A forward section can detach while the aircraft is
  not destroyed, so check `own.alive` and the parts apart.

Samples default to 10 Hz. A limit cycle or a rotation that goes wrong between samples needs more:
`"sample_hz": 50` in the header samples the whole run at that rate (1 to 100, capped by the plugin
at the game's physics rate; the trace header's `hz` says what it took). At rates below 10 Hz,
windows allow gaps of up to three requested sample periods; at 10 Hz and above the limit stays 0.3
s. Above 1x, each sim-time gap segment is divided by its traced scale before that limit is applied.
Each sample's `sample_ms` is its cost, and the story header of a faster run says the rate and the
cost per second. Raise it for the run that needs it, not by default: every sample is a trace line.
The story tells events, never samples, so read a fast trace through a subagent with one question
(the pitch rate's period, the first `part_detached`).
`examples/observation/flight_telemetry.scenario.jsonc` reads every flight field on a stock KR-67 in
a hold at 50 Hz.

## Compare the player tier with the truth

A sample holds what the player could know: `contacts.<name>` follow the HUD's rules, live while
spotted in the last 4 s and frozen where last seen after. The truth tier holds what nobody in the
cockpit sees: `truth.units.<name>` (where each mission or spawned unit is, `alive`, false once it is
killed, `side`, `vel_mps` for movers, `range_m` from the player, `seen_by_enemy`),
`truth.missiles.<spawn name>` (`owner`, `target`, `seeker`, `seeker_mode`, `range_m` to its target),
`truth.own_missiles.<launch number>` (the player's missiles in flight: `pos`, `target`, `range_m`
and `closing_mps` to it) and `truth.seen_by_enemy` (a side hostile to the player holds a track on
the player's aircraft, `truth.seen_by_enemy_age_s` old). A condition reads one tier, so a comparison
is two steps, one per tier; the truth side has `truth.units.<name>.track_error_m`, how far the unit
is from where the player tier shows it, which grows once its track is outdated
(`examples/truth/outdated_track.scenario.jsonc`). Truth never reaches a player-tier path, and
`run.json`'s `truth` says whether the run recorded it.

A missile's `threats.missiles.<name>.marker` follows the HUD in use: under the default 3D HUD
(`hud.mode` `3d`) it is `live` while the player's side spotted the missile in the last 4 s and
`outdated` after, with `cam` toward its last known position; under the 2D HUD it reads the 2D
marker's own flag. Require the HUD mode a check is about
(`examples/observation/missile_marker_3d_hud.scenario.jsonc`).

## Measure a per-frame cost in interleaved slices

A mod's cost per frame is a small difference on top of a frame time that drifts as the scene changes
and that the harness adds to. Measure it in slices with the cost on and off in turn, so that both
sides share the drift and the harness's cost, then compare the sides:

```jsonc
{ "mark": { "label": "ab" } },
{ "slices": { "guid": "com.example.mymod", "section": "General", "key": "Enabled", "on": true, "off": false,
              "count": 8, "slice_s": 3, "settle_s": 1 }, "label": "the mod on against off" },
{ "record": { "on_minus_off": { "field": "mean_ms", "since": "ab" } }, "label": "mean frame time, on minus off (ms)" },
{ "check": { "on_minus_off": { "field": "mean_ms", "since": "ab", "lt": 0.5 } }, "label": "the mod costs under 0.5 ms a frame" },
```

The slices step sets the setting as a config step does, in the order on, off, off, on, repeated, so
a steady drift lands on both sides alike; `count` is a multiple of 4. After each flip it waits
`settle_s` before it counts, which keeps a rebuild the setting triggers out of the slice, and it
sends only keepalive pings while a slice runs. It leaves the setting at `off`. Each slice is a
`frames` event in the story (frame count, unscaled `mean_ms`, `p95_ms` and `p99_ms`, `gc_count`, the
garbage collections during the slice, `trace_ms`, the trace's own writing per frame inside the mean,
and the game's `vsync` and `fps_cap`), and `on_minus_off` takes each side's mean over its slices and
their difference, of `mean_ms`, `p95_ms`, `p99_ms`, `gc_count`, `trace_ms` or `frames`. The fixture
mod's 2 ms busy wait read 1.97 to 2.38 ms over five runs
(`examples/fixture/frame_cost.scenario.jsonc`), so give a check on a cost about half a millisecond
of room.

Frame times mean something only uncapped. With vsync on or a frame limit, a cost smaller than the
cap's headroom doesn't show, so a scenario with a `slices` or `perf` step launches with the game's
own `-limitframerate 1000`, and a slice or labelled `perf` whose `frames` event still reads `vsync`
above 0 or an `fps_cap` under 1000 ends INCONCLUSIVE `setup:` (a reported `fps_cap` of `-1` is the
game's Unlimited, `Application.targetFrameRate`, and passes): set VSync off in the game's graphics
settings. A person's key press or a focus change during a slice marks it contaminated; in a
`record`, `on_minus_off` leaves it out and says so (a check still uses every slice), and every slice
contaminated ends the measurement INCONCLUSIVE `setup:`. Measure with nobody touching the game.
Unity keeps running minimized, so a minimized window (the default) measures as a restored one does
once uncapped; the slices step's line says which it was.

How the game was started is part of a measurement. `--steam` starts it through Steam, which runs
Steam's overlay in it (a person watching reads its FPS counter) and applies the player's Steam
launch options; `--game-arg` adds arguments such as `-force-d3d12`. Both are recorded (`run.json`'s
`launched_by` and `game_args`, the story's `Launch:` line), and a frame time compares only with one
taken the same way. The default `-rawinput` avoids slow DirectInput startup. For a baseline taken
with the game's saved input source, pass `--no-rawinput` to both runs and keep that setting fixed.
`-limitframerate 1000` holds under `--steam`, and on the fixture the overlay's
cost stayed inside the run-to-run spread (off slices 3.16 ms direct against 3.33 ms through Steam,
three runs each), but measure both sides of a comparison with the same launch.

`perf` on its own measures a period no setting toggles: a `perf` step starts counting, and a later
`{ "perf": { "label": "busy" } }` writes the frames since as a `frames` event, which a `record` of
an event field reads.

A mod whose work grows with the number of units, such as a recorder, a map or a HUD that tracks
contacts, costs little in an empty sky. Measure it in a busy game with the `war` template,
`templates/war.scenario.jsonc`. It places 32 AI fighters and 150 ground units of both sides around
the player, who holds 3,000 m in the middle of the fight, and measures three 20 s `perf` windows.
Copy it beside your scenario and add your plugins entries. For a fixed-wing aircraft mod, also set
the header's `"aircraft"` and the `own.type` require to its jsonKey; a helicopter or tiltwing can't
fly the template, since `fly mode=hold` refuses it. For a mod that leaves the player's aircraft as
it is, compare the result with runs of the same copy without the mod, with its host and any other
mod it needs still loaded, so the comparison charges the mod alone. A mod aircraft can't run without
its mod, so compare it with the stock KR-67 on the same copy, which measures the whole swap, or
compare two builds of it. Alternate the two, since frame time drifts from run to run. A window
counts only if the fight is still on. Each one opens only if every ground type and each side's
fighters are above a floor at its start, requires a ground unit near the player at its start and its
end, and closes only after a `require` that at least one missile was launched during it. The ground
gates prove the player is over the fight. Each side's fighters alive at the start and a missile
launched during the window show the fight is on, though not who fired. No gate puts an aircraft near
the player: each window records the nearest AI aircraft's range, `truth.ai.nearest_range_m`, just
before it opens and just after it closes instead, since over five runs it read 6 to 9 km through w1
and from under 1 km to 8 km through w2 and w3. For a mod that tracks aircraft, count the aircraft it
would process during each measured window, from the same source in both runs: the mod's own log or
state when both builds have it, or, against a run without the mod, a counter that picks aircraft by
the mod's rules. Compare only windows with similar counts above zero: a window with none measures
the mod with no aircraft to track. `contacts` gives that count only for a mod that reads exactly
that list, since it holds only the 32 nearest known units and in w1 often no aircraft. A window that
starts on a thinned-out fight, leaves the player away from the ground lines, or sees no launch ends
INCONCLUSIVE `setup:` and never passes as a busy one. The units are spawns rather than mission
units, since a spawn puts a vehicle on the ground under it and a mission file would need the
ground's height, which only the game knows. `tools/make_war.py` writes it and gives the measured
runs behind each number.

## Measure what a list of mods costs with a sweep

A sweep runs one scenario once per mod, with baselines between the mod runs, and ranks the mods by
the frames a second each one costs (`docs/REFERENCE.md`, "Mod cost sweep"). Its scenario needs
labelled `perf` windows, and the war template has three of 20 s each in a fight big enough that a
per-unit cost shows. Give each mod its dependencies in `deps`, so a mod that needs Blueprinter is
charged only for itself. A mod that adds an aircraft costs most while the player flies it, so list
it twice: loaded, and flown with `aircraft`. A single war run's noise band is several FPS, so a cost
of a frame or two needs `repeats` above 1. Leave the PC alone while a sweep runs: a key press or a
focus change inside a perf window keeps that run out of the report.

A queue of perf runs across builds of one mod is a sweep too. Give each build folder its own `mods`
entry, and the sweep runs them one game at a time with a baseline after every `baseline_every` runs,
3 by default. Set it to 1 for a baseline between every two builds. Sweep builds of a mod the install
enables in the default `clean` tier, since `mirror` refuses them. `batch` refuses `perf` and
`slices` steps, since its games run side by side. Its games tile the primary monitor as normal
windows a person can watch and drag aside, restored and never in front, so a batch suits a check a
person wants to see; `examples/batch/watch_tiled.scenario.jsonc` is one to batch three times.

## Check a log line written during restart

A `check` right after `restart` already sees lines from the restart command onward. If you first
`require` that the new aircraft is alive, the next check can miss a line the mod wrote while binding
to it. Mark the log before restarting:

```jsonc
{ "mark": { "label": "reload" } },
{ "restart": {} },
{ "require": { "path": "own.alive", "eq": true } },
{ "check": { "log": "aircraft bound", "source": "My Mod", "since": "reload" } }
```

Choose a line the old aircraft can't produce between the mark and the restart.
`examples/flight/restart_log.scenario.jsonc` checks the line written when restart releases the AI pilot.

## Read a number from a log line

`log_value` reads the first capture group of the latest log line matching its regex as a number and
compares it like a field:
`{ "check": { "log_value": { "match": "^MyMod rebuilt (\\d+) markers$", "source": "My Mod", "since": "start", "between": [1, 32] } } }`.
Without `source` it reads any mod's lines but the framework's own. `source` (here and on `log`
checks and steps) is a plugin's name as its `BepInPlugin` attribute spells it, or `Unity Log`; one
that names no loaded plugin and no source the game had logged from by the ready gate ends the run
INCONCLUSIVE `setup:` listing the known sources, since a check on it could never see a line and
`not` over it would always pass. A line whose group isn't a number, or no line at all, reads as
unreadable, so `not` over it stays false. As a `record`, leave the comparator out and give the mark
it counts from.

A log step sees only lines written after its window opens. A line a plugin prints while it loads
lands before every mark, so prove the mod loaded with `call ready` or a key its `AgenticState()`
returns, not with a load-time log line. Copy each regex from a line the mod really emitted (from a
run's `LogOutput.log`), not from the source code's format string.

## Read a mod's own state, and check it in C#

A mod can hand the framework state it neither draws, logs nor configures: a public `AgenticState()`
with no parameters on its plugin class, returning a dictionary or any object Newtonsoft serializes.
Every sample then carries it under `mods.<guid>`, and its fields read like any path:

```csharp
public Dictionary<string, object> AgenticState() => new() { ["held_s"] = Math.Round(heldS, 3), ["state"] = state };
```

```jsonc
{ "check": { "path": "mods.com.baanish.nuclearoption.agenticfixture.held_s", "gt": 2.5 }, "within": 2, "label": "the mod's hold time passes 2.5 s" },
```

`call state` in a launch session shows what it returns, and `call ready` lists the plugins that have
one. Return every key from the first call on: lint can't know a mod's keys, so a key the mod leaves
out reads as missing and a check on it FAILs, while a GUID with no `AgenticState()` at all ends the
run INCONCLUSIVE `setup:` at the ready gate. A throw inside it is logged once as a Warning and
leaves the mod out of the sample. The state is the mod's own account of itself: check what the
player sees through UI readback and the game's own state, and keep `AgenticState()` for what nothing
else shows.

When a check needs arithmetic no named check does, write it in C# beside the scenario and list the
file in the header, `"checks": ["hold_time.cs"]`. Every public static method of a public static
class in it is a check: it gets the sample, the trace so far and the step's `args`, and returns a
`Reading` of ok, a margin and a detail. Return the margin `double.NegativeInfinity` for a value it
can't read, so that `not` over it stays false, and keep helpers private, since lint refuses a public
static method of another shape.

```csharp
using System.Linq;
using System.Text.Json;
using NoAgenticFramework.Shared;

public static class HoldTime
{
    public static Reading TracksSimTime(TraceRecord sample, ConditionScope scope, JsonElement args) { /* ... */ }
}
```

```jsonc
{ "check": { "custom": { "name": "TracksSimTime", "args": { "min_s": 1.5, "tol_s": 0.1 } } }, "within": 3, "label": "the mod's hold time keeps up with the sim clock" },
```

A `custom` condition goes wherever a condition does, inside `not`, `all` and `any` too, and is read
on each sample like a named check. `sample.Fields` holds the sample's paths as `lint --list` names
them and `sample.Lists` its lists (UI instances, missiles); `scope.Records` is the trace up to the
sample's frame, `scope.From` where the step's window opened (after command steps, where the first of
them was sent), and `scope.Since(mark, sample.T)` where a mark's window opens. While the game is
frozen every record carries one sim time, so a record from a frame after the sample's is left out of
`scope.Records`. Lint compiles the files with Roslyn, so a compile error is a lint error with its
file and line, and a check that throws ends the run INCONCLUSIVE `setup:` with the exception and its
line. `examples/fixture/agentic_state.scenario.jsonc` and the `hold_time.cs` beside it compare the
fixture mod's own hold time with the sim clock. A check that proves useful beyond one scenario is
worth proposing as a named check.

## Watch one of the game's own missions as an observer

To check what the game's AI and a mission do on their own (a stock operation's supply, its
factories, its AI sorties), run the mission and fly nothing. `"mission": "builtin:<name>"` loads one
of the game's own missions by its name in the game's mission menu (`builtin:Escalation`) with
`-autoHost -mission <name>`, installing nothing, and needs `"observe": true`, since such a mission
starts the player on the faction screen with no aircraft. An observer is ready once the mission runs
and its clock moves, with no aircraft. The ready gate checks that the game loaded that name from its
own missions, so a typo (the game then falls back to its default mission) or a mission of the
player's with the same name (which loads first) ends INCONCLUSIVE `setup:`. Time plays at the run's
4x as in any run.

Until a `hangar` step with `"fly": true` after an `open` gives the observer an aircraft (next
section), lint refuses every step an observer can't run and names it: `fly`, `act`, `spawn`,
`analyze`, `restart`, a camera on `own` or in the cockpit, `ai ... target=own`, a path under `own`,
`contacts`, `threats`, `fly`, `truth.ai.own`, `truth.ai.nearest_range_m` or `truth.seen_by_enemy`,
and the events bound to the player's aircraft. What an observer reads instead:

- `mission.time_s`, the mission's clock as the game keeps it, in every sample.
- `truth.factions.<faction>.supply.<type>`, the aircraft the faction's HQ can still field (its
  AircraftSupply): every type the supply has held, so one used up reads 0.
- `truth.factions.<faction>.alive.<type>`, the faction's live units of that type, buildings
  included. A type it has none of is absent, so check a count you expect rather than a 0.
- `truth.units.<name>` as in any run, but lint knows no unit names in a built-in mission, so read
  its units by faction and type.

Lint can't read a built-in mission's factions or types either, so learn the spellings first with
`no-agentic launch` and `call state tier=truth`. A mission's file can place units that only appear
later (Escalation's Primeva carrier group is not at sea at the start), so read what the faction
holds at the time the step runs. A `camera` target written `<type>@<faction>`
(`SmallCarrier1@Boscali`) frames that faction's live unit of that type with the lowest id, and the
sidecar's `camera.target` names the unit it took; an observer has no side until a `hangar` step's
`open` joins one (next section), so its camera follows any side's unit without a track. A camera
step first closes the game's faction screen, as its Spectate button does, since the screen covers
the frame. `examples/observation/escalation_observer.scenario.jsonc` watches Escalation, checks
Primeva's COIN supply and Boscali's carrier, shoots the carrier and plays on to 150 s.

## Check an aircraft in the aircraft selection menu, and take it out

Every other check starts with the player already in an aircraft, so it never sees what a player
picks a mod aircraft from: its preview, name and description, livery list, the weapons on its
pylons, the Fly button. `hangar` drives the game's aircraft selection menu down the path a player's
clicks take, one action a step. Start as an observer: `"mission": "menu_start"` (Sandrift Airbase,
Primeva's, and no aircraft at all) or another mission file with no `playerControlled` aircraft (lint
refuses an observer's mission with one, since the game would seat the player in it), with
`"observe": true`, which leaves the player on the game's faction screen. Then open the menu, select
the aircraft, read what the menu shows, buy it and press Fly:

```jsonc
{ "hangar": { "open": "Sandrift Airbase" } },
{ "wait": { "path": "hangar.open", "eq": true }, "timeout": 10, "label": "the aircraft menu is open" },
{ "hangar": { "select": "Multirole1" } },
{ "wait": { "path": "hangar.selected", "eq": "Multirole1" }, "timeout": 10, "label": "the aircraft is selected" },
{ "check": { "path": "hangar.preview", "eq": true }, "label": "the menu shows a preview aircraft" },
{ "check": { "path": "hangar.liveries.count", "gt": 0 }, "label": "the menu offers a livery" },
{ "hangar": { "buy": true } },
{ "wait": { "path": "hangar.owned", "eq": true }, "timeout": 10, "label": "the player owns the airframe" },
{ "hangar": { "fuel": 0.5 } },
{ "wait": { "path": "hangar.fuel_frac", "near": 0.5, "tol": 0.01 }, "timeout": 10, "label": "the fuel slider reads half" },
{ "wait": { "path": "hangar.can_fly", "eq": true }, "timeout": 10, "label": "the Fly button is enabled" },
{ "hangar": { "fly": true } },
{ "wait": { "path": "own.alive", "eq": true }, "timeout": 30, "label": "the player's aircraft spawned" },
{ "check": { "path": "own.type", "eq": "Multirole1" }, "label": "it is the aircraft the menu selected" },
```

- `open=<airbase>` joins the airbase's faction from the faction screen, as its Join button does,
  then opens the menu there as the map's Select Aircraft button does. An airbase of another faction
  than the player's is refused naming both, and a wrong name is refused with the mission's airbases.
- `select=<jsonKey>` is a click in the aircraft list; an aircraft the airbase doesn't offer is
  refused with the ones it does, and so is one the menu leaves out of its list (event content the
  mission does not allow). `buy=true` is the Buy button, refused unless the player's funds are above
  the price, as the menu's own button is.
- `livery=<name>` takes the name the livery dropdown shows;
  `weapon=<mount jsonKey|none> station=<i>` sets one hardpoint set's dropdown
  (`call catalog kind=hardpoints type=<jsonKey>` lists the sets and mounts, and a wrong mount is
  refused with the ones that station offers); `fuel=<0..1>` moves the fuel slider. The game saves
  these per aircraft, so they hold when the menu is closed and opened again in the same session. The
  menu picks a random livery the first time it shows an aircraft and loads it in the background, and
  the game drops a livery set meanwhile, so `livery` is refused while `hangar.livery_loading` is
  true: wait on `hangar.livery_loading` false before a `livery` step, and set the livery before a
  check reads it.
- `fly=true` presses Fly, and `close=true` returns to the map. `fly` answers ok once Fly is pressed,
  but the spawn request is asynchronous, and a spawn the server refuses only raises the menu's own
  panel: such a refusal shows as the wait on `own.alive` timing out, or, in an observer's scenario
  when a later step waits on or checks an event the plugin binds on the player's aircraft (`damage`,
  `touchdown` and the like), as an INCONCLUSIVE `harness:` result 10 s after Fly.

Each action calls what the menu's own button or control calls, so a refusal is the menu's own
answer, and what the menu disables for a player is refused: a weapon dropdown it greys out (a weapon
on another hardpoint set blocks it, so empty that set first), a change the menu sets back, a
disabled Fly button, a full airbase. A call that throws in the game, as a mod aircraft's preview
spawn can, is logged as an exception and refused with it. Treat either as a finding about the
aircraft, not about the scenario.

The sample's `hangar` group reads what the menu shows while it is open (only `hangar.open` while it
is closed), and each maps to a defect:

- `hangar.preview` false: the game's preview spawn threw or found no ground, so the menu has no
  aircraft to show.
- `hangar.name` and `hangar.description`: the text the menu shows; check them against the mod's own
  text.
- `hangar.liveries` (and `.count`), with the chosen `hangar.livery`: an empty list means the menu
  found no livery for the aircraft.
- `hangar.weapons` (and `.count`): each hardpoint set's mount, `none` for an empty one; the count is
  the aircraft's hardpoint sets.
- `hangar.blocked`: why Fly is disabled, `no_preview`, `not_owned`, `loadout_cost`, `warheads` or
  `none`; `hangar.can_fly` is true only with `none` and the button enabled.
- `hangar.aircraft` (and `.count`): the jsonKeys the menu lists at the airbase, so a mod aircraft
  missing from it is visible. `hangar.livery_loading`: true while the preview is loading its livery.
  `hangar.owned`, `hangar.fuel_frac`, `hangar.allocation` and `hangar.cost` read the rest.

A list reads as one space-separated string. The menu refreshes some readouts on its next frame: the
Fly button, and the name and description after a `select` (the reply to `select` can still show the
previous aircraft's text while `hangar.selected` is already the new one). So follow each action with
a `wait` on the path it should change before a `check` reads the menu. In a `launch` session,
`call hangar select=<jsonKey>` and the rest work the same way, and the reply carries the `hangar`
fields; read them again with `call state` a frame later.

Every menu action but `open` needs an `open` before it since the last `close` or `fly` (an accepted
Fly leaves no menu), which lint checks. After `fly`, the observer has an aircraft: lint lets the
later steps fly, act, spawn and read `own`, its contacts and its events, and the plugin sends
`mission_ready` for it. The runner then asks `ready` for up to 10 s until it reports the aircraft,
and an event the later steps use that the plugin could not bind to it ends the run INCONCLUSIVE
`harness:`, as at the ready gate. An aircraft that never comes ends it INCONCLUSIVE `harness:` too
when the later steps wait on or check such an event, since it could not be checked as bound; with
none in them, it is left to the scenario's wait on `own.alive`. `restart` stays refused, since it
would reload the mission to the faction screen with no aircraft for `mission_ready` to wait on.
`examples/hangar/take_an_aircraft.scenario.jsonc` takes a KR-67 from Sandrift: on a stock install
the menu offers it two liveries (`PALA Matte Black` and `PALA Navy`; workshop skins installed on the
PC add to them) and 7 hardpoint sets, and the wait on `own.alive` passed 0.35 s after Fly.
`examples/hangar/loadout_and_livery.scenario.jsonc` sets a CI-22's livery, empties a hardpoint set
and halves its fuel, then checks the spawned aircraft's `own.fuel_frac`.

## Frame a screenshot with the camera

A screenshot shows what the game's camera shows, the cockpit view unless a `camera` step moves it.
Set `"hide_join_notice": true` in an offline single-player scenario to keep the game's "<name>
joined the game" message out of early shots. Check every image for player names before sharing it. A
`video` records no screen-space UI, so it never carries the notice.

A list of shots is a scenario. Put each `camera` pose, `config` change, `act` input and `screenshot`
in its steps and `run` it, with a `visible` check per shot or `"measure": true` with a record, since
`run` refuses a scenario with nothing that decides a verdict. A `launch` without `--stage` ignores
the steps: use it with `call` to find one pose, then copy that pose into a step.

For a shot of a model, orbit the unit. Pick `distance_m` by how much of the frame the unit fills and
how much haze lies between, not by clearance alone: at 10 km, 120 to 200 m left an aircraft too
small in one run. The camera sits `distance_m` from it, `hdg_deg` clockwise from its nose and
`pitch_deg` above it, and looks at it with the horizon level, so `hdg_deg` 180 shows it from behind
and 330 from ahead and to its left. Give the game's own smoothing 3 s before the shot, and the
camera back to the cockpit after it:

```jsonc
{ "camera": { "mode": "orbit", "target": "Wing1", "distance_m": 40, "hdg_deg": 330, "pitch_deg": 10 } },
{ "wait": { "path": "own.alive", "eq": true }, "timeout": 6, "hold": 3, "label": "the camera settles on the orbit" },
{ "screenshot": { "name": "wing1_orbit" } },
{ "camera": { "mode": "game" } },
```

An orbit keeps a level heading in the world, so it can't follow a manoeuvring aircraft: re-issuing
it re-enters the game's camera state and swings back through the smoothing. To film from a fixed
angle relative to the aircraft, such as dead head-on while it pulls and pushes, attach the camera
instead: `mode=attached` takes orbit's arguments, but `hdg_deg` and `pitch_deg` are in the unit's
own frame (clockwise from its nose, above its wing plane), and the camera turns with the unit's
heading, pitch and roll. The framework sets that pose every frame after the game's camera has moved,
with no smoothing, until another camera step replaces it or the game's camera leaves the unit (a
lost track, a destroyed unit). While it holds, every sample carries `camera.mode`, `camera.target`,
`camera.distance_m`, `camera.hdg_deg` and `camera.pitch_deg`, where the camera sits in the unit's
frame, so a check can hold it and the trace shows any drift:

```jsonc
{ "camera": { "mode": "attached", "target": "own", "distance_m": 25, "hdg_deg": 0, "pitch_deg": 0 } },
{ "fly": { "mode": "hold", "alt_msl_m": 4500, "hdg_deg": 0, "throttle": 1 } },
{ "wait": { "path": "own.load_g", "gt": 1.8 }, "timeout": 15, "label": "the pull" },
{ "screenshot": { "name": "pull" } },
```

`examples/camera/attached_pull_push.scenario.jsonc` holds head-on through a pull and a push. The
sidecar's `camera` block holds the pose the camera reached in the shot's frame, in the step's terms,
so compare it with the step before trusting the picture. Orbit a friendly unit or `own` where you
can: the game follows an enemy only while the player's side tracks it accurately, refuses the step
without such a track and drops the orbit once the track goes stale (the block then reads `free`).
`mode=free x= z= alt_msl_m= hdg_deg= pitch_deg=` holds a global pose looking `hdg_deg` from north
and `pitch_deg` up (negative looks down); keep it near the action, since the floating origin and
level of detail follow the camera. `mode=map` opens the game's full map, the player's own M-key
view, for a shot of where everyone is; any other mode closes it.

To look around inside the cockpit, `mode=cockpit hdg_deg= pitch_deg=` gives the cockpit view with
the pilot's head turned, in the player's aircraft's frame: `hdg_deg` clockwise from the nose
(negative looks left), `pitch_deg` up (negative looks down), inside the game's own head limits of
165 and 65 degrees either way. It sets the look the mouse and the Pan and Tilt View axes move in the
game's cockpit camera, every frame and with no smoothing, so the shot needs no settling time, and it
holds until another camera step replaces it or the game's camera leaves the cockpit. The cockpit's
renderers and the HUD show as in the plain cockpit view, and the game's own head shift and shake
still apply. It is refused while the game's head tracking setting is on, since the tracker turns the
view then. The sidecar's block reads `mode`, `hdg_deg` and `pitch_deg`, where the head looked in
that frame:

```jsonc
{ "camera": { "mode": "cockpit", "hdg_deg": -65, "pitch_deg": -40 } },
{ "screenshot": { "name": "console_left" } },
```

`examples/camera/cockpit_look.scenario.jsonc` looks ahead, down at the panel and at each side
console. Outside the cockpit the game hides its flight HUD, and `threats.missiles.*.cam` reads the
moved camera, so take the UI readback and `cam` checks with the cockpit view back
(`examples/camera/orbit_screenshot.scenario.jsonc`).

## Record a video

A run of screenshots makes a choppy clip: each one is a request, a render, a GPU readback, a PNG and
a disk write, a handful a second. A `video` step records a smooth one instead:

```jsonc
{ "video": { "name": "flyby", "seconds": 10, "fps": 60, "resolution": "3840x2160" } },
```

- **Game time follows the frames.** While it records, the game's `Time.captureFramerate` is the
  `fps`, so each rendered frame advances exactly 1/fps of game time however long saving it takes: a
  4K frame that takes 50 ms to save slows the game, never the clip. The physics keeps its own fixed
  step, and the game interpolates aircraft between steps, so they move smoothly. The game also draws
  at most `fps` frames a second with vsync off, so game time keeps to wall time while the game keeps
  up. The previous values come back after the last frame. A `perf` window can't span a recording:
  a video ends an open one, and `perf` is refused until the video event.
- **It records at the time scale.** A scenario with a `video` step plays at 1x unless it names a
  `"speed"` or has its own `time` steps, since 4x would make a time-lapse; a scenario that does set
  one records at it, on purpose (a `time` step at 0.25 for slow motion).
- **The steps after it run while it records,** so a `camera` step before or during the recording is
  what it records. The step passes once the recording starts; the runner encodes it when the game
  reports it done, after any later step, and after the last step it waits for one still recording.
  One video records at a time.
- **What it records** is the game's main camera rendered into a target of the `resolution`, whatever
  the window's size and minimized or not; the cameras stacked on it come along, the game's
  post-processing among them (its ACES tonemapping, exposure, bloom and vignette run on the stack's
  last camera), so a frame matches the screen's colours: a video frame and a screenshot of the same
  view measured within about a level per channel. The target is half-float, as the screen's HDR
  buffer is, and each frame is converted to 8-bit sRGB on the GPU before it is read back.
  Screen-space UI does not come along: no 2D HUD, no game messages, so no player name from a "joined
  the game" notice. Take a `screenshot` for the 2D HUD. The 3D HUD, the game's default, is drawn
  over the cockpit view by its own camera and comes along the same way up as on the screen. It is
  drawn at the window's size and scaled to the video's, so record it at the window's aspect.
- **Saving:** each frame is read back from the GPU asynchronously into a writer thread that appends
  it as raw RGB to `videos/<name>.rgb`, which needs room: 25 MB a 4K frame, 15 GB for 10 s at 60 fps
  (the plugin refuses when the run folder's drive lacks it). Then ffmpeg, which must be on the PATH,
  encodes `videos/<name>.mp4` at exactly `fps` (H.264 at preset slow and CRF 21, yuv420p, faststart;
  a 30 s 4K clip at 60 fps comes out about 65 MB, and an optional `"crf"` from 0 to 51 trades size
  for detail, lower being bigger), ffprobe counts its frames, and the raw file is deleted once the
  game wrote `seconds` times `fps` frames and the MP4 holds them all; otherwise the step ends
  INCONCLUSIVE `harness:` and the raw file stays.
- **The story's line** for the step tells the MP4's path, the frames, the wall seconds the recording
  took, the encode's and the size. Rendering and saving can take longer than the clip, so give
  `timeout` room: 10 s at 60 fps in 4K took 19 s of wall time to record (the game ran at half speed
  meanwhile) and about 15 s to encode at preset slow, and the runner allows a minute plus half a
  second a frame for the recording.
- It is refused while the owner holds the controls, and a takeover during it stops it.
- Before a long take, record a few seconds at the same `fps` and `resolution` and read the story's
  line: the frame count and wall seconds tell you what the full take costs in time and disk.

`examples/camera/flyby_video.scenario.jsonc` records the player's jet crossing a fixed free camera, and
`examples/camera/cockpit_hud_video.scenario.jsonc` the 3D HUD from the cockpit beside a screenshot of
the same view.

## Test a mod across a private loopback group

A mod's network behaviour needs a second peer. `"peers"` names a host and one or more clients, each
with its own `mods`, `plugins` and `config`; the top level then takes no `mods`, `plugins`, `config`
or `ui`. A framework client (`clean` or `mirror`) can fly, act and read back like the host; a bare
client (`"mods": "none"`) is a truly vanilla game, read only through its `player.log` and
`peer.alive`. `"headless": true` runs a framework client with no window or rendering. To capture
the host at a fixed size, set it on every client and run
`no-agentic run examples/group/headless_client.scenario.jsonc --resolution 1920x1080`.
Keep a client windowed if you need to check its HUD markers or camera shake.
`"spawn_at": { "faction": "Primeva", "airbase": "Sandrift Airbase", "aircraft": "COIN" }` joins a
framework peer at an airbase as a player does from the map (faction, airframe bought from the
player's allowance, spawn in a free hangar) instead of taking a mission slot, so a stock-style
mission with no `playerControlled` aircraft works; lint checks the airbase is in the mission and
starts with that faction. `"sortie": true` beside it flies one as soon as the peer is in, without
waiting for the steps: `fly mode=taxi`, `mode=takeoff` along that runway, then `mode=ai`. Name the
peer a step runs against with `"on"` (the host when left out). Use `group_airborne`, whose four
airborne slots go to the host and then each client as it joins, and start with
`{ "require": { "path": "net.players", "eq": <peers> } }`, since every later step assumes the whole
group is in. A message from one peer reaches another after the step that sent it, often before the
receiver's next step begins. That step's events and log lines start where the first command on
another peer since its own last step was sent (a command step opens its own window instead), so a
client's log require after the host's clicks reads the line the clicks caused. When other commands
came first, put a `mark` on the receiving peer just before the sending step and read the
receiver's log `since` it with a `within`:
`examples/group/fixture_message.scenario.jsonc` marks the client, sets the host's `Net.Send`, and
checks the client's log within 10 s. For a vanilla peer, check `peer.alive` with a `for` (a bare
`-autoConnect` client quits on any disconnect) and `not` an `Exception` in its log, which reads its
whole `player.log`; on the host, `net.error_kicks` stays 0 unless a client sent messages the host
can't handle (200 error points, refilled 50 a second, kick it: 60 for an unknown message, 20 for one
with no handler). A client never kicks the host, so a mod's stray message to a vanilla client shows
only in that client's log. `"lag": { "latency_ms": 100, "drop": 0.01 }` (or `true`, the game's
shipped profile) delays and drops what the host receives, which a client's `net.rtt_ms` shows.
`time`, `restart` and a client's `spawn` are refused.

To test a mod through a fight, put the peers on opposing sides with `group_furball`: the host's
KR-67 for Primeva at the airborne start, the first client's Fighter1 for Boscali flying at it, and
the second client's KR-67 for Primeva clear of the fight. A slot spawns only as its peer joins,
while the host flies from its own mission start, so the gap to the host shrinks by however far the
host flew while the clients booted: the first client starts 17 km ahead and is about 10 km out when
the steps hand both jets to the AI. Each peer simulates its own jet, so send each framework peer its
own `fly mode=ai` with `"on"`, the other peer's slot as `target` once `contacts.<slot>.live` holds
on that peer, and `spawn` AI aircraft from the host. Check a launch between peers with `own_launch`
and its `target`, `since` a mark on the shooter's peer: a client's comes as the missile the host
spawned starts on the client, so the shot crossed the network both ways. Who survives varies, so
check that every peer stays in (the host's `net.players` with a `for`, a client's `net.rtt_ms`, the
bare peer's `peer.alive`) rather than a hit (`examples/group/furball.scenario.jsonc`).

## Repeat a run with --seed

Two runs of a scenario differ even with nothing changed, since the game's AI draws from a random
stream whose order follows frame timing. `--seed <n>` pins that stream and runs one physics step a
frame, so two runs of one seed repeat each other up to a known split point (`docs/REFERENCE.md`,
"Seeded runs"). To get the most out of it:

- Use `wait`, `sleep`, `check`, `record` and `mark`, or stamp sim commands with `at_step`.
  Speed switches under a seed change only how fast the frames pass.
- Check the window you need. With seed 7, two runs of `seeded_shot` matched on all 33 game events
  over 60 s. In two ten-minute runs of `seeded_escalation`, the first launch came at step 5206
  (86.77 s) in both runs, but its range differed by 2.7 m.
- For a longer comparison, run
  `no-agentic run examples/determinism/seeded_escalation.scenario.jsonc --seed 7 --headless`
  twice. Each run watches ten minutes of Escalation without a player aircraft.
  Confirm both runs returned MEASURED and recorded `mission.step` of at least 36000.
- Compare the runs with `python tools/compare_timelines.py <run folder> <run folder>`. For
  Escalation, verify that each timeline contains at least one `ai_launch` by step 36000. The
  script includes events up to exit, so ignore differences after step 36000.
- Before comparing kill credits, verify that `ready` lists `kill` in `bound` in both traces.
  Each `kill` includes the unit, its type and the unit credited.
- Score a change over a fixed set of seeds, several runs each (a queue whose lines each carry
  `--seed`), never one seed's best run.

## Wait for the mission's end

A scenario that plays a mission to its end, a time trial or a whole sortie, marks its start,
`{ "mark": { "label": "start" } }`, waits on the game's own decision since that mark,
`{ "wait": { "event": "mission_end", "since": "start" }, "timeout": 600 }`, so an end during an
earlier step still counts, then records `mission_end`'s `mission_time_s` and `resolution` since the
same mark. Put nothing that needs sim time after it: the end screen pauses the game, so a later wait
or sleep stalls and the run ends INCONCLUSIVE `setup:`, naming the end.

## Act on a physics step with at_step

A command acts on the frame the game reads its message in, which wall time decides, so the same
scenario run twice acts a few physics steps apart. Where that matters (a seeded pair, a reaction
timed to the step, a pilot script), stamp it: `{ "fly": { "mode": "hold", ..., "at_step": 1800 } }`
engages on step 1800 since the mission started in every run. An external pilot reads `mission.step`
from a sample and sends `at_step=<that step + k>`, or `at_step=next`. Check `late` in the reply: a
stamp already past ran a step later than asked (`docs/REFERENCE.md`, "Time and sampling").

## Replay the steps a run chose

Use `"at_step": "next"` when you want to repeat an input without choosing its step in advance.
Leave a few seconds before the first input so replay can queue it. The example lowers and raises
the gear. Replay reads the actual steps from `replay.jsonl` instead of asking for `next` again.

```text
no-agentic run examples/determinism/replay.scenario.jsonc --seed 7
no-agentic replay <source run folder>
python tools/compare_timelines.py <source run folder> <replay run folder>
```

Use a clean mission without mods or local C# checks. Stamp marks as well as sim commands. Use only
`fly` and `act` with `gear`, `station`, `target` or `eject` to change the sim. A wait still checks
the replay, but cannot delay a recorded input. See "Replay a seeded run" in `docs/REFERENCE.md`.

## Measure what varies, don't check it

A check that passes 1 run in 4 can't catch a regression, and a FAIL on it would blame the mod for
what the game's AI did. Measure it instead: `"measure": true` in the header, and a `record` step for
each value, `{ "record": { "path": "own.hp_frac" }, "label": "..." }`, or a field of the latest
matching event since a mark,
`{ "record": { "event": "damage", "field": "hp_frac", "since": "shot" }, "label": "..." }` (with the
event's filters, if any). A record reads once, on the next sample (or truth record, for a truth
path), and judges nothing: an absent path or event is recorded as such. A measurement needs no
check; its requires, waits and the built-in gates still fail closed, a check in it still FAILs, and
a run whose steps all held ends MEASURED, exit 0, with every record in the verdict output's reason,
the digest, `story.md` and `verdict.json`'s `records`. Wait before recording an outcome: a missile's
end can come before the hit's `destroyed` (by 0.3 s in one run), so
`examples/flight/survival.scenario.jsonc` waits for `destroyed` or 3 s alive first; a hit jet can
keep burning and losing parts after that, so its records name what they are, a snapshot 3 s after
the missile ended. `examples/truth/sam_detection.scenario.jsonc` records from the truth tier.

## When the owner watches or takes over

A run locks the owner's keyboard, mouse and joysticks off the game and mutes it; each press is a
`human_input` line in the story that never decides the verdict. The owner has two ways in, and
either one taken over taints the run.

- **The takeover key (F6 by default) in the game window takes the run over:** the input lock lets
  go, so the owner's own keys, mouse and controller fly the aircraft, open free cam or the pause
  menu; the game's sound comes back; the time scale drops to 1x; and the framework lets go of what
  it was flying (`fly`), holding (`act`) or framing (an attached or cockpit camera). A small
  `Takeover: <key> to return` box sits in the bottom-left corner. The key again hands back: input
  locked and sound muted as the run started. Each toggle is an `owner_takeover` or `owner_return`
  event (`takeover_key` naming the key, `mission_time_s`, `by: human`) and an Info line in
  LogOutput.log. The steps are skipped, not paused: from the first press the runner sends no step,
  and the run ends INCONCLUSIVE
  `owner: taken over by the player at mission time <s> s (t=<t>) with <key>, ...; run the scenario again for a verdict`,
  whatever passed or failed before or the log checks find after. The runner waits until the
  hand-back, the game's exit or the timeout, then ends the run. In a launch session the plugin
  refuses `fly`, `act` and `camera` from `call` while the owner holds the controls, and answers
  again after the hand-back. In a group only the host's window takes over.
- **The panel key (F7 by default) opens the owner's panel,** which works with input locked. Its
  **views** (Cockpit; behind, side, front quarter or below the player's aircraft at 60, 150 or 400
  m) move the camera alone: each is an `owner_view` event (`by: human`), and the steps go on. Your
  own `camera` and `screenshot` steps still set the view they need. A view outside the cockpit hides
  the flight HUD, as a camera step does, so a UI readback or `cam` check while the owner looks from
  outside reads what that view shows; frame a UI check right after a `camera mode=game` step if the
  owner may be watching. Its **other buttons** (Hold here, Takeoff, Land, Taxi, Combat, Off, a
  spawn) take the run over as the takeover key does, with the input still locked: an
  `owner_takeover` event naming the button, the run INCONCLUSIVE `owner:`, and the story telling the
  owner's commands as `owner` lines in time order.

## Save the mission for a person to play

`no-agentic lint <check>.scenario.jsonc --save-mission "<title>"` (also on `run` and `launch`, or
`save_mission` on the MCP tools) writes the scenario's mission as `Missions/<title>/` in the game's
mission list, refused when that folder exists or the title starts with `_agentic` or holds a path
character, and never removed. Each aircraft, vehicle and ship spawn becomes a mission unit with its
type, faction and name, placed at its offsets from the player's start pose and, when its step runs
later than the first, spawned by a hidden WaitSeconds objective timed at the earliest that step
could run (every `hold`, `for` and slices time counted, every wait, check and require taken as met
at once); a vehicle needs the ground's height, so it carries over only when the player starts at
rest on the ground, at the player's height, and missile spawns, `fly`, `act`, `ai`, `config` and the
other commands stay out, as the printed line lists.
