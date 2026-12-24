# /// script
# requires-python = ">=3.10"
# dependencies = ["numpy", "python-fcl"]
# ///
"""Does every weapon fit every station, with everything that moves moving? No game, Unity or Blender.

  uv run stores_fit.py myjet_fit.json                              store boxes from the fit file's "boxes"
  uv run stores_fit.py myjet_fit.json --export <folder>            real store meshes: an AssetRipper Assets folder, or
                                                                   any Unity folder with the mount prefabs and meshes
  uv run stores_fit.py myjet_fit.json --all                        every line, not just failures and tight fits

Without uv: python -m pip install numpy python-fcl, then python stores_fit.py with the same arguments.
Exit code 0 every weapon fits (on boxes, all but "sunk"), 1 one fails, 2 boxes leave something undecided.
Lengths are metres, angles degrees.

You write the fit file. "meshes" and "rig" are files beside it:

  {"name": "MyJet", "meshes": "myjet.npz", "rig": "myjet_rig.json",
   "axes": [[1, 0, 0], [0, 0, 1], [0, 1, 0]],
   "boxes": {"my_bomb": [[-0.2, -0.5, -1.2], [0.2, 0, 1.2]]},
   "stations": [{"name": "inner", "at": [1.8, -0.3, 0.5], "options": ["my_bomb"]},
                {"name": "outer", "socket": "pylon_2", "options": ["my_bomb"], "sunk_ok": 0.05}]}

  axes      the meshes' x right, y up and z forward, a row each. This one is Blender's x right, y forward, z up.
            For meshes already in the game's axes use [[1, 0, 0], [0, 1, 0], [0, 0, 1]].
  boxes     lowest and highest corner of each weapon with its rack, from the point it hangs by, x right, y up, z forward.
            Measure your own weapon or your own export; none are supplied. A name here reads them from another JSON file.
  stations  "at" is the hanging point in x right, y up, z forward; "socket" takes it from the rig file instead.
  Optional  in a station: "sunk_ok" (0.035). Beside "stations", for all of them: "gap" (0.05), "ground" (0.15),
            "ignore", a pattern of still parts to leave out, and "prefabs", for a weapon whose prefab isn't named after
            its key, {"gunpod_20mm": "gun_20mm_pod"}.

The meshes are NumPy arrays in the aircraft's space, gear down and doors and surfaces as they then sit, two for each part:
corner positions (n x 3) and triangles (m x 3 corner numbers).

  np.savez("myjet.npz", **{"fuselage|v": points, "fuselage|f": triangles, "gear_door_L|v": ...})

The rig file says what each part turns on. Its points and axes are in the meshes' own axes:

  {"parts": {"fuselage": {"hinge": null}, "gear_door_L": {"hinge": "door_L"}, "elevon_L": {"hinge": "elevon_L"},
             "strut_L": {"hinge": "strut_L"}, "wheel_L": {"hinge": "wheel_L"}},
   "rigs": {"door_L": {"kind": "door", "parent": null, "pivot": [-1, 0.5, -0.4], "axis": [0, 1, 0], "angle": -90},
            "elevon_L": {"kind": "control", "parent": null, "pivot": [-3, -4, 0], "axis": [1, 0, 0], "angle": 25},
            "strut_L": {"kind": "slide", "parent": null, "pivot": [-2, -0.5, -1], "axis": [0, 0, 1], "angle": 0,
                        "stroke_m": 0.3},
            "wheel_L": {"kind": "spin", "parent": "strut_L", "pivot": [-2, -0.5, -1.8], "axis": [1, 0, 0], "angle": 0}},
   "sockets": {"pylon_2": ["wing_L", [-3.2, 0.2, -0.3]]}}

"angle" is how far a part turns from where it is drawn to its other end, with the sign Blender or Unity gives it. Kind
"control" turns that far both ways, "spin" marks a wheel, and the ground is found from the wheels, so list them all, each
with the slider it rides on as its parent. "stroke_m" slides a part along its axis, one unit long and pointing the way the
leg squeezes; a leg that folds and slides needs two hinges, the slider's parent being the fold. A part moves with its
hinge's parents too. "sockets" may be left out.

Each hinge is moved through its whole travel, in steps that move no vertex more than 1 cm: gear legs, doors, control
surfaces both ways, the hook. Leg sliders are moved through their stroke. Every weapon is held against every one of them.

Reported for each weapon on each station, in millimetres:
  moving   least gap to anything that moves, and what and where. Under "gap" in the fit file fails.
  sunk     how far the weapon must drop to come clear of the still skin. Over the station's "sunk_ok" fails.
  ground   height over the ground with the legs squeezed to their stroke. Under "ground" fails.
  strike   nose-up angle at which it hits the ground before the jet does. Fails when less than the airframe's own,
           with the legs free or squeezed.
Then every pair of neighbouring stations, for weapons closer than "gap" to each other.

A box is bigger than the weapon in it, so on boxes nothing fails: LOOK marks what only real meshes can settle, and sunk
isn't judged. A line that is ok on boxes is ok on meshes, except for sunk.
Stations hang level: a station turned against the airframe isn't handled. Neither is anything that bends or shakes, nor
two hinges moving at once. A weapon wholly inside a closed part, or a real mesh inside another, touches no
surface, so it isn't seen.
"""
import argparse
import itertools
import json
import math
import re
import struct
import sys
from pathlib import Path

import fcl
import numpy as np

STEP = 0.01


def turn(axis, angle):
    x, y, z = np.asarray(axis, float) / np.linalg.norm(axis)
    k = np.array([[0, -z, y], [z, 0, -x], [-y, x, 0]])
    return np.eye(3) + math.sin(angle) * k + (1 - math.cos(angle)) * k @ k


def quat_matrix(q):
    x, y, z, w = q
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


def solid(verts, faces):
    shape = fcl.BVHModel()
    shape.beginModel(len(verts), len(faces))
    shape.addSubModel(np.asarray(verts, float), np.asarray(faces, int))
    shape.endModel()
    return shape


def gap_between(a, b):
    """Exact surface distance of two fcl objects, 0 when they cross."""
    if fcl.collide(a, b, fcl.CollisionRequest(), fcl.CollisionResult()):
        return 0.0
    return max(fcl.distance(a, b, fcl.DistanceRequest(), fcl.DistanceResult()), 0.0)


# ---- the airframe

class Airframe:
    """Meshes and hinges in x right, y up, z forward."""

    def __init__(self, fit, folder):
        data = np.load(folder / fit["meshes"])
        rig = json.loads((folder / fit["rig"]).read_text(encoding="utf-8"))
        parts, rigs = rig["parts"], rig["rigs"]
        if wrong := {k.split("|")[0] for k in data.files} ^ set(parts):
            raise SystemExit(f"parts in only one of {fit['meshes']} and {fit['rig']}: {', '.join(sorted(wrong))}")
        if wrong := ({p["hinge"] for p in parts.values()} | {r["parent"] for r in rigs.values()}) - {None} - set(rigs):
            raise SystemExit(f"{fit['rig']}: no such hinge in its rigs: {', '.join(sorted(wrong))}")
        self.axes = np.array(fit["axes"], float)
        self.flip = np.linalg.det(self.axes)  # a mirrored set of axes turns the other way
        self.parts = {k: (data[k + "|v"].astype(float) @ self.axes.T, data[k + "|f"].astype(int)) for k in rig["parts"]}
        self.hinge = {k: p["hinge"] for k, p in rig["parts"].items()}
        self.rigs = rig["rigs"]
        self.places = {k: self.axes @ np.array(v[1], float) for k, v in rig.get("sockets", {}).items()}
        still = [k for k in self.parts if self.hinge[k] is None and not re.search(fit.get("ignore", "$^"), k)]
        self.skin = self.join(still)
        self.skin_solid = fcl.CollisionObject(solid(*self.skin))
        self.movers = [m for name in self.rigs if (m := self.mover(name))]
        self.wheels()

    def join(self, names):
        counts = np.cumsum([0] + [len(self.parts[k][0]) for k in names])
        return np.vstack([self.parts[k][0] for k in names]), np.vstack([self.parts[k][1] + n for k, n in zip(names, counts)])

    def rides(self, part, name):
        hinge = self.hinge[part]
        while hinge in self.rigs:
            if hinge == name:
                return True
            hinge = self.rigs[hinge]["parent"] if self.rigs[hinge]["parent"] != hinge else None
        return False

    def mover(self, name):
        r = self.rigs[name]
        names = [k for k in self.parts if self.rides(k, name)]
        slide = r.get("stroke_m", 0)
        if not names:
            return None
        verts, faces = self.join(names)
        pivot, axis = self.axes @ np.array(r["pivot"], float), self.axes @ np.array(r["axis"], float)
        if slide:
            poses = [(f"{t:.3f} m in", np.eye(3), axis * t) for t in np.linspace(0, slide, max(2, math.ceil(slide / STEP) + 1))]
        else:
            rel = verts - pivot
            reach = np.linalg.norm(rel - np.outer(rel @ axis, axis) / (axis @ axis), axis=1).max()
            start = -r["angle"] if r["kind"] == "control" else 0
            count = max(2, math.ceil(math.radians(abs(r["angle"] - start)) * reach / STEP) + 1)
            poses = []
            for degrees in np.linspace(start, r["angle"], count):
                spin = turn(axis, self.flip * math.radians(degrees))
                poses.append((f"{degrees:+.0f} deg", spin, pivot - spin @ pivot))
        low, high = np.full(3, np.inf), np.full(3, -np.inf)
        for _, spin, shift in poses:
            moved = verts @ spin.T + shift
            low, high = np.minimum(low, moved.min(0)), np.maximum(high, moved.max(0))
        return dict(name=name, solid=solid(verts, faces), poses=poses, low=low, high=high, verts=verts)

    def stroke(self, name):
        """How far a leg's slider carries its wheel up and forward."""
        r = self.rigs.get(name, {})
        return (self.axes @ np.array(r["axis"], float) * r["stroke_m"])[1:] if r.get("stroke_m") else np.zeros(2)

    def wheels(self):
        """Ground line under the tyres, legs free and squeezed through their stroke, and the main wheels' contact."""
        found = []
        for name, r in self.rigs.items():
            if r["kind"] == "spin":
                verts = self.join([k for k in self.parts if self.rides(k, name)])[0]
                found.append((verts[:, 2].mean(), verts[:, 1].min(), self.stroke(r["parent"])))
        if not found:
            raise SystemExit("no wheels in the rig file: the ground is found from the hinges of kind spin")
        back = min(z for z, _, _ in found)
        mains = [w for w in found if w[0] < back + 0.5]
        self.main = min(mains, key=lambda w: w[1])
        self.ground = max(y + stroke[0] for _, y, stroke in found)
        self.own_strike = self.strike(self.skin[0])

    def strike(self, verts):
        """Nose-up angle at which the rearmost points touch the ground, with the legs free and squeezed to their stroke."""
        z, y, stroke = self.main
        behind = verts[:, 2] < z - 0.05
        if not behind.any():
            return np.array([math.inf, math.inf])
        return np.array([np.degrees(np.arctan2(verts[behind, 1] - y - up, z + ahead - verts[behind, 2])).min() for up, ahead in ((0, 0), stroke)])


# ---- the weapons

BOX = np.array(list(itertools.product((0, 1), repeat=3)))
BOX_FACES = np.array([[0, 1, 3], [0, 3, 2], [4, 6, 7], [4, 7, 5], [0, 4, 5], [0, 5, 1],
                      [2, 3, 7], [2, 7, 6], [0, 2, 6], [0, 6, 4], [1, 5, 7], [1, 7, 3]])


def box_store(low, high):
    low, high = np.array(low, float), np.array(high, float)
    return low + BOX * (high - low), BOX_FACES


class UnityFolder:
    """Mount prefabs and their meshes from Unity text assets, found by prefab name and mesh GUID."""

    SIZES = {0: 4, 1: 2, 2: 1, 3: 1, 4: 2, 5: 2, 6: 1, 7: 1, 8: 2, 9: 2, 10: 4, 11: 4}

    def __init__(self, root, names):
        root = Path(root)
        folder = lambda kind: root / kind if (root / kind).is_dir() else root  # an export sorts its assets by kind
        self.names = names
        self.prefabs = {}
        for p in folder("GameObject").rglob("*.prefab"):
            self.prefabs.setdefault(p.stem, []).append(p)
        self.meshes = {}
        for meta in folder("Mesh").rglob("*.asset.meta"):
            found = re.search(r"^guid: (\w+)", meta.read_text(encoding="utf-8", errors="replace"), re.M)
            if found:
                self.meshes[found[1]] = meta.with_suffix("")

    def mesh(self, path):
        text = path.read_text(encoding="utf-8", errors="replace")
        body = text[text.index("m_VertexData:"):]
        count = int(re.search(r"m_VertexCount: (\d+)", body)[1])
        channels = [tuple(map(int, c)) for c in re.findall(r"- stream: (\d+)\s+offset: (\d+)\s+format: (\d+)\s+dimension: (\d+)", body.split("m_DataSize")[0])]
        first = channels[0]
        if first[2] or first[3] & 15 != 3:
            raise SystemExit(f"{path}: positions aren't three floats, so this reader can't use the mesh")
        stride = max(c[1] + self.SIZES[c[2]] * (c[3] & 15) for c in channels if c[0] == 0 and c[3] & 15)
        stride = (stride + 3) // 4 * 4
        raw = bytes.fromhex(re.search(r"_typelessdata: ([0-9a-f]+)", body)[1])
        verts = np.array([struct.unpack_from("<3f", raw, i * stride + first[1]) for i in range(count)])
        wide = re.search(r"m_IndexFormat: (\d)", text)[1] == "1"
        index = np.frombuffer(bytes.fromhex(re.search(r"m_IndexBuffer: ([0-9a-f]*)", text)[1]), "<u4" if wide else "<u2").astype(int)
        faces = []
        for start, many, shape, base in re.findall(r"firstByte: (\d+)\s+indexCount: (\d+)\s+topology: (\d+)\s+baseVertex: (\d+)", text.split("m_Shapes:")[0]):
            if shape == "0":
                begin = int(start) // (4 if wide else 2)
                faces.append(index[begin:begin + int(many)].reshape(-1, 3) + int(base))
        return verts, np.vstack(faces)

    def store(self, key):
        name = self.names.get(key, key)
        if name not in self.prefabs:
            raise SystemExit(f'no {name}.prefab under the --export folder; name the right one under "prefabs" in the fit file')
        if len(self.prefabs[name]) > 1:
            raise SystemExit(f"{key}: more than one {name}.prefab under the --export folder: {', '.join(map(str, self.prefabs[name]))}")
        text = self.prefabs[name][0].read_text(encoding="utf-8", errors="replace").replace("\r\n", "\n")
        if re.search(r"^--- !u!(1001 |.* stripped$)", text, re.M):
            raise SystemExit(f"{key}: its prefab holds a nested prefab, whose meshes aren't in the file. Unpack it completely in Unity first")
        cut = re.split(r"\n--- !u!(\d+) &(-?\d+)(?: stripped)?\n", text)
        docs = {cut[i + 1]: (cut[i], cut[i + 2]) for i in range(1, len(cut), 3)}
        vector = lambda body, field: np.array([float(x) for x in re.findall(r"[xyzw]: ([-+.\deE]+)", re.search(rf"{field}: \{{(.*?)\}}", body, re.S)[1])])
        owner = lambda body: re.search(r"m_GameObject: \{fileID: (-?\d+)", body)[1]
        home = {owner(b): k for k, (kind, b) in docs.items() if kind == "4"}
        drawn = {owner(b) for kind, b in docs.values() if kind == "23" and "m_Enabled: 1" in b}
        if any(kind == "137" and "m_Enabled: 1" in b for kind, b in docs.values()):
            raise SystemExit(f"{key}: its prefab draws a skinned mesh, which this reader can't place. Give it a box and run without --export")
        verts, faces, count = [], [], 0
        for kind, body in docs.values():
            mesh = re.search(r"m_Mesh: \{fileID: -?\d+, guid: (\w+)", body) if kind == "33" else None
            if not mesh or owner(body) not in drawn:
                continue
            if mesh[1] not in self.meshes:
                raise SystemExit(f"{key}: its mesh {mesh[1]} isn't under the --export folder")
            points, triangles = self.mesh(self.meshes[mesh[1]])
            at = home[owner(body)]
            while at in docs:
                b = docs[at][1]
                if "m_IsActive: 0" in docs[owner(b)][1]:
                    break
                points = (points * vector(b, "m_LocalScale")) @ quat_matrix(vector(b, "m_LocalRotation")).T + vector(b, "m_LocalPosition")
                at = re.search(r"m_Father: \{fileID: (-?\d+)", b)[1]
            else:
                verts.append(points)
                faces.append(triangles + count)
                count += len(points)
        if not verts:
            raise SystemExit(f"{key}: no drawn mesh in its prefab")
        return np.vstack(verts), np.vstack(faces)


# ---- the checks

def least_gap(jet, verts, shape, limit, box):
    """(gap, what) of a store, box or real mesh, against everything that moves. Gaps past limit come back as limit."""
    best, what = limit, ""
    low, high = verts.min(0), verts.max(0)
    store = fcl.CollisionObject(shape)
    for m in jet.movers:
        if np.any(m["low"] - high > best) or np.any(low - m["high"] > best):
            continue
        for label, spin, shift in m["poses"]:
            gap = gap_between(store, fcl.CollisionObject(m["solid"], fcl.Transform(spin, shift)))
            if box and gap and ((moved := m["verts"] @ spin.T + shift) > low).all(1)[(moved < high).all(1)].any():
                gap = 0.0  # a piece wholly inside the box, so no surfaces cross
            if gap < best:
                best, what = gap, f"{m['name']} at {label}"
            if not best:
                return best, what
    return best, what


def sunk(jet, shape):
    """How far down the store must move to come clear of the still skin."""
    touches = lambda drop: fcl.collide(fcl.CollisionObject(shape, fcl.Transform(np.eye(3), np.array([0, -drop, 0]))), jet.skin_solid,
                                       fcl.CollisionRequest(), fcl.CollisionResult())
    if not touches(0.0):
        return 0.0
    low, high = 0.0, 0.005
    while touches(high):
        low, high = high, high * 2
        if high > 2:
            return math.inf
    while high - low > 0.0005:
        mid = (low + high) / 2
        low, high = (mid, high) if touches(mid) else (low, mid)
    return high


def main():
    ask = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ask.add_argument("fit")
    ask.add_argument("--export", help="Unity folder holding the mount prefabs and their meshes")
    ask.add_argument("--all", action="store_true")
    args = ask.parse_args()
    folder = Path(args.fit).resolve().parent
    fit = json.loads(Path(args.fit).read_text(encoding="utf-8"))
    jet = Airframe(fit, folder)
    need, floor = fit.get("gap", 0.05), fit.get("ground", 0.15)
    reach = max(0.5, 2 * need)
    unity = UnityFolder(args.export, fit.get("prefabs", {})) if args.export else None
    boxes = fit.get("boxes", {})
    if isinstance(boxes, str):
        boxes = json.loads((folder / boxes).read_text(encoding="utf-8"))
    shapes, hung, fails = {}, {}, 0
    word = "FAIL" if unity else "LOOK"
    print(f"{fit['name']}: {len(jet.parts)} parts, {len(jet.movers)} things that move, tail strike {jet.own_strike[0]:.1f} deg, {jet.own_strike[1]:.1f} with the legs squeezed; "
          f"weapons are {'real meshes' if unity else 'boxes'}")

    for station in fit["stations"]:
        at = np.array(station["at"], float) if "at" in station else jet.places[station["socket"]]
        for key in station["options"]:
            if key not in shapes:
                if not unity and key not in boxes:
                    raise SystemExit(f"{key}: no box in the fit file, and no --export to read its mesh from")
                shapes[key] = unity.store(key) if unity else box_store(*boxes[key])
            verts, faces = shapes[key]
            verts = verts + at
            shape = solid(verts, faces)
            hung[station["name"], key] = (verts, shape)
            gap, what = least_gap(jet, verts, shape, reach, not unity)
            sink = sunk(jet, shape)
            off = verts[:, 1].min() - jet.ground
            hit = jet.strike(verts)
            bad = [w for w, wrong in (("moving", gap < need), ("sunk", unity and sink > station.get("sunk_ok", 0.035)), ("ground", off < floor), ("strike", np.any(hit < jet.own_strike))) if wrong]
            fails += bool(bad)
            if bad or args.all or gap < 2 * need:
                moving = f"touches {what}" if not gap else f"{gap * 1000:.0f} from {what}" if what else f"over {reach * 1000:.0f}"
                print(f"{word + ' ' + ','.join(bad) if bad else 'ok':22s} {station['name']:14s} {key:26s} moving {moving}; sunk {sink * 1000:.0f}; ground {off * 1000:.0f}; "
                      f"strike {'never' if hit[0] == math.inf else f'{hit[0]:.1f} deg, {hit[1]:.1f} squeezed'}")

    for a, b in itertools.combinations(fit["stations"], 2):
        for ka in a["options"]:
            close = []
            for kb in b["options"]:
                (va, sa), (vb, sb) = hung[a["name"], ka], hung[b["name"], kb]
                if np.any(va.min(0) - vb.max(0) > need) or np.any(vb.min(0) - va.max(0) > need):
                    continue
                gap = gap_between(fcl.CollisionObject(sa), fcl.CollisionObject(sb))
                if not unity and np.all(va.min(0) < vb.max(0)) and np.all(vb.min(0) < va.max(0)):
                    gap = 0.0  # one box may lie wholly inside the other
                if gap < need:
                    close.append(f"{kb} {f'{gap * 1000:.0f}' if gap else 'touches'}")
            if close:
                fails += len(close)
                print(f"{word + ' neighbours':22s} {a['name']} {ka} beside {b['name']}: {', '.join(close)}")
    if fails and not unity:
        print(f"STORES UNDECIDED: {fails} to settle on real meshes, run it with --export")
        return 2
    print(f"STORES {'FAIL: ' + str(fails) if fails else 'PASS' if unity else 'PASS on boxes, sunk not judged'}")
    return 1 if fails else 0


if __name__ == "__main__":
    sys.exit(main())
