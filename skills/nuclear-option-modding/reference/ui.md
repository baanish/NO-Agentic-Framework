# UI, map, HUD and settings

Covers cloning the game's UI, map and HUD layout, drawing text and shapes, UI frame cost, fair play,
Configuration Manager settings, migrations, runways and UI input. Read it before you build or change
anything the player sees on screen or in the settings menu.

## Show a change the user must judge by eye

- A change the user must judge by eye (how a setting looks in the F1 Configuration Manager menu, a
  HUD label, the map or other in-game UI, a cockpit display's layout or brightness) ships with
  in-game screenshots of each changed state, taken with NO-Agentic-Framework
  ([testing.md](testing.md#check-what-the-player-sees)). A change with nothing to look at, such as
  engine performance numbers or logic, needs none.
- Take the screenshots when you judge the change ready for human review, not after every push.
- Set each shot up frozen: a `freeze` step before the menu, camera or cursor setup, the
  `screenshot`, then `unfreeze`. Otherwise the aircraft moves between setup and shot.
- Show them to the user before you call the PR merge-ready. A change the user must judge by eye
  isn't done until the user has seen it.

## Cloning the game's UI

All additive.

- Do `Object.Instantiate` the game's own element: `AirbaseOverlay.airbaseLabel` (private, by
  reflection), `CombatHUD.targetArrow`, `ThrottleGauge.throttleLabel` under
  `FlightHud.GetHUDCenter()`. Clones inherit canvas, font, and visibility. Destroy an arrow clone's
  children, or one shows the target's name.
- Do find hidden objects with `Resources.FindObjectsOfTypeAll<T>()`. `AirbaseOverlay` is inactive at
  spawn, and the HUD exists only after entering flight.
- Don't use TextMeshPro's default font (too big, too bold). Borrow a HUD label's font, material, and
  weight together.
- Don't place copies of `DynamicMap.mapWaypoint` on a masked map (0.34.2). The prefab has maskable
  off, so copies drew past the minimap over the cockpit; draw its sprite into your own maskable
  mesh.
- Don't trust the game's target-arrow placement behind the camera: it points the wrong way. Test
  front, behind-left, behind-right, and several targets at once.
- Expect leaving pilot state, death, and respawn to destroy HUD objects. Clear owned references and
  rebuild; never leave the mod disabled after a stale-object exception.

## Map and HUD layout

- Do parent map layers under `DynamicMap.iconLayer`; pan, zoom, and minimap rotation come free. The
  full map and the minimap are one `DynamicMap`.
- Do put UI outside the map under `MaximizedMapCanvas`, re-parented whenever the game moves the map.
  The map's `RectMask2D` clips its children, and that canvas sorts above `GameplayUICanvas`.
- Do lay out in 1920x1080 design pixels. The map and HUD canvases scale with screen height, so boxes
  keep their place at 16:9, 21:9, and 5:4. Convert screenshot pixels to canvas units before deriving
  a zoom threshold from them.
- Do keep clear of `VirtualMFD` (0.34.2): the readouts above the map, the MFD button columns, and
  the mission clock (`VirtualMFD.missionTime` in `clockPanel`), which replaces the readouts while
  there's no aircraft.
- When something overlaps your UI, check whether it's stock before fixing it.
- Do mock UI over a real game screenshot, in every state, before building it, and check the built
  geometry against the mock with a script. Keep a rerunnable dump of the stock HUD rectangles.
- Do put a feature's controls and current state where the player uses the feature, not only in
  Configuration Manager. Cut UI copy to words that do work.

## Text and shapes

- Don't rely on hard edges or Unity's `Outline` on rotated shapes; the map canvas has no
  anti-aliasing, so edges stair-step. Use meshes with edges faded over about 1 screen pixel.
- Don't use TMP's SDF outline or underlay with the HUD font. A thin one eats the glyphs; a wide one
  draws each glyph's quad as a box.
- Expect low opacities to read bright (linear color space, inferred). Tune in game; the airbase
  boundary settled at 1% fill, 10% edge (tuned).
- Draw thin lines flat with a 1 px anti-aliased edge; a fill-to-rim fade reads as a bevel. Test
  contrast over busy map art, not a clean field.
- Use the game's visual language for defaults (its green, not a new colour).

## Unity UI performance

- Do cut how often work runs before threading it. Unity meshes, text, canvases, and transforms are
  main-thread only. Thread pure maths only if it still costs over about 0.3 ms a frame (inferred
  threshold).
- When the mod's graphics share the game's map canvas, check re-batching. Unity re-batches a whole
  canvas when any graphic in it changes, and the game moves its icons every frame. Nested canvases
  per layer stopped static layers re-batching with the icons.
- Don't write transforms every frame. Unity counts every write as a change, even to the same value.
  Skip same-value writes; turn labels upright after 1 degree of turn and re-layout every 5 (tuned).
- Don't leave empty graphics enabled. `RectMask2D.PerformClipping` culls every enabled graphic under
  it every frame.
- Don't build a text rim from TextMeshPro copies (8 copies are 9 objects, each culled every frame).
  Build one mesh holding the face's glyph quads 8 times, copied from `textInfo` after
  `ForceMeshUpdate`.
- Do batch small graphics into one mesh: route markers (99 `Image`s to one), label plates and
  leaders, plated text.
- Do zoom by scaling a parent container. TMP bakes world scale into each glyph's SDF scale;
  retypeset only past 1% drift (tuned).
- Do redraw on change only: static shapes on edit or zoom, live shapes on the 10 Hz map refresh,
  layout when a label changes or the map rests for 0.1 s (tuned).
- Don't reorder siblings every refresh; each move re-sorts the canvas. Move a layer only when it's
  out of place.
- Do skip unseen work, fit a mesh graphic's rect around its geometry (`RectMask2D` culls by rect),
  and never project points behind the camera with `Camera.WorldToScreenPoint` (it mirrors them).
  Work in camera space and clip against the near plane.
- Don't allocate in per-frame draw paths. Cache strings and cap shapes, points, and undo steps.
- Measure UI cost as whole frames ([performance.md](performance.md)).

## Fair play: what a mod may show

- Do read other units through `FactionHQ.TryGetKnownPosition`, live while
  `FactionHQ.IsTargetBeingTracked`. Never read a unit's transform. With no faction (`DynamicMap.HQ`
  null, spectating), the map shows every unit, so the mod may too.
- Do freeze anything on a unit when its track goes stale, altitude included, and label it lost. A
  track stays live for 4 s after `TrackingInfo.lastSpottedTime` (0.34.2); then `GetPosition` returns
  `lastKnownPosition`.
- Audit derived geometry too. Ground height from the first ray hit put a label on a hidden ship's
  deck; ray down from 10 km skipping units and triggers. `knownMissiles` membership doesn't prove
  the missile's current position is known.
- Do point missile indicators at the game's HUD marker (`CombatHUD.TryGetMarker`): on the missile
  while current, at the known position at half alpha once outdated, nothing without a marker.
- Do let clicks pick only units with an active `UnitMapIcon` in `DynamicMap.mapIcons`, and name only
  your side's airbases by default.
- Do gate competitive aids off in PvP by default. PvP means
  `GameManager.gameState == GameState.Multiplayer` and any other `Player` in
  `UnitRegistry.playerLookup` has a `Player.HQ` unlike yours, null (not yet picked) included.
  Unknown counts as PvP. An override stays off by default and warns that others should agree.
- Do show a gate's state on its settings row. Arrows hidden by the PvP gate looked like a broken
  "Allow in PvP" setting; an empty match isn't PvP.
- Do keep a table in `docs/DESIGN.md` (shows, reads, fair because) and audit every read against it
  before release. One audit found three leaks.

## Settings and Configuration Manager

- BepInEx keeps saved values over new defaults. On your own development install, delete the changed
  key from `BepInEx/config/<guid>.cfg` after the game closes, and verify the effective value on
  every test machine. Players' settings get migrated, and release notes say when a changed default
  matters.
- Do copy `ConfigurationManagerAttributes` into the mod; Configuration Manager finds it by class
  name. Don't list Configuration Manager as a NOMM dependency, since NOMM installs declared
  dependencies. Catch exceptions at `OnGUI` boundaries.
- Do count `Order` down in one `Bind` helper. Configuration Manager 18.4.1 lists sections in the
  order first bound and sorts settings by descending `Order`. Name sections `Group / Feature`; there
  are no nested sections.
- Don't mark settings players need as `IsAdvanced`; players couldn't find hidden tool keys. Advanced
  is for tuning knobs.
- Do use ranges and enums for sliders and dropdowns. A 0 to 1 range shows as a percentage with no
  text box unless `ShowRangeAsPercent = false`.
- Do use `CustomDrawer` for buttons, status lines, and long lists: an eight-row
  `GUILayout.BeginScrollView` with search. Servers reach 100 players.
- Do make the release build refuse debug defaults set to `true`.
- When a setting uses a sentinel value (such as `-1` for "the shipped value"), say so in the
  setting's description and show the real default beside it.

## Settings migration and renames

- Do move saved values before binding. BepInEx keeps a value only under its exact section and key;
  unclaimed ones sit in `ConfigFile.OrphanedEntries` and are written back on save. Read the file
  before the first `Bind`, since binding writes it. Test on a real old `.cfg`.
- Do copy settings across a GUID rename only while the new file holds nothing. An unreadable old
  file once cleared saved values.
- Don't infer a migration from values; rewriting keys that matched old defaults undid a deliberate
  choice every start. Key off old sections, keys, or files.
- Do settle the GUID before the first release. A rename touches GUID, DLL, config filename, package
  paths, NOMM id, repository links, and docs, and orphans every player's config.
- Do switch off a leftover old install: soft-depend on its GUID, find it in
  `Chainloader.PluginInfos`, destroy its component, and log the folder to delete. Test fresh
  install, upgrade, and leftover-folder cases.
- When splitting a feature into its own mod, move its settings, tests, notices, docs, and packaging
  with it, and install the new mod only once the old one stops drawing the feature.

## Local files a mod owns

- Keep the last valid document across a malformed reload or a mid-session deletion; never overwrite
  a malformed file automatically; save atomically.
- Treat file watching as best-effort, keep a manual reload, and report watcher failures without
  breaking `Update`.

## Runways, airbases, and carriers

- Don't pick a runway end from heading or traffic-pattern guesses (failed four times). Use the
  nearest runway measured to the strip, and its end nearer the pilot.
- Don't use the runway `name` field; missions set it. Use the heading number as
  `Airbase.Runway.GetName` computes it, plus a table of confirmed painted mismatches.
- Do skip carriers (`Airbase.AttachedAirbase`) and runways without `Landing`. Label each
  `SavedAirbase.DisplayName` once, falling back to `UniqueName`.
- For a landing zone, use `Airbase.GetRadius()` around `Airbase.center` (0.34.2), the capture range
  `FactionHQ.AnyNearAirbase` uses; the sortie completes below 5 m radar altitude and 2.5 m/s.

## Input for UI

- Do take map left-clicks with a transparent catcher instead of a patch (0.34.2). Only
  `MapIcon.OnPointerClick` handles them; `DynamicMap.SelectFromMap` runs on Rewired "Select", bound
  to Enter.
- Do switch off the player's Rewired maps while you own a device, as `ChatBox` does, and re-enable
  only the maps you switched off. Switch them off again each frame while a button is held, since
  closing chat re-enables every map.
- Do hold the full map still yourself while your tool takes a left drag (0.35.4). The game pans from
  the Input System's `Pointer.current` once a drag that starts on the map passes 10 pixels, whatever
  Rewired's maps are set to. Clear the private `DynamicMap.isPointerDown` in each `LateUpdate` until
  the button is up.
- Do restore input only after the key or button is released; Rewired reads a held key as a new
  press. Take the keyboard in the same frame the click starts typing.
- Do mirror chat while typing: `GameplayUI.AllowPauseKeybind = false` and `CursorFlags.Chat` set.
  Gate hotkeys off in chat, the game menu, or a text field (`InputFieldChecker.InsideInputField`).
- Do check the default bindings in `resources.assets` before picking keys. At 0.34.2 the number row,
  H, and Y are unbound in flight. Of the function keys the defaults bind F2 to F4 (debug) and F9 and
  F10 (vote kick yes and no). `KeyboardShortcut.IsDown` ignores keys pressed with Shift or Ctrl
  held.
- Do define precedence with other mods' input explicitly (for map right-click: stock unit orders
  first, the mod while its menu is open, NOAutopilot otherwise) and test both open and closed
  transitions.
