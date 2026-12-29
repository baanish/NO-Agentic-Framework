# The game: reading it, launching it, its AI and its logs

Covers how to read the game's code and data, units and missions, launch flags, input, the game's AI,
weapons and sensors, logs, and diagnosing a failure. Read it before you state what any game type,
field or unit does, before you launch the game by hand, and whenever something fails.

"(0.34.2)" marks a fact read on that game version: recheck it after an update. "Reported" marks a
code reading or a worker's claim not yet seen in game, as "Inferred" does elsewhere in this skill.

## Reading the game

- Before stating that a game field, method, setting or default does or does not affect something,
  grep its readers and callers in the decompile ([setup.md](setup.md#decompile-the-game)) and cite
  `file:line`. Mark an uncited claim unverified.
- When a new hook or patch runs, log once that it ran on the real path before relying on it.
- When researching how a mechanic works (jamming, notching, capacitor, radar, countermeasures), read
  the game wiki first, then confirm in code ([setup.md](setup.md#where-to-find-docs)). The wiki
  gives names and roles, often no numbers.
- Before naming, keeping or deleting a game unit or weapon, look it up: the wiki for its role, the
  asset export's info asset for its key and numbers (the StratoLance R9 is `info_SAM_Radar2`: 50 km,
  from 500 m up to any height, 1,393 m/s). Write the `jsonKey` beside the name ([ids.md](ids.md)).
  Never report a unit as "apparently" something.
- Read the asset export with [scripts/export_query.py](../scripts/export_query.py)
  ([setup.md](setup.md#export-the-games-assets)), and a mod's `.nobp` with
  [scripts/nobp_manifest.py](../scripts/nobp_manifest.py). For what neither covers, read assets
  offline with UnityPy and TypeTreeGeneratorAPI. Runways, airbase names, aircraft parts, input
  bindings and HUD layout live in assets, not code. Rerun the dumps after a game update.
- Read logic from the decompile, never from AssetRipper's exported scripts: its Level 1 export holds
  method stubs with no bodies. Mono.Cecil through PowerShell `Add-Type` (BepInEx ships
  `BepInEx/core/Mono.Cecil.dll`) suits quick IL dumps.
- When a mod aircraft matters, extract its embedded `.nobp` resource from the DLL with Mono.Cecil
  and read it with UnityPy.
- Inspect the mission as well as stock assets. Built-in missions replace runway layouts and stack
  airbases with one name (Ignus free flight has three Feldspars).
- Trust an API only once you see it populated (0.34.2). `NetworkManagerNuclearOption.GamePlayers` is
  never filled; enumerate players through `UnitRegistry.playerLookup`.
- Check inherited fields (0.34.2). `PilotPlayerState.EnterState` never sets
  `PilotBaseState.aircraft`; use `PilotBaseState.pilot`, then `Pilot.aircraft`.
- Take identity from spawned units, not asset file names (0.34.2). Assets said `CI-22`, `FS-12`,
  `Trainer` while live `UnitDefinition.jsonKey` said `COIN`, `Fighter1`, `trainer`.
- When code finds an aircraft's parts or attached systems at runtime, use the aircraft's part list
  (`GetAllParts`, `partLookup`, or a filter on `UnitPart.parentUnit`), never the transform
  hierarchy, and log the count found. Complex physics unparents every non-root part, and engine
  objects move before a late search runs.
- When a HUD word names a part, check its type (0.34.2). The KR-67's "AIRBRAKE" is split flaps: a
  `ControlSurface` with `maxSplit > 0`.
- Treat a query-like helper as a writer until its code says otherwise. `Unit.LineOfSight` writes a
  cached hit field that aircraft physics also uses; an observer casts its own ray.
- Classify aircraft by capability, not one flag. The VL-49 Tarantula uses helicopter controls but
  has a `TiltWingController` and lands on runways.

## Units, missions and time

- Saved unit types and loadouts use `UnitDefinition.jsonKey` and `WeaponMount.jsonKey` in hardpoint
  order. Take keys from the loaded `Encyclopedia`, which includes content add-ons, never from
  display names.
- The game uses a floating origin. Measure and save with `GlobalPosition`; `transform.position` is
  scene-local and shifts when the origin moves.
- Registry ids restart when `UnitRegistry` clears, and an entry can outlive its unit. Forget stored
  unit ids on a new mission, and treat "in the registry" as "known", not "alive".
- `MissionManager` clears its static events when it is destroyed, and 0.35 made them `SafeEvent`s
  ([port-0.35.md](port-0.35.md#events)). Subscribe per mission (and per player aircraft), never once
  at plugin start.
- `MissionManager.RestartMission` reloads from disk, stops the host, reloads scenes and starts an
  offline single-player host. It is not an in-place reset, and it disconnects multiplayer clients.
- The game's own load sequence: wait for `MainMenu.Loaded`, `MissionSaveLoad.TryLoad`,
  `MissionManager.SetMission`, then start the host with the mission's `MapKey`.
- Mission JSON v6 delays spawns through `SpawnUnit` outcomes that reference a `UniqueName`. Older
  fields such as `spawnTiming` are silently ignored, and the unit spawns at mission start.
- Player-controlled slots fill by `playerControlledPriority`, highest first; the spawned aircraft
  sets the player's faction.
- A mission's initial speed is not a cruise command: the AI then flies its definition's cruise
  throttle. A saved mission cannot hold exact level flight.
- Put a mission's ground units on real terrain: a SAM placed over missing terrain fell through the
  map 5 s after start.
- `TimeScaleManager.Scale` is rewritten by pause, dialogue, mission end and restart. Single-player
  timers use scaled time; multiplayer uses `NetworkTime`.
- `OnTouchdown` also fires for wrecks and bounces, and the landing AI's roughly 10 degree rollout
  plus gear rebound can lift off again after it. To prove a landing, require a stop.
- `WeaponManager.OnStationFired` can fire on the local aircraft for another unit's station;
  `Unit.onRegisterMissile` on the launching unit is the reliable launch event.

## Launching the game

- An unattended offline launch is
  `NuclearOption.exe -autoHost -mission "<mission folder name>" -state SinglePlayer -socket Offline`.
  Without `-state` and `-socket`, `-autoHost` hosts a multiplayer game over UDP.
- `-mission` resolves a mission name or folder (`Missions/<Name>/<Name>.json`), not an arbitrary
  JSON path.
- `-autoConnect <address> [password]` joins after the menu loads and quits the process on any
  disconnect. A numeric address (a SteamID64) selects the Steam transport; a hostname or IP selects
  UDP. A password starting with `-` is dropped, and every argument is echoed into `Player.log`.
- `-logFile <path>` redirects `Player.log`. `-popupwindow` with `-screen-width` and `-screen-height`
  gives a borderless window, but saved resolution preferences can override the flags.
- `-limitframerate 60` caps the frame rate and `-limitframerate 1000` uncaps it; `-1` does not,
  since the parser takes it for another flag and keeps the 60 fps cap. Check
  `Application.targetFrameRate` and `vSyncCount` before measuring: a cap hides a mod's cost inside
  the frame budget ([performance.md](performance.md)).
- The game allows several instances and keeps simulating while minimized.
- Every copy and profile under one Windows user shares `HKCU\Software\Shockfront\NuclearOption`
  (PlayerPrefs) and `%USERPROFILE%\AppData\LocalLow\Shockfront\NuclearOption`. A separate game
  folder isolates neither; games the framework launches write a private copy of PlayerPrefs instead.
  Run tests through the framework, so there is nothing to restore. Never save this key with
  `reg export`: it stops without an error at the first value name over 255 characters, and Rewired's
  saved controller maps can have longer ones, so a restore loses every value after it. Copying value
  by value corrupts the values that are 8-byte `REG_DWORD` floats.
- `-ServerRemoteCommands` starts a loopback TCP command server pumped on the main thread. Its
  startup line always says port 7779, whatever port it bound.

## Input (Rewired)

- Discrete controls and the throttle are read in `Update`; stick controls and fly-by-wire run in the
  fixed step. `GameManager.flightControlsEnabled = false` skips the throttle method too.
- `GetAxisRaw` can't tell a button from an analog axis; both reach ±1.
  `Player.GetCurrentInputSources("<action>")` gives the controller and element type.
- Writing `ControlInputs` directly bypasses any mod that reads Rewired. To drive the input path
  itself, hold a button on a `CustomController` mapped to the action.
- Rewired keeps feeding physical keyboard and joystick input to an unfocused or minimized game. A
  synthetic `CustomController` hold is dropped while `ignoreInputWhenAppNotInFocus` is set.
- Escape reaches the pause menu through Unity Input, outside Rewired, and BepInEx `KeyboardShortcut`
  hotkeys bypass Rewired maps. Disabling maps stops neither, nor a left-drag pan of the full map
  from 0.35.4 ([ui.md](ui.md#input-for-ui)).
- On Windows the player picks Rewired's input source in the Controls settings: DirectInput (the
  default), Raw Input or, from 0.35.4, SDL2. `-directinput`, `-rawinput` and `-sdl2` pick it at
  launch and save the choice. Inferred: a joystick may show other hardware ids or axis order under
  SDL2, so test a mod that matches devices.
- A synthetic hold appears from the next frame and releases the frame after it ends. Two taps need a
  gap, or they merge into one hold.
- Desktop automation sends key taps, while Rewired samples held state across frames. A detent or any
  held-input check needs a real continuous hold.

## Game AI

- An airborne aircraft with a faction starts combat AI; a factionless one is an inert target.
  Aircraft ignore the waypoint orders [ground vehicles](ground-vehicles.md#roads-and-firing-spots)
  and [ships](ships.md#orders-and-speed) take.
- The combat AI's real target is its `currentTarget`. `Pilot.GetPrimaryTarget` stays null because
  nothing calls `SetPrimaryTarget`.
- Give a combat AI under test a target and a usable runway: with no target for 15 s it heads home,
  possibly still heavy, and a landing AI with no suitable runway ejects.
- A player pilot has no AI decision ticks running. Handing it to the AI means starting the ticks and
  constructing fresh states, since `PilotPlayerState.LeaveState` clears `CombatHUD.aircraft` and
  drops the missile-warning subscription.
- AI written for the host assumes server state. On a client the taxi graph is never built, airbase
  usage registration calls a server RPC, and combat targeting reads a missing threat tracker.
- `AircraftParameters.StandardLoadouts` serve the AI and the mission editor only: an HQ deploy picks
  one evenly among the enabled ones its restrictions allow, and the editor uses one as a placed
  unit's default. Players fit each hardpoint themselves, so adding a preset changes AI loadout odds
  and nothing a player sees.
- Spawn AI aircraft from hangars through the HQ's supply. An AI aircraft stuck taxiing for about 47
  s ejects and is removed, and its airframe goes back to supply; mission-placed aircraft parked off
  the taxi network hit this (0.34.2; seen in sortie logs, the timeout's code not read).
- AI taxiing fast can strike the apron while rolled. Inferred: a mod-side taxi cap of 8 m/s took one
  mod jet from 0 of 10 to 8 of 9 airborne.
- The landing AI decides its final turn on a 2 s tick. The combat AI flies roughly (9 G turns, near
  stalls); keep a mod's checks off its flying quality.

## Weapons and sensors (0.34.2)

- No stock unit carries chaff: the game has a `ChaffEjector` class that no stock prefab uses, and
  the framework's `act chaff=` drives one only when a mod mounts it. IR countermeasures are flares;
  radar countermeasures are jammers. Built-in aircraft jammers share one strength (8); the CI-22
  Cricket has none.
- The MMR-S3 is infrared-guided, not radar. Stock MMR-S3 and Scythe kill cruise missiles once
  something tracks them, so intercepting them is a detection problem.
- Every missile starts at 100 HP; damage is `(damage - armor) / tolerance`. Raise armor or tolerance
  for durability, not HP. Spawn and repair also reset aircraft part HP to 100 (reported), so tune
  part durability through armour and tolerance too.
- Missile speed is physics, not a cap: launch speed, thrust, fuel, drag and altitude decide it. A
  laser-guided weapon's listed maximum speed must match its real top speed, since guidance leads the
  target with that field.
- Look-down clutter and target RCS limit acquisition; a seeker's `maxRange` isn't its lock range.
- Radar power draws down the capacitor and does not change detection range; a radar cone of 20
  degrees is a half-angle (code reading). An aircraft with several radars has each one scan and add
  tracks, while only the primary shows on the HUD (reported).
- Internal bay mounts add zero drag and RCS. External racks add both, and an empty rack keeps its
  penalty. A loadout choice can change both mirrored racks.
- A spawned missile needs a target track in its faction HQ and its Rigidbody pose copied from the
  spawned transform; without them it jumps to the floating origin or loses radar guidance after
  about 0.6 s.
- A missile warning needs a faction, a seeker set to warn, range under 5,000 m and line of sight.
  Combat AI edits the player's `knownMissiles` while evading.
- Optical detection settings are not spotting ranges; visibility and terrain decide.
  `MissileSeeker.Seek` is virtual, and the missile takes its seeker from its prefab, so custom
  guidance is a seeker subclass.

## Logs and diagnosis

- `BepInEx/LogOutput.log` covers the mod; Unity's `Player.log` and `Player-prev.log` live in
  `%USERPROFILE%/AppData/LocalLow/Shockfront/NuclearOption/`. Under Proton (Linux, a Steam Deck)
  they are in the game's prefix:
  `<library>/steamapps/compatdata/2168680/pfx/drive_c/users/steamuser/AppData/LocalLow/Shockfront/NuclearOption/`,
  where `<library>` is the Steam library that holds the game (`~/.local/share/Steam` by default).
  The next launch overwrites both, so copy them, with SHA-256, first.
- `LogOutput.log` carries Unity's output only with `WriteUnityLog` on.
- Useful markers: `Loaded Mission`, `MissionManager StartMission`,
  `NetworkMission Unloaded -> Running`, `FinishGame`, `Application_quitting`.
- Blueprinter rewrites `Application.version` (for example
  `0.34.1_com.nikkorap.blueprinter-v2.0.1_NOBUNDLES`), and `Application.version` has lagged the
  menu label (0.34.1 against 0.34.2, 0.35 against 0.35.3); in 0.35.4 both read 0.35.4. Identify a
  game build by its Steam build id, and read the game version a label names with
  `no-agentic game-version`, which reads both from the game's files and refuses when they disagree
  ([release.md](release.md#the-game-version-a-release-names)).
- When something fails, read `LogOutput.log` before guessing. One `Disabled after an error` line
  located a "worked once, never again" bug.
- When a failure's cause is not yet shown, write the suspected cause as a hypothesis with the
  observation that would refute it, and run that check before changing code or naming the cause.
- Before a second parameter change, log the deciding quantities on the failing case and on a stock
  or known-good case, and change only the first difference.
- Log every transition of a state machine before theorising about it.
- Reproduce a review finding or a visual defect in game before fixing it. After one failed patch,
  rebuild the construction instead of patching again.
- Before theorising about a failure, search these references for the symptom's own words. A cause is
  often written down under another topic.
- When a mod of the same kind works (a published aircraft, the stock donor), compare yours with it
  before a second fix: the build manifest (`python scripts/nobp_manifest.py diff <yours> <theirs>`:
  assets shipped, patches by type, operations, addressables), `no-agentic call catalog` for both,
  and both flown through the same scenario. Change only the first difference.

## Game types and APIs (0.34.2)

| Need | Where |
| --- | --- |
| Local aircraft | `SceneSingleton<CombatHUD>.i.aircraft` |
| Local throttle | `PilotPlayerState.PlayerThrottleAxis1Controls()`: `ControlInputs.throttle`, `simulatedThrottle` |
| Throttle input source | `Rewired.Player.GetCurrentInputSources("Throttle")` |
| Helicopter | `GetControlsFilter() is HeloControlsFilter` and no `TiltWingController` |
| Airbases | `DynamicMap.HQ.GetAirbases()`; all of them: `FactionRegistry.airbaseLookup` |
| Map coordinates | world `(x, z)` times `DynamicMap.mapDisplayFactor`; sizes times `1 / mapImage.localScale.x` |
| Map refresh | `SceneSingleton<DynamicMap>.i.onMapChanged` (static before 0.35): 10 Hz, plus every frame while panning or zooming |
| Full map open | `DynamicMap.mapMaximized` |
| Known positions | `FactionHQ.TryGetKnownPosition`, `FactionHQ.IsTargetBeingTracked` |
| Incoming missiles | `aircraft.GetMissileWarningSystem().knownMissiles` |
| Players | `UnitRegistry.playerLookup`, `Player.HQ`, `GameManager.gameState` |
| Player names | `Player.TryGetNameFromSteam(CSteamID, out string)` |
| Aircraft catalog | `Encyclopedia.aircraft` (mod aircraft included) |
