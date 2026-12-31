# Reference

Every command, option, step and sample path `no-agentic` offers, and what the framework guarantees.
`AGENTS.md` is the entry; `docs/WRITING-SCENARIOS.md` is the how-to for a scenario whose verdict
means what it says; `no-agentic lint --list` is the authoritative list of step kinds, arguments,
conditions, paths and events. Every `no-agentic` below runs as `.cache/tools/no-agentic` from this
repo after `pwsh -File tools/Install-Local.ps1`.

## Install and run

Relative `-GameDir` and recording `-Out` paths start at the current PowerShell location. On Windows,
give the runner drive paths like `--root C:/runs`, not `--root /c/runs`.

- `pwsh -File tools/Install-Local.ps1` (game closed) builds against the installed game, runs the
  unit tests and installs the tool into `.cache/tools`, nothing global. Pass
  `-GameDir '<game folder>'` if the Steam lookup fails.
- Reinstall with the same script after pulling changes. A connected MCP server may keep running on
  the copy it started with; new processes get the new build.
- Requirements: Windows, Steam running, and BepInEx 5.4.22 or later in the game. The tool finds the
  game in any Steam library, else at `--game-dir <dir>` or `NUCLEAR_OPTION_DIR`. On another OS only
  `lint` (without `--save-mission`), `digest` and `mcp` run; every other command exits 2 with
  `no-agentic <command> needs Windows` before it writes anything.
- Scenarios point at the mod's build folder by path, wherever the mod's repo lives.
- Run folders land in `.agentic/runs/` under the current directory. The runner refuses a run folder
  inside the game install or inside a plugins entry.
- Global install, the alternative: after `pwsh ./build/Build.ps1`,
  `dotnet tool install -g NoAgenticFramework.Runner --version 0.8.0 --add-source artifacts` puts
  `no-agentic` on the PATH for use from a mod's own repo root, with run folders under it. Uninstall
  first to replace the same version.
- In place, with nothing installed, once `pwsh ./build/Build.ps1` has built the plugin:
  `dotnet run --project src/NoAgenticFramework.Runner -c Release --no-build -- smoke <mod build folder>`.
- The CLI refuses an unknown command, an unknown or repeated flag, and a flag missing its value, and
  lists the valid arguments for that command (`realtime=true` once ran silently at 4x).
- `no-agentic doctor [--game-dir <dir>]` (MCP `doctor`) tries each thing a launch needs without
  launching: the session lock under `%LOCALAPPDATA%\no-agentic`, the PlayerPrefs key (every value
  read, and the key opened for writing with nothing written), the game folder and its BepInEx version
  and Doorstop config, the right to add a folder to the Missions folder (asked of Windows with no
  folder added; while Missions is missing, asked for the nearest folder above it, where a launch
  creates it), no Nuclear Option already running, whether BepInEx has run once (its `config` folder,
  which only `live` needs; missing reads ok with that note), Steam running, and the game build id
  from Steam's `appmanifest_2168680.acf` two folders above the game folder (a copy of the game
  outside a Steam library has none, which reads ok with the note that its runs record the build hash
  only, or neither when its `build-hash.txt` is missing or empty; a manifest there that can't be
  read or has no build id is blocked). Each prints `ok` or `blocked` with its path and error; exit 0
  when all are ok, 2 otherwise. Run it before handing a game queue to a sandboxed agent.
- `no-agentic game-version [<file or mod folder> ...] [--game-dir <dir>]` reads the installed
  game's version from its data files, with no launch and no session. The version is the main menu's
  "Early Access Version" text, the `m_Text` of the `VersionNumber` UI Text in the main menu scene,
  which no game code writes, stored in a scene file (`level0` up to 0.34.6, `level1` from 0.35, so
  every `NuclearOption_Data/level<n>` is searched). It must share its release with
  `Application.version`, which Unity stores in `NuclearOption_Data/globalgamemanagers` (the game's
  log and Steam lobbies use it). A version has two numbers or three, as the game names itself
  (0.34.6, then 0.35). A hotfix can leave `Application.version` behind the menu in its patch level
  (0.35 against the menu's 0.35.1), and then the menu's version is the one printed; two that differ
  in more than the patch level exit 2 naming both, as do no install, and a file with no version or
  two. With no path it prints the version alone, one line on stdout with every error on stderr, for
  a release script or template to take: `$game = no-agentic game-version`. With paths it checks
  every game version label in them against it, one line each (`ok` or `MISMATCH`, file and line),
  then a summary; exit 0 when all match, 1 on a mismatch, 2 when no label is found. A label is a
  `gameVersion` key (a modinfo field, a NOMNOM manifest entry, a PowerShell hashtable), "Nuclear
  Option 0.35" or "game version 0.34.6", with two numbers or three. A label naming a version after
  the installed one ("expect Nuclear Option 0.36 to break it") names a game still to come and is no
  label, nor is a template's `{{GAME_VERSION}}`. A file is read whole; a mod
  folder is searched for its README and INSTALL files and its `.json` and `.jsonc` files, skipping
  hidden folders, folder links, and `bin`, `obj`, `node_modules`, `Library`, `Temp` and `Logs` in
  any case. A label's value may sit on the line after its key. Name a changelog or a script as a
  file, since history and test fixtures name old versions on purpose. A mod's release script runs
  it with its own labels and stops on a nonzero exit:
  `no-agentic game-version README.md docs/INSTALL.md packaging/NOMNOM-MANIFEST.template.json`.
- `no-agentic status [<run folder>]` (MCP `status`, optional `folder`) reads the session file and
  the latest or named run folder without recovering anything: whether a session is live, its PID,
  run folder, kind, tier and input, the launch arguments, each game's PID with its launch and exit
  times (`games`), whether a restore is pending or completed, and the runner's own identity. The
  session file is one per Windows user, whichever install wrote it, so `status` from any copy of the
  runner sees a game another copy started. With no folder it reports the open session's run; with no
  session open, the run of the session that ended last (`last.json` beside the session file), from
  any install; and only before any session has ended under a runner that writes `last.json`, the
  newest folder in `.agentic/runs/` under the current directory. `command` is the command that
  started the session (`run`, `launch`, `queue`, `batch`, `smoke` or `selftest`),
  `command_folder` the queue or batch folder it runs in (null for a command on its own), and
  `session_runner` the path of the runner that started it; all three are null for a run another
  session owns, or one started by a runner from before they were recorded. A queue opens a
  session for each run, so between its runs `live` is false and `status` names the run that just
  ended, with the queue's `command` and `command_folder`. A batch's session is the batch
  folder (`run`), live while any member's game runs; each member's run folder is inside it. A
  session other than the named run's is reported in `other_session` with the same fields.
- `no-agentic version` (or `--version`) prints one line: the runner's version, its bundled plugin's
  version and the commit it was built from, the last when the build knows it
  (`no-agentic 0.2.0, plugin 0.2.0, commit <sha>`). It runs anywhere. The MCP server reports the
  same version and commit.
- `no-agentic prune [--root <dir>] [--older-than <days>] [--media|--all] [--apply]` frees disk space
  taken by old run folders, on any OS. Without `--apply` it only prints its plan: how many run
  folders are at least `--older-than` days old (7 by default, counted from its `run.json`'s last
  write), then each of them with something to free or kept whole, with its age, size, verdict and
  what removing its bulk frees, then the total. A run folder is a folder holding `run.json`; prune
  looks for them under the root (`.agentic/runs/` under the current directory unless `--root` names
  another, such as a mod repo's, or one run folder), through folders that are not run folders, such
  as a batch's, and never through a junction or symbolic link. Nothing else under the root is
  touched. By default it removes each selected run's `profile/` copy and raw `videos/*.rgb` frames,
  in the run and in each `peers/<name>/`, except a `profile/` whose `LogOutput.log` was never copied
  beside the run, and keeps `run.json`, `verdict.json`, `story.md`, the logs, the trace
  (`trace.jsonl` or `trace.jsonl.gz`), videos and screenshots; `--media` also removes `videos/*.mp4`
  and `shots/*.png`; `--all` removes whole run folders. The session's run (`status`), live or
  waiting for its restore, is kept whole, as is every member of a session's batch; `--apply` holds
  the session lock while it reads the session and plans, so a run starting then is either seen or
  not yet on disk, and it refuses while a scripted run, or a launch until its game is ready, holds
  the lock. Exit 0 when the plan printed or every path was deleted, 2 on a bad argument, an
  unreadable session marker or run folder, a held session lock or a path it could not delete, each
  listed.

### Tiers

A scenario's `"mods"` picks what loads beside its plugins entries.

| Tier | Loads |
| --- | --- |
| `mirror` (default) | The installed mod stack, with each build swapped in for its installed copy. |
| `clean` | The framework and the scenario's builds alone. |
| `live` | A last resort, after `mirror`, for debugging in the real game folder. The real install as it is: after a mod's own install script, a NOMM (Nuclear Option Mod Manager) install, a release. |

`clean` and `mirror` both use the PC's saved HUD units, or metric if none are saved. On `run`,
`launch`, `batch` and `queue`, `--units imperial|metric` (MCP `units`) overrides them for that run
only. `run.json` and the story header report the HUD units at mission start. Logs, samples and
assertions stay in SI.

### Plugins entries

- A build folder, or a path to a DLL in it. Lint requires that DLL to exist. The runner copies the
  whole folder either way.
- `installed:<id>`: a plugin folder in the install's `BepInEx/plugins`, then `disabledPlugins`, by
  its NOMM `meta.json` id where it has one, else its name. Lint lists the ids it can see when one is
  wrong, and refuses a folder holding no plugin (a content addon).
- A build or installed folder that holds its own copy of `NoAgenticFramework.dll`, at any depth, is
  refused by lint and before launch, naming the file: with two copies in the game, the mod can talk
  to the idle one with no error. Reference the framework with `Private="false"`, so the build doesn't
  copy it, and delete the copy. In `mirror`, an installed plugin that no entry names is loaded
  without its copy, and the runner prints which file the framework replaced: the player can't
  rebuild that mod, and it isn't the one under test. `live` loads such a mod as it is, copy included.
- For a build or installed folder, the ready gate checks that every plugin GUID declared in it
  loaded from that folder's copy for the run. A copy loaded elsewhere, a process filter that
  excludes the game or a missing dependency makes the run INCONCLUSIVE `setup:`. Any other load
  failure makes it FAIL, even if a sibling loaded.
- BepInEx checks dependencies only for the newest eligible version of each GUID across all folders.
  Its errors name the plugin and version, not the GUID. If two missing GUIDs under test share a name
  and version, one dependency error cannot explain both, so the run fails. If a matching error could
  instead belong to a plugin outside the test, the result is INCONCLUSIVE `setup:`.
- `content:<file> host=<guid> keys=<jsonKey>[,...]`: a content addon with no plugin of its own, such
  as a Blueprinter `.nobp`, copied under the profile's plugins. In `mirror` it replaces the
  installed copy of the same addon, matched by file name without its version. Its ready gate needs
  the host loaded and `catalog` listing every key. A host registers its units after the main menu
  loads, so the game's start into the mission, and a `--join` client's join, waits up to 60 s, until
  the game lists every content key, the header's `"aircraft"` and the type of every aircraft,
  vehicle and ship the mission file places (a `builtin:` mission adds none). The host's log check
  judges its errors. In `mirror` the host scans every installed addon too, so use `clean` to judge
  one alone.
- `live` takes only `installed:` entries enabled in `BepInEx/plugins` and `content:` files already
  under it, gated in place with nothing copied.
- `no-agentic smoke installed:<id>` runs `mirror`. `--live` runs it in `live`, the only way smoke
  writes the install.
- To test a weapon a mod adds, give the player's jet a loadout that carries it, its keys from
  `call catalog kind=hardpoints type=<aircraft jsonKey>`: `docs/WRITING-SCENARIOS.md` "Test a new
  weapon", `examples/actions/custom_loadout.scenario.jsonc`.

## Lint

- `no-agentic lint <check>.scenario.jsonc` checks the scenario and its mission without the game.
  Exit 0 clean, 2 on errors, each error with the valid set. A `warning:` line doesn't change the
  exit code.
- Each object in the scenario may name a field only once. A repeated field stops parsing before
  either value takes effect, with an error such as `steps[0].check: duplicate field "eq"`.
- `no-agentic lint <file>.queue [--game-dir <dir>]` checks the queue's paths and per-line flags and
  lints the scenarios it lists. It reports errors with their queue line numbers and exits 0 when
  clean or 2 on errors. Like scenario lint, it can run without the game installed. An `installed:`
  plugin entry still needs an install to look it up in.
- `no-agentic lint --list` prints every step kind, argument, condition, path and event it accepts.
- Each game command may use at most 2,048 UTF-8 bytes, including the command name, JSON syntax and
  escaped arguments. `lint` and `call` report the size before sending an oversized command. For a
  `config` step, lint counts the larger dry run that checks the setting first.
- `launch` takes a draft with no steps. `lint` and `run` refuse a scenario with nothing that decides
  a verdict: it needs a check, or `"measure": true` with a record.
- A content bundle may be reachable through only one plugins entry. Building the profile refuses a
  bundle that a build folder and a `content:` entry both supply, or that two entries name, naming
  both sources.
- A mission's `MapKey.Path` names the map it loads, and lint refuses a path no map has, naming the
  ones that do. The game matches the path, ignoring case and `Type`, against each map's own keys:
  `Heartland` or `Terrain1` (Heartland, also loaded by an empty path), `Ignus Archipelago`,
  `Terrain_naval` or `Ignus` (Ignus Archipelago), and `Inland` or `Terrain_inland1` (Inverno). A
  terrain's folder or scene name, such as `Terrain_inland`, matches none: the game logs
  `Failed to find map for key` and stays in the menu, and the run would wait out its ready gate.
- A non-empty `savedLoadout.Selected` needs one entry per hardpoint set, in a form the game loads:
  `{ "Type": "Weapon", "Key": "<mount key>" }`, `{ "Type": "Empty" }` or
  `{ "Type": "Cargo", "Cargo": ["<unit key>"] }`, as its editor saves them, or a `Key` alone (`""`
  for an empty set). Lint checks its structure offline; the ready gate compares its count with the
  loaded aircraft's hardpoint sets and ends INCONCLUSIVE `setup:` on a mismatch, naming both
  counts. An empty array asks for the default loadout.
- `--save-mission "<title>"` on `lint`, `run` or `launch` (MCP `save_mission`) also writes the
  scenario's mission as `Missions/<title>/` for a person to play. Its aircraft, vehicle and ship
  spawns become mission units timed by hidden WaitSeconds objectives; its commands are left out.
  The save message names spawned aircraft that lose `hold_fire=true` or a named `livery`: their
  pilots can fire and they use the default livery. The command refuses an existing folder, an
  `_agentic` prefix and path characters. `docs/WRITING-SCENARIOS.md`
  "Save the mission for a person to play" has the detail.

## Launch sessions

- `no-agentic launch <check>.scenario.jsonc` boots the scenario's mission with its tier and plugins
  and prints `{"pid", "port", "run"}` once the mission is ready. It ignores the steps, so a draft
  needs none. The game keeps running.
- `no-agentic call <command> key=value ...` sends one command and prints the plugin's JSON reply.
  Commands: `ready`, `state`, `fly`, `mark`, `time`, `catalog`, `spawn`, `config`, `watch`,
  `screenshot`, `act`, `respawn`, `restart`, `ai`, `analyze`, `suggest`, `ui`, `perf`, `mass`,
  `camera`, `video`, `hangar`, `config_menu`, `freeze`, `unfreeze`, `handoff`, `input`. Exit 0 ok, 1
  refused by the game (the reply's `refused` says why), 2 not delivered (no live session, an unknown
  command, or no answer).
- A value with spaces is one argument, quoted as your shell quotes one:
  `no-agentic call config guid=<guid> "section=Keys and Limits" key=<key> value=<value>`. The runner
  never splits a value. MCP `call` takes `args` as an object, so it needs no quoting.
- `call state` prints the latest sample as one object (`own`, `contacts`, `threats`, `fly`): the
  quickest way to learn the paths a check can read. `call state tier=truth` adds the `truth` block
  beside it.
- The `input` step and `call input` drive a virtual keyboard and mouse under UnityEngine.Input,
  which a mod's hotkey reads, and while the pointer is driven a virtual Input System mouse, which
  the game's UI reads: a UI element under it gets hover, press, click, drag and scroll as from a
  person's mouse, and the cursor is unlocked while it drives. Both work with the game unfocused.
  Each takes exactly one action, and a place is `<x>,<y>` in screen pixels from the bottom left
  (a `ui` position counts from the top left, so its `y_px` runs the other way),
  `unit:<UniqueName>` or `unit:own` for where that unit's icon sits on the open full map when the
  step runs (refused while the map is closed, the player's side shows no icon for it, or the icon is
  off the screen), or a UI graphic's name (`call ui` lists them), whose centre it means, with
  `<Parent>/<name>` and `<name>[<n>]` picking one of several of that name as `act click` does:
  - `key=<KeyCode>` or a combo such as `key=Shift+1` or `key=LeftControl+S` (`Shift`, `Ctrl` and
    `Alt` are the left ones, `up`, `down`, `left` and `right` the arrows, a bare digit the number
    row), or `button=left|right|middle`, with `press=down`, `up` or `tap`. A tap holds for
    `frames=<count>` or `seconds=<sim seconds>`; a down holds until its up. A press of a key already
    down, or an up of one not down, is refused. A mod that reads a key by name
    (`Input.GetKey("left shift")`) sees it too. This doesn't press a key on Rewired's keyboard.
    For example, to select the Pen in Map Overhaul, use `act click=Menu/Tools` then
    `act click=Main/Pen`, not `input key=4`.
  - A `frames=` tap repeats with `taps=<count>` and `gap=<frames>`, the frames each key stays up
    between taps (2 or more), all in one step, so a double tap lands inside a mod's window:
    `{ "input": { "key": "Space", "press": "tap", "frames": 2, "taps": 2, "gap": 3 } }` holds Space
    down for 2 frames, up for 3, and down for 2 again. The step ends after the last tap's release
    frame. While taps are still to come, another press of one of its keys is refused, and while one
    of its mouse buttons has taps to come, so is a pointer move or a drag with any button.
  - `pointer=<place>` moves the pointer there, and `pointer=off` gives it back. A click is a pointer
    step, then a `button=left press=tap frames=<count>` step, both through the game's UI as a
    person's mouse; one input step never takes both. A move or `pointer=off` sent while a mouse
    button is due to go up (a `frames=` tap, or an up) takes effect the frame after it goes up, so
    the button lets go where it was pressed and the click lands; the reply names that frame. A move
    or `pointer=off` while a `seconds=` tap holds a mouse button is refused.
    On the full map, the player's own icon and selected icons ignore pointer hits, so they show
    no tooltip. Point at another unit's unselected icon to check its tooltip.
  - `drag=<place> from=<place>` presses at the start, moves to the end over `frames=<count>` or
    `seconds=<sim seconds>` a step each frame, and releases there; `button=` names another button
    than left. From game 0.35.4 a left drag that starts on the open full map pans it, pixel for
    pixel after the step that takes the pointer 10 pixels from the start
    (`examples/actions/map_drag_click_zoom.scenario.jsonc`). That step and those before it don't
    move the map, so give the drag enough `frames` to keep each step small. Pixel places measured
    before the drag no longer fit the map; `unit:` places still do.
  - For a named UI graphic, add `anchor=<x>,<y>` to aim a `pointer` or a drag's end at a point on
    its rect. Use `from_anchor=<x>,<y>` for a drag's start. Each fraction is from 0 to 1: `0,0` is
    the rect's bottom left, `0.5,0.5` its centre, and `1,0.5` the middle of its right edge. For
    example,
    `{ "input": { "drag": "Map/RangeRing", "anchor": "0.5,0.95", "from": "Map/RangeRing", "from_anchor": "0.95,0.5", "frames": 10 } }`.
    The game reads both positions when the step runs. Anchors use the rect, not the image's opaque
    pixels, and the pointer still hits whatever the game draws at that point. Pixel places, unit
    icons and `pointer=off` do not take anchors.
  - `scroll=<notches>`, up positive; one notch reads as one notch of a real wheel. The game's own
    wheel action, Zoom View, which zooms the full map, gets the notches one frame each, and a scroll
    sent before the last one has been read, or while Zoom View is still rolling it, is refused. Zoom
    View gets them only while one of the player's Rewired Mouse maps that binds it is on, as a
    person's wheel does: while the game's chat box or a mod has switched the Mouse maps off, for
    example to take the wheel for its own UI, the notches reach only the UI and `UnityEngine.Input`.
    The reply's `zoom_view` says whether Zoom View got them.
  - `text=<characters>` types them in one frame through `Input.inputString`. An `ok` reply means
    the text is scheduled, not that a mod read it. For a note in Map Overhaul, select Text, move
    the pointer onto the map, tap the left button, then send `{ "input": { "text": "Hold east\n" } }`.
    No wait is needed between the move and the tap. `\r` works too, and the line ending can go
    in the next `input` step.
    Add `field=<name>` to send the characters instead to the selected TextMeshPro or Unity UI
    input field. Use the exact GameObject name, not a path or the name of its text child. The
    field must have editing focus, but the game window need not be in front. Each character goes
    through the field's key handler, so its selection, validation and length limit apply.
    This doesn't press Enter or submit the field. Check the displayed text separately.
    A key press types nothing: a mod that reads Enter from `Input.inputString` needs it typed, as
    `"text": "\r"` or `"text": "\n"`, whichever the mod looks for, not `key=Return`.
  - A change shows from the frame the reply names, and a down, an up, a scroll and `Input.inputString` text last
    that one frame, as Unity's do. A tap or a drag step ends on its `input_up` event, written the
    frame after its last key or button went up, so the next step's input never lands mid-press; a
    check after it still takes a `within` for the mod's reaction. To act or check while a key is
    held, use a `press=down` step and a `press=up` step instead
    (`examples/fixture/input_keys_and_pointer.scenario.jsonc` does both). While the framework
    drives the pointer, the PC's own mice are disabled in the game, since Unity's UI shares one
    pointer among every mouse and a nudge of the real one would move it. `pointer=off`, a takeover
    and a stage hand-off remove the virtual mouse, enable the real mice again and restore the cursor
    lock, and a takeover and a hand-off also release every key. A game launched behind another
    window reports itself focused (`Application.isFocused` true) until it first sees a focus change,
    so to check the unfocused path, bring the game's window to the front once and then another
    window over it. The getters pass through to Unity while the framework drives nothing, and a
    virtual key is never written as `human_input`.
- `call spawn kind=missile type=AAM2 faction=Boscali back_m=3000 left_m=1500 speed_mps=450 name=m1`
  puts a missile behind-left of the player, aimed at it. `target=<UniqueName>` aims it at another
  unit; `target=none` flies it on the player's heading with nothing to guide on. The sample then
  names it under `threats.missiles`.
- `guide=<UniqueName>` on a missile spawn makes that unit its launcher, the game's own guiding unit
  for a mission's placed missile (Spawner.cs:640). A semi-active radar missile (SARH: `SAM_Radar1`,
  `SAM_Radar2`) homes on its launcher's radar and detonates at spawn without one
  (SARHSeeker.cs:64 and 297, Missile.cs:848), so it needs a guide: a mission unit or an earlier
  spawn with a radar, such as `kind=vehicle type=HLT-R`. Any other missile takes a guide as its
  launcher too: the kill is the guide's, and the guide's own fire doesn't damage it
  (Missile.cs:1175). The spawn refuses a guide that is not a live unit with a radar, and lint
  refuses `guide` on other kinds and a name no mission unit or earlier spawn has
  (`examples/actions/semi_active_radar_missile.scenario.jsonc`).
- During a scripted `run` or `batch`, run `no-agentic stop` in a second shell. It writes `stop` in
  the run or batch folder. The runner that owns the session quits its games, including every group
  peer, restores the PC once and writes the stories. An interrupted run or batch member ends
  `INCONCLUSIVE owner: stopped by no-agentic stop`. Finished members keep their verdicts. `stop`
  waits up to 120 s for the runner to confirm the restore. A timeout leaves the runner in charge.
  Check `no-agentic status` before starting another run. Without `--share`, if the runner left no
  verdict or batch summary, `stop` exits 2 and says the restore isn't confirmed.
- After `launch`, `no-agentic stop` quits the game if it is still running and restores the session
  even if the game already exited. It writes the launch session's `story.md` with every call in time
  order and no verdict. For either kind of session, `stop` exits 0 if the session ends with
  everything restored or there is nothing to stop. A refusal, timeout or unconfirmed restore exits
  nonzero.
- `stop` ends a live session only from the folder its command was started in, since another agent may
  share the PC. From any other folder, a parent or subfolder included, it exits 2, touches nothing
  and names that folder, the command, the game's PID and the run folder.
  `no-agentic stop --any-folder` (MCP `any_folder=true`) does what `stop` does in that folder. A
  run whose runner is still booting its game or restoring counts as live. Two cases need no flag: a
  session whose game and runner are both gone, which any folder recovers, and a live one started by a
  runner too old to record its folder. Shared runs have their own rule ("Runs that share one PC").
- While a session is live, `smoke` refuses, and so do `run` and `launch` unless both sides use
  `--share`.
- Physical input is locked as in a scripted run (`input_locked` in the trace), since Rewired hands
  keyboard and joystick input to the game even while it is minimized and unfocused. The game's sound
  is off in every run and session unless `--sound` ("Sound stays off" below).

### What a command answers and refuses

What the sections on each command leave out:

- `ready` answers `ready`, true once the `gate` is `active` and the observation events are bound to
  the player's aircraft, with the `reason` while it isn't. While the gate isn't active, the game
  refuses every command but `ready` and `quit`. It also gives the mission's name, the aircraft type,
  the game state, each loaded plugin's GUID, name, version and path, the events it `bound`, and the
  commands it `disabled`, each with the game member it lacks.
- `mark label=<text>` also logs `mark <text>` at Info, so `LogOutput.log` and `player.log` line up
  with the trace.
- `config` with no `value` reads the setting: its `value` as BepInEx writes it, and its `type`. With
  `dry_run=true` it converts a value as a set would and sets nothing. A step always sets, so it
  takes no `dry_run`.
- `watch` answers how many scene Graphics carry each watched name, inactive ones included. A name
  can't hold a dot or a comma.
- `ui` lists at most 250 graphics, sorted by path. `more` counts the rest.
- `screenshot` takes a `name` of letters, digits, `_` and `-`.
- `spawn` offsets are 0 when left out. A missile or aircraft needs `speed_mps`. A vehicle or ship
  refuses it, and `down_m`. A missile's `target` is `own` when left out. The reply gives the `id`,
  `name` and `range_m`. It refuses a type of another kind, a faction the mission lacks, an aircraft
  with no faction, a name a unit already has, a ship on land and a vehicle at sea.
- `act hold=` lasts at most 30 sim seconds. `act gear=` works only in the air, once the gear is
  locked up or down. `flares`, `chaff` and `jammer` also work only in the air, and the jammer runs
  on the aircraft's power. Firing at a target with no faction gives the player's side a fresh track
  on it, since no radar sees such a unit and an IR seeker drops a target its side has no position
  for.
- `fly mode=hold` and `mode=takeoff` need a `throttle` on a fixed-wing aircraft. The cruise setting
  is 0.99 to 1.0 on the Fighter1, COIN and EW1, and on the Fighter1 that is afterburner. A refused
  `fly` leaves the flight as it was, with one exception: a `land` that finds no runway it can use
  keeps an earlier hold but ends an earlier hand-off to the game's AI.
- `fly mode=taxi` refuses with no airbase of the player's side in range, no takeoff runway, or no
  runway exit ahead after a landing. On a fixed-wing aircraft, `fly mode=takeoff` refuses unless the
  nearest airbase is the player's side's and the aircraft is on one of its takeoff runways.
- `restart` also drops AI pins and held buttons, so send them again.
- `ai pin` refuses a target with no faction or on the AI's own side.
- `camera` refuses a `pitch_deg` that isn't between -90 and 90, and a `distance_m` that isn't above
  0.
- `analyze` answers `opportunity`, `threat`, `intercept` (for a missile), `range_m` to the target's
  known position with the weapon's `min_range_m` and `max_range_m`, `angle_deg` off the nose with
  its `max_angle_deg`, `speed_mps` with its `min_speed_mps`, and the verdict, `valid` with `why`. It
  refuses a unit of the player's own side. A unit with no faction is judged from where it is.
- `suggest` answers `target`, `station`, `weapon`, `opportunity` and `out_of_ammo`.
- `catalog kind=missile|aircraft|vehicle|ship|loadout` lists jsonKeys, a content addon's included.
  `kind=hardpoints type=<aircraft jsonKey>` lists an aircraft's hardpoint sets
  (`docs/WRITING-SCENARIOS.md`, "Test a new weapon").
- `handoff` does what `launch --stage` does after its last step ("Cinematic staging"): it stops
  time, opens the free camera and gives input back. It needs offline single player. The game's sound
  comes on only in a `--sound` session, and `mute=true` keeps it off there too.

### Hand-play: `launch --input`

- `launch --input` leaves physical input on, for a person who takes over the window. Add `--sound`
  (MCP `sound=true`) when they should hear the game.
- To hand a build to a person to play, follow `AGENTS.md` "Hand a build to a person to play".
- `spawn_at` is a group-peer field only. Every launch, `--steam-mp` included, auto-hosts the
  scenario's mission (`--steam-mp` hosts it as a Steam game instead of offline), with its player
  aircraft already placed when the mission places one. For a person to pick and spawn their own
  aircraft, launch a scenario on the `menu_start` template with `"observe": true`, which starts on
  the game's faction screen with no aircraft; or `--save-mission "<title>"` writes the mission for
  the person to open from the game's own menu. The ready gate refuses any mission but the scenario's.

### Session lifetime

- The plugin's idle watchdog quits a game that gets no command for 600 s. It applies to scripted
  runs and plain `launch` sessions. A `launch --input` session never idle-quits: the person ends
  it by closing the game, then `stop` restores. Nor does a `launch --stage` session once its
  staging has completed.
- The next `run`, `smoke`, `selftest`, `launch`, `call` or `stop` recovers an ended or abandoned
  session: restore, logs and `story.md`. `lint` and `digest` leave it.
- Scripted runs send an internal `ping` to every framework peer every 240 wall seconds while
  waiting. Their `timeout` can be up to 18,000 s, five hours. Groups with a bare peer remain capped
  at 540 s. The game's own `-closeafter` is the timeout plus 60 s of cleanup margin.
- End a `live` launch session with `stop`. Until `stop` or the next of the commands above, the
  install keeps the framework plugin, the scenario's seeds, the framework's `BepInEx.cfg` keys and
  NOBlackBox recording into the run folder, and a game started by hand meanwhile runs with them.

### Drive the window yourself

- First try the steps that click with input locked and the game minimized
  (`docs/WRITING-SCENARIOS.md`, "Click through a UI").
- The runner's input reaches only what `act` and `input` drive. For the full map (M) or map clicks,
  run `launch --input` and use `pwsh tools/Drive-GameWindow.ps1`:
  - `-Action key -Key 0x4D` presses a key.
  - `-Action click -X -Y` clicks; `-Right` right-clicks, for a menu such as a leaderboard player's.
  - `-Action record -Seconds 12 -Out <clip>.mp4` records the game window alone with ffmpeg, for a
    demo video with the map or other screen-space UI, which a `video` step leaves out. It blocks, so
    start it in the background and spawn or fly while it runs.
- Run the script only on a PC nobody is using: every action brings the game window to the front, and
  the input is real mouse and keyboard input that lands wherever the person is working.
- Take stills with `no-agentic call screenshot name=<name>`, the game's own frame, written to the
  run's `shots/`. The script takes none: a capture of the screen on a display with Windows HDR and
  Auto HDR on clips the game's sky and ground to white.
- A recording is that same capture of the screen, so it clips the same way while Windows HDR is on.
  It refuses to start while another window stays in front, naming that window's title and handle,
  since a capture of the screen region would take whatever covers the game. It checks once, at its
  start: a window raised over the game during the take is recorded, so keep the desktop untouched
  while it runs.
- Check a visual change this way before handing it to a person.
- On a second PC it runs in that desktop through a scheduled task with `/IT`, and the PNG comes back
  over scp.

## MCP

- `no-agentic mcp` serves these commands as MCP tools over stdio: `lint`, `run`, `smoke`,
  `selftest`, `queue`, `digest`, `trace`, `launch`, `call`, `stop`, `doctor`, `status`, and
  `result`, which returns a run's digest once it ends, since a run outlasts a client's tool timeout.
  Every CLI flag of `run`, `launch`, `smoke`, `selftest` and `queue` has an MCP parameter, except
  `--digest`, which the server always passes.
- The server reports its runner version and SHA-256, and says when the installed `.cache/tools` copy
  is newer than the one it runs: reconnect the server to use the new build.
- The repo's `.mcp.json` registers the `.cache/tools` copy for Claude Code, so a connected server
  never holds the build output `Build.ps1` writes. A running server holds that copy instead; the
  install moves it aside rather than overwrites it, so the server needs no stopping.
- The repo's `.codex/config.toml` registers the same copy for Codex in this repo only, loaded once
  the project is trusted. Elsewhere, with the tool installed globally, Codex takes
  `codex mcp add no-agentic -- no-agentic mcp`.
- Run folders land under the server's working directory.
- That directory is also the folder the server's sessions are started in, whatever folder the agent
  works in. So MCP `stop` ends what the same server launched, and a shell's `no-agentic stop` ends it
  from that directory. Between a server and a shell in another folder, pass `--any-folder` or
  `any_folder=true`. Two servers started in one directory count as one folder, and each can stop the
  other's session.
- The MCP server starts outside an agent's shell sandbox. When a sandbox blocks a launch (the
  session lock, the PlayerPrefs registry key, the game or Missions folder), drive the runner through
  the MCP tools.

## A batch of single-player runs

`no-agentic batch <check>.scenario.jsonc ... [--game-dir <dir>] [--resolution <w>x<h>] [--speed <n>|--realtime] [--uncapped] [--no-rawinput] [--game-arg <arg> ...] [--potato|--headless] [--units imperial|metric] [--seed <n>]`
runs offline single-player scenarios at once on one PC, each in its own game with its own run folder
and verdict. One eligible scenario runs alone as `run`, with no batch folder.

Each game opens in a normal window, with a title bar and border, that a person can drag. The
windows tile the primary monitor's work area in a grid (2 side by side, 3 or 4 in 2x2, then 3
columns) and stay restored, never minimized, while none takes the foreground: focus is handed back
as `--show` does. Without `--resolution` each game's frame is the largest 16:9 size whose window
fits its cell, and the batch warns when that is narrower than a single run's 1280x720, since pixel
coordinates in `input` steps and screenshots then differ. `--resolution 1280x720` sets every game's frame to that size instead, each window
centred in its cell, or at its top left when larger; the batch warns when the windows and their
borders don't fit the grid, since they then overlap. Unity can clamp a window larger than the
monitor.

By default, run several eligible checks against one build in one batch rather than queuing them one
at a time. Lint each scenario, run each new or changed one alone first and check its `story.md`.
Pass `--realtime` to match the 1x sizing procedure below. Split the checks into smaller batches if
they exceed the safe number of games.

Run checks separately at their intended speed if they need another speed, use `time` or `freeze`
steps, or can't finish within their timeout at 1x. `--realtime` overrides a scenario's `speed` but
not its `time` steps. Run `selftest` and multiplayer groups separately as usual.

Before each batch, check that no Nuclear Option process or other game is running, including games
Steam reports. Unlike `queue`, `batch` does not check for other games. If you can't confirm the PC
is free, wait.

- Each member is a child `no-agentic run` of its scenario, with the batch's flags. Launches go one
  at a time; the games then run side by side. Each member's mission folder is
  `_agentic <mission> m<n>`, so two members can play the same mission.
- Before launching, the batch records the temporary mission paths in `session.json` and refuses any
  folder that already exists. Each member writes its mission in a separate `_agentic` folder and
  renames it into place when complete. If the batch stops unexpectedly, retry recovery once all
  surviving members have exited. Recovery removes only missions whose ownership file and contents
  match the batch. If a write stopped halfway, a file changed or a staging folder lost its ownership
  file, recovery names the folder and stays pending. Move that folder aside and retry. Built-in
  missions need no folder.
- Each game quits and prints its verdict as soon as its own scenario ends, under
  `--- m<n>: <scenario> exited <code> ---`. The batch ends when the slowest member does.
- Each game has its own private PlayerPrefs, as in any run ("Never write the player's PlayerPrefs").
  Once every member has ended, the batch checks that the Missions folder holds what it held before.
- Every game runs at the 60 fps cap by default; `--uncapped` lifts it for every member.
- The batch folder (`.agentic/runs/<time>-batch/`) holds each member's run folder
  (`m<n>-<scenario>`), its console output (`m<n>.log`), and `batch.json` with each member's exit
  code and the restore's result.
- Exit code: the worst member's (0 PASS or MEASURED, 1 FAIL, 2 INCONCLUSIVE), or 2 when the restore
  did not check out. If a scenario file is missing, the command exits 2, prints the full path it
  looked for, and starts no runs.
- A batch runs every scenario it names at once, so the number of scenarios is its N. The environment
  variable `NO_AGENTIC_BATCH_MAX` sets the most games a batch may run at once on this PC, a whole
  number above 0; unset, it is 2. A batch naming more scenarios than that, or a value that is no
  whole number above 0, is refused before anything launches (exit 2, INCONCLUSIVE `setup:`), with
  the limit and where it came from. Split the scenarios into batches of at most the limit. What a
  PC holds changes with what else it is doing, so set the limit per user
  (`[Environment]::SetEnvironmentVariable('NO_AGENTIC_BATCH_MAX', '4', 'User')` in PowerShell) to
  the N found as below for the PC's usual load, and lower it while the PC is busy. A process reads
  the user value only when it starts from a fresh sign-in environment (a terminal or agent opened
  from the Start menu or Explorer after the change); one started from an older shell or agent,
  including the MCP server it starts, keeps the old value. To size N above the limit, raise it for
  the CLI in one shell (`$env:NO_AGENTIC_BATCH_MAX = 3`), which reaches no MCP server.
- Before anything launches it refuses (exit 2, INCONCLUSIVE `setup:`) a group scenario, a `live` one
  (it writes the install every member shares), one with a `perf` or `slices` step (the other games
  would skew its frame times), and under `--headless` one with a `screenshot` or `video` step.
- Each member checks these rules again when it reads its scenario. If the file changed to a
  disallowed scenario, that member exits 2 before it writes any files or starts its game. Other
  members can still run.
- Exit code: a member that ended any other way (crashed or killed) counts as 2.
- Ctrl+C on the batch ends every member's run as Ctrl+C ends a lone run (INCONCLUSIVE
  `harness: cancelled`), then the batch restores as usual.
- To find a PC's safe N, run the MEASURED scenario you mean to batch at 1x (`--realtime`, with no
  `time` or `freeze` step) and at the `--resolution` you mean to batch at, and raise N one game at a
  time. Without `--resolution` each frame shrinks to its cell as N grows, so size with the one you
  will pass. Stop at the first N where a member falls behind its speed alone or, with every game
  running, the commit charge comes within 4 GB of the commit limit (Task Manager's Performance,
  Memory, Committed, or the `\Memory\Committed Bytes` and `\Memory\Commit Limit` counters). A member
  falls behind when the `Speed:` line in its story and digest shows it played 0.05x or more slower
  than the same scenario did alone ("Time and sampling"), or when it ends INCONCLUSIVE
  `harness: sim time stopped`. The `Speed:` line averages the member's whole mission, the time it
  plays before the other games are up and after they end included, so a slow stretch while all of
  them overlap can hide in it. Size with a scenario that plays for minutes, much longer than the
  games take to start one after another, which also keeps the hitch at a mission's start from
  weighing on it. Use the largest N clear of both. That N holds for that scenario's mission, mods,
  flags and resolution, so find it again for a heavier one. Each game kept about 2 to 4 GB in RAM on
  the PCs measured; a rendered game commits about 4 GB at 1280x720 (`docs/MULTIPLAYER.md`, "What
  each peer costs"), more at a larger `--resolution`, and CPU can run out before memory. Physics
  records match a lone run's within its run to run spread as long as the games keep their speed.
- Free RAM is the wrong gauge. Windows refuses an allocation once the commit charge reaches the
  commit limit (RAM plus the page file), however much RAM is free, so any process that commits
  memory then fails: a game logs `Could not allocate memory: System out of memory!` in its
  `player.log` and crashes, and a member's runner can end INCONCLUSIVE
  `harness: the interpreter threw System.OutOfMemoryException`. What else runs (an editor, a
  renderer, another session) spends the same commit, so size N with it running, or raise the page
  file to raise the limit.
- Measured on a 16-thread desktop: 9 games at once stalled the harness, while 5 ran clean. Treat
  that as a ceiling to measure down from, not a safe N.

## Runs that share one PC

`--share` on `run`, `launch` or `queue` (MCP `share`) lets independent commands play at the same
time, each started in its own folder with its own scenario, mod build and start time. Every one of
them needs the flag. Without it a run needs the PC to itself, as before.

- Each shared run has its own game, run folder and verdict, and its window is a lone run's:
  minimized at 1280x720 unless its own flags say otherwise. Its mission folder is
  `_agentic <mission> m<n>`, so two runs can play the same mission.
- Each game has its own private PlayerPrefs, as in any run ("Never write the player's PlayerPrefs"),
  and each run removes its own mission folder as it ends.
- When a runner dies, the other runs play on. The next shared run to join or end cleans up after it
  once its game is gone too. If none is left, the next `no-agentic` command does.
- A folder holds one shared run at a time, so `stop` and `call` act on the run started in their own
  folder. From any other folder both refuse and list the shared runs. `stop --any-folder` ends one
  only when it is the only live one on the PC.
- `NO_AGENTIC_BATCH_MAX` (2 when unset) limits the games across every shared run. One more is refused.
- `queue --share` plays its lines one at a time beside the other runs and counts as one game from its
  first run to its end, so no other run takes its place between two lines. Before it starts, it
  refuses the whole queue when a line not yet run can't share, and names the line. A line added
  later that can't share is refused when its turn comes. `stop` from its folder ends the run that is
  playing, and the queue goes on. The queue's `stop` file or Ctrl+C ends the queue and gives up its
  place.
- A game the framework can't match to a shared run, by PID and start time, refuses every launch: the
  owner's own game, or a run without `--share`.
- It refuses what `batch` refuses (a group, `live`, a `perf` or `slices` step), and `--steam`,
  `--steam-mp` and `--join`. Only runs whose `no-agentic version` prints the same line can join each
  other. While shared runs play, every command that needs the PC to itself is refused: `batch`,
  `smoke`, `selftest`, and `run`, `launch` or `queue` without `--share`. `doctor` reports their games as
  blocking, since it checks for a run that needs the PC alone. The `prune` of a version before
  `--share` doesn't know a live shared run's folder and can delete from it under
  `--apply --older-than 0`.
- The story and `verdict.json` carry a note that the PC was shared, and `run.json` holds
  `"share": true`: other games may have played beside the run, so don't compare its frame times or
  speed with a lone run's. `status` lists every shared run in `shared_runs`.

## A queue of runs

For checks that must run one at a time, lint the queue, then run
`no-agentic queue checks.queue --stop-on-failure --receipt`. It ends at the first FAIL or
INCONCLUSIVE, prints one short report when it ends, and returns the queue's exit code. It does not:

- run `doctor` or lint the queue: run `no-agentic doctor` and `no-agentic lint checks.queue` first;
- start over when a queue of that file name has run before: it skips the lines that ran, and their
  verdicts still count, so use a new file name for a new build;
- limit its own time: put a `stop` file in the queue's folder to end it after the current run. When
  your shell can't wait that long, start it with MCP `queue` (`stop_on_failure=true`,
  `receipt=true`) and poll `result`;
- confirm that a run's restore finished: after a failure, run `no-agentic status <run folder>` on
  the folder the receipt names.

`no-agentic queue <queue file> [--rerun] [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--digest] [--receipt] [--speed <n>|--realtime] [--uncapped] [--steam] [--no-rawinput] [--game-arg <arg> ...] [--sound] [--activate] [--potato|--headless] [--units imperial|metric] [--seed <n>] [--stop-if-running <name>[,<name>...]] [--stop-on-failure] [--share]`
runs the scenarios a queue file lists one after another, one game at a time, and takes new lines
while it runs. Use it for a list of checks that grows while the first ones run.

- Before starting the queue, run `no-agentic lint <file>.queue`. Lint checks the file as it stands,
  including lines that already ran. It never starts a run or reads or writes queue state.
- `--stop-on-failure` (MCP `stop_on_failure`) saves the first new FAIL or INCONCLUSIVE, including a
  refused line, then ends the queue with the usual verdict exit code. Without it the queue
  continues. Give it on the queue command, not a line.
- A queue file holds one scenario path a line, relative to the file or absolute, optionally followed
  by that run's flags: `perf.scenario.jsonc --realtime`. Blank lines and lines starting with `#` are
  skipped. A path listed twice runs twice. A path that holds spaces goes in double quotes, as on the
  command line: `"my checks/perf.scenario.jsonc" --realtime`.
- A line takes `--speed <n>` or `--realtime`, `--uncapped`, `--steam`, `--no-rawinput`, `--game-arg <arg>`
  (repeatable), `--activate` or `--no-activate`, `--sound`, `--potato` or `--headless`, `--seed <n>`,
  `--resolution <w>x<h>` and `--units imperial|metric`. Each replaces the queue's flags of the same
  kind for that run only: a line's `--realtime` replaces the queue's `--speed 4`, its `--potato`
  the queue's `--headless`, and its `--game-arg` values all of the queue's. A line with
  `--resolution 1920x1080` but no `--units` keeps the queue's HUD units. `--game-dir`, `--show`,
  `--monitor`, `--digest`, `--stop-if-running` and `--share` hold for the whole queue and are
  refused on a line.
- Each line is an ordinary `run` of its scenario with those flags, with its own run folder under
  `.agentic/runs/`. If the queue cannot read a line or the runner sees no game process start, the
  summary names the refused line and the queue continues with the next one. A refusal counts as
  INCONCLUSIVE (exit 2). Fix the cause and start the same queue again to retry it. With `--steam`,
  the runner counts a launch when it sees the game's PID, not when it starts Steam.
- Before each run the queue reads its file again and starts the first line not yet run, so a line
  appended while a run plays is run after it. A line is matched by its scenario path as written and
  which occurrence of that path it is, never by its flags, so a line of another path inserted above
  one already run moves no run onto another (one of the same path takes the earlier occurrence, so
  add it below instead), and a line whose flags change after it ran is still skipped. To run it
  again with new flags, list it again or restart the whole queue with `--rerun`.
- The queue's folder is `.agentic/queues/<file name>/`. After each attempt the queue writes
  `queue.json` with each line's latest scenario, run folder, verdict, reason, start and duration. On
  restart the queue retries entries with an empty run folder (refused before launch) and skips every
  line whose game launched, even on FAIL or INCONCLUSIVE and even if the flags changed. Use
  `--rerun` (MCP `rerun: true`) to start from the first line. Once the queue finds its first line,
  it resets saved progress before checking whether the PC is free. It keeps pending refusals and
  does not delete earlier run folders. A queue started again that runs nothing, since every line
  had already run or the file lists none, opens its summary with `Ran nothing:` and why, and
  exits 2. A folder holding another queue file's state of the same name is refused. A second process
  started on the same queue while it runs is refused.
- To end a queue early without cutting a run short, put a file named `stop` in its folder, which the
  queue prints when it starts. Before each run the queue looks for it, and when it is there writes
  the summary from the runs so far, opens it with `Stopped before line <n>`, and exits 2. The queue
  never deletes the stop file, and refuses to start while one is there. Ctrl+C also ends the queue,
  but ends the run in progress as INCONCLUSIVE.
- Before each run the queue also checks that the PC is free, for a queue on a PC a person uses. It
  stops when a Nuclear Option runs, when Steam reports a running game (`HKCU\Software\Valve\Steam`
  `RunningAppID` is not 0), or when a process named in `--stop-if-running` runs (MCP
  `stop_if_running`), such as a game started outside Steam. `--stop-if-running` takes process names,
  comma separated, with or without `.exe`. The queue stops as it does on a stop file: it writes the
  summary from the runs so far, opens it with `Stopped before line <n>:` and the check that failed,
  with the process and its PID or Steam's app id, and exits 2. It never waits for the PC to free up.
  Started again, it resumes at that line. With `--share`, the other shared runs' games don't stop it.
  A full PC does before its first run. Before any run, so does a shared run that died before its
  game had shown where its settings go, for as long as that game runs or once the game was played
  by hand.
- At the end or on a stop it prints and writes `summary.md`: each run's line, scenario, run folder,
  verdict and duration.
- `--receipt` (MCP `receipt=true`) replaces progress and the summary table with at most 2,000
  characters. Return the receipt and link the evidence instead of copying files into the reply. It
  counts runs by verdict (including earlier runs) and gives any stop reason. `refused` counts this
  invocation's refusals, even if the line was removed while it ran, plus earlier refusals still
  awaiting retry.
- The receipt doesn't count restores. A failed restore ends a run INCONCLUSIVE, but the receipt
  doesn't mention it when a failed check or an earlier stop already decided the verdict.
  `no-agentic status <run folder>` shows the restore that run recorded.
- For the first FAIL, or the first INCONCLUSIVE if nothing failed, the receipt gives the line,
  reason, actual value when recorded and path to `verdict.json`. Long fields are shortened. Follow
  the path to `summary.md` for all runs. A refusal before a run folder exists has no verdict file.
  See `output.log` beside the summary for diagnostics, progress and any `--digest` output. Exit
  codes and full verdicts on disk are unchanged.
- Exit code: 0 when every run passed or measured, 1 on a FAIL, 2 on an INCONCLUSIVE, a stop, or a
  queue that ran nothing, including one started again after every line ran or on a file emptied
  since, whatever the earlier runs' verdicts. If the queue file is missing, the command exits 2,
  prints the full path it looked for, and starts no runs.

## Self-test

After a change to the runner, the plugin or the verdict rules that can change a verdict, run
`no-agentic selftest`. It runs the six scenarios in `templates/selftest/` on the real game (six
launches) and prints each one's expected and actual exit code; exit 0 when all match.

## The game window

- The window is minimized as soon as it appears, with `SW_SHOWMINNOACTIVE`, so no other window is
  activated in its place. When the game takes the foreground, the runner hands it back to the window
  that had it before launch the moment Windows reports the change, then minimizes it. `--show` on
  `run`, `launch`, `queue`, `smoke` or `selftest` keeps it restored and hands focus back instead, as
  a batch's games and a group's tiled windows always do.
- The plugin refuses every activation of the game window from the moment it loads until the owner's
  takeover, a `handoff` or the game's exit, with a CBT hook on the game's main thread, in every
  `run`, `smoke` and `selftest` and in a `launch` without `--input` or `--stage`. A
  group's games that load the plugin (every peer but a `mods: none` one) and a `--join` client do
  the same, following the command that started them. That covers the game's own
  request for the foreground at launch and any Windows makes later, such as activating the window as
  the next in Z order when another app's window goes away. Windows has already taken the foreground
  from the person's window when the hook sees the activation, so the hook also gives the foreground
  back to the last other window that held it. A person reaching for the window activates it as
  usual: a mouse click in it, a press on its title bar to drag it (with the left button held and the
  cursor on the game's window, since Windows doesn't always mark that one a click), or a click on its
  taskbar button (the cursor on a taskbar). To take over a run, click in the window and press the
  takeover key.
  `LogOutput.log` and the trace's log records name the process whose window had the foreground at
  each activation, and say whether it was refused and given back or a click.
- `--activate` on `run` or `launch` (MCP `activate`) turns that refusal off, for a session a person
  plays or watches: the game may take the foreground at launch, and the runner hands it back as
  above. `launch --input` and `--stage` imply it, since a person works in that window.
  `--no-activate` on `run` (MCP `no_activate`) is the default spelled out.
- Without `--show`, a game whose monitor shows no other app's window also stays restored with its
  focus handed back, and `focus.window` reads `restored on an empty monitor`. A window counts unless
  it is minimized, cloaked, a tool window, the desktop or a taskbar.
- It is a 1280x720 window. `--resolution 2560x1440` (on `run`, `launch`, `queue`, `smoke`
  or `selftest`, MCP `resolution`)
  requests a borderless window of that size. Screenshots use the actual game frame,
  even when minimized. Unity can clamp the window to the monitor. The runner warns if the requested
  size does not fit any detected monitor, or does not fit the one named by `--monitor`. A `peers`
  group takes it only when the host is its one windowed peer (every client `"headless": true`): the
  host's window is then that size, centred on its monitor, so a group's screenshot can be a native
  3840x2160 frame. With two or more windowed peers, whose windows tile the monitor, `run` refuses
  it. Unlike `--headless`, a headless group client has no graphics device. It computes HUD marker
  positions but skips the draw that needs compute buffers. It also skips camera shake because the
  game disables its intensity tracker. Neither change affects the host or filters the client's log.
- `--monitor <w>x<h>` (the one monitor of that size and orientation, such as `2560x1440`) or
  `--monitor primary` on the same commands (MCP `monitor`) moves the window onto that monitor,
  borderless at its full size unless `--resolution` names another, shown with focus handed back as
  `--show` does. A group tiles that monitor. A size no monitor has, or two share, is refused with
  the list of monitors.
- `run.json`'s `monitor` block says where the window was put and when. Its `focus` block says which
  path ran and every move of the foreground between the game and other apps that Windows reports,
  however short. When the holder at the end of the steps differs from the last move reported, a
  closing entry marked `read at the end` gives it, timed when it was read: the move happened
  earlier, unreported. `pwsh tools/Watch-Foreground.ps1 -Seconds <s>` prints every foreground change
  with its process from outside the run, and only reads the foreground.

## How the game is started

- By default the runner starts `NuclearOption.exe` itself. Steam adopts the process, but its overlay
  never shows in it.
- The runner has to run in the signed-in user's desktop session. An ssh shell runs in Windows
  session 0, which has no desktop, so the game can't open its window there and stalls at startup
  with "DX11 could not switch resolution" in `player.log`. A run or a launch from session 0 is
  refused before the game starts, and `doctor` reports it as blocked. `--steam` is not refused,
  since the running Steam client starts the game. From ssh, start the runner through a scheduled
  task that runs as the signed-in user with an interactive logon, which Windows starts in that
  user's desktop session, and read its output from a file. Set the action's working directory to the
  folder the run should use, since a task otherwise starts in `System32`. In PowerShell, from that
  folder:

  ```powershell
  Set-Content run.ps1 "& '<repo>\.cache\tools\no-agentic.exe' run client.scenario.jsonc --join '@host.txt' *> run.out; exit `$LASTEXITCODE"
  $action = New-ScheduledTaskAction -Execute 'pwsh.exe' -WorkingDirectory $PWD.Path -Argument "-NoProfile -File `"$PWD\run.ps1`""
  $principal = New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive
  # Without this a task runs at priority 7, below normal, and the runner and the game inherit it.
  $settings = New-ScheduledTaskSettingsSet -Priority 4
  Register-ScheduledTask -TaskName no-agentic-run -Action $action -Principal $principal -Settings $settings -Force | Out-Null
  Start-ScheduledTask -TaskName no-agentic-run
  # 267009 is running, 267011 not started yet; then the run's exit code, or Task Scheduler's own code when the task couldn't run.
  while ((Get-ScheduledTaskInfo -TaskName no-agentic-run).LastTaskResult -in 267009, 267011) { Start-Sleep 5 }
  (Get-ScheduledTaskInfo -TaskName no-agentic-run).LastTaskResult
  Get-Content run.out
  Unregister-ScheduledTask -TaskName no-agentic-run -Confirm:$false
  ```

  The task runs only while that user is signed in.
- `--steam` on `run` or `launch` (MCP `steam`) starts it through Steam instead,
  `steam.exe -applaunch 2168680 <the runner's arguments>`, as Steam's Play button does: Steam's
  overlay comes up with its FPS counter, and the player's own Steam launch options apply. The
  runner's arguments arrive unchanged, so the tier, mission, window, frame cap, ready gate, session
  lock and restore are the same. The game is the NuclearOption process whose command line names this
  run's `player.log`, within 60 s of the launch; none is INCONCLUSIVE `harness:`. Any other game that
  starts meanwhile, or one whose command line can't be read, counts as the player's own: the runner
  never watches or closes it, and names it when this run's game doesn't come. Refused with `peers`:
  Steam starts one copy of the game per account.
- `--steam` is not `--steam-mp`. `--steam` changes only how the game process is started, and the run
  stays offline single player; `--steam-mp` changes how the mission is hosted. Either goes without
  the other.
- The runner adds `-rawinput` by default. Rewired then starts with Raw Input instead of waiting
  for DirectInput to find devices, which can delay the main menu. The game saves that choice in its
  private PlayerPrefs, never in the player's. To test the saved input source, use
  `--no-rawinput` (MCP `no_rawinput=true`). An explicit `--game-arg -directinput` or
  `--game-arg -rawinput` replaces the default. `--game-arg -sdl2` (from game 0.35.4) goes after
  `-rawinput`, and the game should keep the last one (read in the code, not run).
- `--tacview` on `run` or `launch` (MCP `tacview=true`) asks the game to record the mission in
  `tacview/` under the run folder. In a group only the host records. Open the `.zip.acmi` file in
  Tacview after the game closes. A restart makes a separate file. Recordings can contain player
  names. Copy any you want to keep elsewhere: each new run removes recordings more than two days
  old from nearby runs, including unfinished `.tmp.acmi` files. The trace, logs and verdict stay.
- `--game-arg <arg>` on `run`, `launch`, `smoke`, `selftest`, `batch` or `queue` (MCP `game_arg`, a
  list), once per argument, adds it to the game's command line after the runner's own (with or
  without `--steam` on `run` and `launch`):
  `--game-arg -force-d3d12` runs the game on DirectX 12. In a group, and in a batch, every game gets
  it. The runner refuses reserved arguments (`-mission`, `-socket`, `-limitframerate`,
  `-screen-width`, `-logFile` and the rest of `Game.RunnerArgs`, every `-agentic` flag, every
  `--doorstop-` flag). These include `-upgradeMission` and `-createtestmission`, which can write
  missions outside the run folder. Each argument reaches the game whole, a space, a double quote or
  a trailing backslash included.
- The mission is passed on the game's command line (`-autoHost -mission`, and `-autoConnect` for a
  group client), and the game starts into it once its main menu reports loaded. The menu's last
  startup step, which sets the game state to `Menu`, can run later than that: a content addon
  host such as Blueprinter finishes its own startup first. A mission started before that step is
  set back to game state `Menu`, where the ready gate never opens. So the plugin holds the start
  until the step has run, the host's own startup has ended and the game lists every awaited content
  key ("Plugins entries"), for at most 60 s. When it holds, the log reads
  `Holding the mission start for ...`, then `Releasing the mission start after ..., held for ...`.
  The second line ends `a temporary game was up meanwhile` when the host ran one to load more assets.
- `run.json`'s `launched_by` (`direct` or `steam`) and `game_args`, the story header's `Launch:`
  line and `status` say how the game was started. Frame times compare only between runs started the
  same way with the same arguments.
- `run.json`'s `games` lists every game the run started, in launch order: a single-player run's one
  game, or each group peer's, named by its `peer`; a batch member's run.json lists that member's
  game. Each entry has the game's `pid`, `launched_utc`, when Windows started the process, and
  `exited_utc`, when it exited, both ISO 8601 in UTC. The runner writes each entry the moment its
  game starts, so a live run's `run.json` and `status` show it, and the exit time once the game is
  gone: a scripted run's at its end, a launch session's at `stop`. `exited_utc` stays null while the
  game runs, and when no runner saw it exit: a launch session's game that quit without `stop`, or a
  run whose runner died, which the next command's recovery ends. Under `--steam` the PID is the
  game's own, not Steam's.
- Each `games` entry also says how its game ended, once it has: `exit_code`, the process's exit
  code; `exit_cause`, who ended it: `itself` (the game exited without the runner asking: a crash,
  the plugin's idle watchdog, a person), `quit` (the runner asked it to quit, at a run's end or at
  `stop`, and it did) or `killed` (the runner killed it: no quit within 30 s of asking, a group peer
  with no plugin or one bound outside loopback, a stopped group session's clients, selftest's end of
  the game); and `crashed`, true when the game ended by itself with either a Windows NTSTATUS error
  (0xC0000000 and up, such as 0xC0000005 or 0xC0000409) or a crash dump. When a dump alone confirms
  the crash, the entry also includes `crash_dump: true`. A kill always leaves 0xFFFFFFFF, inside
  that range, so a killed game is never a crash. Nor is a game that faults while shutting down after
  the runner asked it to quit, as a headless group client can with 0xC000041D: it reads `quit` with
  `crashed` false, and keeps its code in `exit_code`. `exit_code` is a signed 32-bit number, so
  0xC0000409 reads -1073740791. The story header's `Exit:` line tells the same in words, a crash's
  code in hex: `Exit: crashed with 0xC0000409.`, a shutdown fault's too
  (`quit when the runner asked, then faulted while shutting down with 0xC000041D`), or per peer in a
  group. The runner reads the code from the handle it holds on the game: its own child for a direct
  launch, a handle opened by PID while the game runs for `--steam` and for `stop`, so every launch
  kind records it. A batch member and each queue run end their game as a single run does. All three
  fields stay null while the game runs and whenever `exited_utc` does, since no process handle
  outlives a runner that didn't see the exit.
- A crashed game's `games` entry also has `crash_module`, the module it faulted in, when Windows'
  Application log holds an Application Error event with that game's PID, exact start time and exit
  code (a crash told by a dump alone needs no matching code). The story's `Exit:` line and the
  verdict's reason then name it: `crashed with 0xC0000409 in UnityPlayer.dll`. With no such event
  the field is left out and nothing is named. It never changes the outcome.
- After a kill the runner waits up to 60 s for Windows to finish ending the game, since the restore
  refuses while any Nuclear Option is listed. If one still is, the run is INCONCLUSIVE `harness:`
  with its PID, which `games` lists when it is the run's own, and the next command after it is gone
  restores.
- Steam keeps naming the game in `HKCU\Software\Valve\Steam` `RunningAppID` for a few seconds after
  it exits, so on Windows a run's restore, `stop` and recovery wait up to 10 s for that value to
  clear before they return, and a caller's own check of it before its next launch sees the game
  closed. A value still set after 10 s doesn't fail the run: `run.json`'s `restore.restored` notes
  it, and `stop` prints it.

## Act, spawn, respawn and restart

`act` does one thing per command, through the game's own control calls:

- `station=<i>`: a bad index lists the aircraft's stations, each with the missile type `own_launch`
  and `missile_end` carry.
- `service=true` asks for base service once. Park at a friendly airbase in range of a supplier with
  capacity. Use `{ "act": { "service": true } }` or `no-agentic call act service=true`. Only single
  player and the host can request service. Lint and the game plugin refuse it on a group or `--join`
  client because the game's supplier search runs on the server. The game applies its normal mission
  costs and sortie bonus. An `ok` reply means the supplier processed the request, even with full
  stores, when `rounds_supplied` is false. Service does not repair airframe damage.
- `rearm=true` refills the selected station in place, offline only. Select a station first. The game
  applies this refill locally, so even a multiplayer host cannot use it. `call act rearm=true`
  returns `count`, the increase in total ammo including rounds still loading (zero if full). The
  framework logs `Rearmed station 3: count=1, reactivated=1` when one inactive object on station 3
  becomes active again. `examples/actions/custom_loadout.scenario.jsonc` waits for that same object
  after `{ "act": { "rearm": true } }` and checks `own.station.ammo` separately.
- `target=<UniqueName>[,<UniqueName>...]`: the units become the whole target list in that order,
  each needing a HUD marker. `target=all:<kind>` targets every HUD-marked live unit of kind
  `missiles`, `aircraft`, `vehicles`, `ships` or `all`, refused when none are marked.
- `fire=<s>`, `flares=<s>`, `chaff=<s>` and `jammer=<s>` hold that button for sim seconds, at
  most 30. `jammer` is the radar ECM countermeasure, against ARH and SARH seekers. A countermeasure
  hold runs with none left too, as a player's can.
- A fire hold works like the game's held trigger: a missile station launches again each time its
  fire interval passes, so the examples' `fire=0.2` is one AAM3 and `fire=1` is a ripple. The hold
  ends early once another station is selected or its guided missile loses its target.
- `gear=up|down`, `eject=true`.
- `click=<name>` left-clicks the centre of the active UI graphic of that GameObject name (`call ui`
  lists them) through the EventSystem, as a mouse click there would: pointer down, up and click on
  whatever a raycast at that point hits first. Of several graphics with that name it clicks the
  first a raycast at its centre reaches; to pick one of them, end the name with its parents as
  `call ui` prints its path, `click=<Parent>/<name>`, which matches only a graphic whose path ends
  in those whole names, and a whole path picks its own graphic before deeper ones that end the same
  way. When several share that whole path, as a row of buttons a mod makes in one loop does, end
  the name with a count from 1, `click=<name>[<n>]` or `click=<Parent>/<name>[<n>]`, for the nth of
  them that is active, in the order Unity's Hierarchy window lists them (scenes in load order with
  DontDestroyOnLoad last, parents first, siblings in their order); a name followed by `[`, a whole
  number and `]` is always read as a count. A `ui` list or `watch` refuses a count, since it reads
  every graphic of the name. A handler that cancels the press cancels the click. A Button, a Toggle
  or an airbase's map icon reacts, with the game minimized and without the foreground, and an
  observer may click. Game code that reads the pointer itself does not see it: a unit's map icon and
  waypoints (`Input.mousePosition`) and map panning (the Input System's pointer from 0.35.4)
  (`examples/fixture/click_button.scenario.jsonc`;
  `click_by_path.scenario.jsonc` picks one of two same-named buttons, `click_by_count.scenario.jsonc`
  one of them by count).
- `map=open|close` opens or closes the full map with the Map key's own calls (DynamicMap's Maximize
  and Minimize), with the game minimized and without the foreground, and an observer may use it;
  `map_open` reads which (`examples/actions/open_map.scenario.jsonc`). It is refused while the
  scoreboard is open or when the game doesn't let the map open.
- `map=open zoom=<1..40> center=unit:<UniqueName>|unit:own` sets the full map's zoom and pan at
  once, to frame an area for a picture. Each is optional, and the map may be closed or already open
  (`examples/actions/frame_map.scenario.jsonc`).
  - `zoom` is the zoom level `map_zoom` reads: the map panel shows 81.92 km across divided by it, so
    1 shows 81.92 km, 4 shows 20.48 km, 16 shows 5.12 km and 40 shows 2.05 km. To frame an area,
    divide 81.92 by its width in km. The game's wheel stops at 1 and 40, so lint refuses a value
    outside them. The map opens at 2. The step is refused while the notches of an `input` `scroll`
    are still rolling.
  - `center` pans the map so that unit's icon is in the middle of the panel, and the map stays there
    while the unit and the player move. Without it, a newly opened map follows a point 5 km ahead of
    the player's aircraft, which puts the aircraft itself off the panel above about zoom 8: pass
    `center=unit:own` to see it. An enemy's icon is where the player's side last tracked it. An
    observer has no `unit:own`. The step is refused, with the map left as it was, when the unit is
    not alive, has no icon on the player's map or is too far off the map for the game to pan to.
  - `input` pans and zooms the same map from there: a left `drag` pans it (game 0.35.4 or later) and
    a `scroll` zooms it about the middle of the panel, 5% a notch, so a centred unit stays centred.
    Use `input` when the check is about the mouse, and this step when it only needs the view.
  - Pass both for a picture that repeats: an open map keeps whichever one a step leaves out.
- `hold=<action> dir=+|- seconds=<s>` holds a button on the framework's Rewired controller, for a
  check whose subject is the input path itself. Any of the game's Rewired actions holds as a button,
  one per direction. The game and any mod read it through `GetAxisRaw` and `GetCurrentInputSources`
  as a physical button bound to the action (source `Custom`, element `Button`, which Throttle
  Detents counts as a key), from the next frame (`examples/fixture/held_throttle.scenario.jsonc`).
  `hold=<axis> value=<-1..1> seconds=<s>` holds an axis instead (Pan View, Tilt View, Zoom View,
  Pitch, Roll, Yaw, Throttle; element `Axis`), as a stick held at that deflection; with `fly`
  engaged the autopilot overrides Pitch, Roll and Yaw, so leave it at `mode=off`
  (`examples/actions/held_axis.scenario.jsonc`). Both work with the game unfocused. `lint --list`
  names the game's own actions and the axes. A hold refuses three of the game's actions:
  `VoteKickYes` and `VoteKickNo`, which vote on kicking a player, and `TacviewToggleRecording`,
  which records to a file outside the run folder.
  - A control a mod adds to Rewired holds as a button too, by its action name:
    `{ "act": { "hold": "Some Mod: Open Menu", "dir": "+", "seconds": 0.2 } }`. It works while the
    mod's own key map is switched off. Lint can't see a mod's actions, so for any name that isn't
    the game's own it prints a warning with the closest ones and still exits 0. In game, a name
    Rewired doesn't have ends the run INCONCLUSIVE `setup:` with every name it has, the mods'
    included. Rewired reads its action list once, as the game starts, so a mod adds its actions
    before that, in a prefix on `InputManager_Base.Awake`. When two actions share a name, the hold
    presses the first, as Rewired's own lookup by name does.
  - A hold never reaches a mod that reads the key itself. `input key=` reaches one that reads
    `UnityEngine.Input`. Neither reaches one that reads only Rewired's keyboard
    (`ReInput.controllers.Keyboard`).
  - The axis goes back to 0 when the hold ends, as a stick does when let go. The game's throttle
    settings decide what a Throttle value does. With the absolute throttle, it takes a step under
    0.5 at once and runs a larger one at its own rate, one full range a second; with the negative
    range on, the axis from -1 to 1 spans the throttle from 0 to 1. With the relative throttle, any
    value past 0.1 either way moves the throttle at that rate, and the throttle stays where it is
    when the axis returns to 0 (`examples/actions/throttle_axis.scenario.jsonc`,
    `examples/actions/relative_throttle.scenario.jsonc`).
- `"throttle_settings": { "relative": true, "negative": false }` at the top level holds the game's
  relative throttle and negative throttle range settings (`ThrottleUseRelative` and
  `ThrottleUseNegative` in PlayerPrefs) for the run, either or both. The plugin sets them in the
  game's memory each time the game reads its settings, and never writes PlayerPrefs, so the player's
  own settings stand after the run. A setting the scenario leaves out keeps the player's value. The
  settings hold for the whole session, an owner's takeover included, so a person who takes over
  flies with them. Every game of a group with the plugin gets them. A game build where the plugin
  can't hold them quits at once, and the run ends INCONCLUSIVE `harness:`.
  - A hold is refused while an earlier one is still down, and an act step doesn't wait out its hold,
    so separate taps need a wait between them.
  - The game's Rewired dropped the held button while the window lacked focus (its
    `ignoreInputWhenAppNotInFocus`), so a hold lifts that setting for its length, InputLock still
    holding the physical keyboard, mouse and joysticks off.
  - A fly hold pins the throttle, so leave it off while holding Throttle.
- About a second after `eject=true`, `own` leaves the sample (a crash wreck stays, `alive` false),
  so check the `eject` event rather than `own.alive`. Aircraft controls resume once you have a new
  aircraft.
- Stopped at an airbase of the player's side, `eject=true` is the game's end of a sortie (its Eject
  key there): the game returns the aircraft to the side's inventory, and `returned` follows the
  `eject`.
- Each refusal says what to do instead: gear safety, no target for a guided missile, what
  countermeasures the aircraft carries.
- `fire` refuses a guided missile, one neither boresight nor laser guided, while the target list is
  empty, since the game would launch it unguided at a point 50 km ahead. A scenario with nothing to
  shoot at spawns a target ahead, waits for its contact and targets it, as the refusal says: `spawn`
  with a negative `back_m` and a `name` (and `speed_mps` for an aircraft), a `wait` on
  `contacts.<name>.live`, then `act target=<name>` (`examples/actions/fire_at_target.scenario.jsonc`
  against an aircraft, `examples/actions/hostile_vehicle_contact.scenario.jsonc` for a ground
  vehicle's contact).

`spawn kind=aircraft|vehicle|ship type=<jsonKey> faction=<name> back_m= left_m= name=` places a
mission unit facing the player's heading (`catalog kind=vehicle` and `kind=ship` list the types):

- An aircraft also takes `down_m` and `speed_mps` and needs a faction; its AI starts in combat.
- An aircraft also takes `livery=<name>`, a livery from its own list as the aircraft menu names it;
  a wrong name is refused with the list.
- A vehicle sits on the ground and a ship on the sea, both holding position. Either may leave
  `faction` out to be an inert unit with no HQ.
- A ship normally refuses a point on land. With `nearest_sea=true` it keeps a sea point or takes the
  nearest sea sample: the game checks terrain on 64 bearings every 250 m out to 25 km. If none
  qualifies, the step refuses. This checks the centre, not clearance for the whole hull.
  `--save-mission` leaves these ships out because it has no terrain. Lint warns if a ship starts
  under a stationary player without this option, including after immediate checks. Other offsets
  depend on the player's position and heading at the step.
- A ship also takes `air_defence=false`, which keeps its point defence guns and SAMs off aircraft
  and missiles for its life, so a missile fired at it can land. Every shot of a ship's turrets and
  its fire control goes through the game's `WeaponStation.Fire` (Turret.cs:853, FireControl.cs:130),
  and the plugin skips each one at an aircraft or a missile; the turrets still pick and track
  targets, and the ship still fires at ships and ground units. `true`, the default, leaves it as the
  game spawns it. `--save-mission` carries the ship with its air defence on
  (`examples/actions/ship_air_defence_off.scenario.jsonc`).
- A supply vehicle or ship also takes `supply_kg=<kg>`, what is left in its ammunition store, from 0
  to the full store its type spawns with. A type with no store is refused by name, with the types
  that have one. `truth.units.<name>.supply_kg` reads it back
  (`examples/actions/low_supply_truck.scenario.jsonc`). The game sends the store only when it
  changes, so a client that joins after the spawn sees a full one. A unit `--save-mission` carries
  has a full store too.
- Its name keys `contacts.<name>` and `act target=` like a mission unit's.

`track unit=<UniqueName>` gives the player's side a live track on that unit from now on, at any
range, for a target its own sensors haven't found, such as a ship tens of kilometres out. Once a sim
second it reports the unit through the game's own `FactionHQ.CmdUpdateTrackingInfo`, the call the
player's warning receivers and laser designator make, which a mission's Reveal Unit outcome also
feeds (FactionHQ.cs:2032), so `contacts.<name>` reads live with the unit's true position and
`act target=` and a missile's datalink can use it. It earns no recon reward, since that comes only
from a sensor's detection. The contact is written past the sample's 32 nearest, so a busy mission
can't crowd it out. `track release=<UniqueName>` stops the reports, and the contact goes outdated 4
s after the last unless the side's own sensors see the unit by then; beyond the 32 nearest it leaves
the sample at the release. It is refused for scenery, which is never a contact, for a unit of the
player's own side or with no faction, which is always a live contact, and before the player has a
side (`examples/actions/long_range_ship_track.scenario.jsonc`).

For a stale-track check, try a ship about 55 km away. At 30 km the player's own sensors can keep
`SmallCarrier1` live after release.

When a held track ends without a release, `track_end` records `unit` and `reason`: `destroyed` if
the disabled unit reports that state, `disabled` otherwise, `despawned` if the unit is already gone,
or `restart` when a restart is requested. An explicit release writes no `track_end`. A restart from
the menu or a step writes `mission_restart` after the old tracks end. Their losses stay in the trace
but checks and records see only losses after that boundary unless they ask for `reason=restart`.
That filter sees the holds ended by the latest restart in the check's window.

After leaving the aircraft, `respawn` puts the player in a new one at a friendly airbase. Use
`no-agentic call respawn "airbase=Sandrift Airbase" aircraft=Multirole1`, or this scenario step:

```json
{ "respawn": { "airbase": "Sandrift Airbase", "aircraft": "Multirole1" } }
```

Use `respawn` in single player or on the host. Lint and the plugin refuse it on clients because a
client can see the old aircraft disabled before it learns that the game returned it. The mission
must allow respawning. Close the aircraft menu and let any pending spawn finish first.

Choose a friendly `airbase` by UniqueName or an unambiguous DisplayName. An exact UniqueName wins.
The base needs a free hangar for the `aircraft` jsonKey. The player must already own that airframe.
A parked eject returns it to the player's inventory, so wait for `returned` as in [the respawn
example](../examples/flight/respawn.scenario.jsonc). The step waits for the game to remove the
returned aircraft before it requests another.

The step sends one request through the game's aircraft menu path with the default loadout, full fuel
and the first livery. It never buys an airframe or retries a refused request.

`call respawn` answers `accepted` when the request starts. A scenario step then waits for
`respawned`, with the airbase's UniqueName in `airbase`, the aircraft `type` and the events `bound`.
It arrives once observation and the flight HUD both follow the new live aircraft. A refusal after
acceptance, or no new binding within 55 wall seconds, writes `respawn_failed` with `airbase`, `type`
and `refused`. The step ends INCONCLUSIVE on refusal or after 60 wall seconds with neither event.
The mission clock, marks and spawned units carry on. Saved missions can't hold `service` or
`respawn`.

In offline single player, a `restart` step answers accepted, reloads the mission
(`MissionManager.RestartMission`) and waits for the `mission_ready` event, whose `bound` lists every
subscription bound on the new aircraft. Spawns go with the old mission, so their names may be used
again after it. A `log` condition can read across the restart with `since`. Events and numeric
checks still need marks from the new mission.

In a group, on a `--steam-mp` host or on a `--join` client, lint and the plugin refuse `restart`.
The game restarts in offline single player and disconnects every client. If a mission runs in single
player under `--steam-mp` or `--join`, the plugin quits and the run reports `INCONCLUSIVE harness:`.

Every run locks the player's input (`input_locked`, `input_released` in the trace). A key or mouse
press in the game window writes `human_input`, which the story tells and the verdict never reads,
since the lock keeps it off the aircraft. `examples/actions/` and
`examples/fixture/eject_restart_crash.scenario.jsonc` hold scenarios to copy from.

## Game AI

- The templates `hostile_fighter` (Bandit1, a Boscali Fighter1 9.2 nm ahead flying at the player)
  and `ground_threats` (SAM1, a radar SAM site 10.3 km ahead, and AAA1, a gun 3.8 km ahead on the
  player's track) give opponents that fight on their own, each starting just outside its reach of
  the player's KR-67. A Fighter1's radar finds the KR-67's small radar return only at 15.7 km, a
  RadarSAM1's at 9.8 km. `docs/WRITING-SCENARIOS.md` "Start opponents just outside their reach" has
  when each fires.
- `ai pin=<UniqueName> target=<UniqueName|own>` holds a fixed-wing AI's target. It never gives its
  side a track, so it is refused until that side tracks the target (`truth.seen_by_enemy` for
  `own`).
- `ai path=<UniqueName> points=x,z,alt_m[,speed_mps];...` flies it through global points in order,
  then round the last. A point's speed is held with up to full throttle; with none it holds cruise.
  A pathed aircraft neither fights nor evades. A point counts once it passes within 1 km, measured
  level.
- On an AI helicopter (AttackHelo1, UtilityHelo1), `ai path` flies the helicopter autopilot its
  combat AI flies with, at its own speed, so its points take no speed. A point counts once it passes
  within 100 m, measured level, and it hovers at the last point. `ai release` hands it back to its
  own combat AI. `ai pin` and `route` refuse a helicopter.
  `examples/ai/helicopter_path.scenario.jsonc` flies one low over the sea and records its height and
  position at each point.
- `ai unit=<UniqueName> route=true "points=x,z,alt_m;..."` guides one intact, airborne fixed-wing AI
  aircraft of a faction in single player or on the host. In `No Target` the pilot follows 1 to 16
  global points in metres, altitude above sea level. The stock pilot controls speed, fights and
  evades. `truth.ai.<UniqueName>.points_reached` counts points in order within 1 km horizontally.
  After the last point the pilot keeps steering toward it.
- `ai unit=<UniqueName> route=false` clears the route. Only one aircraft can have a route at a time.
  A new route for that aircraft resets progress. Damage, fuel at or below 20%, leaving combat AI,
  `ai path` on that aircraft or a restart ends the route. The route blocks only idle landing, never
  emergency ejection. The idle timer keeps counting, so the pilot can head home as soon as the route
  ends.
- `ai release=<UniqueName>` drops pin, path and route together.
- `ai unit=<UniqueName> hold_fire=true|false` stops or restores the pilot's own firing
  (`spawn ... hold_fire=true` sets it at the spawn). It holds the pilot only: turrets and point
  defence still fire.
- `ai unit=<UniqueName> fire=<s> target=<UniqueName>[,...] station=<i>` fires that station at those
  targets on order, hold fire or not; `flares=<s>`, `chaff=<s>` and `jammer=<s>` hold those buttons.
- `ai unit=<UniqueName> damage=<part|all> amount=<0..1>` damages an AI aircraft's parts through the
  game's own damage, as `act damage=` does the player's. On a `--steam-mp` host it also takes a
  `playerControlled` slot's UniqueName, the aircraft a joining player flies.
- Without a route, an aircraft on its combat AI that finds no target for 15 s heads home
  (`Joining Pattern`). A pin is refused there, and on a path, since nothing would read it. An
  unarmed aircraft always heads home, and with no runway of its side in reach, as over open sea, its
  crew ejects. See `docs/WRITING-SCENARIOS.md`, "Keep a target flying".
- `analyze target=<UniqueName>` judges a shot from the selected station with the game's CombatAI:
  opportunity, threat, intercept, range, angle, `valid` and `why`. It is refused like `act fire` for
  a safety or no ammo, and for a target the player's HQ has no accurate track on. The named check
  `{ "shot_valid": "<UniqueName>" }` reads the latest analyze of that target.
- `call suggest` answers what the game's AI would pick for the player.
- `examples/ai/` holds scenarios to copy from.
- `python tools/make_missions.py` sets the player's aircraft in `templates/airborne.mission.json` (a
  KR-67 Ifrit, `Multirole1`, with the game's default loadout: stations 0 gun, 1 AAM-29 (`AAM2`) x6,
  2 IRM-S2 (`AAM3`, IR) x2) and regenerates `hostile_fighter`, `ground_threats`, `runway_start`,
  `hangar_start`, `hangar_strike`, `menu_start` and the two group templates from it, each measured
  distance beside its number. Change it there, never a mission by hand.

## Flight

- The header's `"wind": { "speed_mps": 20, "from_deg": 270 }` sets the mission's steady wind for the
  run: `speed_mps` in metres per second, `from_deg` the compass bearing the wind blows from (270 is
  a westerly, blowing east), as a weather report gives it. The runner writes them into the staged
  copy's `environment` as `windSpeed` and `windHeading`, which the game reads as the bearing the
  wind blows toward, so a scenario never copies a template to set them. The mission's turbulence and
  random heading stay as it has them (0 in every template). Lint refuses a speed below 0, a bearing
  outside 0 to under 360, and a `builtin:` mission or `--join` run, which stage no mission file.
  `own.tas_mps`, `aoa_deg` and `sideslip_deg` are measured against the air, `own.gs_mps`,
  `own.track_deg` and `own.vel_mps` against the ground.
- `fly mode=hold` flies a fixed-wing exactly (altitude, heading, throttle). The heading is the
  ground track: in a crosswind the nose crabs into the wind, wings level, so `own.track_deg` holds
  the heading and `own.hdg_deg` sits off it by the crab angle (about 4 degrees for 20 m/s across at
  280 m/s). It aims at the altitude 5 km ahead, and toward an altitude far below it lowers that aim
  as a `pitch_deg` dive does (under Cinematic staging), so a large descent pushes over with the
  wings level; a climb aims at the altitude at once. While the load is negative, in any hold, it
  rolls the wings level rather than banking toward the heading, since under negative g a bank turns
  the jet away from it. `examples/flight/altitude_hold` descends 2,000 m from level flight and from
  a climb. A hold sets its throttle at once, a step the engine's rpm and afterburner then follow at
  their own spool and easing rates; `throttle_ramp_s=<s>` (above 0, at most 30) moves it instead in
  a straight line from the throttle the inputs hold now to `throttle` over that many sim seconds, so
  `fly mode=hold alt_msl_m=3000 hdg_deg=90 throttle=1 throttle_ramp_s=3` after a hold at
  `throttle=0` moves the throttle from idle to full over 3 s.
- `fly mode=path hdg_deg=320 agl_m=150 throttle=0.35` follows terrain in an airborne fixed-wing
  aircraft. It drives the player's stick and throttle through the game's input filter each physics
  step, without AutoAim. It takes a live pilot. The game's blackout still cuts stick authority.
  - Give `agl_m` (20 to 5000 m above ground), `throttle` (0 to 1, constant, not a speed target)
    and exactly one direction: `hdg_deg` (0 to 360, nose heading clockwise from north),
    `turn=left|right` (keep turning at the available bank), or `x` and `z` (global metres,
    each from -1000000 to 1000000). The point sets a new bearing each step. It does not stop or
    switch modes on arrival. Wind can move the aircraft off the line.
  - `bank_deg` caps requested bank (1 to 85 degrees, default 60). `max_g` caps requested normal
    load (1.5 to 9 g, default 6, with a minimum command of -0.5 g). A level turn needs
    `1 / cos(bank)` g. Pitch reduces the lift available for a turn. The controller levels the
    wings for a full pull or a negative load and rolls upright before pulling if inverted.
    Within about 0.57 degrees of vertical, bank is ambiguous. It commands `max_g` for a positive
    vertical load request and -0.5 g otherwise. Bank and load can overshoot as the aircraft responds.
  - `floor_m` (10 to `agl_m`, default 20) is the clearance to defend. Every half second of
    projected travel out to four seconds, the controller samples static ground or sea level along
    the current turn. It aims for `agl_m` at the two-second point, asking for up to 60 m/s climb
    or 45 m/s descent. A projected floor crossing takes priority. Below the floor it asks for
    wings level and `max_g`. This cannot guarantee clearance: steep terrain, obstacles between
    samples, a stall or too little room to pull out can still cause a crash.
  - `fly.mode` reads `path`, as does `own.pilot` while the player state flies the aircraft.
    `fly.alt_err_m` is `own.alt_agl_m` minus `agl_m`.
    `fly.hdg_err_deg` is nose heading minus the requested bearing, wrapped to 180 degrees either
    way and absent in a continuous turn. Another `fly` command replaces the path. `fly mode=off`
    releases it.
- `fly mode=path points=x,z,alt_m,speed_mps;...` flies an airborne fixed-wing aircraft through 1 to
  16 global points in order, each leg at its point's speed:
  `points=27342,-14000,3000,220;12342,-14000,3400,250`. It takes no other argument.
  - `x`, `z` and `alt_m` are metres, the altitude above sea level. `speed_mps` is metres per second
    past the ground, climb and descent included, so `own.gs_mps` reads it only in level flight. Every
    point needs one (1 knot is 0.514 m/s). `ai path` takes the same points.
  - It steers as `mode=hold` does, through the game's own autopilot, so `bank_deg`, `max_g` and
    `floor_m` don't apply. It flies straight at the point, not along the line between two points, and
    closes about two thirds of a height difference every 5 km. It does not follow the ground: only
    the autopilot's own terrain avoidance acts, so give each leg an altitude that clears it.
  - A point counts as reached within 1 km of it, measured level, whatever the altitude and speed. The
    jet then turns for the next one. Space points well beyond the turn: a point inside the jet's
    turning circle can be circled and never reached. Don't send it straight back the way it came:
    offset the point so the turn is a few degrees short of 180.
  - After the last point the jet flies straight on, holding the bearing it had to that point when it
    reached it and the point's altitude and speed, until another `fly` command or the end of the run.
  - The throttle holds the speed as `ai path` does: half throttle at the speed asked, idle at 5 m/s
    over it and full at 5 m/s under it. A steady leg therefore sits up to 5 m/s off.
  - Each point reached writes one `fly_point` event, which `story.md` prints: `point` (from 1),
    `speed_mps`, `speed_err_mps` (that minus the speed asked), `speed_off_s` (sim seconds of the leg
    spent more than 5 m/s off, with the throttle at idle or full) and `alt_err_m`. A speed the jet
    can't hold changes nothing else: it flies on at the speed it has, so check the event
    (past the last point, `own.gs_mps`).
    `{ "check": { "event": "fly_point", "point": 2, "speed_err_mps": { "between": [-10, 10] } }, "within": 150 }`
    fails if point 2 is reached too fast or too slow, or not at all.
  - `fly.mode` and `own.pilot` read `path`. `fly.alt_err_m` is `own.alt_msl_m` minus the next point's
    altitude, and `fly.hdg_err_deg` is nose heading minus the bearing to it, or past the last point
    minus the heading held.
  - It is refused on a helicopter and a tiltwing, and on the ground.
    `examples/flight/path_points.scenario.jsonc` flies a Vortex through four points.
- `fly mode=gun target=T1 throttle=0.5` points the selected gun's lead on a unit, through the same
  stick, throttle and limits as `mode=path`, in an airborne fixed-wing aircraft with a live pilot.
  It never fires: fire with `act fire=`. Select the gun first with `act station=<i>`. The command
  refuses a station that is not a fixed forward gun (a missile, a bomb, a turret).
  - Give `target` (a live unit's UniqueName, not the player's own aircraft) and `throttle` (0 to
    1, constant). `bank_deg` (1 to 85, default 60), `max_g` (1.5 to 9, default 6, with a
    minimum command of -0.5 g) and `floor_m` (10 to 5000 m above the ground, default 20) work as
    in `mode=path`.
  - The lead point is the game AI's own for its guns: the lead time from the gun's muzzle speed
    and the game's bullet drag model, then the target's velocity and acceleration over that time,
    raised by the bullet's drop. The gun line is the mean direction of the station's guns.
  - Each physics step banks toward the lead point, up to `bank_deg`, and pulls the gun line
    onto it, a slice turn when the limit stops the bank short. A lead that stays below the wings
    even at the limit gets a bank that puts it straight below and a push, when that bank is
    within the limit. A lead on the wing line at the limit is out of reach of the pull; raise
    `bank_deg` to track a target that needs more bank. The pull asks for 1.5 degrees per second of pitch rate per degree of elevation error,
    plus an integral within 5 degrees of the lead that removes the steady error of a line of
    sight that keeps turning. Any load up to `max_g` is available for that pull, not only the
    `1 / cos(bank)` of a level turn, which caps a path's turn at 75 degrees of bank to 3.9 g.
    Within 2 degrees the bank holds, and within 5 the rudder trims the last error sideways.
  - A projected floor crossing takes priority, with the path's wings level pull. The floor is a
    recovery, as in `mode=path`, not a clearance guarantee.
  - `fly.mode` and `own.pilot` read `gun`. `fly.boresight_err_deg` reads the degrees between
    the gun line and the line from the gun to the lead point, from the last physics step. Read
    the range from `contacts.<name>.range_m`, and the gun's range from `analyze`'s
    `max_range_m`. Count a sample only while `contacts.<name>.live` is true, since a lost
    track keeps its last range. When the target is destroyed or disabled, or another station is
    selected, the aim lets go and `fly.mode` reads `off`. Another `fly` command replaces it.
  - The aim never avoids the target. Chasing a slower one closes to a collision, so end it at a
    minimum range with another `fly` command, as the example does at 300 m.
- On a helicopter, `fly mode=hold hdg_deg=30 alt_agl_m=150` asks the game's hover controller to stay
  over the starting point on heading 030 at 150 m above the ground. The height must be above 0 and
  at most 1,000 m. The controller sets the collective, so leave out `throttle` and
  `throttle_ramp_s`.
  - Add `pitch_deg=5` for a nose attitude (positive up, -89 to 89 degrees). Each physics step aims
    along that direction from the current position. Expect drift, especially with a compound
    helicopter's pusher. Both forms report `fly.alt_err_m` as radar height minus requested height
    and `fly.hdg_err_deg` as signed heading error.
  - `fly mode=takeoff hdg_deg=30 alt_agl_m=150` starts on the ground and hands over to the heading
    hold above 20 m AGL. `fly mode=land` starts in the air and takes no target. The game picks a
    vertical landing point at the nearest suitable friendly airbase. The command refuses an
    unavailable point and parks the helicopter after touchdown. See
    `examples/flight/helicopter_hold.scenario.jsonc`.
  - A helicopter can hold a height it cannot climb back to vertically. With the default loadout and
    full fuel, the stock Chicane held 150 m at the start, then ran out of power for the climb after
    landing. It peaked near 108 m and descended at full collective (`own.inputs.throttle` = 1). The
    example starts at half fuel and reached 148 m on the same climb. Check the load and rotor speed
    before changing the controller.
  - The panel's Hold here uses the current heading and radar height. Takeoff asks for 150 m. Land
    has no airbase picker. Helicopters have no taxi state, and the game's helicopter combat state
    leaves an event callback attached when it exits, so `fly mode=taxi` and `fly mode=ai` are
    refused.
  - Heading hold uses the game's auto-hover filter at 1 m AGL and above when the aircraft has one.
    Pitch and face holds turn it off. Holds request flight assist off. Release with `fly mode=off`
    before a stick test. At 1x, `examples/flight/helicopter_pitch.scenario.jsonc` requests
    `act hold=Pitch value=-0.25 seconds=1`, waits for demand and release in `own.ctl.in.pitch`, and
    records `own.ctl.out.pitch`, `own.pitch_rate_dps` (positive nose up) and `own.pitch_deg`. It
    requires at least 20 samples spanning 0.9 s of input, no gap over 0.1 s through release and a
    95th percentile sampling cost at most 2 ms.
  - Lint checks known stock types from the header's `aircraft`, the mission's single player slot or
    a later hangar selection. A group's `spawn_at.aircraft` counts only after earlier peers have
    taken all mission slots. Opening the hangar, `act click` and `input` with a key, button or drag
    clear the inferred aircraft type because the menu can launch another aircraft. The plugin checks
    the actual autopilot. A tiltwing allows only `fly mode=off`, because its controller steers
    toward a waypoint, ignores the aim direction and changes flight assist.
- `fly mode=hold face=<UniqueName> alt_agl_m=<m>` holds a helicopter's nose on a live unit, and
  `fly mode=hold x=<x> z=<z> alt_agl_m=<m>` on the ground at a global point, or the sea where there
  is no land. The hold calls the game's own `AutopilotHelo.BoresightAim`, which the game's
  helicopter combat AI uses to aim a boresight weapon. It yaws and pitches the nose onto the target,
  holds the wings level and sets the collective toward `alt_agl_m` metres above the ground, above 0
  and at most 1,000. Lint names a `face` unit as it names a `target` and checks the numbers.
  - It flies helicopters only. A fixed-wing or tiltwing autopilot cannot hold this direction.
  - The nose aims at the unit's centre with no lead, so it is meant for a ground unit standing still
    or slow. A destroyed unit leaves the nose on its last position.
  - Pointing the nose down at the target also tilts the rotor toward it, so the helicopter drifts
    forward while it faces. A compound helicopter's pusher propeller drives it forward too.
  - `fly.boresight_err_deg` reads the degrees between the nose and the line to the target, present
    only during a face hold (and during `fly mode=gun`, for its gun line and lead point). Require it under a tolerance before `act fire`.
    `examples/flight/face_target` turns a Chicane's nose onto a truck about 100 degrees off it, then
    onto a ground point, and holds each within 3 degrees.
- For fixed-wing aircraft, `fly mode=ai [target=<UniqueName>]`,
  `fly mode=takeoff alt_msl_m= hdg_deg= throttle=`, `fly mode=land [target=<airbase or carrier>]`
  and `fly mode=taxi` hand the player's pilot to the game's own combat, takeoff, landing and taxi
  AI.
- `ai` picks targets, fires and evades on its own, in the air only. Its `target` is held as `ai pin`
  holds one, refused until `contacts.<name>.live`.
- `takeoff` runs from a runway (the `runway_start` template parks the player on Sandrift Airbase's)
  and ends in that hold at 75 m above the ground, gear coming up.
- `land` flies to the nearest airbase of the player's side, touches down, brakes to a stop, and
  stays in the game's parked state with zero throttle and full brakes once stopped on the ground. It
  also ends if the aircraft is destroyed, so check `own.alive` and damage, not `touchdown` alone.
  - `target=` lands at the airbase it names instead: an airbase by its UniqueName or its name on the
    map, or a carrier by its ship's UniqueName. It must be the player's side's, with a runway the
    game's landing AI would take for this aircraft. Otherwise it's refused with the reason: not the
    player's side's, a carrier deck too short to stop an aircraft with no tail hook, or runways too
    short. If the player's side has lost it by the landing's next search for an airbase, every 10 s
    until it turns final, the landing ends and the pilot is given back.
  - On a carrier the aircraft counts as stopped once it's stopped relative to the deck, while
    `own.gs_mps` still reads the ship's speed.
  - A later `fly` command, any `act hold`, an owner takeover, an eject, a restart or the end of
    the run releases parking; unrelated actions leave it braked.
  - Give it room for a straight-in approach (`examples/flight/landing` holds 19 km out first): from
    7 km out at 3,000 m the game's landing state once stalled away from the runway.
  - The landing AI turns final only on its 2 s tick, while the point it steers for lies behind the
    jet. From the extended centreline that lasts under 100 m of flight, so it turns final there only
    now and then, flying a circuit of about 50 s otherwise. Handed over flying straight at its
    aim point (3 turning radii before touchdown on the glideslope: 5.1 km out for a Multirole1) from
    40 to 50 degrees off the runway's course, it turned final there (`examples/flight/sortie`).
  - `own.land` reads the approach against the runway the landing AI picked, in metres from its
    touchdown point (the start of a runway of 500 m or less, a carrier's deck among them, and 20 to
    300 m into a longer one), present only while the game's landing state flies the pilot:
    `lateral_m` right of the centreline (negative left), `glideslope_m` above the AI's glideslope
    (negative below), and `to_touchdown_m` short of the touchdown point along the runway (negative
    past it). A moving deck is measured where it is, not where the AI leads it to. `glideslope_m` is
    the game's measure by distance over the ground, so off the centreline it reads lower than the
    error the AI steers by. A circuit's downwind leg can pass through a `to_touchdown_m` band too,
    abeam the runway and kilometres off the centreline: a Multirole1 circling a carrier crossed
    1,500 to 2,000 m about 5,400 m off it. To require a lined-up approach, wait for `all` of
    `own.land.to_touchdown_m` `between` 1500 and 2000 and `own.land.lateral_m` `between` -1000
    and 1000. The lateral window rejects that downwind pass, though a position alone does not prove
    the jet is on final. Then require `all` of the same distance band and a tight `lateral_m` band
    around 0: the `require` reads a fresh sample, so it rechecks both on that one sample.
- `taxi` runs on the ground at an airbase of the player's side:
  - Before the first takeoff, to the end of the takeoff runway nearest the jet, parked there for
    `fly mode=takeoff`.
  - After it, from the runway, by the exit a landing rolled to, to the airbase's service point,
    parked there.
  - From a hangar's spawn point it opens the hangar's doors as a spawn does. The `hangar_start`
    template starts the player where the game spawns a Multirole1 at Sandrift Airbase, in its first
    shelter. Sandrift has no medium hangar; Agrapol Airbase has one.
  - The framework holds it to 12 m/s, under the 12.9 m/s (25 kt) past which a taxi is unsafe (the
    game's own reached 19 m/s), and slows it to 5 m/s through a turn of 45 degrees or more, braking
    for one on its path ahead, since a loaded Multirole1 broke its nose gear taking Sandrift's turn
    onto the service point at 10 to 12 m/s.
- `examples/flight/sortie` runs a whole sortie from the `hangar_strike` template (`hangar_start`
  with 6 AAM-29, 2 IRM-S2 and 8 GPO-500 guided bombs): taxi out, takeoff, a strike by `fly mode=ai`
  held to an unarmed Cricket and then to a spawned munitions truck, picking each weapon, when to
  shoot and how many bombs, the pilot taken back with a hold at `Breaking Off Attack` (3 s after a
  release the combat AI turns for the nearest airbase), landing, taxi in and `act eject=true` to end
  it.
- `fly.mode` reads `ai`, `takeoff`, `land` or `taxi` meanwhile. `truth.ai.own.state`, `.target` and
  `.weapon` read the AI's intent (`player controlled` once the pilot is back in its own state).
- The HUD's weapon display follows the station the AI picks, and the AI's targets are left
  unselected at the give-back.
- `fly mode=hold|path|off`, a restart, the end of the run, `act eject=true` and the pilot's death
  each give the pilot back.
- While the AI flies, every ejection is refused (the AI's, a mod's, a mission's, the radial menu's),
  and a Warning names the caller. The taxi's own disembark at its stop is logged as Info. A scenario
  testing a mod's eject gives the pilot back first. The AI's turn home to land in `ai` is refused
  with a Warning.
- The combat AI flies roughly: it pulls up to 9 G for a turn home and came close to stalling more
  than once (the combat sortie, watched). Don't read its handling as a mod's fault, and keep checks
  off its flying quality.
- It also did not reliably beat a head-on AAM2 from Bandit1; `examples/flight/survival` measures
  that against a jet held level.
- `examples/flight/` holds scenarios to copy from; `sortie` runs taxi, takeoff, the combat AI and a
  landing in one.

## Time and sampling

- `{ "time": { "scale": 4 } }` sets sim speed through the game's `TimeScaleManager.Scale`, like its
  camera tool. Any number from 0 to 4 is valid: 0 pauses, 1 is normal, 4 requests four sim seconds
  per wall second. `call time scale=4` does the same in a launch session.
- `no-agentic run` plays at 4x by default, switching after the first `wait`, or at mission ready when
  that wait's `timeout` is over 60 s or there is none. It holds 1x around `perf` brackets,
  `screenshot`, `slices` and `restart` steps (decision 10 in `docs/DESIGN.md`).
  - Override: `--realtime` or `--speed <n>` (above 0, up to 4) on the command line, `"speed"` in a
    scenario.
  - 1x by default for `fly mode=ai`, held `act`s and groups.
  - Nothing is injected into a scenario with its own `time` steps, nor from a `freeze` through its
    `unfreeze`.
- The `Speed:` line in the story and the digest also says what the run really played at, for example
  `Played at 0.61x of 1x asked, over 240 s of running mission.` The first number is sim seconds per
  wall second while the mission ran. Boot, a restart's loading and any time at scale 0 (a pause, a
  `freeze`, the end screen) are left out. The second is the time scale asked for, averaged over the
  same wall seconds, so a run that mixes 1x and 4x is held to what each stretch asked for.
  - Below 0.9x of what was asked, the line adds `Slow:`, and suggests `--headless` when the command
    takes it and no step takes a picture or video or measures frame time. It is a note only: it
    never changes the verdict or the exit code.
  - A mission that runs only a few seconds can read slow from the hitch as it starts.
  - `verdict.json` holds the same under `speed.played`: `realised`, `asked`, `running_s` and
    `note`. It is null when no mission ran, and a group's is its host's.
- Holds, waits and step deadlines remain sim seconds, except between a `freeze` and its `unfreeze`.
  The run timeout and the 5 wall-second stall check use wall time. A group refuses `time`.
- Lint adds up the minimum wall time for `sleep`, `hold` and `for` at the planned speed of each
  step. At 4x, a 300-second check needs at least 75 wall seconds, or 300 inside a `perf` bracket.
  A first `wait` with a `timeout` up to 60 s also runs at 1x. Leave extra time for boot and for the
  game to run slower than requested.
- Every sample's `mission.step` counts the physics steps completed since the mission started, and a
  restart starts the count again. A command acts on whatever frame the game reads its message in, so
  two runs of one scenario can act a few steps apart.
- `{ "sleep": 3 }` waits three sim seconds without testing a condition. Give it a number above zero
  up to 18,000, optionally with a `label`. It ends on the first sample at least that many sim
  seconds after its first sample. Unlike a short first `wait`, it never holds back the run speed.
- `"sample_hz"` accepts whole numbers from 1 to 100 on wall time, default 10, capped by the game's
  physics rate. A run launches the plugin at `sample_hz` times its speed, so sim-time spacing stays
  as written.
- Use 1 Hz for long observations when brief changes between samples do not matter
  (`examples/observation/long_run.scenario.jsonc`: a 700 s window at 1 Hz).
- A `check`, `require`, `wait`, `sleep`, `log` or `record` step right after another of those on the
  same game starts at the sample after the one that decided the step before, so every sample between
  two consecutive steps is judged by one of them. That holds across tiers: a step on a truth path
  right after a step on player paths or events reads the next sample's truth record, 0.1 s later at
  the default rate. A step's events start after the last record of the sample's frame that decided the
  step before, which that step could read; a bare client's log conditions still read its whole log.
  After any other step, sampling starts at the first record written after the step begins.
- After consecutive commands, event and log conditions read from the first command in the sequence.
  `restart` opens a fresh window at the restart command, not at `mission_ready`. To check a line
  from the reload after an intervening `require`, put a `mark` before `restart` and use
  `{ "check": { "log": "aircraft bound", "source": "My Mod", "since": "reload" } }`
  with that mark's label. The window starts just after the latest matching mark.
- `"since": "launch"` on a `log` condition reads from when BepInEx starts loading plugins, a plugin's
  startup line included, unless an earlier `mark` has the label `launch`, which then counts instead.
  The trace starts when the framework loads, so lines from before that come from `LogOutput.log`,
  which keeps no Debug lines. If that log can't be read, is over 64 MB, or a plugin's name has an
  unpaired `[` or `]` or a space at either end, a step that needs it ends INCONCLUSIVE `harness:`.
  Without `since` a log condition reads only its own window, and a miss names `"since": "launch"`
  when a matching line was logged while the game started.
- In a group, a command on one peer can make another peer log or fire an event before that peer's
  next step begins, so that step's events and log lines start where the first command on another
  peer since its own last step was sent, unless that step is a command, which opens its own window.
  To leave out a line the peer logged after an earlier command, put a `mark` on that peer before
  the sending step and read `since` it.
- Sample gaps over three periods at the requested rate, or over 0.3 s at rates above 10 Hz, end
  windows INCONCLUSIVE. Each sim-time gap segment is divided by its traced scale when above 1, so 10
  Hz wall samples 0.4 sim seconds apart at 4x are valid. Scales below 1 keep the sim-time gap limit.

## Seeded runs

`--seed <n>` on `run`, `launch`, `batch` or `queue` (a queue line takes it too; MCP `seed`), a whole
number from 0 to 2147483647, makes two runs of one seed repeat each other for the first minutes: the
same AI decisions, launches, hits and kills at the same sim times. "How long two runs match" below
has the measured limit. It changes no game value.
Use it for an A/B comparison or a measurement that game-to-game noise would otherwise swamp, and
score a plan over a fixed set of seeds with several runs each rather than one seed's best run.

- **The random stream.** The game draws from one stream (UnityEngine.Random). The plugin seeds it at
  every mission start, before the mission's units spawn, so a `restart` starts from the same seed
  again, and once as the mission starts to load, for what the map's own units draw. Most sound,
  particles, clouds, HUD jitter and the loading screen, whose draws follow the camera and audio rather
  than the sim, draw from a stream of their own. Slow updates that exist before the mission starts (airbases,
  the factions' deployment) get their first call at a phase from the seed instead of one drawn while
  loading.
- **The clock.** While a mission runs every frame advances exactly one physics step, and the time
  scale stays at 1. Sim speed comes from the frame cap instead: `--speed 4` (and the default 4x)
  caps the game at four times the physics rate. A PC that can't render that fast plays slower, never
  differently, and a speed switch changes only how fast the same frames pass, so the runner's own
  `time` switches and a scenario's `time` steps are safe. Vsync is off in that game, in memory only,
  since it would override the cap. Game time stands still while a mission loads, so every mission
  starts at `mission.time_s` 0 and the game's timers round the same way in each run.
- **Captures and fires.** The timer that decides the capture of a building counts wall time in the
  game and game time under a seed, which is the same at 1x. A fuel tank fire damages the parts it
  reaches in order of position, not in the order the physics engine lists them, which changes from
  run to run. The game's check for players who lost Steam, which an offline run has none of, does not
  run, since its wall-clock wait changes which of two fires burns first.
- **Refused.** `--seed` needs offline single player (no peers, `--steam-mp` or `--join`), and
  refuses `--uncapped`, a scenario with `perf` or `slices` steps, since frame times would measure
  its cap, and `video` steps, since a video's own frame rate would change the pacing. A `time` scale
  must give a whole frame rate, a whole multiple of the physics step (1/60 s gives 1/60, 0.25, 1, 4
  among others), and any other is refused.
- **Recorded.** `run.json` holds `seed`. The story's header names the seed and the sim time of each
  mission start that pinned it. Each pin writes a `seed` event (`seed`, `cosmetic_sites`,
  `slow_updates`, and `missing`, the methods it should have changed that this game build lacks or
  that no longer hold the call to change, any of which may split two runs). When `missing`
  isn't empty, after a game update for example, the run's result and its story carry a note that
  names them.
- **Compare two runs.** `python tools/compare_timelines.py <run folder> <run folder>` lists each
  run's game events (warnings, launches, missile ends, damage, destruction, kills and the like, not
  the framework's own) by physics step since its `seed` event, and prints the first difference.
  Exit 0 means the recorded events match, not that every intermediate state matched. Compare the same
  scenario and seed over the same window. `examples/determinism/seeded_shot.scenario.jsonc` runs
  for 60 s. `examples/determinism/seeded_escalation.scenario.jsonc` watches for 600 s. Without a
  player aircraft, this observer sees AI launches and reported kills, not individual impacts or
  damage.

**How long two runs match.** Measured on game 0.35.3 with seed 7, comparing game events:

| Mission | Pairs | Result |
|---|---|---|
| `seeded_shot`, 60 s: one AI fighter against the player | 3, one of them not headless | same to the end, 80 or 81 events |
| A gun fight, 90 s: six AI aircraft and three anti-aircraft guns | 2 | same to the end, 63 events |
| `seeded_escalation`, 600 s | 1 | same for 4.6 minutes (301 events), then one missile's launch range differed by 0.7 m |

Expect a busy mission to split after a few minutes: a small difference in one position grows until
the AI decides differently. The cause of that late split is not known. A run past the window you
compared is one sample, not a repeat.

Known ways two runs of one seed split earlier:

- **A command that changes the sim.** The runner's message lands on whatever frame the game reads it
  in, so `fly`, `act`, `spawn`, `ai`, `config`, `respawn`, `restart`, `freeze` and the like act on a
  different step each run and can split two runs from there.
  `camera` counts too: the game keeps its coordinate origin near the camera, so moving the camera on
  another step rounds every position differently.
- **AI input reads.** The framework's samples read the player's side's tracks on wall-clock frames,
  and the game stores a live track's position whenever it is read, which is where the track freezes
  once it goes stale (TrackingInfo.GetPosition).
- **An outside camera view.** It follows its aircraft on wall time, and the coordinate origin follows
  the camera. The game switches to one when the player's aircraft is lost.

## Measurements

- A header `"measure": true` and `record` steps make a measurement:
  `{ "record": { "path": "own.hp_frac" } }`, or
  `{ "record": { "event": "damage", "field": "hp_frac", "since": "<mark>" } }` for the latest
  matching event's field.
- The named value `max` reads a peak:
  `{ "max": { "path": "own.missiles.1.speed_mps", "since": "<mark>" } }` is the path's highest value
  on the records from the mark to the sample, so it still reads once the path is gone, as a
  missile's is after it hits. Any number path works, the truth tier's included, as a `record` or as
  a check with one comparator. It needs `since`. It reads only the samples, so a peak between two
  samples reads as the higher of the two; raise `sample_hz` for a sharper peak.
- A measurement needs no check. Requires, waits and gates still fail closed, and a check still
  FAILs. A run whose steps all held ends MEASURED (exit 0) with each record in the verdict's reason,
  the digest and `story.md`, and with its `t` in `verdict.json`'s `records`.
- Use it for what the game's AI makes vary (`examples/flight/survival`,
  `examples/truth/sam_detection`): a check that passes 1 run in 4 catches no regression.
- A person's physical input never voids a check. A `human_input` press or a focus change inside a
  `record`, `perf` or `slices` window marks that record or slice `contaminated`, with the times, in
  `verdict.json`, the digest and `story.md`. A measurement whose every record or slice is
  contaminated ends INCONCLUSIVE `setup:`. The takeover key and the panel's action buttons stay the
  only takeover.

### Per-frame cost

- A `slices` step,
  `{ "slices": { "guid": "<guid>", "section": "<section>", "key": "<key>", "on": <value>, "off": <value>, "count": 8, "slice_s": 3, "settle_s": 1 } }`:
  - sets a mod's setting to `on` and `off` in turn, as a config step sets it, for `count` slices (a
    multiple of 4: on, off, off, on, repeated) of `slice_s` sim seconds;
  - discards `settle_s` after each flip (set it longer than any rebuild the setting triggers), sends
    only keepalive pings while a slice runs, and leaves the setting at `off`;
  - is dry-run with both values by the ready gate.
- The plugin's frame-time sampler sums up each slice's frames as a `frames` event labelled `on` or
  `off`: `frames`, unscaled `mean_ms`, `p95_ms` and `p99_ms`, `gc_count` (the garbage collections
  during the slice), `trace_ms` (the trace's own writing per frame, inside the mean), and the game's
  `vsync` and `fps_cap`. The step's line says the window state.
- The named value
  `{ "on_minus_off": { "field": "mean_ms", "since": "<a mark before the slices>" } }` is each side's
  mean over its slices and their difference, with the per-slice figures in its detail. Use it as a
  `record` in a measurement, or as a check with one comparator (`"lt": 0.5`,
  `"near": 2, "tol": 0.5`).
- Interleaving cancels a steady drift and the harness's own constant cost.
- Frame times need the game uncapped, since a cap hides a cost under its headroom. A scenario with a
  `slices` or `perf` step launches with the game's own `-limitframerate 1000`. A slice, or a
  labelled `perf` step, whose `frames` event reads `vsync` above 0 or an `fps_cap` under 1000 (other
  than Unlimited, `-1`) ends INCONCLUSIVE `setup:`: set VSync off in the game's graphics settings.
- In a `record`, `on_minus_off` leaves contaminated slices out and says how many it dropped; as a
  check it still uses every slice. A dropped slice breaks the on, off, off, on pattern that cancels
  drift, so rerun a measurement that lost more than a slice or two.
- `--uncapped` on `run`, `launch`, `smoke` or `selftest` (MCP `uncapped`) launches with
  `-limitframerate 1000` for a scenario with no `slices` or `perf` step, for frame times measured
  from outside the game, such as by PresentMon.
- `--potato` on `run`, `launch`, `batch`, `queue`, `smoke` or `selftest` (MCP `potato`) is for a PC
  with a weak GPU. The plugin cuts the game's graphics in that process only, never in PlayerPrefs or
  a settings file, and reapplies the cuts every second so a scene load or the graphics menu can't
  undo them: shadows, soft shadows and extra lights off, MSAA 1, render scale 0.1, HDR and the
  camera depth and opaque textures off, pixel lights 0, anisotropic filtering off, LOD bias 0.01,
  realtime reflection probes and soft particles off, grass off, no trees, the least cloud detail,
  and on every camera a 2 km draw distance and post processing off. It writes one `potato` event
  with the cuts as `overrides` and logs them. A group peer with `"mods": "none"` loads no plugin, so
  it draws at its own settings. Nothing a check reads changes except frame times: physics, AI, sim
  timing, detection and radar don't depend on these settings. It leaves out the texture mip limit,
  since the game reads some textures back on the CPU (the map, the terrain grid, the cloud layer),
  and the level's post processing volume, whose state the tactical screen reads. A potato run's
  `run.json` holds `"potato": true`, and its story, `verdict.json` and digest carry a note: its
  frame times and pictures compare only with other potato runs. Never use it for a run whose
  screenshots or video a person judges by eye; `launch --stage` refuses it.
- `--headless` on `run`, `launch`, `batch` or `queue` (MCP `headless`) is `--potato` with no scene
  drawn: every camera also culls everything, so the game still runs its cameras, which it reads, but
  renders nothing. A group peer with `"mods": "none"` loads no plugin and draws at its own settings,
  as under `--potato`. Every `--potato` guarantee holds, and UI readback still reports what the game
  would show. `run` refuses a scenario with a `screenshot` or `video` step before it launches (exit
  2), and the game refuses both commands in a `launch` session, as INCONCLUSIVE `setup:`.
  Screen-space UI, the HUD among it, draws without a camera, so it still draws and its cost stays in
  the frame times. Its `potato` event's overrides end in `culling_mask=nothing`, its `run.json`
  holds `"headless": true` beside `"potato": true`, and its story, `verdict.json` and digest carry a
  headless note: its frame times compare only with other headless runs. `launch --stage` refuses it.
  It is not Unity's batch mode (`-batchmode -nographics`), under which the game takes itself for a
  dedicated server and turns off every radar.
- Minimized (the default) and restored measured alike (`examples/fixture/frame_cost`: a 2 ms busy
  wait read 1.97 to 2.38 ms minimized over five runs, 2.4 ms restored).
- `perf` alone starts counting, and `perf label=<x>` writes the frames since as a `frames` event,
  for a period no setting toggles.
- The `war` template, `templates/war.scenario.jsonc`, measures frame time in an all-out fight of
  stock units around the player's KR-67, which holds 3,000 m: 32 AI fighters, 16 a side with 12 more
  a side before the second and third windows, and 150 ground units in two lines either side of its
  track. It runs `clean` with no plugins, so every unit is stock. Its three 20 s `perf` windows,
  `w1`, `w2` and `w3`, each record `mean_ms` and `p95_ms`. Each opens only on a `require` that every
  ground type and each side's fighters are above a floor, requires a live ground unit within 4 km of
  the player, among the 32 nearest units `truth.units` lists, at its start and its end, and closes
  only after a `require` on an `ai_launch` since its mark. The ground gates prove the player is over
  the fight. Each side's fighters alive at the window's start and an AI missile launched during it
  show the fight is on, though not who fired. No aircraft distance is gated, since `truth.units` and
  `contacts` each list only the 32 nearest units, and over the lines ground vehicles can fill
  all 32. Each window records `truth.ai.nearest_range_m` just before it opens and just after it
  closes instead, outside its perf bracket, so its records show how close the air fight came. Its
  header's `"aircraft"` and its `own.type` require name the same aircraft. The
  `truth.factions.<faction>.alive.<type>` counts are records, each read on its own sample just
  before the window; the gate reads them all on one sample. `python tools/make_war.py` writes it:
  change it there.

### Mass, centre of mass and inertia

- A `mass` step, or `call mass`, reads the player's aircraft and writes nothing to the game. Its
  `mass` event holds `mass_kg`, the centre of mass `com_x_m`, `com_y_m` and `com_z_m`, and the
  inertia tensor about that centre, `ixx_kgm2`, `iyy_kgm2`, `izz_kgm2`, `ixy_kgm2`, `ixz_kgm2` and
  `iyz_kgm2`, with `label` when the step gives one.
- Positions and the tensor are in the aircraft's axes, from its root transform: x right, y up, z
  forward, so `ixx_kgm2` is about the pitch axis, `iyy_kgm2` yaw and `izz_kgm2` roll.
- The figures sum the rigid bodies the attached parts ride on, each body's tensor moved to the
  common centre by the parallel axis theorem. `bodies` counts them and `physics` says which case
  applies: `complex` when each part has its own body, `simple` when the game has merged them into
  the root body, whose mass and inertia then stand for the whole aircraft.
- The reply adds `parts`: each attached part's `part` name, its own `mass_kg` and its centre of mass
  in the same axes.
- Record a figure in a measurement with
  `{ "record": { "event": "mass", "field": "mass_kg", "since": "<mark>" } }`, or check it with an
  event condition (`examples/actions/mass_after_launch`).

### A number from a log line

`{ "log_value": { "match": "<regex with a group>", "source": "<log source>", "since": "<mark>", "gt": 0 } }`
reads the first group of the latest matching log line as a number, compared like a field. No line or
no number is unreadable. As a `record` it takes no comparator and needs `since`.
`docs/WRITING-SCENARIOS.md` has both this and slices.

## What a check can read

`no-agentic lint --list` prints every sample path with its type and every event with its fields.

In a `require`, `check` or `wait`, use `{ "path": "contacts.S1.live", "missing": true }` instead of
a comparison to test whether the sample omits a field. A value of `false`, `0` or `""` still counts
as present, as does a mod key with an object, array or `null` value. An ordinary comparison on a
missing field stays false even under `not`.

Use `{ "event": "focus_changed", "focused": false }` for a loss of focus and `true` for a return.
The `focused` filter takes a Boolean, not a quoted string.

The list writes a keyed list's key as `*`, as in `own.missiles.*.mach`. A run reads each item under
its own key and never under `*`, so a step writes the key (`own.missiles.1.mach`) and lint refuses a
path with `*` for a key, naming the key a run reads and the list's count where it has one. A `*`
that names a real item, such as a UI name a `watch` step listed as `*`, reads as written. A path
under `mods` is the mod's own to shape, so a `*` there is read as written.

- A spawn's name keys its missile: `threats.missiles.m1.range_m`, and `"missile": "m1"` in a
  `warning_on` or `missile_end` filter.
- A mission unit's UniqueName keys its contact, and so does an aircraft, vehicle or ship spawn's
  name: `contacts.SAM1.live`. Lint lists the names the mission and earlier spawns have.
- A sample's `contacts` follow the HUD's fair-play rules: `live` is false once a track is over 4 s
  old; a unit with no faction is marked, live, from the start. They hold the 32 nearest, and a unit
  a `track` step holds beyond them.
- A known missile's `marker` follows the HUD in use (`hud.mode`). In `2d` it reads the 2D marker's
  own flag. In `3d`, the default, where the game stops updating that flag, it reads `outdated` once
  the player's side has not spotted the missile for 4 s, as the 3D HUD then draws it at its last
  known position, and `cam` points there (`examples/observation/missile_marker_3d_hud.scenario.jsonc`).
- `own.type` names the player's aircraft type.
- `own.stations` lists every weapon station of the player's aircraft, keyed by its index from 0,
  the number `act station=` takes: `own.stations.1.ammo`. Each holds `weapon` (the weapon's name,
  as `own.station.name` reads the selected one), `ammo` and `ready` (it can fire now: its fire
  interval has passed since its last shot and it has ammo); `own.stations.count` counts them. A
  check reads the loadout from it without selecting a station first
  (`examples/actions/loadout_stations.scenario.jsonc`).
- `own.airbrake` reads how far the player's air brake is open, 0 to 1: the most open of its Airbrake
  components and split control surfaces, absent for an aircraft with neither. The game opens either
  only at a throttle of exactly 0, so it tells a closed throttle from an idle just above 0, which
  `own.inputs.throttle` (three decimals) reads as 0 too; a split surface also opens with yaw
  (`examples/observation/airbrake.scenario.jsonc`).
- `own.afterburner` reads how far the player's afterburner is lit, 0 to 1: the highest level of the
  afterburner stages on its jet nozzles, the share of each stage's thrust the engine adds. The game
  draws the flame from 0.01. It eases toward its target, so it lags the throttle, and stays 0 below
  85% engine rpm and below each stage's throttle threshold, so a throttle of 1 alone doesn't mean
  the burner lit. It is absent for an aircraft with no afterburner
  (`examples/actions/throttle_axis.scenario.jsonc`).
- `own.missiles` lists the player's missiles in flight, keyed by launch number: `own.missiles.1` is
  the first the player launched in the mission, and a restart, by a step or from the game's own
  menu, counts from 1 again. Each holds `id` (the `missile_id` of its `own_launch` and
  `missile_end`), `type` (its jsonKey), `speed_mps`, `mach`, `alt_msl_m`, `launch_speed_mps` and
  `launch_mach`; `own.missiles.count` counts them.
  - `speed_mps` is the game's own speed of the missile, its rigidbody's speed on its latest physics
    step. `mach` divides it by the game's speed of sound at the missile's altitude (340 m/s at sea
    level, 0.005 m/s less per metre, never below 290 m/s), as the missile's own supersonic drag
    does.
  - `launch_speed_mps` is the velocity the game launches the missile with, which its first physics
    step reads as its speed, and `launch_mach` that speed at its launch altitude. A sample comes
    several physics steps apart, so a missile's first `speed_mps` already holds some of its motor's
    push.
  - A missile is listed from its first physics step, so `speed_mps` never reads the 0 it holds
    before. It leaves the list when it detonates or is destroyed, when its `missile_end` comes.
  - Read its peak with the named value `max` ("Measurements";
    `examples/actions/missile_speed.scenario.jsonc`).
- Every sample carries `sample_ms`, the plugin's own cost.
- `map_open` is true while the full map is open, and `map_zoom` reads its zoom level, 1 to 40.
- `hud.shown` is true while the flight HUD is up (its canvas active, which the game turns off when the
  player's pilot leaves its own state), and `hud.mode` reads the game's HUD mode, `3d` or `2d`. In `3d`,
  the default, the HUD is meshes the `ui` readback cannot watch, so check that the HUD stayed up with
  `hud.shown`.
- `mission_end` comes once as the game decides the mission: `resolution` `victory` or `defeat`, at
  `mission_time_s`. The end screen after it pauses single player, at once for an objective's end and
  5 s after the player's aircraft is lost for a defeat with no respawn. That one pause is not an
  outside touch, and the run's speed switch never resumes it. `ready` lists `mission_end` in `bound`
  once its hook holds, and a scenario that waits on it is refused INCONCLUSIVE `harness:` otherwise.
  A step still waiting once the paused mission stops sim time ends INCONCLUSIVE `setup:`, naming the
  end, so end the steps with a wait on `mission_end` and the records after it
  (`examples/observation/mission_end.scenario.jsonc`).
- `kill` comes from the game's own kill report, the one its kill feed shows, for every unit the
  mission loses: aircraft, vehicles, buildings, ships and missiles, the player's kills and AI units
  killing each other alike. `unit` names the unit killed and `by` the unit the game credits with
  the kill, the one that did it the most damage, both as `missile_end`'s `struck` names a unit (a
  spawn's name, a mission unit's UniqueName), and `by` is empty when the game credits none, as for a
  crash with no damage from another unit. `type` is the killed unit's jsonKey. `by` here is a
  unit's name, never `game`, `agentic` or `human`:
  `{ "event": "kill", "unit": "Red1", "by": "Blue1" }`. Only the game that hosts the mission reports
  kills, so a group's client writes none; `ready` lists `kill` in `bound` once its hook holds on
  the host, and a scenario that waits on it is refused INCONCLUSIVE `harness:` otherwise
  (`examples/observation/kill.scenario.jsonc`).

### A new sample path

- A unit test holds every path the catalog lists (the paths `lint --list` prints) against samples
  recorded in real runs, `tests/NoAgenticFramework.Tests/Fixtures/*.sample.jsonl`, one sample line
  each, so a path the plugin never writes can't be listed. A branch that adds a path fails it until
  a run has recorded a sample holding the path.
- Run `pwsh -File tools/Install-Local.ps1` before the first capture. The catalog test prints SKIP
  and names the missing paths so you can install the build that records them. A recorded field
  missing from the catalog or any other test failure still stops the install. To require all
  captures, run `pwsh -File tools/Install-Local.ps1 -AllowUncapturedSamplePaths:false`.
  `build/Build.ps1` and the standalone tests require them by default.
- Capture the fixture from that run:
  `no-agentic trace <run folder> --kind s --grep <text> --limit 1 > tests/NoAgenticFramework.Tests/Fixtures/<name>.sample.jsonl`,
  with a `<text>` only a sample holding the new path contains (`--grep` matches raw text, so a field
  name another path shares can pick a sample without it). Check the line holds no player's name, and
  add the file to the list in `ObservationTests.RecordedSampleMatchesCatalog`. A path under a keyed
  list (`contacts`, `threats.missiles`, `ui`, `own.engines`, `own.stations`, `own.missiles`) is
  recorded under its item's key, which that test's keyed list must name too, as it names the contact
  `m1`. Before merge, `dotnet run --project tests/NoAgenticFramework.Tests -c Release`, without the
  switch, must pass; its catalog test fails while the fixture lacks the path.

### Truth paths

Truth paths read what no player sees.

- `truth.ai.<UniqueName>.state`, `.target`, `.weapon`, `.points_reached`: what a game AI aircraft is
  doing, keyed by aircraft only. `truth.ai.own` is the player's own pilot.
- `truth.ai.<UniqueName>.pos.x`, `.pos.y`, `.pos.z` and `.range_m`: where the aircraft is and its
  range from the player, as `truth.units` gives them; `range_m` is absent while the player has no
  live aircraft. `truth.ai` holds up to 32 AI aircraft, nearest first, so it reaches aircraft that
  `truth.units` and `contacts` miss when 32 nearer ground units fill them.
- `truth.ai.nearest_range_m`: the smallest `range_m` among the `truth.ai` entries but `own`, the
  nearest AI aircraft's range from the player. The runner works it out from the list as it reads the
  trace. It is absent while no entry but `own` carries a range: the player has no live aircraft,
  `truth.ai` lists no AI aircraft, or the run is a group client, whose `truth.ai` lists none.
- `truth.units.<UniqueName>` excludes the player's own aircraft, missiles, scenery and built-in map
  keys. Another player's aircraft, a joined client's on a `--steam-mp` host or another peer's in a
  group, is listed under its slot's UniqueName. It lists up to 32 remaining named mission or spawned
  units, nearest to the player's live aircraft first. Disabled wrecks still sort by distance even
  though `alive` is false. Without a live player aircraft, registry order replaces distance order.
  In either case, entries whose unit no longer exists come last. A missing path does not prove the
  unit despawned: 32 nearer units can push it out of the sample. Fields: `pos`, `alive`, `side`,
  `type`, `hdg_deg`, `pitch_deg` and `roll_deg` as for `own`, `vel_mps` for movers, `range_m` from
  the player, `track_error_m` from where the player tier shows it, `seen_by_enemy`, and for a
  supplier `supply_kg`, what is left in its ammunition store.
  - A ground vehicle has three flags: `hold_position`, `hold_ordered_by_player` and `stationary`.
    The first is the order, the second says who gave it, and the last is the game's stationary
    flag, not a test of speed or whether deployment has finished.
  - On the host (including single player), a ship has `hold_position` and, with a ShipAI,
    `ship_ai_state`, the game's state name such as `holding` or `navigating`. Neither field is
    sent to a client.
  - For a unit simulated on the host, read `stations.<index>.loaded` and `stations.<index>.total`
    there. `truth.units.SAM1.stations.0.loaded` counts loaded rounds on the first station. `total`
    includes rounds still loading, not empty spaces. Neither count says the weapon can fire.
- `truth.factions.<faction>.vehicle_supply.<type>` counts vehicles in HQ stock by `jsonKey`.
  `supply.<type>` counts aircraft in stock and `alive.<type>` counts live units, not stock.
  A type with no entry is absent.
- `truth.missiles.<spawn name>`: `owner`, `target`, `seeker`, `seeker_mode`, `range_m` to its
  target.
- `truth.own_missiles.<launch number>`: the player's missiles in flight, keyed and listed as
  `own.missiles` is. Each holds `id`, `pos`, `target` (the unit the game steers it at now, which can
  change after launch, empty with none), and with a target its `range_m` to it and `closing_mps`,
  the missile's velocity relative to the target's along the line between them, negative while the
  range opens; a target with no rigidbody, such as a building, counts as standing still.
  `truth.own_missiles.count` counts them. Writing them costs one unit lookup, two positions, two
  velocities and a few multiplications per missile in flight, nothing with none
  (`examples/truth/own_missile_range.scenario.jsonc`).
- `missile_end`'s `struck` names the unit whose collider the missile struck, from the damageable
  part its impact fuse hit, as `ai_launch` names a target; it is empty when the missile went off on
  its fuse or struck nothing that belongs to a unit, such as a map building or the ground, and
  absent when the plugin couldn't patch `Missile.PenetrateObject` in this game build (its log says
  so), so a filter on it never matches.
- Only the game that hosts the mission writes `missile_end`. The game sends a client the detonation but
  not whether the missile was shot down, so a client can't tell a hit from a miss. Lint refuses a step
  that reads `missile_end` on a group's client or under `--join`. Read it on the host, which writes one
  for a missile the host's player launched or was warned about, or a step spawned. For a client's
  missile at another unit, read the host's `kill`.
- `truth.seen_by_enemy` and `truth.seen_by_enemy_age_s`: whether and how freshly a side hostile to
  the player tracks the player's aircraft (`examples/truth/`).
- A condition reads player paths or truth paths, never both. The run records truth only when a step
  reads a truth path or waits on `ai_launch`, or the scenario has a `"checks"` file. Lint can't see
  which records a check's code reads, so any checks file turns truth on. That adds one truth record
  to each sample. Its size grows with the number of named units, their weapon stations and the
  types in stock. Its writing time counts in the frame times `perf` and `slices` steps measure.
- `state` is the game's own name for what the pilot is doing: `No Target`, `Flying To Target`,
  `Using Missiles`, `Using Guns`, `Breaking Off Attack`, `Retreating to Standoff` and the other
  attack modes, `agentic path` on a path, and `Joining Pattern` and other landing states once it
  heads home. There is no evade state: a fixed-wing AI evades inside whatever attack mode it is in.
- The truth-tier event `ai_launch` (`shooter`, `missile_id`, `type`, `target`, `range_m`, `range_nm`)
  tells each launch by a game AI's aircraft, vehicle or ship. Match `missile_id` to `id` in the
  truth record's `missiles` list or to `missile_id` in a warning or `missile_end` in the same
  mission. A launch alone doesn't put the missile on watch. A number event field
  may compare: `{ "event": "ai_launch", "shooter": "Bandit1", "range_nm": { "between": [10, 20] } }`
  (or `lt`, `gt`). A player's aircraft never writes one, on any peer, not even while `fly mode=ai`
  flies it: that player's own peer has its `own_launch`.
- `examples/observation/` holds vanilla-game scenarios to copy from.

## A mod's UI, config and screenshots

- A normal `ui` watch names the GameObject that holds the Image, RawImage, Text or TextMeshProUGUI,
  not its parent.
- To find one, `launch` the scenario and `no-agentic call ui filter=<part of a name>`: it lists the
  graphics under active canvases with their path and `visible`, any case.
- List the names in `"ui"` when they exist once the mission is ready. A clone the mod makes later
  (one arrow per missile) goes in a `watch` step placed after whatever makes it, such as the
  `warning_on` wait.
- A name no Graphic carries at the first sample after its watch is refused with the closest names
  that exist, and the run ends INCONCLUSIVE `setup:`, so without `absent_ok` a typo can never pass
  as a hidden element.
- To assert a mod never shows an element, watch its name with `absent_ok`:
  `{ "watch": { "ui": "<name>", "absent_ok": true } }`, then
  `{ "check": { "not": { "visible": "<name>" } }, "for": <s> }`. The name is listed with no
  instances while no Graphic carries it, so `visible` reads false and `enabled_count` 0; if the
  element appears, it is read like any other. The check proves the element never showed at a sample,
  not that it was never made: a flash shorter than the sample interval can fall between samples, and
  so can a later rename to the name that is undone within about a second, before the sweep below
  reads it, and an element made hidden (disabled, inactive, transparent or off screen) also reads
  not visible. An element the mod renames to the name later, or whose GameObject gets its Graphic
  later, reads visible within about a second, as the next line says. The guard against typos is off
  for that name, so a misspelt one passes too: copy it from `call ui filter=<part of a name>` in a
  session where the mod shows the element. Without `absent_ok` the name is refused as above. The
  top-level `"ui"` list has no such option.
- A graphic's name is read as it appears, every sample over its first second, and again once a
  second after that, so an object a mod renames to a watched name at any time, or a GameObject with
  that name that gets its Graphic later, shows up within a second and one sample, or within two
  seconds and one sample when other UI objects are made, destroyed, switched on or off meanwhile.
- Each sample then lists every instance whose Graphic is enabled and active, with `visible`,
  position, size, rotation as drawn, alpha, `culled` and text. The position is the centre, `x_px`
  and `y_px`, in pixels from the top left as in a screenshot. `input` places count from the bottom
  left, so dragging something up by 100 pixels lowers its `y_px` by 100.
  - `text` is the label's text as the mod or the game set it, TextMeshPro tags such as `<color>`
    included, whether set as a string or with `SetText` from a StringBuilder, a char array or a
    format with numbers. It reads the same in every sample until the text changes, and empty once
    cleared (`examples/fixture/built_text.scenario.jsonc`).
  - `visible` means canvases on, not culled by a RectMask2D, alpha above zero, partly on screen.
    Alpha is the colour's times the CanvasRenderer's (which CrossFadeAlpha fades) times the
    CanvasGroups'.
  - Still read visible: a graphic clipped by a stencil Mask, clipped only in part by a RectMask2D,
    or covered by another.
- `ui.<name>.count` counts the visible ones and `enabled_count` every listed one. The named checks
  `visible` (with `with_text`), `ui_points_at` and `ui_on_edge` read the instances. `with_text`
  matches an instance's whole text exactly, case and spaces included, and `true` matches any text
  that is not empty. `with_text_contains: "<part>"` instead matches an instance whose text holds
  that part anywhere, case and spaces included, so a label with a prefix or a count around the part
  still matches; a condition takes one of the two, and the part is never empty.
- If `with_text_contains` finds the phrase only after joining the visible instances' text, the check
  still fails and suggests `ui_container`.
- If a hint spans several labels, use `{ "watch": { "ui_container": "Hint" } }` instead of a normal
  `ui` watch. Find the container name under a Canvas in the path of a label listed by `call ui`.
  Each active container gets its own text: visible descendant Text and TextMeshProUGUI labels in
  hierarchy order, depth first. The watch trims each label, skips blanks and joins the labels with
  one space. It skips text on the container itself, and the container counts as visible only when it
  has text left. Use `{ "visible": "Hint", "with_text_contains": "<part>" }` to match across labels,
  or `with_text` to match the whole hint. A normal `ui` watch still reads one Graphic at a time. A
  name can't be watched both ways, and a container watch reports no position or rotation. Use
  `absent_ok: true` if the container may not exist when watched. See
  `examples/fixture/split_hint.scenario.jsonc`.
- Mods that draw with IMGUI leave nothing to read back.
- Seed a mod's settings with `"config"` and change them mid-run with a `config` step (with a
  `value`). Before the first step the runner asks the game whether each names a setting a loaded
  plugin binds and converts to its type, and whether each seed is what the setting holds. Any that
  doesn't ends INCONCLUSIVE `setup:` with the plugin's list of settings. In `clean`, lint already
  refuses a GUID no plugins entry declares.
- A `screenshot` step writes `shots/<name>.png` and a sidecar sample from the same frame.
  Screenshots never decide a verdict. Omit the steps for nonvisual checks.
- To compare shots, run
  `python tools/screenshot_strip.py <run>/review <run>/shots/before.png <run>/shots/after.png --crop 100 50 240 80`
  from the framework checkout (Python 3.10+ with Pillow). Use a new folder inside the private run
  folder and give the PNGs in review order. The crop is left, top, width and height in native pixels
  from the top left. It must fit every shot.
- The command prints JSON with the `strip` path and a `frames` list. Each frame pairs its `label`
  with the `original` and `crop` paths. Open `strip.png` first: each numbered preview fits 480 by
  270 pixels. Check detail in the matching native crops. The full-size originals stay in the run
  folder for anything the crops miss.
- To compare two or three finished runs (Pillow 10.1+), use
  `python tools/screenshot_strip.py review --run Old <old-run> --run New <new-run>`.
  For each `shots/<name>.png`, this writes `review/<name>.png` with labelled columns in command
  order at native size. Every run must have the same shot names. Add `--crop X Y WIDTH HEIGHT`
  to show the same area of every shot.
- Screenshots include chat by default. Use `{ "screenshot": { "name": "map", "hide_chat": true } }`
  or `no-agentic call screenshot name=map hide_chat=true` to omit the local message panel (chat,
  game messages and kill feed) for that frame. The panel returns as soon as the frame is captured.
  The multiplayer notice still goes out on schedule and other players see it as usual.
- A `config_menu` step opens the F1 settings menu, BepInEx Configuration Manager's window, through
  its own `DisplayingWindow` property, with no key pressed:
  `{ "config_menu": { "show": true, "search": "<plugin GUID or name>" } }`, then a `screenshot`
  step, then `{ "config_menu": { "show": false } }` to close it.
  - `search` goes into the window's search box, as if typed. The window then lists only the settings
    whose text holds every word, with every plugin expanded, so a plugin's GUID brings up its whole
    section. While the box holds text, the window greys out its filter toggles and lists every
    matching setting, advanced settings and keyboard shortcuts included, which its default toggles
    hide. The shot shows the text in the box. Leave `search` out to keep what the box holds, or pass
    `"search": ""` to clear it.
  - `"hover": "BusyMs"` holds the pointer over the first visible setting with that exact label while
    Configuration Manager draws. Use `search` to bring one match into view. Hover does not scroll,
    expand a section or move the desktop pointer. A hidden setting or one without a description
    gives no tooltip. Allow the window to repaint before the shot. The next `config_menu` without
    `hover` clears it.
  - `"click": "Button"` changes an on/off setting as a click on its toggle does: Configuration
    Manager's own `Set` on that setting with the other value, so the mod hears the change as from a
    person's click, and the reply's `value` is the setting after it. The setting has to be one the
    window lists now with that exact label, after any `search`, with its plugin's section open
    (every section is open while the box holds text), though it may be scrolled out of view. The step
    is refused when no listed setting or more than one has the label (narrow it with `search`), for
    a setting that isn't on/off, and for a read-only one the click leaves as it was. The `input` step's pointer and mouse buttons can't press an IMGUI control
    such as this toggle: with the game unfocused, Unity hands IMGUI no mouse event the framework
    can make. `click` skips the press on the toggle's pixels, so it checks what the window lists
    and what the mod does with the change, not where the toggle is drawn.
  - Configuration Manager has to be loaded: list it in the scenario's `"plugins"` in `clean` or
    `mirror`, or let `mirror` load an already enabled copy from the install. Without it the step is
    refused and the run ends INCONCLUSIVE `setup:`.
- Freeze time before setting up a shot, so the aircraft holds still while the menu opens, the camera
  moves or the cursor is placed. See "Freeze time for a capture" below.
- Set `"hide_join_notice": true` at the top level of an offline single-player scenario to hide the
  game's "<name> joined the game" message throughout the run or launch session. Other HUD elements
  and messages are unchanged. The notice is visible by default, so early screenshots can include the
  player's name. Groups, `--steam-mp` and `--join` do not accept this option. A `video` never
  records screen-space UI.

### Freeze time for a capture

`{ "freeze": {} }` stops sim time and `{ "unfreeze": {} }` starts it again. In a launch session,
`no-agentic call freeze` and `no-agentic call unfreeze` do the same.

- `freeze` keeps the time scale it finds and sets 0 through the game's `TimeScaleManager.Scale`, as
  `time` does. `unfreeze` puts the kept scale back, so a 4x run goes on at 4x. Both are `time_scale`
  events by the framework.
- Lint pairs them. A `freeze` needs an `unfreeze` after it, an `unfreeze` needs a `freeze` before
  it, and a freeze can't nest in another. `time`, `restart`, `sleep` and `slices` between them are
  refused, and so is an `input` timed in `seconds=`, which would never let go. The plugin refuses `time` while frozen, a second `freeze`, and an `unfreeze` with nothing
  frozen.
- A step that ends the run between them leaves the freeze standing, and the runner sends `unfreeze`
  after the last step, so a launch session's game runs on. A takeover with the takeover key sets 1x
  and ends the freeze. A `launch --stage` hand-off freezes the scene for the person in its own way
  and refuses `freeze` and `unfreeze` after it.
- Between them sim time stands still, so a wait, check or require counts its `hold`, `for`, `within`
  and `timeout` in wall seconds, on the wall time of each sample. A wait with a hold of 3 holds the
  freeze 3 wall seconds, which a camera step needs before its shot. A result there is told at the
  sim time the game froze at. Every record between them carries that sim time, so an event, log or
  mark condition reads records up to its sample's frame (the trace's `f`). The run's speed plan
  sends no switch between them, and lint's minimum budget counts their holds at 1x.
- Single player only. A group, a `--join` client and a staged hand-off refuse both, as they refuse
  `time`.
- The named value `change` proves a capture held still:
  `{ "change": { "path": "own.pos.z", "since": "<a mark after the freeze>", "near": 0, "tol": 0.5 } }`
  is the path's value on the sample less its value on the first record after the mark that carries
  it, an angle wrapped into [-180, 180). Any number path works, the truth tier's included, as a
  check with one comparator or as a `record`. It needs `since`.
- `examples/camera/freeze_capture.scenario.jsonc` freezes a jet at 3,000 m, shoots it from the
  cockpit, moves the camera to an orbit, holds 3 wall seconds, shoots again, checks the jet didn't
  move, unfreezes and checks it flies on.

What a frozen game still updates. Items marked (inferred) are not confirmed against the game's code
and come from how Unity behaves:

- Unity runs `Update`, `LateUpdate` and `OnGUI` every frame at time scale 0 and skips `FixedUpdate`,
  so the game renders while its physics and anything stepped on `Time.deltaTime` stand still.
- Screenshots work, since the capture runs at the end of a rendered frame. Samples keep coming on
  wall time, every one at the same `t`.
- The game's camera eases onto a camera step's pose on unscaled time, so a camera step settles while
  frozen. Hold about 3 wall seconds before the shot, as at 1x.
- IMGUI windows draw and take input, since they run in `OnGUI`: Configuration Manager's F1 window
  through `config_menu`, and the framework's panel (inferred).
- The cockpit HUD redraws every frame and shows the frozen state: its speed, altitude, pitch ladder
  and heading tape draw as at 1x. A HUD part the game animates on scaled time, such as a blinking
  warning or a smoothed gauge, holds where it stood (inferred).
- The full map opens and draws (`camera mode=map` or `act` `map=open`), and `act`'s `zoom` and
  `center` frame it as at 1x, with no easing to wait for.
- A mod's UI animates while frozen only when it runs on unscaled time (`Time.unscaledDeltaTime`,
  `WaitForSecondsRealtime`, an Animator in Unscaled Time mode). On scaled time (`Time.deltaTime`,
  `WaitForSeconds`, a default Animator, a particle system) it holds where it stood, so let it finish
  before the freeze (inferred).
- A `video` step records game time, which stands still, so a video while frozen repeats one frame
  (inferred).
- The game's pause menu, dialogue, mission end and restart write the time scale themselves and can
  end a freeze early. The trace shows it as a `time_scale` event by the game, and the run reports it
  as an outside touch.

### Camera

A `camera` step frames a shot through the game's own camera.

- `mode=orbit target=<UniqueName|own> distance_m= hdg_deg= pitch_deg=` sits that far from the unit,
  `hdg_deg` clockwise from its nose and `pitch_deg` above it (negative below), and looks at it,
  horizon level. During a video, the game's View Smoothing follows sim time, so a slow frame
  doesn't make the orbit catch up in one jump.
- `mode=attached` takes the same arguments in the unit's own frame (off its nose, above its wing
  plane) and holds that pose every frame, turning with the unit's heading, pitch and roll and
  unsmoothed, until another camera step, with `camera.*` in every sample meanwhile, a blend's moving
  pose included. To centre a detail, add `aim_x_m`, `aim_y_m` or `aim_z_m` (metres right, up and
  forward from the unit's origin, each zero by default). The point moves and turns with the unit
  every frame. Distance and angles in the step and in `camera.*` are relative to that point.
  For example, `aim_y_m=2 aim_z_m=-3` frames a point 2 m up and 3 m aft.
- `mode=free x= z= alt_msl_m= hdg_deg= pitch_deg=` holds a global pose looking `hdg_deg` from north
  and `pitch_deg` up (negative looks down).
- `mode=free x= z= alt_msl_m= look_at=<UniqueName|own>` holds the camera at that point and turns it
  every frame to keep the unit centred, until another camera step. `look_at` names a unit as
  `target` does. If the unit is destroyed the shot ends: the free camera stays where it is and the
  game takes back the field of view.
- `blend_s=<s>` on an orbit, an attached or a free camera moves the camera from the pose it holds to
  the step's new pose over that many sim seconds, eased in and out. On a unit the move turns round
  the unit in its frame (the unit's own frame for `attached`, its level heading for `orbit`),
  so a chase camera swings round the tail: `hdg_deg` 180 to 225 is dead astern to
  the left rear quarter. A free camera moves in a straight line from rest. With `look_at`, it eases
  out the angle between its starting view and the unit. A camera already tracking the unit at
  centre keeps it there. A camera panning past the unit carries on before turning back, even if
  the unit crosses the centre just as the blend starts.
  A blend carries the camera's motion into the move, even midway through another blend. Allow room
  for a moving camera to turn or slow down: it can travel past the destination before settling there.
  A blend counts sim time, so it stands still under a freeze, and in a video, whose game time is
  locked to its frame rate, it plays at real speed. An orbit's
  or a fixed free camera's blend hands the pose back to the game's camera when it ends.
- `fov_deg=<deg>` on an orbit, an attached or a free camera sets the camera's vertical field of
  view, 1 to 120 degrees as the game's own camera takes it, and holds it until another camera step;
  with `blend_s` it eases there over the blend. A camera step without it, the `launch --stage`
  hand-off and a takeover give the field of view back to the game, which eases to its own; the photo
  mode sets it again for the person. The cockpit and `game` modes take neither `blend_s` nor
  `fov_deg`, since the cockpit's interior draws through a second camera of its own. While it holds,
  a screenshot's sidecar `camera` block and an attached camera's samples carry `camera.fov_deg`.
- `mode=game` gives back the cockpit view.
- `mode=cockpit hdg_deg= pitch_deg=` is the cockpit view with the pilot's head turned in the
  aircraft's frame, within 165 and 65 degrees (the game's limits), held every frame through the
  game's own cockpit look with no smoothing until another camera step or until the game's camera
  leaves the cockpit.
- `mode=map` opens the game's full map; any other mode closes it.
- The game eases onto a pose in about a second (its View Smoothing), so wait 3 s before the
  screenshot. The sidecar's `camera` block holds the pose in the step's own terms.
- Outside the cockpit the game hides its flight HUD and `threats.missiles.*.cam` reads the moved
  camera, so give the camera back before UI readback or a `cam` check.
- An orbit on an enemy drops once the player's side loses its track (`examples/camera/`).

## Cinematic staging

`docs/CINEMATIC.md` is the guide, with a worked composition. The surfaces:

- `launch <scene> --stage [--sound]` (MCP `stage=true`, `sound=true`) runs every step with input
  locked, then hands over: the game's free camera at the last camera pose, time scale 0, input
  released, and the game's sound only with `--sound`. A failed step ends the session with no
  hand-off. After it, `fly`, `act`, `camera`, `time`, `freeze`, `unfreeze` and `hangar` are refused
  and the takeover key is off.
- The header's `"aircraft": "<jsonKey>"` swaps the player's aircraft and `"livery": <i>` picks its
  built-in livery by index.
- `spawn ... hdg_deg= pitch_deg=` points a spawned unit; `spawn kind=aircraft ... livery=<name>`
  paints it from its own livery list.
- On fixed-wing aircraft, `fly mode=hold pitch_deg=<deg>` holds a flight-path angle, refused
  alongside `alt_msl_m`. It pushes into a dive with the wings level: its aim descends at 4 degrees a
  second and never more than 5 degrees below the flight path, since the game's autopilot rolls
  toward inverted to reach an aim further below and a deeper aim pushes past -5 g at speed. A climb
  aims at the angle at once. `examples/flight/pitch_hold` holds a dive and a climb.
- `act damage=<part|all> amount=<0..1>` removes that fraction of 100 hit points from each selected
  part on the player's aircraft. In a loopback group,
  `{ "on": "client", "act": { "damage": "engine_L", "amount": 0.2 } }` asks the host to damage the
  aircraft the named client flies. The runner reads `own.name` from that client's sample, so the
  client needs the framework and a named mission slot, not `spawn_at`. Use `on` for the client, not
  `ai unit=` with a player slot. Check `own.hp_frac` on the client after the host's damage arrives
  (see `examples/group/client_damage.scenario.jsonc`). A separate `--join` client has no command
  channel to the host and cannot script damage; the `--steam-mp` host's own scenario damages it
  with `ai unit=<the client's slot UniqueName>`.

## Video

- A `video` step,
  `{ "video": { "name": "flyby", "seconds": 10, "fps": 60, "resolution": "3840x2160" } }`, records
  the game's main camera stack, its post-processing included, into an HDR target of that size.
- Game time is locked to the frame rate (`Time.captureFramerate`), so every frame is 1/fps of game
  time however long saving takes. The physics keeps its own fixed step, and the game interpolates
  aircraft between steps, so they move smoothly.
- The steps after it run while it records, so a `camera` step before or during it is what it
  records. The step passes once the recording starts. The runner encodes it when the game reports it
  done, after any later step, and after the last step it waits for one still recording. One video
  records at a time. A scenario with one plays at 1x unless it names a speed.
- The target is half-float, as the screen's HDR buffer is, and each frame is converted to 8-bit sRGB
  on the GPU. A video frame and a screenshot of the same view measured within about a level per
  channel.
- Frames go raw to `videos/<name>.rgb` through an asynchronous GPU readback and a writer thread, 25
  MB a 4K frame; the plugin refuses when the run folder's drive lacks the room. The runner then
  encodes `videos/<name>.mp4` with ffmpeg, which must be on the PATH (H.264 at preset slow, CRF 21
  or the step's optional `crf` from 0 to 51, lower being bigger, yuv420p, faststart). A 30 s 4K clip
  at 60 fps comes out about 65 MB. It deletes the raw file once ffprobe counts `seconds` times `fps`
  frames in the MP4; otherwise the step ends INCONCLUSIVE `harness:` and the raw file stays.
- The story's line for the step tells the MP4's path, its frames and size, and the wall seconds the
  recording and the encode took.
- While it records, the game draws at most `fps` frames a second with vsync off, so game time keeps
  to wall time and what the game animates on wall time (a video player) keeps to game time in the
  video. A game that can't draw `fps` runs game time slower than wall time instead. The frame cap
  and vsync go back to what they were when the recording ends. So no frame-time window spans a
  recording: a video ends an open `perf` window, and `perf` and slices are refused until its video
  event.
- When the disk falls behind the raw frames, the game holds its frame until the writer catches up,
  for seconds at a time on a slow or nearly full disk. Until the video event, or the runner's limit
  of a minute plus half a second a frame, sim time standing still is not a stall.
- No screen-space UI is in it: no 2D HUD and no player name. The 3D HUD, the game's default, is in it
  in the cockpit view, the same way up as on the screen
  (`examples/camera/cockpit_hud_video.scenario.jsonc`). The game draws it at the window's size, so
  it is scaled to the video's: give the video the window's aspect, or the HUD is stretched.
- Refused during a takeover, which also stops a recording in progress. `docs/WRITING-SCENARIOS.md`
  "Record a video" and `examples/camera/flyby_video.scenario.jsonc` have the detail.

## A mod's own state, and checks in C#

- A mod that declares a public `AgenticState()` with no parameters on its plugin class has what it
  returns (a dictionary or any object Newtonsoft serializes) in every sample under `mods.<guid>`,
  read as `mods.<guid>.<key>` with a bound of any type.
- `call state` shows it; `call ready` lists the plugins that have one.
- `trace.jsonl` writes a mod's block in full on the first sample that has it and again each time it
  changes. A sample whose block serializes the same as the one last written for that mod lists the
  GUID under `mods_unchanged` instead. Every check, record, the digest and `call state` read that
  sample as holding the block last written, so a mod's state reads the same as if every sample held
  it. `no-agentic trace` prints each line as written, so a `--grep` for a mod's value finds only the
  samples where it changed.
- The ready gate ends INCONCLUSIVE `setup:` on a `mods.<guid>` path for a plugin without one. A key
  it doesn't return reads as missing, so return every key from the first call.
- For arithmetic no named check covers, list C# files beside the scenario in
  `"checks": ["<file>.cs"]`. Every public static method of a public static class in them,
  `public static Reading Name(TraceRecord sample, ConditionScope scope, JsonElement args)`, is a
  condition, `{ "custom": { "name": "Name", "args": { ... } } }`, usable under `not`, `all` and
  `any`.
- Lint compiles them, so a compile error is a lint error with its line. A throw ends the run
  INCONCLUSIVE `setup:`.
- `examples/fixture/agentic_state.scenario.jsonc` and `hold_time.cs` read both;
  `docs/WRITING-SCENARIOS.md` has how.

## A private loopback group

- A scenario's `"peers"`
  (`{ "host": { "role": "host", "mods": "clean", "plugins": [...] }, "vanilla": { "role": "client", "mods": "none" } }`,
  one host and at least one client) runs one retail `-autoHost` host and `-autoConnect 127.0.0.1`
  clients on loopback UDP, on the one Steam account, each in `<run>/peers/<name>/` with its own
  profile, `player.log` and trace. Mods, plugins and config go per peer.
- Peer names must be unique even when compared without case. Windows would put `red` and `RED` in
  the same folder.
- A framework client carries the framework (`clean` or `mirror`). A bare client (`"mods": "none"`)
  runs no BepInEx and no plugin, only the start-up code that gives it its private PlayerPrefs. Its trace, written by the runner, holds its `player.log` lines and
  `peer.alive`.
- A step's `"on": "<peer>"` runs it against that peer (the host by default). A bare peer takes only
  wait, require and check steps on its log and `peer.alive`.
- `net.role`, `net.transport`, `net.players`, `net.connections`, `net.error_kicks` and `net.rtt_ms`
  are available on framework peers in a loopback group, on a `--steam-mp` host and on a `--join`
  client. Lint a host or client with the same flag you use to run it. `net.connections` counts
  authenticated players on the host, including the host itself, and reads 0 on clients.
  `"lag": true` (or `{ "latency_ms", "drop" }`) runs the host on `LagUdp`.
- The mission needs one `playerControlled` slot per peer (`group_airborne` has four); lint checks
  the count, leaving out a framework peer with `spawn_at`. That peer joins its faction, buys the
  airframe from the player's allowance and spawns in a free hangar, unless the game has already
  given it a mission slot. Slots go to the host and then to each client as it joins, so give
  `spawn_at` to the last peers and leave no spare slot. Lint checks the airbase is in the mission
  and starts with that faction.
- `time`, `freeze`, `unfreeze` and `restart` are refused in a group, `spawn` runs on the host only,
  and `launch` refuses a group.
- The peers' windows tile the work area of the monitor the host's window lands on, a normal window
  per cell, with a title bar and border a person can drag it by, its frame the largest 16:9 size
  that fits the cell (2 side by side, 3 or 4 in 2x2, then 3 columns; `run` refuses `--resolution`
  with two or more windowed peers). They stay restored, never minimized, with focus handed back as
  `--show` does. A group whose only windowed peer is the host takes `--resolution`, and the host's
  window is a borderless window of that size, centred on the whole monitor rather than a cell of its
  work area; it is minimized unless no other app's window shows on that monitor.
- Each peer simulates its own jet, so a framework peer's `fly mode=ai` flies that peer's jet, a
  client's included. `ai` and `truth.ai` run on the host, which simulates every AI aircraft: a peer
  refuses `ai` on an aircraft it doesn't simulate and says which peer does, and a client's
  `truth.ai` lists no AI aircraft. Another peer's slot is a contact like any unit.
- `examples/group/fixture_message` sends the fixture mod's own network message from the host to a
  framework client beside a bare client. `examples/group/furball` hands the host and a framework
  client of `group_furball`'s opposing slots to the combat AI, each with the other as its target,
  beside an AI aircraft spawned on each side.
- `docs/WRITING-SCENARIOS.md` "Test a mod across a private loopback group" and `docs/MULTIPLAYER.md`
  have the detail.

## Watch a built-in mission

- `"mission": "builtin:Escalation"` with `"observe": true` loads one of the game's own missions by
  name and flies nothing: ready once the mission's clock runs, with no aircraft. Lint refuses every
  step that needs the player's aircraft until a `hangar fly=true` step after an `open` gives it one.
- An observer reads `mission.time_s` and, under `truth.factions.<faction>`, `supply.<type>`,
  `vehicle_supply.<type>` and `alive.<type>`.
- A camera target `<type>@<faction>` frames that faction's unit of that type.
- `docs/WRITING-SCENARIOS.md` "Watch one of the game's own missions as an observer",
  `examples/observation/escalation_observer.scenario.jsonc`.

## The aircraft selection menu

`hangar` drives the game's aircraft selection menu through the calls its own buttons and controls
make, one action a step, for a player with no aircraft: an observer (`"observe": true`), or a player
whose sortie ended. The `menu_start` template has no aircraft, so the player starts on the game's
faction screen; an observer's mission file must place no `playerControlled` aircraft, hosting over
Steam too, since the game seats the first player in one, where `open` is refused, and lint refuses
it. Players who join an observing host come in through the menu.

- `open=<airbase>` (its UniqueName or display name) joins the airbase's faction for a player with
  none (the faction screen's Join), then opens the menu there (GameplayUI.SelectAirbase and
  SelectAircraft). It is refused where the map's own click on the airbase opens nothing: after a
  defeat, and at a base with no working hangar (AirbaseMapIcon.ClickIcon).
- `open` waits for the game's first screen: 1 s of sim time after the player joins, the game opens
  the faction screen, or the map for a player who already has a faction (Player.WaitShowJoinMenu). A
  menu opened before it leaves the full map over the cockpit after Fly. The plugin refuses such an
  `open` with `"pending": true`, and the runner asks again until the screen is up. After 30 wall
  seconds the step ends INCONCLUSIVE `setup:`, as it does when time is frozen that early. A `call`
  gets the refusal and has to ask again itself.
- `select=<aircraft jsonKey>` picks an aircraft as a click in the list does
  (AircraftInventoryMenu.SetSelectedType). `buy=true` is the Buy button (BuyAirframe).
- `livery=<name>` picks a livery by the name the dropdown shows.
  `weapon=<mount jsonKey|none> station=<i>` sets one hardpoint set's dropdown, `none` for empty
  (`catalog kind=hardpoints type=<jsonKey>` lists them). `fuel=<0..1>` moves the fuel slider. Each
  sets its control by value, which fires the control's own listeners, and the game keeps the choice
  per aircraft across a close and reopen. The game drops a livery change made while the preview is
  still loading its previous livery (LiveryBehaviour.SetKey), so `livery` is refused while
  `hangar.livery_loading` is true.
- `fly=true` presses Fly (AircraftSelectionMenu.FlyAircraft) and answers ok once it is pressed. The
  spawn request is asynchronous (AircraftSelectionMenu.FlyAircraftAsync), and a spawn the server
  refuses only raises the menu's own panel, so such a refusal shows as the wait on `own.alive`
  timing out, or, in an observer's scenario when a later step waits on or checks an event the plugin
  binds on the player's aircraft (`damage`, `touchdown` and the like), as an INCONCLUSIVE `harness:`
  result 10 s after Fly. `close=true` returns to the map.
- Lint takes exactly one action a step, `station` only with `weapon`, `true` alone for `buy`, `fly`
  and `close`, and a fuel from 0 to 1. For an observer it refuses every action but `open` with no
  `open` since the last `close` or `fly`, since the plugin acts only on a menu `open` opened and an
  accepted Fly leaves no menu. After a step with `fly=true` that follows an `open`, an observer may
  run the steps on the player's aircraft; `restart` stays refused.

Refusals, each naming what to do instead:

- The menu's state: `open` while the player is in an aircraft (a crashed or returned one the game
  has disabled counts as none) or one is spawning, or while the menu is already open (close it
  first), or any other action while the menu is closed.
- The airbase: not in the mission (the reply lists its airbases), held by no faction, held by a
  faction the mission lets no player join, or held by another faction than the player's (both
  named).
- The choice: an aircraft the airbase doesn't offer, one missing from the menu's list (event content
  the mission does not allow) or no aircraft at all, a livery or mount the menu doesn't offer (each
  listed), a livery while `hangar.livery_loading` is true, a station past the aircraft's hardpoint
  sets, nothing selected to buy, an airframe already owned or one costing the player's allocation or
  more (the menu's Buy button is disabled unless the funds are above the price).
- What the menu disables for a player: a weapon dropdown it greys out because another hardpoint
  set's weapon blocks it (HardpointSet.BlockedByOtherHardpoint), a weapon the menu set back after
  the change, a disabled Fly button (with `hangar.blocked`, or before the menu has enabled it), and
  an airbase with no free hangar for the aircraft.
- The game threw: the exception is logged as a button's would be and the step is refused with its
  type and message.
- A game build missing one of the menu's private members disables `hangar` alone, and `ready`'s
  `disabled` names the member.

The sample's `hangar` group is written while the player has no aircraft or the menu is open; while
it is closed it holds `hangar.open` false alone. The reply to every action but `fly` and `close`
carries the same fields.

- `hangar.open`, `hangar.airbase`, and `hangar.selected` (the jsonKey), `hangar.name` and
  `hangar.description` (the menu's text for it).
- `hangar.owned`; `hangar.can_fly`, true only when `hangar.blocked` is `none` and the Fly button is
  enabled; `hangar.preview`, false when the game's preview spawn threw or found no ground.
- `hangar.blocked`: why Fly is disabled, in the menu's own order, `no_preview`, `not_owned`,
  `loadout_cost` or `warheads`, else `none`.
- `hangar.aircraft` (the jsonKeys the menu lists here), `hangar.livery` and `hangar.liveries`,
  `hangar.weapons` (each hardpoint set's mount, `none` when empty), each list one space-separated
  string with a `.count`.
- `hangar.livery_loading`: true while the preview aircraft is loading its livery.
- `hangar.fuel_frac`, `hangar.allocation` and `hangar.cost`.
- The menu refreshes the Fly button, and the name and description after a `select`, on its next
  frame, so wait on a path after each action.
- `docs/WRITING-SCENARIOS.md` "Check an aircraft in the aircraft selection menu, and take it out",
  `examples/hangar/`.

## Reading a result

- Exit code 0 PASS (or MEASURED), 1 FAIL, 2 INCONCLUSIVE.
- `--digest` on `run`, `smoke` or `selftest` prints only the verdict line, the speed the run played
  at, every step that did not pass with the values that decided it, the steps never run, other mods'
  noise as one count and the run folder: a few lines for a pass, about 1 to 2k tokens for a failure.
  `no-agentic digest <run folder>` prints the same for a finished run.
- Read the digest or `story.md` first. `story.md` is the narrative; `verdict.json` is the result.
- Every run and launch session records, before launch, the path, SHA-256 and version of the runner,
  the framework plugin, every artifact under test and the mirrored stack in `run.json`'s
  `artifacts`, with the commit the runner was built from, the one `no-agentic version` prints, as
  `runner_commit`. The story header and the digest show the full hashes of the runner, the framework
  and the artifacts under test, the runner's commit at the end of its `Runner:` line, and the
  mirrored stack as a count. Content with no version metadata reads `version unknown`; a runner
  built outside a git checkout reads `commit unknown`. A run folder from before the commit was
  recorded keeps the lines it wrote, with no commit. Recording only: nothing is refused on a
  mismatch. Quote the hash when you report a result, so it is tied to the build that earned it. A
  Release build of the framework plugin gives the same bytes from the same source in any checkout
  folder and at any commit, when the game and BepInEx assemblies it compiles against and the .NET
  SDK are the same. A comment-only change keeps its hash, and a run's framework hash matches a build
  of that source on another PC with the same game build, BepInEx and SDK. The Release plugin carries
  no PDB and no commit for that reason, so its stack traces in the game's log name methods without
  line numbers; a Debug build keeps its PDB for a debugger. The unit tests build the plugin from two
  copies at two folder depths, and again after a comment-only edit, and compare the hashes; that
  test needs a game folder with BepInEx, from `NUCLEAR_OPTION_DIR` (which `build/Build.ps1` sets to
  the folder it built against) or the Steam library, and reads SKIP without one.
- If the player's aircraft is destroyed or the pilot ejects during a `check` that would fail, the
  step is INCONCLUSIVE `setup:` with the time of the loss. A check that reads `own.alive`,
  `destroyed` or `eject`, even inside `all`, `any` or `not`, still judges the result. So does any
  check in a `"measure": true` scenario.
- The verdict output, digest and story header note a loss before or during the step that did not
  pass. A loss after the decision cannot change it.
- A game that crashes before the runner asks it to quit FAILs the run, even if the last check
  passed. The runner reserves `-crash-report-folder` to keep each game's Unity dumps in `crashes/`
  under its run or peer folder. It checks the exit code and looks for a new `*.dmp` there. A fault
  during shutdown after the game acknowledged `quit` does not change the verdict. An owner's
  takeover still decides the run first.
- An unexpected nonzero exit without crash evidence gives INCONCLUSIVE `harness:`. A clean close
  before quit gives INCONCLUSIVE `owner:` unless the framework reported an error or another peer
  crashed or exited with a nonzero code. A bare client closes automatically on disconnect, so its
  `peer.alive` checks judge a normal disconnect.
- INCONCLUSIVE reasons:
  - `setup:` means fix the scenario.
  - `harness:` means the framework, the PC or a game update. The game changing the time scale, as
    its pause menu does, reads `harness:` too: run the scenario again.
  - `owner:` means the owner took the run over, ended it with `no-agentic stop` or closed the game
    before quit. Run the scenario again for a verdict.
- After the last step, the built-in log check judges each plugin under test: an Error or Fatal line
  from its log source, or a Unity exception with a stack frame in its assembly, FAILs the run,
  unless the scenario expects that error (below). An error the framework logs about itself makes the
  run INCONCLUSIVE `harness:`.
- If `LogOutput.log` is missing, the run ends INCONCLUSIVE `harness:` unless a failed step decides
  it. The runner needs the log even when it checks only the framework. In a group, each peer that
  runs the framework needs its own log.
- BepInEx logs a plugin's lines under its name, never its GUID, so the log check credits a line by
  name only when one loaded plugin has that name. When another loaded plugin has the name of a
  plugin under test, its check is labelled with its GUID and credits it no line under that name. An
  Error or Fatal line there makes the check INCONCLUSIVE `setup:`, naming every GUID with that name,
  and a failed step still decides the run first. A Unity exception with a stack frame in its
  assembly still FAILs it.
- A Unity stack frame identifies a plugin assembly by the full name of the type that declares the
  method, including nested types. A shared namespace is not enough. If two loaded plugin assemblies
  declare the same type name, the frame counts for neither. Another frame in the same stack can
  still identify a plugin. Plugins in the same DLL share its frames.
- Outside a `Stack trace:` section, a method name can also be text in a message. The check leaves it
  unassigned unless the record starts with an exception type ending in `Exception`, or the line has
  a .NET `at ` prefix or a Unity source location (` (at ...`).
- The game writes the names used for this check to `frame-owners.json` in the run folder, one file
  per peer in a group. This keeps large plugin lists out of the size-limited `ready` reply.
- Other mods' errors are listed as noise under the story's header and never judged.
- Never load the trace whole: search it for the lines one specific question needs, or hand it to a
  subagent with that question if your harness has one.
- `no-agentic trace <run folder> [--grep <text>] [--kind h|s|e|c|l|truth] [--peer <name>] [--limit <n>]`
  prints the trace lines that contain `--grep` as written (case-sensitive, no patterns) and are
  records of `--kind` (header, sample, event, command, log line, truth), one JSON object per line,
  for a live session or a finished run. `--peer` reads that peer's trace in a group's run folder.
  `--limit` stops after that many lines and says on stderr when more matched. MCP `trace` takes the
  same arguments, with `limit` 1000 when the call gives none.
- The trace stamps each line a plugin logs through BepInEx with `t` (sim seconds) and `rt` (wall
  seconds since launch), which `LogOutput.log` lacks. It keeps Unity's own log, `Debug.Log` included,
  only from Error up. To split a mod's periodic log lines by time, `--kind l --grep "<their text>"`
  prints them with both, and `--kind e --grep mark` prints when each `mark` step ran.
- The game writes `trace.jsonl`. Once the verdict is decided and the restore has finished, the
  runner replaces it with `trace.jsonl.gz`, about a tenth of its size; a group compresses each
  peer's, and a batch member its own as it ends. A
  run that ends INCONCLUSIVE `harness:`, a failed restore included, keeps its plain `trace.jsonl`
  for whoever looks into it. `no-agentic trace` reads either; `zgrep` also reads the `.gz` where it
  is installed.
- The trace writes a log line identical to the one before it (same level, source and text) only
  once. Its repeats become one log record with `repeat`, their count, stamped with the first
  repeat's `t` and carrying the last one's as `last_t`. That record is written before the next
  record of any other kind or a different line, when the trace closes, or once the repeats are a
  wall second old, so a check or a `since` mark sees every repeat before it, and a mod that logs a
  line every frame adds at most one record per sample instead of one per frame. The story's log
  summary counts every repeat, and `log` and `log_value` checks read a repeat record as the line
  itself, and `no-agentic trace` prints it as it is, `repeat` included. `LogOutput.log` keeps every
  line.

### Draw a flight sheet

On Windows with Python 3.12, point `tools/flight_sheet.py` at a run folder. It reads the
installed game's terrain without launching the game. To see what changed, give `--compare`
two runs of the same test, earlier one first. Both maps and altitude plots use the same scales.

```powershell
python -m pip install UnityPy numpy Pillow scipy threadpoolctl
python tools/flight_sheet.py .agentic/runs/<run> --output sheets
python tools/flight_sheet.py --compare .agentic/runs/<before> .agentic/runs/<after> --output sheets
```

The 1920 by 1080 PNG is named after the run, or `comparison.png`. The tool refuses to replace
an existing file.

The tool needs `run.json`, the mission file (a copy in the run folder works)
and `trace.jsonl` or `trace.jsonl.gz`, not just Tacview. Use `--game "<game folder>"` if the
install moved. It supports Heartland and Inverno, one player aircraft and at most one weapon
type and target. After a restart it draws only the first attempt.

Time starts at the first aircraft sample. For a shot, the sheet follows the flight through the
last weapon end, using `contacts` for weapon and target tracks. Marks use sampled positions.
Release range is the straight-line distance between interpolated positions. A nearby explosion
alone does not confirm a strike. For takeoff the estimate is the first sample above 3 m over
ground in a flight that starts on the ground and uses `fly mode=takeoff`.

Use `--name "TYPE=Display name"` for an aircraft or target key. If you know a weapon's launch
limits, `--rule "WEAPON=60000,20"` gives the `own_launch` type, altitude threshold in feet
and minimum nose pitch in degrees. A single-run sheet can compare the last three fire commands
with those limits for a single shot. A comparison shows only the altitude line. The tool does
not infer a mod's rules from the flight. Use short display names that fit beside the tracks.

### Expected errors

A test that injects a fault into a mod expects the mod to log an error. The header's
`"expected_errors"` names each error the scenario provokes:

```jsonc
"expected_errors": [
  { "source": "NO Agentic Fixture", "contains": "Fixture injected fault", "min": 1 },
],
```

- `source` is the log source of a plugin under test, its name as in its `BepInPlugin` attribute. It
  takes no GUID: a log line carries only the name. Its Unity exceptions count as its own, by stack
  frame, as the log check credits them.
- `contains` is text the error holds, matched case-sensitively anywhere in the line or its stack
  trace, with no patterns.
- `min` is the number of matching lines the run needs, 1 by default.
- A matching line never fails the log check, whose result counts it as expected
  (`0 lines besides 1 expected`). Every other error from that plugin fails the run as before.
- Each expected error gets its own result, kind `expected`, in `verdict.json` and the story: PASS
  once it matched `min` lines, FAIL when it matched fewer, so a fault that never fired can't pass.
  Each result's line gives its count. The digest lists it when it did not pass, as it lists any
  step.
- A miss counts only in a run that ran every step with nothing INCONCLUSIVE, its gates included, and
  whose framework logged no error. In a run that stopped or stalled first, such as at a refused
  ready gate, on a failed `require` or at a `wait` that timed out, the expected error reads
  INCONCLUSIVE `not judged` and never decides the verdict.
- Lint refuses an entry with a field it doesn't know, an empty `source` or `contains`, a `min` below
  1, the same `source` and `contains` twice, a scenario with no plugins entry, a group (each peer's
  log is judged on its own), and the sources `Unity Log` and `NO Agentic Framework`. The ready gate
  ends INCONCLUSIVE `setup:` when a `source` is no plugin that loaded under test, and lists the ones
  that did. It does the same when more than one loaded plugin has the `source` name, and lists their
  GUIDs, since none of its lines could be counted.
- A `launch` session judges its expected errors when it ends, with every miss counted, since the
  calls made to the session provoke them.
- `examples/fixture/expected_error.scenario.jsonc` provokes a known error through the fixture mod's
  `ErrorLine` setting.

For an intermittent startup error, use `retracted_by` instead of `min`:

```jsonc
"expected_errors": [
  { "source": "My Mod", "contains": "INERT", "retracted_by": "RETRACTED" }
]
```

The `expected` result passes if neither line appears, or if the plugin logs one matching error
followed by one non-error line containing `RETRACTED`. The retraction must come from the named
source in `LogOutput.log` (Warning, Message or Info, since the runner does not save Debug). Its text
is a nonblank, case-sensitive substring.

A missing retraction fails a completed run. If the run stops before the plugin retracts the error,
the pair reads `not judged` like a missing required fault. An early, repeated or lone retraction
fails, as does a second matching error. Other errors still fail the built-in log check. Use a
separate entry with `min` for each required fault.

## The owner's takeover key and panel

- The takeover key (F6 by default) in the game window hands the owner their keyboard, mouse,
  controller and the game's sound at 1x, with a `Takeover: <key> to return` box in the corner, until
  the key again locks and mutes as before. Each toggle is an `owner_takeover` or `owner_return`
  event with `takeover_key` and `mission_time_s`, and an Info line in `LogOutput.log`.
- When the key takes over, the framework lets go of what it was flying, holding (`act`) or framing
  (an attached or cockpit camera), and the owner's own input flies the aircraft and opens free cam
  or the pause menu. While the owner holds the controls, a launch session refuses `fly`, `act`,
  `respawn`, `camera`, `video`, `hangar`, `config_menu` and `input` from `call`. In a group only the
  host's window takes over.
- The panel key (F7 by default) opens an IMGUI panel that works with input locked. Its views
  (cockpit, and orbits of `own` behind, side, front quarter and below at 60, 150 or 400 m) move the
  camera alone, `owner_view` in the trace, and the run goes on. Its other buttons (hold, takeoff,
  land, taxi, combat, off, spawns) take over as the takeover key does, input still locked: the event
  names the button, and the story tells the owner's commands as `owner` lines in time order. The
  button beside Land picks where Land lands: each click steps through the player's side's airbases
  and carriers, nearest first, then back to the nearest.
- Two settings of the framework's own plugin set the keys: `Keys.Takeover` and `Keys.Panel` under
  the GUID `com.baanish.nuclearoption.agenticframework`, each any Unity `KeyCode` name. Seed them
  with the scenario's `"config"`, or change them mid-run with a `config` step or `call config`. The
  plugin logs both keys at load, as `Takeover key F6, panel key F7`.
- A takeover taints the run from its first press. The runner sends nothing more, waits for the
  hand-back, the game's exit or the timeout, and ends INCONCLUSIVE
  `owner: taken over by the player at mission time <s> s (t=<t>) with <key>, ...; run the scenario again for a verdict`,
  whatever else passed or failed.

## Solo Flight for games you start yourself

For a fixed-wing playtest without the runner, build the optional menu from the repo root:

```powershell
dotnet build src/SoloFlight -c Release "-p:GameDir=$(./build/Find-NuclearOption.ps1)"
```

With the game closed, copy `SoloFlight.dll` and `NoAgenticFramework.dll` from
`src/SoloFlight/bin/Release/netstandard2.1/` into `BepInEx/plugins/SoloFlight/`. Start the game
normally. The framework stays off. In a runner session the menu stays off instead.

Press **F7** to open or close the menu (`Solo Flight` > `Controls` > `Menu key`). Turn off any
other autopilot first. **Taxi to runway** stops at the runway. **Take off** hands back at 75 m
above ground. **Land at nearest friendly base** looks for a suitable runway and holds the brakes
once stopped. Closing the menu leaves the pilot flying. To take over, move the stick, rudder or
throttle, press a flight control or choose **Give me control back**.

The menu works in single player or while you host alone. If anyone joins, it hands back and closes.

## A locked or idle PC

- Runs work with the PC locked or idle. The runner, and the game for a launch session, keep Windows
  from sleeping while it runs; the display may still turn off.
- A scripted run's `run.json` and story header record when the Windows session was locked; a launch
  session's, only while it boots.
- A screenshot taken while the PC is locked may be blank: this is untested.

## Run folders

- A run folder holds the player's Steam name and SteamID (in `player.log`, `LogOutput.log` and
  NOBlackBox recordings), a copy of the player's PlayerPrefs, and in `live` a config snapshot. It is local and
  gitignored, and not meant to be shared as it is. Screenshots taken in the first 30 s show the
  Steam name too, so check any image before it leaves the PC.
- After the game exits and restore runs, normal completion, `stop` and abandoned-session recovery
  keep the profile's `LogOutput.log` at the run root and delete `profile/`. Groups do this in each
  `peers/<name>/`. Live sessions keep their profiles.
- Post-restore log checks and story writing use the kept logs; `digest` reads `verdict.json` alone.
- `story.md` ends with the run folder's files, every screenshot among them by its path from the run
  folder: `shots/<name>.png` in a single-player run, and `peers/<name>/shots/<shot>.png` for each
  peer of a group, whose screenshots sit in the peer's folder.

## Game code

Verify every game member against a decompile of the game's `Assembly-CSharp.dll` (ILSpy or similar,
kept in the gitignored `.cache/decompiled/`) before relying on it. A missing private member disables
only the command that needs it, and `ready` names it.

## What the framework guarantees

### Offline single player, or a private loopback group, unless the person passes `--steam-mp` or `--join`

- `--steam-mp` on `launch` or `run` (off by default, refused with a `peers` group) hosts the
  scenario's mission as a Steam game with no lobby listed and lets the session run in any
  multiplayer game, for testing in the person's own games across their own PCs and accounts. Another
  PC joins by starting the game with `-autoConnect <host SteamID64>`. `run.json` and the story
  header record it. The game is unlisted but not password-protected: any Steam account with the game
  that knows the host's SteamID64 can join while it runs, and the second PC must use a different
  Steam account, since a second login on the same account disconnects the player.
- `--join <target>` on `run` (off by default, refused with `--steam-mp` or a `peers` group) is the
  other half: it runs the scenario as a client of a host on another PC, such as that PC's
  `--steam-mp` run. It connects only to the target it names, a 17-digit SteamID64 over Steam or
  `<address>:<port>` over UDP (an IPv6 address in brackets), given on the command line or as
  `@<file>` (quoted in PowerShell, `'@host.txt'`), an address file the game waits for at its menu
  (`docs/MULTIPLAYER.md`, "A scripted client on the second machine" and "The address file handoff").
  It hosts nothing: it loads no mission of its own, takes the host's, is never ready without a
  connection to a host, and quits if the host drops or refuses it. A password comes only from the
  body of an `@<file>`: `--join` refuses one on the command line, which lands in `run.json`,
  `status` and the game's own logs, and the body is never logged or recorded. `run.json`'s `join`
  and its saved launch arguments, which `status` prints, hold only `file` or the socket, never the
  address or the file's path; the game's own `player.log` and `LogOutput.log` list the target and
  the host's address. It plays at 1x, the host's time, whatever the scenario's `speed` or `--speed`
  say, and refuses `time`, `restart` and `spawn` steps.
- Without either, a single-player run always launches with `-state SinglePlayer -socket Offline`,
  `--steam` included, which only has Steam start the process with the same arguments. The plugin is
  inert without `-agentic` and there quits on anything multiplayer, whatever a `--game-arg` or the
  player's Steam launch options add.
- A group peer (one with a `peer.json`) is active only in its Multiplayer game on `UDP` or `LagUdp`
  with no Steam game server: a host bound on `127.0.0.1` alone within its head count, a client
  connected to `127.0.0.1` whose host answered its nonce with the run token's HMAC. Anything else
  quits.
- The runner reads every socket on the game port from outside on every tick and kills the whole
  group on any address but `127.0.0.1`.
- In every multiplayer session, the loopback group included, the framework's player says in all-chat
  that an agent drives it, through the game's own chat:
  `This player is driven by an AI agent testing a mod. If this is a real match, it should not be here: please vote to kick it.`
  It is sent at the start of the session, 5 wall seconds after another player joins (at most once
  every 15 s), and every five minutes, inside the chat's rate limit; the 15 s and five minutes are
  on the game's clock, which that limit counts, so they shrink in wall time on a host above 1x, and
  a game whose clock is stopped sends nothing after the first notice. The framework's log records
  each notice (`Agent notice: sent to the chat, for N players in the session.`) once this client's
  chat has accepted it. That is all the plugin knows: the server applies its own rate limit and
  could still drop it. It is a notice for the people in the match, not a lock: the source is open.
- Without `--steam-mp` or `--join`, never the Steam transport, a Steam game server, a LAN or public
  address, or anything a stranger could join. With `--join`, the client reaches out to the one host
  it names, over Steam or UDP, and nothing can join it.

### A group's processes are the run's

- The runner checks that no Nuclear Option runs before the host launches, launches only the group's
  own processes (the host, then each client), lists every PID in the session file, and kills only
  those PIDs.
- Every peer has its own private PlayerPrefs, a bare one too. The group shares one
  `Missions/_agentic <name>/`.
- A group runs `clean`, `mirror` or a bare client's `none`, never `live`.

### Never write the player's install in `clean` or `mirror`

- Doorstop roots BepInEx in the run's own `profile/`. `mirror` copies the install's enabled plugins
  and configs into it and reads `disabledPlugins` only where a plugins entry names it.
- The install's `BepInEx/plugins`, `config`, `disabledPlugins` and `LogOutput.log` stay untouched.
- Known output paths (NOBlackBox's `OutputPath`) are written into the run folder's `outputs/` in
  every tier, setting every line BepInEx reads as that key (the last line for a key wins).
- The framework never moves, renames or deletes a file it did not create, except a `--join @<file>`
  run's handoff files, which the person names for it: the runner deletes `<file>` and `<file>.menu`
  before launch and `<file>.menu` after the run (`docs/MULTIPLAYER.md`, "The address file handoff").
- The only writes outside the run folder are `Missions/_agentic <name>/`, removed after the run, the
  session files in `%LOCALAPPDATA%\no-agentic\`, and a `--join @<file>` run's `<file>.menu` marker. One exception:
  `--save-mission`'s `Missions/<title>/`, written only on request, never over an existing folder,
  and never removed.

### `live` writes only its own plugin and config values, and restores both, verified

- Before anything in the install changes, it copies `BepInEx/LogOutput.log`, `config/` and `cache/`
  into `<run>/snapshot/`. It lists those originals in `<run>/snapshot.json` and each file it will
  create in `<run>/live.json` (`LogOutput.log` among them when the install had none, since the
  framework turns the disk log on).
- Then it copies the framework into `BepInEx/plugins/NoAgenticFramework/` (refusing one already
  there, which it did not make) and writes the framework's `BepInEx.cfg` keys (`WriteUnityLog` among
  them), the scenario's `config` and NOBlackBox's `OutputPath` into the install's configs.
- After the game exits, or in the next command's recovery (the session file records the install), it
  copies back every snapshotted file that differs, deletes the files it created, and checks each
  snapshotted file byte for byte and each created file gone. Anything left is INCONCLUSIVE
  `harness:`, and the next command retries. When a snapshotted file, `snapshot.json` or `live.json`
  is gone from the run folder, a retry can't help: the run is INCONCLUSIVE `harness:` naming what to
  check by hand, its session ends, and a `stop` that ends it exits 2. The same holds when the whole
  `snapshot/` folder or the run folder is gone. With `live.json` but no `snapshot/`, the restore
  removes only the framework DLL. It leaves even configs the run created, in case the player changed them.
- A file BepInEx or a mod creates under `config/` or `cache/` during the run (a first-run config) is
  named in the restore lines and left, unchecked. A plugin's config that a config step or
  `call config` sets a value in is the run's, listed and deleted when it did not exist before.
- The run keeps the install's `LogOutput.log` at the run root for its log checks, from this session
  only. With `AppendLog` on in the install's `BepInEx.cfg` as the session ran with it, the game
  writes after the log the install already had, so when the log starts with the snapshot's bytes the
  run keeps only what follows them, and earlier sessions' errors are never judged. With `AppendLog`
  off, or a log that doesn't start with the snapshot's bytes, BepInEx started the log fresh and the
  run keeps it whole.
- A recovery after hand play leaves that play's `LogOutput.log`.
- When `live.json` is gone (the run folder deleted) with the framework still installed, the restore
  names what to check by hand.
- It never touches `disabledPlugins` or another plugin's folder.
- It refuses while the game runs, while a mod's `Build.ps1 -Install` waits for the game to exit to
  copy into it, on an install whose BepInEx never ran (no `config/`), and any plugins entry but an
  enabled installed folder or a content file already under `BepInEx/plugins`. The install waiter
  refusal identifies the PowerShell process by PID only.

### Never write the player's PlayerPrefs

- Every game the framework launches, a bare peer too, reads and writes a private copy of
  `HKCU\Software\Shockfront\NuclearOption`: the registry file `prefs.hive` in its run or peer folder.
  The player can start the game at any moment of a run and gets their own settings. What they change
  in it stays, and what a test game changes, a `launch --input` session's settings menu included,
  ends with the run.
- Doorstop starts the framework's DLL before Unity opens PlayerPrefs. It copies the key into
  `prefs.hive`, points Unity's two calls that open the key at the copy, writes `ready` to
  `prefs-private.txt`, and then starts BepInEx. Only the game's own key path is redirected: Steam, the
  graphics driver and mods that use the registry see the real one.
- The copy starts with the game's Tacview auto-start setting off, so a player who turned it on gets no
  test recordings in their own Tacview folder. Use `--tacview` to record in the run folder.
  The runner refuses `--game-arg -RecordTacview`. In a session with input on, a person can still
  press the game's record key or turn auto-start on in its menu for the next mission. Without `--tacview` those
  recordings go to their own Tacview folder.
- The runner checks both sides of every launch. If the player's key changes after the game starts and
  before it has its copy, the runner ends the game at once, and it ends one that has no copy after
  30 s. The game then writes its PID through Unity's PlayerPrefs, which must be in `prefs.hive` and
  never in the player's key. If either check fails, the runner ends the game and puts back what it
  wrote, and the run is INCONCLUSIVE `harness:`. While the player's own game runs, it puts back only values that still hold
  what the test game wrote, and names the others it left.
- An export of the key, `prefs.reg` and `prefs.json` in the run, batch or shared session's folder,
  exists only from just before a launch until that game has shown where its writes land. Runs that
  share a session launch one after another for that: each waits up to 60 s for the game before it,
  which takes 3 to 8 s to show it, and is refused after that, or at once when that game's runner has
  died. The wait doesn't count towards the scenario's `timeout`. A session that ended with an export
  still there, because its runner was killed in that time or was version 0.6.0 or older, owes a
  restore: the next command deletes the values the run added and imports the export with `reg import`,
  which keeps Unity's 8-byte `REG_DWORD` floats. If the game has been played by hand since (a newer
  LocalLow `Player.log`), it leaves the key alone and prints that `reg import` instead. While other
  runs keep the session open, its next launch makes that restore first, before it takes its own
  export. After play by hand it is refused instead, and the export stays until the session ends.
- The player's own game may be running when a run ends. The mission folder goes anyway; only a `live`
  install and an owed restore wait for that game to close.
- The session file (`%LOCALAPPDATA%\no-agentic\session.json`) lets the next call recover a crashed
  run or an abandoned launch session once its game is gone. The runner replaces it only after
  writing the complete update beside it, so a crash during the write leaves the previous marker
  readable. Once a session's restore succeeds, or its recovery ends, its marker moves to `last.json`
  beside it, which only `status` reads.

### The framework captures only the game

A scenario's screenshots and videos are the game's own frame (`ScreenCapture` and the camera stack
inside the game), minimized windows included. `tools/Drive-GameWindow.ps1` records the screen region
of the game window, and starts only while the game is the foreground window, so a window raised over
the game during a recording is recorded too; any agent may run it.

### One game at a time

- The runner refuses while any Nuclear Option runs, and kills only the PID it launched (a group's or
  a batch's, only its own PIDs). Under `--steam` that is the NuclearOption process whose command
  line names the run's `player.log`, never Steam or the player's own game.
- It checks again right before every launch for a game it didn't start, the owner's own, and refuses
  naming its PID: wait for it to end or close it. There is no override.
- Runs that all pass `--share` play side by side ("Runs that share one PC"). A sibling's game counts
  only while its registered PID and start time match, so the owner's game still refuses every launch.

### Sound stays off unless `--sound`

- Every run and session is silent: `run`, `launch` in every mode, `smoke`, `selftest`,
  groups, `--join` clients and `--steam` launches. `--sound` on `run` or `launch` (MCP `sound=true`)
  leaves the game's sound on, for a person listening to a check or playing a build. The takeover key
  hands the owner the sound until it is pressed again.
- The framework mutes the game, never the PC: not the output device, its volume, the Windows volume
  mixer, or a process's audio session.
- The plugin sets `AudioListener.volume = 0` at load, which every sound the game plays goes through
  (it has no `ignoreListenerVolume` source, video player or other audio engine), and which never
  touches the player's saved volume. It dies with the process, so a killed run needs no restore. The
  plugin reads the volume back into the trace as a log line:
  `Game sound muted: AudioListener.volume reads 0.`
- An audio capture inside the game (a mod's or a check's own recorder of the game's output) hears
  no source while the game is muted, so a check that captures sound runs with `--sound`, which
  plays it at the PC's speakers too. The listener's volume reaches the capture: on game 0.35, at
  0.001 the capture loses every mono source while stereo ones stay, and at 0.003 and above both
  are there. The framework doesn't raise its mute to that floor, since 0.003 still reaches the
  speakers, and doesn't mute the game's own Windows audio session instead, since Windows keeps a
  session's mute for the game's next launch.
- A bare peer has no plugin, so the game's own master volume (`MasterVolume`, the audio menu's Master
  slider) is 0 in its private PlayerPrefs. The other peers and the player's own game keep the
  player's volume.
- A group's run.json gives each peer's `audio`, read from its Windows audio sessions and never set:
  when its session showed, when the player had muted it, and any sound that reached the speakers
  (`heard_s`, `peak`).
- A game started by hand outside the framework, such as a client launched with `-autoConnect`, is
  not muted by it.
