# Cinematic staging

`launch --stage` builds a scene for a screenshot or a clip: it runs a scenario's steps with the player's input locked, then freezes the game at 0x and hands the person the game's free camera. The person frames the shot and takes it; the agent sets up everything that moves.

## Stage and hand over

```
no-agentic launch <scene>.scenario.jsonc --stage [--sound] [--monitor <w>x<h>|primary] [--resolution <w>x<h>]
```

- Every step must pass. A failed step ends the session and nothing is handed over; the run folder's `story.md` names the step.
- The hand-off switches the game's camera to its free state at the pose the last `camera` step left, sets the time scale to 0, releases the input lock and brings the window to the front. The game stays silent unless the launch had `--sound` (MCP `sound=true`).
- After the hand-off `fly`, `act`, `camera`, `time` and `hangar` are refused, the takeover key is off and the idle watchdog never quits the game. `call state` and `call screenshot` still answer. `no-agentic stop` ends the session.
- The game's photo mode (hold Switch View, default L) opens its camera controls: field of view, camera speed and the time slider. Its time stays at 0 until the person moves it.
- `--monitor 3840x2160` puts a borderless window on the monitor of that size, so screenshots come out at that size.
- Set `"hide_join_notice": true` in an offline single-player scenario to stage before the join notice fades without showing the player's name in that notice.
- Keep a script that writes the scene and launches it: a slip of the camera or the time slider can't be undone, and a script makes a retake one command.

## Pose the player

- The scenario header's `"aircraft": "<jsonKey>"` swaps the mission's player aircraft and `"livery": <i>` picks its paint, an index into that aircraft's built-in livery list.
- `fly mode=hold pitch_deg=<deg>` holds a flight-path angle, not the nose: at high altitude and Mach 1 the nose sits about 10 degrees above it. It refuses `alt_msl_m` alongside.
- `throttle=1` is full afterburner.
- `act damage=<part|all> amount=<0..1>` damages the player's parts through the game's own damage; fuel tanks catch fire past a threshold. Fire grows for seconds and soon reads as the aircraft blowing up, so damage late and lightly.

## Move the camera in a video

- A `camera` step during a `video` step is recorded, and `blend_s=<s>` makes it a move instead of a cut: `{ "camera": { "mode": "attached", "target": "own", "distance_m": 30, "hdg_deg": 225, "pitch_deg": 5, "blend_s": 4 } }` swings a chase camera from dead astern round to the left rear quarter over 4 s with the aircraft centred. A second step with `hdg_deg` 135 swings it across the tail to the right rear quarter. `examples/camera/chase_sweep_video` does both in one 14 s clip.
- `fov_deg=<deg>` sets the lens: 20 to 30 degrees pulls a distant aircraft up close, as in the composition below.
- `mode=free x= z= alt_msl_m= look_at=<name>` is a fixed camera that pans to follow a unit past it, for a flyby from a spot on the ground or in the air (`examples/camera/look_at_flyby`).

## Place and steer the others

- `spawn kind=aircraft ... hdg_deg= pitch_deg= speed_mps= livery=<name> hold_fire=true` places an AI aircraft relative to the player's level heading (`back_m` negative is ahead, `down_m` negative is above, `left_m`). `livery` takes a name from that aircraft's own list; a wrong name is refused with the list.
- `ai path=<name> points=x,z,alt_m[,speed_mps];...` flies it through global points, holding the speed with up to full throttle. A point far away along the wanted heading makes a straight leg; give each member of a formation its own point at its slot's offset and they fly abreast.
- `ai unit=<name> hold_fire=true` stops the pilot firing on its own. `ai unit=<name> fire=<s> target=<names> station=<i>` fires on order, and `flares=`, `chaff=`, `jammer=<s>` hold those.
- `ai unit=<name> damage=<part|all> amount=<0..1>` damages an AI aircraft.
- `hold_fire` holds the pilot, not turrets or point defence: an enemy carrying a laser C-RAM still shoots the player's missiles down. Spawn the targets on the player's side to keep missiles in flight; the player's missiles still lock and guide on them.
- Path points are global, so read the player's `own.pos` at the spawn from a rehearsal's trace and lay the points from it.

## Timing

- A head-on scene closes fast: the player at 300 m/s and a formation at 170 m/s close 470 m every second. Set the spawn range from the freeze range plus the closing speed times the seconds from spawn to freeze.
- Anything a mod animates on its own clock (telescoping wings, doors) needs its travel time before the freeze. A rehearsal with a `screenshot` step shows whether it got there.
- Fire the missiles in the last second or two before the freeze, and leave room for the person to move time on: a missile reaches a target 1 km away in about 2 s.
- Label each timed `wait` and drive the holds from the script's parameters, so a retake changes only the timing.

## A good composition: PALA's Last Stand

A player's fighter in full afterburner climbs into a vic of three bombers with a fighter escort, its four missiles in flight.

![PALA's Last Stand: the player's fighter in afterburner, lower left, below a vic of three bombers, with four missile trails](images/pala-last-stand.jpg) Every number below is from the game at the moment of the shot (`call state tier=truth`), relative to the player. The scene froze at mission time 50.4 s, and the person moved the photo mode's time slider on to 50.9 s before taking it.

| Unit | Ahead | Right | Above | Range | Elevation | Speed and heading |
| --- | --- | --- | --- | --- | --- | --- |
| Player fighter | 0 | 0 | 0 (7,440 m MSL) | | | 350 m/s (Mach 1.16) north, nose 24 degrees up, afterburner |
| Lead bomber | 638 m | 12 m | 621 m | 891 m | 44 degrees | 172 m/s south, wings out |
| Left bomber | 871 m | -138 m | 629 m | 1,083 m | 36 degrees | 172 m/s south |
| Right bomber | 895 m | 162 m | 637 m | 1,110 m | 35 degrees | 172 m/s south |
| Escort fighter | 1,103 m | -62 m | 921 m | 1,439 m | 40 degrees | 173 m/s south |

- The missiles were 780 to 1,370 m short of their targets, each in active lock: two fired 2.1 s before the shot and two 1.4 s before.
- The camera: the free camera at a 30 degree field of view, behind, right of and below the player, looking up past its tail at the formation. The player sits in the lower-left third and the formation fills the upper middle.
- Why it works: the long lens (30 degrees) pulls a formation 0.9 to 1.4 km away up close behind the player; the formation sits 35 to 44 degrees above the player, so the camera looks up into it; the missile trails lead the eye from the player to the targets; the targets' wings are fully out, since the scene waited out their 8 s of travel; nothing has hit yet.
- The scene: the formation spawned 5.5 km ahead and 1.9 km above the player at mission time 41 s, flew paths south at 170 m/s, and froze 9.6 s later.
