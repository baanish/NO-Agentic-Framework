# Testing a mod in game

Covers proving a mod works in the running game with NO-Agentic-Framework, checking what the player
sees, keeping tests honest, and handing a build to the user to play. Read it before the first
in-game check, before you write or trust any test, and before you hand anything over.

The framework's own docs hold every command and option; this file says when to use them. Start with
[AGENTS.md](https://github.com/baanish/NO-Agentic-Framework/blob/main/AGENTS.md) at the framework
repo root (the commands used most and the rules for every scenario); every command and option is in
[docs/REFERENCE.md](https://github.com/baanish/NO-Agentic-Framework/blob/main/docs/REFERENCE.md).
Writing a scenario whose verdict means what it says:
[docs/WRITING-SCENARIOS.md](https://github.com/baanish/NO-Agentic-Framework/blob/main/docs/WRITING-SCENARIOS.md).
Install: [setup.md](setup.md#install-no-agentic-framework).

`no-agentic` in this file is the tool `tools/Install-Local.ps1` puts in the framework checkout, not
a command on the PATH: run it as `.cache/tools/no-agentic` from the checkout's root, giving the full
path to the scenario in the mod's repo, or use the checkout's MCP tools. A bare `no-agentic` from
the mod's repo works only after the global install in the framework's `README.md`.

The framework tests mods. It never plays for the user, and never flies in a public match (principle
11 in [SKILL.md](../SKILL.md)).

## The loop

1. Build the mod and run its unit tests. Unit tests cover pure logic only: Harmony installing under
   the game's Mono, rendering, input and multiplayer delivery each need the real game.
2. Write a scenario for the behaviour, in the mod's repo under `tests/agentic/`. Copy the nearest
   file in the framework's `examples/`.
3. Lint it with `no-agentic lint`. Keep `no-agentic lint --list` open while writing: it lists every
   step, condition, sample path and event.
4. When you don't know a name, path or geometry, `no-agentic launch` the scenario, poke the live
   game with `no-agentic call` (`state`, `ui`, `catalog`, `spawn`, `fly`, `act`), then
   `no-agentic stop`.
5. `no-agentic run <scenario> --digest`. The default tier mirrors the user's installed mods with
   your build swapped in, so a test build needs no install.
6. Read the digest, then the run's `story.md`. Never load the trace whole: when one fact is
   missing, `no-agentic trace <run folder> --grep <text> --kind <kind>` prints the matching lines only
   (an event name, a field), or hand it to a subagent with one question if your harness has one.
7. Record each in-game check in the mod's `docs/TESTING.md`
   ([release.md](release.md#install-and-test-loop)).

Once each new or changed scenario has run alone and you have checked its `story.md`, run the
ready offline single-player checks together by default:
`no-agentic batch <scenario> <scenario> ... --realtime`. Before each batch, check that no Nuclear
Option process or other game is running, including games Steam reports. Keep `selftest` and multiplayer
groups separate as usual.

Run `live` scenarios and checks with `perf`, `slices`, `time` or `freeze` steps one at a time.
Do the same for checks that need another speed or can't finish within their timeout at 1x.
Keep their intended speed: `--realtime` overrides a scenario's `speed` but not its `time` steps.

A batch refuses more games than `NO_AGENTIC_BATCH_MAX`, 2 when unset. Before you raise it for good,
raise it in one shell (`$env:NO_AGENTIC_BATCH_MAX = 3`) and measure how many the PC runs at full
speed, as
[docs/REFERENCE.md](https://github.com/baanish/NO-Agentic-Framework/blob/main/docs/REFERENCE.md#a-batch-of-single-player-runs)
describes, and measure again for heavier missions, mods, flags or resolutions.

For checks that must run one at a time, put the paths in a fresh `.queue` file, one per line. Run
`no-agentic doctor` and `no-agentic lint checks.queue`, then
`no-agentic queue checks.queue --stop-on-failure --receipt`. It ends at the first failure and prints
one short report. Use a fresh name for each build so earlier results cannot count. What it leaves to
you, such as confirming the restore after a failure or ending it early, is in
[docs/REFERENCE.md](https://github.com/baanish/NO-Agentic-Framework/blob/main/docs/REFERENCE.md#a-queue-of-runs).
If the shell can't wait for the whole queue, use MCP `queue` (`stop_on_failure=true`,
`receipt=true`) and `result` from the start: MCP can't retrieve a queue started in the shell.

One session at a time, unless every run passes `--share`: the framework refuses to start while any
Nuclear Option process runs. When a run is refused over an earlier session, read `no-agentic status`: a live game is someone playing, so wait
or ask; a session whose game has exited is recovered by the next `no-agentic` command, so run it and
report what it restored. When a scenario needs something `lint --list` does not offer, follow
`AGENTS.md`.

A sandboxed agent shell can be refused the game (`UnauthorizedAccessException` on `session.lock`, or
the PlayerPrefs registry key, the Missions folder or the game folder denied). `no-agentic doctor`
names what is blocked. An ssh shell can't launch the game either: it runs in Windows session 0, with
no desktop for the game's window. From ssh, start the runner through a scheduled task that runs as
the signed-in user with an interactive logon. Drive the runs through the framework's MCP tools,
which run outside the sandbox
([AGENTS.md](https://github.com/baanish/NO-Agentic-Framework/blob/main/AGENTS.md)).

## Report a queue

Run a queue with `--receipt` (`no-agentic queue checks.queue --receipt`, MCP `receipt=true`)
to get its result as one short report: counts by verdict, any stop reason, and
the first failure with its actual value. Return the receipt and link the evidence instead of
copying the full summary or each run's verdict into the reply.
Decide the pass criteria before the queue runs, then judge the receipt against them. When a
decision needs more evidence, follow its paths to `summary.md` or to the failing step in
`verdict.json`.

Whoever runs the queue can judge it too. Or hand the routine running to a less expensive runner,
ask it for only the receipt, and judge that against the criteria you set beforehand.

## Test what the change touches

- Run the builds, checks and game runs the diff can affect, and no others.
- A fix ships without a new check that guards against the same bug. This overrides any general
  workflow step that asks for a new test proving each fix. Add one only when the bug has already
  come back once, or when an ordinary edit could cause it and players wouldn't notice until release.
- Roll forward. When something slips through, the next change fixes it.
- A review bot liking a check, or asking for one, is no reason to add it.
- General advice to pin a heuristic's output values with characterization tests (defend the estimate
  as a contract) doesn't apply to mods. Don't pin a heuristic's output values. A check still asserts
  what the mod must show.
- These rules cover mods. The framework's own unit tests are exempt. They run in seconds without the
  game, and a framework regression silently changes every mod's verdict, a bug players wouldn't
  notice. A framework change still runs only the in-game checks its diff can affect.

## Check a named truck or ship

Read `truth.units.<name>` for attitude and hold, not `contacts`, which follows the player's
tracks. On the host, `stations.0.loaded` and `stations.0.total` there distinguish rounds in the
first station from deliveries still loading. Compare a truck's `stationary` with the mod's own
deployment state from `AgenticState()`. For a ship, check `ship_ai_state` on the host.

## Test a long-range weapon or a shot at a distant ship

When a check fires at a target the player's own sensors may not reach, such as a ship 30 or 55 km
out, hold a contact on it with a `track` step: nothing can target a unit that isn't a contact. Name
the unit, after its spawn if the scenario spawns it, and require the contact before
`{ "act": { "target": "S1" } }`:

```jsonc
{ "track": { "unit": "S1" } },
{ "require": { "path": "contacts.S1.live", "eq": true }, "within": 5, "label": "the player's side tracks S1" },
```

The track holds until `{ "track": { "release": "S1" } }`, the unit's loss or a restart. Release it
only when the check is about losing the target. Leave the step out when the check is whether a
sensor finds the target, since `track` supplies the contact itself.

Copy
[long_range_ship_track.scenario.jsonc](https://github.com/baanish/NO-Agentic-Framework/blob/main/examples/actions/long_range_ship_track.scenario.jsonc)
and the `anti_ship_loadout.mission.json` beside it: it fires an anti-ship missile at a ship 55 km
out. What the step refuses, and what a release does, is in
[docs/REFERENCE.md](https://github.com/baanish/NO-Agentic-Framework/blob/main/docs/REFERENCE.md#act-spawn-respawn-and-restart).

## Keep tests honest

- Before a test controller, logger, analysis script or new gate judges more than one run, validate
  it once: run it on the unchanged baseline and on a deliberately broken case. It must pass the
  first and fail the second, under the condition it will judge (the same altitude, the same time
  scale, a logger through the aircraft's death).
- Check that each test tests what its name says. When its input proves less than the name promises,
  fix the input or narrow the name.
- Set tolerances above the measured run-to-run spread of the quantity, never tighter.
- `no-agentic run` plays at 4x. Run a timing, handling or final check with `--realtime`, and state
  the speed beside every number you report
  ([docs/WRITING-SCENARIOS.md](https://github.com/baanish/NO-Agentic-Framework/blob/main/docs/WRITING-SCENARIOS.md),
  "Play at 4x").
- A check starts in the aircraft the mission places, which never shows the aircraft selection menu.
  For anything a player picks there (a new aircraft, a livery, a weapon on a pylon), start with no
  aircraft and drive the menu with `hangar` steps
  ([docs/WRITING-SCENARIOS.md](https://github.com/baanish/NO-Agentic-Framework/blob/main/docs/WRITING-SCENARIOS.md),
  "Check an aircraft in the aircraft selection menu, and take it out").
- A PASS covers only the checks it ran. A flight circuit that passes says nothing about the HUD, the
  art, the handling or ejection. Claim only what was checked.
- When the baseline already fails a gate, record it, then fix the code or the test, or defer it
  ([working-with-the-user.md](working-with-the-user.md#report-what-you-observed)).
- When a code reading gives a limit (a launch boundary, a range), treat it as a hypothesis until a
  run shows it.
- Record an automated run as an automated check, apart from a person's flight or multiplayer check.
  It adds evidence; it never replaces the user's check of a behaviour change.

## Check what the player sees

- Before handing over an art pass, a fitting, a UI change or a build, inspect each changed part
  alone and at every junction, close up, from the side, top, underside and front quarter, and from
  the in-game views players use (cockpit, chase camera, open bays, the map at the zoom players use),
  with final materials.
- Check in game what it does too: attachments follow their surface, every gauge and indicator state
  shows, the destroyed state looks like a stock jet's.
- List each defect, fix it, and look again in the same view that showed it. Hand over only when the
  list is empty, or with the open items stated.
- The user judges the final look and feel; you find the defects first.
- When a change has something the user must judge by eye, show each changed state at the point you
  judge it ready for human review, not after every push. A change with nothing to look at, such as
  engine performance numbers or logic, needs no screenshot. Show the images inline where the user
  reads, at full resolution, from several in-game angles, with before and after and the matching
  stock view, and confirm the image displays. A local file path is not delivery.
- Freeze time before you set up a screenshot, or the aircraft flies on while you open a menu, move
  the camera or place the cursor. A `{ "freeze": {} }` step stops it, the setup and the `screenshot`
  steps follow, and `{ "unfreeze": {} }` puts the speed back; lint refuses a freeze with no
  unfreeze. In a launch session, run `no-agentic call freeze` and `no-agentic call unfreeze`. While
  frozen a wait's `hold` counts wall seconds, so hold 3 after a `camera` step.
- When a setting's look in the F1 settings menu (Configuration Manager) is up for review, show it
  with a `config_menu` step: `{ "config_menu": { "show": true, "search": "<the mod's GUID>" } }`
  opens it at the mod's section, a `screenshot` step takes it, and
  `{ "config_menu": { "show": false } }` closes it. No helper plugin and no key press.
- Framework sessions are silent. They mute the game, never the PC. For a sound check a person should
  hear, add `--sound` to `run` or `launch`.
- Tools: a scenario's `camera`, `screenshot` and `video` steps, its `input` steps for a mod's
  hotkeys, pointer, drags and typed text, and `tools/Drive-GameWindow.ps1` under `launch --input`
  for the full map, map clicks and clips (`AGENTS.md`), only on a PC nobody is using, since it takes
  the foreground and sends real input. Take stills with `no-agentic call screenshot name=<name>`:
  the script's screen capture clips to white on a display with Windows HDR on. Shoot at the
  resolutions players use.
- To check a map feature, frame it on the ground, not in the air (the map follows a moving jet):
  start from the `runway_start` template with `MapKey.Path` set to one of the map's keys
  (`Terrain_naval` is Ignus; `docs/REFERENCE.md`, "Lint", lists them), the jet on the field at
  runway height plus 3.75 m, and give the airbase to the player's faction by its `UniqueName` from the asset data (Feldspar is "City Airport"). Zoom centres on the
  map, so pan with a left `input` drag (from 0.35.4; `Drive-GameWindow.ps1 -Action drag` on an older
  game). `call input` returns before the drag ends, so wait for its `input_up` event, then
  `call screenshot name=<name>`, and once the run's `shots/<name>.png` is written, crop it at native
  resolution. Use a `--resolution` that fits the monitor running the game and keeps the map text
  readable. At 1600x900, size-8 map text is unreadable. Unity can clamp an oversized
  request even when the window is minimized, so check the PNG's actual dimensions before cropping.

## Hand a build to the user to play

Follow "Hand a build to a person to play" in the framework's
[AGENTS.md](https://github.com/baanish/NO-Agentic-Framework/blob/main/AGENTS.md#hand-a-build-to-a-person-to-play):
the launch command, what to tell the user, and the `stop` after they close the game. A
`launch --input` session stays up until then, so it needs no keepalive calls.

Hand over the newest build that passes its automated checks, and list its open defects in the
message. Never keep the user on an older build behind a gate of your own.

Install into the real game folder only for a release install
([release.md](release.md#install-and-test-loop)). Two PCs:
[multiplayer.md](multiplayer.md#testing-multiplayer).

## When the framework can't run here

NO-Agentic-Framework needs Windows. On Linux, a Steam Deck or the game under Proton, no build gets
proven in game on that machine, so principles 7 and 8 can't be met there. Do this instead.

1. Run the offline checks the change touches: the build and its unit tests, the editor and asset
   checks, `export_query.py` against the asset export, `nobp_manifest.py diff` against a working mod
   of the same kind, and a decompile `file:line` for each game fact. Both scripts are plain Python
   and run on Linux.
2. Read the user's `Player.log` and `BepInEx/LogOutput.log` from their last session
   ([game.md](game.md#logs-and-diagnosis) has the Proton path).
3. Say what didn't run. Write "not flown" or "not run in game" beside each change in every report
   and release note until a person's check of it is recorded. Never word an offline check as an
   in-game result.
4. Hand the user a test card, and record their answer as a person's check in the mod's
   `docs/TESTING.md` only when the hashes they send back match the build
   ([release.md](release.md#install-and-test-loop)).

```text
Build: <mod> <version>, SHA-256 of each DLL and bundle it ships. Not run in game.
1. <What to fly or click: the mission, the aircraft, each action in order.>
2. <What to look for: each change as the player sees it.>
Send back: the SHA-256 of each installed DLL and bundle, Player.log and
BepInEx/LogOutput.log copied before the next launch, a screenshot of <the view>,
and one line per step on what you saw. Remove server passwords and Steam names
from the logs first: Player.log echoes launch arguments.
```
