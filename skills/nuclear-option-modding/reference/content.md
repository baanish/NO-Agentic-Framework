# Blueprinter content

Covers Blueprinter content mods: weapons, mounts, identities, models, icons, materials and balance.
Read it before you build or change a `.nobp` content mod. Installing the toolchain is in
[setup.md](setup.md#blueprinter-content-mods-unity-blueprinter-and-blender). For units, see
[aircraft](aircraft.md), [ground vehicles](ground-vehicles.md) or [ships and boats](ships.md).

Observed with Blueprinter 2.0.1 to 2.1.1 and Unity 2022.3.62f2 on game 0.34.2 and 0.34.3. From 0.35
the toolchain is Blueprinter 2.2.1 and Unity 6000.3.28f1; moving a mod to it is in
[port-0.35.md](port-0.35.md).

## Toolchain

- Pin the Unity editor (exactly the game's version, 6000.3.28f1 from 0.35) and the Blueprinter
  editor revision. An installed editor doesn't establish compatibility.
- Set up the project through `Blueprinter` > `Project Setup` in the order
  [setup.md](setup.md#blueprinter-content-mods-unity-blueprinter-and-blender) gives. Copying a
  generated game package from another project alone failed to register `MissileDefinition`.
- Don't trust a returning editor call. Import and build APIs return void and only log failures;
  require the success log line, the expected artifact, and resolved references.
- AssetRipper GUIDs change between fresh exports. Rebind external references by identity, and prove
  the build in a fresh project with no copied `Library`, `Generated`, `BlueprinterCache`, or
  `ProjectSettings`.
- Resolve every reference mapping before applying a source import; the API accepts unresolved ones
  and warns afterwards.
- Build the recursive stock dependency set before patching shaders or suppressing errors; 81
  dependencies cleared compute-shader and Lit errors without shader edits.
- Keep extracted game assemblies, stock bundles, and caches local and unshipped. A template's
  license doesn't cover extracted game content.
- A release build consumes reviewed, committed assets and leaves the tree clean. A build that
  regenerated Unity object ids left source dirty.
- CI can check source only; Unity asset builds run on a prepared local PC.

## Identities

- Take `jsonKey`s and hardpoint registrations from the real definitions and prefabs. Blueprinter
  hardpoint operations index `WeaponManager.hardpointSets` (zero-based), not individual hardpoints.
  Find mount keys from the live catalog.
- Give every cloned definition, info asset, mount, prefab, and network identity a new id, and
  reconnect each owned reference. Remove an obsolete seeker rather than leaving two on a prefab.
- Give siblings addressed by patch paths distinct names; `Transform.Find` resolves duplicates to the
  same object.
- Package a custom guidance DLL with its `.nobp` files as one folder, and omit `extends` for a mixed
  DLL and content package so the whole folder toggles together.

## Models, icons, and balance

- Prove registration, mounting, launch, guidance, and play with development art before final art.
- When a weapon's size or motor changes, audit colliders, LOD bounds and membership, trail and
  particle timing, launch and loop audio, and winding. Stock constants copied from the donor weapon
  were wrong twice.
- Export weapon models through the checks in [aircraft-art.md](aircraft-art.md#exports-and-builds):
  the game draws one-sided faces, and Unity drops self-crossing or bent n-gons that Blender accepts.
- When remapping materials, remap only the slots the mesh uses; an unused slot adds an asset
  dependency.
- When a material variant must change a stock texture property, change it on the aircraft's runtime
  material copy: Blueprinter failed to patch `m_TexEnvs` for stock textures (2.x).
- Use stock-supported material setups, and judge every material in game, never from a Blender or
  Unity preview.
- Draw icons as light line art on black; the game tints light pixels green. Black on white rendered
  as a solid green block, and a raw mesh trace was unreadable.
- Compare new equipment beside stock at close range in game. Blender previews can't run the game's
  shaders; check UVs, atlas regions, faction tint, and mounted clearance.
- Before designing a weapon, check whether stock equipment already fills the niche, and weigh cost,
  capacity, detection, drag, RCS, and carriage penalties.
- Label calculated speed, range, and delta-v as estimates until tested in game. Rebalance
  propellant, wet and dry mass, and mount mass together with thrust.
- Write equipment descriptions in the game's terse style.

## Missile mounts and rails

For a `MissileLauncher` on a truck or ship, use [launcher racks](ground-vehicles.md#launcher-racks)
instead. The slide below is for `MountedMissile`.

- `MountedMissile` rail direction, length, speed and delay set the slide before the missile spawns;
  a stock-style downward rail gives ejection before ignition. Motor delay is set per missile type.
- `RailLaunch` hides the missile child but leaves the rail.
- Release spawns a new round on every peer through `Spawner.SpawnMissile`; `Missile.StartMissile` is
  the hook to copy a livery onto it.
- Test a release across fuel states, attitudes and both wingtips: a rolled wingtip inverts a shared
  mount.
- When a custom conformal mount is needed, copy the stock missile's `WeaponInfo`, mass, drag and
  RCS, and replace only the visible rail.
- A saved playable mission needs native mission units; runtime-spawned missiles don't carry into it.
