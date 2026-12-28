# Aircraft art: shape, review, cockpit, moving parts and exports

Covers modelling an aircraft to the stock bar: shape approval, side-by-side comparison with stock,
moving parts, the loadout envelope, internals, the cockpit's look, materials, liveries, markings,
bakes, the time one art pass takes, review images, the blind check before the user sees art, and
exports. Read it before you model, detail, texture, bake or export anything, when an art pass runs
longer than 10 minutes, and before you show art to the user.

The order of work after the shape is approved, with the numbers and mistakes from four aircraft, is in
[finishing-a-model.md](finishing-a-model.md).

## Approve the shape before detail

- When a request adds or changes a shape, layout, mechanism motion or deployable system, first send
  one labelled image: a measured blockout in side, top and front-quarter views (stowed and deployed,
  or a short clip for motion) beside its reference, or a dimensioned section for internal packaging.
- Start detail, export, merge or tuning only after the user's explicit yes. Label anything built
  meanwhile as provisional, with its redo cost.
- Repaints and one-spot fixes skip this.
- Before applying a new texture or material technique across the aircraft, apply it to one
  representative part, show it in game lighting from the player's view, and get the user's yes.
- Reference images refine detail only inside the approved silhouette.

## Match stock detail by comparison

- When the target is "as detailed as stock", render the mod and the stock aircraft from identical
  cameras and light (pilot eye, panel, console, exterior close-ups), and compare relief, materials,
  labels and texel density side by side. Pass only on that comparison.
- Use the [stock triangle counts](#whole-aircraft-triangle-counts) to compare geometry budgets.
  Judge quality from the renders.
- The stock look: faceted hulls, matte grey, markings and panel lines in textures, hinges that hide
  daylight in a cove. Ifrit and Revoker cockpits run about 11k triangles with four 2048 by 1024
  maps. Count material users when budgeting.
- Stock `jet_mechanical` has alpha cut-outs: give broad walls an opaque material.

## Whole-aircraft triangle counts

In Nuclear Option 0.34.6 (Steam build 26327221, Unity 2022.3.62f2), the 13 regular aircraft
prefabs hold 69,520 to 206,779 triangles each. These count authored geometry in the prefab, not
the triangles a rendered frame draws. Use the range for comparison, not as a limit. The
event-only UFO has no LODGroup and sits outside the range.

| Aircraft | Whole | Enabled only |
| --- | ---: | ---: |
| CI-22 Cricket | 69,520 | 54,780 |
| T/A-30 Compass | 84,443 | 72,423 |
| VT-7 Vagrant | 137,722 | 109,551 |
| UH-90 Ibis | 164,316 | 133,270 |
| SAH-46 Chicane | 106,820 | 84,346 |
| A-19 Brawler | 120,964 | 95,647 |
| FS-12 Revoker | 84,289 | 61,771 |
| FS-20 Vortex | 101,761 | 83,241 |
| VL-49 Tarantula | 206,779 | 163,551 |
| KR-67 Ifrit | 114,418 | 91,493 |
| EW-25 Medusa | 147,472 | 113,988 |
| SFB-81 Darkreach | 150,410 | 120,585 |
| Alkyon AB-4 | 160,048 | 125,477 |
| UFO (event) | 45,281 | 45,281 |

**Whole** includes disabled renderers on active objects. **Enabled only** leaves them out, so it
misses detailed interiors such as the Revoker's 11,648 triangles and the Ifrit's 10,651. The gap
between the columns also covers alternate cockpit variants, pilots, mesh effects and some disabled
proxies.

The inventory follows `Encyclopedia.aircraft` to each definition's `unitPrefab` in
`resources.assets`. Each regular aircraft has one enabled root LODGroup. Keep LOD0 and
ungrouped renderers, including the AB-4 cockpit. Skip inactive subtrees, particles,
collider-only meshes and runtime additions. Count each MeshRenderer or SkinnedMeshRenderer
instance, even when several share a mesh. Sum each triangle submesh's index count divided by 3.

To regenerate the table offline, run
[`aircraft_triangles.py`](../scripts/aircraft_triangles.py) from the skill directory with
Python 3.14, UnityPy 1.25.4 and TypeTreeGeneratorAPI 0.0.10. It reads `resources.assets` and the
`Managed` assemblies in place.

```sh
python scripts/aircraft_triangles.py "/path/to/NuclearOption_Data"
```

## Moving parts through their whole travel

- When a part moves or flexes (gear and doors, control surfaces, speed brakes, nozzle petals, bay
  racks, sliding stages, loaded wings), check it shut, mid-travel, fully open, at bump-stop
  compression and at design load, in game and in renders, with the transforms the game animates.
- Run clearance gates on the shipped meshes over the whole authored range with exact queries,
  failing below a stated margin. Use only reachable pose combinations, with stores fitted, at a
  tolerance above seam gaps. Keep each counterexample found as a regression point.
- Sweep colliders only through motion they really make: visible children animate, part-root
  colliders do not. A stiffness bench doesn't bound how far the airframe settles on the runway.
- Attach moving details on a control surface to its child hinge: the surface's base transform and
  its colliders stay fixed, and there is no `HingeJoint`.
- Canopy opening animates a child, while ejection moves the part. Canopy ejection uses the canopy
  frame's local axes.

## The envelope with every loadout

Before locking the shape or authoring stations, run one scripted probe over every loadout
(deployables, conformal and tip stores included) for: tail-strike rotation, tyre and gear-sweep
clearance, hangar and shelter fit with doors shut from the actual hangar transform, store sections
and recess depth, and light visibility arcs. Report visible-mesh clearance and collider clearance
separately.

## Internals

- Following stock leaves few internals: the cockpit tub, gear wells and bays
  ([aircraft-damage.md](aircraft-damage.md#model-the-breakup-the-way-stock-jets-do)).
- When internal parts exist, run one intended-contact matrix in the build: each internal against the
  final skin facets, ducts, bays, wells, cockpit volume and structure members. Fail the export on
  any unintended overlap.
- Test against the built skin meshes (BVH overlap between objects), not the ideal surface: lofted
  skins are faceted, and a part that clears the curve can still poke through the facets.
- After one containment defect, rerun the matrix for every internal. Settle pending structural
  deletions before fitting internals to them.

## Cockpit and canopy

- After any nose, canopy or cockpit change, render from each seat's eye point at the game's field of
  view and run an eye-ray grid: no ray reaches the nose interior, skin, frames or sky through pane
  gaps; glass meets the frames and the nose inside and out; every display stays inside its bezel and
  keeps its aspect; borrowed controls sit on their supports at both travel limits. Check glare at
  several sun angles.
- Build canopy glass from one-sided meshes, an outer layer facing out and an inner layer facing in,
  so the exterior tint shows only from outside.
- Fit a donor cockpit from measured eye and panel positions. Check eye, seat, sill, windscreen,
  ejection path and canopy motion against the visible meshes (glass may have no collider). Check
  stock grips in context.
- An enclosed nose makes the cockpit much darker in game than Blender shows.
- Donor glass carries painted window outlines, opaque UV borders and grime properties (per-renderer
  copies keep `_Cracked_Amount`): check it in game.
- Confirm in game with the framework's cockpit camera
  ([testing.md](testing.md#check-what-the-player-sees)).

## Plan the panel lines

1. Look at today's lines beside a stock aircraft in the same light. On a new mesh start with the
   joints already in the model. Mark loose ends, crossings, thin strips and changes of shade that
   follow nothing.
2. Draw one plan on the whole aircraft, on the same triangles you export. Different diagonals
   through a twisted face can leave a painted line hanging off the skin.
   - Run each frame right round the body. Cut through every part it meets in airframe coordinates
     so the back, sides and belly line up across texture cuts. Do the same for long seams and tail
     joints. Stop at a door that opens in one piece: the frame doesn't cross the opening.
   - Follow the wing spars along the span and ribs across the chord. Break lines at real joints
     such as a hinge. On a large transport, keep hard crosswise breaks at the root and moving
     surfaces. Most ribs show only as faint rows of fasteners under long sheets of skin.
   - End a line on another line or a real edge, never in open skin. A corner or a T shows which
     panel comes off. Don't paint a second seam beside a modelled one: it leaves a sliver.
   - Keep hatches few. Name what each opens onto, such as the oil filler. Keep its outline inside
     one panel so it can open without taking the next panel with it.
   - Round the corners of hatches, doors, access panels and removable covers. Square corners
     concentrate stress around an opening. Fixed seams can meet square. Where the mesh already
     has a square edge, follow it.
   - Give each shade a job, such as a heat shield or a moving surface. A random change of shade
     reads as another joint.
3. Show today's lines beside the plan from above, below and the side, including the wings in
   each position. Key the hatches and shades. **Wait for the user's approval before painting.**
4. Save the approved plan. Try the line weight and shades on one wing, up close and from flight
   distance. Keep seams thin and low contrast: on a large transport the gaps around moving
   surfaces, bare leading edges and dirt streaks over flaps should stand out first. Paint every
   livery from the plan. Check the paint after each bake and stop the build on a mismatch. If
   the layout must change, show the revised plan first.

From the skill folder, use [panel_plan.py](../scripts/panel_plan.py) with Python 3.10 or later
(Pillow for `draw`). Use metres throughout: x right, y up, z forward.

```sh
python scripts/panel_plan.py draw plan.json mesh.csv plan.png --scale 40 --depth 0.002
python scripts/panel_plan.py check plan.json paint.csv --tolerance 0.01
```

- `plan.json` maps names to lines on the skin, for example
  `{"spar": [[-1, 0.25, 0], [1, 0.25, 0]]}`. Follow the surface with straight segments, start
  a new line after a break and repeat the first point to close a hatch.
- `mesh.csv`: one `x,y,z,shade` row per baked skin sample, shade 0 to 255.
  Pick a scale in pixels per metre low enough that the samples fill the drawing. `--depth`
  is how far a line may lie from the front skin at a pixel, in metres. Keep it below the gap
  between skins so a line on top of a thin wing doesn't show underneath.
- `paint.csv`: one `x,y,z` row per skin sample in the painter's line mask, before bleed, without
  rivets or lettering. Don't generate it from the plan as a second copy of the expected result.

Both CSVs have no header. Write every position a texel covers in both files. If two wings share
one UV island, a painted texel has a row on the left wing and another on the right.

`check` samples each segment at most half the tolerance apart, including its ends. It exits 1
if any sample has no painted texel within the tolerance, or any painted texel has no sample that
close. Allow for line width and texel spacing. A gap shorter than twice that radius can pass,
as can paint on a nearby surface. Check both sides by eye. Only a person can judge whether the
plan follows the structure, the breaks and hatches make sense and the shades read well in game.

## Materials, liveries and markings

- When replacing donor meshes, replace every map that depends on UVs (normal, AO, metal).
- A livery swaps colour and gloss but shares the metallic map. Cover every surface with it (satin
  parts, collars, low-detail parts with per-part distance switching), and keep donor masks off new
  parts.
- When placing stencils and markings, choose each location from what it instructs and the real
  reference, project it onto the final model, check margins from openings, hinges and frames, read
  it on both mirrored sides, and give it an explicit up direction.
- `definition.mapIcon` serves the map and plane select (a 30 by 30 slot; on the map its size is 15
  times `mapIconSize`). Stock icons import at 256 by 256 DXT5, white with the shape in alpha.
- Reusing a donor nozzle or engine: mesh origins sit at the throat; the transonic vapour cone is its
  own effect (within about 40 m/s of Mach 1); stock engines spin no fan, so drive fan rotation from
  RPM.
- When generating texture maps with image models, check seams, orientation and pixel alignment of
  every map (59 of 66 companion maps in one set were misaligned).

## Bakes and seams

- Any geometry or transform change means a full atlas repack: pin origins, delay reparenting until
  after unwrapping, and rebake every map.
- Give mirrored pairs one canonical side or unique UVs: mirrored islands duplicate wear and reverse
  lettering, so text gets unique islands.
- Bake moving or detachable assemblies separately from fixed ones.
- Draw panel seams in airframe coordinates on the final 3D skin.
- After a repack, recheck every distance-model face for coverage.
- Far from the origin, record local transforms: float32 spacing is 7.8 mm at 77 km, and
  `Quaternion.Angle` rounds below about 0.16 degrees.

## Keep one art iteration short

A one-part change (a repaint, one added part, one bake rule) reaches the game in about 10 minutes.
When a pass takes longer, time every stage of one run, keep that table in the repo, and remove the
largest cost before the next art task. One aircraft's pass took 42.5 minutes for any change, and its
table showed 14 of them producing maps no later stage read.

- Run per-texel array work (paint, bleed, normal from height) on the GPU. Write it against the NumPy
  API and select CuPy when a CUDA device answers. Install CuPy with Blender's own Python into a
  folder the paint code adds to `sys.path`:
  `<blender>/<version>/python/bin/python.exe -I -m pip install --target <folder> "cupy-cuda12x[ctk]"`,
  then remove the second `numpy` that `--target` pulls in, so Blender's own NumPy stays the one
  imported. Measured on an RTX 4090 with CuPy 14.2.0 under Blender 5.3 (Python 3.13, NumPy 2.3.4):
  one 4096 by 4096 float pass ran 92 times faster than NumPy.
- Prove the GPU backend on the real paint stage before a pass depends on it: run the stage on both
  backends from one input, and compare every map. A smoke test of some array calls passed on a
  machine where the stage then failed to compile a kernel. Cause on that machine: an older CUDA
  Toolkit on `PATH` (12.1) gave CuPy 14 its NVRTC in place of the 12.9 in the `[ctk]` wheels
  (`cupy.cuda.nvrtc.getVersion()` shows which loaded), and loading the 12.9 DLL by hand broke other
  kernels (`argmin`, `any`, `all`, `median`, `bincount`). Keep a switch that forces NumPy, and use
  it for the release in flight.
- GPU maps differ from NumPy maps in the last bit (2.98e-8 on that pass). Name one machine as the
  baker, re-pin every hash-pinned map once when the backend changes, write the backend into each
  stage record, and fail the pass when the baker falls back to NumPy.
- Bake Cycles maps on the GPU (`OPTIX`, then `CUDA`), and on the CPU while the game runs.
- Each stage writes only what a later stage or the export reads. Put review renders and intermediate
  atlases behind a flag that the integrated pass leaves off.
- Build release-only outputs (a livery kit, alternate map variants) behind a release flag.
- Bake each pose's AO only on the parts whose classes keep that pose's value.
- Key every stage record on a content hash of its inputs. A `.blend` file's bytes store addresses
  and change on every save.
- A second machine receives the first machine's built intermediate (the detail blend) and starts
  from there.

## Review images

- Label every review image with its source revision, its renderer and whether it is in the game
  build.
- Before a review starts, check the captures cover every expected sheet from the current revision.
  Make a lower-quality renderer fallback fail loudly.
- After a repack, reload geometry and textures from the same revision before rendering.

## Blind check before the user sees art

The agent that built a piece knows what it is meant to be and reads past what a first-time viewer
sees at once: keys set at an angle to their bezel, a plain block where a mechanism belongs, a panel
that reads as a grid of dots. Before a render or screenshot goes to the user, give every distinct
piece in it to a reviewer that has none of your context:

1. Cut one close crop per distinct piece (each panel, mechanism or view of a part), about 900 px on
   the long side, from the full-resolution image.
2. For each crop, write one or two sentences saying what the object is and what a viewer should
   expect to see. Describe only the intended result: known flaws, earlier versions and fixes stay
   out.
3. Where a stock equivalent exists, cut the matching crop of the stock aircraft.
4. Hand each crop to a fresh session, one crop per session, with only the image, its sentences and
   its stock crop, and ask: does this look like what it is supposed to be, and what is obviously
   wrong?
5. Fix each flaw it names or answer it with a reason, then check the fixed crop the same way. Before
   acting on a "this looks wrong" finding, name what the part is from the design record or the real
   reference. Removing or replacing a part takes the user's yes. One cockpit part hiding another
   from the eye point is how a dense cockpit looks. Three rounds per crop at most: a crop that still
   draws a flaw in its third round goes to the user as it is, with that flaw named.
6. Show the user what the check found, in the chat, with the art: for each flaw, the crop inline,
   what the reviewer said, and what you changed or why you left it. A change the user did not ask
   for arrives with the finding that caused it.

Done when every crop has a reviewer's answer, every named flaw is fixed, answered or handed to the
user after its third round, and the user has seen the list of findings. Your own inspection of each
crop comes first and still counts.

## Exports and builds

- Axes: Blender nose -Y, up +Z; Unity nose +Z, up +Y. Map `(-x, z, -y)`; FBX `axis_forward=-Z`,
  `axis_up=Y`. Check transformed motion, not nominal angles.
- Export contract: uniquely named parts at unit scale with world pivots; hinge empties with local X
  along the hinge and a `<name>_visible` child, surfaces at neutral; convex collider pieces of at
  most 255 vertices; one LOD1 hull per owner.
- Before writing any FBX, assert per part: unit scale, a positive basis determinant, outward normals
  on closed skins, hinge axes and signs, and the open, closed and afterburner poses by transformed
  points. Triangulate faces of five or more vertices, remove loose vertices, and compare each mesh's
  imported bounds with its export record.
- Before exporting the full set, check one representative skin with back-face culling in game, and
  one texture's importer type and format.
- Choose a hinge's open or stowed rotation sign by posing both and scoring the result (a door's free
  edge goes down), not by deriving it per frame by hand.
- Every build input is a committed file or a declared, hash-pinned generated output. A cache key
  covers geometry, policy, code version and required objects, and the build refuses a mismatch.
- FBX and prefab bytes vary run to run and machine to machine (timestamps, random ids, hull splits).
  A hash pins an export you consume, never a regeneration. Before pinning exports, build twice from
  identical inputs and once from a clean checkout and compare geometry hashes and counts. Compare
  regenerated outputs by content or within a measured tolerance; hash only frozen sources exactly.
- When the source changes, regenerate the exports and record the input revision with each generated
  artifact.
- Validate meshes on the built facets and signed volume. Blender's exact boolean reads a mesh with
  inward faces as an inverted solid: check signed volume and flip before every boolean. Mirrored
  copies and lofts are the usual culprits.
- A blended fuselage section (a smooth union of body, intake and fillet lobes) bulges wherever a
  lobe sits within the blend radius of the skin. A lobe that fades out must sink inside the body
  before it is dropped, or the skin keeps a bump or a step where it ends.
- Clip compartments to the skin with a real polygon cut or a boolean intersect against a solid just
  inside the skin; clamping points sideways pushes them out where the body narrows. Lofted cut
  sections need one consistent start point (insert the crossing below the centroid), or neighbouring
  sections twist.
- Compile Unity editor code with `dotnet` against Unity's `Managed/UnityEngine/*.dll` and
  `Blueprinter.Editor.dll` to catch compile errors without a Unity batch build.
- Public-repo hygiene for exports (FBX paths, generated records) is in
  [release.md](release.md#public-repo-hygiene).
