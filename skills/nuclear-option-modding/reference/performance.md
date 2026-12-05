# Measuring frame cost

Covers measuring what a mod costs per frame and comparing two builds or settings fairly. Read it
before you quote any frame time, FPS or speedup. Measure frame time only when the diff adds or
changes per-frame work. How to keep hooks cheap is in [patching.md](patching.md#hooks); UI
techniques are in [ui.md](ui.md#unity-ui-performance).

## Measure with the framework when you can

The framework's `slices` step measures a setting's per-frame cost in interleaved on and off slices
and refuses a capped game. Use it first:
[docs/WRITING-SCENARIOS.md](https://github.com/baanish/NO-Agentic-Framework/blob/main/docs/WRITING-SCENARIOS.md),
section "Measure a per-frame cost in interleaved slices".

An offline bench with stubbed Unity types measures the stubs, not the game's mesh and text work,
and misses a type error the game would throw. Prove a gain in the game with a `slices` step on the
mod's own setting.

## Any other comparison

- Before any frame-time comparison outside the `slices` step, confirm the game runs uncapped (VSync
  off, and launched with `--uncapped` or `-limitframerate 1000`; the game's parser drops `-1` and
  keeps its 60 fps cap. A `frames` event's reported `fps_cap` of `-1` does mean Unlimited) and match
  both sides on aircraft count, player aircraft, mission phase, build and method. Reject a
  difference whose two sides were measured under different loads.
- A run with `--potato` (cut graphics for a weak GPU) measures a different game: compare its frame
  times only with other `--potato` runs, and never judge a picture from one. `--headless` draws no scene at
  all: compare its frame times only with other `--headless` runs.
- Measure whole frames: mod off, mod on and idle, a typical load, and a stress load. Plugin timers
  alone miss canvas, text, mesh and draw-call cost.
- Measure conditions interleaved, never in sequential blocks while flying: drift lands on whichever
  runs last. Use 2 s slices (tuned), reverse the order every other round, and pool each condition's
  slices.
- Use controlled, interleaved comparisons and a fixed load for the final validation of a change.
  While diagnosing, one short matched on and off pair is enough.
- Keep the stress load identical between runs, and measure a typical load for the feature beside it
  (for one map mod, 11 shapes typical against 71 stress (tuned)). The stress load alone says little
  about what players see.
- Time canvas work apart from scripts by wrapping `PostLateUpdate.PlayerUpdateCanvases` and
  `PlayerEmitCanvasGeometry` in the player loop; in one UI mod about 4 ms of heavy-load frame time
  (tuned) fell outside the script timers.
- `ProfilerRecorderHandle.GetAvailable` (Unity 2022.3) records batches, SetPass, draw calls and
  vertices in a release player; `Canvas.*` markers are not available.
- Switch the mod off for a test through a runtime flag, never a saved setting, and restore the map
  on error.
- When profiling an aircraft, count physics shapes, bodies, overlapping bounds and renderers
  separately (a stock jet has about 35 collision shapes), read collider counts at runtime rather
  than from the prefab, and separate per-aircraft cost from the plugin's global cost.
- Label every number with its workload and machine. One machine's result is evidence, not a budget.
