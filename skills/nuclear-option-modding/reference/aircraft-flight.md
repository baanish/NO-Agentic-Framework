# Aircraft flight model, AI parameters and handling

Covers the game's aero model, engines and fuel, high-lift devices, control surfaces, live tuning,
values shipped in multiplayer, AI and autopilot parameters, handling checks, and sizing offline.
Read it before you size, tune or change how an aircraft flies, how its surfaces move, or how the AI
flies it.

Citations and markers follow [aircraft.md](aircraft.md).

## Aero model (0.34.2)

- Each `AeroPart` carries `wingArea`, `dragArea`, and an airfoil index into
  `AircraftParameters.airfoils`. Lift is `q*S*CL`; drag is `q*S*CD + 0.5*q*dragArea`
  (`AeroJob_Math.cs:91-108`). Game `dragArea` is twice the physical parasite CdA.
- The lift curve's sign is the reverse of a textbook's. The angle it is read at is positive when the
  air comes from above, so a wing at a positive angle of attack reads the negative side of
  `liftCoef`, and a negative coefficient lifts. Curve times are radians. Stock curves are 0 at 0,
  negative below it and positive above it; a curve above 0 at 0 pushes the wing down in level flight
  (`AeroJob_Math.cs:95,110`, 0.35.3).
- The game reads per-part area, airfoil and drag, not mesh span or aspect ratio.
- A global Mach multiplier on drag runs from Mach 0.8 to 1.2, peaking at 1.15 at Mach 1 and back to
  1 above Mach 1.2. Beyond that drag is plain v-squared (`AeroJob_Math.cs:99-107,152-166`).
- There is no cross-section or wave-drag term. Area ruling or waisting a fuselage is cosmetic.
- Speed of sound is `Max(-0.005*alt + 340, 290)` m/s, flat at 290 above 10 km
  (`LevelInfo.cs:372-395`). Mach 2.5 up there is 725 m/s. Air density comes from the game's sampled
  curve (`GameAssets.asset:292-342`), not ISA.
- Raising `wingArea` scales airfoil drag along with lift (`AeroJob_Math.cs:94-109`).
- Rotating an AeroPart's lift-normal transform changes the angle its airfoil is looked up at, so a
  moving surface with zero added area still changes lift and drag (`AeroJob_Math.cs:91-109`).
- Keep the reference geometry (chord, lift points, colliders) apart from visible detail: a lift
  point that moves changes handling at constant area, and tessellation changes measurements.
- Airfoil curves (`liftCoef`, `dragCoef`) are baked into 128-sample charts once per mission load,
  for every registered aircraft definition (`Airfoil.cs:14-37`; `JobManager.cs:177-226`). Each
  part's airfoil index resolves to a global chart id once at initialization (`AeroPart.cs:111-117`).
  Respawning rebakes nothing.
- Centre of lift is copied once into the part's job fields and rotated with the lift frame
  (`AeroPart.cs:36,55,486-499`; `AeroJob_Math.cs:126-131`). Trim with the definition's
  centre-of-lift offset, as the stock Darkreach does.
- Aero jobs run only on the copy that simulates the aircraft; remote-simulated copies have none
  (`AeroPart.cs:113-124`).
- Complex physics unparents parts, so find systems through the part list
  ([game.md](game.md#reading-the-game)). Simple physics shares one Rigidbody
  ([aircraft-damage.md](aircraft-damage.md#which-physics-mode-an-aircraft-is-in)).
- `ModifyRCS` and `radarSize` change radar cross-section at runtime, in game units (verified
  readout).

## Engines and fuel (0.34.2)

- `Turbojet` fields: `maxThrust` (public), and private serialized `maxSpeed`, `altitudeThrust`
  (curve), `minDensity`, `spoolRate`, `fuelConsumptionMin` and `fuelConsumptionMax`
  (`Turbojet.cs:6-74`).
- Core thrust is `maxThrust * altitudeThrust(alt)`, cut linearly above `maxSpeed` to zero at 1.2
  times `maxSpeed` (`Turbojet.cs:303-307`). This is a thrust taper, not a velocity clamp. The
  Revoker's `maxSpeed` 493 (`Fighter1.prefab:3885`) gives zero dry thrust at 591.6 m/s; any dry
  thrust at Mach 2.5 above 10 km needs `maxSpeed` of at least 604.
- The afterburner lives on `JetNozzle`: a private `afterburners` array of `Afterburner` elements,
  each with private `thrust` and `fuelConsumption` (`JetNozzle.cs:7-34`). It is added after the core
  taper, ignores `maxSpeed`, and is scaled by `Clamp(density, 0.4, 1)`; its fuel use doesn't fall
  with density (`JetNozzle.cs:391-404`). Its fuel is an increment: raising afterburner fuel 20% does
  not raise total burn 20%.
- The advertised total thrust includes the afterburner (`Turbojet.cs:129-138`). Revoker stock: 95 kN
  core, 50 kN afterburner, core fuel 0.25 to 1.5, afterburner fuel 5
  (`Fighter1.prefab:3844-3889,4992-4993`).
- The Revoker's `Turbojet` sits on the root part and its `JetNozzle` on a child of the tail part.
- The engine lights only while density is strictly above `minDensity` (`Turbojet.cs:253`).
- Fuel is drawn at checks more than one second apart, and `FuelTank` deducts the passed mass
  directly (`Turbojet.cs:317-320`; `FuelTank.cs:217-220`). Fuel fields are kg per check, close to
  kg/s.
- Stock consumption drains every tank proportionally, not external first (`Aircraft.cs:960-977`).
- `FuelTank.Awake` needs a valid `UnitPart` with a parent `Aircraft` and registers at once
  (`FuelTank.cs:89-106`). The fuel-status RPC looks for the `FuelTank` on the damageable's own
  transform (`Unit.cs:2154-2159`): put each tank on its part's transform.
- Detaching a part ruptures its tanks and connected tanks; nothing unregisters them
  (`FuelTank.cs:140-156`; `Aircraft.cs:941-948`).
- The nozzle's `thrustTransform` also creates the IR source (`JetNozzle.cs:287-290`).

## Helicopters (0.34.6)

**Rotor startup.** If the rotor stays still, check
[initialisation](aircraft.md#a-clone-that-spawns-broken) before changing power. On a ground spawn,
`onInitialize` starts unfolding even without hinges. An airborne spawn above the unfolding
threshold sets `unfolded` immediately. Engine torque stays zero while the shaft is disengaged or
`unfolded` is false
(`RotorShaft.cs:254,382-405,428-465,586-605`, Assembly-CSharp build 26327221).

**Hover sizing (inferred).** At the heaviest required load and required altitude, hold the body
stationary in still air out of ground effect. Sweep collective and let RPM and downdraft settle at
each setting. Sum the upward components of all rotor forces at each point. Estimate hover margin
as the largest sustained sum divided by loaded weight, minus one.

- Sample blade lift and drag at local speed and angle of attack, including stall
  (`SwashRotor.cs:301-366`). Average the forces, feed downdraft back into the next calculation and
  apply the resulting force (`RotorShaft.cs:519-562,569-574`).
- Share actual transmission power according to shaft requests (`Transmission.cs:41-66`). Account
  for the torque cap, rotor load and friction as RPM settles (`RotorShaft.cs:586-617`).
- Verify sustained hover, then climb in flight. Track `thrust_n` and `rpm_frac` on the
  `RotorShaft` rows of `own.engines` (`FlightTelemetry.cs:173-196`). `GetThrust` reports only axial
  thrust and `GetMaxThrust` returns zero (`RotorShaft.cs:296-304`).

**Helicopter holds.** On an `AutopilotHelo` aircraft, `fly mode=hold hdg_deg=30 alt_agl_m=150`
asks the game to hover over the starting point at 150 m radar height, nose on 030. Use a height
above 0 and at most 1,000 m. The game sets the collective. Wait for `fly.hdg_err_deg` and
`fly.alt_err_m` to settle. Add `pitch_deg=5` for a nose attitude instead of a position hold, or
replace `hdg_deg` with `face=<unit>` or `x=<x> z=<z>` to aim at a unit or a ground point.
Expect drift in either case (`Autopilot.cs:260-282`, `AutopilotHelo.cs:48-92`).

`fly mode=takeoff hdg_deg=30 alt_agl_m=150` switches to the hover above 20 m.
`fly mode=land` takes no target and parks at a vertical point at the nearest suitable friendly
airbase. Helicopters have no taxi state. The framework refuses `mode=ai` because the combat state
leaves a callback attached. A tiltwing allows only `mode=off`: its waypoint guidance ignores the
aim direction and changes flight assist (`Pilot.cs:269-287`, `AIHeloCombatState.cs:98-101,652-657`,
`AutopilotTiltwing.cs:39-135`).

Check the power margin with a vertical climb, not just a hover from an airborne start. In
`examples/flight/helicopter_hold.scenario.jsonc` the stock Chicane reached 148 m for a 150 m target
at half fuel. With full fuel and the same loadout it held the starting height but peaked near 108 m
after takeoff. `own.inputs.throttle` stayed at 1 as rotor `rpm_frac` fell to 0.95 and the aircraft
sank.

**Handling at speed.** Match donor and clone speed, altitude, load and `physics` mode before each
run. Use `fly mode=off`, then a short `act hold=Pitch value=-1 seconds=<s>` for a snap pull and
release. Run sustained full back (`value=-1`) and full forward (`value=1`) separately. A face hold
can drift and overrides manual pitch (`PilotPlayerState.cs:60-68,128-133`; see "Act, spawn and
restart" and "Flight" in `docs/REFERENCE.md`).

For a one-second step at 1x, see `examples/flight/helicopter_pitch.scenario.jsonc`.
Verify demand and return to zero in `own.ctl.in.pitch`. Compare `own.ctl.out.pitch`,
`own.pitch_rate_dps` and `own.pitch_deg` with the donor through recovery. Watch for flips and
growing oscillations (see "Debug an aircraft's handling" in `docs/WRITING-SCENARIOS.md`).

## High-lift devices and flaps (0.34.2)

- There is no slat or leading-edge-flap type. `HighLiftDevice` adds `deployedArea` to one AeroPart
  and moves or rotates any number of transforms on one schedule, lerped in `FixedUpdate` with no
  Animator (`HighLiftDevice.cs:7-39,82-103`).
- Schedule (`HighLiftDevice.cs:75-103`):
  `speedAmount = clamp01(1 - max(speed - speedDeployed, 0) / (speedRetracted - speedDeployed))`,
  target is `speedAmount + clamp01(|alpha| - alphaMin) * alphaFactor`, position moves toward it at 1
  per second. Alpha is raw local Rigidbody velocity, either sign. A swing-wing position above zero
  clears the speed term.
- `Start` caches the retracted and deployed areas (`HighLiftDevice.cs:75-79`). Editing
  `deployedArea` later changes nothing, and the device rewrites the AeroPart's area while moving.
  Give each device its own AeroPart and transforms, and let no other controller write that area.
- It never switches airfoils. Inferred: extra area raises lift but doesn't improve the stall curve.
- Stock: 18 devices on nine aircraft (0.34.2). The A-19 Brawler (`CAS1`) grows `wing2` from 6 to 8
  m², slides two slats 0.2 forward, and rotates the lift normal from -2 to -8 degrees
  (`CAS1.prefab:45063-45141`). The KR-67 Ifrit (`Multirole1`) has hinged leading edges, 0 to 25
  degrees. Revoker flaps add zero area but rotate the wing lift normal to -4 degrees, so they still
  matter.
- `ControlSurface` with `flap = true` is gear-linked: it drives toward `-pitchRange` while the gear
  is down, at `servoSpeed` (`ControlSurfaceJob_Math.cs:62-78`). None of the 67 stock control
  surfaces enables it. Inferred: independent manual flaps need custom input and multiplayer sync.
- `brakeRange` has no consumer (`ControlSurface.cs:17,145`). Stock split braking uses `maxSplit` at
  idle throttle (`ControlSurfaceJob_Math.cs:77-82`). An airbrake's force (density times v squared)
  passes through the carrying part's joint.

## Control surfaces and mechanisms (0.34.2)

- A control surface's job rotates its visible mesh only (`SetLocalRotationJob.cs:24-29`). It changes
  aero only when that transform also drives a lift normal.
- `pitchRange`, `rollRange`, `yawRange` and `servoSpeed` are copied once into the surface's
  `ControlSurfaceFields` job struct, and the job reads only that copy (`ControlSurface.cs:136-157`;
  `ControlSurfaceJob_Math.cs:52-75`). Component edits after spawn do nothing until respawn.
- The job has no speed term. Speed-scheduled ranges need a mod writing the job fields each tick.
- When a control surface or animated part produces or represents a force, drive the visible mesh and
  the force from one actuator state with real travel time. Stock split surfaces travel about 40
  deg/s and thrust vectoring 70 deg/s.
- Take an actuator's input from the signal the design names. A surface that should follow the pilot
  (drag rudder, nosewheel steering) reads raw pilot input, not the fly-by-wire or damper output:
  filtered yaw on one nosewheel made a 7.1 Hz roll cycle, and rudders fed after the damper
  oscillated.
- `inputSmoothing.y` on the fly-by-wire does nothing. The game writes the smoothed yaw into roll,
  then overwrites it with the smoothed roll (`ControlsFilter.cs:257-258`, 0.35.3).
- Compare candidate fixes in the reproduced closed loop, and confirm in game that the surface
  visibly moves (fans spin, split surfaces open) in each configuration.
- A moving wing or other custom mechanism takes its input from Custom Axis 1, synced through
  `CompressedInputs`. `SwingWingController` and its HUD gauge are the donors.
- Inferred: a one-sided spoiler needs plugin logic. Look for a stock API first.
- For a hands-off attitude hold, use the stock fly-by-wire, which holds attitude. A custom path hold
  was deleted after passing six checks without it being needed.

## Live tuning: write paths and lifecycles (0.34.2)

A tuning file lets you change the flight model between playtests without a rebuild. Each knob has
one of three lifecycles: live (next physics tick), respawn, or mission restart. Write recipes are
inferred from the code paths. Before promising a live knob, trace the value physics actually reads
and when it refreshes.

| Knob | Write | Lifecycle |
| --- | --- | --- |
| `Turbojet.maxThrust` | assign the public field | live |
| `Turbojet` `maxSpeed`, `altitudeThrust`, `minDensity`, `spoolRate` | reflection on the private field (`Turbojet.cs:33-65`) | live |
| `Turbojet` `fuelConsumptionMin/Max` | reflection, both fields | live; tanks change at the next fuel check |
| Afterburner `thrust`, `fuelConsumption` | reflect `afterburners`, then each element's fields; never the nozzle's computed `totalThrust` | live |
| `AeroPart.wingArea` | `SetWingArea(value)` (`AeroPart.cs:132-135`) | live, unless a `HighLiftDevice` owns the part |
| `AeroPart.dragArea` | `ModifyDrag(new - old)`, which keeps damage drag (`AeroPart.cs:226-234`) | live, except on a part carrying gear: a gear cycle overwrites it with `extendedDrag`, so bake final drag into the prefab |
| Centre of lift | set the field and `JobFields` allocation's `centerOfLift` | live; component only: respawn |
| Control ranges, `servoSpeed` | write the surface's `JobFields` allocation, keeping current deflections | live; component only: respawn |
| `HighLiftDevice` speeds | reflection | live |
| `HighLiftDevice.deployedArea` | set it and both cached areas, then `aeroPart.SetWingArea(Lerp(base, base + extra, position))` | live |
| `AircraftParameters` `cornerSpeed`, `takeoffSpeed`, `turningRadius` | assign on the mod's own parameters object | live for later reads |
| `AircraftParameters.landingSpeed` | assign | live for the autopilot; a running landing state keeps its cached value |
| Dry mass | prefab part masses, then `definition.CacheMass()` (`UnitDefinition.cs:131-134`) | respawn |
| Fuel capacity | reflect `fuelCapacity` per tank, `aircraft.RecalcFuelCapacity()` | live capacity; respawn to change quantity |
| Airfoil curves | set before chart generation; keep airfoil order stable | mission restart |

- Job storage: `AccessTools.Field(typeof(AeroPart), "JobFields").GetValue(part)` is a
  `PtrAllocation<AeroPartFields>` (`ControlSurface` has `PtrAllocation<ControlSurfaceFields>`), and
  `Ref()` returns the native storage (`PtrAllocation.cs:34-40`). Write through
  `ref var f = ref alloc.Ref();`. A boxed struct copy does nothing.
- Inferred: apply writes on the main thread before `JobManager.ScheduleJobs`
  (`JobManager.cs:289-330`), check `IsCreated`, and never cache an allocation across destruction.
- Inferred: replace curves in a prefix on private `JobManager.GenerateCharts`, with the aircraft
  already in `Encyclopedia.i.aircraft`, and let the original bake. Calling `Airfoil.BuildLiftChart`
  alone installs nothing.
- Log a readback of each knob after writing it, and check it with one scenario.

## Multiplayer: who simulates, and shipped values (0.34.2)

- Each player's process simulates its own aircraft and the host simulates AI
  ([multiplayer.md](multiplayer.md#how-the-game-networks-0342); `Aircraft.cs:1330-1340`). Whoever
  simulates an aircraft decides how it flies.
- Shipped-values rule: with any remote peer connected, every machine flies prefab values. Tuning
  applies only when one local player is present. Bake the tuning file into the prefab at build and
  log its hash at spawn.
- Inferred remote-peer test: on a server `Server.AllPlayers.Any(p => p.IsConnected && !p.IsHost)`;
  on a client `Client.IsConnected && !Client.IsHost`. Lock while connecting too (`Client.Active`
  includes connecting). Offline play is an active server as well, so server-active alone proves
  nothing.
- Inferred: on locking, restore shipped baselines on every existing aircraft and on later spawns,
  keeping damage contributions. Restoring fields can't replace baked chart arrays, so custom curves
  load only for a mission started offline.
- Every peer needs identical content. Definitions travel as local encyclopedia indices and aircraft
  need registered network prefabs (`DefinitionWriters.cs:7-37`;
  `NetworkManagerNuclearOption.cs:692-711`). Inferred: a host-only install is unsafe.
- Damage ids are assigned by registration order and sent as byte indices (`UnitPart.cs:150`;
  `Unit.cs:765-769`). Inferred: freeze the prefab hierarchy before multiplayer testing.
- Test single player to multiplayer to single player, and cold starts for host-owned, client-owned
  and host-AI aircraft ([multiplayer.md](multiplayer.md#networked-state-a-mod-changes)).

## AI and autopilot (0.34.2)

- AI and the autopilot fly `AircraftParameters`, not the airframe. A donor's numbers make the AI fly
  the donor (Revoker: `maxSpeed` 600, `cornerSpeed` 180, `landingSpeed` 100;
  `Fighter1Parameters.asset:436-443`).
- Combat AI cuts throttle above `cornerSpeed` (`AIPilotCombatModes.cs:771-776`). An interceptor left
  at a fighter's corner speed never runs fast under AI. This is not the fly-by-wire `cornerSpeed`
  inside `ControlsFilter` (`ControlsFilter.cs:86,226-241`).
- The autopilot reads `landingSpeed` directly (`AutopilotPlane.cs:43`). The landing AI caches
  `adjustedLandingSpeed` during its airbase search (`AIPilotLandingState.cs:46,88-110`); rerunning
  that search to refresh it requests runway usage.
- Takeoff and landing AI read `takeoffSpeed` and `turningRadius` (`AIPilotTakeoffState.cs:97,137`;
  `AIPilotLandingState.cs:123-138`). Existing runway reservations aren't recomputed.
- The takeoff AI starts rotation at 0.7 times `takeoffSpeed` (liftoff comes later) and aims about
  9.5 degrees nose-up, so a tail that strikes the runway there makes the crew eject.
- The landing target speed adds 15 m/s per km beyond 500 m from touchdown, while steering compares
  against the unscaled `landingSpeed`. Approach speed scales with the square root of mass over
  `maxWeight`.
- The AI picks bases by `takeoffDistance` and taxis to the nearest runway end whatever its length.
  Check a heavy aircraft's `takeoffDistance` against each runway it may use.
- Before handing a heavy or slow aircraft to stock combat AI, check its assumptions: autopilot
  terrain authority near landing speed, a bombing break-off on slant distance that is unreachable
  above about 18,000 ft, unguided release while still climbing, and radar evasion that dives through
  an altitude profile.
- The AI ejects once 12% of the aircraft's parts have detached (reported). When part counts change,
  recompute what share one lost section represents.

## Handling checks

- A positive static margin or a stable automatic hold does not prove manual flight or a safe
  high-alpha takeoff: fly direct pitch and roll steps.
- Before quoting a ceiling, check elevator and turn margin, not thrust alone: one loaded jet at its
  thrust ceiling had about 1.1 g at full elevator.
- Never gate on `Aircraft.gForce` (cockpit-velocity jitter, gravity left out). Use root-body
  acceleration minus gravity, smoothed over about 0.1 s (reported).
- When jointed parts carry large torques, check the per-part angular-velocity cap (reported 14
  rad/s).

## Stock ranges by class (0.35.3)

Read from the stock prefabs and parameters of build 27560655. Use them to see whether a number is in
the range of its class, not as targets. A range covers every aircraft named in the row.

| Class | Aircraft | Empty mass, kg | Fuel, kg | Wing area, m² | `dragArea` | Wing loading, kg/m² | Thrust to weight |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Light and trainer | Cricket, Compass, Vagrant | 3,100 to 6,111 | 500 to 3,650 | 41 to 57 | 0.39 to 1.10 | 74 to 230 | 0.79 to 1.03 (Cricket 0.42 kW/kg) |
| Drone | Hammerhead | 2,474 | 500 | 21 | 0.43 | 144 | 0.75 |
| Fighter and multirole | Revoker, Vortex, Ifrit | 8,680 to 16,040 | 2,800 to 8,200 | 50 to 123 | 1.33 to 1.86 | 197 to 238 | 0.82 to 0.86, afterburner 1.15 to 1.24 |
| Attack | Brawler | 10,620 | 4,800 | 96 | 0.83 | 161 | 0.44 kW/kg |
| Bomber | Alkyon, Darkreach | 34,100 to 54,311 | 18,200 to 24,998 | 150 to 383 | 5.03 to 6.34 | 207 to 349 | 0.35 to 0.46, Alkyon afterburner 0.58 |
| Electronic warfare | Medusa | 16,580 | 5,500 | 97 | 2.05 | 227 | 0.60 |
| Heavy transport | Mercator | 172,645 | 150,000 | 1,400 | 28.0 | 230 | 0.30 |
| Tiltwing | Tarantula | 28,900 | 8,600 | 144 | 12.75 | 260 | 0.50 kW/kg |
| Helicopter | Chicane, Ibis | 7,300 to 7,550 | 1,050 to 1,400 | 13 to 16 | 1.74 to 3.11 | not used | 0.40 to 0.52 kW/kg |

Wing loading and thrust or power to weight are at full fuel with no stores (computed). Mass, wing
and drag are sums over the aircraft's parts.

| Class | Takeoff / landing / corner speed, m/s | `turningRadius`, m | g limit | Gear spring, kN/m | Joint `breakForce`, kN | RCS | Price, $M |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Light and trainer | 35 to 75 / 50 to 100 / 90 to 160 | 1,000 to 1,250 | 6 to 8 | 150 to 400 | 3 to 100 | 0.12 to 0.5 | 12 to 29 |
| Drone | 100 / 75 / 180 | 1,500 | 12 | 300 to 400 | 10 to 50 | 0.001 | 18 |
| Fighter and multirole | 35 to 100 / 75 to 100 / 180 | 1,200 to 1,700 | 9 | 200 to 500 | 10 to 400 | 0.001 to 0.08 | 65 to 126 |
| Attack | 80 / 80 / 200 | 1,000 | 7.5 | 400 to 500 | 10 to 180 | 0.6 | 36 |
| Bomber | 80 / 90 / 180 | 1,500 to 3,000 | 4 to 8 | 600 to 4,000 | 20 to 1,000 | 0.0025 to 0.01 | 225 to 390 |
| Electronic warfare | 40 / 70 / 120 | 1,250 | 6 | 1,000 | 10 to 100 | 0.006 | 145 |
| Heavy transport | 80 / 90 / 180 | 1,500 | 2.5 | 4,200 to 15,000 | 50 to 5,000 | 20 | 280 |
| Tiltwing | 0 / 30 / 120 | 750 | 3 | 1,200 to 1,400 | 20 to 1,500 | 3 | 118 |
| Helicopter | 0 / 30 / 120 | 750 | 3 to 4 | 250 to 1,200 | 5 to 240 | 0.02 to 0.03 | 30 to 31 |

`breakForce` is the authored value, which the game multiplies by 10, or by 100 on the Mercator's
wing ([aircraft-damage.md](aircraft-damage.md#how-damage-and-joints-work-0353)). The speeds and
`turningRadius` are `AircraftParameters`, which the AI flies by; the g limit is the fly-by-wire's
(`heloFlyByWire.gLimit` on the tiltwing and the helicopters).

## Sizing offline

- A point-mass replica of the game's curves, atmosphere and aero (the formulas above, a `Turbojet`
  taper and the `JetNozzle` afterburner) predicted the Revoker's sea-level top speed within 0.66% of
  the wiki's 1,445 km/h without fitting. Build one from this file before any art.
- It has no pitch moments, trim, fly-by-wire, gear dynamics, stores or structural limits. Its
  approach speed (1.2 times minimum aerodynamic speed) is not a touchdown speed. A projection or
  loopback pass never stands in for a flight.
- Calibrate it against game traces, match the game's update cadence, and record per regime where it
  agrees (one model matched level speed closely and was 21% off in a sustained turn).
- Sweep one knob at a time and keep `dragArea`, core thrust, `altitudeThrust`, fuel rates and
  high-lift area independently tunable.
- Example (tuned, a fighter's first cut): 5,800 kg empty, 2,400 kg fuel, 65 kN core plus 45 kN
  afterburner, `maxSpeed` 760 predicted Mach 2.58 at 10 km and about 300 s of full afterburner.
- From real-aircraft references, keep envelope length, fuselage length and pitot apart, and
  reference wing area apart from visible mesh area. Quote tank capacity per tank or per pair with
  units. Reference geometry doesn't verify game aero.

The stock class table's layout follows GryphusOne's Unity guide for Nuclear Option.
