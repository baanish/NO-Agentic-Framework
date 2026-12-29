# Ground vehicles

Covers building or changing a tank, IFV, truck, trailer or mobile SAM. Read it when one rides wrong,
won't move, fire or reload, or can't be dropped. [Ships and boats](ships.md) use the same turrets
and launchers but different movement and damage rules.

Citations are the decompiled 0.35.4 game (Steam build 27635720); the job files are under
`NuclearOption.Jobs/`. Stock values are read from that build's vehicle prefabs. "(Computed)" marks a
number worked out from the code and those values, not measured in game. The clearance, rack,
driving, convoy and rearm checks below are based on code and prefabs, not in-game tests.
For gun sounds see [audio.md](audio.md#gun-sounds).

## Mass is the sum of the parts

- `GroundVehicle` has no mass field. When the game loads, each definition's `mass` is overwritten
  with the sum of `UnitPart.mass` on the prefab root and active children. The vehicle writes it
  to its Rigidbody (`Encyclopedia.cs:107-126`, `UnitDefinition.cs:165-168`, `Unit.cs:691-700`,
  `GroundVehicle.cs:1236`). Blueprinter runs the same step for a mod's units and logs
  `CacheMass failed for <name>` when it throws.
- Set the mass on the parts. A mass typed into the definition or the Rigidbody is lost. Both stock
  tanks, `MBT` and `MBT1`, ship with a definition mass of 0.
- Most stock vehicles have two parts, the hull on the root and the turret or the load. `MBT1` is
  60,000 kg of hull, 10,000 kg of turret and 1,000 kg of laser turret.

## Suspension

There are no wheel colliders. One ray runs down from the root, and one spring pushes along the
ground's normal (`GroundVehicleJob_Math1.cs:92-107`, `GroundVehicleJob_Math2.cs:65-115`):

- The ray is `3 * suspensionTravel` long and hits every layer except exclusion zones. Above
  `2 * suspensionTravel` the vehicle gets no force at all: no spring, grip or drive.
- The spring is `springRate * max(suspensionTravel - height, 0)`, with `height` measured from the
  root's origin. Damping acts only while the vehicle moves into the ground.
- So the root rests at `suspensionTravel - mass * 9.81 / springRate`. Set the definition's
  `spawnOffset.y` to that height: a vehicle that snaps to the ground is placed there
  (`GroundVehicle.cs:535-554`). Every mobile stock vehicle is within 0.09 m of it (computed).
- Stock keeps `dampingRate` at a tenth of `springRate` (0.09 on one light truck), and `springRate`
  high enough that the spring sits 7 to 25% compressed at rest (computed).
- `topSpeedOnroad` and `topSpeedOffroad` are km/h. Drive force stops at that speed. Everything
  counts as road except a collider with the terrain's physics material
  (`GroundVehicleJobSettings.cs:269-280`).
- `frictionCoef` caps side grip, braking and rolling drag together, as a fraction of the spring
  force. It is 1 on every stock vehicle, and `acceleration` is 1 on every mobile one.

Start from the stock vehicle closest in mass:

| Stock vehicle | Mass, kg | Travel, m | Spring, N/m | Road / off-road, km/h | `spawnOffset.y` |
| --- | ---: | ---: | ---: | --- | ---: |
| `UGV1_grenade`, `UGV1_SAM` | 3,000, 3,500 | 0.87, 0.89 | 250,000 | 100 / 50 | 0.75 |
| `LightTruck1_AA`, `_AT` | 5,100 | 1.41 | 240,000, 260,000 | 100 / 50 | 1.20 |
| `UGVDozer1` | 6,000 | 0.95 | 250,000 | 45 / 40 | 0.72 |
| `LCV45` | 10,000 | 1.68 | 500,000 | 100 / 50 | 1.50 |
| `Truck2-*` (not the MRAP) | 10,000 to 22,000 | 1.40 | 1,000,000 | 100 / 50 | 1.26 |
| `HLT-*` trucks | 10,000 to 28,000 | 1.05 to 1.10 | 1,000,000 (`HLT-MArt` 2,000,000) | 100 / 50 | 0.90 |
| `6x6_1_*` | 19,500 to 20,000 | 1.62 | 1,000,000 | 80 to 90 / 50 | 1.44 |
| `AFV8_*` | 30,000 | 1.80 | 1,500,000 | 80 / 50 | 1.60 |
| `Linebreaker_*`, `SPAAG1`, `SPAAG2` | 40,000 | 1.50 | 2,000,000 | 70 / 60 | 1.35 |
| `MBT` | 59,000 | 1.70 | 3,000,000 | 76 / 64 | 1.55 |
| `MBT1` | 71,000 | 1.55 | 3,000,000 | 67 / 55 | 1.40 |

## Colliders

- Keep every enabled hull collider off the ground, or the collider carries the vehicle instead of
  the spring. The lowest enabled box on a stock mobile vehicle is 0.35 m up on `6x6_1_AT`, 0.49 to
  0.85 m on the trucks and 0.14 m on the small UGVs. Mesh colliders were not measured.
- Give the root one extra `BoxCollider` that reaches the ground, disabled, and make it the first
  `BoxCollider` on the root. 46 of the 49 stock vehicles have a disabled one on the root, and on 43
  it's the first. Two systems use it:
  - Rolling off a cargo ramp enables the first disabled collider of the vehicle, root first, then
    destroys it once the vehicle is clear of the aircraft (`GroundVehicle.cs:784-813,836`). A
    disabled collider ahead of it gets used up in its place.
  - A sling hook enables the root's first `BoxCollider` while the vehicle hangs and disables it on
    release (`GroundVehicle.cs:637-658`). If the first one is your hull box, the hull has no box
    after its first sling drop.
  - A ramp drop uses up the spare box, so a later sling takes the next `BoxCollider` on the root.
    Put the hull's own boxes on child objects, where the sling hook doesn't look, or use a mesh
    collider (code reading).

## Turrets

Build a turret as two empties with no rotation, the yaw pivot and the elevation pivot under it, and
hang the meshes below them. The `Turret` sits on the yaw pivot. The `Gun` or `MissileLauncher` sits
on the elevation pivot.

- While it aims, the turret overwrites the whole local rotation of both: `(0, traverse, 0)` on the
  yaw pivot and `(elevation, 0, 0)` on the elevation pivot (`Turret.cs:789-813`; the `upright`
  alignment, which ground turrets use). A rotation the model brought along is lost, so put it on a
  mesh below the pivot. Only the elevation pivot's X angle is read at start (`Turret.cs:161-165`).
- An empty `elevationTransform` falls back to the first weapon's own transform
  (`Turret.cs:156-159`). 24 of the 36 stock vehicle turrets leave it empty.
- Give each `Turret` its own elevation pivot, since each writes the angle. For two weapons on one
  mount, use two entries in one turret's `weaponStations`, as `6x6_1_AA` does with its gun and
  launcher. `MBT1` has three on one turret: cannon, missile and coaxial gun.
- A second weapon that turns by itself is a second `Turret` parented under the first one's yaw pivot
  (`MBT1/MBT_turret/laser_turret`).
- Leave the vehicle's own `weaponStations` empty. Each turret registers its stations at spawn
  (`Turret.cs:191-204`).
- The gun elevates only once the turret is within 45 degrees of the target, and never when
  `minElevation` equals `maxElevation` (`Turret.cs:793`).
- For an aimed shot, keep the total error under 1 degree for longer than `lockTime`. The station
  must be ready and the enemy inside `targetRequirements.maxRange` (`Turret.cs:814,891-906`).
  Skill divides `lockTime` and multiplies `traverseRate`, with floors on skill of 0.1 and 0.33
  respectively (`Turret.cs:205-215`).
- A turret switches itself off with no target detectors and no `FireControl`, unless its mode is
  `datalink` or `fireSupport` (`Turret.cs:863-868`). 25 of the 36 stock turrets use
  `assignedTargetDetectors`.

Typical stock gun turret: 45 deg/s traverse, 30 deg/s elevation, -15 to 45 degrees for an
anti-aircraft gun and -5 to 30 for a machine gun. `HLT-MArt`, the artillery truck, turns at 25 and
20 deg/s, elevates from -2 to 60 degrees and finds targets by `datalink`.

### Muzzle and cab clearance

Sweep the barrel past both cab corners at the lowest permitted elevation and through recoil. Keep
blocked directions out of `firingCones`: the turret checks the target direction before scoring it,
then checks the aim vector (`Turret.cs:471-480,766-779`). Check a second, clear target too.

The last obstacle check is a line, not the barrel's volume. It starts at `elevationTransform`,
looks 200 m forward and blocks only a hit closer than `targetRange - target.maxRadius - 50` metres.
`firesWithoutAiming` skips both aiming and that line (`Turret.cs:759-765,903-906`). Place the
`Gun.muzzles` at the bore exits, facing along the barrels. Check the flash separately: the gun plays
`muzzleParticles` but fires from the muzzle transforms (`Gun.cs:636-674`).

## Launcher racks

Start with `Truck2-MLRS`: one `MissileLauncher` on `launcherElevation`, 18 rounds, 18 launch points.
Use one launcher for a rack that fires one round at a time. `WeaponStation.Fire` calls **every**
attached weapon in the station (`WeaponStation.cs:592-624`).

- Set `ammo` before enabling the launcher. It saves that as full capacity and deactivates every
  `launchTransforms` object. Use empty markers, not the tubes or covers
  (`MissileLauncher.cs:55-79`).
- Put the markers in firing order. They wrap independently of ammo. An empty array uses the
  launcher's local XY grid, starting at the origin, columns first. Set positive `cellColumns` and
  `cellRows` and the game's spelling `cellSeperation`. The grid resets **after** the index exceeds
  the cell count, so the first cell repeats at the wrap (`MissileLauncher.cs:95-112`).
- Check the [exit from each tube](ships.md#check-the-exit), including the shot after a partial
  reload. Reloading clears `reloadingAmmo` before subtracting it from `currentCell`, so it doesn't
  rewind the rack (`MissileLauncher.cs:161-163`).

## Roads and firing spots

Give a moving truck a destination through `UnitCommand.SetDestination`. The vehicle uses the road
network, ignores a new destination on a bridge and adjusts a player's point to dry ground
(`GroundVehicle.cs:1036-1055`). Check these separately:

- **Hold position.** `SetHoldPosition(true)` clears the route and blocks automatic objective
  selection. It doesn't lock the wheels. The player toggle reads `GetHoldOrderedByPlayer()`, not
  `GetHoldPosition()`. A player's destination clears hold; an AI destination doesn't
  (`GroundVehicle.cs:495-498,580-602,904-924`, `UnitCommand.cs:107-112,157-162`). Compare
  `hold_position`, `hold_ordered_by_player` and `stationary` under `truth.units.<name>`.
- **Stopped and deployed.** On ordinary ground the job needs over 5 s below 0.3 m/s in absolute
  forward speed, a ground hit without a Rigidbody and zero throttle at the check. Going stationary
  starts `DeployParts`; linked turrets get their stow state at the end, not the start
  (`GroundVehicleJob_Math1.cs:50-72`, `GroundVehicle.cs:107-116,668-675,861-895`).
- **In range.** `MobileArtilleryAI` on `HLT-MArt` and `Truck2-MLRS` reads the first weapon's
  minimum and maximum range. Held at target search, it goes straight to attack. Otherwise it can
  attack from spawn or look for a road point around 67% of maximum range back from the target
  towards the truck, with up to 3 km of scatter. On approach it calls `LeaveRoad(250)` before
  attacking. Check the actual stop, not the road point (`MobileArtilleryAI.cs:50-55,68-146,246-260`,
  `GroundVehicle.cs:384-456`).

## Munitions trucks and rearming

Use `HLT-M` as the supplier: `Rearmer` with 10,000 kg and 300 m range, plus `RearmVehicleAI`.
If a rack stays empty, follow one refill in order:

1. **Request.** For a single rearmable weapon, `WeaponStation.Fire` requests supply when total
   rounds divided by full capacity falls **below** `RequestRearmLevel` (default 0.5). At exactly
   half it won't ask (`Weapon.cs:27-29`, `WeaponStation.cs:592-624`).
2. **Dispatch.** A supplier that starts held skips the driving AI. A later spawn can stay in
   `Leaving Depot` until it moves 20 m. Check `AvailableForMission`, not just stock. The dispatcher
   can change the match (`RearmVehicleAI.cs:68-75,87-133,144-190`,
   `RearmMissionController.cs:193-251`).
   Empty mobile artillery seeks supply only when not held (`MobileArtilleryAI.cs:153-205`).
3. **Transfer.** A parked supplier still works. The requester checks every 5 s. For a truck,
   `speed` and `radarAlt` must each be at most 1 (m/s and m). Of the stocked suppliers in range
   of their `accessTransform`, the one with most capacity wins, not necessarily the one dispatched.
   A round costs `massPerRound` kg. Cargo and zero-mass rounds are skipped (`Unit.cs:77-98`,
   `RearmMissionController.cs:296-319`, `Rearmer.cs:57-69,158-204`).
4. **Reload.** `GetAmmoTotal()` includes deliveries still loading. `GetAmmoLoaded()` doesn't.
   The request can close while the rack is empty. The launcher waits for `reloadTime` after the
   last shot, not a fresh interval after delivery. Check the next launch, not just a drop in
   supplier stock (`Unit.cs:2036-2070`, `MissileLauncher.cs:141-178,188-201`). On the host,
   compare `total` with `loaded` under `truth.units.<name>.stations.0` for the first station.

## Depots and convoys

Set each `Faction.ConvoyGroup.Constituents` entry's `Type` and `Count` before the first `GetCost()`.
It caches the price including ammo. `FactionHQ.AddConvoy` adds supply, not a column of trucks on the
road. HQ dispatches only stock above `reserveVehicles` and charges one unit of stock per successful
spawn (`Faction.cs:10-42`, `FactionHQ.cs:697-708,1136-1167`).
Compare `vehicle_supply.<type>` with `alive.<type>` under `truth.factions.<faction>`.

Leave the exit clear. An enabled depot off cooldown spawns the truck without hold, pushes it along
`spawnTransform.forward` until 25 m out and gives it a destination 60 m ahead. Don't replace that
first order with a firing spot at the door (`VehicleDepot.cs:83-115`, `GroundVehicle.cs:575-578`).

## Airdrop

A vehicle can be airdropped when `GroundVehicle.parachuteSystem` holds a prefab
(`UnitDefinition.cs:126-140`, `GroundVehicle.cs:717-720`). A null one hides the parachute icon and
drops the vehicle without a chute. 13 stock vehicles have one:

| Stock rig | Chutes | Used by |
| --- | ---: | --- |
| `AirdropFrame_3chute` | 3 | `UGV1_*`, `LightTruck1_*`, `SAMTurret1`, `RadarContainer1` (3,000 to 6,000 kg) |
| `AirdropFrame_4chute` | 4 | `LCV45`, `Truck2-MRAP`, `UGVDozer1` (6,000 to 10,000 kg) |
| `AirdropFrame_6chute` | 6 | `6x6_1_*` (19,500 to 20,000 kg) |

- Reference the stock rig closest in mass before you build one. The rig scales its frame to 1.1
  times the definition's `width`, `height` and `length`, so set all three
  (`CargoDeploymentSystem.cs:46-47`).
- `Parachute.maxDrag` on the prefab does nothing here. The rig sets it to
  `definition.mass / (relativeDescentRate * chutes)` (`CargoDeploymentSystem.cs:40-45`). The vehicle
  comes down at about `8 * relativeDescentRate` m/s at sea level whatever it weighs (computed), and
  `relativeDescentRate` is the one knob for it.
- `chuteDrag` and the two scale curves run over how open the canopy is, 0 to 1, not over time or
  altitude (`Parachute.cs:130,171-172`).
- In a rig of your own, keep the chute objects inactive in the prefab and leave `attachedUnit`
  empty. The rig fills the unit in and wakes the chutes `chuteDelay` seconds after the drop
  (`CargoDeploymentSystem.cs:35-67`).
- On the drop, the wheels lock, the turrets stow and the vehicle's own physics stops
  (`GroundVehicle.cs:1473-1487`). It collides with nothing until it is 10 m clear of the aircraft
  (`GroundVehicle.cs:756-772`).
- After landing it holds still for 5 s, then the rig is destroyed and the vehicle drives on
  (`CargoDeploymentSystem.cs:107-155`). Landing in water destroys it.
- An aircraft carries it only if the vehicle fits the cargo hardpoint set's `dimensions` (m) and
  `massLimit` (kg):

| Aircraft | Cargo bay, m | Limit, kg |
| --- | --- | ---: |
| `CargoJet1` | 7.0 x 4.5 x 20.5 | 130,000 |
| `QuadVTOL1` | 3.5 x 4.0 x 12.0 | 20,000 |
| `UtilityHelo1` | 1.9 x 1.8 x 5.5 | 6,500 |

The topics on this page were suggested by GryphusOne's Unity guide for Nuclear Option.
