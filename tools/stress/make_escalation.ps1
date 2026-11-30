# Writes escalation-<N>.scenario.jsonc: Escalation with a rendered host at Sandrift and N bots (the first $Headed windowed, the
# rest headless), each joining at its own airbase on both sides as a player does, each in the next of $Types, and flying one
# sortie as soon as it is in ("sortie": true): the game's taxi AI to the runway, takeoff, then the game's combat AI.
# The host flies a full sortie by script: taxi, takeoff, the combat AI on one unarmed enemy truck, then landing and taxi off.
# The mission is the game's own, so it is extracted on the player's PC and never committed (UnityPy in a venv under .cache):
#   python -I tools/stress/extract_mission.py "<game>/NuclearOption_Data" .cache/probe/builtin Escalation
#   copy .cache/probe/builtin/Escalation.mission.json .cache/probe/escalation.mission.json
#   python -I tools/stress/set_allowance.py .cache/probe/escalation.mission.json 400   # joining players afford more than a CI-22
#   pwsh tools/stress/make_escalation.ps1; no-agentic run .cache/probe/escalation-6.scenario.jsonc --show
# Six bots leave the host's sortie room in the 590 s cap: each peer joins about 25 s after the last.
param([int]$N = 6, [int]$Headed = 3, [string[]]$Types = @('Fighter1', 'COIN', 'Multirole1', 'SmallFighter1', 'trainer', 'EW1', 'CAS1', 'Multirole1'))
$bases = @(
  @('Boscali', 'North Boscali Airbase'), @('Primeva', 'Dustbowl Highway Strip'), @('Boscali', 'Maris Airport'), @('Primeva', 'Agrapol Airbase'),
  @('Boscali', 'K92 Highway Strip'), @('Primeva', 'Vigil Cay Naval Airbase'), @('Boscali', 'South Boscali General Aviation'), @('Primeva', 'Sandrift Airbase'))
$peers = @('    "host": { "role": "host", "mods": "clean", "spawn_at": { "faction": "Primeva", "airbase": "Sandrift Airbase", "aircraft": "COIN" } },')
for ($i = 1; $i -le $N; $i++) {
  $b = $bases[($i - 1) % $bases.Count]
  $peers += "    `"bot$i`": { `"role`": `"client`", `"mods`": `"clean`", $(if ($i -gt $Headed) { '`"headless`": true, ' })`"sortie`": true, `"spawn_at`": { `"faction`": `"$($b[0])`", `"airbase`": `"$($b[1])`", `"aircraft`": `"$($Types[($i - 1) % $Types.Count])`" } },"
}
@"
// Stress test: Escalation with a rendered host and $N bots, each joining at its own airbase on both sides as a player does
// from the map and flying one sortie as soon as it is in. The host, a CI-22 at Sandrift, flies a full one by script: taxi out,
// take off, the game's combat AI on one unarmed Boscali munitions truck spawned 5 km ahead, then the game's landing AI and
// its taxi off the runway.
{
  "mission": "escalation.mission.json",
  "peers": {
$($peers -join "`n")
  },
  "timeout": 590,
  "steps": [
    { "require": { "path": "net.players", "eq": $($N + 1) }, "label": "every bot joined at its airbase" },
    { "fly": { "mode": "taxi" } },
    { "wait": { "all": [ { "path": "fly.mode", "eq": "off" }, { "path": "own.gs_mps", "lt": 0.5 } ] }, "timeout": 150, "label": "the host taxied to its runway" },
    { "mark": { "label": "takeoff" } },
    { "fly": { "mode": "takeoff", "alt_msl_m": 700, "hdg_deg": 0, "throttle": 0.9 } },
    { "wait": { "path": "fly.mode", "eq": "hold" }, "timeout": 60, "label": "the host took off" },
    { "spawn": { "kind": "vehicle", "type": "Truck2-M", "faction": "Boscali", "back_m": -5000, "name": "Truck1" } },
    { "wait": { "path": "contacts.Truck1.live", "eq": true }, "timeout": 20, "label": "Primeva tracks the truck" },
    { "mark": { "label": "strike" } },
    { "fly": { "mode": "ai", "target": "Truck1" } },
    { "wait": { "path": "truth.units.Truck1.alive", "eq": false }, "timeout": 120, "label": "the host's combat AI destroyed the truck" },
    { "mark": { "label": "land" } },
    { "fly": { "mode": "land" } },
    { "wait": { "event": "touchdown", "since": "land" }, "timeout": 180, "label": "the host touched down" },
    { "wait": { "all": [ { "path": "fly.mode", "eq": "off" }, { "path": "own.gs_mps", "lt": 0.5 } ] }, "timeout": 60, "label": "the host stopped on the runway" },
    { "check": { "all": [ { "path": "own.alive", "eq": true }, { "not": { "event": "damage", "since": "takeoff" } } ] }, "label": "the host flew the whole sortie undamaged" },
    { "check": { "path": "net.players", "eq": $($N + 1) }, "label": "every bot is still connected" },
    { "check": { "path": "net.error_kicks", "eq": 0 }, "label": "the host kicked nobody" },
  ],
}
"@ | Set-Content ".cache/probe/escalation-$N.scenario.jsonc"
