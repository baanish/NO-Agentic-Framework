# Symptom, cause and fix

Covers failures whose cause is known, by what you see. Read it first when something in a mod
misbehaves. Match the symptom, then confirm the cause with the check before you change anything: one
symptom can have several causes. When nothing here fits, follow
[game.md](game.md#logs-and-diagnosis).

Citations are the decompiled 0.35.4 game (Steam build 27635720).

## Loading and the aircraft menu

| You see | Cause and check | Fix |
| --- | --- | --- |
| `MissingMethodException` for `add_...` or `RpcSyncAmmoCount`, `MissingFieldException` or `TypeLoadException` | A mod built for 0.34 on 0.35, or for 0.35.3 on 0.35.4 | [port-0.35.md](port-0.35.md) |
| `[PatchRunner] ... Could not set` for sound clips, and stock sounds are silent | The `.nobp` was built in Unity 6 with a Blueprinter Editor older than 0.2.0 | Rebuild with 0.2.0 |
| `Livery index for ... out of range`, or the menu throws and Fly does nothing | The livery list is empty or shorter than the index asked for (`LiveryKey.cs:141-145`, `LoadoutSelector.cs:43`) | At least one livery for each faction that flies it ([aircraft.md](aircraft.md#starting-from-a-donor-prefab)) |
| Every spawn has the default weapons, not the chosen ones | The loadout's length differs from `hardpointSets`, so the game swaps in `DefaultPlayerLoadout` without a log line (`WeaponManager.cs:318-321`) | One mount entry per hardpoint set, in presets and missions |
| Workshop upload: `does not have a WorkshopTag set in its definition` | `WorkshopTag` is empty on the aircraft's `UnitDefinition` (a livery) or the map's `MapDetails` (a mission) | Set it |

## Aircraft

| You see | Cause and check | Fix |
| --- | --- | --- |
| Only one of two identical parts works | Two siblings share a name, and Blueprinter patched only the first | Give them different names ([aircraft.md](aircraft.md#starting-from-a-donor-prefab)) |
| It spawns with no weapons, a still rotor, or tumbles | An exception inside `Unit.InitializeUnit` | [aircraft.md](aircraft.md#a-clone-that-spawns-broken) |
| A wing pushes down in level flight | The airfoil's `liftCoef` is above 0 at 0. The game's sign is the reverse of a textbook's ([aircraft-flight.md](aircraft-flight.md#aero-model-0342)) | 0 at 0, as on the stock airfoils |
| A `NullReferenceException` every frame from `Turbofan.Animate` | `turbineSpoolAudio` or `turbineIntakeAudio` is empty; neither is checked (`Turbofan.cs:526-547`) | Assign both |
| A ducted-thrust aircraft gets no lift, or its forces turn to NaN | `Turbofan.staticThrust` or `Turbojet.maxThrust` is 0, and `GetThrustRatio` divides by it (`Turbofan.cs:397-400`, `Turbojet.cs:170-173`) | A thrust above 0 |
| Bay doors never open | `Hardpoint.doorOpenDuration` is 0, the value a new entry starts with (`Hardpoint.cs:152-162`, `BayDoor.cs:55-77`), or a gun's `WeaponInfo.useWeaponDoors` is off | A duration above 0 (0.3 to 1 s on stock fighters and bombers, 2 to 12 s on transports), and `useWeaponDoors` on for a gun |
| A gear leg breaks on a normal landing | The compression passed `maxCompression`, or the extended hinge's local X angle isn't 0 (`LandingGear.cs:624`) | [aircraft.md](aircraft.md#landing-gear) |
| A gear leg breaks on grass but not on a runway | Too small a `contactArea`: the wheel sinks and its drag passes the limit (`LandingGear.cs:580-587,624`) | A larger `contactArea`; stock aircraft use 0.01 to 0.3 |
| Health drops in level flight, with no hits | Colliders with different physics materials touch | `Metal` on every hull collider ([port-0.35.md](port-0.35.md#behaviour-that-changed-under-the-same-name)) |
| Cockpit displays stay blank after a ground start | The tac screen's `BootHandler.bootSequence` is null | [port-0.35.md](port-0.35.md#behaviour-that-changed-under-the-same-name) |
| The afterburner flame ignores its scale | The game sets the flame renderer's `localScale` every frame (`JetNozzle.cs:94`) | Scale an empty parent |

## Guns, ground vehicles and ships

| You see | Cause and check | Fix |
| --- | --- | --- |
| A gun is silent, or throws in `Gun.ShotSound` and its shots never appear | The number of `AudioSource`s doesn't match its clips | [audio.md](audio.md#gun-sounds) |
| A vehicle weighs 0 kg | No mass on its `UnitPart`s | [ground-vehicles.md](ground-vehicles.md#mass-is-the-sum-of-the-parts) |
| A vehicle skates, or rides on its hull | An enabled collider touches the ground before the spring does | [ground-vehicles.md](ground-vehicles.md#colliders) |
| A vehicle drops or jumps as it spawns | `spawnOffset.y` isn't its rest height | [ground-vehicles.md](ground-vehicles.md#suspension) |
| A vehicle loses its hull collider after a sling drop | The hull box is the root's first `BoxCollider` | [ground-vehicles.md](ground-vehicles.md#colliders) |
| A turret points the wrong way, or its gun twists | The pivots carry a rotation from the model, and the game overwrites it | [ground-vehicles.md](ground-vehicles.md#turrets) |
| A turret never aims | Check its acquisition mode, detectors, `FireControl`, stow state and `WeaponInfo.targetRequirements.maxRange` | [ground-vehicles.md](ground-vehicles.md#turrets) |
| A full supply truck sits idle | Check dispatch separately from transfer range and the reload timer | [ground-vehicles.md](ground-vehicles.md#munitions-trucks-and-rearming) |
| A ship lists or sinks intact | Check each part's force point and collider height, then the root's depth and tilt | [ships.md](ships.md#float-the-hull) |
| A missile crosses the tube wall without a hit | It can start on a collision mask that misses the hull | [ships.md](ships.md#check-the-exit) |
| Long-range shells vanish in the air | `Gun.bulletSelfDestruct` (seconds, default 5) is shorter than the flight (`Gun.cs:186,674`) | Longer than the flight to maximum range; the destroyer's cannon has 60 |
| A vehicle has no parachute | `GroundVehicle.parachuteSystem` is null | [ground-vehicles.md](ground-vehicles.md#airdrop) |

The idea for this table came from GryphusOne's Unity guide for Nuclear Option.
