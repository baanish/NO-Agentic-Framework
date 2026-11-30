# Writes .cache/probe/formation-<N>.scenario.jsonc: a rendered host and N-1 headless bots in KR-67s (make_formation.py), strung
# out in a column as they join one by one, the host at its tail. Once all are in every peer holds 3,000 m north, then a shot of
# the host from behind with the column ahead, a close one of the host, and one of the game's map.
#   python -I tools/stress/make_formation.py templates/group_airborne.mission.json .cache/probe/formation16.mission.json 16 80 37000
#   pwsh tools/stress/make_formation.ps1; no-agentic run .cache/probe/formation-16.scenario.jsonc --show
param([int]$N = 16)
$peers = @('    "host": { "role": "host", "mods": "clean" },') + (1..($N - 1) | ForEach-Object { "    `"bot$_`": { `"role`": `"client`", `"mods`": `"clean`", `"headless`": true }," })
$hold = @('    { "fly": { "mode": "hold", "alt_msl_m": 3000, "hdg_deg": 0, "throttle": 0.8 } },') +
  (1..($N - 1) | ForEach-Object { "    { `"on`": `"bot$_`", `"fly`": { `"mode`": `"hold`", `"alt_msl_m`": 3000, `"hdg_deg`": 0, `"throttle`": 0.8 } }," })
@"
// $N players in one column of KR-67s: $($N - 1) headless bots and a rendered host at the tail, every peer holding 3,000 m
// north; then the host from behind with the column ahead, the host close up, and the game's map.
{
  "mission": "formation16.mission.json",
  "peers": {
$($peers -join "`n")
  },
  "timeout": 420,
  "steps": [
    { "require": { "path": "net.players", "eq": $N }, "label": "all $N players are in" },
$($hold -join "`n")
    { "wait": { "path": "own.alt_msl_m", "near": 3000, "tol": 100 }, "timeout": 60, "hold": 5, "label": "the host is level at 3,000 m" },
    { "camera": { "mode": "orbit", "target": "own", "distance_m": 45, "hdg_deg": 180, "pitch_deg": 6 } },
    { "wait": { "path": "own.alive", "eq": true }, "timeout": 8, "hold": 4, "label": "the camera settles behind the host" },
    { "screenshot": { "name": "column_from_tail" } },
    { "camera": { "mode": "orbit", "target": "own", "distance_m": 30, "hdg_deg": 300, "pitch_deg": 10 } },
    { "wait": { "path": "own.alive", "eq": true }, "timeout": 8, "hold": 4, "label": "the camera settles beside the host" },
    { "screenshot": { "name": "host" } },
    { "camera": { "mode": "game" } },
    { "camera": { "mode": "map" } },
    { "wait": { "path": "own.alive", "eq": true }, "timeout": 6, "hold": 3, "label": "the map opens" },
    { "screenshot": { "name": "map" } },
    { "camera": { "mode": "game" } },
    { "check": { "path": "net.players", "eq": $N }, "for": 10, "label": "all $N stayed connected" },
    { "check": { "path": "net.error_kicks", "eq": 0 }, "label": "the host kicked nobody" },
  ],
}
"@ | Set-Content ".cache/probe/formation-$N.scenario.jsonc"

