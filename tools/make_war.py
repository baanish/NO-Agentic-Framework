"""Writes templates/war.scenario.jsonc: an all-out war of stock units around the player, for measuring what a mod costs
when the game is busy. The player's KR-67 holds 3,000 m on heading 005 at throttle 0.45 while 32 AI fighters and 150 ground
units fight around it, and three 20 s frame-time windows (w1, w2, w3) are measured in the thick of it.
  python tools/make_war.py

Every unit is a spawn, placed by its offsets from the player as the spawn step places it: a vehicle on the ground under that
point, which a mission file can't do from an airborne start, since only the game knows the ground's height. A clean tier with
no plugins loads nothing but the game, so every unit is stock.

The numbers below come from 68 runs of this scenario on game 0.34.6: 33 AI aircraft at the start (the 32 spawned and the
player's own pilot), 148 to 150 ground units alive at w1 and 18 or more of each ground type after the last window, 12 or more
fighters a side at each window's start, 15 to 121 AI launches inside each window (128 to 273 a run), and through the windows
the nearest live ground unit a median 3.4 km from the player and the nearest AI aircraft a median 2.3 km.
"""
import json
import pathlib

root = pathlib.Path(__file__).resolve().parents[1]

# Two ground lines, one a side, either side of the player's track: three units abreast 100 m apart, the first 1.75 km to the
# side, in 25 ranks 915 m apart from 1 km ahead. Each side's line has a gun or an anti-tank vehicle beside its armour, and
# Primeva's SPAAG1s fire at Boscali's fighters too.
GROUND = (("GB", "Primeva", 1, ("MBT1", "Linebreaker_IFV", "SPAAG1")), ("GR", "Boscali", -1, ("MBT1", "Linebreaker_IFV", "6x6_1_AT")))
RANKS, RANK_M, FIRST_M, SIDE_M, ABREAST_M = 25, 915, 1000, 1750, 100

# The fighters start ahead of the player, facing its way, Primeva's Multirole1s 9 km ahead and Boscali's Fighter1s 16 km
# ahead, each side in a 4 x 4 block 1 km abreast and 500 m deep. Facing away, Boscali's fighters turn on Primeva's first and
# leave the player be; spawned facing it, they shot it down. Two waves of 12 a side, before w2 and w3 from the same places,
# keep the fight going through the windows, since it thins out within a minute.
AIR = (("Blue", "Primeva", "Multirole1", 9000), ("Red", "Boscali", "Fighter1", 16000))
FIRST_WAVE, WAVE, AIR_SPEED = 16, 12, 250
AI_AT_START = 2 * FIRST_WAVE + 1

# A window opens only on a crowd: each ground type and each side's fighters (Primeva's counting the player's own) at or above
# these floors, a few under the least any of the 68 runs read at a window's start.
GROUND_FLOOR, AIR_FLOOR = 15, 10

WINDOW_S, WINDOWS = 20, ("w1", "w2", "w3")


def spawn(kind, type_, faction, left_m, ahead_m, name, **extra):
    return {"spawn": {"kind": kind, "type": type_, "faction": faction, "left_m": left_m, "back_m": -ahead_m, **extra, "name": name}}


def fighters(count, suffix=""):
    return [spawn("aircraft", type_, faction, -1500 + 1000 * (i % 4), ahead + 500 * (i // 4), f"{prefix}{suffix}{i + 1}", speed_mps=AIR_SPEED)
            for prefix, faction, type_, ahead in AIR for i in range(count)]


# Every count a window reads: truth.factions.<faction>.alive.<type>, with its floor.
COUNTS = [(f"truth.factions.{faction}.alive.{type_}", f"{faction} {type_}", GROUND_FLOOR) for _, faction, _, types in GROUND for type_ in types] \
    + [(f"truth.factions.{faction}.alive.{type_}", f"{faction} {type_}", AIR_FLOOR) for _, faction, type_, _ in AIR]


def records(window):
    return [{"record": {"path": path}, "label": f"{name} alive before {window}"} for path, name, _ in COUNTS]


ground = [spawn("vehicle", type_, faction, side * (SIDE_M + ABREAST_M * row), FIRST_M + RANK_M * rank, f"{prefix}{3 * rank + row + 1}")
          for prefix, faction, side, types in GROUND for rank in range(RANKS) for row, type_ in enumerate(types)]

steps = [
    {"require": {"all": [{"path": "own.alive", "eq": True}, {"path": "own.type", "eq": "Multirole1"}]}, "label": "the player's aircraft is alive and is the test subject"},
    {"fly": {"mode": "hold", "alt_msl_m": 3000, "hdg_deg": 5, "throttle": 0.45}},
    {"wait": {"all": [{"path": "own.hdg_deg", "near": 5, "tol": 3}, {"path": "own.alt_msl_m", "near": 3000, "tol": 100}]}, "timeout": 60, "hold": 5,
     "label": "settled on 005 at 3,000 m"},
    *ground,
    {"mark": {"label": "fight"}},
    *fighters(FIRST_WAVE),
    {"wait": {"path": "truth.ai.count", "gt": AI_AT_START - 1}, "timeout": 15, "label": f"{2 * FIRST_WAVE} AI fighters fly beside the player's own pilot"},
    {"record": {"path": "truth.ai.count"}, "label": "aircraft at start, the player's included"},
    {"wait": {"event": "ai_launch", "since": "fight"}, "timeout": 90, "label": "the fight has started launching missiles"},
]
for n, window in enumerate(WINDOWS, 1):
    if n > 1:
        steps += fighters(WAVE, f"{n}_")
    steps += records(window)
    steps += [
        {"require": {"all": [{"path": path, "gt": floor - 1} for path, _, floor in COUNTS]},
         "label": f"at {window} at least {GROUND_FLOOR} of each ground type and {AIR_FLOOR} fighters a side are alive"},
        {"perf": {}},
        {"mark": {"label": window}},
        {"wait": {"path": "own.alive", "eq": True}, "timeout": WINDOW_S + 5, "hold": WINDOW_S},
        {"require": {"event": "ai_launch", "since": window}, "label": f"missiles were launched during {window}"},
        {"perf": {"label": window}},
        {"record": {"event": "frames", "field": "mean_ms", "since": window}, "label": f"{window} mean frame time (ms)"},
        {"record": {"event": "frames", "field": "p95_ms", "since": window}, "label": f"{window} p95 frame time (ms)"},
    ]

header = {"mission": "airborne", "mods": "clean", "plugins": [], "measure": True, "timeout": 480}
lines = [
    "// War: an all-out fight of stock units around the player, for measuring a mod's cost when the game is busy. Written by",
    "// tools/make_war.py, which says where each unit starts and why: change it there and rerun it, never this file by hand.",
    "// 32 AI fighters (16 Primeva KR-67s and 16 Boscali Fighter1s, 12 more a side before w2 and before w3) and 150 ground units",
    "// in two lines either side of the player's track. Each 20 s frame-time window (w1, w2, w3) opens only once the crowd is",
    "// there and counts only if missiles were launched during it; the alive counts just before each window are records.",
    "{",
    *(f"  {json.dumps(k)}: {json.dumps(v)}," for k, v in header.items()),
    '  "steps": [',
    *(f"    {json.dumps(step)}," for step in steps),
    "  ],",
    "}",
]
(root / "templates" / "war.scenario.jsonc").write_text("\n".join(lines) + "\n", encoding="utf-8")
