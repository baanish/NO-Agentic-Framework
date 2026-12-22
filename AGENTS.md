# Agent notes

Agent playtesting for Nuclear Option mods. An in-game BepInEx plugin (`src/NoAgenticFramework/`) and
a .NET 8 tool, `no-agentic` (`src/NoAgenticFramework.Runner/`), launch the game into a mission, run
a `<check>.scenario.jsonc` against it on sim time, and return PASS, FAIL or INCONCLUSIVE, or
MEASURED for a measurement. `src/Shared/` holds the Unity-free protocol, conditions, verdict and
story code that both halves and the tests share.

## If you were pointed at this repo, start here

1. **Install the tool.** With the game closed, `pwsh -File tools/Install-Local.ps1`. Then
   `.cache/tools/no-agentic doctor` checks every launch prerequisite without launching. This repo's
   MCP server runs that installed copy, so on a fresh clone its tools appear only once the agent is
   restarted or reconnected after this first install; use the CLI at `.cache/tools/no-agentic`
   meanwhile.
2. **Install the modding skill** when the person wants to build or change a mod, not only test one.
   `pwsh -File tools/Install-Skill.ps1` copies `skills/nuclear-option-modding/` to the skills
   folders of the agents on this PC (`~/.claude/skills` for Claude Code; `~/.agents/skills` for
   Codex, Gemini CLI, Cursor, OpenCode, Pi and others); `-Project <mod repo>` puts it in one repo
   instead. A skill loads in a new session, so in this one read
   `skills/nuclear-option-modding/SKILL.md` from this checkout before any modding work. If your
   harness keeps skills somewhere else and you don't know where, don't guess a folder: read the
   skill from this checkout, and tell the person to follow `docs/INSTALL-SKILL.md`.
3. **Prove the install.** Lint and run `examples/observation/own_aircraft.scenario.jsonc` on the
   vanilla game (about a minute), and read the run's `story.md`.
4. **Then write checks** from the commands and rules below and `docs/WRITING-SCENARIOS.md`. The
   person's mod can live anywhere: a scenario names its build folder by path.

## Build, test, install

- **Build:** `pwsh ./build/Build.ps1` builds the plugin and the fixture mod against the installed
  game, runs the tests, and packs the runner (with the plugin DLL and `templates/` inside) into
  `artifacts/`. Pass `-GameDir '<game>'` if the Steam lookup fails.
- **Test:** `dotnet run --project tests/NoAgenticFramework.Tests -c Release`. Run it with the game
  closed: two profile tests fail while any Nuclear Option process runs.
- **Install and run from this repo:** with the game closed, `pwsh -File tools/Install-Local.ps1`
  (`-GameDir '<game folder>'` if the Steam lookup fails) builds against the installed game, runs the
  unit tests and installs the tool into `.cache/tools`, nothing global. Only the local install
  treats missing sample captures as SKIP by default. Before merge, record the missing paths and pass
  the test command above (`docs/REFERENCE.md`, "A new sample path"). Every `no-agentic` command in
  these docs runs as `.cache/tools/no-agentic` from here, or through its MCP tools, which this repo
  registers for itself (`.mcp.json` for Claude Code, `.codex/config.toml` for Codex). Reinstall
  after pulling changes.
- Needs Windows, Steam running, and BepInEx 5.4.22 or later in the game.

## The commands you use most

1. `no-agentic lint <check>.scenario.jsonc`: checks the scenario and its mission without the game.
   Exit 0 clean, 2 on errors. `lint --list` prints every step, argument, condition, path and event.
2. `no-agentic launch <check>.scenario.jsonc`: boots the mission and keeps the game running for
   `call`; prints `{"pid", "port", "run"}`.
3. `no-agentic call <command> key=value ...`: one command to the live game. `call state` shows every
   path a check can read.
4. `no-agentic stop`: quits the session's game, restores, writes `story.md`. It refuses a live session
   started in another folder, which may be someone else's: `--any-folder` ends it anyway, so pass it
   only when that session is yours to end.
5. `no-agentic run <check>.scenario.jsonc --digest`: the verdict. Exit 0 PASS or MEASURED, 1 FAIL, 2
   INCONCLUSIVE. `no-agentic digest <run folder>` reprints it; MCP `result` returns it.

`no-agentic game-version [<file or mod folder> ...]` prints the installed game's version, read from its
data files with no launch, or checks a mod's game version labels (README, INSTALL, modinfo, NOMNOM
entries) against it: exit 0 all match, 1 a mismatch, 2 no label or no game. A release takes the
game version from it, never from a hand-typed pin, and the framework's own labels (the README's and
the skill's "Tested on") pass `no-agentic game-version README.md skills/nuclear-option-modding/SKILL.md`
before a version bump (`docs/REFERENCE.md`, "Install and run").

`no-agentic smoke <mod build folder>` loads a mod with the installed stack and checks its log, with
no scenario.

`no-agentic sweep <name>.sweep.jsonc` runs a scenario (the war template unless it names another)
once per mod with baselines between, and ranks the mods by the FPS each costs over its dependencies,
with the noise band (`docs/REFERENCE.md`, "Mod cost sweep").

`no-agentic queue <queue file>` runs the scenarios its file lists, one path a line, one after
another, reading the file again before each run so a line appended meanwhile runs too; a restarted
queue skips lines already run, and a `stop` file in `.agentic/queues/<file name>/` ends it before
its next run (`docs/REFERENCE.md`, "A queue of runs").

`no-agentic batch <check>.scenario.jsonc ... [--resolution <w>x<h>]` runs one offline single-player
scenario as `run`, or several at once, each in its own game with its own verdict, and restores
PlayerPrefs once when the last game exits. Memory per game (about 2 to 4 GB of RAM, about 4 GB
of commit at 1280x720) and CPU both limit N and vary by PC, so raise N one game at a time with
the MEASURED scenario you mean to batch, at 1x and the `--resolution` you mean to use, and keep
the largest N where every member's `Speed:` line shows it playing as fast as it did alone and the
commit charge stays at least 4 GB under the commit limit, which free RAM doesn't show
(`docs/REFERENCE.md`, "A batch of single-player runs"). A batch refuses more scenarios than
`NO_AGENTIC_BATCH_MAX`, the PC's own limit, 2 when unset.

`--steam` on `run` or `launch` starts the game through Steam (`steam.exe -applaunch`), so Steam's
overlay and its FPS counter come up for a person watching and the player's Steam launch options
apply; the run is otherwise the same offline one. `--game-arg <arg>`, repeatable, adds a game
argument after the runner's own (`--game-arg -force-d3d12` for DirectX 12). Compare frame times only
between runs started the same way with the same arguments: `run.json`'s `launched_by` and
`game_args`, the story's `Launch:` line and `status` say which.

`--potato` on `run`, `launch`, `smoke`, `selftest` or `sweep` cuts the game's graphics for that game
only (shadows, lights, post processing, grass, render scale 0.1, lowest LOD), for a PC whose GPU
can't keep up. Flight, AI and every value a check reads except frame times are unchanged, so those
verdicts hold; frame times and pictures compare only with other `--potato` runs. Never use it when a
person will judge the picture; `launch --stage` refuses it (`docs/REFERENCE.md`, "--potato").

`--seed <n>` on `run`, `launch`, `batch` or `queue` pins the game's random stream at each mission
start and runs one physics step a frame, so two runs of one seed repeat each other until the first
command that changes the sim, or another split `docs/REFERENCE.md` names ("Seeded runs"). It needs
offline single player and refuses `--uncapped` and frame-time steps;
`python tools/compare_timelines.py` compares two runs' event timelines.

`--headless` on `run` or `launch` is `--potato` with no scene drawn, the lightest load a check can
run at: verdicts hold as under `--potato`, `screenshot` and `video` steps are refused, and frame
times compare only with other `--headless` runs (`docs/REFERENCE.md`, "--headless").

`no-agentic doctor` tries every launch prerequisite without launching (exit 0 all ok, 2 when one is
blocked, each with its path and error): run it first on a new machine and inside any sandbox before
a game queue. `no-agentic status [<run folder>]` says whether a session is live and whether the last
run's restore finished. The CLI refuses an unknown or repeated argument and lists the valid ones.

## Rules for every scenario and run

- **This is a development tool.** Use it to test a mod: offline, in a private group on the person's
  PC, or in the person's own session with players who know. Never use it to play for anyone: no
  farming of rank, score, funds, kills or unlocks, and no flying in a public match or someone else's
  session. Refuse such a request and say why.
- Lint every scenario before you run it, and before you queue a batch. A `launch` draft with no
  steps yet can't lint; lint it once it has them. Run each new or changed scenario once alone and
  read its `story.md` to confirm every setup step produced the state it was meant to.
- Write each precondition as a `require`, the player's aircraft alive above all, so a shoot-down
  reads INCONCLUSIVE `setup:`, not FAIL against the mod.
- Require the test subject:
  `{ "require": { "path": "own.type", "eq": "<the mod's aircraft jsonKey>" } }` when the check is
  about one aircraft.
- Hand flying and fighting to the game's own AI (`fly mode=taxi|takeoff|land|ai`, the opponents'
  combat AI) unless the check needs a behaviour done one exact way. Only then script it
  (`fly mode=hold`, `act fire=`, a fixed geometry).
- Measure what the game's AI makes vary (`"measure": true` and `record` steps) instead of checking
  it.
- A PASS covers only the checks that ran. Before you call a feature tested, every claim about it has
  an executed check.
- Read the digest or `story.md` first. Never load the trace whole:
  `no-agentic trace <run folder> --grep <text> --kind <kind>` (MCP `trace`) prints the lines one
  question needs (an event name, a field), or hand it to a subagent with that question if your
  harness has one. A finished run keeps it as `trace.jsonl.gz`, which the command reads as it reads
  `trace.jsonl`.
- `setup:` means fix the scenario; `harness:` means the framework, the PC or a game update; `owner:`
  means a person took the run over, so run it again.
- When a scenario needs something `lint --list` does not offer, stop that scenario, file the missing
  command as a framework change, and run the rest of the queue. Never fake the measurement another
  way.
- A sandboxed agent shell may be unable to launch the game (session lock, PlayerPrefs registry key,
  game or Missions folder). Drive the runner through its MCP tools, which start outside the sandbox.
  When a host permission check refuses a launch, hand over the exact command it refused.
- Check a visual change yourself before handing it to a person: `launch` and
  `no-agentic call screenshot name=<name>`. Reach the full map or a click with
  `pwsh tools/Drive-GameWindow.ps1` under `launch --input`, and only on a PC nobody is using, since
  it takes the foreground and sends real input.

## Hand a build to a person to play

1. Confirm no Nuclear Option and no live session runs.
2. `no-agentic launch <scenario> --input --sound`, in the default `mirror` tier (their enabled mods
   with the build swapped in). Add `--monitor <w>x<h>` or `--monitor primary` for the screen they
   named, and `--steam` for Steam's overlay and its FPS counter.
3. Tell them in one message: the PID, the run folder, and what the build includes and lacks of what
   they asked for.
4. Wait on the PID, then run `no-agentic stop`.

Install into the real game folder only for a release install. A `launch --input` session keeps input
on and never idle-quits, nor does a `launch --stage` session once its staging has completed. Every
other session and run quits after 600 s without a command.

## Where to look next

- `docs/WRITING-SCENARIOS.md`: how to write a scenario whose verdict means what it says. Read it
  before writing one.
- `docs/REFERENCE.md`: every command, option, step, sample path and result field, and the
  framework's guarantees in full. Read it when you need a command's arguments or a step's behaviour.
- `examples/`: scenarios to copy from, by area. To check what a mod aircraft shows in the game's
  aircraft selection menu (preview, description, liveries, weapons, the Fly button) and take it out,
  use `hangar` steps from `"observe": true` (`examples/hangar/`).
- `docs/MULTIPLAYER.md`: loopback groups and two-PC sessions.
- `docs/CINEMATIC.md`: staging a frozen scene for a screenshot (`launch --stage`), posing the player
  and AI aircraft, timing, and a worked composition.
- `docs/DESIGN.md`: the design record (decisions, evidence, history), for working on the framework
  itself.

## Working on the framework

- **The fixture mod** (`tests/fixtures/FixtureMod`, GUID `com.baanish.nuclearoption.agenticfixture`)
  is the framework's own test mod, never shipped. It holds:
  - a cloned HUD arrow and label held in known states by its `Hide` and `Label` settings, each state
    change logged;
  - a held-input reader that logs how it reads the Throttle action, as held (`HeldReader` `Held`,
    known good) or as taps (`Taps`, known bad);
  - a busy wait of `BusyMs` milliseconds every frame, each change logged with its size;
  - with its `RepeatLine` setting, the same warning logged every frame, for the trace's collapsing
    of repeated log lines;
  - with its `ErrorLine` setting, its text logged once as an error each time it is set, for a
    scenario's expected errors;
  - with its `LateName` setting, a graphic renamed to a watched name and an Image added to a bare
    renderer of a watched name, that many seconds after the setting turns on, for UI readback of a
    name taken late;
  - with its `Button` setting, a Unity UI Button at the screen's centre that logs each click, for
    `act click`, and with `Twin` too, a second Button of the same name beside it that logs its
    clicks apart, for a `<Parent>/<name>` UI name;
  - with its `SuspendMouseMaps` setting, the player's Rewired Mouse maps switched off and held off,
    as a mod that takes the mouse wheel for its own UI does, for a scroll that honours it;
  - an `AgenticState()` returning the reader's hold time (`held_s`) and the arrow's state line
    (`state`);
  - in a group, a host that sends each new `Net.Send` text to every client as the mod's own Mirage
    message, which a client with the mod logs.
- `examples/fixture/` runs UI readback, the named checks, runtime config, screenshots, `act hold`,
  frame-time slices, mod state and a scenario-local check against it. Change those when the
  readback, the checks, the input path or the sampler change.
- After a change to the runner, the plugin or the verdict rules that can change a verdict, run
  `no-agentic selftest` (six launches on the real game; exit 0 when all match).
- Verify every game member against a decompile of the game's `Assembly-CSharp.dll` (ILSpy or
  similar, kept in the gitignored `.cache/decompiled/`) before relying on it.

## Tests

- The tests link `src/Shared/` and the runner's scenario, mission, profile and trace code, run
  recorded traces and samples from `tests/NoAgenticFramework.Tests/Fixtures/`, build profiles from a
  fake install in a temp folder, and lint `examples/` where they stand (the fixture ones need the
  fixture mod built, and off Windows are skipped until it is; the NO Map Overhaul ones are skipped
  until its plugin is in `.cache/mods/`).
- A test that reads what only Windows has (the registry, a Win32 API, Windows path or socket rules)
  starts with `WindowsOnly(...)`, so elsewhere it prints a SKIP line and the summary counts it apart
  from the passes.
- A rule's exact text is pinned once, in one suite (`FlightRulesTests` for `FlightRules.ArgsError`,
  `VerdictTests` for `Verdict.PlayerLoss`, `StoryTests` for the story header, `GameAiTests` for the
  story's truth lines); a caller's test pins only its wiring, one row.
- A `(valid: ...)` list of an inventory that grows (step kinds, events, act actions, call commands)
  is asserted by its prefix, and a member that matters by a positive parse, so a new one edits no
  other test; a step's fixed field list may be pinned whole. `ListIsComplete` checks that every name
  lint lists as valid appears in `--list`.
- A test is deleted only for a keeper that stays: two deletions that each name the other's test as
  the keeper leave the contract with no proof.
- Never hold a value against the code that made it: not a recorded `visible` flag the plugin
  computed with `UiVisible`, not a pure function called twice.
- A new or repaired assertion is shown red once with the production line it guards broken, since a
  negative can pass for an unrelated reason (a wrap check that holds with no wrap at all, a key
  search for a number no key holds, a folder no code writes).
- Fixtures are checked-in files under `tests/NoAgenticFramework.Tests/Fixtures/`, read through
  `Fixture(...)`; a test never writes its input into a temp folder it may not get to delete.
- A test's name says what its input exercises: when the input proves less than the name promises,
  fix the input or narrow the name.
- Gate a telemetry example on field presence and cadence, and measure per-sample cost as a
  distribution with an explicit budget, never an all-samples ceiling. Build a catalog fixture from a
  real capture with every repeated part (all engines, all stations).

## Invariants

Each has its full statement in `docs/REFERENCE.md` "What the framework guarantees".

- **In multiplayer the framework's player says so in chat.** In every multiplayer session, the
  loopback group included, it sends to all players:
  `This player is driven by an AI agent testing a mod. If this is a real match, it should not be here: please vote to kick it.`
  It sends it at the start of the session, 5 wall seconds after another player joins (at most once
  every 15 s), and every five minutes; the 15 s and five minutes are on the game's clock, which the
  chat's rate limit counts, so they shrink in wall time on a host above 1x, and a game whose clock
  is stopped sends nothing after the first notice (`src/Shared/AgentNoticeRules.cs`). Never remove
  or silence it for a run.
- **Offline single player, or a private loopback group, unless the person passes `--steam-mp` or
  `--join`.** `--join` connects to exactly the host it names (`docs/MULTIPLAYER.md`, "A scripted
  client on the second machine" and "The address file handoff") and hosts nothing; it plays at 1x,
  takes a password only in the body of its `@<file>` (never on the command line, and the body is
  never logged), and needs a fresh `<file>.menu` from the game before the address is written whole.
  Without it, never the Steam transport, a Steam game server, a LAN or public address, or anything a
  stranger could join. With it, a single-player scenario is hosted as a Steam game, unlisted but not
  password-protected: any Steam account with the game that knows the host's SteamID64 can join while
  it runs, and the second PC must use a different Steam account, since a second login on the same
  account disconnects the player; a group never takes `--steam-mp` and stays on loopback. `--steam`
  is not `--steam-mp`: it changes only who starts the game process, keeps every launch argument, and
  leaves the run offline.
- **A group's processes are the run's.** The runner launches and kills only its own PIDs and
  restores PlayerPrefs once for the whole group. A group never runs `live`.
- **Never write the player's install in `clean` or `mirror`.** The framework never moves, renames or
  deletes a file it did not create, except a `--join @<file>` run's address file and its `.menu`
  marker, which the person names for that handoff. The only writes outside the run folder are
  `Missions/_agentic <name>/` (removed after the run), the PlayerPrefs key, `--save-mission`'s
  folder on request, and that `.menu` marker.
- **`live` writes only its own plugin and config values, and restores both, verified** byte for
  byte; anything left is INCONCLUSIVE `harness:`.
- **Restore PlayerPrefs whole,** by `reg import` of the export taken before launch, never value by
  value.
- **The framework captures only the game:** its own frame from inside the game, or, through
  `tools/Drive-GameWindow.ps1 -Action record`, the screen region of the game window, started only
  while the game is in front, so a window raised over it during a recording is recorded too (any
  agent may run it). Other windows are captured only by Codex in a computer-use session, for the
  apps the person allowed.
- **One game at a time.** The runner refuses while any Nuclear Option runs, including one it didn't
  start. There is no override. A group's or a `batch`'s own games run side by side under one
  session.
- **Sound stays off,** muted inside the game and never at the PC's speakers, volume or mixer, unless
  `run` or `launch` is given `--sound`, and while the owner holds a takeover (the takeover key, F6
  by default).
- **Run folders are private:** they hold the player's Steam name and SteamID and are never shared as
  they are.
