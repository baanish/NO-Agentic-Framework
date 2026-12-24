# Moving a mod from 0.34 to 0.35

Covers what changed between game 0.34.6 and 0.35.4 that breaks a mod, and what replaces it. Read it
before you update a mod last built for 0.34, and when an old mod throws `MissingMethodException`,
`MissingFieldException` or `TypeLoadException`. On this page, the changes marked
"(0.35.4)" are the ones new since 0.35.3.

Read from a comparison of the decompiles (Steam builds 26327221, 27560655 and 27635720). Citations
are 0.35.4. It lists what mods are known or likely to use, not every change: search your own
patches' targets in the new decompile too.

## Order of work

1. Decompile the installed game again ([setup.md](setup.md#decompile-the-game)) and rebuild against
   its DLLs. The compiler finds changed members you call directly.
2. Look up every member you name as a string (`AccessTools`, `Traverse`, `HarmonyPatch`). The
   compiler can't see those.
3. For a `.nobp`, rebuild in Unity 6000.3.28f1 with Blueprinter Editor 0.2.0. Start a new project
   from its template and move the mod over with `Export Source ZIP` and `Import Source ZIP`, as
   Blueprinter's guide advises. Rebuild even when nothing else changed: a Unity 2022 build writes
   type names Unity 6 has replaced, such as `PhysicMaterial`, and Blueprinter finds no stock asset
   under them (code reading).
4. Load it on the new game and read `Player.log`, not only `LogOutput.log`
   ([game.md](game.md#logs-and-diagnosis)).
5. Prove each feature by what it does in game. Some changes below keep the method name and change
   the behaviour, and those log nothing.

## Unity 6

- `PhysicMaterial` is now `PhysicsMaterial`, and the old name is a compile error.
- `Rigidbody.velocity`, `drag` and `angularDrag` still work with an obsolete warning, which fails a
  build that treats warnings as errors. Use `linearVelocity`, `linearDamping` and `angularDamping`.
- An `AudioSource`'s clip is serialized as `m_Resource`. Blueprinter Editor 0.2.0 maps it. In a
  bundle built in Unity 6 with an older one, the loader logs `[PatchRunner] ... Could not set`, and
  the stock sounds are silent.

## Events

Most static game events became `SafeEvent` fields, so `+=` no longer compiles and an old DLL throws
`MissingMethodException` for `add_<event>`. Use `AddListener(owner, callback)` and
`RemoveListener(owner)`. One owner can add one callback: a second `AddListener` with the same owner
logs an error and is ignored (`NuclearOption/SafeEvent.cs:36-62`).

| Event | 0.35 |
| --- | --- |
| `CombatHUD.onSetAircraft`, `onSetTurretAuto` | static `SafeEvent` |
| `CameraStateManager.onFollowingUnitSet` | static `SafeEvent` |
| `MissionManager.onMissionLoad`, `onObjectiveStarted`, `onObjectiveComplete` | static `SafeEvent` |
| `DynamicMap.onShowTypesChanged` | static `SafeEvent` |
| `PlayerSettings.OnApplyOptions`, `ThemeManager.ThemeGroupChanged`, `MissionSaveLoad.AfterSave` | static `SafeEvent` |
| `DynamicMap.onMapChanged` | a normal event on the instance: `SceneSingleton<DynamicMap>.i.onMapChanged += ...`, again for each new map |
| `UnitPart.onParentDetached`, `onPartDetached` | gone; `UnitPart.OnDetach` covers both, with the difference below |

`OnDetach` fires like the old `onParentDetached`: when the part breaks off itself and when it goes
with a parent. For `onPartDetached`, which meant the part's own break, check `Broken` in the part's
protected `attachInfo`. In simple physics a part that goes with its parent then breaks too, so
`OnDetach` fires twice: handle the first and ignore the rest (`UnitPart.cs:228-233,403-417`,
`AeroPart.cs:317-324`).

## Types and members

| 0.34.6 | 0.35.4 |
| --- | --- |
| `Loadout.weapons`, a list of `WeaponMount` | `Loadout.mounts`, a list of `Loadout.Mount` structs. Change an entry by writing a whole new struct back to the list. |
| `AircraftParameters.loadouts` | `DefaultPlayerLoadout`, one loadout |
| `HardpointSet.weaponMount` | `HardpointSet.mount`, a `Loadout.Mount` |
| `Hardpoint.SpawnMount(Aircraft, WeaponMount)` | `SpawnMount(Aircraft, Loadout.Mount, HardpointSet)` |
| `MountedCargo` | gone; see `UnitCargo`, `MountedUnit` and `CargoLoad` |
| `IDamageable.Detach` | `Break` |
| `IEngine.SetInteriorSounds` | `SetCockpitSounds` |
| `Turbojet.turbineAudio`, `turbineMaxPitch` | `turbineSpoolAudio` and `turbineIntakeAudio`, with a base pitch, a pitch range and a volume |
| `JetNozzle` thrust sound fields | an afterburner `source` and a `distantSource`, with interior and exterior clips |
| `NightVision.nightVisActive` | gone |
| `ControlsFilter`'s `AoALimiter` | gone; `alphaLimiter` in the fly-by-wire settings remains |
| `Unit.RpcSyncAmmoCount(byte, int)`, the station's total | `RpcSyncAmmoCount(byte, Span<int>)`, one count for each weapon in the station; its `UserCode_` and `Skeleton_` methods end in `_624105824` (0.35.4). To sync a station, call `Unit.SendRpcSyncAmmoCount(int stationIndex)` on the server (`Unit.cs:1312-1331`). |
| `DynamicMap.clickTime` | gone; `isPointerDown` and `isDragging`, both private (0.35.4) |

Build a mount with `new Loadout.Mount(weaponMount)`, or `Loadout.Mount.FromWeaponMountSafe` when it
may be null or cargo. The one-argument constructor logs an error for cargo
(`NuclearOption.SavedMission/Loadout.cs:20-58`). A hardpoint set may offer one cargo option at most
(`HardpointSet.cs:39-53`).

## Behaviour that changed under the same name

- **Parts that touch can wear each other down.** A part with an `impactDamage` threshold now takes
  damage from its own sudden change of speed each time it starts touching a collider with a
  *different* physics material (`AeroPart.cs:179-194`). 0.34.6 used the force of the hit and ignored
  materials. Put the stock `Metal` material on every hull collider, as 509 of the 518 enabled
  colliders on stock aircraft parts have. One jet with a bare fuselage collider against a `Metal`
  one lost health in level flight.
- **AI aircraft use both physics modes.** See
  [aircraft-damage.md](aircraft-damage.md#which-physics-mode-an-aircraft-is-in). A part without
  joints can now break, and its lift acts at the part instead of the aircraft's centre.
- **A joint with many solver iterations is now a hinge.** With `solverIterations` of 20 or more on a
  part's joint, the game makes a sprung `HingeJoint` that flexes, at 100 times the authored break
  force. 0.34.6 always made a fixed joint at 10 times. See
  [aircraft-damage.md](aircraft-damage.md#how-damage-and-joints-work-0353).
- **A part whose joint broke comes off only when it has moved and turned**: more than 0.5 m from its
  attached position, with its forward axis more than 10 degrees off its parent's
  (`AeroPart.cs:266-281`). 0.34.6 asked for the distance alone.
- **Tac screens boot.** `BootHandler` plays a `BootSequence` in the cockpit after a ground start. A
  copied tac screen whose `bootSequence` is null throws in `Start` after it has hidden the displays,
  and they stay blank. Point it at the stock `BootSequence` named `Default`, or at your own
  (`BootHandler.cs:71-96`).
- **A left drag pans the full map from the Input System's pointer (0.35.4)**, not from
  `Input.GetMouseButton` and Rewired axes. Blocking either one no longer holds the map still, and
  nothing logs it ([ui.md](ui.md#input-for-ui)).
- **`Gun.GetAmmoLoaded()` returns `ammo` for a gun with no spare magazines (0.35.4)**, not
  `bulletsLoaded` (`Gun.cs:487-494`). Check any use on a multiplayer client.
- **Lasers.** The distance is doubled before the damage curve is read for any target that isn't a
  missile, and a unit whose Rigidbody is missing or kinematic takes no damage
  (`Laser.cs:283-293,355-363`).

The idea for this page came from GryphusOne's Unity guide for Nuclear Option.
