# Reference

Every command, option, step and sample path `no-agentic` offers, and what the framework guarantees. `AGENTS.md` is the entry; `docs/WRITING-SCENARIOS.md` is the how-to for a scenario whose verdict means what it says; `no-agentic lint --list` is the authoritative list of step kinds, arguments, conditions, paths and events. Every `no-agentic` below runs as `.cache/tools/no-agentic` from this repo after `pwsh -File tools/Install-Local.ps1`.

## Install and run

- `pwsh -File tools/Install-Local.ps1` (game closed) builds against the installed game, runs the unit tests and installs the tool into `.cache/tools`, nothing global. Pass `-GameDir '<game folder>'` if the Steam lookup fails.
- Reinstall with the same script after pulling changes. A connected MCP server may keep running on the copy it started with; new processes get the new build.
- Requirements: Windows, Steam running, and BepInEx 5.4.22 or later in the game. The tool finds the game in any Steam library, else at `--game-dir <dir>` or `NUCLEAR_OPTION_DIR`. On another OS only `lint` (without `--save-mission`), `digest` and `mcp` run; every other command exits 2 with `no-agentic <command> needs Windows` before it writes anything.
- Scenarios point at the mod's build folder by path, wherever the mod's repo lives.
- Run folders land in `.agentic/runs/` under the current directory. The runner refuses a run folder inside the game install or inside a plugins entry.
- Global install, the alternative: after `pwsh ./build/Build.ps1`, `dotnet tool install -g NoAgenticFramework.Runner --version 0.2.0 --add-source artifacts` puts `no-agentic` on the PATH for use from a mod's own repo root, with run folders under it. Uninstall first to replace the same version.
- In place, with nothing installed, once `pwsh ./build/Build.ps1` has built the plugin: `dotnet run --project src/NoAgenticFramework.Runner -c Release --no-build -- smoke <mod build folder>`.
- The CLI refuses an unknown command, an unknown or repeated flag, and a flag missing its value, and lists the valid arguments for that command (`realtime=true` once ran silently at 4x).
- `no-agentic doctor [--game-dir <dir>]` (MCP `doctor`) tries each thing a launch needs without launching: the session lock under `%LOCALAPPDATA%\no-agentic`, an export of the PlayerPrefs key, the game folder and its BepInEx version and Doorstop config, a test folder under the Missions folder, no Nuclear Option already running, whether BepInEx has run once (its `config` folder, which only `live` needs; missing reads ok with that note), Steam running, and the game build id. Each prints `ok` or `blocked` with its path and error; exit 0 when all are ok, 2 otherwise. Run it before handing a game queue to a sandboxed agent.
- `no-agentic status [<run folder>]` (MCP `status`, optional `folder`) reads the session file and the latest or named run folder without recovering anything: whether a session is live, its PID, run folder, kind, tier and input, the launch arguments, each game's PID with its launch and exit times (`games`), whether a restore is pending or completed, and the runner's own identity. The session file is one per Windows user, whichever install wrote it, so `status` from any copy of the runner sees a game another copy started. With no folder it reports the open session's run; with no session open, the run of the session that ended last (`last.json` beside the session file), from any install; and only before any session has ended under a runner that writes `last.json`, the newest folder in `.agentic/runs/` under the current directory. `command` is the command that started the session (`run`, `launch`, `sweep`, `queue`, `batch`, `smoke` or `selftest`), `command_folder` the sweep, queue or batch folder it runs in (null for a command on its own), and `session_runner` the path of the runner that started it; all three are null for a run another session owns, or one started by a runner from before they were recorded. A sweep or queue opens a session for each run, so between its runs `live` is false and `status` names the run that just ended, with the sweep's or queue's `command` and `command_folder`. A batch's session is the batch folder (`run`), live while any member's game runs; each member's run folder is inside it. A session other than the named run's is reported in `other_session` with the same fields.
- `no-agentic version` (or `--version`) prints one line: the runner's version, its bundled plugin's version and the commit it was built from, the last when the build knows it (`no-agentic 0.2.0, plugin 0.2.0, commit <sha>`). It runs anywhere. The MCP server reports the same version and commit.
- `no-agentic prune [--root <dir>] [--older-than <days>] [--media|--all] [--apply]` frees disk space taken by old run folders, on any OS. Without `--apply` it only prints its plan: how many run folders are at least `--older-than` days old (7 by default, counted from its `run.json`'s last write), then each of them with something to free or kept whole, with its age, size, verdict and what removing its bulk frees, then the total. A run folder is a folder holding `run.json`; prune looks for them under the root (`.agentic/runs/` under the current directory unless `--root` names another, such as a mod repo's, or one run folder), through folders that are not run folders, such as a batch's, and never through a junction or symbolic link. Nothing else under the root is touched. By default it removes each selected run's `profile/` copy and raw `videos/*.rgb` frames, in the run and in each `peers/<name>/`, except a `profile/` whose `LogOutput.log` was never copied beside the run, and keeps `run.json`, `verdict.json`, `story.md`, the logs, the trace (`trace.jsonl` or `trace.jsonl.gz`), videos and screenshots; `--media` also removes `videos/*.mp4` and `shots/*.png`; `--all` removes whole run folders. The session's run (`status`), live or waiting for its restore, is kept whole, as is every member of a session's batch; `--apply` holds the session lock while it reads the session and plans, so a run starting then is either seen or not yet on disk, and it refuses while a scripted run, or a launch until its game is ready, holds the lock. Exit 0 when the plan printed or every path was deleted, 2 on a bad argument, an unreadable session marker or run folder, a held session lock or a path it could not delete, each listed.

### Tiers

A scenario's `"mods"` picks what loads beside its plugins entries.

| Tier | Loads |
| --- | --- |
| `mirror` (default) | The installed mod stack, with each build swapped in for its installed copy. |
| `clean` | The framework and the scenario's builds alone. |
| `live` | The real install as it is: after a mod's own install script, a NOMM (Nuclear Option Mod Manager) install, a release. |

### Plugins entries

- A build folder.
- `installed:<id>`: a plugin folder in the install's `BepInEx/plugins`, then `disabledPlugins`, by its NOMM `meta.json` id where it has one, else its name. Lint lists the ids it can see when one is wrong, and refuses a folder holding no plugin (a content addon).
- `content:<file> host=<guid> keys=<jsonKey>[,...]`: a content addon with no plugin of its own, such as a Blueprinter `.nobp`, copied under the profile's plugins. In `mirror` it replaces the installed copy of the same addon, matched by file name without its version. Its ready gate needs the host loaded and `catalog` listing every key. A host registers its units after the main menu loads, so the game's start into the mission, and a `--join` client's join, waits up to 60 s, until the game lists every content key, the header's `"aircraft"` and the type of every aircraft, vehicle and ship the mission file places (a `builtin:` mission adds none). The host's log check judges its errors. In `mirror` the host scans every installed addon too, so use `clean` to judge one alone.
- `live` takes only `installed:` entries enabled in `BepInEx/plugins` and `content:` files already under it, gated in place with nothing copied.
- `no-agentic smoke installed:<id>` runs `mirror`. `--live` runs it in `live`, the only way smoke writes the install.
- To test a weapon a mod adds, give the player's jet a loadout that carries it, its keys from `call catalog kind=hardpoints type=<aircraft jsonKey>`: `docs/WRITING-SCENARIOS.md` "Test a new weapon", `examples/actions/custom_loadout.scenario.jsonc`.

## Lint

- `no-agentic lint <check>.scenario.jsonc` checks the scenario and its mission without the game. Exit 0 clean, 2 on errors, each error with the valid set.
- `no-agentic lint --list` prints every step kind, argument, condition, path and event it accepts.
- `launch` takes a draft with no steps. `lint` and `run` refuse a scenario with nothing that decides a verdict: it needs a check, or `"measure": true` with a record.
- A content bundle may be reachable through only one plugins entry. Building the profile refuses a bundle that a build folder and a `content:` entry both supply, or that two entries name, naming both sources.
- A non-empty `savedLoadout.Selected` needs one entry per hardpoint set. Lint checks its structure offline; the ready gate compares its count with the loaded aircraft's hardpoint sets and ends INCONCLUSIVE `setup:` on a mismatch, naming both counts. An empty array asks for the default loadout.
- `--save-mission "<title>"` on `lint`, `run` or `launch` (MCP `save_mission`) also writes the scenario's mission as `Missions/<title>/` for a person to play. Its aircraft, vehicle and ship spawns become mission units timed by hidden WaitSeconds objectives; its commands are left out. It refuses an existing folder, an `_agentic` prefix and path characters. `docs/WRITING-SCENARIOS.md` "Save the mission for a person to play" has the detail.

## Launch sessions

- `no-agentic launch <check>.scenario.jsonc` boots the scenario's mission with its tier and plugins and prints `{"pid", "port", "run"}` once the mission is ready. It ignores the steps, so a draft needs none. The game keeps running.
- `no-agentic call <command> key=value ...` sends one command and prints the plugin's JSON reply. Commands: `ready`, `state`, `fly`, `mark`, `time`, `catalog`, `spawn`, `config`, `watch`, `screenshot`, `act`, `restart`, `ai`, `analyze`, `suggest`, `ui`, `perf`, `mass`, `camera`, `video`, `hangar`, `config_menu`, `freeze`, `unfreeze`, `handoff`, `input`. Exit 0 ok, 1 refused by the game (the reply's `refused` says why), 2 not delivered (no live session, an unknown command, or no answer).
- A value with spaces is one argument, quoted as your shell quotes one: `no-agentic call config guid=<guid> "section=Keys and Limits" key=<key> value=<value>`. The runner never splits a value. MCP `call` takes `args` as an object, so it needs no quoting.
- `call state` prints the latest sample as one object (`own`, `contacts`, `threats`, `fly`): the quickest way to learn the paths a check can read. `call state tier=truth` adds the `truth` block beside it.
- The `input` step and `call input` drive a virtual keyboard and mouse under UnityEngine.Input, which a mod's hotkey reads, and while the pointer is driven a virtual Input System mouse, which the game's UI reads: a UI element under it gets hover, press, click, drag and scroll as from a person's mouse, and the cursor is unlocked while it drives. Both work with the game unfocused. Each takes exactly one action, and a place is `<x>,<y>` in screen pixels from the bottom left, `unit:<UniqueName>` or `unit:own` for where that unit's icon sits on the open full map when the step runs (refused while the map is closed, the player's side shows no icon for it, or the icon is off the screen), or a UI graphic's name (`call ui` lists them), whose centre it means, with `<Parent>/<name>` picking one of several of that name as `act click` does:
  - `key=<KeyCode>` or a combo such as `key=Shift+1` or `key=LeftControl+S` (`Shift`, `Ctrl` and `Alt` are the left ones, `up`, `down`, `left` and `right` the arrows, a bare digit the number row), or `button=left|right|middle`, with `press=down`, `up` or `tap`. A tap holds for `frames=<count>` or `seconds=<sim seconds>`; a down holds until its up. A press of a key already down, or an up of one not down, is refused. A mod that reads a key by name (`Input.GetKey("left shift")`) sees it too.
  - `pointer=<place>` moves the pointer there, and `pointer=off` gives it back. A click is a pointer step, then a `button=left press=tap frames=<count>` step, both through the game's UI as a person's mouse; one input step never takes both. A move or `pointer=off` sent while a mouse button is due to go up (a `frames=` tap, or an up) takes effect the frame after it goes up, so the button lets go where it was pressed and the click lands; the reply names that frame. A move or `pointer=off` while a `seconds=` tap holds a mouse button is refused.
  - `drag=<place> from=<place>` presses at the start, moves to the end over `frames=<count>` or `seconds=<sim seconds>` a step each frame, and releases there; `button=` names another button than left.
  - `scroll=<notches>`, up positive; one notch reads as one notch of a real wheel. The game's own wheel action, Zoom View, which zooms the full map, gets the notches one frame each, and a scroll sent while one is still rolling is refused.
  - `text=<characters>` types them in one frame through `Input.inputString`.
  - A change shows from the frame the reply names, and a down, an up, a scroll and typed text last that one frame, as Unity's do. A step doesn't wait out a tap or a drag, so a check after it takes a `within` (`examples/fixture/input_keys_and_pointer.scenario.jsonc`). While the framework drives the pointer, the PC's own mice are disabled in the game, since Unity's UI shares one pointer among every mouse and a nudge of the real one would move it. `pointer=off`, a takeover and a stage hand-off remove the virtual mouse, enable the real mice again and restore the cursor lock, and a takeover and a hand-off also release every key. A game launched behind another window reports itself focused (`Application.isFocused` true) until it first sees a focus change, so to check the unfocused path, bring the game's window to the front once and then another window over it. The getters pass through to Unity while the framework drives nothing, and a virtual key is never written as `human_input`.
- `call spawn kind=missile type=AAM2 faction=Boscali back_m=3000 left_m=1500 speed_mps=450 name=m1` puts a missile behind-left of the player, aimed at it. `target=<UniqueName>` aims it at another unit; `target=none` flies it on the player's heading with nothing to guide on. The sample then names it under `threats.missiles`.
- `no-agentic stop` quits the game, restores, and writes the session's `story.md` with every call in time order and no verdict.
- While a session is live, `run`, `smoke` and `launch` refuse.
- Physical input is locked as in a scripted run (`input_locked` in the trace), since Rewired hands keyboard and joystick input to the game even while it is minimized and unfocused. The game's sound is off in every run and session unless `--sound` ("Sound stays off" below).

### Hand-play: `launch --input`

- `launch --input` leaves physical input on, for a person who takes over the window. Add `--sound` (MCP `sound=true`) when they should hear the game.
- To hand a build to a person to play, follow `AGENTS.md` "Hand a build to a person to play".
- `spawn_at` is a group-peer field only. Every launch, `--steam-mp` included, auto-hosts the scenario's mission (`--steam-mp` hosts it as a Steam game instead of offline), with its player aircraft already placed when the mission places one. For a person to pick and spawn their own aircraft, launch a scenario on the `menu_start` template with `"observe": true`, which starts on the game's faction screen with no aircraft; or `--save-mission "<title>"` writes the mission for the person to open from the game's own menu.

### Session lifetime

- The plugin's idle watchdog quits a game that gets no command for 600 s. It applies to scripted runs, plain `launch` sessions and `--computer-use` sessions. A `launch --input` session never idle-quits: the person ends it by closing the game, then `stop` restores. Nor does a `launch --stage` session once its staging has completed.
- The next `run`, `smoke`, `selftest`, `launch`, `call` or `stop` recovers an ended or abandoned session: restore, logs and `story.md`. `lint` and `digest` leave it.
- Scripted runs send an internal `ping` to every framework peer every 240 wall seconds while waiting. Their `timeout` can be up to 18,000 s, five hours. Groups with a bare peer remain capped at 540 s.
- End a `live` launch session with `stop`. Until `stop` or the next of the commands above, the install keeps the framework plugin, the scenario's seeds, the framework's `BepInEx.cfg` keys and NOBlackBox recording into the run folder, and a game started by hand meanwhile runs with them.

### Drive the window yourself

- The runner's input reaches only what `act` and `input` drive. For the full map (M) or map clicks, run `launch --input` and use `pwsh tools/Drive-GameWindow.ps1`:
  - `-Action key -Key 0x4D` presses a key.
  - `-Action click -X -Y` clicks; `-Right` right-clicks, for a menu such as a leaderboard player's.
  - `-Action record -Seconds 12 -Out <clip>.mp4` records the game window alone with ffmpeg, for a demo video with the map or other screen-space UI, which a `video` step leaves out. It blocks, so start it in the background and spawn or fly while it runs.
- Run the script only on a PC nobody is using: every action brings the game window to the front, and the input is real mouse and keyboard input that lands wherever the person is working.
- Take stills with `no-agentic call screenshot name=<name>`, the game's own frame, written to the run's `shots/`. The script takes none: a capture of the screen on a display with Windows HDR and Auto HDR on clips the game's sky and ground to white.
- A recording is that same capture of the screen, so it clips the same way while Windows HDR is on. It refuses to start while another window stays in front, naming that window's title and handle, since a capture of the screen region would take whatever covers the game. It checks once, at its start: a window raised over the game during the take is recorded, so keep the desktop untouched while it runs.
- Check a visual change this way before handing it to a person.
- On a second PC it runs in that desktop through a scheduled task with `/IT`, and the PNG comes back over scp.

### Computer use

- `no-agentic launch <check>.scenario.jsonc --computer-use` starts a session for Codex's own computer use (the ChatGPT desktop app in Codex mode, with the Computer Use plugin on) to drive a UI no command reaches: a mouse-driven map tool, an IMGUI window, a menu flow. Never flight or timed input.
- It boots as `launch` does, with physical input on, a 1920x1080 window (`--resolution` names another) brought to the front once the mission is ready, and `run.json`'s `input` reading `computer_use`.
- On stderr it prints the `[computer_use.windows] always_allowed_app_ids` entries Codex needs (`NuclearOption.exe` plus each `--allow-apps <exe or app id>,...` entry for a mod that opens a window of its own) and a prompt that points Codex at the game.
- The person allows them at Codex's own prompt (Always allow) or in `$CODEX_HOME/config.toml`. An agent never edits a Codex config.
- Every key or mouse press in the game is written as `human_input`. In that session it is Codex's own input and never a spoiler, since a session has no verdict.
- Judge what Codex did with `call state`, `ui` and `config`, then `stop` and `story.md`. Its clicks send no command, so call something within 600 s.
- `docs/WRITING-SCENARIOS.md` "Drive a UI no command reaches with computer use" has the flow and which model to pick.

## MCP

- `no-agentic mcp` serves these commands as MCP tools over stdio: `lint`, `run`, `smoke`, `selftest`, `sweep`, `queue`, `digest`, `trace`, `launch`, `call`, `stop`, `doctor`, `status`, and `result`, which returns a run's digest once it ends, since a run outlasts a client's tool timeout. Every CLI flag of `run`, `launch`, `smoke`, `selftest` and `queue` has an MCP parameter.
- The server reports its runner version and SHA-256, and says when the installed `.cache/tools` copy is newer than the one it runs: reconnect the server to use the new build.
- The repo's `.mcp.json` registers the `.cache/tools` copy for Claude Code, so a connected server never holds the build output `Build.ps1` writes. A running server holds that copy instead; the install moves it aside rather than overwrites it, so the server needs no stopping.
- The repo's `.codex/config.toml` registers the same copy for Codex in this repo only, loaded once the project is trusted. Elsewhere, with the tool installed globally, Codex takes `codex mcp add no-agentic -- no-agentic mcp`.
- Run folders land under the server's working directory.
- The MCP server starts outside an agent's shell sandbox. When a sandbox blocks a launch (the session lock, the PlayerPrefs registry key, the game or Missions folder), drive the runner through the MCP tools.

## A batch of single-player runs

`no-agentic batch <check>.scenario.jsonc <check>.scenario.jsonc ... [--game-dir <dir>] [--speed <n>|--realtime] [--uncapped] [--potato|--headless]` runs two or more offline single-player scenarios at once on one PC, each in its own game with its own run folder and verdict. Use it to gather data or run several checks against one build faster than one after another.

- Each member is a child `no-agentic run` of its scenario, with the batch's flags. Launches go one at a time; the games then run side by side. Each member's mission folder is `_agentic <mission> m<n>`, so two members can play the same mission.
- Each game quits and prints its verdict as soon as its own scenario ends, under `--- m<n>: <scenario> exited <code> ---`. The batch ends when the slowest member does.
- PlayerPrefs are exported once before the first launch and restored whole once, after every member's game has exited, since every game writes the same key. The batch also checks the Missions folder holds what it held before.
- Every game runs at the 60 fps cap by default; `--uncapped` lifts it for every member.
- The batch folder (`.agentic/runs/<time>-batch/`) holds each member's run folder (`m<n>-<scenario>`), its console output (`m<n>.log`), and `batch.json` with each member's exit code and the restore's result.
- Exit code: the worst member's (0 PASS or MEASURED, 1 FAIL, 2 INCONCLUSIVE), or 2 when the restore did not check out.
- Before anything launches it refuses (exit 2, INCONCLUSIVE `setup:`) a group scenario, a `live` one (it writes the install every member shares), one with a `perf` or `slices` step (the other games would skew its frame times), and under `--headless` one with a `screenshot` or `video` step.
- Exit code: a member that ended any other way (crashed or killed) counts as 2.
- Ctrl+C on the batch ends every member's run as Ctrl+C ends a lone run (INCONCLUSIVE `harness: cancelled`), then the batch restores as usual.
- To find a PC's safe N, run the MEASURED scenario you mean to batch at 1x (`--realtime`, with no `time` or `freeze` step) and raise N one game at a time. Stop at the first N where a member's sim time falls behind wall time or free memory with every game running drops under 4 GB. A member falls behind when its trace's `t` gains less than its `rt` across the whole stretch every game runs (under 1.000 sim seconds per wall second), or when it ends INCONCLUSIVE `harness: sim time stopped`. The trace rounds `t` and `rt` to the millisecond, so two neighbouring samples are too close to judge. Use the largest N clear of both. That N holds for that scenario's mission, mods and flags, so find it again for a heavier one. Each game used about 2 to 4 GB on the PCs measured, and CPU can run out before memory: memory held one PC to 2 games, and CPU held another to 9. Physics records match a lone run's within its run to run spread as long as the games keep their speed.

## A queue of runs

`no-agentic queue <queue file> [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--digest] [--speed <n>|--realtime] [--uncapped] [--steam] [--game-arg <arg> ...] [--sound] [--activate] [--potato|--headless] [--stop-if-running <name>[,<name>...]]` runs the scenarios a queue file lists one after another, one game at a time, and takes new lines while it runs. Use it for a list of checks that grows while the first ones run.

- A queue file holds one scenario path a line, relative to the file or absolute, optionally followed by that run's flags: `perf.scenario.jsonc --realtime`. Blank lines and lines starting with `#` are skipped. A path listed twice runs twice. A path that holds spaces goes in double quotes, as on the command line: `"my checks/perf.scenario.jsonc" --realtime`.
- A line takes `--speed <n>` or `--realtime`, `--uncapped`, `--steam`, `--game-arg <arg>` (repeatable), `--activate` or `--no-activate`, `--sound`, and `--potato` or `--headless`. Each replaces the queue's flags of the same kind for that run only: a line's `--realtime` replaces the queue's `--speed 4`, its `--potato` the queue's `--headless`, and its `--game-arg` values all of the queue's. The queue's other flags still apply. `--game-dir`, `--show`, `--resolution`, `--monitor`, `--digest` and `--stop-if-running` hold for the whole queue and are refused on a line.
- Each line is an ordinary `run` of its scenario with those flags, with its own run folder under `.agentic/runs/`. A line the queue cannot read (a flag a line does not take, an unknown or repeated flag, a bad value, an unclosed quote) counts as INCONCLUSIVE `setup:` with the reason, as does a scenario the run refuses before launch, and the queue goes on to the next line.
- Before each run the queue reads its file again and starts the first line not yet run, so a line appended while a run plays is run after it. A line is matched by its scenario path as written and which occurrence of that path it is, never by its flags, so a line of another path inserted above one already run moves no run onto another (one of the same path takes the earlier occurrence, so add it below instead), and a line whose flags change after it ran is still skipped. To run it again with new flags, list it again or delete `queue.json`.
- The queue's folder is `.agentic/queues/<file name>/`. `queue.json` lists each run's line, scenario, run folder, verdict, reason, start and duration, written after every run, so a queue cut short keeps what ran. Started again on the same file, the queue skips the lines already run, whatever flags the queue or its lines now give. Delete `queue.json` to run them all again. A queue started again that runs nothing, since every line had already run or the file lists none, opens its summary with `Ran nothing:` and why, and exits 2. A folder holding another queue file's state of the same name is refused. A second process started on the same queue while it runs is refused.
- To end a queue early without cutting a run short, put a file named `stop` in its folder, which the queue prints when it starts. Before each run the queue looks for it, and when it is there writes the summary from the runs so far, opens it with `Stopped before line <n>`, and exits 2. The queue never deletes the stop file, and refuses to start while one is there. Ctrl+C also ends the queue, but ends the run in progress as INCONCLUSIVE.
- Before each run the queue also checks that the PC is free, for a queue on a PC a person uses. It stops when a Nuclear Option runs, when Steam reports a running game (`HKCU\Software\Valve\Steam` `RunningAppID` is not 0), or when a process named in `--stop-if-running` runs (MCP `stop_if_running`), such as a game started outside Steam. `--stop-if-running` takes process names, comma separated, with or without `.exe`. The queue stops as it does on a stop file: it writes the summary from the runs so far, opens it with `Stopped before line <n>:` and the check that failed, with the process and its PID or Steam's app id, and exits 2. It never waits for the PC to free up. Started again, it resumes at that line.
- At the end or on a stop it prints and writes `summary.md`: each run's line, scenario, run folder, verdict and duration.
- Exit code: 0 when every run passed or measured, 1 on a FAIL, 2 on an INCONCLUSIVE, a stop, or a queue that ran nothing, including one started again after every line ran or on a file emptied since, whatever the earlier runs' verdicts.

## Self-test

After a change to the runner, the plugin or the verdict rules that can change a verdict, run `no-agentic selftest`. It runs the six scenarios in `templates/selftest/` on the real game (six launches) and prints each one's expected and actual exit code; exit 0 when all match.

## The game window

- The window is minimized as soon as it appears, with `SW_SHOWMINNOACTIVE`, so no other window is activated in its place. When the game takes the foreground, the runner hands it back to the window that had it before launch the moment Windows reports the change, then minimizes it. `--show` on `run`, `smoke` or `selftest` keeps it restored and hands focus back instead.
- The plugin refuses every activation of the game window from the moment it loads until the owner's takeover, a `handoff` or the game's exit, with a CBT hook on the game's main thread, in every `run`, `smoke`, `selftest` and `sweep` and in a `launch` without `--input`, `--stage` or `--computer-use`. A group's games that load the plugin (every peer but a `mods: none` one) and a `--join` client do the same, following the command that started them. That covers the game's own request for the foreground at launch and any Windows makes later, such as activating the window as the next in Z order when another app's window goes away. Windows has already taken the foreground from the person's window when the hook sees the activation, so the hook also gives the foreground back to the last other window that held it. A mouse click in the window is a person reaching for it, so it activates the window as usual: to take over a minimized run, click its taskbar button, which restores it without activating it, then click in the window and press the takeover key. `LogOutput.log` and the trace's log records name the process whose window had the foreground at each activation, and say whether it was refused and given back or a click.
- `--activate` on `run` or `launch` (MCP `activate`) turns that refusal off, for a session a person plays or watches: the game may take the foreground at launch, and the runner hands it back as above. `launch --input`, `--stage` and `--computer-use` imply it, since a person or Codex works in that window. `--no-activate` on `run` (MCP `no_activate`) is the default spelled out.
- Without `--show`, a game whose monitor shows no other app's window also stays restored with its focus handed back, and `focus.window` reads `restored on an empty monitor`. A window counts unless it is minimized, cloaked, a tool window, the desktop or a taskbar.
- It is a 1280x720 window. `--resolution 2560x1440` (on those commands and `launch`, MCP `resolution`) requests a borderless window of that size. Screenshots use the actual game frame, even when minimized. Unity can clamp the window to the monitor. The runner warns if the requested size does not fit any detected monitor, or does not fit the one named by `--monitor`. `run` refuses it with a `peers` group, whose windows tile the monitor instead.
- `--monitor <w>x<h>` (the one monitor of that size and orientation, such as `2560x1440`) or `--monitor primary` on the same commands (MCP `monitor`) moves the window onto that monitor, borderless at its full size unless `--resolution` names another, shown with focus handed back as `--show` does. A group tiles that monitor. A size no monitor has, or two share, is refused with the list of monitors.
- `run.json`'s `monitor` block says where the window was put and when. Its `focus` block says which path ran and every move of the foreground between the game and other apps that Windows reports, however short. When the holder at the end of the steps differs from the last move reported, a closing entry marked `read at the end` gives it, timed when it was read: the move happened earlier, unreported. `pwsh tools/Watch-Foreground.ps1 -Seconds <s>` prints every foreground change with its process from outside the run, and only reads the foreground.

## How the game is started

- By default the runner starts `NuclearOption.exe` itself. Steam adopts the process, but its overlay never shows in it.
- The runner has to run in the signed-in user's desktop session. An ssh shell runs in Windows session 0, which has no desktop, so the game can't open its window there and stalls at startup with "DX11 could not switch resolution" in `player.log`. A run or a launch from session 0 is refused before the game starts, and `doctor` reports it as blocked. `--steam` is not refused, since the running Steam client starts the game. From ssh, start the runner through a scheduled task that runs as the signed-in user with an interactive logon (`New-ScheduledTaskPrincipal -LogonType Interactive`) with the task action's working directory set to the folder the run should use (`New-ScheduledTaskAction -WorkingDirectory`), since a task otherwise starts in `System32`, and read its output from a file.
- `--steam` on `run` or `launch` (MCP `steam`) starts it through Steam instead, `steam.exe -applaunch 2168680 <the runner's arguments>`, as Steam's Play button does: Steam's overlay comes up with its FPS counter, and the player's own Steam launch options apply. The runner's arguments arrive unchanged, so the tier, mission, window, frame cap, ready gate, session lock and restore are the same. The game's PID is the NuclearOption process that appears within 60 s of the launch; none is INCONCLUSIVE `harness:`. Refused with `peers`: Steam starts one copy of the game per account.
- `--steam` is not `--steam-mp`. `--steam` changes only how the game process is started, and the run stays offline single player; `--steam-mp` changes how the mission is hosted. Either goes without the other.
- `--game-arg <arg>` on `run` or `launch` (MCP `game_arg`, a list), once per argument, adds it to the game's command line after the runner's own, with or without `--steam`: `--game-arg -force-d3d12` runs the game on DirectX 12. In a group every peer gets it. An argument the runner sets itself (`-mission`, `-socket`, `-limitframerate`, `-screen-width`, `-logFile` and the rest of `Game.RunnerArgs`, every `-agentic` flag, every `--doorstop-` flag) is refused. Each argument reaches the game whole, a space, a double quote or a trailing backslash included.
- `run.json`'s `launched_by` (`direct` or `steam`) and `game_args`, the story header's `Launch:` line and `status` say how the game was started. Frame times compare only between runs started the same way with the same arguments.
- `run.json`'s `games` lists every game the run started, in launch order: a single-player run's one game, or each group peer's, named by its `peer`; a batch member's run.json lists that member's game. Each entry has the game's `pid`, `launched_utc`, when Windows started the process, and `exited_utc`, when it exited, both ISO 8601 in UTC. The runner writes each entry the moment its game starts, so a live run's `run.json` and `status` show it, and the exit time once the game is gone: a scripted run's at its end, a launch session's at `stop`. `exited_utc` stays null while the game runs, and when no runner saw it exit: a launch session's game that quit without `stop`, or a run whose runner died, which the next command's recovery ends. Under `--steam` the PID is the game's own, not Steam's.
- Each `games` entry also says how its game ended, once it has: `exit_code`, the process's exit code; `exit_cause`, who ended it: `itself` (the game exited without the runner asking: a crash, the plugin's idle watchdog, a person), `quit` (the runner asked it to quit, at a run's end or at `stop`, and it did) or `killed` (the runner killed it: no quit within 30 s of asking, a group peer with no plugin or one bound outside loopback, a stopped group session's clients, selftest's end of the game); and `crashed`, true when the code is a Windows NTSTATUS error (0xC0000000 and up, such as 0xC0000005 or 0xC0000409) and the game ended by itself. A kill always leaves 0xFFFFFFFF, inside that range, so a killed game is never a crash. Nor is a game that faults while shutting down after the runner asked it to quit, as a headless group client can with 0xC000041D: it reads `quit` with `crashed` false, and keeps its code in `exit_code`. `exit_code` is a signed 32-bit number, so 0xC0000409 reads -1073740791. The story header's `Exit:` line tells the same in words, a crash's code in hex: `Exit: crashed with 0xC0000409.`, a shutdown fault's too (`quit when the runner asked, then faulted while shutting down with 0xC000041D`), or per peer in a group. The runner reads the code from the handle it holds on the game: its own child for a direct launch, a handle opened by PID while the game runs for `--steam` and for `stop`, so every launch kind records it. A batch member and each queue run end their game as a single run does. All three fields stay null while the game runs and whenever `exited_utc` does, since no process handle outlives a runner that didn't see the exit.
- Steam keeps naming the game in `HKCU\Software\Valve\Steam` `RunningAppID` for a few seconds after it exits, so on Windows a run's restore, `stop` and recovery wait up to 10 s for that value to clear before they return, and a caller's own check of it before its next launch sees the game closed. A value still set after 10 s doesn't fail the run: `run.json`'s `restore.restored` notes it, and `stop` prints it.

## Act, spawn and restart

`act` does one thing per command, through the game's own control calls:

- `station=<i>`: a bad index lists the aircraft's stations, each with the missile type `own_launch` and `missile_end` carry.
- `target=<UniqueName>[,<UniqueName>...]`: the units become the whole target list in that order, each needing a HUD marker. `target=all:<kind>` targets every HUD-marked live unit of kind `missiles`, `aircraft`, `vehicles`, `ships` or `all`, refused when none are marked.
- `fire=<s>`, `flares=<s>`, `chaff=<s>` and `jammer=<s>` hold that button for sim seconds, at most 30. `jammer` is the radar ECM countermeasure, against ARH and SARH seekers. A countermeasure hold runs with none left too, as a player's can.
- A fire hold works like the game's held trigger: a missile station launches again each time its fire interval passes, so the examples' `fire=0.2` is one AAM3 and `fire=1` is a ripple. The hold ends early once another station is selected or its guided missile loses its target.
- `gear=up|down`, `eject=true`.
- `click=<name>` left-clicks the centre of the active UI graphic of that GameObject name (`call ui` lists them) through the EventSystem, as a mouse click there would: pointer down, up and click on whatever a raycast at that point hits first. Of several graphics with that name it clicks the first a raycast at its centre reaches; to pick one of them, end the name with its parents as `call ui` prints its path, `click=<Parent>/<name>`, which matches only a graphic whose path ends in those whole names, and a whole path picks its own graphic before deeper ones that end the same way. A handler that cancels the press cancels the click. A Button, a Toggle or an airbase's map icon reacts, with the game minimized and without the foreground, and an observer may click. Game code that reads the real cursor (`Input.mousePosition`) does not see it: a unit's map icon, map panning and waypoints (`examples/fixture/click_button.scenario.jsonc`; `click_by_path.scenario.jsonc` picks one of two same-named buttons).
- `map=open|close` opens or closes the full map with the Map key's own calls (DynamicMap's Maximize and Minimize), with the game minimized and without the foreground, and an observer may use it; `map_open` reads which (`examples/actions/open_map.scenario.jsonc`). It is refused while the scoreboard is open or when the game doesn't let the map open.
- `hold=<action> dir=+|- seconds=<s>` holds a button on the framework's Rewired controller, for a check whose subject is the input path itself. Any of the game's Rewired actions holds as a button, one per direction. The game and any mod read it through `GetAxisRaw` and `GetCurrentInputSources` as a physical button bound to the action (source `Custom`, element `Button`, which Throttle Detents counts as a key), from the next frame (`examples/fixture/held_throttle.scenario.jsonc`). `hold=<axis> value=<-1..1> seconds=<s>` holds an axis instead (Pan View, Tilt View, Zoom View, Pitch, Roll, Yaw; element `Axis`), as a stick held at that deflection; with `fly` engaged the autopilot overrides Pitch, Roll and Yaw, so leave it at `mode=off` (`examples/actions/held_axis.scenario.jsonc`). Both work with the game unfocused. `lint --list` names the actions and axes.
  - A hold is refused while an earlier one is still down, and an act step doesn't wait out its hold, so separate taps need a wait between them.
  - The game's Rewired dropped the held button while the window lacked focus (its `ignoreInputWhenAppNotInFocus`), so a hold lifts that setting for its length, InputLock still holding the physical maps off.
  - A fly hold pins the throttle, so leave it off while holding Throttle.
- About a second after `eject=true`, `own` leaves the sample (a crash wreck stays, `alive` false), so check the `eject` event rather than `own.alive`. `act`, `spawn` and `fly` refuse until a restart.
- Stopped at an airbase of the player's side, `eject=true` is the game's end of a sortie (its Eject key there): the game returns the aircraft to the side's inventory, and `returned` follows the `eject`.
- Each refusal says what to do instead: gear safety, no target for a guided missile, what countermeasures the aircraft carries.

`spawn kind=aircraft|vehicle|ship type=<jsonKey> faction=<name> back_m= left_m= name=` places a mission unit facing the player's heading (`catalog kind=vehicle` and `kind=ship` list the types):

- An aircraft also takes `down_m` and `speed_mps` and needs a faction; its AI starts in combat.
- An aircraft also takes `livery=<name>`, a livery from its own list as the aircraft menu names it; a wrong name is refused with the list.
- A vehicle sits on the ground and a ship on the sea, both holding position. Either may leave `faction` out to be an inert unit with no HQ.
- Its name keys `contacts.<name>` and `act target=` like a mission unit's.

A `restart` step answers accepted, reloads the mission (`MissionManager.RestartMission`) and waits for the `mission_ready` event, whose `bound` lists every subscription bound on the new aircraft. Spawns go with the old mission, so their names may be used again after it. The steps after it read only the new mission's events and logs.

Every run locks the player's input (`input_locked`, `input_released` in the trace). A key or mouse press in the game window writes `human_input`, which the story tells and the verdict never reads, since the lock keeps it off the aircraft. `examples/actions/` and `examples/fixture/eject_restart_crash.scenario.jsonc` hold scenarios to copy from.

## Game AI

- The templates `hostile_fighter` (Bandit1, a Boscali Fighter1 9.2 nm ahead flying at the player) and `ground_threats` (SAM1, a radar SAM site 10.3 km ahead, and AAA1, a gun 3.8 km ahead on the player's track) give opponents that fight on their own, each starting just outside its reach of the player's KR-67. A Fighter1's radar finds the KR-67's small radar return only at 15.7 km, a RadarSAM1's at 9.8 km. `docs/WRITING-SCENARIOS.md` "Start opponents just outside their reach" has when each fires.
- `ai pin=<UniqueName> target=<UniqueName|own>` holds a fixed-wing AI's target. It never gives its side a track, so it is refused until that side tracks the target (`truth.seen_by_enemy` for `own`).
- `ai path=<UniqueName> points=x,z,alt_m[,speed_mps];...` flies it through global points in order, then round the last. A point's speed is held with up to full throttle; with none it holds cruise. A pathed aircraft neither fights nor evades. A point counts once it passes within 1 km, measured level.
- `ai release=<UniqueName>` hands it back to its own combat AI, dropping pin and path together.
- `ai unit=<UniqueName> hold_fire=true|false` stops or restores the pilot's own firing (`spawn ... hold_fire=true` sets it at the spawn). It holds the pilot only: turrets and point defence still fire.
- `ai unit=<UniqueName> fire=<s> target=<UniqueName>[,...] station=<i>` fires that station at those targets on order, hold fire or not; `flares=<s>`, `chaff=<s>` and `jammer=<s>` hold those buttons.
- `ai unit=<UniqueName> damage=<part|all> amount=<0..1>` damages an AI aircraft's parts through the game's own damage, as `act damage=` does the player's.
- Back on its combat AI, an aircraft that finds no target for 15 s heads home (`Joining Pattern`). A pin is refused there, and on a path, since nothing would read it.
- `analyze target=<UniqueName>` judges a shot from the selected station with the game's CombatAI: opportunity, threat, intercept, range, angle, `valid` and `why`. It is refused like `act fire` for a safety or no ammo, and for a target the player's HQ has no accurate track on. The named check `{ "shot_valid": "<UniqueName>" }` reads the latest analyze of that target.
- `call suggest` answers what the game's AI would pick for the player.
- `examples/ai/` holds scenarios to copy from.
- `python tools/make_missions.py` sets the player's aircraft in `templates/airborne.mission.json` (a KR-67 Ifrit, `Multirole1`, with the game's default loadout: stations 0 gun, 1 AAM-29 (`AAM2`) x6, 2 IRM-S2 (`AAM3`, IR) x2) and regenerates `hostile_fighter`, `ground_threats`, `runway_start`, `hangar_start`, `hangar_strike`, `menu_start` and the two group templates from it, each measured distance beside its number. Change it there, never a mission by hand.

## Flight

- The header's `"wind": { "speed_mps": 20, "from_deg": 270 }` sets the mission's steady wind for the run: `speed_mps` in metres per second, `from_deg` the compass bearing the wind blows from (270 is a westerly, blowing east), as a weather report gives it. The runner writes them into the staged copy's `environment` as `windSpeed` and `windHeading`, which the game reads as the bearing the wind blows toward, so a scenario never copies a template to set them. The mission's turbulence and random heading stay as it has them (0 in every template). Lint refuses a speed below 0, a bearing outside 0 to under 360, and a `builtin:` mission or `--join` run, which stage no mission file. `own.tas_mps`, `aoa_deg` and `sideslip_deg` are measured against the air, `own.gs_mps`, `own.track_deg` and `own.vel_mps` against the ground.
- `fly mode=hold` flies a fixed-wing exactly (altitude, heading, throttle). The heading is the ground track: in a crosswind the nose crabs into the wind, wings level, so `own.track_deg` holds the heading and `own.hdg_deg` sits off it by the crab angle (about 4 degrees for 20 m/s across at 280 m/s). On a helicopter or tiltwing every `fly` mode but `off` is refused, naming what the aircraft flies with.
- `fly mode=ai [target=<UniqueName>]`, `fly mode=takeoff alt_msl_m= hdg_deg= throttle=`, `fly mode=land [target=<airbase or carrier>]` and `fly mode=taxi` hand the player's pilot to the game's own combat, takeoff, landing and taxi AI.
- `ai` picks targets, fires and evades on its own, in the air only. Its `target` is held as `ai pin` holds one, refused until `contacts.<name>.live`.
- `takeoff` runs from a runway (the `runway_start` template parks the player on Sandrift Airbase's) and ends in that hold at 75 m above the ground, gear coming up.
- `land` flies to the nearest airbase of the player's side, touches down, brakes to a stop, and stays in the game's parked state with zero throttle and full brakes once stopped on the ground. It also ends if the aircraft is destroyed, so check `own.alive` and damage, not `touchdown` alone.
  - `target=` lands at the airbase it names instead: an airbase by its UniqueName or its name on the map, or a carrier by its ship's UniqueName. It must be the player's side's, with a runway the game's landing AI would take for this aircraft. Otherwise it's refused with the reason: not the player's side's, a carrier deck too short to stop an aircraft with no tail hook, or runways too short. If the player's side has lost it by the landing's next search for an airbase, every 10 s until it turns final, the landing ends and the pilot is given back.
  - On a carrier the aircraft counts as stopped once it's stopped relative to the deck, while `own.gs_mps` still reads the ship's speed.
  - A later `fly` command or `act hold=Throttle` releases parking; unrelated actions leave it braked.
  - Give it room for a straight-in approach (`examples/flight/landing` holds 19 km out first): from 7 km out at 3,000 m the game's landing state once stalled away from the runway.
  - The landing AI turns final only on its 2 s tick, and from the extended centreline it does so only now and then, flying a circuit of about 50 s otherwise. Handed over flying straight at its aim point (3 turning radii before touchdown on the glideslope: 5.1 km out for a Multirole1) from 40 to 50 degrees off the runway's course, it turned final there (`examples/flight/sortie`).
  - `own.land` reads the approach against the runway the landing AI picked, in metres from its touchdown point (the start of a runway of 500 m or less, a carrier's deck among them, and 20 to 300 m into a longer one), present only while the game's landing state flies the pilot: `lateral_m` right of the centreline (negative left), `glideslope_m` above the AI's glideslope (negative below), and `to_touchdown_m` short of the touchdown point along the runway (negative past it). A moving deck is measured where it is, not where the AI leads it to. `glideslope_m` is the game's measure by distance over the ground, so off the centreline it reads lower than the error the AI steers by. A circuit's downwind leg can pass through a `to_touchdown_m` band too, abeam the runway and kilometres off the centreline: a Multirole1 circling a carrier crossed 1,500 to 2,000 m about 5,400 m off it. To require a lined-up approach, wait for `all` of `own.land.to_touchdown_m` `between` 1500 and 2000 and `own.land.lateral_m` `between` -1000 and 1000. The lateral window rejects that downwind pass, though a position alone does not prove the jet is on final. Then require `all` of the same distance band and a tight `lateral_m` band around 0: the `require` reads a fresh sample, so it rechecks both on that one sample.
- `taxi` runs on the ground at an airbase of the player's side:
  - Before the first takeoff, to the end of the takeoff runway nearest the jet, parked there for `fly mode=takeoff`.
  - After it, from the runway, by the exit a landing rolled to, to the airbase's service point, parked there.
  - From a hangar's spawn point it opens the hangar's doors as a spawn does. The `hangar_start` template starts the player where the game spawns a Multirole1 at Sandrift Airbase, in its first shelter. Sandrift has no medium hangar; Agrapol Airbase has one.
  - The framework holds it to 12 m/s, under the 12.9 m/s (25 kt) past which a taxi is unsafe (the game's own reached 19 m/s), and slows it to 5 m/s through a turn of 45 degrees or more, braking for one on its path ahead, since a loaded Multirole1 broke its nose gear taking Sandrift's turn onto the service point at 10 to 12 m/s.
- `examples/flight/sortie` runs a whole sortie from the `hangar_strike` template (`hangar_start` with 6 AAM-29, 2 IRM-S2 and 8 GPO-500 guided bombs): taxi out, takeoff, a strike by `fly mode=ai` held to an unarmed Cricket and then to a spawned munitions truck, picking each weapon, when to shoot and how many bombs, the pilot taken back with a hold at `Breaking Off Attack` (3 s after a release the combat AI turns for the nearest airbase), landing, taxi in and `act eject=true` to end it.
- `fly.mode` reads `ai`, `takeoff`, `land` or `taxi` meanwhile. `truth.ai.own.state`, `.target` and `.weapon` read the AI's intent (`player controlled` once the pilot is back in its own state).
- The HUD's weapon display follows the station the AI picks, and the AI's targets are left unselected at the give-back.
- `fly mode=hold|off`, a restart, the end of the run, `act eject=true` and the pilot's death each give the pilot back.
- While the AI flies, every ejection is refused (the AI's, a mod's, a mission's, the radial menu's), and a Warning names the caller. The taxi's own disembark at its stop is logged as Info. A scenario testing a mod's eject gives the pilot back first. The AI's turn home to land in `ai` is refused with a Warning.
- The combat AI flies roughly: it pulls up to 9 G for a turn home and came close to stalling more than once (the combat sortie, watched). Don't read its handling as a mod's fault, and keep checks off its flying quality.
- It also did not reliably beat a head-on AAM2 from Bandit1; `examples/flight/survival` measures that against a jet held level.
- `examples/flight/` holds scenarios to copy from; `sortie` runs taxi, takeoff, the combat AI and a landing in one.

## Time and sampling

- `{ "time": { "scale": 4 } }` sets sim speed through the game's `TimeScaleManager.Scale`, like its camera tool. Any number from 0 to 4 is valid: 0 pauses, 1 is normal, 4 requests four sim seconds per wall second. `call time scale=4` does the same in a launch session.
- `no-agentic run` plays at 4x by default, switching after the first `wait`, and holds 1x around `perf` brackets, `screenshot`, `slices` and `restart` steps (decision 10 in `docs/DESIGN.md`).
  - Override: `--realtime` or `--speed <n>` on the command line, `"speed"` in a scenario.
  - 1x by default for `fly mode=ai`, held `act`s and groups.
  - Nothing is injected into a scenario with its own `time` steps, nor from a `freeze` through its `unfreeze`.
- Holds, waits and step deadlines remain sim seconds, except between a `freeze` and its `unfreeze` (below). The run timeout and the 5 wall-second stalled-sim check stay in wall seconds. A group refuses `time`.
- `"sample_hz"` accepts whole numbers from 1 to 100 on wall time, default 10, capped by the game's physics rate. A run launches the plugin at `sample_hz` times its speed, so sim-time spacing stays as written.
- Use 1 Hz for long observations when brief changes between samples do not matter (`examples/observation/long_run.scenario.jsonc`: a 700 s window at 1 Hz).
- Sample gaps over three periods at the requested rate, or over 0.3 s at rates above 10 Hz, end windows INCONCLUSIVE. Each sim-time gap segment is divided by its traced scale when above 1, so 10 Hz wall samples 0.4 sim seconds apart at 4x are valid. Scales below 1 keep the sim-time gap limit.

## Measurements

- A header `"measure": true` and `record` steps make a measurement: `{ "record": { "path": "own.hp_frac" } }`, or `{ "record": { "event": "damage", "field": "hp_frac", "since": "<mark>" } }` for the latest matching event's field.
- A measurement needs no check. Requires, waits and gates still fail closed, and a check still FAILs. A run whose steps all held ends MEASURED (exit 0) with each record in the verdict's reason, the digest and `story.md`, and with its `t` in `verdict.json`'s `records`.
- Use it for what the game's AI makes vary (`examples/flight/survival`, `examples/truth/sam_detection`): a check that passes 1 run in 4 catches no regression.
- A person's physical input never voids a check. A `human_input` press or a focus change inside a `record`, `perf` or `slices` window marks that record or slice `contaminated`, with the times, in `verdict.json`, the digest and `story.md`. A measurement whose every record or slice is contaminated ends INCONCLUSIVE `setup:`. The takeover key and the panel's action buttons stay the only takeover.

### Per-frame cost

- A `slices` step, `{ "slices": { "guid": "<guid>", "section": "<section>", "key": "<key>", "on": <value>, "off": <value>, "count": 8, "slice_s": 3, "settle_s": 1 } }`:
  - sets a mod's setting to `on` and `off` in turn, as a config step sets it, for `count` slices (a multiple of 4: on, off, off, on, repeated) of `slice_s` sim seconds;
  - discards `settle_s` after each flip, sends only keepalive pings while a slice runs, and leaves the setting at `off`;
  - is dry-run with both values by the ready gate.
- The plugin's frame-time sampler sums up each slice's frames as a `frames` event labelled `on` or `off`: `frames`, unscaled `mean_ms`, `p95_ms` and `p99_ms`, `gc_count` (the garbage collections during the slice), `trace_ms` (the trace's own writing per frame, inside the mean), and the game's `vsync` and `fps_cap`. The step's line says the window state.
- The named value `{ "on_minus_off": { "field": "mean_ms", "since": "<a mark before the slices>" } }` is each side's mean over its slices and their difference, with the per-slice figures in its detail. Use it as a `record` in a measurement, or as a check with one comparator (`"lt": 0.5`, `"near": 2, "tol": 0.5`).
- Interleaving cancels a steady drift and the harness's own constant cost.
- Frame times need the game uncapped, since a cap hides a cost under its headroom. A scenario with a `slices` or `perf` step launches with the game's own `-limitframerate 1000`. A slice, or a labelled `perf` step, whose `frames` event reads `vsync` above 0 or an `fps_cap` under 1000 (other than Unlimited, `-1`) ends INCONCLUSIVE `setup:`: set VSync off in the game's graphics settings.
- In a `record`, `on_minus_off` leaves contaminated slices out and says how many it dropped; as a check it still uses every slice. A dropped slice breaks the on, off, off, on pattern that cancels drift, so rerun a measurement that lost more than a slice or two.
- `--uncapped` on `run`, `launch`, `smoke` or `selftest` (MCP `uncapped`) launches with `-limitframerate 1000` for a scenario with no `slices` or `perf` step, for frame times measured from outside the game, such as by PresentMon.
- `--potato` on `run`, `launch`, `smoke`, `selftest` or `sweep` (MCP `potato`) is for a PC with a weak GPU. The plugin cuts the game's graphics in that process only, never in PlayerPrefs or a settings file, and reapplies the cuts every second so a scene load or the graphics menu can't undo them: shadows, soft shadows and extra lights off, MSAA 1, render scale 0.1, HDR and the camera depth and opaque textures off, pixel lights 0, anisotropic filtering off, LOD bias 0.01, realtime reflection probes and soft particles off, grass off, no trees, the least cloud detail, and on every camera a 2 km draw distance and post processing off. It writes one `potato` event with the cuts as `overrides` and logs them. A group peer with `"mods": "none"` loads no plugin, so it draws at its own settings. Nothing a check reads changes except frame times: physics, AI, sim timing, detection and radar don't depend on these settings. It leaves out the texture mip limit, since the game reads some textures back on the CPU (the map, the terrain grid, the cloud layer), and the level's post processing volume, whose state the tactical screen reads. A potato run's `run.json` holds `"potato": true`, and its story, `verdict.json` and digest carry a note: its frame times and pictures compare only with other potato runs. Never use it for a run whose screenshots or video a person judges by eye; `launch --stage` refuses it.
- `--headless` on `run` or `launch` (MCP `headless`) is `--potato` with no scene drawn: every camera also culls everything, so the game still runs its cameras, which it reads, but renders nothing. A group peer with `"mods": "none"` loads no plugin and draws at its own settings, as under `--potato`. Every `--potato` guarantee holds, and UI readback still reports what the game would show. `run` refuses a scenario with a `screenshot` or `video` step before it launches (exit 2), and the game refuses both commands in a `launch` session, as INCONCLUSIVE `setup:`. Screen-space UI, the HUD among it, draws without a camera, so it still draws and its cost stays in the frame times. Its `potato` event's overrides end in `culling_mask=nothing`, its `run.json` holds `"headless": true` beside `"potato": true`, and its story, `verdict.json` and digest carry a headless note: its frame times compare only with other headless runs. `launch --stage` refuses it. It is not Unity's batch mode (`-batchmode -nographics`), under which the game takes itself for a dedicated server and turns off every radar.
- Minimized (the default) and restored measured alike (`examples/fixture/frame_cost`: a 2 ms busy wait read 1.97 to 2.38 ms minimized over five runs, 2.4 ms restored).
- `perf` alone starts counting, and `perf label=<x>` writes the frames since as a `frames` event, for a period no setting toggles.
- The `war` template, `templates/war.scenario.jsonc`, measures frame time in an all-out fight of stock units around the player's KR-67, which holds 3,000 m: 32 AI fighters, 16 a side with 12 more a side before the second and third windows, and 150 ground units in two lines either side of its track. It runs `clean` with no plugins, so every unit is stock. Its three 20 s `perf` windows, `w1`, `w2` and `w3`, each record `mean_ms` and `p95_ms`. Each opens only on a `require` that every ground type and each side's fighters are above a floor, requires a live ground unit within 4 km of the player, among the 32 nearest units `truth.units` lists, at its start and its end, and closes only after a `require` on an `ai_launch` since its mark. The ground gates prove the player is over the fight. Each side's fighters alive at the window's start and an AI missile launched during it show the fight is on, though not who fired. No aircraft distance is gated, since `truth.units` and `contacts` each list only the 32 nearest units, and over the lines ground vehicles can fill all 32. Each window records `truth.ai.nearest_range_m` just before it opens and just after it closes instead, outside its perf bracket, so its records show how close the air fight came. Its header's `"aircraft"` and its `own.type` require name the same aircraft. The `truth.factions.<faction>.alive.<type>` counts are records, each read on its own sample just before the window; the gate reads them all on one sample. `python tools/make_war.py` writes it: change it there.

### Mass, centre of mass and inertia

- A `mass` step, or `call mass`, reads the player's aircraft and writes nothing to the game. Its `mass` event holds `mass_kg`, the centre of mass `com_x_m`, `com_y_m` and `com_z_m`, and the inertia tensor about that centre, `ixx_kgm2`, `iyy_kgm2`, `izz_kgm2`, `ixy_kgm2`, `ixz_kgm2` and `iyz_kgm2`, with `label` when the step gives one.
- Positions and the tensor are in the aircraft's axes, from its root transform: x right, y up, z forward, so `ixx_kgm2` is about the pitch axis, `iyy_kgm2` yaw and `izz_kgm2` roll.
- The figures sum the rigid bodies the attached parts ride on, each body's tensor moved to the common centre by the parallel axis theorem. `bodies` counts them and `physics` says which case applies: `complex` when each part has its own body, `simple` when the game has merged them into the root body, whose mass and inertia then stand for the whole aircraft.
- The reply adds `parts`: each attached part's `part` name, its own `mass_kg` and its centre of mass in the same axes.
- Record a figure in a measurement with `{ "record": { "event": "mass", "field": "mass_kg", "since": "<mark>" } }`, or check it with an event condition (`examples/actions/mass_after_launch`).

### Mod cost sweep

`no-agentic sweep <name>.sweep.jsonc` (MCP `sweep`) measures what each mod in a list costs in frame time, one game at a time, and writes a ranked report.

```jsonc
{
  "scenario": "war",          // a template by name (templates/<name>.scenario.jsonc), or a scenario path from this file; war unless named
  "tier": "clean",            // clean (the default) or mirror: each run's profile is built in its own run folder, never in the install;
                              // mirror loads the enabled stack in every run, the baseline's included, so it refuses an entry the install enables or one it would swap in for an enabled copy
  "repeats": 1,               // runs of each mod
  "baseline_every": 3,        // condition runs between two baselines
  "mods": [
    { "name": "blueprinter", "plugins": ["installed:com.nikkorap.blueprinter"] },
    { "name": "mymod", "plugins": ["../MyMod/bin/Release"], "deps": ["blueprinter"] },
    { "name": "myjet@flown", "plugins": ["../MyJet/bin/Release"], "deps": ["blueprinter"], "aircraft": "MyJet1" }
  ]
}
```

- Each mod runs the scenario with its own plugins and every plugin its `deps` reach, in plugins entries' forms, paths from the sweep file's folder. `aircraft` sets the scenario's `"aircraft"` to the jsonKey the player flies, and replaces the scenario's `"aircraft"` in each `own.type` require that names it while the player flies the mission's starting aircraft (from the start, and after a `restart`, but not after a `hangar` step that presses Fly), inside `all`, `any` and `not` too. Only an aircraft the scenario names in its own `"aircraft"` is replaced, never one it takes from its mission.
- A baseline runs the scenario with no plugins entry: first, after every `baseline_every` condition runs, and last. Every condition's scenario is linted before the first launch, and one with neither a labelled `perf` step after another `perf` step nor a `slices` step is refused, since no run of it would measure a frame.
- A run counts when every step ran, it ended PASS, FAIL or MEASURED, and it has a `frames` event and no person's input in a perf window. A FAIL counts because another mod's log line fails a run that still measured its frames. Each run's figure is the mean over its `frames` events of `mean_ms`, `p95_ms`, `p99_ms` and `gc_count`.
- Frame time drifts over a session, so each run is taken against the baseline interpolated at its start time between the baselines before and after it. A mod's change is its own change less its dependency set's: the change of the listed mod with no `aircraft` that loads exactly that set, or of a condition the sweep adds for the set, named for its mods, each after a `+`. A mod with no `deps` has its change over the baseline.
- The noise band is twice the population SD of each baseline against the interpolation of the other baselines, times the root of 1/n plus 1/n of the dependency set (over the root of n with no deps). A change inside the band reads `no measurable cost`. The report needs two baselines that count, else it exits 2.
- `report.md` leads each mod with average FPS (1000 over the mean frame time) and 5% low FPS (1000 over the p95), each as baseline FPS, mod FPS and change. Its FPS band is the FPS change a frame time change of exactly the band would make, so the FPS change leaves its band exactly when the frame time change does. Then come the frame time changes in ms, then PresentMon's, ranked by the biggest drop in average FPS. A dependency set the sweep added follows the ranked mods, unranked, since it is a reference for its dependents and not a mod. Then come the scenario's records, a row per condition and a column per record label, so a reader can see whether the conditions ran comparable fights: each cell is the mean over the condition's counted runs, with the lowest and highest in brackets when several read it, `missing` when no counted run read it, `missing in n` for counted runs that did not, and `-` for a condition with no counted run. A `record` step that reads a number appears, frame times included; the figures a perf window records on its own do not. Then comes every run with its folder.
- `--presentmon <PresentMon exe>` records each run with PresentMon 2 (`--v2_metrics`) into the sweep folder, every process, and stops its own session once the run ends. It takes the game's frames by name, or by the game PID in the run's `run.json`, since an unelevated PresentMon can name the game `<unknown>`. It adds its mean and p95 frame time, 1% low FPS and GPU busy time per perf window. PresentMon's clock has no shared zero with the trace, so the sweep lines the two up at the offset with the lowest frame count error among those within 1% of the sampler's count in every window. A run with no such offset, whose best such offsets lie over half a second apart, or whose capture is empty or lacks `Application`, `CPUStartTime` or `FrameTime` gets no PresentMon figures. The report says how many runs lined up, and lists each counted run whose capture failed with the reason (no capture written, an empty capture, a missing column, no frames of the game, or counts that fix no single offset) and PresentMon's exit code when it has one. GPU busy time comes from `GPUBusy` when the capture has it. Capture starts only when no Nuclear Option runs, so a run the one-game rule refuses records nothing. PresentMon needs the rights to start an ETW session: an administrator shell, or membership in Performance Log Users.
- `--monitor` puts every run's window on one monitor. Frame times compare only within one window size.
- The sweep writes `.agentic/sweeps/<stamp>-<name>/`: `sweep.json` after every run, so a sweep cut short keeps its runs, each with its records by label, then `report.md`. Each run keeps its own folder under `.agentic/runs/`.
- To end a sweep early without cutting a run short, put a file named `stop` in its folder, the newest under `.agentic/sweeps/`, which the sweep also prints when it starts. Before each run the sweep looks for it, and when it is there writes `sweep.json` and `report.md` from the runs so far, opens the report with `Stopped before run <i> of <n>`, and exits 2. Ctrl+C also ends the sweep, but ends the run in progress as INCONCLUSIVE.

### A number from a log line

`{ "log_value": { "match": "<regex with a group>", "source": "<log source>", "since": "<mark>", "gt": 0 } }` reads the first group of the latest matching log line as a number, compared like a field. No line or no number is unreadable. As a `record` it takes no comparator and needs `since`. `docs/WRITING-SCENARIOS.md` has both this and slices.

## What a check can read

`no-agentic lint --list` prints every sample path with its type and every event with its fields.

- A spawn's name keys its missile: `threats.missiles.m1.range_m`, and `"missile": "m1"` in a `warning_on` or `missile_end` filter.
- A mission unit's UniqueName keys its contact, and so does an aircraft, vehicle or ship spawn's name: `contacts.SAM1.live`. Lint lists the names the mission and earlier spawns have.
- A sample's `contacts` follow the HUD's fair-play rules: `live` is false once a track is over 4 s old; a unit with no faction is marked, live, from the start.
- `own.type` names the player's aircraft type.
- `own.airbrake` reads how far the player's air brake is open, 0 to 1: the most open of its Airbrake components and split control surfaces, absent for an aircraft with neither. The game opens either only at a throttle of exactly 0, so it tells a closed throttle from an idle just above 0, which `own.inputs.throttle` (three decimals) reads as 0 too; a split surface also opens with yaw (`examples/observation/airbrake.scenario.jsonc`).
- Every sample carries `sample_ms`, the plugin's own cost.
- `map_open` is true while the full map is open, and `map_zoom` reads its zoom level, 1 to 40.

### Truth paths

Truth paths read what no player sees.

- `truth.ai.<UniqueName>.state`, `.target`, `.weapon`, `.points_reached`: what a game AI aircraft is doing, keyed by aircraft only. `truth.ai.own` is the player's own pilot.
- `truth.ai.<UniqueName>.pos.x`, `.pos.y`, `.pos.z` and `.range_m`: where the aircraft is and its range from the player, as `truth.units` gives them; `range_m` is absent while the player has no live aircraft. `truth.ai` holds up to 32 AI aircraft, nearest first, so it reaches aircraft that `truth.units` and `contacts` miss when 32 nearer ground units fill them.
- `truth.ai.nearest_range_m`: the smallest `range_m` among the `truth.ai` entries but `own`, the nearest AI aircraft's range from the player. The runner works it out from the list as it reads the trace. It is absent while no entry but `own` carries a range: the player has no live aircraft, `truth.ai` lists no AI aircraft, or the run is a group client, whose `truth.ai` lists none.
- `truth.units.<UniqueName>` for every mission or spawned unit: `pos`, `alive`, `side`, `type`, `vel_mps` for movers, `range_m` from the player, `track_error_m` from where the player tier shows it, `seen_by_enemy`.
- `truth.missiles.<spawn name>`: `owner`, `target`, `seeker`, `seeker_mode`, `range_m` to its target.
- `truth.seen_by_enemy` and `truth.seen_by_enemy_age_s`: whether and how freshly a side hostile to the player tracks the player's aircraft (`examples/truth/`).
- A condition reads player paths or truth paths, never both. The run records truth only when a step reads a truth path or waits on `ai_launch`.
- `state` is the game's own name for what the pilot is doing: `No Target`, `Flying To Target`, `Using Missiles`, `Using Guns`, `Breaking Off Attack`, `Retreating to Standoff` and the other attack modes, `agentic path` on a path, and `Joining Pattern` and other landing states once it heads home. There is no evade state: a fixed-wing AI evades inside whatever attack mode it is in.
- The truth-tier event `ai_launch` (`shooter`, `type`, `target`, `range_m`, `range_nm`) tells each launch by a game AI's aircraft, vehicle or ship with its range to the target. A number event field may compare: `{ "event": "ai_launch", "shooter": "Bandit1", "range_nm": { "between": [10, 20] } }` (or `lt`, `gt`).
- `examples/observation/` holds vanilla-game scenarios to copy from.

## A mod's UI, config and screenshots

- A normal `ui` watch names the GameObject that holds the Image, RawImage, Text or TextMeshProUGUI, not its parent.
- To find one, `launch` the scenario and `no-agentic call ui filter=<part of a name>`: it lists the graphics under active canvases with their path and `visible`, any case.
- List the names in `"ui"` when they exist once the mission is ready. A clone the mod makes later (one arrow per missile) goes in a `watch` step placed after whatever makes it, such as the `warning_on` wait.
- A name no Graphic carries at the first sample after its watch is refused with the closest names that exist, and the run ends INCONCLUSIVE `setup:`, so without `absent_ok` a typo can never pass as a hidden element.
- To assert a mod never shows an element, watch its name with `absent_ok`: `{ "watch": { "ui": "<name>", "absent_ok": true } }`, then `{ "check": { "not": { "visible": "<name>" } }, "for": <s> }`. The name is listed with no instances while no Graphic carries it, so `visible` reads false and `enabled_count` 0; if the element appears, it is read like any other. The check proves the element never showed at a sample, not that it was never made: a flash shorter than the sample interval can fall between samples, and so can a later rename to the name that is undone within about a second, before the sweep below reads it, and an element made hidden (disabled, inactive, transparent or off screen) also reads not visible. An element the mod renames to the name later, or whose GameObject gets its Graphic later, reads visible within about a second, as the next line says. The guard against typos is off for that name, so a misspelt one passes too: copy it from `call ui filter=<part of a name>` in a session where the mod shows the element. Without `absent_ok` the name is refused as above. The top-level `"ui"` list has no such option.
- A graphic's name is read as it appears, every sample over its first second, and again once a second after that, so an object a mod renames to a watched name at any time, or a GameObject with that name that gets its Graphic later, shows up within a second and one sample, or within two seconds and one sample when other UI objects are made, destroyed, switched on or off meanwhile.
- Each sample then lists every instance whose Graphic is enabled and active, with `visible`, position, size, rotation as drawn, alpha, `culled` and text.
  - `visible` means canvases on, not culled by a RectMask2D, alpha above zero, partly on screen. Alpha is the colour's times the CanvasRenderer's (which CrossFadeAlpha fades) times the CanvasGroups'.
  - Still read visible: a graphic clipped by a stencil Mask, clipped only in part by a RectMask2D, or covered by another.
- `ui.<name>.count` counts the visible ones and `enabled_count` every listed one. The named checks `visible` (with `with_text`), `ui_points_at` and `ui_on_edge` read the instances. `with_text` matches an instance's whole text exactly, case and spaces included, and `true` matches any text that is not empty. `with_text_contains: "<part>"` instead matches an instance whose text holds that part anywhere, case and spaces included, so a label with a prefix or a count around the part still matches; a condition takes one of the two, and the part is never empty.
- If a hint spans several labels, use `{ "watch": { "ui_container": "Hint" } }` instead of a normal `ui` watch. Find the container name under a Canvas in the path of a label listed by `call ui`. Each active container gets its own text: visible descendant Text and TextMeshProUGUI labels in hierarchy order, depth first. The watch trims each label, skips blanks and joins the labels with one space. It skips text on the container itself, and the container counts as visible only when it has text left. Use `{ "visible": "Hint", "with_text_contains": "<part>" }` to match across labels, or `with_text` to match the whole hint. A normal `ui` watch still reads one Graphic at a time. A name can't be watched both ways, and a container watch reports no position or rotation. Use `absent_ok: true` if the container may not exist when watched. See `examples/fixture/split_hint.scenario.jsonc`.
- Mods that draw with IMGUI leave nothing to read back.
- Seed a mod's settings with `"config"` and change them mid-run with a `config` step (with a `value`). Before the first step the runner asks the game whether each names a setting a loaded plugin binds and converts to its type, and whether each seed is what the setting holds. Any that doesn't ends INCONCLUSIVE `setup:` with the plugin's list of settings. In `clean`, lint already refuses a GUID no plugins entry declares.
- A `screenshot` step writes `shots/<name>.png` and a sidecar sample from the same frame, for a human. Screenshots never decide a verdict.
- A `config_menu` step opens the F1 settings menu, BepInEx Configuration Manager's window, through its own `DisplayingWindow` property, with no key pressed: `{ "config_menu": { "show": true, "search": "<plugin GUID or name>" } }`, then a `screenshot` step, then `{ "config_menu": { "show": false } }` to close it.
  - `search` goes into the window's search box, as if typed. The window then lists only the settings whose text holds every word, with every plugin expanded, so a plugin's GUID brings up its whole section. While the box holds text, the window greys out its filter toggles and lists every matching setting, advanced settings and keyboard shortcuts included, which its default toggles hide. The shot shows the text in the box. Leave `search` out to keep what the box holds, or pass `"search": ""` to clear it.
  - Configuration Manager has to be loaded: list it in the scenario's `"plugins"` in `clean` or `mirror`, or let `mirror` load an already enabled copy from the install. Without it the step is refused and the run ends INCONCLUSIVE `setup:`.
- Freeze time before setting up a shot, so the aircraft holds still while the menu opens, the camera moves or the cursor is placed. See "Freeze time for a capture" below.
- The game's "<name> joined the game" notice shows the player's Steam name for about the first 30 s of a run, so a screenshot taken then carries it. Take screenshots later than that; a `video` records no screen-space UI.

### Freeze time for a capture

`{ "freeze": {} }` stops sim time and `{ "unfreeze": {} }` starts it again. In a launch session, `no-agentic call freeze` and `no-agentic call unfreeze` do the same.

- `freeze` keeps the time scale it finds and sets 0 through the game's `TimeScaleManager.Scale`, as `time` does. `unfreeze` puts the kept scale back, so a 4x run goes on at 4x. Both are `time_scale` events by the framework.
- Lint pairs them. A `freeze` needs an `unfreeze` after it, an `unfreeze` needs a `freeze` before it, and a freeze can't nest in another. `time`, `restart` and `slices` between them are refused. The plugin refuses `time` while frozen, a second `freeze`, and an `unfreeze` with nothing frozen.
- A step that ends the run between them leaves the freeze standing, and the runner sends `unfreeze` after the last step, so a launch session's game runs on. A takeover with the takeover key sets 1x and ends the freeze. A `launch --stage` hand-off freezes the scene for the person in its own way and refuses `freeze` and `unfreeze` after it.
- Between them sim time stands still, so a wait, check or require counts its `hold`, `for`, `within` and `timeout` in wall seconds, on the wall time of each sample. A wait with a hold of 3 holds the freeze 3 wall seconds, which a camera step needs before its shot. A result there is told at the sim time the game froze at. The run's speed plan sends no switch between them, and lint's minimum budget counts their holds at 1x.
- Single player only. A group, a `--join` client and a staged hand-off refuse both, as they refuse `time`.
- The named value `change` proves a capture held still: `{ "change": { "path": "own.pos.z", "since": "<a mark after the freeze>", "near": 0, "tol": 0.5 } }` is the path's value on the sample less its value on the first record after the mark that carries it, an angle wrapped into [-180, 180). Any number path works, the truth tier's included, as a check with one comparator or as a `record`. It needs `since`.
- `examples/camera/freeze_capture.scenario.jsonc` freezes a jet at 3,000 m, shoots it from the cockpit, moves the camera to an orbit, holds 3 wall seconds, shoots again, checks the jet didn't move, unfreezes and checks it flies on.

What a frozen game still updates. Items marked (inferred) are not confirmed against the game's code and come from how Unity behaves:

- Unity runs `Update`, `LateUpdate` and `OnGUI` every frame at time scale 0 and skips `FixedUpdate`, so the game renders while its physics and anything stepped on `Time.deltaTime` stand still.
- Screenshots work, since the capture runs at the end of a rendered frame. Samples keep coming on wall time, every one at the same `t`.
- The game's camera eases onto a camera step's pose on unscaled time, so a camera step settles while frozen. Hold about 3 wall seconds before the shot, as at 1x.
- IMGUI windows draw and take input, since they run in `OnGUI`: Configuration Manager's F1 window through `config_menu`, and the framework's panel (inferred).
- The cockpit HUD redraws every frame and shows the frozen state: its speed, altitude, pitch ladder and heading tape draw as at 1x. A HUD part the game animates on scaled time, such as a blinking warning or a smoothed gauge, holds where it stood (inferred).
- The full map (`camera mode=map`) opens and draws. Its pan and zoom easing has not been checked at time scale 0, so look at the shot (inferred).
- A mod's UI animates while frozen only when it runs on unscaled time (`Time.unscaledDeltaTime`, `WaitForSecondsRealtime`, an Animator in Unscaled Time mode). On scaled time (`Time.deltaTime`, `WaitForSeconds`, a default Animator, a particle system) it holds where it stood, so let it finish before the freeze (inferred).
- A `video` step records game time, which stands still, so a video while frozen repeats one frame (inferred).
- The game's pause menu, dialogue, mission end and restart write the time scale themselves and can end a freeze early. The trace shows it as a `time_scale` event by the game, and the run reports it as an outside touch.

### Camera

A `camera` step frames a shot through the game's own camera.

- `mode=orbit target=<UniqueName|own> distance_m= hdg_deg= pitch_deg=` sits that far from the unit, `hdg_deg` clockwise from its nose and `pitch_deg` above it (negative below), and looks at it, horizon level.
- `mode=attached` takes the same arguments in the unit's own frame (off its nose, above its wing plane) and holds that pose every frame, turning with the unit's heading, pitch and roll and unsmoothed, until another camera step, with `camera.*` in every sample meanwhile.
- `mode=free x= z= alt_msl_m= hdg_deg= pitch_deg=` holds a global pose looking `hdg_deg` from north and `pitch_deg` up (negative looks down).
- `mode=game` gives back the cockpit view.
- `mode=cockpit hdg_deg= pitch_deg=` is the cockpit view with the pilot's head turned in the aircraft's frame, within 165 and 65 degrees (the game's limits), held every frame through the game's own cockpit look with no smoothing until another camera step.
- `mode=map` opens the game's full map; any other mode closes it.
- The game eases onto a pose in about a second (its View Smoothing), so wait 3 s before the screenshot. The sidecar's `camera` block holds the pose in the step's own terms.
- Outside the cockpit the game hides its flight HUD and `threats.missiles.*.cam` reads the moved camera, so give the camera back before UI readback or a `cam` check.
- An orbit on an enemy drops once the player's side loses its track (`examples/camera/`).

## Cinematic staging

`docs/CINEMATIC.md` is the guide, with a worked composition. The surfaces:

- `launch <scene> --stage [--sound]` (MCP `stage=true`, `sound=true`) runs every step with input locked, then hands over: the game's free camera at the last camera pose, time scale 0, input released, and the game's sound only with `--sound`. A failed step ends the session with no hand-off. After it, `fly`, `act`, `camera`, `time`, `freeze`, `unfreeze` and `hangar` are refused and the takeover key is off.
- The header's `"aircraft": "<jsonKey>"` swaps the player's aircraft and `"livery": <i>` picks its built-in livery by index.
- `spawn ... hdg_deg= pitch_deg=` points a spawned unit; `spawn kind=aircraft ... livery=<name>` paints it from its own livery list.
- `fly mode=hold pitch_deg=<deg>` holds a flight-path angle, refused alongside `alt_msl_m`.
- `act damage=<part|all> amount=<0..1>` damages the player's parts.

## Video

- A `video` step, `{ "video": { "name": "flyby", "seconds": 10, "fps": 60, "resolution": "3840x2160" } }`, records the game's main camera stack, its post-processing included, into an HDR target of that size.
- Game time is locked to the frame rate (`Time.captureFramerate`), so every frame is 1/fps of game time however long saving takes.
- The steps after it run while it records, so a `camera` step before or during it is what it records. A scenario with one plays at 1x unless it names a speed.
- Frames go raw to `videos/<name>.rgb` through an asynchronous GPU readback and a writer thread, 25 MB a 4K frame. The runner then encodes `videos/<name>.mp4` with ffmpeg (H.264 at preset slow, CRF 21 or the step's optional `crf`, yuv420p, faststart) and deletes the raw file once the MP4 holds `seconds` times `fps` frames.
- When the disk falls behind the raw frames, the game holds its frame until the writer catches up, for seconds at a time on a slow or nearly full disk. Until the video event, or the runner's limit of a minute plus half a second a frame, sim time standing still is not a stall.
- No screen-space UI is in it: no HUD and no player name.
- Refused during a takeover. `docs/WRITING-SCENARIOS.md` "Record a video" and `examples/camera/flyby_video.scenario.jsonc` have the detail.

## A mod's own state, and checks in C#

- A mod that declares a public `AgenticState()` with no parameters on its plugin class has what it returns (a dictionary or any object Newtonsoft serializes) in every sample under `mods.<guid>`, read as `mods.<guid>.<key>` with a bound of any type.
- `call state` shows it; `call ready` lists the plugins that have one.
- `trace.jsonl` writes a mod's block in full on the first sample that has it and again each time it changes. A sample whose block serializes the same as the one last written for that mod lists the GUID under `mods_unchanged` instead. Every check, record, the digest and `call state` read that sample as holding the block last written, so a mod's state reads the same as if every sample held it. `no-agentic trace` prints each line as written, so a `--grep` for a mod's value finds only the samples where it changed.
- The ready gate ends INCONCLUSIVE `setup:` on a `mods.<guid>` path for a plugin without one. A key it doesn't return reads as missing, so return every key from the first call.
- For arithmetic no named check covers, list C# files beside the scenario in `"checks": ["<file>.cs"]`. Every public static method of a public static class in them, `public static Reading Name(TraceRecord sample, ConditionScope scope, JsonElement args)`, is a condition, `{ "custom": { "name": "Name", "args": { ... } } }`, usable under `not`, `all` and `any`.
- Lint compiles them, so a compile error is a lint error with its line. A throw ends the run INCONCLUSIVE `setup:`.
- `examples/fixture/agentic_state.scenario.jsonc` and `hold_time.cs` read both; `docs/WRITING-SCENARIOS.md` has how.

## A private loopback group

- A scenario's `"peers"` (`{ "host": { "role": "host", "mods": "clean", "plugins": [...] }, "vanilla": { "role": "client", "mods": "none" } }`, one host and at least one client) runs one retail `-autoHost` host and `-autoConnect 127.0.0.1` clients on loopback UDP, on the one Steam account, each in `<run>/peers/<name>/` with its own profile, `player.log` and trace. Mods, plugins and config go per peer.
- A framework client carries the framework (`clean` or `mirror`). A bare client (`"mods": "none"`) runs no Doorstop, and its trace, written by the runner, holds its `player.log` lines and `peer.alive`.
- A step's `"on": "<peer>"` runs it against that peer (the host by default). A bare peer takes only wait, require and check steps on its log and `peer.alive`.
- `net.role`, `net.transport`, `net.players`, `net.error_kicks` and `net.rtt_ms` read a framework peer's network. `"lag": true` (or `{ "latency_ms", "drop" }`) runs the host on `LagUdp`.
- The mission needs one `playerControlled` slot per peer (`group_airborne` has four); lint checks the count.
- `time`, `freeze`, `unfreeze` and `restart` are refused in a group, `spawn` runs on the host only, and `launch` refuses a group.
- The peers' windows tile the work area of the monitor the host's window lands on, a borderless window per cell (2 side by side, 3 or 4 in 2x2, then 3 columns; `run` refuses `--resolution` with a group). They are minimized together, or stay up together when no other app's window shows on that monitor.
- Each peer simulates its own jet, so a framework peer's `fly mode=ai` flies that peer's jet, a client's included. `ai` and `truth.ai` run on the host, which simulates every AI aircraft: a peer refuses `ai` on an aircraft it doesn't simulate and says which peer does, and a client's `truth.ai` lists no AI aircraft. Another peer's slot is a contact like any unit.
- `examples/group/fixture_message` sends the fixture mod's own network message from the host to a framework client beside a bare client. `examples/group/furball` hands the host and a framework client of `group_furball`'s opposing slots to the combat AI, each with the other as its target, beside an AI aircraft spawned on each side.
- `docs/WRITING-SCENARIOS.md` "Test a mod across a private loopback group" and `docs/MULTIPLAYER.md` have the detail.

## Watch a built-in mission

- `"mission": "builtin:Escalation"` with `"observe": true` loads one of the game's own missions by name and flies nothing: ready once the mission's clock runs, with no aircraft. Lint refuses every step that needs the player's aircraft until a `hangar fly=true` step after an `open` gives it one.
- An observer reads `mission.time_s`, `truth.factions.<faction>.supply.<type>` (the HQ's AircraftSupply) and `truth.factions.<faction>.alive.<type>`.
- A camera target `<type>@<faction>` frames that faction's unit of that type.
- `docs/WRITING-SCENARIOS.md` "Watch one of the game's own missions as an observer", `examples/observation/escalation_observer.scenario.jsonc`.

## The aircraft selection menu

`hangar` drives the game's aircraft selection menu through the calls its own buttons and controls make, one action a step, for a player with no aircraft: an observer (`"observe": true`), or a player whose sortie ended. The `menu_start` template has no aircraft, so the player starts on the game's faction screen; an observer's mission file must place no `playerControlled` aircraft, hosting over Steam too, since the game seats the first player in one, where `open` is refused, and lint refuses it. Players who join an observing host come in through the menu.

- `open=<airbase>` (its UniqueName or display name) joins the airbase's faction for a player with none (the faction screen's Join), then opens the menu there (GameplayUI.SelectAirbase and SelectAircraft). It is refused where the map's own click on the airbase opens nothing: after a defeat, and at a base with no working hangar (AirbaseMapIcon.ClickIcon).
- `select=<aircraft jsonKey>` picks an aircraft as a click in the list does (AircraftInventoryMenu.SetSelectedType). `buy=true` is the Buy button (BuyAirframe).
- `livery=<name>` picks a livery by the name the dropdown shows. `weapon=<mount jsonKey|none> station=<i>` sets one hardpoint set's dropdown, `none` for empty (`catalog kind=hardpoints type=<jsonKey>` lists them). `fuel=<0..1>` moves the fuel slider. Each sets its control by value, which fires the control's own listeners, and the game keeps the choice per aircraft across a close and reopen. The game drops a livery change made while the preview is still loading its previous livery (LiveryBehaviour.SetKey), so `livery` is refused while `hangar.livery_loading` is true.
- `fly=true` presses Fly (AircraftSelectionMenu.FlyAircraft) and answers ok once it is pressed. The spawn request is asynchronous (AircraftSelectionMenu.FlyAircraftAsync), and a spawn the server refuses only raises the menu's own panel, so such a refusal shows as the wait on `own.alive` timing out, or, in an observer's scenario when a later step waits on or checks an event the plugin binds on the player's aircraft (`damage`, `touchdown` and the like), as an INCONCLUSIVE `harness:` result 10 s after Fly. `close=true` returns to the map.
- Lint takes exactly one action a step, `station` only with `weapon`, `true` alone for `buy`, `fly` and `close`, and a fuel from 0 to 1. For an observer it refuses every action but `open` with no `open` since the last `close` or `fly`, since the plugin acts only on a menu `open` opened and an accepted Fly leaves no menu. After a step with `fly=true` that follows an `open`, an observer may run the steps on the player's aircraft; `restart` stays refused.

Refusals, each naming what to do instead:

- The menu's state: `open` while the player is in an aircraft (a crashed or returned one the game has disabled counts as none) or one is spawning, or while the menu is already open (close it first), or any other action while the menu is closed.
- The airbase: not in the mission (the reply lists its airbases), held by no faction, held by a faction the mission lets no player join, or held by another faction than the player's (both named).
- The choice: an aircraft the airbase doesn't offer, one missing from the menu's list (event content the mission does not allow) or no aircraft at all, a livery or mount the menu doesn't offer (each listed), a livery while `hangar.livery_loading` is true, a station past the aircraft's hardpoint sets, nothing selected to buy, an airframe already owned or one costing the player's allocation or more (the menu's Buy button is disabled unless the funds are above the price).
- What the menu disables for a player: a weapon dropdown it greys out because another hardpoint set's weapon blocks it (HardpointSet.BlockedByOtherHardpoint), a weapon the menu set back after the change, a disabled Fly button (with `hangar.blocked`, or before the menu has enabled it), and an airbase with no free hangar for the aircraft.
- The game threw: the exception is logged as a button's would be and the step is refused with its type and message.
- A game build missing one of the menu's private members disables `hangar` alone, and `ready`'s `disabled` names the member.

The sample's `hangar` group is written while the player has no aircraft or the menu is open; while it is closed it holds `hangar.open` false alone. The reply to every action but `fly` and `close` carries the same fields.

- `hangar.open`, `hangar.airbase`, and `hangar.selected` (the jsonKey), `hangar.name` and `hangar.description` (the menu's text for it).
- `hangar.owned` and `hangar.can_fly`; `hangar.preview`, false when the game's preview spawn threw or found no ground.
- `hangar.blocked`: why Fly is disabled, in the menu's own order, `no_preview`, `not_owned`, `loadout_cost` or `warheads`, else `none`.
- `hangar.aircraft` (the jsonKeys the menu lists here), `hangar.livery` and `hangar.liveries`, `hangar.weapons` (each hardpoint set's mount, `none` when empty), each list one space-separated string with a `.count`.
- `hangar.livery_loading`: true while the preview aircraft is loading its livery.
- `hangar.fuel_frac`, `hangar.allocation` and `hangar.cost`.
- The menu refreshes the Fly button, and the name and description after a `select`, on its next frame, so wait on a path after each action.
- `docs/WRITING-SCENARIOS.md` "Check an aircraft in the aircraft selection menu, and take it out", `examples/hangar/`.

## Reading a result

- Exit code 0 PASS (or MEASURED), 1 FAIL, 2 INCONCLUSIVE.
- `--digest` on `run`, `smoke` or `selftest` prints only the verdict line, every step that did not pass with the values that decided it, the steps never run, other mods' noise as one count and the run folder: a few lines for a pass, about 1 to 2k tokens for a failure. `no-agentic digest <run folder>` prints the same for a finished run.
- Read the digest or `story.md` first. `story.md` is the narrative; `verdict.json` is the result.
- Every run and launch session records, before launch, the path, SHA-256 and version of the runner, the framework plugin, every artifact under test and the mirrored stack in `run.json`'s `artifacts`, with the commit the runner was built from, the one `no-agentic version` prints, as `runner_commit`. The story header and the digest show the full hashes of the runner, the framework and the artifacts under test, the runner's commit at the end of its `Runner:` line, and the mirrored stack as a count. Content with no version metadata reads `version unknown`; a runner built outside a git checkout reads `commit unknown`. A run folder from before the commit was recorded keeps the lines it wrote, with no commit. Recording only: nothing is refused on a mismatch. Quote the hash when you report a result, so it is tied to the build that earned it.
- When the player's aircraft was destroyed or its pilot ejected before a step that did not pass, the verdict output, the digest and the story's header say so first.
- INCONCLUSIVE reasons:
  - `setup:` means fix the scenario.
  - `harness:` means the framework, the PC or a game update.
  - `owner:` means the owner took the run over (the takeover key, or a button on the panel). That taints the run whatever else passed or failed, so run it again for a verdict.
- Other mods' errors are listed as noise under the story's header and never judged.
- Never load the trace whole: search it for the lines one specific question needs, or hand it to a subagent with that question if your harness has one.
- `no-agentic trace <run folder> [--grep <text>] [--kind h|s|e|c|l|truth] [--peer <name>] [--limit <n>]` prints the trace lines that contain `--grep` as written (case-sensitive, no patterns) and are records of `--kind` (header, sample, event, command, log line, truth), one JSON object per line, for a live session or a finished run. `--peer` reads that peer's trace in a group's run folder. `--limit` stops after that many lines and says on stderr when more matched. MCP `trace` takes the same arguments, with `limit` 1000 when the call gives none.
- The game writes `trace.jsonl`. Once the verdict is decided and the restore has finished, the runner replaces it with `trace.jsonl.gz`, about a tenth of its size; a group compresses each peer's, and a batch member its own as it ends, before the batch's single PlayerPrefs restore. A run that ends INCONCLUSIVE `harness:`, a failed restore included, keeps its plain `trace.jsonl` for whoever looks into it. `no-agentic trace` reads either; `zgrep` also reads the `.gz` where it is installed.
- The trace writes a log line identical to the one before it (same level, source and text) only once. Its repeats become one log record with `repeat`, their count, stamped with the first repeat's `t` and carrying the last one's as `last_t`. That record is written before the next record of any other kind or a different line, when the trace closes, or once the repeats are a wall second old, so a check or a `since` mark sees every repeat before it, and a mod that logs a line every frame adds at most one record per sample instead of one per frame. The story's log summary counts every repeat, and `log` and `log_value` checks read a repeat record as the line itself, and `no-agentic trace` prints it as it is, `repeat` included. `LogOutput.log` keeps every line.

## The owner's takeover key and panel

- The takeover key (F6 by default) in the game window hands the owner their keyboard, mouse, controller and the game's sound at 1x, with a `Takeover: <key> to return` box in the corner, until the key again locks and mutes as before. Each toggle is an `owner_takeover` or `owner_return` event with `takeover_key` and `mission_time_s`.
- The panel key (F8 by default) opens an IMGUI panel that works with input locked. Its views (cockpit, and orbits of `own` behind, side, front quarter and below at 60, 150 or 400 m) move the camera alone, `owner_view` in the trace, and the run goes on. Its other buttons (hold, takeoff, land, taxi, combat, off, spawns) take over as the takeover key does, input still locked. The button beside Land picks where Land lands: each click steps through the player's side's airbases and carriers, nearest first, then back to the nearest.
- Two settings of the framework's own plugin set the keys: `Keys.Takeover` and `Keys.Panel` under the GUID `com.baanish.nuclearoption.agenticframework`, each any Unity `KeyCode` name. Seed them with the scenario's `"config"`, or change them mid-run with a `config` step or `call config`. The plugin logs both keys at load, as `Takeover key F6, panel key F8`.
- A takeover taints the run from its first press. The runner sends nothing more, waits for the hand-back, the game's exit or the timeout, and ends INCONCLUSIVE `owner: taken over by the player at mission time <s> s ...`, whatever else passed or failed. Run it again for a verdict.

## A locked or idle PC

- Runs work with the PC locked or idle. The runner, and the game for a launch session, keep Windows from sleeping while it runs; the display may still turn off.
- A scripted run's `run.json` and story header record when the Windows session was locked; a launch session's, only while it boots.
- A screenshot taken while the PC is locked may be blank: this is untested.

## Run folders

- A run folder holds the player's Steam name and SteamID (in `player.log`, `LogOutput.log` and NOBlackBox recordings), a PlayerPrefs snapshot, and in `live` a config snapshot. It is local and gitignored, and not meant to be shared as it is. Screenshots taken in the first 30 s show the Steam name too, so check any image before it leaves the PC.
- After the game exits and restore runs, normal completion, `stop` and abandoned-session recovery keep the profile's `LogOutput.log` at the run root and delete `profile/`. Groups do this in each `peers/<name>/`. Live sessions keep their profiles.
- Post-restore log checks and story writing use the kept logs; `digest` reads `verdict.json` alone.
- `story.md` ends with the run folder's files, every screenshot among them by its path from the run folder: `shots/<name>.png` in a single-player run, and `peers/<name>/shots/<shot>.png` for each peer of a group, whose screenshots sit in the peer's folder.

## Game code

Verify every game member against a decompile of the game's `Assembly-CSharp.dll` (ILSpy or similar, kept in the gitignored `.cache/decompiled/`) before relying on it. A missing private member disables only the command that needs it, and `ready` names it.

## What the framework guarantees

### Offline single player, or a private loopback group, unless the person passes `--steam-mp` or `--join`

- `--steam-mp` on `launch` or `run` (off by default, refused with a `peers` group) hosts the scenario's mission as a Steam game with no lobby listed and lets the session run in any multiplayer game, for testing in the person's own games across their own PCs and accounts. Another PC joins by starting the game with `-autoConnect <host SteamID64>`. `run.json` and the story header record it. The game is unlisted but not password-protected: any Steam account with the game that knows the host's SteamID64 can join while it runs, and the second PC must use a different Steam account, since a second login on the same account disconnects the player.
- `--join <target>` on `run` (off by default, refused with `--steam-mp` or a `peers` group) is the other half: it runs the scenario as a client of a host on another PC, such as that PC's `--steam-mp` run. It connects only to the target it names, a 17-digit SteamID64 over Steam or `<address>:<port>` over UDP (an IPv6 address in brackets), given on the command line or as `@<file>` (quoted in PowerShell, `'@host.txt'`), an address file the game waits for at its menu (`docs/MULTIPLAYER.md`, "A scripted client on the second machine" and "The address file handoff"). It hosts nothing: it loads no mission of its own, takes the host's, is never ready without a connection to a host, and quits if the host drops or refuses it. A password comes only from the body of an `@<file>`: `--join` refuses one on the command line, which lands in `run.json`, `status` and the game's own logs, and the body is never logged or recorded. `run.json`'s `join` and its saved launch arguments, which `status` prints, hold only `file` or the socket, never the address or the file's path; the game's own `player.log` and `LogOutput.log` list the target and the host's address. It plays at 1x, the host's time, whatever the scenario's `speed` or `--speed` say, and refuses `time`, `restart` and `spawn` steps.
- Without either, a single-player run always launches with `-state SinglePlayer -socket Offline`, `--steam` included, which only has Steam start the process with the same arguments. The plugin is inert without `-agentic` and there quits on anything multiplayer, whatever a `--game-arg` or the player's Steam launch options add.
- A group peer (one with a `peer.json`) is active only in its Multiplayer game on `UDP` or `LagUdp` with no Steam game server: a host bound on `127.0.0.1` alone within its head count, a client connected to `127.0.0.1` whose host answered its nonce with the run token's HMAC. Anything else quits.
- The runner reads every socket on the game port from outside on every tick and kills the whole group on any address but `127.0.0.1`.
- In every multiplayer session, the loopback group included, the framework's player says in all-chat that an agent drives it, through the game's own chat: `This player is driven by an AI agent testing a mod. If this is a real match, it should not be here: please vote to kick it.` It is sent at the start of the session, 5 wall seconds after another player joins (at most once every 15 s), and every five minutes, inside the chat's rate limit; the 15 s and five minutes are on the game's clock, which that limit counts, so they shrink in wall time on a host above 1x, and a game whose clock is stopped sends nothing after the first notice. The framework's log records each notice (`Agent notice: sent to the chat, for N players in the session.`) once this client's chat has accepted it. That is all the plugin knows: the server applies its own rate limit and could still drop it. It is a notice for the people in the match, not a lock: the source is open.
- Without `--steam-mp` or `--join`, never the Steam transport, a Steam game server, a LAN or public address, or anything a stranger could join. With `--join`, the client reaches out to the one host it names, over Steam or UDP, and nothing can join it. With `--steam-mp`, the hosted game is unlisted but not password-protected: any Steam account with the game that knows the host's SteamID64 can join while it runs, and the second PC must use a different Steam account, since a second login on the same account disconnects the player.

### A group's processes are the run's

- The runner checks that no Nuclear Option runs before the host launches, launches only the group's own processes (the host, then each client), lists every PID in the session file, and kills only those PIDs.
- PlayerPrefs and LocalLow belong to the runner for the whole group: one snapshot before the host, one whole-key restore after the last peer exits, and one `Missions/_agentic <name>/` for the group.
- A group runs `clean`, `mirror` or a bare client's `none`, never `live`.

### Never write the player's install in `clean` or `mirror`

- Doorstop roots BepInEx in the run's own `profile/`. `mirror` copies the install's enabled plugins and configs into it and reads `disabledPlugins` only where a plugins entry names it.
- The install's `BepInEx/plugins`, `config`, `disabledPlugins` and `LogOutput.log` stay untouched.
- Known output paths (NOBlackBox's `OutputPath`) are written into the run folder's `outputs/` in every tier, setting every line BepInEx reads as that key (the last line for a key wins).
- The framework never moves, renames or deletes a file it did not create, except a `--join @<file>` run's handoff files, which the person names for it: the runner deletes `<file>` and `<file>.menu` before launch and `<file>.menu` after the run (`docs/MULTIPLAYER.md`, "The address file handoff").
- The only writes outside the run folder are `Missions/_agentic <name>/`, removed after the run, the PlayerPrefs key, and a `--join @<file>` run's `<file>.menu` marker. One exception: `--save-mission`'s `Missions/<title>/`, written only on request, never over an existing folder, and never removed.

### `live` writes only its own plugin and config values, and restores both, verified

- Before anything in the install changes, it copies `BepInEx/LogOutput.log`, `config/` and `cache/` into `<run>/snapshot/` and lists in `<run>/live.json` each file it will create (`LogOutput.log` among them when the install had none, since the framework turns the disk log on).
- Then it copies the framework into `BepInEx/plugins/NoAgenticFramework/` (refusing one already there, which it did not make) and writes the framework's `BepInEx.cfg` keys (`WriteUnityLog` among them), the scenario's `config` and NOBlackBox's `OutputPath` into the install's configs.
- After the game exits, or in the next command's recovery (the session file records the install), it copies back every snapshotted file that differs, deletes the files it created, and checks each snapshotted file byte for byte and each created file gone. Anything left is INCONCLUSIVE `harness:`, and the next command retries.
- A file BepInEx or a mod creates under `config/` or `cache/` during the run (a first-run config) is named in the restore lines and left, unchecked. A plugin's config that a config step or `call config` sets a value in is the run's, listed and deleted when it did not exist before.
- A recovery after hand play leaves that play's `LogOutput.log`.
- When `live.json` is gone (the run folder deleted) with the framework still installed, the restore names what to check by hand.
- It never touches `disabledPlugins` or another plugin's folder.
- It refuses while the game runs, while a mod's `Build.ps1 -Install` waits for the game to exit to copy into it, on an install whose BepInEx never ran (no `config/`), and any plugins entry but an enabled installed folder or a content file already under `BepInEx/plugins`.

### Restore PlayerPrefs whole

- Export `HKCU\Software\Shockfront\NuclearOption` before launch; after exit, delete the values the run added and `reg import` the export.
- Never restore value by value: Unity's 8-byte `REG_DWORD` floats can't be written back that way.
- The session file (`%LOCALAPPDATA%\no-agentic\session.json`) lets the next call recover a crashed run or an abandoned launch session once its game is gone. Once a session's restore succeeds, or its recovery ends, its marker moves to `last.json` beside it, which only `status` reads. If the game has been played by hand since (a newer LocalLow `Player.log`), recovery prints the `reg import` instead of rolling the player's settings back.

### The framework captures only the game

A scenario's screenshots and videos are the game's own frame (`ScreenCapture` and the camera stack inside the game), minimized windows included. `tools/Drive-GameWindow.ps1` records the screen region of the game window, and starts only while the game is the foreground window, so a window raised over the game during a recording is recorded too; any agent may run it. Other windows are captured only by Codex in a computer-use session (`launch --computer-use`), for the apps the person allowed.

### One game at a time

- The runner refuses while any Nuclear Option runs, and kills only the PID it launched (a group's or a batch's, only its own PIDs). Under `--steam` that is the NuclearOption process that appeared after the launch, never Steam.
- It checks again right before every launch for a game it didn't start, the owner's own, and refuses naming its PID: wait for it to end or close it. There is no override.

### Sound stays off unless `--sound`

- Every run and session is silent: `run`, `launch` in every mode, `smoke`, `selftest`, `sweep`, groups, `--join` clients and `--steam` launches. `--sound` on `run` or `launch` (MCP `sound=true`) leaves the game's sound on, for a person listening to a check or playing a build. `--mute` says the default explicitly and is refused with `--sound`. The takeover key hands the owner the sound until it is pressed again.
- The framework mutes the game, never the PC: not the output device, its volume, the Windows volume mixer, or a process's audio session.
- The plugin sets `AudioListener.volume = 0` at load, which every sound the game plays goes through (it has no `ignoreListenerVolume` source, video player or other audio engine), and which never touches the player's saved volume. It dies with the process, so a killed run needs no restore. The plugin reads the volume back into the trace as a log line: `Game sound muted: AudioListener.volume reads 0.`
- A bare peer has no plugin, so the runner sets the game's own master volume to 0 in PlayerPrefs (`MasterVolume`, the audio menu's Master slider) right before it launches one. The peers before it keep the player's volume in their game, so the takeover key on the host still brings the sound back. The whole-key PlayerPrefs restore puts the player's value back at the end of the run, or on the next `no-agentic` call after a killed one.
- A group's run.json gives each peer's `audio`, read from its Windows audio sessions and never set: when its session showed, when the player had muted it, and any sound that reached the speakers (`heard_s`, `peak`).
- A game started by hand outside the framework, such as a client launched with `-autoConnect`, is not muted by it.
