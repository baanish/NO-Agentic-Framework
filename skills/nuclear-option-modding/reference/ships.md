# Ships and boats

Start with a stock ship that moves and fights the way yours should. Keep its working parts while
you fit the hull. Check the waterline at rest and in a turn before you place the guns and tubes.

The numbers here come from the named stock prefabs in `resources.assets`, Nuclear Option 0.35.4
(Steam build 27635720). The rules are readings of that build's code, not in-game tests. The checks
are for your build.

## Float the hull

Keep `Ship` and `ShipAI` on the root. Give each `ShipPart` its own collider on the same object,
`parentUnit` pointing at the ship, and a `forceTransform` where the water should push. With none,
the part's own transform is the force point (`Ship.cs:188-193`, `ShipPart.cs:68-90,143-146`).

- Set mass on the parts. The root part sets Rigidbody mass with `CalcMassWithChildren()`
  (`UnitPart.cs:271-280`). At startup the ship resets centre of mass and inertia.
  The ship sums the forces on attached parts and their torque about that centre
  (`Ship.cs:217-229,422-440`). If it lists, compare left and
  right force points and displacement before changing total mass.
- Use **half the collider bounds' height** for `h`, not the mesh height. If the force point is
  `y` metres above water, the submerged fraction is `clamp(0.5 - y / h, 0, 1)`. Upward force in
  newtons is `9.81 * displacement * lerp(1.2, 1000, fraction)`. At the waterline the part gets
  half the range of lift, not full lift (`ShipPart.cs:72-75,153-178`,
  `NuclearOption.Jobs/WaterJob_Math.cs:28-47`).
- For comparison, `PatrolBoat1` has 22,500 kg and 50 displacement on `bow`, 18,500 kg and 40 on
  `stern`. Measure the deck above water at both ends after it settles. Moving only the visible
  deck changes neither force point.

## Orders and speed

For a first run, give a lone ship a distant waypoint in open water. `Ship.GetMissionWaypoints`
takes the first `Unit Spawn` point on spawn and later points when their named objectives start.
`ShipAI` adjusts a destination to water and routes over `seaLanes` with `keel`. A follower takes
its offset from the leader's destination (`Ship.cs:374-398`, `ShipAI.cs:138-165,247-275`).

- **It won't leave.** `ship.holdPosition` or a commanded destination blocks automatic destination
  selection, not steering or turret fire. Left to itself, `ShipAI` compares HQ targets with the
  nearest objective. In attack it switches to holding inside `standoffDistance`: 2,000 m on
  `PatrolBoat1`, 10,000 m on `Frigate1`. That's a movement setting, not weapon range
  (`ShipAI.cs:181-209,241-245,349-365,522-529`). On the host, compare `hold_position` with
  `ship_ai_state` under `truth.units.<name>`. Read `hdg_deg`, `pitch_deg` and `roll_deg` there
  through a turn. A sample can miss the peak between frames.
- **The propeller spins but the ship won't move.** With `underwater` set, check that
  `thrustTransform` is in water. The propeller can animate with no thrust. The component's forward
  and right axes set the two force directions; `thrustTransform` sets where they act
  (`ShipPropulsion.cs:144-166`).
- **It falls short of top speed.** Measure straight-line speed away from obstacles and the
  destination, first alone. Forward drag varies with speed squared, part mass, submerged fraction
  and `directionalDrag.z` (`WaterJob_Math.cs:49-60`). `shipInfo.topSpeed` feeds the group limit
  in km/h, not the thrust calculation. A tight formation uses the slowest member, a loose one the
  fastest (`Ship.cs:173-176`, `UnitGroup.cs:396-426`, `ShipAI.cs:437-466`).

## Guns and fire control

For a gun, use the [turret pivots and muzzle check](ground-vehicles.md#turrets). Sweep past the
bridge and deck fittings. `Frigate1` uses assigned detectors on `frigate1_CIWSTurret` but
`datalink` on `frigate1_cannon_turret`.

For a planned salvo, follow `CMLauncher` on `Frigate1`. The turret uses `fireControl` and
subscribes its stations to the ship's `FireControl`, which uses `datalink`
(`Turret.cs:225-232`, `FireControl.cs:203-216`).

1. Keep like weapons together. The controller finds HQ contacts out to the longest subscribed
   range without requiring line of sight, but scores them with the **first** station. Attacks
   already inbound can keep a target off the list (`FireControl.cs:412-445,460-469`).
2. Count launches, not orders. The planner cycles through stations with ammo, waits for planning
   time, then rechecks each target and fires valid orders at `salvoInterval`. It calls
   `WeaponStation.Fire` directly, not the gun turret's obstacle check
   (`FireControl.cs:118-132,472-524,578-596`). In a scenario, check `ai_launch` for missile
   departures, not hits. To tell shots in a salvo apart, match each event's `missile_id` to
   `id` in the truth record's `missiles` list while the missile is in the sample.

## Check the exit

For cells and tubes, set the [rack and firing order](ground-vehicles.md#launcher-racks) first.
`PatrolBoat1`'s `launchOrientation` has two explicit points and 12 rounds. Those points take
precedence over its grid.

- Put each marker at the missile **pivot** at release, facing along the bore. The launcher spawns
  there with that rotation. It adds `ejectionVelocity` in the marker's axes to the owner's linear
  velocity, not the velocity of the turning deck at that point. `railLength` and `railSpeed` don't
  slide it out (`WeaponStation.cs:600-613`, `MissileLauncher.cs:16-26,95-123`).
- Check the folded fins, nose and tail against the opening, cover and neighbours through the first
  turn. Compare the missile and tube in the same frame, stopped, underway and turning. Check the
  lowest fin against the water too, especially when the target is behind the launcher.
- A clean collision log doesn't prove clearance. The missile starts intangible and tests against
  `StaticsMask` instead of `OnlySolid` (`PhysicsLayers.cs:59,69,93`). Guidance can change the mask.
  Water can stop the motor before the fuse is armed (`Missile.cs:658,1368-1399,1650`,
  `OpticalSeekerCruiseMissile.cs:103-116`).

## Damage and sinking

Check a damaged section, a disabled ship and a sunken hull separately.

- Below `leakThreshold`, damage lowers the displacement the part can keep. It leaks when the
  part origin minus its collider's vertical extent is underwater. That's a different point from
  `forceTransform`. Below half its original displacement and above `sinkThreshold` in submerged
  fraction, the part floods and can flood its still-connected parent
  (`ShipPart.cs:93-105,181-203,273-285`).
- On damage to a listed critical part that leaves it at zero HP or less, the ship counts submerged,
  detached or zero-HP parts in `criticalParts` against `criticalRatio`. `Frigate1` needs four of
  five. `Corvette1` has no entries, so no such damage callback
  (`Ship.cs:228-233,451-469`, `ShipPart.cs:331-338`).
- The ship also disables if the root goes deeper than `definition.spawnOffset.y`, its up axis
  dotted with world up falls below 0.7, or its forward axis dotted with world up exceeds 0.25.
  Disabling floods all parts and cuts the controls. Removal follows a timer, not a check that the
  deck is below water (`Ship.cs:326-349,442-449`, `WaterManager.cs:234-245`).

## Far model and texture budget

Check the root `LODGroup` and each level's renderer list. `Frigate1` has two levels with 16 slots
each. Its first `screenRelativeHeight` is about 0.034, not a distance in metres. Compare the
silhouette and waterline across the switch, including after a section breaks away.

Count distinct maps, not one set per renderer. `Frigate1_plating` and `destroyer1_plating` share
the 1024 square `ship_plating_b` but have different occlusion maps. Measure the deck separately:
[stock surface measurements](finishing-a-model.md#truck-and-ship-surfaces).
