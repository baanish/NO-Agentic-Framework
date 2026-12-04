# Patching the game

Covers Harmony patches and hooks, keeping per-frame cost flat, working beside other mods, and
throttle and control hooks. Read it before you write or change a patch, a per-frame hook, or
anything that writes flight controls.

## Additive UI versus behavioural patches

- **Additive UI** reads game state and draws objects the mod owns: overlays, cloned HUD elements,
  meshes. It never changes a game method. It may still take input (a click catcher, suspended input
  maps) and must give that input back.
- **Behavioural patches** are Harmony prefixes or postfixes that change what a game method (or
  another mod's method) does: the local throttle, resolved player names.

- Prefer additive overlays, and keep behavioural changes to the minimum the feature needs. Additive
  doesn't guarantee isolation: an overlay can still read hidden state or take input.
- Fail safely at entry points and restore owned state: catch, log, remove your UI, give back input
  maps, cursor flags and the pause key, unpatch, then stop. These callbacks run inside the game's
  update, where an uncaught throw repeats every frame.
- Restore input even when the mod may not run another frame: wait for the release in a coroutine on
  BepInEx's `ThreadingHelper`.
- Record UI events and act on them in the guarded update (additive). A throw inside Unity's event
  system bypasses the guard.
- Make each reflected member optional. `AccessTools.DeclaredField` returns null when a member is
  missing: log one warning and switch off only that feature, never half of it. A target renamed by a
  game update then disables one feature, not the plugin.
- Confirm a patch installed from a startup log line in the real game. Offline reflection and prefix
  tests don't prove the patch installs under the game's Mono, and Harmony's `AccessTools`
  initializer fails under PowerShell's CoreCLR.
- Use Unity's own null checks on Unity objects: compare with `==` or test the object as a bool. `??`
  and `?.` test the C# reference, so a destroyed object reads as present; `locked ?? designated`
  kept a dead guidance target, logged 111 errors and skipped the missile's steering, aerodynamics
  and collision checks.

## Hooks

- Harmony patches are process-wide. When a player hosts, the client and the server share that
  process, so a behavioural patch also runs server code paths. Locality comes from checks inside the
  patch.
- Hook the local pilot, not every component. `PilotPlayerState` (`PlayerThrottleAxis1Controls()`,
  `PlayerControls()`, `LeaveState()`) runs only for the local pilot (0.34.2); a nozzle hook filtered
  to the local aircraft made up to 14,400 rejected calls a second with 60 AB-4s in a mission.
- Discover nothing inside a hot hook: no `FindObjectsOfType`, no reflection, no log line. Discover
  at seat entry instead, retrying up to 12 times 0.25 s apart (tuned), since parts load late.
- Return from a global or per-frame hook before any scene search, allocation or stack trace when the
  mod has nothing to do. A prefix runs before the method's own early return:
  `FloatingOrigin.OriginShift` is called every rendered frame with its shift test inside, so a
  search in its prefix cost every frame (5.68 ms, fixed to 0.008 ms).
- Ship diagnostics off, and gate them before they collect anything, not only before they print. Skip
  visual-only per-frame work for aircraft that are not drawn. When a change adds or changes
  per-frame work, profile a populated stock mission with zero mod aircraft and with several
  ([performance.md](performance.md)).
- Hook where callers converge. `Player.TryGetNameFromSteam(CSteamID, out string)` (0.34.2) serves 24
  display-name callers and keeps the game's formatting; it runs before name sanitizing, caching and
  tag formatting.
- When a clone hangs under a game object, check it every frame. A shoot-down destroyed `CombatHUD`
  and the cloned arrows with it; rebuild when the HUD changes or the first clone is gone.
- Never call `AirbaseOverlay`'s landing methods (`CmdRegisterUsage`, `GetTakeoffRunway`) from
  additive UI. They send network commands and change runway usage.

## Working beside other mods

- Use a prefix or postfix on the narrowest method; never replace or rewrite a vanilla method when
  one will do. Other mods patch the same methods and match on the vanilla body. When a transpiler is
  the only way, change only the instructions the feature needs, never a copied method with one call
  altered.
- Install a diagnostic patch only while its feature switch is on; never install it always and check
  the switch inside it. A transpiler on `BulletSim.Bullet.TrajectoryTrace` for an off-by-default hit
  log, installed always, rewrote every bullet's trace and stopped another mod's transpiler on that
  method from applying.
- Before declaring a mod absent, look for installed and disabled copies: `BepInEx/plugins`, NOMM's
  `BepInEx/disabledPlugins`, and `Chainloader.PluginInfos`.
- Stay postfix-only at `Priority.Last` where another mod's prefix returns `false` (PauelsRandomFixes
  on the throttle step). A prefix there is silently skipped.
- Yield generically: list the method's Harmony patches at seat entry, and step aside on frames
  another patch publishes a value unlike the game's own. This covers NOAutopilot and Auto Hover
  without per-mod cases.
- Patch another mod, never the game, only by name: `[BepInDependency(guid, SoftDependency)]`, look
  it up in `Chainloader.PluginInfos`, take the type from its assembly, then `AccessTools.Method`. If
  it's absent or changed, log one line and patch nothing. A throw in the prefix falls through to the
  original.
- Ship the license notice for adapted code in every package (`THIRD_PARTY_NOTICES.txt`); MIT asks
  for the notice to travel with copies. Read an unlicensed mod's output files if you need them;
  never copy its code (NOBlackBox has no license).
- When a server or a feature feels slow, compare all mods, one mod, and none before blaming yours.
  Vanilla was equally slow on one server.

## Flight controls and other control mods

- When the mod writes flight controls, test it with the widely used mods that share that path (an
  autopilot mod) engaged, disengaged, re-engaged and absent, logging control inputs, and measure the
  settled attitude oscillation at cruise, not only engagement.
- NO-Autopilot (5.6.0) reads pitch input above 0.01 as a pilot override. A mod that writes pitch
  must yield while that autopilot or its ground-collision avoidance is engaged.
- To ship an NO-Autopilot profile for your aircraft, write
  `BepInEx/config/NOAutopilot/Profiles/<aircraft>.json` only when that mod loaded and no file exists
  there.

## Aircraft and throttle

- Allowlist presets by `UnitDefinition.jsonKey`, matched to live parts at seat entry, and leave
  unknown aircraft vanilla.
- Park a synced throttle `0.0001` inside a boundary and pin the private `simulatedThrottle` with it.
  Throttle travels as float16, where `0.000001` is subnormal and may round to zero.
- Component airbrakes open only at exactly `0`, and afterburner output is zero below the nozzle's
  `throttleStart` (0.34.2). A HUD MIL boundary can sit below the nozzle start (the F-22E: HUD MIL at
  `0.90`, nozzles from `0.95`).
- Detect the player's input source instead of assuming their settings.
  `PlayerSettings.throttleUseRelative` defaults to false and "reset controls" clears it.
- Derive throttle behaviour from the installed vanilla step, deadzones and accumulator. Replacing
  the vanilla step with a computed `deltaTime` step changed throttle feel even at 1x sensitivity.
- Characterize sustained low frame rates separately from single hitches. A hold timer that restarts
  on a slow frame never releases at a steady 5 FPS.
