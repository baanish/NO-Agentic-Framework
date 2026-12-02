"""Writes templates/war.scenario.jsonc: an all-out war of stock units around the player, for measuring what a mod costs
when the game is busy. The player's KR-67 holds 3,000 m on heading 005 at throttle 0.45 while 32 AI fighters and 150 ground
units fight around it, and three 20 s frame-time windows (w1, w2, w3) are measured in the thick of it.
  python tools/make_war.py

Every unit is a spawn, placed by its offsets from the player as the spawn step places it: a vehicle on the ground under that
point, which a mission file can't do from an airborne start, since only the game knows the ground's height. A clean tier with
no plugins loads nothing but the game, so every unit is stock.

The numbers below come from 68 runs of this scenario on game 0.34.6, with the ground ranks then 915 m apart and every
Boscali fighter 16 km ahead: 33 AI aircraft at the start (the 32 spawned and the player's own pilot), 148 to 150 ground units
alive at w1 and 18 or more of each ground type after the last window, 12 or more fighters a side at each window's start, and
15 to 121 AI launches inside each window (128 to 273 a run). Five later runs traced where the player flies: it holds 255 to
306 m/s, and w1 runs from 4.2 to 10.0 km past where the first spawn was placed, w2 from 13.5 to 19.9 km and w3 from 23.4 to
30.1 km.
"""
import json
import pathlib

root = pathlib.Path(__file__).resolve().parents[1]

# The header's "aircraft" and the own.type require name the same jsonKey, so a run that flies another aircraft changes both.
PLAYER = "Multirole1"

# Two ground lines, one a side, either side of the player's track: three units abreast 100 m apart, the first 1.75 km to the
# side, in 25 ranks 1.3 km apart from 1 km ahead. Each side's line has a gun or an anti-tank vehicle beside its armour, and
# Primeva's SPAAG1s fire at Boscali's fighters too. The player moves about 0.8 km while the lines spawn, so they reach about
# 33 km past the first spawn's place, 3 km beyond the end of w3: with ranks 915 m apart they ended at 24.7 km, and the player
# flew w3 past their end, 5 to 6.6 km from the nearest ground unit.
GROUND = (("GB", "Primeva", 1, ("MBT1", "Linebreaker_IFV", "SPAAG1")), ("GR", "Boscali", -1, ("MBT1", "Linebreaker_IFV", "6x6_1_AT")))
RANKS, RANK_M, FIRST_M, SIDE_M, ABREAST_M = 25, 1300, 1000, 1750, 100

# The fighters start ahead of the player, facing its way, Primeva's Multirole1s 9 km ahead and Boscali's Fighter1s 16 km
# ahead, each side in a 4 x 4 block 1 km abreast and 500 m deep. Facing away, Boscali's fighters turn on Primeva's first and
# leave the player be; spawned facing it, they shot it down. Two waves of 12 a side, before w2 and w3, keep the fight going
# through the windows, since it thins out within a minute. A wave's Fighter1s start 20 km ahead: a Fighter1's radar finds a
# KR-67 at 15.7 km (tools/make_missions.py), and from 16 km two w3-wave Fighter1s fired on the player at 12.7 and 13.3 km,
# shooting it down in 2 of 5 runs, while the wave's Multirole1s, 9 km ahead, start well inside that range of them.
AIR = (("Blue", "Primeva", "Multirole1", 9000, 9000), ("Red", "Boscali", "Fighter1", 16000, 20000))
FIRST_WAVE, WAVE, AIR_SPEED = 16, 12, 250

# Every window proves the player is over the fight at its start and its end: a live ground unit within 4 km, among the 32
# nearest units truth.units lists. Over the lines the nearest ground unit read 3.1 to 3.4 km away (the player is about 2.5 km
# above it and 1.75 km to its side). No aircraft distance is gated: truth.units and contacts each list only the 32 nearest
# units, and over the lines ground vehicles can fill all 32 out to 4.1 to 4.8 km; in two traced runs no aircraft was among them
# at w1's start. A window shows instead that each side's fighters are alive at its start and that an AI missile was launched
# during it, which doesn't say who fired.
GROUND_NEAR_M = 4000

# How close the air fight comes is recorded instead, at each window's start and end: truth.ai.nearest_range_m, the nearest
# AI aircraft's range among the 32 nearest truth.ai lists, the player's own pilot left out. Over five runs it read 6 to 9 km
# through w1, 0.4 to 7.8 km through w2 and 0.6 to 5.9 km through w3, too spread for a gate. A record waits for the next truth
# record, so both sit outside the perf bracket: the start's with the alive counts just before the window, the end's right after
# its frames are written. Either reads absent when its truth record holds no live player aircraft or no AI aircraft with a
# range.
NEAREST_AI = "truth.ai.nearest_range_m"
AI_AT_START = 2 * FIRST_WAVE + 1

# A window opens only on a crowd: each ground type and each side's fighters (Primeva's counting the player's own) at or above
# these floors, a few under the least any of the 68 runs read at a window's start.
GROUND_FLOOR, AIR_FLOOR = 15, 10

WINDOW_S, WINDOWS = 20, ("w1", "w2", "w3")


def spawn(kind, type_, faction, left_m, ahead_m, name, **extra):
    return {"spawn": {"kind": kind, "type": type_, "faction": faction, "left_m": left_m, "back_m": -ahead_m, **extra, "name": name}}


def fighters(count, suffix=""):
    return [spawn("aircraft", type_, faction, -1500 + 1000 * (i % 4), (wave_ahead if suffix else ahead) + 500 * (i // 4), f"{prefix}{suffix}{i + 1}",
                  speed_mps=AIR_SPEED)
            for prefix, faction, type_, ahead, wave_ahead in AIR for i in range(count)]


def near(names, within_m, when):
    return {"require": {"any": [{"all": [{"path": f"truth.units.{name}.alive", "eq": True}, {"path": f"truth.units.{name}.range_m", "lt": within_m}]}
                                for name in names]},
            "label": f"a ground unit is within {within_m / 1000:g} km of the player at the {when}"}


# Every count a window reads: truth.factions.<faction>.alive.<type>, with its floor.
COUNTS = [(f"truth.factions.{faction}.alive.{type_}", f"{faction} {type_}", GROUND_FLOOR) for _, faction, _, types in GROUND for type_ in types] \
    + [(f"truth.factions.{faction}.alive.{type_}", f"{faction} {type_}", AIR_FLOOR) for _, faction, type_, _, _ in AIR]


def nearest_ai(when):
    return {"record": {"path": NEAREST_AI}, "label": f"nearest AI aircraft at the {when} (m)"}


def records(window):
    return [{"record": {"path": path}, "label": f"{name} alive before {window}"} for path, name, _ in COUNTS]


ground = [spawn("vehicle", type_, faction, side * (SIDE_M + ABREAST_M * row), FIRST_M + RANK_M * rank, f"{prefix}{3 * rank + row + 1}")
          for prefix, faction, side, types in GROUND for rank in range(RANKS) for row, type_ in enumerate(types)]

steps = [
    {"require": {"all": [{"path": "own.alive", "eq": True}, {"path": "own.type", "eq": PLAYER}]}, "label": "the player's aircraft is alive and is the test subject"},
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
ground_names = [s["spawn"]["name"] for s in ground]
for n, window in enumerate(WINDOWS, 1):
    if n > 1:
        steps += fighters(WAVE, f"{n}_")
    steps += records(window) + [nearest_ai(f"start of {window}")]
    steps += [
        {"require": {"all": [{"path": path, "gt": floor - 1} for path, _, floor in COUNTS]},
         "label": f"at {window} at least {GROUND_FLOOR} of each ground type and {AIR_FLOOR} fighters a side are alive"},
        {"perf": {}},
        {"mark": {"label": window}},
        near(ground_names, GROUND_NEAR_M, f"start of {window}"),
        {"wait": {"path": "own.alive", "eq": True}, "timeout": WINDOW_S + 5, "hold": WINDOW_S},
        near(ground_names, GROUND_NEAR_M, f"end of {window}"),
        {"require": {"event": "ai_launch", "since": window}, "label": f"missiles were launched during {window}"},
        {"perf": {"label": window}},
        {"record": {"event": "frames", "field": "mean_ms", "since": window}, "label": f"{window} mean frame time (ms)"},
        {"record": {"event": "frames", "field": "p95_ms", "since": window}, "label": f"{window} p95 frame time (ms)"},
        nearest_ai(f"end of {window}"),
    ]

header = {"mission": "airborne", "aircraft": PLAYER, "mods": "clean", "plugins": [], "measure": True, "timeout": 480}
lines = [
    "// War: an all-out fight of stock units around the player, for measuring a mod's cost when the game is busy. Written by",
    "// tools/make_war.py, which says where each unit starts and why: change it there and rerun it, never this file by hand.",
    "// 32 AI fighters (16 Primeva KR-67s and 16 Boscali Fighter1s, 12 more a side before w2 and before w3) and 150 ground units",
    "// in two lines either side of the player's track. Each 20 s frame-time window (w1, w2, w3) opens only once the crowd is",
    "// there, requires a ground unit near the player at its start and end, and counts only if missiles were launched during",
    "// it; the alive counts and the nearest AI aircraft's range just before each window, and that range just after it, are records.",
    "{",
    *(f"  {json.dumps(k)}: {json.dumps(v)}," for k, v in header.items()),
    '  "steps": [',
    *(f"    {json.dumps(step)}," for step in steps),
    "  ],",
    "}",
]
(root / "templates" / "war.scenario.jsonc").write_bytes(("\n".join(lines) + "\n").encode("utf-8"))
