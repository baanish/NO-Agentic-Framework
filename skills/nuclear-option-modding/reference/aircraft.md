# Aircraft mods

Covers building a flyable aircraft from a donor: the order of work, the donor inventory, supply and
hangars, fuel and stores, landing gear and cockpit systems. Read it before you start or plan an
aircraft mod, before you strip or rebuild any donor part, and before you touch supply, stores, gear
or the cockpit.

The other aircraft files:

- [aircraft-flight.md](aircraft-flight.md): aero, engines, control surfaces, live tuning, AI and
  autopilot parameters, handling checks, offline sizing.
- [aircraft-damage.md](aircraft-damage.md): damage, joints, colliders, mass and breakup.
- [aircraft-art.md](aircraft-art.md): modelling, art review, cockpit looks, moving parts, liveries,
  bakes and exports.

Code citations (`Turbojet.cs:303`) are the decompiled 0.34.2 `Assembly-CSharp`, and `.prefab` and
`.asset` citations the 0.34.2 asset export, unless a line or heading names another version.
`ModBuilder.cs` is Blueprinter's editor package. Revoker (`Fighter1`) values are the worked donor
example. "Inferred" marks a recipe read from the code paths but not yet proven in game.

## Order of work

1. Settle the vision and the donor with the user
   ([working-with-the-user.md](working-with-the-user.md#establish-the-vision-with-the-user)).
2. Size the flight model offline before any art. See
   [fixed wings](aircraft-flight.md#sizing-offline) or
   [helicopters](aircraft-flight.md#helicopters-0346), and check the result against the
   [stock ranges for its class](aircraft-flight.md#stock-ranges-by-class-0353).
3. Settle what later work consumes before building on it: the default stores' mass, drag and fuel in
   the blockout; the damage part split and which part owns each tank before any internals; body
   masses and joint topology, benched with real stores, before the geometry.
4. Fit first-cut numbers before the first handling flight. A blockout flown on donor values flies
   the donor: the Revoker's thrust vectoring alone gives 15 degrees of vectoring below 250 m/s.
5. Get the blockout approved ([aircraft-art.md](aircraft-art.md#approve-the-shape-before-detail)).
6. Pass a flight-model gate at blockout (top speed, afterburner endurance, landing speed, turn
   bleed) plus a loopback multiplayer check, then freeze the planform. When thrust, fuel, mass, drag
   or the shape changes after the gate, rerun the gates that depend on it (ceiling, endurance,
   takeoff).
7. Before any detail wave, study how the stock aircraft and the best aircraft mods (the aryx F-99,
   F-16M and OA-27 among them) build that area: mesh split, what is modelled versus textured,
   texture sets, and what the stock weapon mounts already bring. Most weapons carry their own
   mounting hardware, and the wingtip hardpoint sits on the wingtip. Write the findings as numbered
   rules with the numbers to hit, have a second reviewer check them for gaps, and put the rules into
   every builder's brief.
8. Exterior detail, interior, full build, tuning, polish. Two-PC multiplayer before release.

- Before offering, recommending or ruling out a layout, check it against every constraint it touches
  (attachment, control-surface envelope, the swept volume of loaded stores) with a built solution
  swept through its full motion. List a solver's fixed assumptions and relax the authored ones
  before reporting a limit. Label any untested option or estimate as unbuilt. Solve gear and store
  swept volumes before detailing either.
- Run [scripts/gear_balance.py](../scripts/gear_balance.py) on the blockout beside the donor, and on
  every prefab that moves a leg, before a flight. Run
  [scripts/stores_fit.py](../scripts/stores_fit.py) before pylon positions are settled, with every
  gear door and control surface in its rig file.
- Before removing or changing a part, joint, brace or structure, list what uses it: the loads its
  joints carry, neighbours' clearance, stores, the paint bake, the damage diagram, other mods. Rerun
  those checks. Check what the change touches; regressions from elsewhere come in through their own
  tests.

## Starting from a donor prefab

- Start a donor clone with [scripts/CloneAircraft.cs](../scripts/CloneAircraft.cs): it does the
  clone, the three references, the hangar list, a livery list and the sibling names below in one
  editor call, and fails on any reference that would patch back to the donor. The lines below are
  what it does and what your own authoring steps must keep true.
- Clone the prefab, definition and parameters with owned ids ([content.md](content.md#identities)),
  then fail the authoring script on each assertion and save only after all pass.
- `Object.Instantiate` copies a definition's and a prefab's references as they are. Point
  `UnitDefinition.unitPrefab` (`UnitDefinition.cs:68`), `AircraftDefinition.aircraftParameters`
  (`AircraftDefinition.cs:6`) and the prefab's own `Unit.definition` (`Unit.cs:220`) at the clone's
  assets, and fail the authoring script when any of the three still resolves into `_donotship`. A
  clone that keeps one flies the donor: its stats in the menu, its unlock, its mass.
- Take the hangar list from the donor: every `Hangar` prefab whose `availableAircraft` holds the
  donor's definition (`Hangar.cs:349`; `CanSpawnAircraft` is a `Contains` on it,
  `Hangar.cs:565-569`). Another mod's list is that aircraft's, not yours.
- Keep a livery list the project can build. Never clear it to get a build through: the menu indexes
  it unchecked (`LoadoutSelector.cs:37`; [spawn
  paths](#faction-supply-factories-hangars-and-spawn-paths-0342)).
- Name same-named siblings apart before the build. A donor can hold two children with one name under
  one parent (stock `CAS1`: two `fuselage_F/cannon`, and two `lod1` under each of `wing1_L` and
  `wing1_R`). Blueprinter relinks stock references by object path
  ([content.md](content.md#identities)), so only the first is patched; the second keeps null
  references and the log shows no warning. One that throws while the unit initialises ends the
  initialisation for every part after it: the second `Gun` on the `CAS1` has no `info`, `Gun.Awake`
  and `Gun.AttachToHardpoint` throw `NullReferenceException` inside `Unit.InitializeUnit`, and the
  clone spawns with no weapons, then tumbles in the air or falls through the ground (0.34.6).
- Test the aircraft in the menu players pick it from, before any flight test. A NO-Agentic-Framework
  scenario that starts with no aircraft (`"mission": "menu_start"`, `"observe": true`) drives the
  aircraft selection menu with `hangar` steps: it opens the menu at an airbase, selects the
  aircraft, reads the preview, the name and description, the livery list and the weapons on each
  hardpoint set, buys it and presses Fly
  ([docs/WRITING-SCENARIOS.md](https://github.com/baanish/NO-Agentic-Framework/blob/main/docs/WRITING-SCENARIOS.md),
  "Check an aircraft in the aircraft selection menu, and take it out"). A mission slot or a `spawn`
  step skips that menu and every defect in it: a preview that throws, another aircraft's
  description, an empty livery list, a Fly button that does nothing.
- Before the first shared build, write a keep, strip or replace inventory of everything the donor
  brings: every component, HUD and HUD-extras graphic, cockpit display, warning light, icon
  (loadout, spawn, map), material, effect, sound and escape asset. Donor parts are useful while the
  aircraft grows: keep them working, and strip or replace rows over the course of the project rather
  than all at once.
- Before a release, walk the aircraft in game parked, taxiing, in dry and afterburner flight, with
  each weapon selected, ejecting and breaking up, and screenshot each. The inventory is done when
  every row has a screenshot or an assertion that it was stripped.
- Audit every donor system that survives under new art: HUD flags and gauges,
  [cockpit and HUD limits](#fixed-cockpit-and-hud-limits), canopy hinge lists, nav-light control,
  cockpit instruments, gameplay values such as `RankRequired`, and meaning a copied object carries
  (a tank made from a bomb keeps the bomb icon and HUD selection).
- List every donor-relative reference and value (launch and emitter points, spawn offset, telemetry
  names, station-indexed displays, store lists, serialized values versus class defaults) and
  re-derive each from the new airframe. Author countermeasure launch transforms and the HUD contact
  sprite apart from the visible dispensers, and check the flare origin in the first frames.
- After the authoring script removes, moves or rebuilds a donor part, assert that every serialized
  reference resolves and that bounds come from owned meshes, failing on any null. Then run one
  breakup and one ejection and fail on any `LogOutput.log` exception.
- Rescue engines, nozzles, lights and vortices from doomed parents, clear every serialized reference
  to a doomed object, then delete. Delete by hierarchy, never by name: the Revoker has two
  `canard_R_lod1` objects, one under the canopy (`Fighter1.prefab:662,1495`).
- When mass, mass distribution, g limit, cruise altitude or drag differs from the donor's, list
  every inherited autopilot and fly-by-wire gain, every `AircraftParameters` field and every donor
  component value (springs, damping, radar power). Report the donor value, the chosen multiplier,
  the unit and its meaning read from the game code, and the predicted effect, then re-derive each.
  Run a disturbance-and-recovery hold at each flight condition before comparing performance. The
  multiplier is the user's balance call.
- Run `call mass` on clone and donor with matching fuel, payload and `physics` mode. Divide clone
  by donor separately for `mass_kg`, pitch `ixx_kgm2`, yaw `iyy_kgm2` and roll `izz_kgm2`
  (`Plugin.cs:651-662`, `ObservationRules.cs:177-207`). Retest each axis after each gain change.
  One helicopter clone measured 4.3 times its donor's pitch inertia
  at 1.8 times its mass and flipped on a fast pull. Neither ratio gives a gain multiplier or
  tuning target, and that case does not establish inertia as the sole cause.
- Before each game build, check that every part has a collider on its own GameObject with real
  volume and inertia, every control surface has a nonzero game-computed area and force, every
  detachable stage has a collider, and any clearance collider has geometry. Author aero values,
  colliders and pivots from retained reference shapes, never the visible meshes, and compare them
  before and after every visible-mesh replacement.
- Strip thrust vectoring: zero TVC and its gain, empty `Turbojet.vectoringTransforms` and
  `JetNozzle.vectorTransforms`, reset the nozzle rotation (`Fighter1.prefab:3848-3853,3880-3896`;
  `Turbojet.cs:286-301`).
- Canards: the Revoker's canard airfoil is slot 0 and every other AeroPart uses slot 1
  (`Fighter1Parameters.asset:18,193`). Deleting slot 0 shifts the wing to 0, so rewrite every index
  together. The canards are also its only control surfaces with nonzero `pitchRange`: author a pitch
  surface before flight.
- Hardpoint-set order is an API. `Loadout.mounts` (`weapons` before 0.35) is positional per set,
  `precludingHardpointSets` are set indices, and Blueprinter ops index sets
  (`WeaponManager.cs:406-409`; `HardpointSet.cs:85-95`, 0.35.3). Physical `HardpointIndex` is
  separate (Revoker: 3, 2, 2, 4, 1, 5, 0), so never derive a set index from it.
- A loadout of the wrong length falls back to `AircraftParameters.DefaultPlayerLoadout`
  (`WeaponManager.cs:318-321`, 0.35.3): author a valid one. Freeze the set order, then regenerate
  presets, `StandardLoadouts`, mission presets and Blueprinter registrations against it. A mission
  loadout needs one entry per hardpoint set; a wrong length silently loads defaults.
- When loadout sets exclude each other in the menu, enforce it at spawn too: a mission spawned both.
- Keep the engine's `criticalParts` nonempty; its first element supplies the aircraft reference
  (`Turbojet.cs:112-120`).
- Rebuild the tank network on your own AeroParts; leave no donor capacity or cross-links (the
  Revoker has eight tanks, 3,200 kg).
- The damage diagram matches part GameObject names (`PartStatusDisplay.cs:31-35`); regenerate it
  with the new part names.
- `HUDExtras` has its own afterburner and airbrake flags (`Fighter1_HUDExtras.prefab:1484-1485`).
  Match them to the real engine and airbrake.
- Escape: the Revoker uses its ejection seat with no `EscapeCapsule`; `pilots[0]` is the player
  (`Aircraft.cs:1177-1179`). Check canopy and seat clearance on the new airframe.
- Faction is a livery plus supply; the Revoker already ships PALA liveries
  (`Fighter1Parameters.asset:400-419`).
- When reusing `TargetCam`, assign `targetScreenRenderer` (null throws on breakup and broke peer
  replication) and give each target camera clear space.
- Donors for special systems: the Alkyon (`FastBomber1`) has four engines, four capacitor sources
  and a custom axis; the Medusa (`EW1`) has the capacitor, defensive laser and removable radar
  patterns.
- `AircraftParameters.maxSpeed` feeds only the mission editor (`AircraftOptions.cs:182`); it changes
  neither the engine taper nor the encyclopedia's `AircraftInfo.maxSpeed`. Encyclopedia mass and
  speed can disagree with other serialized fields: keep published claims apart from flight
  measurements.

### Fixed cockpit and HUD limits

Inventory the instruments on the aircraft prefab and on the separate `AircraftParameters.HUDExtras`
prefab (`Aircraft.cs:1281-1283`, 0.34.6). Changing the engine or airframe leaves these donor
settings in place. Check the part names as well as the numbers.

`CloneAircraft.cs` leaves the donor's `HUDExtras` reference intact. To change an
instrument there, copy the prefab into the mod and point the clone's `AircraftParameters.HUDExtras`
at that copy. Edits to a `_donotship` placeholder disappear when Blueprinter restores the stock
reference.

- **Low rotor rpm.** A 260 rpm warning on a clone came from the donor's saved
  `RPMGauge.warningThreshold`. The code has no 260 rpm default. The gauge resolves `sourceNames`
  by part name and averages `IEngine.GetRPM()`. Set the threshold at the intended low limit below
  normal rpm, and `maxRPM` above normal rpm at the colour scale endpoint. Changing
  `RotorShaft.nominalRPM` or `GetMaxRPM()` sets neither gauge value. The light comes on below the
  threshold. The sound also requires `radarAlt > definition.spawnOffset.y + 1`, and its pitch is
  mean rpm divided by the threshold. Check light and sound airborne on both sides of the limit
  (`RPMGauge.cs:27-31,43-58,80-110`, `RotorShaft.cs:139,271-284`).
- **Vortex ring state.** Rebind `VRSWarning.sourceNames` to the rotor shafts. Set
  `warningThreshold` as a factor from 0 to 1. The gauge warns when the mean smoothed
  `GetVRSFactor()` exceeds it, so descent speed is not the input. Light and sound both require the
  height check above (`VRSWarning.cs:31-48,66-89`, `RotorShaft.cs:286-289,563-564`).
- **Propeller.** Set `PropGauge.warningThreshold` to the text colour floor as `RPM / rpmLimit`.
  The gauge ignores its serialized `maxRPM`
  (`PropGauge.cs:23-27,55-65`, `ConstantSpeedProp.cs:475-478,623`).
- **Speed and gear.** Set `SpeedGauge.overspeedThreshold` in m/s (Revoker 580 m/s). Set
  `GearIndicator.speedLimit` in km/h for the raise-gear warning. The lower-gear warning checks for
  speed below 1.5 times `takeoffSpeed`
  (`SpeedGauge.cs:60-77`, `GearIndicator.cs:54-59,70-83,110-120`).
- **Hover.** `HoverIndicator.maxSpeed` in km/h scales and hides the line.
  `AutopilotIndicator.maxSpeed` in m/s only changes the auto-hover icon colour
  (`HoverIndicator.cs:37-53`, `AutopilotIndicator.cs:14-29`).
- **Angle of attack.** Set `AoADisplay.hornThreshold` and `gradientMax` in degrees. Its
  `velocityThreshold` in m/s gates the readout and stall warning. Match the approach `targetAoA`
  and `AoARange` on both `AoABracket` and `AoAIndexer` (`AoADisplay.cs:89-104`,
  `AoABracket.cs:51-53`, `AoAIndexer.cs:76-80`).
- **Controls.** Map each `ThrottleGauge.throttleRegions` entry's `start` and `end` to throttle input
  from 0 to 1. The last region's start places the afterburner mark. Set
  `CustomAxis1Gauge.axisSplitPosition` to neutral and `idleZone` to the half-width around it
  (`ThrottleGauge.cs:22-42,115-118,153-170`, `CustomAxis1Gauge.cs:36-44`).
- **Moving parts.** `NozzleGauge.inputRange` gives signed degrees of pointer travel, independent
  of the actual nozzle angle. `WingAngleGauge` reads the controller limits, so match
  `SwingWingController.displayAngleMin` and `displayAngleMax` to the new sweep
  (`NozzleGauge.cs:106,127-129`, `WingAngleGauge.cs:41-46`,
  `SwingWingController.cs:175-179,207-219`).
- **Engine telemetry.** Set `EngineTelemetry.thrustGauge.maxValue` in N for thrust (text in kN)
  or kW for power. Match `pitchGauge.maxValue` to `GetPitch()` and set `throttleGauge.maxValue`
  to 100 for full input. The rpm needle uses the ratio directly
  (`EngineTelemetry.cs:29-64,206-229`).
- **Status.** Match `StatusGauges.irLevelGauge.maxValue` to the clamped intensity (0 to 12). Set
  `PartStatusDisplay.redStatusThreshold` in hit points for each part (`StatusGauges.cs:28-38,95-96`,
  `PartStatusDisplay.cs:13,52-62`).

## A clone that spawns broken

When a clone's rotor never turns, it spawns with no weapons, or it tumbles in the air or never
finishes initialising, look in `Player.log` for the first exception with `Unit.InitializeUnit` in
its stack, and fix that one first. `Unit.InitializeUnit` raises `onInitialize`, and parts start from
handlers on that event. `RotorShaft` unfolds the rotor from one of them. The first handler that
throws stops every handler after it, so one bad part takes down parts that have nothing wrong with
them. Two causes are known:

- Same-named siblings. Blueprinter patches only the first of two children with one name, and the
  second keeps null references (the same-named siblings entry under [Starting from a donor
  prefab](#starting-from-a-donor-prefab)).
- A donor reference the clone never patched. A `Gun` whose `WeaponInfo` field `info` is null throws
  `NullReferenceException` in `Gun.Awake`, which reads `info.muzzleVelocity`, and again in
  `Gun.AttachToHardpoint`, which reads `info.massPerRound`. Point every such reference at a stock or
  owned asset before the build.

## Faction supply, factories, hangars and spawn paths (0.34.2)

- Aircraft catalog, faction reserves, player restrictions and hangar compatibility are four separate
  systems (`FactionHQ.cs:928-960,1019-1043`; `Hangar.cs:565-602`). Prove ownership, spawn and flight
  separately; a kill-feed line is no proof.
- AI deploys an aircraft only with encyclopedia registration, supply above the player-reserve
  threshold, spare AI capacity and a free compatible hangar (`FactionHQ.cs:912-960`;
  `Airbase.cs:1835-1848`). Supply alone guarantees no sortie.
- Register hangars with Blueprinter's `OpAddAircraftToHangars`; it appends to matching hangars in
  `Airbase.AddHangar`, whatever their faction. `OpAddToEncyclopedia` registers the definition.
  Eligibility does not prove fit: a medium hangar door is about 45.8 by 8 m and the hangar 45 m
  deep. Hangars start closed and open on spawn; a hangar spawn takes an offset and a rest rotation.
  Helipad eligibility also exposes the aircraft to AI spawns.
- A factory adds one unit to its owning HQ's supply per interval and spawns nothing
  (`Factory.cs:115-138,182-196`); it can alternate types. A unit can go to a waiting player's
  reservation instead (`FactionHQ.cs:576-615`).
- Missions store reserves in `factions[].supplies` and factory types in `buildings[].factoryOptions`
  (`MissionFaction.cs:9-15`). HQ loading clears inventory and adds counts; duplicate entries add up
  (`FactionHQ.cs:491-503`).
- `Factory.SetFactory` resolves its type through `Encyclopedia.Lookup` and schedules a repeating
  timer. A second call adds a second timer, and changing the interval field doesn't touch a running
  one (`SlowUpdateExtensions.cs:31-46`). Inferred: change a factory's type in a server-side prefix
  on `SetFactory`, before it schedules.
- Inferred: add stock-mission supply in a server postfix on `FactionHQ.OnMissionLoad`, once per
  inventory reset. Never gate it on `Mission.LoadKey.Group == MissionGroup.BuiltIn`: Customize
  Mission runs a temporary copy of a stock operation, which that check skips.
- Coverage varies: Altercation has no fighter production, Carrier Duel no factories, and most
  numbered scenarios neither reserves nor production.
- An automatic host or join must wait for Blueprinter's encyclopedia registration before prefab
  registration: delay automatic starts until registration plus 1 s, 30 s at most. A mission that
  starts before Blueprinter registers the aircraft needs a restart once content loads.
- Saved supply keys for mod aircraft can drop before registration. Restore missing entries
  server-side after registration, sum duplicates, and leave existing entries alone.
- AI spawning: [game.md](game.md#game-ai).
- Test each spawn path separately: menu preview, menu Fly, mission spawn and AI spawn. The menu
  filters liveries by faction (an empty list throws and exits `SpawnPreview` before the no-collision
  layer is set), preview runs `SetComplexPhysics` without `SetLocalSim`, and `LoadDefaults` picks a
  random livery when nothing is saved. The release pass walks the real menu
  ([release.md](release.md#release-pass-the-players-real-path)).

## Bay doors (0.35.4)

- `BayDoor` turns its own transform about local Z from 0 to `hingeAngle` and drops any Z rotation
  the model had (`BayDoor.cs:52`). Put it on a hinge empty whose Z runs along the hinge.
- A weapon opens its hardpoint's doors for `Hardpoint.doorOpenDuration` seconds. Two exceptions: a
  `MountedMissile` with `bayDoors` of its own opens those instead, for its own `doorOpenDuration`
  (`MountedMissile.cs:112-123`), and a gun opens doors only with `useWeaponDoors` set on its
  `WeaponInfo` (`Gun.cs:710`). At 0, the value a new entry starts with, they never open
  (`Hardpoint.cs:152-162`, `BayDoor.cs:55-77`). All 51 stock hardpoints with bay doors set it: 0.3
  to 1 s on the fighters and bombers, 2 to 12 s on the transports and the Ibis.

## Carrier aircraft

- Only the Compass and the Ifrit have a hook mount, and the Hyperion launches by ski jump
  ([ids.md](ids.md#aircraft)).
- Carrier AI keys on an equipped hook mount; the hook retracts above 100 m/s; the mount needs
  `emptyMass` for the mass it carries. Compare the hook's drag with the aircraft's clean drag. A
  hook approach skips the runway flare. Name the hinge, hook, endpoint and cast point explicitly.
- The landing AI's stock glide path ends about 40 m from the deck centre: log it on a stock aircraft
  before tuning a heavy one's recovery.

## Fuel, stores and drop tanks (0.34.2)

- Put fuel tanks on structure parts; stock drains all tanks proportionally
  ([aircraft-flight.md](aircraft-flight.md#engines-and-fuel-0342)). There is no aerial refuelling:
  refuelling is a ground stop.
- Carry tank mass, position and drag (`Hardpoint.cs:94-96` mount `emptyMass`, `emptyDrag`) in the
  flight model from the first blockout, even when tank art comes last.
- Stock mounts bring rails and racks; mount plug and pylon objects swap visuals; a mount collider is
  not an airframe hit box.
- No stock store feeds its carrier in flight. The `FuelContainer*` mounts are cargo with a ground
  `Refueler` (radar altitude at most 5 m, speed at most 1 m/s; `Aircraft.cs:928-938`).
- Aryx Weaponry Pack: `AryxDropTank : MountedMissile` registers an `AryxDropTankFuelTank : FuelTank`
  proxy, and a global Harmony prefix on `Aircraft.UseFuel` drains external tanks first.
- MiG-29 Fulcrum and SMT: ordinary `MountedMissile` stores plus a plugin ledger moving 30 kg/s into
  internal tanks and taking the same mass off the pylon. The ledger is missing from
  `Aircraft.GetFuelQuantity` (`Aircraft.cs:1028-1035`), so a cockpit fuel total must add it.
- Both reuse stock networked release; `MountedMissile` handles dry mass, drag, RCS and release
  (`MountedMissile.cs:64-112,225-249`). Neither syncs fuel, and no stock or mod precedent does.
  Inferred: the simulating peer flies right, but observers' fuel and mass may differ.
- When external tanks transfer fuel, keep the ledger on the simulating peer: move fuel and the
  matching hardpoint mass together, and return residual mass through the hardpoint before release
  (stock release subtracts the full round mass, and `ModifyMass` has no clamp). For a store on a
  detached hardpoint, check attachment, not ammunition.
- Inferred: fixed wingtip AeroParts with stock `FuelTank` need no code, at the cost of jettison and
  weapon swaps.

## Cargo ramp (0.34.6)

What a cargo bay accepts, and how a vehicle leaves by the ramp or by parachute, is in
[ground-vehicles.md](ground-vehicles.md#airdrop).

`CargoRamp` hinges `rampPart` on `attachedPart` and latches to `latchPart.rb`. `IsOpen` compares
`rampSurfaceNormal.forward` with `attachedPart.transform.up`. Closing checks the position of
`rampLatch` relative to `fuselageLatch` along `fuselageLatch.forward`. Verify that the latch
engages, since `IsOpen` can read false before it does (`CargoRamp.cs:125-136,160-170,238-252`).

## Landing gear

- After moving gear, rebind `aircraft` and `attachedPart`. At the new stance, check the cast from
  `castPoint` along `-castPoint.up` over `suspensionTravel`. If `castPoint` is unset, check
  `bumpStop.transform` instead (0.34.6, `LandingGear.cs:272-282,560,656`).
- `LandingGear` pushes its spring, damper and tyre forces on `attachedPart.rb` alone
  (`LandingGear.cs:656`), from a linecast down from its `castPoint`. Hang the whole rig (hinge, bump
  stop, cast point, wheel) on that same heavy part, as the stock aircraft do (mains on a wing root
  or sponson, nose on the cockpit or nose), never on a light gear-leg part of its own. `JetNozzle`
  does the same with thrust on its `part` (`JetNozzle.cs:409`).
- Since 0.35 the tyre force acts at `castPoint` (`LandingGear.cs:660`, 0.35.4); until 0.34.6 it
  acted where the tyre meets the ground (line 656). A low cast point on a narrow track tips more
  easily.
- A gear leg breaks when its compression passes `maxCompression`, or when it sinks into soft ground
  and the drag passes its limit (`LandingGear.cs:580-587,624`, 0.35.3). Most stock legs set
  `maxCompression` to 0.31 to 0.87 of `suspensionTravel`; at or above the travel, as on the Compass
  and Ibis nose legs, it can't break by compression. It also breaks on contact while the hinge's
  local X angle is above 10 degrees, and Unity reads a small negative angle as nearly 360, so keep
  the extended hinge at 0 as stock does. A larger `contactArea` sinks less: stock is 0.01 to 0.3.
- `extendedDrag` replaces the host part's drag while the gear is down, so include the host's own
  drag in it.
- Stock `LandingGear.GearDoor` takes a transform and two angles, and all doors share one fraction.
  Every stock aircraft holds doors open with the gear down. The art's stowed pose does not set
  runtime motion; match authored hinges to the built ones.
- Animate actuators and suspension links with Unity `AimConstraint`s, as stock airbrakes, the UH-90
  and trucks do; no plugin is needed.
- `LandingGear.BreakWheel` subtracts the break mass from the carrier. Negative gear angles wrap
  through `localEulerAngles.x`.
- Bogie wheels that turn independently need separate wheel objects on real axles.
- Wheel braking uses input, wheel load and grip; there is no per-aircraft brake strength.

## Cockpit systems (0.34.2)

How the cockpit looks and its eye checks are in
[aircraft-art.md](aircraft-art.md#cockpit-and-canopy).

- Stock cockpits (Ifrit, Revoker) pair aircraft-specific interior, canopy and HOTAS meshes with the
  shared `ejectionSeat`. The instruments are stock UI scripts: `MFDAppManager` and `HUDApp`,
  `EngineTelemetry`, `BasicFlightInstruments`, `StatusGauges`, `SystemStatusDisplay`,
  `PylonIndicator`, `CockpitWarningLights`.
- `Cockpit` animates the controls and instantiates the aircraft's tac-screen prefab
  (`Cockpit.cs:62`; `Aircraft.cs:1276`). Several screen regions sample one stock `TacScreenRenderer`
  render texture, a 1024 by 512 canvas. HUD extras are separate UI prefabs linked from
  `AircraftParameters`.
- `CameraCockpitState` attaches the scene camera to `cockpitViewPoint`, hides the pilot and enables
  cockpit renderers (`CameraCockpitState.cs:49`). The aircraft has no Camera of its own.
- Rebind on reuse: `EngineTelemetry` finds its engine by GameObject name (`EngineTelemetry.cs:109`),
  `PylonIndicator` uses hardpoint indices (`PylonIndicator.cs:57`), plus aircraft references,
  `cockpitViewPoint`, `canopies` and `cockpitRenderers`. Drop telemetry panels for engines you don't
  have.
- `Cockpit.Throttle.Animate` rotates local X or translates Z; parent custom lever hardware to that
  transform.
- Keep the screen mesh's UV-to-canvas layout when reusing a tac-screen UI.
- Stock cabin meshes are joined; they are not a switch and gauge kit. Reuse by assembly: interior,
  MFD geometry, canopy, seat, controls, warning strip.
- Reference stock assets instead of shipping extracted ones. Blueprinter excludes stock dependencies
  and patches references at runtime (`ModBuilder.cs:429,452`); the F-99 binds stock `ejectionSeat`,
  `Seats`, `hotas` and `TacScreenRenderer` this way. Prove it with a fresh-import build.
- A working cockpit and MFD needs no DLL: the MiG-21K Koshchei ships one with stock components only.
  The F-99 extends `HUDApp` for custom apps.
- The mod community's Full Fidelity tier asks for breakable parts, a working cockpit with MFD, and
  internal structure. Internal structure means the stock way: internals take damage through their
  section, never separate internal parts or shells
  ([aircraft-damage.md](aircraft-damage.md#model-the-breakup-the-way-stock-jets-do)).

The section on bay doors was suggested by GryphusOne's Unity guide for Nuclear Option.
