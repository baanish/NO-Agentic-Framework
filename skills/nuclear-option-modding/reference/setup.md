# Setup and where to find things

Takes a machine from nothing to a first mod build, and maps where every doc lives. Read it before
the first build on a machine, when a tool is missing or fails to start, or when you need a URL or a
version.

URLs below were checked on 2026-11-02. The versions of BepInEx, Configuration Manager, NOMM,
Blueprinter and Unity were checked on 2026-12-22, for game 0.35.3. A newer 5.x BepInEx or a newer
Blueprinter is fine. Unity must match the game exactly.

## Check what is installed before installing anything

Run each check, list what is missing or too old, and show the user that list before installing
anything. Installing Unity, signing in to a Unity account and activating its licence are the user's
actions: ask for them at this point, not when a build first needs them.

| Tool | Check | Need |
| --- | --- | --- |
| Nuclear Option | `NuclearOption.exe` under a Steam library's `steamapps/common/Nuclear Option` (libraries are listed in `<Steam>/steamapps/libraryfolders.vdf`) | Steam install, Steam running |
| Game build | `buildid` in `<library>/steamapps/appmanifest_2168680.acf` | Record it beside every test result |
| Unity version the game uses | `(Get-Item '<game>/UnityPlayer.dll').VersionInfo.ProductVersion` | Reads `6000.3.28f1 (8f082d2fe476)` on 0.35.3; 0.34 was `2022.3.62f2` |
| BepInEx | `(Get-Item '<game>/BepInEx/core/BepInEx.dll').VersionInfo.ProductVersion` | 5.4.22 or a later 5.x, Windows x64 |
| BepInEx has run once | `<game>/BepInEx/config/` exists | Created by the first launch |
| .NET SDK | `dotnet --list-sdks` | 8.0 or later |
| PowerShell 7 | `pwsh --version` | 7.x |
| git | `git --version` | any |
| Decompiler | `dotnet tool list -g` lists `ilspycmd` | any |
| Python and UnityPy | `python -c "import UnityPy"` | only for scripted asset reads |
| NOMM | `%APPDATA%\NOMM\config.json` exists | for install tests and releases |

For a Blueprinter content mod, also check:

| Tool | Check | Need |
| --- | --- | --- |
| Unity Editor | Unity Hub > Installs, or `C:\Program Files\Unity\Hub\Editor\6000.3.28f1\` | exactly the game's version from `UnityPlayer.dll` |
| Blueprinter in game | `<game>/BepInEx/plugins/**/Blueprinter_<version>.dll` | 2.2.1 or later on game 0.35, one copy only |
| Blender | `blender --version` | a current release |
| AssetRipper | the user's AssetRipper folder | 2.0.0 or later |
| Asset export | an `ExportedProject/Assets` folder from AssetRipper | made from the current game build |

## Install the mod loader

1. Download `BepInEx_win_x64_<version>.zip` from https://github.com/BepInEx/BepInEx/releases
   (5.4.23.6 is the latest 5.x; this skill was run on 5.4.23.4). Use BepInEx 5, never 6 or
   MelonLoader.
2. Unzip it into the game folder, beside `NuclearOption.exe`.
3. Launch the game to the main menu once and quit. `BepInEx/config/` and `BepInEx/LogOutput.log` now
   exist.

BepInEx docs: https://docs.bepinex.dev/articles/user_guide/installation/index.html. NOMM can also
install BepInEx: on a vanilla game its first Install installs only BepInEx
([release.md](release.md#nomm-and-nomnom)).

Players open mod settings with BepInEx Configuration Manager (F1 in game; 19.1 is the latest, this
skill was run on 18.4.1): https://github.com/BepInEx/BepInEx.ConfigurationManager. It is the
player's install, not a dependency your package declares
([ui.md](ui.md#settings-and-configuration-manager)).

## Install the mod manager

NOMM (Nuclear Option Mod Manager) installs and updates mods: https://github.com/Combat787/NOMM
(5.6.0 is the latest; this skill was run on 5.4.0). Its catalog is NOMNOM:
https://github.com/KopterBuzz/NOMNOM. Install testing and listing are in
[release.md](release.md#nomm-and-nomnom).

## Decompile the game

1. `dotnet tool install -g ilspycmd`
2. `ilspycmd -p -o .cache/decompiled/Assembly-CSharp "<game>/NuclearOption_Data/Managed/Assembly-CSharp.dll"`
3. Gitignore `.cache/`. Decompile again after every game update (the `buildid` changes).

The ILSpy desktop app (https://github.com/icsharpcode/ILSpy, v11.2) reads the same DLL
interactively. How to read the decompile: [game.md](game.md#reading-the-game).

## Export the game's assets

Prefabs, unit and weapon data, missions, HUD layout and input bindings live in assets, not code.
Export them with AssetRipper (https://github.com/AssetRipper/AssetRipper, 2.0.0):

1. Start AssetRipper. `File` > `Settings`: `Script Content Level` = `Level 1`,
   `Script Export Format` = `Decompilation`. Save.
2. `File` > `Open File`, pick `<game>/NuclearOption.exe`.
3. `Export` > `Export all files`, pick an output folder outside every repo, enable
   `Create Subfolder`, click `Export Unity Project`.
4. Wait for `Export : Finished post-export` in its console. A file window can open behind the
   browser window: check the taskbar.

In the output's `ExportedProject/Assets`: aircraft prefabs under `GameObject/` (`Fighter1.prefab` is
the FS-12 Revoker), unit and weapon data under `MonoBehaviour/`, stock missions under
`Resources/missions/`. Read `.prefab` and `.asset` files as text. Never commit or ship anything from
the export.

Query the export with [scripts/export_query.py](../scripts/export_query.py) (set `NO_EXPORT_ASSETS`
to that `Assets` folder): `find <text>`, `prefab <name>` for its objects and components,
`--component <Type>` for a component's fields with references named, `asset <path>`, and
`refs <path>` for everything that references an asset.

For scripted reads of bundles and `.asset` data, use UnityPy (https://github.com/K0lb3/UnityPy):
`pip install UnityPy TypeTreeGeneratorAPI`.

## Install NO-Agentic-Framework

Get a checkout first if you have none: `git clone https://github.com/baanish/NO-Agentic-Framework`.
This skill ships in that repository under `skills/`, but a copy of the skill alone (in a skills
folder) has no framework with it. From the checkout's root, with the game closed:
`pwsh -File tools/Install-Local.ps1`. The framework links in these references point at the
repository on GitHub; the same files are in your checkout. Its `README.md` and `AGENTS.md` cover the
options and what to do when it can't find the game. After you pull the checkout,
`pwsh -File tools/Install-Skill.ps1` there updates the copy of this skill your agent loads
(`docs/INSTALL-SKILL.md` says where each agent keeps it). Using it: [testing.md](testing.md).

## Blueprinter content mods: Unity, Blueprinter and Blender

[loader]: https://github.com/nikkorap/NOBlueprinter-Releases/releases/tag/2.2.1

Use 2.2.1 on game 0.35. Versions before 2.2.0 are for 0.34. For multiplayer, upgrade together:
Blueprinter changes `Application.version`, so mismatched versions can hide a lobby
([multiplayer.md](multiplayer.md)).

Blueprinter has two halves:

- The in-game loader is [Blueprinter 2.2.1][loader] (NOMM id `com.nikkorap.blueprinter`). Put
  `Blueprinter_<version>.dll` under `BepInEx/plugins`; `.nobp` mod files load from anywhere under
  `BepInEx/plugins`.
- The editor, a Unity project (0.2.0, for Unity 6):
  https://github.com/nikkorap/NOBlueprinter-Editor. Its setup guide is
  https://github.com/nikkorap/NOBlueprinter-Editor/blob/main/GUIDE.md (1 to 3 hours). Follow it; the
  steps below are its order with the traps marked.

1. Install Unity Hub (https://unity.com/download) and, through it, Unity 6000.3.28f1: open
   `unityhub://6000.3.28f1/8f082d2fe476`, or find it at https://unity.com/releases/editor/archive.
   The user signs in and activates the licence.
2. Make the AssetRipper export above.
3. Download the Blueprinter Unity Project ZIP from the editor's Releases page, extract it, and add
   it in Unity Hub (`Add` > `Add project from disk`). Don't open a project made for Unity 2022 in
   Unity 6: start from the new template and bring the mod over
   ([port-0.35.md](port-0.35.md#order-of-work)).
4. In Unity, `Blueprinter` > `Project Setup`: enter the game version (`no-agentic game-version`
   prints it, or names both versions when the game's files disagree), `Import Game Assemblies` (pick
   `NuclearOption.exe`), `Import Game Assets` (pick `ExportedProject/Assets`),
   `Import TMP Essentials` when asked and never `TMP Examples & Extras`, `Refresh Op References`,
   `Build _donotship`.
5. Import and build the example (`Assets/Blueprinter/Example/myfirstmod.source.zip`) before your own
   mod. It proves the toolchain end to end.

Never rename, move, edit or ship anything in `_donotship`. Building a mod writes
`<DisplayName>_<Version>.nobp` to a folder you pick outside `Assets/Blueprinter/Mods` and
`_donotship`.

When `Assembly-CSharp.dll: The target path already exists and is read-only` keeps appearing, delete
`Assets/TextMesh Pro/Examples & Extras`: no `.cs` file may sit under `Assets/`.

An agent drives Unity without its window with [scripts/unity_batch.py](../scripts/unity_batch.py):
`python unity_batch.py <project> <Class.Method> --marker "[tag]" -- <arguments for the method>`. It
runs the project's own editor version in batch mode through the Unity CLI (`unity run`, installed by
Unity Hub; https://docs.unity.com/en-us/unity-cli), one editor per project at a time, and prints the
verdict, the errors and your marker lines. The CLI's live-Editor commands (`unity command`,
`unity eval`, `unity mcp`) need Unity 6, so they reach a 0.35 project and not a 0.34 one.

A sandboxed agent shell can fail a Unity batch build at licensing (exit 199 after a licensing IPC
timeout, Unity 2022.3.62f2). Run Unity builds from a shell the sandbox does not confine, and don't
retry inside it.

For Project Setup and the mod build, copy
[scripts/BlueprinterBatch.cs](../scripts/BlueprinterBatch.cs) into the project's `Assets/Editor/`
and run its methods in the order its header gives (run on Blueprinter Editor 0.1.3; it compiles
against 0.2.0 on Unity 6): `Verify` says which stage is next. `ImportGameAssemblies` must be a run
of its own, since Unity compiles the game assemblies at the start of the next run. The template
takes the newest Blueprinter Editor, so record the version a build was made with.

Blender: https://www.blender.org/download/, the latest stable release. Export settings and the
export contract are in [aircraft-art.md](aircraft-art.md#exports-and-builds).

## Bootstrap a fresh checkout or another build machine

- When a Blueprinter project is checked out fresh, or builds move to another machine, run one
  scripted bootstrap before any build depends on it: list and install what the pipeline needs there
  (SDKs, Python imports, the asset export, the Unity licence, line-ending settings for hashed
  inputs), import once, restore the game assemblies and links, and check that donor scripts and
  references resolve. Then run one full pipeline end to end.
- Before giving a machine or a sandboxed agent a queue of builds or game runs, run one narrow probe
  there in the real checkout: one Unity build past licensing, one game run to a verdict. When it
  fails, name the layer that failed (licence, lock file, sandbox, runner) before calling the
  capability missing, and send that step to an environment that can do it instead of retrying.
- The first Unity import of a fresh checkout wipes `Library/ScriptAssemblies` and fails on partly
  loaded game types. Copy the game assemblies back and retry once. A build wrapper may retry this
  failure only.
- Before authoring HUD content without the editor window (batch mode or over a remote shell), import
  the TextMesh Pro essentials. A missing TMP folder opens an import window, and with no desktop that
  is a window-creation error.

## Where to find docs

| Question | Where |
| --- | --- |
| How a game mechanic works (jamming, notching, capacitor, radar, countermeasures) | The game wiki, https://nuclearoption.wiki.gg/ (names and roles, few numbers). Then confirm in the decompile. |
| What a game method or field really does | The decompile in `.cache/decompiled/` ([game.md](game.md#reading-the-game)) |
| A stock unit's or weapon's exact numbers | The asset export's `MonoBehaviour/` info asset for its key (the StratoLance R9 is `info_SAM_Radar2.asset`) |
| A stock `jsonKey` for a display name | [ids.md](ids.md), then the live `Encyclopedia` |
| How a stock aircraft builds something | The aircraft's prefab in the asset export's `GameObject/` ([stock-first.md](stock-first.md)) |
| BepInEx plugin API and config | https://docs.bepinex.dev/ |
| Harmony patches | https://harmony.pardeike.net/articles/intro.html |
| Unity 6000.3 behaviour | https://docs.unity3d.com/6000.3/Documentation/Manual/index.html |
| Blueprinter loader and ops | The two Blueprinter READMEs and `GUIDE.md` above |
| How another mod does something | NOMNOM's `modManifests/<id>.json` names each listed mod's GitHub repo (`githubOwner`, `githubRepoName`); NOMNOM requires public source. Read it; copy code only under its licence ([patching.md](patching.md#working-beside-other-mods)). |
| How to test in game | The framework's `AGENTS.md`, `docs/WRITING-SCENARIOS.md`, `no-agentic lint --list` and `examples/` ([testing.md](testing.md)) |
