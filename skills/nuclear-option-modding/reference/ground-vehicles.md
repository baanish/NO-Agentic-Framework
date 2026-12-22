# Ground vehicles

Covers building or changing a tank, IFV, truck, trailer or mobile SAM: mass, suspension, colliders,
turrets, detectors, and the parachute rig that lets it be airdropped. Read it before you build or
change a ground unit, and when one sinks, floats, won't aim or can't be dropped.

Citations are the decompiled 0.35.3 game (Steam build 27560655); the job files are under
`NuclearOption.Jobs/`. Stock values are read from that build's vehicle prefabs. "(Computed)" marks a
number worked out from the code and those values, not measured in game. The gun's sounds are in
[audio.md](audio.md#gun-sounds).

## Mass is the sum of the parts

- `GroundVehicle` has no mass field. When the game loads, each definition's `mass` is overwritten
  with the sum of every `UnitPart.mass` in its prefab, and at spawn the vehicle writes that number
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
- It fires when the total aiming error is under 1 degree for longer than `lockTime`, the target is
  inside the weapon's `targetRequirements.maxRange`, and nothing blocks the first 200 m along the
  barrel (`Turret.cs:814,899-906`). `firesWithoutAiming` skips the obstacle check.
- Crew skill divides `lockTime` and multiplies `traverseRate` (`Turret.cs:205-215`).
- A turret switches itself off with no target detectors and no `FireControl`, unless its mode is
  `datalink` or `fireSupport` (`Turret.cs:863-868`). 25 of the 36 stock turrets use
  `assignedTargetDetectors`.

Typical stock gun turret: 45 deg/s traverse, 30 deg/s elevation, -15 to 45 degrees for an
anti-aircraft gun and -5 to 30 for a machine gun. `HLT-MArt`, the artillery truck, turns at 25 and
20 deg/s, elevates from -2 to 60 degrees and finds targets by `datalink`.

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
