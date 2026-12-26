"""Plot the first attempt in a recorded flight or compare two attempts side by side."""

import argparse
import gzip
import json
import math
from dataclasses import dataclass
from functools import lru_cache
from pathlib import Path

import numpy as np
import UnityPy
from PIL import Image, ImageDraw, ImageFont
from scipy.interpolate import LinearNDInterpolator
from scipy.ndimage import gaussian_filter
from threadpoolctl import threadpool_limits


@dataclass
class Track:
    time: np.ndarray
    xyz: np.ndarray

    @property
    def east_north(self):
        return self.xyz[:, [0, 2]]

    def at(self, t):
        return np.array([np.interp(t, self.time, axis) for axis in self.xyz.T])


@dataclass
class Flight:
    aircraft: str
    plane: Track
    restarted: bool
    gear: float | None
    touchdown: dict | None
    takeoff: float | None
    shot: "Salvo | None" = None

    @property
    def routes(self):
        if not self.shot:
            return [self.plane]
        return [self.plane, *self.shot.rounds] + ([self.shot.contact] if self.shot.contact else [])

    @property
    def duration(self):
        times = [r.time[-1] for r in self.routes]
        if self.shot:
            times.extend(e["t"] for e in self.shot.ends)
        return max(times) - self.plane.time[0]


@dataclass
class Salvo:
    weapon: str
    target: str
    rounds: list[Track]
    contact: Track | None
    launches: np.ndarray
    ends: list[dict]
    outcome: str
    strikes: list[bool]
    emptied: bool
    speed: float
    attempts: list[tuple]
    rule: tuple | None
    main: int


def track(points, subject, max_gap):
    data = np.asarray(points)
    if len(points) < 2:
        raise ValueError(f"Missing {subject} positions")
    gaps = np.diff(data[:, 0])
    if not np.any(gaps > 0) or np.any((gaps < 0) | (gaps > max_gap)) or not np.isfinite(data).all():
        raise ValueError(f"The {subject} track has invalid positions or gaps longer than {max_gap:g} seconds")
    return Track(data[:, 0], data[:, 1:])


def point(t, unit):
    p = unit["pos"]
    return t, p["x"], p["y"], p["z"]


def read_flight(rows, names, rules):
    samples, events, triggers = [], {}, []
    selected = station = None
    max_gap = 0.5
    restarted = False
    for row in rows:
        if row["k"] == "h":
            max_gap = max(0.5, 1.5 / max(1, row["hz"]))
        elif row["k"] == "s" and (row.get("own") or {}).get("pos"):
            samples.append(row)
            selected = (row["own"].get("station") or {}).get("name")
        elif row["k"] == "c" and row["reply"].get("ok"):
            if row["name"] == "restart":
                restarted = True
                break
            if row["name"] == "act" and samples:
                for arg in row["args"]:
                    if arg.startswith("station="):
                        index = arg.split("=")[1]
                        selected = next((s["weapon"] for s in samples[-1]["own"].get("stations", [])
                                         if s["name"] == index), None)
                    if arg.startswith("fire=") and "own_launch" not in events:
                        triggers.append((row["t"], selected))
        elif row["k"] == "e":
            if row["name"] == "own_launch" and "own_launch" not in events:
                station = selected
            if row["name"] == "mission_ready" and "mission_ready" in events:
                restarted = True
                break
            events.setdefault(row["name"], []).append(row)

    if not samples:
        raise ValueError("The trace has no player aircraft positions")
    own = samples[0]["own"]
    if any(s["own"]["id"] != own["id"] for s in samples):
        raise ValueError("The attempt contains more than one player aircraft")
    launches = events.get("own_launch", [])
    ends = {e["missile_id"]: e for e in events.get("missile_end", [])}
    ids = [e["missile_id"] for e in launches]
    complete = bool(ids) and set(ids) <= ends.keys()
    if complete:
        finish = max(ends[i]["t"] for i in ids)
        samples = [s for s in samples if s["t"] <= finish]
    plane = track([point(s["t"], s["own"]) for s in samples], "aircraft", max_gap)
    gear = next((e["t"] for e in events.get("gear", []) if e["state"] == "down"), None)
    touchdown = next((e for e in events.get("touchdown", []) if e["gs_mps"] > 0
                      and e["vs_mps"] <= 0 and e["t"] <= plane.time[-1]), None)
    takeoff = next((s["t"] for s in samples if s["own"].get("alt_agl_m", 0) > 3), None)
    if own.get("alt_agl_m", 4) > 1 or not any((s.get("fly") or {}).get("mode") == "takeoff" for s in samples):
        takeoff = None
    flight = Flight(names.get(own["type"], own["type"]), plane, restarted, gear, touchdown, takeoff)
    if not launches:
        return flight

    first = launches[0]
    target, start = first["target"], first["t"]
    if (len(set(ids)) != len(ids)
            or any(e["target"] != target or e["type"] != first["type"] for e in launches)):
        raise ValueError("Only one weapon type and one target per attempt are supported")
    if not plane.time[0] < start < plane.time[-1]:
        raise ValueError("Need aircraft samples on both sides of release")

    if not station:
        raise ValueError("Missing the selected weapon station at launch")
    ammo = [s["own"]["station"]["ammo"] for s in samples
            if (s["own"].get("station") or {}).get("name") == station]
    positions = {i: [] for i in ids}
    contacts, targets = [], set()
    for row in samples:
        for c in row.get("contacts") or []:
            if c["id"] in positions and c["type"] == first["type"]:
                positions[c["id"]].append(point(row["t"], c))
            if target and c["name"] == target and c["live"]:
                contacts.append(point(row["t"], c))
                targets.add((c["id"], c["type"]))
    rounds = [track(positions[i], "weapon contact", max_gap) for i in ids]
    contact = track(contacts, "target contact", max_gap) if target else None
    if contact and (len(targets) != 1 or not contact.time[0] <= start <= contact.time[-1]):
        raise ValueError("Missing an unambiguous target position at release")
    for shot, missile in zip(launches, rounds):
        stop = ends.get(shot["missile_id"], {}).get("t", plane.time[-1])
        if abs(missile.time[0] - shot["t"]) > max_gap or abs(missile.time[-1] - stop) > max_gap:
            raise ValueError("Missing weapon positions at the start or end of the track")

    results = [ends[i] for i in ids if i in ends]
    strikes = [bool(target) and e.get("struck") == target for e in results]
    kills = {k["f"] for k in events.get("kill", []) if target and k["unit"] == target and k["by"] == own["name"]}
    credited = [e["result"] == "hit" and e["f"] in kills for e in results]
    if not complete:
        outcome = "Incomplete"
        main = next(i for i, mid in enumerate(ids) if mid not in ends)
    elif any(credited):
        outcome = "Destroyed"
        main = credited.index(True)
    elif any(strikes):
        outcome = "Hit"
        main = strikes.index(True)
    else:
        outcome = "Miss" if all(e["result"] == "miss" for e in results) else "Unconfirmed"
        main = 0
    if outcome in ("Hit", "Destroyed"):
        impact = results[main]["t"]
        if np.min(abs(contact.time - impact)) > max_gap:
            raise ValueError("Missing target position at impact")
    attempts = [(t, plane.at(t)[1], np.interp(t, plane.time, [s["own"]["pitch_deg"] for s in samples]))
                for t, weapon in triggers if plane.time[0] <= t <= start and weapon == station]
    target_type = next(iter(targets))[1] if targets else ""
    flight.shot = Salvo(station, names.get(target_type, target_type), rounds, contact,
                        np.array([e["t"] for e in launches]), results, outcome, strikes,
                        bool(ammo) and ammo[0] == len(ids) and ammo[-1] == 0,
                        np.interp(start, plane.time, [s["own"]["tas_mps"] for s in samples]),
                        attempts, rules.get(first["type"]), main)
    return flight


def terrain(game, world, center, half):
    data = game / "NuclearOption_Data"
    size, level, offset = {"Heartland": (2, 6, 200), "Inverno": (4, 8, 100)}[world]
    assets = UnityPy.load(str(data / f"sharedassets{level}.assets"))
    meshes = {o.peek_name(): o for o in assets.objects if o.type.name == "Mesh"}
    tiles = []
    for j in range(size):
        for i in range(size):
            origin = (np.array([i, j]) + 0.5 - size / 2) * [40960, -40960]
            if np.any(abs(origin - center) > half + 20480):
                continue
            key = f"terrain2_quadrant{1 + i + 2*j}" if size == 2 else f"terrain_inland1_x{i}y{j}"
            mesh = meshes[key].read()
            stream = mesh.m_StreamData
            count = mesh.m_VertexData.m_VertexCount
            vertices = np.memmap(data / stream.path, "<f4", "r", stream.offset,
                                 shape=(count, stream.size // (4 * count)))
            x, y, z = vertices[:, :3].T
            east, north = origin[0] - x, origin[1] - z
            crop = (abs(east - center[0]) < half) & (abs(north - center[1]) < half)
            tiles.append(np.column_stack((east[crop], north[crop], y[crop] - offset)))
    if not tiles or not any(len(tile) for tile in tiles):
        raise ValueError("Track is outside the map")
    points = np.concatenate(tiles)
    return LinearNDInterpolator(points[:, :2], points[:, 2])


INK = "#09151c"
WHITE = "#f5f8f6"
MUTED = "#b8cbd3"
GOLD = "#ffdc67"
CYAN = "#69e4f5"
PINK = "#ff8492"
GRID = "#364b53"
LEFT, TOP, SIDE = 32, 122, 926
X, RIGHT = 1004, 1884


def colors(values, stops, palette):
    rgb = np.array([list(bytes.fromhex(c)) for c in palette])
    return np.stack([np.interp(values, stops, channel) for channel in rgb.T], axis=-1)


def altitude_color(fraction):
    return colors(fraction, [0, 0.32, 0.65, 1],
                  ["bc96ff", "ff498b", "ff804a", "ffe564"]).astype("uint8")


def terrain_image(height, metres):
    missing = ~np.isfinite(height)
    land = np.maximum(np.nan_to_num(height), 0)
    lo, hi = np.percentile(land[~missing], [1, 99.5])
    base = colors(land, np.linspace(lo, hi, 6),
                  ["113e56", "246973", "498576", "8b986d", "c4ac81", "e2d7bd"])
    shade = 0
    for sigma, strength in [(1, 0.36), (6, 0.21), (26, 0.14)]:
        dy, dx = np.gradient(gaussian_filter(land, sigma), metres)
        shade += strength * np.tanh((dx + dy) * 4)
    step = 25 if hi - lo < 500 else 100
    contour = np.exp(-((land / step + 0.5) % 1 - 0.5) ** 2 * 320)
    rgb = base * (0.9 + shade - 0.14 * contour)[..., None]
    rgb[height < 0] = [15, 50, 72]
    rgb[missing] = [20, 37, 48]
    rgb[missing & (np.indices(height.shape).sum(0) % 18 < 2)] = [32, 52, 64]
    return Image.fromarray(rgb.clip(0, 255).astype("uint8"))


@lru_cache
def font(size):
    return ImageFont.truetype("segoeuib.ttf", size * 2)


def text(draw, x, y, label, size, color=WHITE, anchor="lm", width=None):
    while width and font(size).getlength(label) > 2 * width:
        size -= 1
        if size < 22:
            raise ValueError(f"Label is too long: {label}")
    draw.text((2 * x, 2 * y), label, color, font=font(size), anchor=anchor)


def line(draw, points, color, width=2):
    draw.line(list(map(tuple, np.asarray(points) * 2)), color, width * 2, joint="curve")


def shape(draw, points, color):
    draw.polygon(list(map(tuple, np.asarray(points) * 2)), color)


def box(draw, bounds, color=INK):
    draw.rectangle(tuple(np.asarray(bounds) * 2), color)


def mark(draw, p, kind):
    x, y = p
    for r, color in [(18, INK), (13, {"launch": WHITE, "hit": GOLD, "start": CYAN,
                                      "end": PINK, "down": GOLD}[kind])]:
        if kind == "hit":
            for sign in (-1, 1):
                d = np.array([12, sign * 12])
                line(draw, [p - d, p + d], color, r * 2 - 16)
        elif kind == "launch":
            shape(draw, p + np.array([[0, -1.2], [-1, 0.8], [1, 0.8]]) * r, color)
        elif kind in ("end", "down"):
            box(draw, (x - r, y - r, x + r, y + r), color)
        else:
            draw.ellipse(((x - r) * 2, (y - r) * 2, (x + r) * 2, (y + r) * 2), color)


def path(draw, points, fractions, width, arrows=False, outline=True):
    if outline:
        line(draw, points, INK, width + 5)
    for a, b, color in zip(points, points[1:], altitude_color(fractions)):
        line(draw, [a, b], tuple(color), width)
        if width > 2:
            x, y = 2 * a
            draw.ellipse((x - width, y - width, x + width, y + width), tuple(color))
    if arrows:
        distance = np.r_[0, np.cumsum(np.linalg.norm(np.diff(points, axis=0), axis=1))]
        for d in np.linspace(0, distance[-1], int(distance[-1] / 180) + 2)[1:-1]:
            i = np.searchsorted(distance, d)
            tangent = points[i] - points[i - 1]
            tangent /= np.linalg.norm(tangent)
            basis = np.array([tangent, [-tangent[1], tangent[0]]])
            arrow = np.array([[14, 0], [-11, -9], [-7, 0], [-11, 9]]) @ basis
            shape(draw, points[i] + arrow * 1.45, INK)
            shape(draw, points[i] + arrow, WHITE)


def map_labels(draw, tracks, labels, reserved):
    points = np.concatenate(tracks)
    for point_xy, label, color in labels:
        x, y = point_xy
        w = min(440, font(30).getlength(label) / 2 + 24)
        if font(22).getlength(label) / 2 + 24 <= x - LEFT - 25 < w:
            w = x - LEFT - 25
        for dx, dy in [(1, 0), (-1, 0), (0, 1), (0, -1), (1, -1), (-1, -1),
                       (1, 1), (-1, 1), (1.5, 0), (-1.5, 0), (0, 2), (0, -2)]:
            a = max(LEFT + 12, min(x + dx * (w / 2 + 33) - w / 2, LEFT + SIDE - 12 - w))
            b = y + 58 * dy - 24
            c, d = a + w, b + 48
            if a < LEFT + 12 or b < TOP + 12 or c > LEFT + SIDE - 12 or d > TOP + SIDE - 12:
                continue
            if any(a < r + 8 and c > l - 8 and b < bottom + 8 and d > top - 8
                   for l, top, r, bottom in reserved):
                continue
            if np.any((abs(points[:, 0] - (a + c) / 2) < w / 2 + 20)
                      & (abs(points[:, 1] - (b + d) / 2) < 44)):
                continue
            reserved.append((a, b, c, d))
            box(draw, reserved[-1])
            text(draw, a + 12, b + 22, label, 30, color, width=w - 24)
            break
        else:
            raise ValueError(f"No clear space for {label}")


def flight_map(image, draw, flight, world, ceiling, center, metres):
    def project(coords):
        return [LEFT + SIDE / 2, TOP + SIDE / 2] + (coords - center) * [1 / metres, -1 / metres]

    plane, shot = flight.plane, flight.shot
    air = project(plane.east_north)
    approach = plane.time < shot.launches[0] if shot else np.ones(len(air), bool)
    path(draw, air[approach], plane.xyz[approach, 1] / ceiling, 6 if shot else 9, True)
    labels = [(air[0], flight.aircraft, CYAN)]
    mark(draw, air[0], "start")
    if shot:
        path(draw, air[~approach], plane.xyz[~approach, 1] / ceiling, 5)
        hit = shot.outcome in ("Destroyed", "Hit")
        if shot.contact:
            enemy = project(shot.contact.east_north)
            if np.ptp(enemy, axis=0).max() > 10:
                path(draw, enemy, shot.contact.xyz[:, 1] / ceiling, 5, True)
                mark(draw, enemy[0], "start")
                labels.append((enemy[0], shot.target.split()[-1].capitalize() + " first tracked", CYAN))
            target = project(shot.contact.at(shot.ends[shot.main]["t"])[[0, 2]]) if hit else enemy[-1]
            mark(draw, target, "hit" if hit else "start")
            labels.insert(0, (target, shot.target, GOLD))
        rounds = [project(r.east_north) for r in shot.rounds]
        for i in sorted(range(len(rounds)), key=lambda i: i == shot.main):
            path(draw, rounds[i], shot.rounds[i].xyz[:, 1] / ceiling, 10 if i == shot.main else 3, i == shot.main)
        for p in rounds[1:]:
            line(draw, [p[0] - [6, 0], p[0] + [6, 0]], WHITE, 2)
        main = rounds[shot.main]
        mark(draw, rounds[0][0], "launch")
        labels.append((rounds[0][0], "Launch" if len(rounds) == 1 else f"{len(rounds)} launches", WHITE))
        if not hit:
            mark(draw, main[-1], "end")
            labels.append((main[-1], "Miss" if shot.outcome == "Miss" else "Track ends", PINK))
        if np.ptp(main, axis=0).max() > 120:
            labels.append((main[len(main) // 2], shot.weapon, WHITE))
    else:
        for t, label, kind in [(flight.takeoff, "Takeoff (est.)", "launch"),
                               (flight.gear, "Gear down", "launch"),
                               (flight.touchdown and flight.touchdown["t"], "Touchdown", "down")]:
            if t is not None:
                p = project(plane.at(t)[[0, 2]])
                mark(draw, p, kind)
                labels.append((p, label, GOLD if kind == "down" else WHITE))

    legend = 868 if shot and shot.contact and enemy[-1, 0] > 580 and enemy[-1, 1] < 300 else 142
    reserved = [(52, 142, 314, 198), (594, legend, 938, legend + 72),
                (52, 946, 276, 1028), (668, 984, 938, 1028)]
    for bounds in reserved[:3]:
        box(draw, bounds)
    shape(draw, [[80, 151], [67, 186], [80, 180], [93, 186]], WHITE)
    text(draw, 103, 167, "N", 27)
    text(draw, 150, 167, world, 30)
    text(draw, 610, legend + 18, "0 m", 24)
    text(draw, 766, legend + 18, f"{ceiling // 2:,}", 24, anchor="mm")
    text(draw, 922, legend + 18, f"{ceiling:,} m", 24, anchor="rm")
    ramp = altitude_color(np.linspace(0, 1, 624))
    image.paste(Image.fromarray(ramp[None]).resize((624, 30)), (1220, legend * 2 + 91))
    km = tick_step(metres * 190) / 1000
    span = km * 500 / metres
    text(draw, 164, 970, f"{km:g} km", 29, anchor="mm")
    line(draw, [(164 - span, 995), (164 - span, 1008), (164 + span, 1008), (164 + span, 995)], WHITE, 4)
    map_labels(draw, [project(r.east_north) for r in flight.routes], labels, reserved)


def tick_step(span):
    scale = 10 ** math.floor(math.log10(span))
    return max(k * scale for k in (1, 2, 5) if k * scale <= span)


def headline(f):
    shot = f.shot
    if not shot:
        if f.touchdown:
            return f"How did the {f.aircraft} touch down?", f"{-f.touchdown['vs_mps']:.2f} m/s sink rate"
        return f"{f.aircraft} flight", f"Peak altitude {f.plane.xyz[:, 1].max():,.0f} m"
    noun = shot.target.split()[-1].lower() if shot.target else None
    question = f"Did the {f.aircraft} hit the {noun}?" if noun else f"How did the {shot.weapon} flight end?"
    if shot.outcome == "Incomplete":
        return question, "Recording ends before result"
    if shot.outcome == "Miss":
        return question, "Miss"
    if shot.outcome == "Destroyed":
        if len(shot.rounds) > 1 and shot.emptied:
            return f"Did the {f.aircraft} empty its rack?", f"All {len(shot.rounds)} fired. {noun.capitalize()} destroyed."
        return question, f"Yes. {noun.capitalize()} down in {shot.ends[shot.main]['flight_s']:.2f} s."
    return question, "Direct hit" if shot.outcome == "Hit" else "No confirmed strike"


def aircraft_metrics(f):
    start = f.plane.time[0]
    metrics = []
    if f.touchdown:
        td = f.touchdown
        metrics.extend([("Touchdown", f"{td['t'] - start:.1f} s"),
                        ("Sink rate", f"{-td['vs_mps']:.2f} m/s"),
                        ("Ground speed", f"{td['gs_mps']:.2f} m/s")])
    if f.gear is not None:
        metrics.append(("Gear down", f"{f.gear - start:.1f} s"))
    if f.takeoff is not None:
        metrics.append(("Takeoff (est.)", f"{f.takeoff - start:.1f} s"))
    distance = np.linalg.norm(np.diff(f.plane.xyz, axis=0), axis=1).sum()
    return metrics + [("Distance flown", f"{distance/1000:.1f} km"),
                      ("Peak altitude", f"{f.plane.xyz[:, 1].max():,.0f} m")]


def release_metrics(f):
    shot = f.shot
    start = shot.launches[0]
    position = f.plane.at(start)
    metrics = []
    if shot.contact:
        distance = np.linalg.norm(shot.contact.at(start) - position)
        metrics.append(("Target range", f"{distance/1000:.2f} km"))
    return metrics + [("Airspeed", f"{shot.speed:.0f} m/s"), ("Altitude MSL", f"{position[1]:,.0f} m")]


def facts(draw, f):
    question, answer = headline(f)
    color = PINK if f.shot and f.shot.outcome in ("Miss", "Incomplete") else GOLD
    text(draw, 32, 56, question, 55, width=995)
    text(draw, RIGHT, 56, answer, 57, color, "rm", 830)
    shot = f.shot
    text(draw, X, 150, shot.weapon if shot else f.aircraft, 49, width=540)
    if f.restarted:
        text(draw, RIGHT, 150, "Attempt 1", 32, MUTED, "rm")
    if not shot:
        for i, (label, value) in enumerate(aircraft_metrics(f)):
            text(draw, X, 236 + i * 65, label, 37, MUTED)
            text(draw, RIGHT, 236 + i * 65, value, 42, anchor="rm")
        return

    count = len(shot.rounds)
    start = shot.launches[0]
    if shot.outcome == "Incomplete":
        elapsed = shot.rounds[shot.main].time[-1] - shot.launches[shot.main]
        text(draw, X, 245, f"Tracked for {elapsed:.1f} s after launch", 42, width=865)
        text(draw, X, 316, f"Last altitude: {shot.rounds[shot.main].xyz[-1, 1]:,.0f} m", 38)
        text(draw, X, 385, "Mission restarted" if f.restarted else "No end event", 34, MUTED)
    elif count > 1:
        if not f.restarted:
            text(draw, RIGHT, 150, f"{shot.ends[shot.main]['flight_s']:.2f} s in flight", 32, MUTED, "rm")
        rocket = np.array([[0, -31], [6, -19], [6, 10], [12, 22], [12, 28], [0, 24],
                           [-12, 28], [-12, 22], [-6, 10], [-6, -19]])
        for i, hit in enumerate(shot.strikes):
            shape(draw, rocket * min(1, 14 / count) + [X + 15 + i * min(42, 420 / count), 243],
                  GOLD if hit else PINK)
        text(draw, RIGHT, 237, f"{np.ptp(shot.launches):.2f} s launch span", 38, anchor="rm", width=430)
        label = f"{count} launched"
        if shot.target and all("struck" in e for e in shot.ends):
            label = f"{sum(shot.strikes)} struck the {shot.target.split()[-1].lower()}"
        text(draw, X, 319, label, 43, GOLD, width=870)
        times = [e["t"] for e in shot.ends]
        if (shot.strikes[0] and min(times) == times[0]
                and all(e["reason"] in ("impact", "proximity") for e in shot.ends)):
            delay = math.ceil((max(times) - times[0] - 1e-9) * 10) / 10
            text(draw, X, 383, f"{count - 1} detonated within {delay:g} s of the first hit", 39, width=875)
    else:
        if shot.contact and not f.restarted:
            text(draw, RIGHT, 150, f"Target at {shot.contact.xyz[-1, 1]:,.0f} m", 32, MUTED, "rm", 310)
        if shot.outcome == "Miss" or not shot.attempts or start - shot.attempts[-1][0] > 0.5:
            text(draw, X, 255, f"Time in flight: {shot.ends[0]['flight_s']:.2f} s", 39)
            reason = shot.ends[0]["reason"].replace("_", " ")
            text(draw, X, 339, f"End event: {reason}", 38, MUTED)
        else:
            for x, label in zip([X, 1195, 1400, 1550], ["Trigger", "Altitude", "Pitch", "Result"]):
                text(draw, x, 224, label, 29, MUTED)
            for i, (t, alt, pitch) in enumerate(shot.attempts[-3:]):
                y = 272 + i * 52
                last = t == shot.attempts[-1][0]
                color = GOLD if last else WHITE
                result = "Fired" if last else "No launch"
                if not last and shot.rule:
                    feet, degrees = shot.rule
                    if alt <= feet * 0.3048:
                        result = f"Below {feet:,} ft"
                    elif pitch < degrees:
                        result = f"Nose below {degrees:g}°"
                text(draw, X, y, f"{t - f.plane.time[0]:.1f} s", 36, color)
                text(draw, 1195, y, f"{alt:,.0f} m", 36, color)
                text(draw, 1400, y, f"{pitch:.1f}°", 36, color)
                text(draw, 1550, y, result, 35, color, width=330)

    line(draw, [(X, 430), (RIGHT, 430)], GRID)
    when = "At first release" if count > 1 else "At release"
    text(draw, X, 469, f"{when}, {start - f.plane.time[0]:.1f} s (estimated)", 32, CYAN)
    for x, (label, value) in zip([X, 1308, 1594], release_metrics(f)):
        text(draw, x, 525, value, 45)
        text(draw, x, 577, label, 29, MUTED)


def timeline(draw, f, ground, ceiling, duration, compact):
    line(draw, [(X, 625), (RIGHT, 625)], GRID)
    text(draw, X, 669, "Altitude above sea level", 34)
    box(draw, (1735, 660, 1764, 682), "#74896e")
    text(draw, RIGHT, 669, "Ground", 28, MUTED, "rm")
    left, right, top, bottom = 1120, 1840, 726, 984
    start = f.plane.time[0]
    shot = f.shot

    def x(t):
        return left + (right - left) * (t - start) / duration

    def y(h):
        return bottom - (bottom - top) * h / ceiling

    for h in (0, ceiling / 2, ceiling):
        line(draw, [(left, y(h)), (right, y(h))], GRID)
        text(draw, left - 15, y(h), f"{h:,.0f}", 25, MUTED, "rm")
    for t in np.arange(0, duration + 1e-6, tick_step(duration / 4)):
        text(draw, x(start + t), 1024, f"{t:g} s", 26, WHITE, "mm")
    main = shot.rounds[shot.main] if shot else f.plane
    t, xy = main.time, main.east_north
    if shot:
        before = f.plane.time < shot.launches[shot.main]
        t = np.r_[f.plane.time[before], t]
        xy = np.vstack([f.plane.east_north[before], xy])
    ys = y(np.maximum(ground(xy), 0))
    for segment in np.ma.clump_unmasked(np.ma.masked_invalid(ys)):
        xs = x(t[segment])
        shape(draw, [(xs[0], bottom), *zip(xs, ys[segment]), (xs[-1], bottom)], "#74896e")
    if shot and shot.rule:
        feet = shot.rule[0]
        level = y(feet * 0.3048)
        for a in range(left, right, 19):
            line(draw, [(a, level), (a + 11, level)], CYAN, 2)
        label = f"{feet * 0.3048:,.0f} m" + ("" if compact else f" ({feet:,} ft)")
        text(draw, left, level - 36, label, 28, CYAN)
    if shot and shot.contact and np.ptp(shot.contact.east_north, axis=0).max() > 100:
        target = np.column_stack((x(shot.contact.time), y(shot.contact.xyz[:, 1])))
        path(draw, target, shot.contact.xyz[:, 1] / ceiling, 3, outline=False)
        label = shot.target.split()[-1].capitalize() if compact else shot.target
        text(draw, min(target[0, 0], right - 330), target[0, 1] + 25, label, 25, GOLD, width=310)
    for route in [f.plane, *reversed(shot.rounds if shot else [])]:
        points = np.column_stack((x(route.time), y(route.xyz[:, 1])))
        path(draw, points, route.xyz[:, 1] / ceiling, 6 if route is main else 3, outline=False)
    if not shot:
        for at, label in [(f.takeoff, "Takeoff"), (f.gear, "Gear down"),
                          (f.touchdown and f.touchdown["t"], "Touchdown")]:
            if at is not None:
                p = np.array([x(at), y(f.plane.at(at)[1])])
                mark(draw, p, "down" if label == "Touchdown" else "launch")
                anchor = {"Takeoff": "lm", "Gear down": "rm", "Touchdown": "mm"}[label]
                text(draw, min(p[0], right - 50), p[1] - 60, label, 25, WHITE, anchor)
        return
    for at in shot.launches:
        line(draw, [(x(at), bottom - 18), (x(at), bottom)], WHITE, 3)
    launch = np.array([x(shot.launches[0]), y(f.plane.at(shot.launches[0])[1])])
    mark(draw, launch, "launch")
    rising = main.xyz[-1, 1] > main.xyz[0, 1]
    if shot.outcome == "Incomplete":
        text(draw, launch[0] - 36, launch[1] - 60, "Launch", 27, WHITE, "rm")
        return
    hit = shot.outcome in ("Destroyed", "Hit")
    end = np.array([x(shot.ends[shot.main]["t"]), y(main.xyz[-1, 1])])
    mark(draw, end, "hit" if hit else "end")
    text(draw, launch[0] - 20, launch[1] - 45 if rising else launch[1] + 47, "Launch", 27, WHITE, "rm")
    text(draw, end[0] - 45, end[1] + 28 if rising else end[1] - (75 if hit else 32),
         "Hit" if hit else "Miss" if shot.outcome == "Miss" else "End", 27, GOLD if hit else PINK, "rm")
    text(draw, x(f.plane.time[-1]), y(f.plane.xyz[-1, 1]) + (68 if rising else -42), f.aircraft, 25, MUTED, "rm")


def comparison(images, flights):
    image = Image.new("RGB", (3840, 2160), INK)
    draw = ImageDraw.Draw(image)
    a, b = flights
    title = a.aircraft if a.aircraft == b.aircraft else "Flight comparison"
    if a.touchdown and b.touchdown:
        change = f"Sink rate: {-a.touchdown['vs_mps']:.2f} to {-b.touchdown['vs_mps']:.2f} m/s"
    elif a.shot and b.shot:
        if a.shot.weapon == b.shot.weapon:
            title = a.shot.weapon
        if a.shot.outcome != b.shot.outcome:
            change = f"{a.shot.outcome} to {b.shot.outcome}"
        else:
            change = f"Same result: {a.shot.outcome.lower()}"
            if a.shot.outcome in ("Hit", "Destroyed"):
                before, after = (f"{s.ends[s.main]['flight_s']:.2f}" for s in (a.shot, b.shot))
                if before != after:
                    change = f"Time to hit: {before} to {after} s"
    else:
        change = f"Peak altitude: {a.plane.xyz[:,1].max():,.0f} to {b.plane.xyz[:,1].max():,.0f} m"
    text(draw, 32, 50, title, 52, width=720)
    text(draw, RIGHT, 50, change, 52, GOLD, "rm", 1090)
    for i, (sheet, flight) in enumerate(zip(images, flights)):
        x = 30 + i * 960
        terrain_crop = sheet.crop((LEFT * 2, TOP * 2, (LEFT + SIDE) * 2, (TOP + SIDE) * 2))
        image.paste(terrain_crop.resize((1270, 1270)), (2 * x, 208))
        chart = sheet.crop((X * 2, 1250, RIGHT * 2, 2110))
        image.paste(chart.resize((1740, 620)), (2 * x + 30, 1490))
        col = x + 659
        text(draw, col, 135, "After" if i else "Before", 44, CYAN)
        if flight.restarted:
            text(draw, col, 175, "Attempt 1", 26, MUTED)
        metrics = release_metrics(flight) if flight.shot else aircraft_metrics(flight)
        if flight.shot:
            metrics[:0] = [("Result", flight.shot.outcome),
                           ("Release", f"{flight.shot.launches[0] - flight.plane.time[0]:.1f} s")]
        for j, (key, value) in enumerate([(k, v) for k, v in metrics if k != "Distance flown"][:5]):
            text(draw, col, 222 + j * 108, key, 29, MUTED, width=240)
            text(draw, col, 266 + j * 108, value, 39, width=240)
    return image


@threadpool_limits.wrap(limits=1, user_api="blas")
def render(flights, game, world):
    routes = [route for f in flights for route in f.routes]
    points = np.concatenate([r.east_north for r in routes])
    center = (points.min(axis=0) + points.max(axis=0)) / 2
    metres = max(1, np.ptp(points, axis=0).max() / (SIDE - 230))
    ground = terrain(game, world, center, SIDE * metres / 2 + 600)
    axis = (np.arange(SIDE) - SIDE / 2) * metres
    heights = ground(center[0] + axis, center[1] - axis[:, None])
    relief = terrain_image(heights, metres).resize((SIDE * 2, SIDE * 2))
    peak = max(100, max(r.xyz[:, 1].max() for r in routes))
    step = 10 ** int(np.log10(peak)) / 5
    ceiling = int(np.ceil(peak / step) * step)
    duration = max(f.duration for f in flights)
    sheets = []
    for flight in flights:
        image = Image.new("RGB", (3840, 2160), INK)
        image.paste(relief, (LEFT * 2, TOP * 2))
        draw = ImageDraw.Draw(image)
        flight_map(image, draw, flight, world, ceiling, center, metres)
        if not np.isfinite(heights).all():
            box(draw, (668, 984, 938, 1028))
            text(draw, 803, 1004, "Hatch: no terrain data", 24, MUTED, "mm")
        if len(flights) == 1:
            facts(draw, flight)
        timeline(draw, flight, ground, ceiling, duration, len(flights) == 2)
        sheets.append(image)
    result = sheets[0] if len(sheets) == 1 else comparison(sheets, flights)
    return result.resize((1920, 1080), Image.Resampling.LANCZOS)


def load(run, args):
    meta = json.loads((run / "run.json").read_text(encoding="utf-8"))
    mission = Path(meta["mission"])
    if (run / mission.name).is_file():
        mission = run / mission.name
    if not mission.is_file():
        raise ValueError("Missing the mission file; put a copy in the run folder")
    key = json.loads(mission.read_text(encoding="utf-8-sig"))["MapKey"]["Path"]
    world = {"": "Heartland", "Terrain1": "Heartland", "Heartland": "Heartland",
             "Inland": "Inverno", "Terrain_inland1": "Inverno"}.get(key)
    if not world:
        raise ValueError("Unknown map; the flight sheet supports Heartland and Inverno")
    path = run / "trace.jsonl"
    with (path.open("rb") if path.exists() else gzip.open(run / "trace.jsonl.gz")) as stream:
        flight = read_flight(map(json.loads, stream), args.name, args.rule)
    return flight, world, args.game or Path(meta["game_dir"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("runs", nargs="+", type=Path)
    parser.add_argument("--output", type=Path, required=True, help="Directory for the PNG files")
    parser.add_argument("--compare", action="store_true", help="Compare two runs in before, after order")
    parser.add_argument("--game", type=Path, help="Installed game directory (default: run.json)")
    parser.add_argument("--name", action="append", default=[], metavar="TYPE=DISPLAY")
    parser.add_argument("--rule", action="append", default=[], metavar="WEAPON=FEET,PITCH")
    args = parser.parse_args()
    try:
        args.name = dict(pair.split("=", 1) for pair in args.name)
        rules = dict(pair.split("=", 1) for pair in args.rule)
        args.rule = {k: (int(feet), float(pitch)) for k, v in rules.items() for feet, pitch in [v.split(",")]}
        if args.compare and len(args.runs) != 2:
            raise ValueError("Comparison needs two runs in before, after order")
        args.output.mkdir(parents=True, exist_ok=True)
        for group in [args.runs] if args.compare else [[run] for run in args.runs]:
            flights, maps, games = zip(*(load(run, args) for run in group))
            if len(set(maps)) != 1:
                raise ValueError("The two runs need the same map")
            dest = args.output / ("comparison.png" if args.compare else group[0].name + ".png")
            if dest.exists():
                raise ValueError(f"Choose a new output folder; {dest} already exists")
            image = render(flights, games[0], maps[0])
            with dest.open("xb") as stream:
                image.save(stream, "PNG")
            print(dest)
    except FileNotFoundError as error:
        parser.exit(2, f"Missing file: {error.filename}.\n")
    except KeyError as error:
        parser.exit(2, f"Missing required field or terrain tile: {error.args[0]}.\n")
    except (TypeError, AttributeError):
        parser.exit(2, "A required recording or terrain field is missing or invalid.\n")
    except (OSError, ValueError, EOFError) as error:
        parser.exit(2, f"{error}.\n")


if __name__ == "__main__":
    main()
