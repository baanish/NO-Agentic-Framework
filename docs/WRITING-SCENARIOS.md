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

Set `"timeout"` in wall seconds, including boot and settling time, up to 18,000 s, five hours, or
540 s in a group with a bare peer. The runner keeps a waiting game from idling out
(`docs/REFERENCE.md`, "Session lifetime").

Use `"sample_hz": 1` for a long observation that can tolerate missing changes between samples.
`examples/observation/long_run.scenario.jsonc` holds a 700 s window at 1 Hz. The timeout and
keepalives do not remove the 5 s stalled-sim check or sample-gap checks. A game exit, a failed setup
requirement, owner takeover, cancellation, or a command delivery failure can still end the scripted
steps early.

A run already plays at 4x by default (the next section), so a long flight usually needs no `time`
step. A scenario with `time` steps of its own keeps its timing exactly as written: the runner
injects nothing. To set the scale yourself, from 0 to 4, add a `time` step before its wait or check,
and give the player's jet to its AI first:

```jsonc
{ "fly": { "mode": "ai" } },
{ "time": { "scale": 4 } },
{ "check": { "path": "own.alive", "eq": true }, "for": 1800, "label": "alive for 30 sim minutes" },
{ "time": { "scale": 1 } },
```

The 1,800 sim seconds take about 450 wall seconds at 4x, plus boot and setup time, so
`examples/observation/accelerated_flight.scenario.jsonc` runs these steps with a 600 wall-second
timeout. Leave room for the game running slower than requested, which lint's minimum budget does not
predict. A wait while paused ends INCONCLUSIVE after five wall seconds without sim progress, except
between a `freeze` and its `unfreeze` (`docs/REFERENCE.md`, "Time and sampling" and "Freeze time for
a capture").

Acceleration makes brief sim-time changes easier to miss, so raise `sample_hz` for checks that need
them.

## Play at 4x, and when to run `--realtime`

`no-agentic run` plays a scenario at 4x sim speed. It starts at 1x and switches to 4x once the first
`wait` step completes, or at mission ready when that wait's `timeout` is over 60 s or there is no
`wait`. It drops to 1x for every `perf` bracket (an unlabeled `perf` through the labeled one that
closes it), `screenshot`, `slices` step and `restart`, and restores 4x after. From a `freeze`
through its `unfreeze` it switches nothing. Each switch is a `time` command, so the story tells it
and the verdict ignores it. `sample_hz` is multiplied by the speed at launch (within 1 to 100), so
samples stay as far apart in sim time as you wrote, except in a scenario with a `perf` bracket or
`slices`: the rate is fixed at launch, so it keeps the written rate and its frame-time windows pay
the same sampling cost as a 1x baseline. `story.md`'s header and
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

`"mods"` picks the tier, what loads beside the entries (`docs/REFERENCE.md`, "Tiers"): `mirror`, the
default, for most checks, `clean` to judge a mod alone, and `live` only as a last resort (below).
`"plugins"` names a build folder, `installed:<id>` for a plugin already in the install, or
`content:<file> host=<guid> keys=<jsonKey>[,...]` for a content addon with no plugin of its own,
such as a Blueprinter `.nobp` (`docs/REFERENCE.md`, "Plugins entries"):

```jsonc
"plugins": [
  "installed:com.nikkorap.blueprinter",
  "content:../../build/my-parts_1.0.0.nobp host=com.nikkorap.blueprinter keys=my_part",
],
```

List every key the steps use, since the run waits for those keys and a check never runs against a
game that lacks them. List the host as an entry of its own in `clean`, or in `mirror` when the
install has it disabled: `clean` loads only the entries, and `mirror` loads a `disabledPlugins`
folder only when an entry names it. Use `clean` to judge an addon alone, since in `mirror` the
host's errors about any other installed addon count against the run.

`"mods": "live"` is a last resort, after `mirror`, for debugging in the real game folder: it runs
what players have after a mod's own install script, a NOMM (Nuclear Option Mod Manager) install or a
release, adds the framework to it for the run, then puts back the files it changed.
`docs/REFERENCE.md`, "What the framework guarantees", says which files created there meanwhile stay.
`no-agentic smoke installed:<id> --live` is the quickest such check. End a `live` launch session
with `stop`: until then the install keeps the framework and the scenario's settings.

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

4. Fire it: `act station=<i>`, `act target=<UniqueName>`, `act fire=<s>` (`docs/REFERENCE.md`, "Act,
   spawn, respawn and restart"), then check `own_launch` with the mount's `launches` type and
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
`act hold=Throttle dir=+ seconds=3` holds a button on the framework's Rewired controller, which the
game and every mod read as a physical one, from the next frame until the frame after the hold ends.
`docs/REFERENCE.md`, "Act, spawn, respawn and restart", has the axes, a mod's own controls and what
a hold refuses. An act step doesn't wait out its hold, and a hold is refused while an earlier one is
still down, so separate taps need a wait between them (a check on the mod's release).

```jsonc
{ "mark": { "label": "hold" } },
{ "act": { "hold": "Throttle", "dir": "+", "seconds": 3 } },
{ "check": { "log": "^Fixture throttle held 1 s$", "source": "NO Agentic Fixture", "since": "hold" }, "within": 2, "label": "the mod reads the hold as held" },
```

Check what the mod did with it (a log line, a UI element, a config it saves) and, where it matters,
what the game did (`own.inputs.throttle`, and `own.airbrake` for a fully closed throttle). Leave
`fly mode=hold` off meanwhile: Fly pins the throttle every frame.
`examples/fixture/held_throttle.scenario.jsonc` PASSes against the fixture mod's known-good reader
and FAILs against its known-bad one, which reads a held axis as one tap.

A mod that reads the keyboard or mouse itself (a hotkey through `Input.GetKeyDown`, a cursor tool, a
UI it builds) takes an `input` step instead: a key or combo, a mouse button, a pointer placed on a
UI element by name or on a unit's icon on the full map (`unit:<UniqueName>`), a drag, scroll notches
or typed text, each reaching the mod as from a person's keyboard and mouse with the game unfocused.
A tap or a drag step ends once its keys or button are up, so the next step's input never lands
mid-press; give the check after it a `within` for the mod's reaction, and end with
`pointer=off` when a later step needs the cursor back.

For a map tooltip, point at another unit's unselected icon
(`examples/actions/map_tooltip.scenario.jsonc`): the player's own icon and selected icons ignore
pointer hits.

```jsonc
{ "mark": { "label": "key" } },
{ "input": { "key": "Space", "press": "tap", "frames": 3 } },
{ "check": { "log": "^Fixture input Space up at frame \\d+ after 3 frames held$", "source": "NO Agentic Fixture", "since": "key" }, "within": 2, "label": "a three frame tap reads as held three frames" },
```

A double tap goes in one step, with `taps` and `gap`, since any step between two taps can push their
gap past a mod's window. Size the gap in frames to sit well inside the mod's window at the run's
frame rate and speed.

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
(`Strip/Option`), or by its count from 1 in hierarchy order when they share that whole path too
(`Option[2]` or `Strip/Option[2]`), for `pointer`, `drag`, `from` and `act click` alike. Never read
the pixel from a trace instead: a count follows the button when the layout moves
(`examples/fixture/click_by_count.scenario.jsonc`).

## Capture a setting's tooltip

Use `{ "config_menu": { "show": true, "search": "agenticfixture BusyMs", "hover": "BusyMs" } }`.
Search by plugin and setting to bring the label into view, then give the menu time to draw before
`screenshot`. Inspect the picture: opening the window does not prove the label matched or had a
tooltip. See `examples/fixture/config_menu_hover.scenario.jsonc`.

## Click a setting in Configuration Manager

Open the window with a search that brings the setting up, then flip it with `click`:
`{ "config_menu": { "show": true, "search": "agenticfixture centre" } }`, then
`{ "config_menu": { "show": true, "click": "Button" } }` (`docs/REFERENCE.md`, "A mod's UI, config
and screenshots", has what it refuses). Check the mod's reaction, and take a `screenshot` to show
the toggle's new state. Use `config` when the window isn't under test. See
`examples/fixture/config_menu_click.scenario.jsonc`.

## Click through a UI

These steps work with input locked and the game minimized:

- **A button drawn with Unity's UI, the game's or a mod's:** `{ "act": { "click": "<name>" } }`.
  `call ui` lists the names.
- **A hover, right click, drag, scroll or typed text:** `input` steps, whose pointer the game's UI
  reads as a person's mouse.
- **An on/off setting in Configuration Manager:** `config_menu` with `click`, above. `config` sets any
  setting's value without the window.

No step clicks any other window a mod draws with IMGUI. For one of those, on a PC nobody is using,
run `launch --input` and click with `tools/Drive-GameWindow.ps1` (`docs/REFERENCE.md`, "Drive the
window yourself"), then read what changed with `call state`, `call ui` and `call config`.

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

To fly the player's jet along a route at set speeds, give `fly mode=path` its `points`, as the
[example](../examples/flight/path_points.scenario.jsonc) does, and check each point's `fly_point`
event for the speed and altitude it was reached at.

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

`fly mode=hold` is for exact, repeatable flight: the same altitude, heading and throttle every run.
A helicopter, which takes no throttle, holds a heading at a height above the ground, with a nose
attitude if you give one, or points its nose at a unit or a ground point for a boresight shot. It
also takes `takeoff` and `land`, but not `ai`, `taxi`, `path` or `gun`. A tiltwing takes only
`fly mode=off`. `docs/REFERENCE.md`, "Flight", has every mode's arguments and limits. To reverse
course, give the hold a heading a few degrees off the exact reciprocal of the current one: an exact
reciprocal made one test singular.

`fly mode=ai`, `taxi`, `takeoff` and `land` hand the player's pilot to the game's own AI states,
which fly like the game's AI pilots do and vary from run to run, so check outcomes (alive, damage,
`touchdown`, `fly.mode`), never a path.

- **Takeoff** starts on a runway, as the `runway_start` template does (a helicopter from any
  ground), and hands over to the hold the step names at 75 m above the ground, or above 20 m in a
  helicopter. A Multirole1 at throttle 0.8 is within 100 m of 1,200 m about 75 s after the command
  (`examples/flight/takeoff.scenario.jsonc`). A hold turned 90 degrees soon after takeoff zooms
  about 1,000 m and sinks back only slowly: below about 530 m above the ground and under the corner
  speed (180 m/s on the Multirole1 and the Fighter1) the game's AutoAim caps the bank, so aim such a
  hold low (`examples/flight/sortie.scenario.jsonc`).
- **Land** picks the airbase's runway by how well it lines up with the aircraft's heading, so point
  the jet at the runway from far out first. From 19 km out at 1,200 m, heading north, a Multirole1
  touched down 98 s later and stopped 13 s after that (`examples/flight/landing.scenario.jsonc`).
  Wait for `fly.mode` to read `off` with `own.gs_mps` near 0. On a carrier `own.gs_mps` reads the
  ship's speed, so wait for `fly.mode` with `own.alt_agl_m` below 1 instead, which also tells a
  landing from a hand-back in the air when the side loses the carrier. Check `own.alive` and damage
  too: a crash that reaches the ground before the game disables the jet writes `touchdown` first, so
  `touchdown` alone never proves a landing. For a straight-in final rather than a circuit of about
  50 s, hand over as `examples/flight/sortie.scenario.jsonc` does: flying straight at the AI's aim
  point (5.1 km out and 451 m up for a Multirole1) from 40 to 50 degrees off the runway's course,
  3.5 to 5 km short of it.
- **Taxi** to the runway from the `hangar_start` template takes 42 to 46 s, 8 s of it with the
  brakes held while the shelter's doors open. After a landing, send it from where the landing
  stopped; it takes 25 to 60 s to the service point at Sandrift. Wait for `fly.mode` to read `off`
  with `own.gs_mps` near 0, and check where the jet stands; `truth.ai.own.state` reads
  `taxiing to takeoff` or `taxiing to resupply` meanwhile.
- **End the sortie** with `act eject=true` stopped at an airbase of the player's side, and wait for
  the `returned` event, about 1.5 s after the act; `own` then leaves the sample.
- **AI** takes a `target` once the player's side tracks it (`contacts.<name>.live`). Without one it
  picks its own at once and again every 5 s, and with none to pick it flies toward the nearest
  objective or airbase and stays in combat. Its evasion of a missile starts on the game's warning
  plus a random 1 to 4 s reaction, which head-on at 18 nm left a Fighter1 about 6 s to beam: against
  Bandit1's AAM2 it dodged untouched in 1 of 5 runs and was hit in 4 (destroyed once, 21 to 65%
  damage otherwise), where the same shot did 84% and 87% to a jet held level. Don't count on it to
  dodge; count on it to fight. `examples/flight/survival.scenario.jsonc` measures that comparison
  rather than checking it (below).
- **Ejection** is refused while the AI flies, whoever starts it. A scenario that tests a mod's eject
  gives the pilot back first, with `fly mode=hold` or `off`, or ejects with `act eject=true`, which
  gives it back itself.
- **Read the AI's intent** in the truth tier: `truth.ai.own.state` (`taking off`, `Joining Pattern`,
  `Using Missiles`, `player controlled` once the pilot is back), `.target` and `.weapon`.
  If the run records truth, `story.md` tells each change through the whole run.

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
`"sample_hz": 50` in the header samples the whole run at that rate, up to 100 and the game's physics
rate (`docs/REFERENCE.md`, "Time and sampling"; the trace header's `hz` says what it took). Each
sample's `sample_ms` is its cost, and the story header of a faster run says the rate and the cost
per second. Raise it for the run that needs it, not by default: every sample is a trace line. The
story tells events, never samples, so read a fast trace through a subagent with one question (the
pitch rate's period, the first `part_detached`).
`examples/observation/flight_telemetry.scenario.jsonc` reads every flight field on a stock KR-67 in
a hold at 50 Hz.

## Compare the player tier with the truth

A sample holds what the player could know: `contacts.<name>` follow the HUD's rules, live while
spotted in the last 4 s and frozen where last seen after. The truth tier holds what nobody in the
cockpit sees: where each unit is, what each missile is guiding on and how close it is, and whether
the enemy tracks the player (`docs/REFERENCE.md`, "Truth paths"). A condition reads one tier, so a
comparison is two steps, one per tier; the truth side has `truth.units.<name>.track_error_m`, how
far the unit is from where the player tier shows it, which grows once its track is outdated
(`examples/truth/outdated_track.scenario.jsonc`). Truth never reaches a player-tier path, and
`run.json`'s `truth` says whether the run recorded it.

A missile's `threats.missiles.<name>.marker` follows the HUD in use, so require the HUD mode a check
is about: `hud.mode`, `3d` by default (`examples/observation/missile_marker_3d_hud.scenario.jsonc`).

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

The step flips the setting on, off, off, on, repeated, so a steady drift lands on both sides alike,
and leaves it at `off`. `docs/REFERENCE.md`, "Per-frame cost", has its arguments and what each
`frames` event holds. The fixture mod's 2 ms busy wait read 1.97 to 2.38 ms over five runs
(`examples/fixture/frame_cost.scenario.jsonc`), so give a check on a cost about half a millisecond
of room.

Frame times mean something only uncapped. The runner lifts the game's frame limit for a scenario
with a `slices` or `perf` step, and a window that still reads capped ends INCONCLUSIVE `setup:`: set
VSync off in the game's graphics settings. Measure with nobody touching the game, since a key press
or a focus change marks a slice contaminated.

How the game was started is part of a measurement, so measure both sides of a comparison with the
same `--steam` and `--game-arg`. On the fixture the Steam overlay's cost stayed inside the
run-to-run spread (off slices 3.16 ms direct against 3.33 ms through Steam, three runs each). For a
baseline taken with the game's saved input source, pass `--no-rawinput` to both runs and keep that
setting fixed.

`perf` on its own measures a period no setting toggles: a `perf` step starts counting, and a later
`{ "perf": { "label": "busy" } }` writes the frames since as a `frames` event, which a `record` of
an event field reads.

A mod whose work grows with the number of units, such as a recorder, a map or a HUD that tracks
contacts, costs little in an empty sky. Measure it in a busy game with the `war` template,
`templates/war.scenario.jsonc`: it starts 32 AI fighters and 150 ground units around the player,
sends more fighters in before w2 and w3, and measures three 20 s `perf` windows
(`docs/REFERENCE.md`, "Per-frame cost", has what each window requires). Copy it beside your scenario
and add your plugins entries. For a fixed-wing aircraft mod, also set the header's `"aircraft"` and
the `own.type` require to its jsonKey; a helicopter or tiltwing can't fly the template, whose hold
is a fixed-wing one. For a mod that leaves the player's aircraft as it is, compare the result with
runs of the same copy without the mod, with its host and any other mod it needs still loaded, so the
comparison charges the mod alone. A mod aircraft can't run without its mod, so compare it with the
stock KR-67 on the same copy, which measures the whole swap, or compare two builds of it. Alternate
the two, since frame time drifts from run to run. A window whose fight has thinned out by its start,
that leaves the player away from the ground lines or that sees no launch ends INCONCLUSIVE `setup:`
and never passes as a busy one. Nothing requires an aircraft near the player: over five runs the
nearest AI aircraft was 6 to 9 km away through w1 and from under 1 km to 8 km through w2 and w3, and
it's recorded at each window's start and end. For a mod that tracks aircraft, count the aircraft it
would process during each measured window, from the same source in both runs: the mod's own log or
state when both builds have it, or, against a run without the mod, a counter that picks aircraft by
the mod's rules. Compare only windows with similar counts above zero: a window with none measures
the mod with no aircraft to track. `contacts` gives that count only for a mod that reads exactly
that list, since it holds only the 32 nearest known units and in w1 often no aircraft.
`tools/make_war.py` writes the template and gives the measured runs behind each number.

## Measure what each of several mods costs

Run the busy fight above once per mod from a short script, with a run without the mods before and
after each one. Copy `templates/war.scenario.jsonc` into an empty folder, save this there as
`costs.ps1` with your own mods in the list, and run it in that folder with PowerShell 7
(`pwsh -File costs.ps1`):

```powershell
$mods = [ordered]@{
    first  = 'C:/Mods/FirstMod/bin/Release'
    second = 'C:/Mods/SecondMod/bin/Release', 'C:/Mods/LibraryItNeeds'
}
# The same options for every run. --realtime keeps the fight in place on a slow PC.
$launch = '--realtime', '--resolution', '1280x720'
$tool = 'no-agentic'   # or the full path of .cache/tools/no-agentic

$template = Get-Content war.scenario.jsonc -Raw
foreach ($mod in @('baseline') + ($mods.Keys | ForEach-Object { $_, 'baseline' })) {
    $plugins = ConvertTo-Json -Compress -InputObject @($mods[$mod] | Where-Object { $_ })
    $template.Replace('"plugins": []', "`"plugins`": $plugins") | Set-Content "$mod.scenario.jsonc"

    $times = $null
    for ($try = 1; $try -le 3 -and -not $times; $try++) {
        & $tool run "$mod.scenario.jsonc" --digest @launch
        if ($LASTEXITCODE -eq 2) { continue }   # INCONCLUSIVE, such as a lost jet: fly it again

        $run = Get-ChildItem .agentic/runs -Directory | Sort-Object Name | Select-Object -Last 1
        $verdict = Get-Content "$run/verdict.json" -Raw | ConvertFrom-Json
        $times = $verdict.records | Where-Object label -like '* frame time (ms)'
        # The template has three windows and records the mean and the p95 of each.
        if ($times.Count -ne 6 -or $times.contaminated -contains $true -or $verdict.reason -match '^the game crashed') {
            $times = $null
        }
    }
    if (-not $times) { Write-Warning "$mod was not measured in three runs: read their digests"; continue }

    $mean = ($times | Where-Object label -like '* mean *' | Measure-Object value -Average).Average
    $p95 = ($times | Where-Object label -like '* p95 *' | Measure-Object value -Average).Average
    [pscustomobject]@{
        mod = $mod; mean_ms = [math]::Round($mean, 2); p95_ms = [math]::Round($p95, 2)
        fps = [math]::Round(1000 / $mean, 1); run = $run.Name
    } | Export-Csv costs.csv -Append
}
Import-Csv costs.csv | Format-Table
```

A mod's cost is its `mean_ms` less the average of the baselines before and after it, since frame
time drifts as the PC warms up. To compare the mods fairly:

- Keep everything but the mod the same: the launch options, the window size, the game version and
  what else runs on the PC. Leave the PC alone meanwhile: a key press or a focus change in a
  measured window makes the script fly that run again.
- The baselines' own spread is the noise. A cost smaller than the gap between two baselines is not
  measured yet: run the script again, which adds rows to `costs.csv`, and average each mod's costs.
- Take a cost only from a mod with a baseline row on each side. When the script warns that a run was
  not measured, fix what its digest says and run the script again.
- A game limited by its graphics hides what a mod costs the CPU. On a weak GPU, add `--potato` to
  `$launch`, and compare only with other `--potato` runs.
- A mod that needs another mod is charged for both. List the needed mod as an entry of its own and
  take its cost off.
- For one mod with a setting that turns it off, a `slices` step in one run is finer than any
  comparison between runs.

`batch` refuses `perf` and `slices` steps, since its games run side by side. Their windows tile the
primary monitor, so a batch suits a check a person wants to watch;
`examples/batch/watch_tiled.scenario.jsonc` is one to batch three times, with `--realtime`.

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
lands before every step and mark, so use a `check`, `require` or `wait` with `"since": "launch"`,
which reads from the game's launch:

```jsonc
{ "check": { "log": "^My Mod 1.2.0 loaded$", "source": "My Mod", "since": "launch" } }
```

Without it the check fails, and its message names `"since": "launch"`. Only a `log` condition takes
`"launch"`, not a `log` step; `examples/fixture/startup_log.scenario.jsonc` is one to copy. Copy each
regex from a line the mod really emitted (from a run's `LogOutput.log`), not from the source code's
format string.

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
them was sent), and `scope.Since(mark, sample.T)` where a mark's window opens. A run whose scenario
lists a checks file always records truth, so a check can read the truth tier, the records of kind
`RecordKinds.Truth` in `scope.Records`, with no truth path in any step. Filter `scope.Records` by `Kind`: its last
record may be a truth record, not the sample. While the game is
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

`docs/REFERENCE.md`, "The aircraft selection menu", has every action, what each refuses and every
`hangar` path. Each action calls what the menu's own button or control calls, so treat a refusal, or
an exception the game throws, as a finding about the aircraft and not about the scenario.

- Follow each action with a `wait` on the path it should change before a `check` reads the menu,
  since the menu refreshes some readouts on its next frame.
- Wait on `hangar.livery_loading` false before a `livery` step, and set the livery before a check
  reads it: the menu picks a random livery the first time it shows an aircraft, and the game drops a
  livery set while that one loads.
- A weapon on another hardpoint set can block a dropdown, so empty that set first.
- A spawn the server refuses shows as the wait on `own.alive` timing out, since `fly` answers ok
  once Fly is pressed. In an observer's scenario whose later steps use the aircraft's events, it
  shows as INCONCLUSIVE `harness:`.

What the paths tell you about a mod aircraft:

- `hangar.preview` false: the game's preview spawn threw or found no ground, so the menu has no
  aircraft to show.
- `hangar.name` and `hangar.description`: check them against the mod's own text.
- `hangar.liveries` empty: the menu found no livery for the aircraft.
- `hangar.weapons`: each hardpoint set's mount, `none` for an empty one.
- `hangar.blocked`: why Fly is disabled.
- `hangar.aircraft`: the aircraft the airbase lists, so a mod aircraft missing from it is visible.

After `fly` the later steps may fly, act, spawn and read `own`, and the plugin sends `mission_ready`
for the new aircraft. An event they use that the plugin can't bind to it within 10 s ends the run
INCONCLUSIVE `harness:`; with none in them, an aircraft that never comes is left to the scenario's
wait on `own.alive`. `restart` stays refused, since it would reload the mission to the faction
screen.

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
instead: `mode=attached` takes orbit's arguments in the unit's own frame and turns with it,
unsmoothed, until another camera step or until the game's camera leaves the unit (a lost track, a
destroyed unit). While it holds, every sample carries the pose (`camera.mode`, `camera.target`,
`camera.distance_m`, `camera.hdg_deg`, `camera.pitch_deg`), so a check can hold it and the trace
shows any drift:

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
Keep a `mode=free` pose near the action, since the floating origin and level of detail follow the
camera. `mode=map` opens the game's full map, for a shot of where everyone is. To zoom it and pan it
to a unit, use `act` `map=open zoom= center=` (`docs/REFERENCE.md`, "Act, spawn, respawn and
restart"), and judge the frame by numbers with the check in `examples/actions/map_framed.cs`.

To look around inside the cockpit, `mode=cockpit hdg_deg= pitch_deg=` turns the pilot's head in the
aircraft's frame: `hdg_deg` clockwise from the nose (negative looks left), `pitch_deg` up (negative
looks down). It has no smoothing, so the shot needs no settling time. The cockpit and the HUD show
as in the plain cockpit view, and the game's own head shift and shake still apply. It is refused
while the game's head tracking setting is on, since the tracker turns the view then. The sidecar's
block reads `mode`, `hdg_deg` and `pitch_deg`, where the head looked:

```jsonc
{ "camera": { "mode": "cockpit", "hdg_deg": -65, "pitch_deg": -40 } },
{ "screenshot": { "name": "console_left" } },
```

`examples/camera/cockpit_look.scenario.jsonc` looks ahead, down at the panel and at each side
console. Outside the cockpit the game hides its flight HUD, and `threats.missiles.*.cam` reads the
moved camera, so take the UI readback and `cam` checks with the cockpit view back
(`examples/camera/orbit_screenshot.scenario.jsonc`).

## Record a video

A run of screenshots makes a choppy clip, a handful of frames a second. A `video` step records a
smooth one instead (`docs/REFERENCE.md`, "Video", has how it records, encodes and what it refuses):

```jsonc
{ "video": { "name": "flyby", "seconds": 10, "fps": 60, "resolution": "3840x2160" } },
```

- **It records at the time scale.** A scenario with a `video` step plays at 1x unless it names a
  `"speed"` or has its own `time` steps, since 4x would make a time-lapse; a scenario that does set
  one records at it, on purpose (a `time` step at 0.25 for slow motion).
- **The steps after it run while it records,** so a `camera` step before or during the recording is
  what it records.
- **Screen-space UI does not come along:** no 2D HUD and no game messages. Take a `screenshot` for
  the 2D HUD. The 3D HUD, the game's default, does, scaled from the window's size, so record it at
  the window's aspect.
- **It needs disk and wall time.** A raw 4K frame takes 25 MB, 15 GB for 10 s at 60 fps. That clip
  took 19 s of wall time to record (the game ran at half speed meanwhile) and about 15 s to encode,
  so give `timeout` room. Before a long take, record a few seconds at the same `fps` and
  `resolution` and read the story's line, which tells the frames, the wall seconds of the recording
  and the encode, and the size.

`examples/camera/flyby_video.scenario.jsonc` records the player's jet crossing a fixed free camera, and
`examples/camera/cockpit_hud_video.scenario.jsonc` the 3D HUD from the cockpit beside a screenshot of
the same view.

## Test a mod across a private loopback group

A mod's network behaviour needs a second peer. `"peers"` names a host and one or more clients, each
with its own `mods`, `plugins` and `config`; the top level then takes no `mods`, `plugins`, `config`
or `ui`. [MULTIPLAYER.md](MULTIPLAYER.md#test-on-one-pc-with-a-private-loopback-group) has a worked
scenario, the kinds of peer and what each can run, `spawn_at` and `sortie`, `lag` and what a group
refuses.

- Name the peer a step runs against with `"on"` (the host when left out). Start with
  `{ "require": { "path": "net.players", "eq": <peers> } }`, since every later step assumes the
  whole group is in.
- To capture the host at a fixed size, set `"headless": true` on every client and run
  `no-agentic run examples/group/headless_client.scenario.jsonc --resolution 1920x1080`. Keep a
  client windowed if you need to check its HUD markers or camera shake.
- A client's log require right after the host's clicks reads the line the clicks caused. When other
  commands came first, put a `mark` on the receiving peer just before the sending step and read the
  receiver's log `since` it with a `within`: `examples/group/fixture_message.scenario.jsonc` marks
  the client, sets the host's `Net.Send`, and checks the client's log within 10 s.
- Check how a missile ended on the host: a client can't read `missile_end`, since the game doesn't
  tell it whether a missile was shot down.
- For a vanilla peer, check `peer.alive` with a `for` (a bare `-autoConnect` client quits on any
  disconnect) and `not` an `Exception` in its log. On the host, `net.error_kicks` stays 0 unless a
  client sent messages the host can't handle. A client never kicks the host, so a mod's stray
  message to a vanilla client shows only in that client's log.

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
frame, so two runs of one seed repeat each other for the first minutes (`docs/REFERENCE.md`, "Seeded
runs", has the measured limit). To get the most out of it:

- Use `wait`, `sleep`, `check`, `record` and `mark`. A command that changes the sim, such as `fly`,
  `act` or `spawn`, lands on whatever frame the game reads it in, so it can split two runs.
  Speed switches under a seed change only how fast the frames pass.
- Leave the `camera` alone, or expect a split from the step it moves on.
- Check the window you need by comparing two runs over it. A one-on-one fight has matched for its
  whole minute, and ten minutes of Escalation for the first 4.6 minutes.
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
`human_input` line in the story that never decides the verdict. From game 0.35.4 the owner's left
drag can still pan the open full map unless the run is driving the pointer (read in the code, not
run). The owner has two ways in
(`docs/REFERENCE.md`, "The owner's takeover key and panel"):

- **Taking the run over,** with the takeover key (F6 by default) or one of the panel's action
  buttons, ends it INCONCLUSIVE `owner:`, whatever passed or failed. The steps are skipped, not
  paused: run the scenario again for a verdict.
- **Looking around,** with the panel's views, moves the camera alone, and the steps go on. Your own
  `camera` and `screenshot` steps still set the view they need. A view outside the cockpit hides the
  flight HUD, as a camera step does, so a UI readback or `cam` check while the owner looks from
  outside reads what that view shows; frame a UI check right after a `camera mode=game` step if the
  owner may be watching.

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
