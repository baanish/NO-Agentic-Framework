"""Balance point, wheels and springs of one or more aircraft, side by side, before a game run.

  python gear_balance.py MyJet.prefab                       an authored or exported Unity prefab
  python gear_balance.py myjet.json Revoker.json            numbers files, as --json writes them
  python gear_balance.py MyJet.prefab --json myjet.json     write the numbers file of a prefab
  python gear_balance.py Fighter1.prefab --mass mass.json   a further column from an in-game reading, the reply of
                                                            no-agentic call mass > mass.json in PowerShell 7 or bash

Python 3.10 or newer, nothing to install. Metres, kg, newtons, in the aircraft's axes: x right, y up, z forward.
Legs that aren't mirror images of each other are named at the end, with exit code 1. The stock COIN is one: 2 cm apart.
A numbers file holds only numbers, so one from a stock prefab can be kept and compared against later.

Before there is a prefab, write the numbers file by hand:

  {"name": "MyJet",
   "parts": [{"name": "body", "mass": 9000, "at": [0, 0, 0.8], "fuel": 3000}],
   "legs": [{"name": "nose", "cast": [0, -1.6, 7], "up": [0, 1, 0], "travel": 0.8, "spring": 200000,
             "damping": 20000, "max_compression": 0.5, "friction": 0.8},
            {"name": "main_L", "cast": [-2, -1.6, 0], "up": [0, 1, 0], "travel": 0.8, "spring": 400000,
             "damping": 50000, "max_compression": 0.6, "friction": 0.8},
            {"name": "main_R", "cast": [2, -1.6, 0], "up": [0, 1, 0], "travel": 0.8, "spring": 400000,
             "damping": 50000, "max_compression": 0.6, "friction": 0.8}],
   "loads": [{"name": "two bombs", "fuel": 0.5, "stores": [{"kg": 500, "at": [-2.5, -0.8, 0.5]},
                                                          {"kg": 500, "at": [2.5, -0.8, 0.5]}]}],
   "low_points": [[0, -0.5, -6]]}

"at" is a centre of mass, "fuel" the kg its tanks add when full. "cast" is where castPoint sits, "up" its up axis, and the
other leg numbers are LandingGear fields of nearly the same names. "loads" and "low_points" may be left out: loads replace
the empty and full fuel columns, "fuel" there being the share aboard, and low points under the tail add the nose-up angle
at which it strikes.

Rules are the game's own (LandingGear.cs:563-660, 0.35.4): a leg reaches suspensionTravel down from its cast point,
pushes springRate x compression + dampingRate x speed, breaks past maxCompression, and its tyre grips up to frictionCoef x
load. Since 0.35 that whole force acts at the cast point. Until 0.34.6 it acted where the tyre meets the ground, so side
force on the runway tipped a jet far more easily: --force-point ground gives the old figures.
The balance point is that of the parts' own bodies, as the game flies the player's aircraft (AeroPart.cs:367-392).

It expects a nose leg ahead of the main legs. On a tail-wheel aircraft the rows named nose describe the front pair, and
the main leg, track and half track rows the tail wheel; standing, tipping and the left and right comparison still hold.

What it leaves out: wings, steering, joints between parts, and uneven ground. "Tips at" is a steady sideways pull. It says
which of two jets is easier to tip, not how far one rolls in a real turn. That takes a flight.
"""
import argparse
import json
import math
import re
import sys
from pathlib import Path

G = 9.81
PULL = 0.8  # sideways g to show the roll at: the frictionCoef of most stock jets' main legs, so about all their tyres hold


def quat_mul(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz)


def quat_turn(q, v):
    return quat_mul(quat_mul(q, (*v, 0.0)), (-q[0], -q[1], -q[2], q[3]))[:3]


class Prefab:
    """The transforms and components of a prefab saved as Unity text."""

    def __init__(self, path):
        text = Path(path).read_text(encoding="utf-8", errors="replace").replace("\r\n", "\n")
        if re.search(r"^--- !u!(1001 |.* stripped$)", text, re.M):
            raise SystemExit(f"{path}: it holds a nested prefab, whose parts aren't in this file. Unpack it completely in Unity first")
        cut = re.split(r"\n--- !u!(\d+) &(-?\d+)(?: stripped)?\n", text)
        self.docs = {cut[i + 1]: (cut[i], cut[i + 2]) for i in range(1, len(cut), 3)}
        self.names, self.moves, self.home = {}, {}, {}
        for key, (kind, body) in self.docs.items():
            if kind == "1":
                self.names[key] = self.text(body, "m_Name")
            elif kind == "4":
                self.moves[key] = [self.vector(body, f) for f in ("m_LocalPosition", "m_LocalRotation", "m_LocalScale")]
                self.home[self.ref(body, "m_GameObject")] = key

    @staticmethod
    def text(body, field):
        found = re.search(rf"^  {field}: (.*)$", body, re.M)
        return found[1].strip() if found else None

    def number(self, body, field):
        return float(self.text(body, field))

    @staticmethod
    def ref(body, field):
        found = re.search(rf"^  {field}: \{{fileID: (-?\d+)", body, re.M)
        return found[1] if found else "0"

    @staticmethod
    def vector(body, field):
        found = re.search(rf"^  {field}: \{{(.*?)\}}", body, re.M | re.S)
        return tuple(float(x) for x in re.findall(r"[xyzw]: ([-+.\deE]+)", found[1]))

    def place(self, key, point=(0, 0, 0)):
        """A point of a transform's own space in the root's, and that transform's up, mirrored by negative scales as Unity does."""
        facing = (0, 0, 0, 1)
        while True:
            father = self.ref(self.docs[key][1], "m_Father")
            if father not in self.moves:  # the root's own place is the prefab's origin
                return point, quat_turn(facing, (0, 1, 0))
            move, turn, scale = self.moves[key]
            point = tuple(m + t for m, t in zip(move, quat_turn(turn, tuple(p * s for p, s in zip(point, scale)))))
            sx, sy, sz = (math.copysign(1, s) for s in scale)
            facing = quat_mul(turn, (facing[0] * sy * sz, facing[1] * sx * sz, facing[2] * sx * sy, facing[3]))
            key = father

    def scripts(self, *fields):
        for key, (kind, body) in self.docs.items():
            if kind == "114" and all(re.search(rf"^  {f}:", body, re.M) for f in fields):
                yield key, body

    def owner(self, body):
        return self.home[self.ref(body, "m_GameObject")]

    def name(self, move):
        return self.names[self.ref(self.docs[move][1], "m_GameObject")]


def read_prefab(path):
    p = Prefab(path)
    parts, by_key, guessed = [], {}, []
    boxes = {}  # simple colliders by GameObject: with no centerOfMass set, the game's physics balances a part on them
    for kind, body in p.docs.values():
        if kind in ("65", "135", "136") and p.text(body, "m_IsTrigger") == "0":
            boxes.setdefault(p.ref(body, "m_GameObject"), []).append(p.vector(body, "m_Center"))
    for key, body in p.scripts("hitPoints", "centerOfMass", "mass"):
        own, marked = p.owner(body), p.ref(body, "centerOfMass")
        if marked in p.moves:
            at = p.place(marked)[0]
        else:
            centres = boxes.get(p.ref(body, "m_GameObject"), [])
            at = p.place(own, centres[0] if len(centres) == 1 else (0, 0, 0))[0]
            guessed.append(p.name(own))
        parts.append(dict(name=p.name(own), mass=p.number(body, "mass"), at=[round(x, 4) for x in at], fuel=0.0))
        by_key[key] = parts[-1]
    if not parts:
        raise SystemExit(f"{path}: no aircraft parts in it. Is it an aircraft prefab saved as text?")
    by_home = {p.owner(p.docs[k][1]): v for k, v in by_key.items()}
    for _, body in p.scripts("fuelCapacity", "leakThreshold"):
        part = by_key.get(p.ref(body, "part")) or by_home[p.owner(body)]
        part["fuel"] += p.number(body, "fuelCapacity")
    legs = []
    for _, body in p.scripts("suspensionTravel", "springRate"):
        cast = p.ref(body, "castPoint")
        if cast not in p.moves:
            cast = p.home[p.ref(body, "bumpStop")]
        at, up = p.place(cast)
        legs.append(dict(name=p.name(p.owner(body)), cast=[round(x, 4) for x in at], up=[round(x, 5) for x in up],
                         travel=p.number(body, "suspensionTravel"), spring=p.number(body, "springRate"),
                         damping=p.number(body, "dampingRate"), max_compression=p.number(body, "maxCompression"),
                         friction=p.number(body, "frictionCoef")))
    return dict(name=Path(path).stem, parts=parts, legs=legs, guessed_centres=guessed)


def loaded(jet, load):
    """Mass and balance point: as read in game, or with a share of the fuel and [{kg, at}] of stores."""
    if "mass_kg" in load:
        return load["mass_kg"], [load["com_x_m"], load["com_y_m"], load["com_z_m"]]
    fuel, stores = load.get("fuel", 1), load.get("stores", [])
    lumps = [(q["mass"] + fuel * q.get("fuel", 0), q["at"]) for q in jet["parts"]] + [(s["kg"], s["at"]) for s in stores]
    mass = sum(m for m, _ in lumps)
    return mass, [sum(m * at[i] for m, at in lumps) / mass for i in range(3)]


def solve(rows, right):
    """Gauss elimination, or None when the system has no single answer."""
    a = [list(r) + [b] for r, b in zip(rows, right)]
    n = len(a)
    for i in range(n):
        best = max(range(i, n), key=lambda k: abs(a[k][i]))
        if abs(a[best][i]) < 1e-9:
            return None
        a[i], a[best] = a[best], a[i]
        for k in range(n):
            if k != i:
                f = a[k][i] / a[i][i]
                a[k] = [x - f * y for x, y in zip(a[k], a[i])]
    return [a[i][n] / a[i][i] for i in range(n)]


def stand(jet, mass, centre, pull=0.0, ground=False, start=None):
    """Height, pitch and roll at which the legs carry the weight while the jet is pulled sideways at pull g.

    Returns (height of the root, pitch up, roll outward, compression per leg), or None when nothing holds it: it tips.
    """
    weight = mass * G

    def place(state, point):
        """World place of a body point: pitch about x, then roll about z, then lift."""
        y, pitch, roll = state
        cp, sp, cr, sr = math.cos(pitch), math.sin(pitch), math.cos(roll), math.sin(roll)
        a, b, c = point
        b, c = b * cp + c * sp, c * cp - b * sp
        return a * cr + b * sr, b * cr - a * sr + y, c

    def balance(state):
        hub = place(state, centre)
        total, pitching, rolling, squeeze = -weight, 0.0, 0.0, []
        for leg in jet["legs"]:
            cast = place(state, leg["cast"])
            tip = place(state, [c - u for c, u in zip(leg["cast"], leg["up"])])
            down = [t - c for t, c in zip(tip, cast)]
            reach = cast[1] / -down[1] if down[1] < -0.1 else 1e9
            short = max(leg["travel"] - reach, 0.0) if reach > 0 else leg["travel"]
            squeeze.append(short)
            load = leg["spring"] * short
            at = [c + d * reach for c, d in zip(cast, down)] if ground and short else cast
            total += load
            pitching += load * (at[2] - hub[2])
            rolling += load * (at[0] - hub[0]) - load * pull * (hub[1] - at[1])
        return (total, pitching, rolling), squeeze

    if start is None:
        # Every tyre on the ground, at the slope from front to rear: started elsewhere, the search tips a sound jet over.
        tyres = sorted((c[2] - u[2] * leg["travel"], c[1] - u[1] * leg["travel"]) for leg in jet["legs"] for c, u in [(leg["cast"], leg["up"])])
        slope = math.atan2(tyres[0][1] - tyres[-1][1], max(tyres[-1][0] - tyres[0][0], 0.1))
        start = -max(y * math.cos(slope) + z * math.sin(slope) for z, y in tyres) - 0.05, slope, 0.0
    state = list(start)
    for _ in range(200):
        value, squeeze = balance(state)
        if max(abs(v) for v in value) < weight * 1e-7:
            return state[0], math.degrees(state[1]), math.degrees(state[2]), squeeze
        rows = [[], [], []]
        for i in range(3):
            step = list(state)
            step[i] += 1e-6
            for row, moved, still in zip(rows, balance(step)[0], value):
                row.append((moved - still) / 1e-6)
        move = solve(rows, [-v for v in value])
        if move is None:
            return None
        scale = min(1.0, 0.03 / max(abs(m) for m in move))
        state = [s + scale * m for s, m in zip(state, move)]
        if abs(state[1]) > 0.8 or abs(state[2]) > 0.8:
            return None
    return None


def tips_at(jet, mass, centre, ground, side):
    """The hardest steady pull to one side (1 or -1), in g, the legs still hold, and the outward roll at PULL."""
    held, state, roll = 0.0, None, None
    for step in range(301):
        pull = step / 100
        rest = stand(jet, mass, centre, side * pull, ground, state)
        if rest is None or any(s > leg["max_compression"] for s, leg in zip(rest[3], jet["legs"])):
            break
        held, state = pull, (rest[0], math.radians(rest[1]), math.radians(rest[2]))
        if step == round(PULL * 100):
            roll = side * rest[2]
    return held, roll


def uneven(jet):
    """What differs between a left leg and the right one opposite it. Any of it pulls the jet to one side on the ground."""
    found = []
    left = [leg for leg in jet["legs"] if leg["cast"][0] < -0.1]
    right = [leg for leg in jet["legs"] if leg["cast"][0] > 0.1]
    found += [f"{leg['name']}: castPoint {leg['cast'][0]:+.3f} m off the centreline" for leg in jet["legs"] if 0.01 < abs(leg["cast"][0]) <= 0.1]
    if len(left) != len(right):
        return found + [f"{len(left)} legs left, {len(right)} right"]
    for a in left:
        b = min(right, key=lambda leg: math.dist((-a["cast"][0], *a["cast"][1:]), leg["cast"]))
        right.remove(b)
        pair = f"{a['name']} and {b['name']}"
        for axis, x, y in zip(("out", "up", "forward"), (-a["cast"][0], *a["cast"][1:]), b["cast"]):
            if abs(x - y) > 0.01:
                found.append(f"{pair}: castPoint {axis} {x:.3f} left, {y:.3f} right")
        if math.dist((-a["up"][0], *a["up"][1:]), b["up"]) > 0.005:
            found.append(f"{pair}: lean outward {math.degrees(math.asin(a['up'][0])):+.1f} deg left, {-math.degrees(math.asin(b['up'][0])):+.1f} right")
        found += [f"{pair}: {k} {a[k]:g} left, {b[k]:g} right" for k in ("travel", "spring", "damping", "max_compression", "friction") if a[k] != b[k]]
    return found


def judge(jet, load, ground):
    if not jet["legs"]:
        raise SystemExit(f"{jet['name']}: no landing gear legs in it")
    mass, centre = loaded(jet, load)
    contact = [[c - u * leg["travel"] for c, u in zip(leg["cast"], leg["up"])] for leg in jet["legs"]]
    front = max(c[2] for c in contact)
    nose = [i for i, c in enumerate(contact) if c[2] > front - 0.5]
    mains = [i for i in range(len(contact)) if i not in nose]
    if not mains:
        raise SystemExit(f"{jet['name']}: found no main legs behind the nose leg")
    nose_z = sum(contact[i][2] for i in nose) / len(nose)
    main_z = sum(contact[i][2] for i in mains) / len(mains)
    main_y = sum(contact[i][1] for i in mains) / len(mains)
    half = sum(abs(contact[i][0]) for i in mains) / len(mains)
    share = (centre[2] - main_z) / (nose_z - main_z)
    row = {"mass, kg": mass, "balance point up, m": centre[1], "balance point ahead of mains, m": centre[2] - main_z,
           "track, m": 2 * half, "wheelbase, m": nose_z - main_z, "weight on nose, %": 100 * share}
    rest = stand(jet, mass, centre, ground=ground)
    if rest is None:
        row["stands"] = "NO: falls over or bottoms out"
        return row
    height, pitch, _, squeeze = rest
    if any(s > leg["max_compression"] for s, leg in zip(squeeze, jet["legs"])):
        row["stands"] = "NO: a leg breaks at rest"
    share = sum(jet["legs"][i]["spring"] * squeeze[i] for i in nose) / (mass * G)
    row["weight on nose, %"] = 100 * share
    main = jet["legs"][mains[0]]
    worst = lambda group: 100 * max(squeeze[i] / jet["legs"][i]["max_compression"] for i in group)
    carried = mass * (1 - share) / len(mains)
    row |= {"root above ground, m": height, "nose up at rest, deg": pitch,
            "nose leg squeezed, % of limit": worst(nose),
            "main leg squeezed, % of limit": worst(mains),
            "main damping, share of critical": main["damping"] / (2 * math.sqrt(main["spring"] * carried)),
            "half track / balance height": half / (centre[1] - main_y)}
    held, roll = min((tips_at(jet, mass, centre, ground, side) for side in (1, -1)), key=lambda tip: tip[0])
    row["tips at, g sideways"] = held if held < 3 else "3 or more"
    row[f"roll at {PULL} g sideways, deg"] = "tips first" if roll is None else roll
    tail = [(math.degrees(math.atan2(y - main_y, main_z - z)), z) for _, y, z in jet.get("low_points", []) if z < main_z - 0.5]
    if tail:
        row["tail strikes at, legs free, deg"] = min(tail)[0]
        drop = main["max_compression"]
        rise, shift = main["up"][1] * drop, main["up"][2] * drop
        row["tail strikes at, legs at limit, deg"] = min(math.degrees(math.atan2(y - main_y - rise, main_z + shift - z)) for _, y, z in jet["low_points"] if z < main_z - 0.5)
    return row


def main():
    ask = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ask.add_argument("aircraft", nargs="+", help=".prefab or numbers .json")
    ask.add_argument("--json", help="write the first aircraft's numbers file here")
    ask.add_argument("--mass", help="reply of no-agentic call mass, a further column for the first aircraft")
    ask.add_argument("--force-point", choices=("cast", "ground"), default="cast", help="ground: games up to 0.34.6")
    args = ask.parse_args()
    jets = [read_prefab(a) if a.endswith(".prefab") else json.loads(Path(a).read_text(encoding="utf-8")) for a in args.aircraft]
    if args.json:
        Path(args.json).write_text(json.dumps(jets[0], indent=1) + "\n", encoding="utf-8")
    columns = []
    for jet in jets:
        loads = jet.get("loads") or [dict(name="empty", fuel=0), dict(name="full fuel", fuel=1)]
        if args.mass and jet is jets[0]:
            reading = json.loads(Path(args.mass).read_text(encoding="utf-8"))
            if "mass_kg" not in reading:
                raise SystemExit(f"{args.mass}: no mass_kg in it, so it isn't an answered call mass: {json.dumps(reading)[:200]}")
            loads = loads + [reading | dict(name="read in game")]
        for load in loads:
            columns.append((jet["name"], load["name"], judge(jet, load, args.force_point == "ground")))
        if jet.get("guessed_centres"):
            print(f"{jet['name']}: {len(jet['guessed_centres'])} of {len(jet['parts'])} parts name no centre of mass, so theirs is read from a "
                  "simple collider or the part's origin. --mass adds a column from an in-game reading.")
    keys = list(dict.fromkeys(k for _, _, row in columns for k in row))
    wide = max(map(len, keys)) + 2
    cell = max(14, *(max(len(a), len(b)) + 2 for a, b, _ in columns))
    show = lambda v: "" if v is None else v if isinstance(v, str) else f"{v:,.0f}" if abs(v) >= 1000 else f"{v:.2f}"
    print(" " * wide + "".join(a.rjust(cell) for a, _, _ in columns))
    print(" " * wide + "".join(b.rjust(cell) for _, b, _ in columns))
    for key in keys:
        print(key.ljust(wide) + "".join(show(row.get(key)).rjust(cell) for _, _, row in columns))
    faults = [f"LEGS UNEVEN {jet['name']}: {what}" for jet in jets for what in uneven(jet)]
    print("\n".join(faults) or "legs even: every left leg matches the right one")
    return bool(faults)


if __name__ == "__main__":
    sys.exit(main())
