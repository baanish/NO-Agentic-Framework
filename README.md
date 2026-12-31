# NO Agentic Framework

Agent playtesting for Nuclear Option mods. An in-game BepInEx plugin and a .NET 8 command-line tool, `no-agentic`, launch the game into a mission, run a `<check>.scenario.jsonc` against it on sim time (the game's own clock), and return PASS, FAIL or INCONCLUSIVE with the evidence: a `story.md` and a trace per run. It is built for coding agents, through the CLI or as an MCP server, and stays readable by a person.

## What is in this repo

Two things, both for a coding agent that works on Nuclear Option mods:

- **The framework** (`src/`, built into the `no-agentic` tool): the agent launches the game, plays a scripted check against a mod and reads back a verdict with the evidence.
- **The modding skill** (`skills/nuclear-option-modding/`): tells the agent how to build, test and release a mod, and sends it to the framework for every test in the game.

It is a development tool for testing mods, not a way to play the game: it is not for farming rank, score or funds, and not for flying in public matches. In any multiplayer session its player says in chat that an AI agent is driving it and asks to be vote-kicked from a real match.

This is not a mod, and it is not in a mod manager. You clone it, open the folder in your agent and tell the agent to read `AGENTS.md` and set itself up. `AGENTS.md` has the steps for the agent; this page has them for you. A run loads the framework into a copy of your mod stack and leaves your installed mods as they are (`docs/REFERENCE.md`, "What the framework guarantees").

## Which models

It is written for frontier coding models. As of November 2026 it works with Claude Opus and GPT Sol. Gemini Neon should work and is less tested. Smaller models are not supported yet: DeepSeek is being tested and should not be expected to work.

## Requirements

- Windows, with Nuclear Option from Steam, Steam running, and BepInEx 5 (5.4.22 or a later 5.x) installed in the game.
- The game started once by hand, so its settings exist: the tool refuses to launch it until they do.
- Tested on Nuclear Option 0.35.4 with BepInEx 5.4.23.4. A game update can break it until the framework catches up.
- The .NET 8 SDK or later and PowerShell 7 (`pwsh`) to build.
- Python 3 only for the `tools/*.py` scripts, which a first run doesn't need.

## Set up: work from this repo

Open this folder in your agent (Claude Code, Codex or another) and tell it: "Read AGENTS.md and set this up." It installs the tool locally, and the modding skill if you plan to build mods:

```
pwsh -File tools/Install-Local.ps1
pwsh -File tools/Install-Skill.ps1
```

The second command copies the skill to where your agents look for skills; `docs/INSTALL-SKILL.md` is the guide if you would rather do it by hand, or your agent keeps skills somewhere the script does not know.

With the game closed, `Install-Local.ps1` builds everything against your game install, runs the framework's unit tests (no game launch) and installs `no-agentic` into `.cache/tools`, with nothing installed globally. If it can't find the game, set the `NUCLEAR_OPTION_DIR` environment variable to the game folder for your user, restart your agent so its MCP server sees it too, and run the script again. The script's `-GameDir '<game folder>'` points only the build at the game, and runs still need the variable. The repo registers that copy as an MCP server for itself: `.mcp.json` for Claude Code (it asks once to approve it), `.codex/config.toml` for Codex (loaded once you trust the project). On a fresh clone that copy does not exist until the first install, so the MCP tools appear only after you restart or reconnect the agent following it; the CLI at `.cache/tools/no-agentic` works meanwhile. The agent then writes a scenario that points at your mod's build folder by path, wherever your mod's repo lives, and runs it from here; run folders land in `.agentic/runs/`. After pulling changes, run the script again; a connected MCP server may keep running and picks up the new build when it restarts.

## Try it

Run these in order, from this repo, through your agent or by hand:

1. Check the prerequisites, with no game launch: `.cache/tools/no-agentic doctor`.
2. Lint an example, with no game launch: `.cache/tools/no-agentic lint examples/observation/own_aircraft.scenario.jsonc`.
3. Run that example on the vanilla game (about a minute): `.cache/tools/no-agentic run examples/observation/own_aircraft.scenario.jsonc --digest`.
4. Smoke one of your own mods: `.cache/tools/no-agentic smoke "<your mod's build folder>" --digest`. It loads the build into a copy of your installed mods and leaves your installed plugins and configs untouched.
5. Have your agent write and run a check for something your mod does, starting from `docs/WRITING-SCENARIOS.md`.

## Reporting a problem

Open a GitHub issue. Say what failed and the command that failed, your agent (Claude Code or Codex), your BepInEx version and the mods installed beside the one you tested. For a run, attach its `story.md` and its digest (`.cache/tools/no-agentic digest <run folder>`), never the whole run folder: it holds your Steam name and SteamID (see Privacy). `story.md` names the run folder's path, which can include your Windows user name. Read both before you attach them: they quote every command's arguments, the config values a scenario sets included, and the warnings and errors other mods logged.

## Known limits

- Windows only.
- One game at a time: the tool refuses to start while Nuclear Option runs, unless every run was started with `--share`, and a run locks your keyboard and mouse out of the game.

## Install globally (optional)

The tool is not on a public package feed yet. Build its package (this needs the game installed, since the plugin builds against its assemblies), then install it from the folder that holds it:

```
pwsh ./build/Build.ps1
dotnet tool install -g NoAgenticFramework.Runner --version 0.8.0 --add-source ./artifacts
```

`Build.ps1` builds the plugin and the framework's test mod, runs the tests and packs `artifacts/NoAgenticFramework.Runner.<version>.nupkg`; pass `-GameDir '<game folder>'` if it can't find the game. The tool finds the game in any Steam library; otherwise pass `--game-dir <game folder>` or set `NUCLEAR_OPTION_DIR`. To reinstall the same version, `dotnet tool uninstall -g NoAgenticFramework.Runner` first.

With a global install, the commands in this README run as `no-agentic` in place of `.cache/tools/no-agentic`, from your mod's repo root, with run folders under it. To give an agent there the MCP tools, add `{ "mcpServers": { "no-agentic": { "command": "no-agentic", "args": ["mcp"] } } }` to the mod repo's `.mcp.json` for Claude Code, or run `codex mcp add no-agentic -- no-agentic mcp` for Codex.

## First scenario

Build your mod, then smoke it from this repo:

```
.cache/tools/no-agentic smoke <your mod's build folder>
```

This loads the build into a copy of your installed mod stack (your install's plugins and configs stay untouched), holds the jet level at 3,000 m for 60 s, and fails on any error your plugin logs.

Then write a check in your mod's repo, by convention under `tests/agentic/`. Paths in a scenario are relative to the scenario file, so it finds your mod's build folder wherever that repo lives:

```jsonc
// tests/agentic/arrow_shows.scenario.jsonc: the mod's HUD arrow shows in level flight.
{
  "mission": "airborne",                                // a template the tool ships, or a path to a .mission.json
  "mods": "clean",                                      // the framework and the plugins below, no other mod
  "plugins": ["../../bin/Release/netstandard2.1/"],     // your mod's build folder, relative to this file
  "ui": ["MyModArrow"],                                 // the GameObject holding the mod's Image or Text
  "timeout": 90,
  "steps": [
    { "fly": { "mode": "hold", "alt_msl_m": 3000, "hdg_deg": 0, "throttle": 0.8 } },
    { "wait": { "path": "own.alt_msl_m", "near": 3000, "tol": 100 }, "timeout": 30, "hold": 1, "label": "level at 3,000 m" },
    { "require": { "path": "own.alive", "eq": true }, "label": "the player's aircraft is alive" },
    { "check": { "visible": "MyModArrow" }, "for": 5, "label": "the arrow shows for 5 s" },
  ],
}
```

Lint and run it from this repo, by its path into your mod's repo:

```
.cache/tools/no-agentic lint <your mod's repo>/tests/agentic/arrow_shows.scenario.jsonc
.cache/tools/no-agentic run <your mod's repo>/tests/agentic/arrow_shows.scenario.jsonc --digest
```

`lint` checks the scenario without the game. `run` launches the game, plays the steps on sim time and quits it, with your keyboard and mouse locked out of the game meanwhile. Exit code 0 is PASS, 1 FAIL, 2 INCONCLUSIVE. Each run writes a folder under this repo's `.agentic/runs/`; read its `story.md` first. Your agent does the same through the MCP tools `smoke`, `lint` and `run`.

To watch runs on a second monitor while you use the first, add `--monitor <w>x<h>` to `run`, `smoke`, `selftest` or `launch` (the MCP tools take `monitor`): the game opens borderless on the one monitor of that size and orientation, at its full size unless `--resolution` names another, and stays shown there without taking focus from the app you are using. `--monitor primary` picks the main monitor. A size no monitor has, or that two share, is refused with the list of monitors:

```
.cache/tools/no-agentic run <your mod's repo>/tests/agentic/arrow_shows.scenario.jsonc --monitor 2560x1440 --digest
```

## Docs

- [Solo Flight](docs/REFERENCE.md#solo-flight-for-games-you-start-yourself): an optional menu for fixed-wing playtests you fly yourself. Taxi, take off or land with the game's pilot while alone.
- `docs/WRITING-SCENARIOS.md`: how to write a scenario whose verdict means what it says.
- `no-agentic lint --list`: every step, condition, sample path and event the format accepts.
- `examples/`: scenarios to copy, by subject (UI readback, actions, the game's AI, flight, the aircraft selection menu, groups, measurements).
- `docs/INSTALL-SKILL.md`: where each agent looks for the modding skill, and how to put it there.
- `AGENTS.md`: the short entry for an agent: build, test, the commands used most, the rules for every scenario, and the framework's invariants in brief.
- `docs/REFERENCE.md`: every command and option, and the framework's guarantees in full.
- `docs/DESIGN.md`: the design record (decisions, evidence, build history), for working on the framework itself. Using the tool doesn't need it.

## Modding skill

`skills/nuclear-option-modding/` is an agent skill for building Nuclear Option mods with this framework: principles, a map of when to read what, references on the game, patching, UI, multiplayer, aircraft, content, testing and release, and scripts for the chores every mod needs. `pwsh -File tools/Install-Skill.ps1` copies it to your agents' skills folders (Claude Code's `~/.claude/skills`, and `~/.agents/skills` for Codex, Gemini CLI, Cursor, OpenCode, Pi and others), or into one mod's repo with `-Project <mod repo>`. `docs/INSTALL-SKILL.md` covers doing it by hand and an agent with no skills. `docs/LESSONS.md` explains why each rule is there.

## Privacy

A run folder holds your Steam name and SteamID (in the game's logs, and in the recordings of the NOBlackBox mod if you run it), a copy of your game settings (PlayerPrefs), and in `live` a config snapshot. Run folders stay local and the runner gitignores them; don't share one as it is. The temporary `profile/` stays while the session is live. Normal completion, `stop` and abandoned-session recovery keep its `LogOutput.log` at the run root and delete the profile; groups keep each peer's log in `peers/<name>/` and delete that peer's profile too.

## License

MIT, see `LICENSE`. The third-party components the tool package carries are listed in `THIRD_PARTY_NOTICES.md`.

## Legal notice

This project is an unofficial community modification and is not affiliated with, sponsored by, or endorsed by Shockfront Studios Pty Ltd. Original Nuclear Option assets, vehicle designs, audio, and code are Copyright Shockfront Studios Pty Ltd 2026. All rights reserved. Nuclear Option, the Nuclear Option logo, Shockfront Studios, the Shockfront Studios logo, and all associated logos, illustrations, images, names, vehicles, aircraft, locations, weapons, characters, and the distinctive likeness thereof, are either ® or ™, and/or © Shockfront Studios Pty Ltd, variably registered around the world. Developed and published by Shockfront Studios Pty Ltd. All other trademarks, logos, and copyrights are property of their respective owners.
