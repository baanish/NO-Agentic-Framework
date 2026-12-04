# Aircraft damage, joints, colliders and mass

Covers how the game damages, joins and breaks aircraft, how to build breakup the stock way,
colliders, mass and centre of gravity, coordinate frames, and damage skins. Read it before you add
or change a part, collider, joint, mass, damage value, fire or breakup behaviour.

Citations and markers follow [aircraft.md](aircraft.md).

## How damage and joints work (0.34.2)

| Symbol | What it does |
| --- | --- |
| `Aircraft.SetLocalSim` | Picks the physics mode: the simulating copy gets `SetComplexPhysics`, a remote copy `SetSimplePhysics` (`Aircraft.cs:1290-1305`). |
| `Aircraft.SetComplexPhysics` | Gives every part its own Rigidbody (`AeroPart.CreateRB`) and its joints (`CreateJoints`), then resets the root's centre of mass (`Aircraft.cs:1343-1359`). |
| `Aircraft.SetSimplePhysics` | Calls `MergeWithParent` on every part, sets the root mass to `definition.mass` and resets centre of mass and inertia from colliders (`Aircraft.cs:1361-1375`). |
| `Aircraft.CheckPhysicsLod` | Would switch to complex physics within 10 km of the camera and back beyond it, at under 2 g (`Aircraft.cs:1886-1900`). Nothing calls it, so AI the host simulates always runs full joint physics. |
| `AeroPart.MergeWithParent` | Reparents the part to its parent at its attach pose, destroys its joints and its own Rigidbody, and shares the parent's (`AeroPart.cs:514-537`). |
| `UnitPart.ApplyDamage` | Takes the four damage types off `hitPoints`, drives the damage material's `_HitPoints`, spawns damage effects past their thresholds and fragments below `integrityThreshold` (`UnitPart.cs:346-375`). |
| `AeroPart.ApplyDamage` | Also scales wing effectiveness from 0.5 to 1 with hit points, and on the simulating copy sets each joint's break force and torque to `stock * max((hp - structuralThreshold) / (100 - structuralThreshold), 0) * 10` (`AeroPart.cs:542-565`). |
| `AeroPart.CheckAttachment` | Detaches a jointed part once it drifts more than 0.5 m from its attach pose, which is how a broken joint becomes a lost part (`AeroPart.cs:265-280`). |
| `AeroPart.Detach` | Spawns fragments within 5 km of the camera; a merged part first gets its own Rigidbody with the mass of itself and its children (`AeroPart.cs:292-315`). |
| `UnitPart.ModifyMass` | Adds to the part's mass and writes it to `rb.mass` (`UnitPart.cs:270-278`). |

- A part breaks off under load only through its joint, and damage weakens the joint to zero at
  `structuralThreshold`. `CreateJoints` multiplies the authored break force by 10, and there is no
  separate over-G rule. A merged part has no joint, so it never tears off from g, damaged or not;
  unmerge a part once it takes damage if it should.
- A merged part's aero force lands on the shared root body at the root's centre of mass:
  `AeroPart.ApplyJobFields` calls `rb.AddForce` with no position (`AeroPart.cs:636-650`). Its lift
  loses its moment arm. `JetNozzle` and `LandingGear` use `AddForceAtPosition` and are unaffected
  (`JetNozzle.cs:409`; `LandingGear.cs:656`). Merging a locally simulated jet moves force
  application, damping, mass, inertia and damage attribution.
- `ModifyMass` on a merged part overwrites the shared root body's mass with that one part's mass.
  Fuel tanks and stores call it.
- A part that slides or telescopes must update its attach pose, or `CheckAttachment` detaches it
  beyond 0.5 m.
- A powered attachment that must clean up handles both its own detach and `onParentDetached`.

## Model the breakup the way stock jets do

Before adding a part, a collision rule or a damage rule, open the stock donor
(`GameObject/Fighter1.prefab` in the asset export) and do what it does
([stock-first.md](stock-first.md)). Keep the game's damage geometry approach even when the creative
vision pulls elsewhere; depart only when the vision cannot work any other way, and with the user's
yes.

| Stock jet does | Departures that failed |
| --- | --- |
| Each part is a chunk of structure with its skin built in: the Revoker's 28 parts are fuselage, nose, cheeks, wing boxes, intakes, fins and control surfaces. | Skin panels as their own parts round an internal frame and truss: freed panels scraped along the structure instead of falling away, and their many hulls hid the truss from blasts. |
| Fuel lives on structure parts (`FuelTank` on the fuselage and wing parts). The `Turbojet` sits on the root part and the `JetNozzle` on a child of the tail part. There are no duct or equipment parts; internals take damage through their section. | Separate fuel cells, intake ducts, trays and an engine core: a cell freed inside a section that never comes off wedged there, scraping. |
| Jointed neighbours ignore each other through the joint (`AeroPart.CreateJoints` sets `enableCollision = false`), and that ignore ends with the joint; unjointed parts' colliders don't overlap, so a freed part hits the airframe. | A plugin ignoring every pair of the jet's own colliders for good: a loose engine slid out through an intact fuselage. |
| Every part takes its donor armour class. | Toughness multipliers and ordering checks: more tuning each round, never stock behaviour. |

- The detach event arrives about 0.5 s after the joint breaks.
- A part scraping in play throws sparks whenever two of the jet's own bodies touch at 5 m/s or more
  (`AeroPart.OnCollisionStay`). Sparks on an undamaged jet mean colliders overlap; sparks after a
  hit are freed parts striking the airframe, which is stock behaviour.
- Accept breakup from the player's camera: separate the cockpit, eject, and check what the camera
  follows, not only the section-detachment events.

## Trace the damage chain before tuning it

- Before tuning breakup, fire or blast behaviour, trace the chain in the game code: blast trace or
  fire, part health, joint break, parent and neighbour ignition. Separate the parts a trace could
  reach from the ones it hit.
- Then test every damage requirement together on each candidate: retention, parent survival, spread,
  blast response and visible burning.
- A blast fires one fragment line at each collider in range, aimed at its part's transform origin
  (`DamageEffects.BlastFrag`). Each damageable collider the line crosses first adds its `blastArmor`
  times 0.1 m to the distance, damage falls with distance cubed, and the line stops after 10
  colliders (`DamageEffects.FragTrace`). A part built from many small hulls therefore shields
  whatever sits behind it.
- Bullet penetration resumes 0.1 m past a hit, and a ray that starts inside a collider ignores it.
  Collider count is not a hit multiplier.
- Stock tank fire spreads to nearby parts, and parts fall off with full HP once their parent burns
  through.
- Damage queries include trigger colliders and helper boxes: anything with a collider takes hits.

## Colliders

- Give each part one solid convex collider of its section's volume, as stock does. Unity derives
  inertia from colliders and mass and the game assigns none, so a token or thin-slab collider (a
  keel strip, a hinge box) gives near-zero inertia and gaps in hit coverage. Never add separate
  inertia helper boxes: they took bullets and blasts even on the `IgnoreCollisions` layer, and gave
  1.5 to 2.1 times the solid roll inertia.
- A part that must detach or produce aero force needs a collider on its own GameObject.
- Keep a host's colliders clear of every part it has no joint with. Contact offsets add: with
  Unity's default 10 mm per primitive, a pair needs more than 20 mm (a 2 mm offset against a 10 mm
  primitive contacts at 12 mm), plus the joint's flex under load. Or set a smaller offset on the
  jet's colliders.
- Convex hulls fill cut-outs. When colliders wrap concave shapes, measure overlap depth and hull
  thickness.
- When simplifying colliders or LODs, recheck each part's centre of mass, inertia and ground casts.
- PhysX refuses coplanar hulls: reject a hull mesh with fewer than four faces.
- A convex, active placeholder `MeshCollider` must have a mesh (the EjectionSeat placeholder has
  none).

## Mass, centre of gravity and joints

- When an edit moves, adds or removes mass or colliders, the build checks: empty and full-fuel CG
  within the pinned tolerance (state the origin and convention), each mass marker inside its own
  piece, detachable mass positive and below its carrier's at every step of full, partial and empty
  release, every supporting joint against its carried mass and moment with the settling check, and
  the highest-load launch and manoeuvre. Keep Unity-computed inertia.
- Folding a panel or an internal into its section: move its mesh, hulls, mass (keeping the first
  moment, or the CG moves) and its components (`FuelTank`, the engine) onto the host, and delete its
  joint. Fuel sits at its host's marker; ballast changes joint loads.
- When a joint is too soft, change topology or the mass ratio, not break strength: stiffness depends
  on both, and independent bodies flex below their break limits. A PhysX island runs at its highest
  solver iteration count, so raising one part's iterations costs the whole jet.
- A freed body that starts inside a former neighbour gets a large separating impulse (64 to 75 g)
  that breaks healthy joints.

## Frames, origins and the floating origin

- Name the frame and origin of every transform-dependent value (joint anchor, force direction, axle,
  station, CG, cut selection, body pose) in code and briefs. Check it with a rotated spawn or a
  render of the selected geometry before use.
- Pin part origins before detail work. Before moving one, list the joint anchors and hardpoints that
  use it (they move with it) and pin their world positions; measure joint moments at the real
  anchor. Rerun station and collision checks after merging geometry.
- `FloatingOrigin.OriginShift` (the camera's LateUpdate, every couple of seconds at speed) moves
  every scene root and calls `Physics.SyncTransforms`. An interpolated Rigidbody's transform holds
  its render pose then, up to a step behind its physics pose, so the sync sets each body back by its
  own lag: in a 160 deg/s roll, wing boxes landed 80 to 135 mm off the root for one step and the
  joints snapped them into the aft section. Record each body's `position` and `rotation` before the
  shift and put them back, moved by the shift, after it. Leave remote roots alone (interpolation is
  off there, and `ApplySnapshot` queues `Rigidbody.Move`). Size collider gaps only after that fix,
  or the measured flex includes the jumps.
- When rebuilding a body, snap it to Rigidbody poses, never interpolated transforms: one rebuild
  from render transforms produced a 0.9 MN break impulse.

## Damage skins and the damage diagram

- Where holes open, add inward-facing twin triangles, as 8 of 10 stock jets do, and count two-sided
  area once in aero. Set empty atlas space to an alpha that never opens.
- The damage shader opens where `D*(alpha-0.52)+0.02 < 0`, with `D = 1 - HP/100`.
- Register each of a part's renderers in `UnitPart.damageMaterial.renderers`; the skin material is
  slot zero.
- When skin moves between parts, regenerate the damage diagram and its filter too.
