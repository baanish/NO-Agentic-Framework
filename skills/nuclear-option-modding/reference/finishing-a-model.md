# From a plain model to a finished one

Use these steps to finish an approved plain model and compare it with a stock unit. Read them before
you add detail, paint or weather the model. If it still looks low poly, too clean or too dirty,
check the mistakes at the end.

The aircraft settings are examples, not rules:

- The small jet is a single-engine fighter.
- The twin jet is a twin-engine fighter with canards.
- The large bomber and the larger bomber both have big bays and wheel wells. The larger bomber has
  six engines.

For a [truck or ship](#truck-and-ship-surfaces), compare with the stock meshes below. See
[aircraft-art.md](aircraft-art.md) for shape approval, panel lines, baking and export.

## The order

1. Get the plain shape approved, then fly, drive or sail it in game.
2. Fix shading, gaps and facets on the plain model.
3. Measure texture density, smoothness and brightness on a stock unit of the same class.
4. List each detail and its purpose on one sheet. Get it approved with the panel plan.
5. Paint one part, then one livery. Get approval in game before painting the other liveries.
6. Add relief in the normal map, then tone and gloss, then wear.
7. Add geometry only where a texture can't do the job.
8. Compare the new build with the old build and the stock unit in game. Count triangles and measure
   frame time once.

All four aircraft needed rework. One bomber needed a second full bake after its first flight led to
changes to the back and wing angle. The twin jet's first coat of paint hid none of its shading
faults, so the fixes came after painting. On the small jet and the bombers, writing the purpose
sheet after painting meant removing finished details.

## 1. Know when the shape is ready

Start adding detail when all of these are true:

- The user has approved the untextured views. See
  [approve the shape](aircraft-art.md#approve-the-shape-before-detail).
- The plain model has moved in game, and no questions about its shape remain.
- The model has no holes or inside-out faces, and every moving part clears its neighbours. Check
  this in game: Blender draws both sides of a face and the game doesn't, so one inside-out beam
  showed only there.
- Every face that needs detail has real texture space, including bays and wheel wells. If faces
  share a single texel, you'll need a new layout to add detail.

Then remove the low poly look, in this order:

1. **Outline.** Add triangles where the outline shows against the sky. The large bomber's body went
   from 32 to 64 vertices per ring. Add segments to small round parts until no facets show close up.
   Flat areas need few. A new grid cut the small jet's skin from 56,000 triangles to 27,000.
2. **Joins.** Blend shapes where they meet. Avoid butt joints, steps and creases. The large bomber's
   build flagged kinks over 5 degrees in the outline and measured the crease at each join. No join
   could be worse than on the plain model.
3. **Smoothing.** Shade smooth and mark edges sharp only above a chosen angle. The small jet used
   40 degrees and the twin jet 33 to 40. The large bomber used 50 with face-area
   weighted normals. The larger bomber used 38 by default. On a true curve, take normals from the
   curve, not the facets.
4. **Bevels.** Bevel edges that catch light. None of the four used one size everywhere:

   | Edge | Bevel |
   | --- | --- |
   | Ends of flaps and control surfaces, larger bomber | 20 mm |
   | Wing panel ends, large bomber | 6 mm deep, 40 mm wide |
   | Tail surface ends, large bomber | 6 by 12 mm inboard, 20 by 45 mm at the tip |
   | Cockpit boxes, large bomber | 3 mm, one segment |
   | Cockpit keys and push buttons, small jet | 0.8 mm and 1.15 mm |

When you fit a frame or post to a new edge, keep its old corner normals. One refitted post kept its
outline but shone because its normals turned towards the sun.

## 2. Give every detail a purpose

Before painting, give each detail a row on the purpose sheet. Build only what you list:

| Item | Size | Where, and what it sits on | Purpose | Decision |
| --- | --- | --- | --- | --- |
| Fuel filler cap | 0.32 m | Upper wing, 33% chord, between the 28% and 48% spars | Ground refuelling | Keep |
| Flap drive cover | 0.46 by 0.32 m | Lower wing, between two flap tracks, ahead of the rear spar | Reach the flap drive | Add |
| Cooling grille | 0.82 by 0.60 m | High on the side behind the cockpit | None: the equipment and its door are lower down | Remove |

- Position details using the model's frames, spars, tanks, hinges and bays. Check photos of real
  examples of the same kind for the number and size of covers.
- Check each label against the fitting, not the bay behind it. A FUEL mark needs a filler, not just
  a tank.
- Start each streak at a real vent, hinge, fastener or nozzle. Follow the airflow.
- Change tone at a real joint. If one skin sheet crosses two meshes, keep its tone across both.
- Delete any item you can't explain. All four aircraft lost hatches, vents or labels this way.
- Also send a picture of the sheet with a letter on each item. Put panel lines on the plan in
  [aircraft-art.md](aircraft-art.md#plan-the-panel-lines).

## 3. Normals and textures first, geometry second

The last skin pass on each of the four aircraft added no triangles. On the small jet and the bombers
it also kept every map the same size.

### Measure the texture density first

On both the body and the wing, divide a mapped edge's length in texels by its length in metres.
The result tells you how much detail the texture can show:

| | Skin map | Texels per metre | Main joint | Joint in texels | Joint darkness |
| --- | --- | ---: | ---: | ---: | --- |
| Small jet | 4096 | 275 | 8 mm | 2.2 | Set by eye |
| Twin jet, first release | 4096 | 193 | 17 mm | 3.3 | 40% |
| Large bomber | 4096 | 60 | 27 mm | 1.6 | 30% |
| Larger bomber | 4096 | 55 | 27 mm | 1.5 | 30% |

- Joint widths vary with texture density. Lines about one texel wide fade out. The small jet's old
  joints were 1.34 texels wide and nearly vanished at 25 m.
- On the twin jet, cover lines were two thirds as wide as the main joint, with a minimum width of
  2 texels and 70% of the main joint's darkness.
- At 60 texels per metre, a 12 mm screw head spans 0.7 of a texel, too little to draw. The bombers
  used heads near 23 mm and let the rows fade with distance.
- Stock jets measured 108 to 132 texels per metre.

### Truck and ship surfaces

Measure each material separately. These are stock mesh sections in `resources.assets` on 0.35.4
(build 27635720), not whole units or settings tested in game. For each mesh and material pair,
sum triangle area in UV0 scaled to colour-map pixels, divide by summed triangle area in square
metres at prefab scale, then take the square root. Count reused UVs on every face. This gives an
average density; use the edge method above for a particular seam.

| Prefab | Mesh / material | Colour map | Texels per metre | Triangles |
| --- | --- | ---: | ---: | ---: |
| `HLT-M` | `HLT_chassis` / `HLT_skin` | 1024 square | 95 | 2,094 |
| `HLT-M` | `HLT_container` / `HLT_container` | 512 square | 61 | 924 |
| `Truck2-MLRS` | `truck2_3axle` / `truck2` | 1024 square | 90 | 2,122 |
| `Truck2-MLRS` | `truck2_wheels` / `truck2` | 1024 square | 103 | 200 |
| `Truck2-MLRS` | `truck2_wheels` / `truck_tire1` | 256 x 512 | 300 | 400 |
| `PatrolBoat1` | `patrolBoat1_main` / `PatrolBoat1` | 1024 square | 35 | 732 |
| `Destroyer1` | `destroyer1_hull_CF` / `destroyer1_plating` | 1024 square | 105 | 408 |
| `Destroyer1` | `destroyer1_hull_CF` / `destroyer1_deck` | 1024 square | 55 | 10 |

Use those differences to plan the close and far views (suggested checks, not tested finishes):

- **Wheels.** `Truck2-MLRS` draws the wheel mesh three times. The table counts one pair. Keep the
  tyre outline round, put tread relief on the tyre map and check all axles at
  [rest height](ground-vehicles.md#suspension). A larger cab map won't sharpen the tread.
- **Plates and decks.** Keep a real plate corner sharp instead of smoothing it like a wing join.
  A 20 mm line on the two destroyer sections above averages 2.1 texels on the plating but only
  1.1 on deck. Check the deck from above before darkening every joint.
- **Railings and waterline.** Model the gaps you see against the sky. At the
  [far model switch](ships.md#far-model-and-texture-budget), check whether the rails turn into a
  solid stripe. Check the waterline broadside at rest and in a turn before painting a wear band.
  Use the [floating hull](ships.md#float-the-hull), not the model origin, as the reference.

### Build the finish in this order

1. **Flat faces.** Keep panel faces flat in the normal map. Turning paint grain into bumps made a
   whole aircraft look rough.
2. **Joints.** Keep the groove inside the line. A shallow groove 0.20 texel deep worked for a joint
   3.3 texels wide. Reduce depth proportionally for narrower joints. Skip the groove where the mesh
   already has a gap.
3. **Fasteners, covers and pockets.** Use relief instead of outlines. Recessed pockets in
   the normal map replaced dark lines on the wheels.
4. **Tone and gloss for each sheet.** These differences show at a distance. Darker lines can't
   replace them.
   - The small jet used 1.6% variation in body tone after 4.5% made the body look like a grid.
   - The large bomber's paint settings gave up to about 5% variation between body sections.
   - On the small jet, the middle 90% of paint samples all had the same smoothness, 0.40. The stock
     jet ranged from 0.28 to 0.62. Uniform smoothness was the main measured cause of the small jet's
     flat look.
5. **Wear.** Put rubs on covers' opening edges, dirt at joints, streaks behind vents and hinges,
   and heat at the nozzle. Vary wear with seeded noise. Repeating grain left stripes on a wing.

### Set the contrast beside a stock unit

- Don't draw dark outlines. Define edges with shape and a soft shadow. A gear door seam 51% darker
  than the paint beside it
  looked drawn on. At 9% it looked right. The same fix replaced a black line and pale rim on a fuel
  tank edge.
- Match the spread of values. The twin jet's nozzle looked too uniform until its fine variation rose
  from 0.54 to 3.09 levels out of 255. The stock nozzle measured about 3.01.
- Compare low, chosen and high settings in one picture. On the bombers, low wear made no visible
  difference. High wear made the panels patchy and the vents too dark.
- Check each livery. An edge that stood out on grey vanished on black and needed its own highlight
  and shadow. Set each label's contrast against the paint under it.
- Use the stock unit only for measurements and comparison. Don't copy its texture into yours.
- None of the four cases measured the contrast of stock panel lines or wear. The contrast settings
  came from visual comparisons with a stock unit or an earlier build.

The bombers' first finish was too faint to see at flight distance. Stronger tone and gloss fixed it.
The twin jet's first finish was too busy. Returning to the approved lines fixed it.

### Add geometry only for these

- **The outline:** a lip, a rim or a real gap seen against the sky.
- **Depth inside an opening the player looks into:** the larger bomber's four open bays and three
  wheel wells got ribs, pipes and lamps for 3,674 triangles on top of 256,314. The large bomber's
  bays got
  paint alone.
- **Parts that move.**

Larger maps cost memory. Increasing one BC5 normal map with mips from 4096 to 8192 adds 64 MiB.

## 4. Check it in game

Use Blender renders to compare ideas, then judge the result in game. Joints that looked clear in
renders were hard to see in flight.

1. Write one scenario to freeze the unit and capture every view. Run it on the old build, the new
   build and the stock unit. Change the build path in `plugins` between runs. For stock, remove
   the mod entry and set `aircraft` to the stock key for a player aircraft. For a truck or ship,
   change the type in the mission or `spawn` step instead. Use its `UniqueName` or spawn name
   as the camera `target` and check `truth.units.<name>.alive` instead of `own.alive`. Keep the
   comparison mission to 32 named units or fewer. In a larger mission, `truth.units` can omit
   the target even if the camera finds it, so the wait below can time out. Keep the shot names
   and cameras the same.

   ```jsonc
   { "freeze": {} },
   { "camera": { "mode": "attached", "target": "own", "distance_m": 22, "hdg_deg": 217, "pitch_deg": 15, "fov_deg": 33 } },
   { "wait": { "path": "own.alive", "eq": true }, "timeout": 13, "hold": 3, "label": "the camera settles" },
   { "screenshot": { "name": "rear_quarter", "hide_chat": true } },
   { "camera": { "mode": "game" } },
   { "unfreeze": {} },
   ```

   [freeze_capture.scenario.jsonc](https://github.com/baanish/NO-Agentic-Framework/blob/main/examples/camera/freeze_capture.scenario.jsonc)
   is a complete example. For an enemy, wait for an accurate track before attaching the camera.
   To centre a part, give `attached` its position in metres from the unit's origin: `aim_x_m`
   right, `aim_y_m` up, `aim_z_m` forward. Omitted axes are zero. The camera follows that point
   as the unit turns, not a turret's own rotation. To keep the view after a unit dies, use a
   `free` camera without `look_at`.
2. Use noon light, clear weather and High textures. Set `timeOfDay` in the mission file. Low
   textures and shade have both made good paint look wrong. For a belly or bay, turn the unit to
   the sun and leave the paint alone.
3. Start at the player's usual viewing distance, then take close shots. The twin jet used 22 m and
   13 m. The small jet used 25 m, 8 m and about 3 m. The bombers used 150 m, whole-aircraft views
   and close views.
4. Compare two or three finished runs side by side with
   [screenshot_strip.py](https://github.com/baanish/NO-Agentic-Framework/blob/main/tools/screenshot_strip.py)
   in the framework checkout (Pillow 10.1+). Give each run a label and its folder. This example
   crops shots taken at `--resolution 3840x2160` (left, top, width and height in pixels):

   ```sh
   python tools/screenshot_strip.py review --run Old <old-run> --run New <new-run> --run Stock <stock-run> --crop 1352 500 1136 1160
   ```

   Open `review/rear_quarter.png` and the other sheets at 100%. Omit `--crop` for whole frames.
   Two checks missed bad seams in smaller pictures.
5. Compare the new maps with the old ones. List every texel that changed outside the intended areas.
6. Do the [blind check](aircraft-art.md#blind-check-before-the-user-sees-art), then show the user.
7. Compare like counts: [whole aircraft](aircraft-art.md#whole-aircraft-triangle-counts) or
   [matching truck or ship sections](#truck-and-ship-surfaces).
   Measure frame time once on the final build. See [performance.md](performance.md).
   The bombers ran uncapped with 12 aircraft for 15 seconds with the bays shut and 15 with them
   open. The build order was old, new, new, old. The test showed no clear cost. Two runs of the same
   build differed by up to 1.5 ms, so a smaller difference proves nothing. One pair of runs on the
   twin jet showed 214 fps before and 217 after, no measurable change.

## 5. Mistakes made, and what fixed them

**Shape and mesh**

- Starting detail before studying a stock aircraft meant stopping to do the research and starting
  again.
- A vent poked through the wing after the wing angle changed. Recheck every fitting when a
  neighbouring part moves.
- A borrowed part kept a piece that fitted only the original model. Hide one part at a time in game
  to find it.
- A dark slash under a wing was baked shadow. Fix the occlusion map, not the paint colour.
- The distant model lacked a new material. Apply it at every level of detail.

**Detail**

- Remove hatches, vents and labels with no purpose, or move them to the parts they serve.
- Seven covers made a wing look busy. Three were enough.
- If the body looks like a grid, narrow the joints and reduce contrast and tone changes between
  sheets.
- Heat stripes appeared far from the engines. Start them at the nozzle.
- Two mounts were drawn in a bay with one. Count the real mounts first.

**Textures**

- If rivets are smaller than a texel, double the map or use fewer, larger heads.
- Generating the whole texture sheet as one image flipped a number upside down and broke the colour
  at seams. Generate a plain base and place markings by script.
- Paint landed in the wrong place because the texture layout no longer matched the shipped mesh.
  Compare the layouts before repainting.
- Baking over a finished map doubled the wear. Always bake from clean originals.
- Uneven texel density made a seam look dotted. Set its width using the density at that seam.
- The same gradient on every nozzle blade looked uniform. Vary the brushing, soot and worn edges.
- The damage texture could tear open along new joints. Keep its holes off joint and fastener texels.
- Moving panel lines left painted lines 40 cm from the grooves on older player-made liveries.
  Mention the offset in the release notes.

**Checking**

- A check of normal strength counted the map's empty space, so it read 13% of texels tilted more
  than two degrees. The true figure was 2.6%. Measure used texels only.
- Bays looked too dark in shots taken in shade. Turn the aircraft towards the sun and leave the
  paint alone.
