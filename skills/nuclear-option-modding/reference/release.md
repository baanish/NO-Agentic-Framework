# Building, installing and releasing

Covers project shape, the install loop, packaging, GitHub releases, NOMM and NOMNOM, the release
pass, public docs and public repo hygiene. Read it when you start a project, before every install,
before you build a release, and before anything reaches a public repo or channel.

## Project shape

- Target `netstandard2.1`, reference game assemblies with `Private="false"`, and fail the build with
  a clear message if `Assembly-CSharp.dll` or `BepInEx.dll` is missing. Never copy game, Unity,
  BepInEx, Harmony, Mirage, Steamworks or Newtonsoft assemblies into the output.
- Find the game through Steam's registry and `libraryfolders.vdf`, with `-GameDir` or
  `NUCLEAR_OPTION_DIR` as the override. Never let one developer's path override the documented
  variable.
- Keep pure logic in Unity-free files linked into a `net8.0` console test project, so CI runs it
  without the game. CI then proves logic only.
- Register each test suite and each setting on its own line, so two branches adding entries merge by
  keeping both.
- Start a new mod from the closest existing mod's project and build scripts. A second mod reached an
  installed build in ten minutes that way. With no mod of your own yet, copy the framework's fixture
  mod project (`tests/fixtures/FixtureMod/FixtureMod.csproj` in your NO-Agentic-Framework checkout):
  it references BepInEx, Harmony and the game's assemblies from the install (pass
  `/p:GameDir=<game folder>` or set `NUCLEAR_OPTION_DIR`) and fails clearly when the game or BepInEx
  is missing. Rename the assembly and keep only the `[BepInPlugin]` class shell from
  `FixturePlugin.cs`; the rest of that file is the framework's test behaviour. The build and release
  scripts this file names are yours to write; until then, `dotnet build -c Release` and a copy of
  the DLL into `BepInEx/plugins/<YourMod>/` with the game closed is the install.
- Settle the GUID, folder name and NOMM id before the first release.
- Keep internal progress notes, review output and scratch in a gitignored folder (`.cache/`), never
  in the public tree.

## Install and test loop

- Have `Build.ps1 -Install` run `Get-Process NuclearOption | Wait-Process` before copying, started
  in the background as soon as the build passes, one queued at a time. The game locks the DLL and
  doesn't reload a replaced one; parallel queued installs race for the file.
- Check whether the game is running right before acting; remembered state goes stale.
- Never replace a plugin DLL under a running game, on any machine: Mono reads method bodies lazily,
  so the first untouched code path throws `InvalidProgramException` and the game then crashes.
- Install into the mod's current folder (`BepInEx/plugins`, or `BepInEx/disabledPlugins` when NOMM
  has it disabled) and write a local `meta.json`, so NOMM lists the dev build and keeps its enabled
  state.
- Keep one copy of a mod: never a dev copy and a NOMM copy, or a backup inside a scanned folder.
  NOMM recursively deletes one of two folders sharing an id, keeping the higher version, then the
  newer one.
- When upgrading a Blueprinter mod, remove the old `.nobp`: two copies of a bundle under `plugins`
  stop it loading.
- Compare the installed DLL's SHA-256 with the build before attributing a test result to it, on
  every machine. Name the loaded DLL's and bundle's hashes, not the source commit: a staged DLL and
  bundle can come from different source ages.
- Merge all open fix branches into a local test branch and test it in game before merging any, so
  `main` only gets code that has run.
- Record each in-game check in `docs/TESTING.md` as Observed or Not yet tested, with the game build
  and the DLL hash. Claim flight or multiplayer verification only when a record exists. When a run
  or queue finishes, write each verdict with its hashes there before the next task.
- Day-to-day testing runs through the framework with your build swapped in
  ([testing.md](testing.md)); install into the real game folder only for a release install.

## Packaging

- When asked for a release or an interim build, name the exact build and archive contents first and
  ship only that. Later work goes into the next release; repo doc upkeep stays separate from the
  archive.
- Let one release script refuse a dirty tree, check that versions and release notes agree, run the
  game version check ([below](#the-game-version-a-release-names)), run tests, build clean from the
  release commit, print that commit for the GitHub release body, and fail if game or BepInEx
  assemblies were copied. Repackage after an edit to anything the package holds.
- Publish the files you tested. Build them from the release PR's head, and after a squash merge
  compare the git trees: `git rev-parse '<commit>^{tree}'` prints the same id for the PR head and
  the merge commit when their contents match, and then a rebuild adds nothing.
- Set two properties to `false` in the `.csproj`, so a docs-only commit doesn't change the DLL.
  `IncludeSourceRevisionInInformationalVersion` stops the build writing the commit id into the DLL's
  version text. `EnableSourceLink` stops it writing a source link with that id into the PDB, which
  changes the DLL too, even when you don't ship the PDB. You need both unless `DebugType` is `none`
  (no PDB), where the first is enough. The DLL then no longer names its commit: the release body
  does.
- Before publish day, dry-run the release script on a clean checkout of the exact release commit: it
  treats generated files as outputs, not dirty inputs; copies rebuilt texture maps into the Unity
  project and refreshes source manifests; ignores editor-generated files; syncs public source from
  the release commit; and asserts the uploaded asset order.
- Allowlist package contents. Exclude tests, `.deps.json`, PDB and XML files, generated config and
  user data files.
- Write byte-identical ZIPs (sorted entries, fixed timestamps) and `SHA256SUMS.txt`: a flat
  `-nomm.zip` (NOMM supplies the install folder) and a `-plugin-only.zip` keeping
  `BepInEx/plugins/<Mod>/`. Byte-identical archives need fixed binaries; Unity rebuilds still churn
  object ids. A standalone package that bundles BepInEx must fail validation when a loader file such
  as `BepInEx.Preloader.dll` is missing.
- Keep everything that must enable and disable together in one folder: NOMM disables a mod by moving
  its folder.
- A local `meta.json` needs a stable `id`, `version` and `downloadUrl` (empty is accepted locally).
  Never package an absolute path or an enabled state. NOMM matches mods by `meta.json` id, not by
  BepInPlugin GUID.
- Normalize line endings before recording source hashes, and check packaging from a clean checkout.
- When a build needs heavy texture sources, ship them as a separate source pack with a manifest,
  per-file hashes and a verified fetch, and prove separately that the mod builds without it and
  rebuilds with it.
- For a private playtest, send the plugin-only ZIP with a `meta.json` holding the DLL hash and no
  download URL; NOMM then manages the extracted folder.

## The game version a release names

- Never type a game version by hand into a README, INSTALL guide, `modinfo` or `meta.json`, NOMNOM
  entry or template, release notes or release script. Read it from the installed game with
  `no-agentic game-version` (the framework's, [testing.md](testing.md)): it prints the version
  alone, read from the game's data files with no launch, so a script or template takes it as
  `$game = no-agentic game-version`. A template holds a placeholder the release script fills from
  that value.
- The release script runs the check on every file that names the game version, and stops on a
  nonzero exit:
  `no-agentic game-version README.md docs/INSTALL.md packaging/NOMNOM-MANIFEST.template.json`
  (exit 0 all match, 1 a label names another version, 2 no label found or no game read). Given a mod
  folder instead, it searches the README, INSTALL and JSON files below it. A changelog line or a
  test fixture that names an old version on purpose stays out of the list.
- A check that must run without the game, after publication, compares against the published
  release's own `gameVersion`, never a second hand-typed copy.

### After a game update

Before a mod's next release on the new game build:

1. Rerun `no-agentic game-version` with the mod's labels. Each `MISMATCH` is a label to bump, but
   only once the mod is tested on the new build: a label claims the mod works on that version.
2. Decompile the game again and export its assets again ([setup.md](setup.md)), then re-verify every
   asset reference the mod makes: stock names with [check-names](ids.md#stock-asset-names); in
   Blueprinter's `Project Setup`, `Import Game Assemblies` and `Import Game Assets` again from the
   new build before `Refresh Op References` and a rebuild, since a refresh alone reads the old
   import; and any file that pins game asset names, paths or ids (a `game-asset-references.json`, a
   patch manifest).
3. Recheck the game facts the mod relies on that the references mark with an older version, and
   rerun the mod's scenarios on the new build ([testing.md](testing.md)).
4. Then bump the labels from the check's value, run the check to green, and release.

## Publishing on GitHub

Publishing waits for the user's go
([working-with-the-user.md](working-with-the-user.md#publishing-waits-for-the-user)).

- Use numeric tags (`v0.1.0`) and GitHub's prerelease flag; drafts are skipped, prereleases are
  imported, and NOMM picks the numerically highest version. Keep releases prereleases until
  multiplayer is tested.
- Make the NOMM ZIP the first release asset. GitHub sorts asset names case-insensitively, and
  `gh release create` uploads in parallel (`SHA256SUMS.txt` once landed first). Upload to a draft,
  verify the asset digests, then publish.
- After publishing, read back the tag, visibility, prerelease flag, asset order and checksums, and
  download the install ZIP to hash it. An earlier visibility check can go stale while someone
  changes the repo.
- Use absolute links at the tag in a release body; links relative to `docs/release-notes/` break.
- Push, then use `--target main`, never a short SHA as the target. Use `--notes-file -`, since
  `--notes @-` sets the body to `@-`.
- A notes-only update keeps binaries, tags and checksums unchanged.

## NOMM and NOMNOM

- NOMM is the installer; NOMNOM (`KopterBuzz/NOMNOM`) is its catalog. A listing says nothing about
  multiplayer safety.
- NOMM's config lives in `%APPDATA%\NOMM\config.json` (5.4.0; older builds used
  `%APPDATA%\Nuclear Option Mod Manager\`). It lists any folder in `BepInEx/plugins`, installs
  declared dependencies, and checks local dependencies only for presence and enabled state, not
  version.
- NOMM's Add from File moves the picked file without extracting a ZIP. Import Modpack disables mods
  outside the imported list. Ship a manual install guide with exact paths, a load-log check, upgrade
  and uninstall steps; catalog merges can be slow.
- Test a catalog install before the listing merges, on a copy of the game, never the live install:
  serve the cached `%APPDATA%\NOMM\manifest.json` plus your entry from
  `python -m http.server --bind 127.0.0.1` and point NOMM's manifest and version URLs at it in its
  settings (the `fakeManifest` flag only generates dummy entries; serve a changed version file or
  the cache hides the entry). Restart NOMM after changing its game folder, or its Library still
  shows the old folder's mods. The first Install on a vanilla copy only installs BepInEx; click
  Install again for the mod. Restore the URLs and game folder through the GUI afterwards (NOMM
  rewrites its config on exit). NOMM offers no BepInEx uninstall. Verified on NOMM 5.4.0 with a
  Blueprinter aircraft mod.
- NOMNOM requires public unobfuscated source matching the binaries, a GitHub release, one mod per
  repository, a parseable version tag, and BepInEx 5.
- For the first listing, fork NOMNOM and add only `modManifests/<Id>.json` (filename equal to id) in
  a PR to `main`. Include the `gameVersion` the check printed for the build you tested, a real HTTPS
  download URL, a `sha256` digest (NOMM checks it at install even though catalog validation is off),
  and `"autoUpdateArtifacts": "True"` as a string. Don't edit the compiled catalog. That PR is the
  only one: the hourly updater imports every later release, so a version update gets no PR, not even
  to refresh the catalog description.
- After the listing merges, the hourly updater imports later releases from the first asset's URL and
  digest. If an update doesn't appear, check the updater run, the compiled catalog, the Pages deploy
  and NOMM's cache before touching the manifest.
- `extends` relocates a mod into its parent's `addons` folder; use it only for real add-ons.
- When renaming the repository, GitHub redirects old URLs, release downloads and open PRs.

## Release pass: the player's real path

Before a release, drive the player's path on the release candidate itself:

1. Install its package through NOMM into a clean copy of the game.
2. For each faction that can fly it, pick the aircraft in the real aircraft menu (preview, livery,
   requisition, Fly), and buy and spawn it at an airbase.
3. For AI, follow one aircraft of the type from supply through spawn and taxi to airborne.

A scripted spawn or a mission-placed unit does not count, and reinstalling an older published
archive does not stand in for the candidate's own install.

## Public docs

- Write public docs in the author's voice: what the mod does, why a player wants it, its limits.
  Keep one settings table and link to it. Docs describe the artifact, never the session that made
  it.
- Public docs carry what a player uses. The history of a decision, a test's result and a flaw the
  user accepted stay in the private log. List a known issue only when a player will meet it in
  normal play and wonder whether the install is broken, or when it changes how they fly. A changelog
  entry names a change the player can see.
- Disclose AI-made art, and credit adapted work. Keep redistributable sources for recorded or
  downloaded sounds with their provenance; a clip used for comparison is no licence to ship it.
- Update the progress log, milestone state and any doc whose counts or instructions a change makes
  false, in that same change. Give each merged batch its devlog entry when it merges.
- Run a writing review on every public doc edit, one-line fixes included.
- Before building release archives, run a docs gate: every capability and performance claim in the
  README, changelog and devlog names a test on a build made after the last mass, geometry or physics
  change; claims whose evidence is gone are removed; each merged batch has a devlog entry; the
  writing review has run.
- Before drafting release text, write down its channel and character limit (a Discord forum post:
  2,000 characters including links), its audience and the build it describes. Player notes name
  visible behaviour changes only; component architecture goes in the developer log. Write a
  paste-ready post only once the scope of its build is settled.
- State the conditions of every published speed or range; an advertised speed is not a test.

## Public repo hygiene

- Decide each fact's home before writing to a public repo or a public skill. Tracked files and
  commit messages carry only the mod and its reproducible build. Machine names, hardware, benchmarks
  from your own machines, local paths, accounts, agent workflow and incident notes go in gitignored
  local notes. Tools discover paths (Steam, `PATH`, a setting) instead of shipping one developer's
  layout.
- Before a commit, tag or push to a public repo, scan the whole tree, binary asset metadata (FBX
  scene and texture paths), history, commit messages, and author and committer identity for local
  paths, user and machine names, and internal tooling. Read the commit message as well as the diff.
- Keep the scanner's list of private terms in a gitignored file every worktree reads. Write public
  rules and scan code in terms of categories ("a user profile path", "a machine name"), never by
  spelling out the private values they guard.
- Test the scanner first on a planted path and on a clean image. Any match blocks the push. Report
  the patterns and the match count, never a bare "nothing found".
- Resolve Git LFS objects before scanning: a staged LFS file is a pointer. Byte scans skip PNG pixel
  data and can't see names painted into screenshots, so inspect public media by eye.
- Before publishing a screenshot or clip from a game run, check its start, middle, end and every
  transition for the "<name> joined the game" notice and other player identifiers, and say what you
  checked. The framework's `video` step records without screen-space UI.
- FBX files embed native scene and absolute texture paths. Write repo-relative paths or neutral
  identifiers into every committed record when it is generated, and resolve them against the repo
  root at use; scrubbing afterwards breaks hashes that depend on the record. Prove portability by
  rebuilding from another checkout.
- Ship nothing derived from stock meshes, extracted game assemblies or stock bundles
  ([content.md](content.md#toolchain)).
- Once a leak is pushed, a history rewrite does not remove GitHub objects still reachable by old
  commit SHA. After a privacy rewrite, list every published copy (blobs, messages, authors, taggers,
  release notes, generated records, the cleanup commit itself), replace embedded old commit ids from
  the rewrite map, request the old-SHA URLs to confirm they are gone (or ask GitHub Support to
  purge, or recreate the repository), and rerun the tests that depend on a baseline in a fresh clone
  before calling it clean.

## Commands

These are the scripts of a mod project started from another mod's ([Project shape](#project-shape)).
With none yet, `no-agentic smoke <build folder>` tests a build.

| Task | Command |
| --- | --- |
| Build and test | `pwsh ./build/Build.ps1` (`-GameDir '<game>'` if the Steam lookup fails) |
| Install when the game exits | `pwsh ./build/Build.ps1 -Install`, in the background |
| Unit tests | `dotnet run --project tests/<Mod>.Tests -c Release` |
| Package | `pwsh -NoProfile -File ./build/Release.ps1` (`-AllowDirty` for a local check) |

## Paths

| What | Where |
| --- | --- |
| Game code | `<game>/NuclearOption_Data/Managed/Assembly-CSharp.dll` |
| Input bindings | `<game>/NuclearOption_Data/resources.assets` (Rewired `InputManager`) |
| Plugin | `<game>/BepInEx/plugins/<Mod>/` (disabled: `BepInEx/disabledPlugins/<Mod>/`) |
| Settings | `<game>/BepInEx/config/<guid>.cfg` |
| Logs | `<game>/BepInEx/LogOutput.log`; `%USERPROFILE%/AppData/LocalLow/Shockfront/NuclearOption/Player.log` and `Player-prev.log` |
| PlayerPrefs | `HKCU\Software\Shockfront\NuclearOption` |
| NOMM config | `%APPDATA%\NOMM\config.json` (5.4.0) |
