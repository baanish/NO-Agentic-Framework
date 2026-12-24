"""Draw panel lines on a sampled mesh, or compare them with the painter's line mask."""

import argparse
import csv
import itertools
import json
import math
from array import array
from collections import defaultdict
from pathlib import Path


def rows(path, width):
    with path.open(newline="", encoding="utf-8") as source:
        for number, row in enumerate(csv.reader(source), 1):
            values = tuple(map(float, row))
            if len(values) != width or not all(map(math.isfinite, values)):
                raise ValueError(f"{path}:{number}: expected {width} finite numbers")
            yield values


def samples(plan, step):
    if not isinstance(plan, dict) or not plan:
        raise ValueError("expected a plan of named lines")
    for name, points in plan.items():
        if not name.strip() or not isinstance(points, list) or len(points) < 2 or any(
            not isinstance(p, list) or len(p) != 3 or not all(map(math.isfinite, p)) for p in points
        ):
            raise ValueError(f"{name!r}: expected a name and at least two xyz points")
        yield name, tuple(points[0])
        for start, end in itertools.pairwise(points):
            count = math.ceil(math.dist(start, end) / step)
            for i in range(1, count + 1):
                yield name, tuple(a + (b - a) * i / count for a, b in zip(start, end))


def check(plan, paint, tolerance):
    """Match in both directions in 3D, including across texture cuts."""
    def cell(point):
        return tuple(math.floor(v / tolerance) for v in point)

    grid = defaultdict(list)
    for point in paint:
        grid[cell(point)].append(point)
    missing = {}
    matched = set()
    for name, point in samples(plan, tolerance / 2):
        near = False
        neighbours = (range(k - 1, k + 2) for k in cell(point))
        for key in itertools.product(*neighbours):
            for texel in grid.get(key, ()):
                if math.dist(point, texel) <= tolerance:
                    matched.add(texel)
                    near = True
        if not near:
            missing.setdefault(name, point)
    for name, point in missing.items():
        yield f"{name}: missing paint at {tuple(round(x, 5) for x in point)}"
    for group in grid.values():
        for texel in group:
            if texel not in matched:
                yield f"paint outside the plan at {texel}"
                return


def draw(plan, mesh, scale, depth_tolerance):
    from PIL import Image, ImageDraw, ImageFilter

    columns = [array("d") for _ in range(4)]
    for row in mesh:
        for column, value in zip(columns, row):
            column.append(value)
    if not columns[0] or min(columns[3]) < 0 or max(columns[3]) > 255:
        raise ValueError("expected mesh samples with shades from 0 to 255")
    lines = [point for _, point in samples(plan, 0.5 / scale)]
    views = []
    for title, u, v, depth, sign in (
        ("Top", 0, 2, 1, 1), ("Belly", 0, 2, 1, -1), ("Right", 2, 1, 0, 1)
    ):
        left, top = min(columns[u]), max(columns[v])
        width = round((max(columns[u]) - left) * scale) + 1
        height = round((top - min(columns[v])) * scale) + 1
        skin = Image.new("L", (width, height), 255)
        front = Image.new("F", skin.size, -math.inf)
        for x, y, z, shade in zip(columns[u], columns[v], columns[depth], columns[3]):
            at = round((x - left) * scale), round((top - y) * scale)
            if sign * z > front.getpixel(at):
                front.putpixel(at, sign * z)
                skin.putpixel(at, int(shade))
        ink = Image.new("L", skin.size)
        for p in lines:
            i, j = round((p[u] - left) * scale), round((top - p[v]) * scale)
            if 0 <= i < width and 0 <= j < height:
                if abs(sign * p[depth] - front.getpixel((i, j))) <= depth_tolerance:
                    ink.putpixel((i, j), 255)
        skin.paste(0, mask=ink.filter(ImageFilter.MaxFilter(3)))
        views.append((title, skin))
    sheet = Image.new("L", (max(im.width for _, im in views) + 32,
                            sum(im.height + 32 for _, im in views) + 16), 255)
    labels = ImageDraw.Draw(sheet)
    y = 0
    for title, image in views:
        labels.text((16, y + 8), title, fill=0)
        sheet.paste(image, ((sheet.width - image.width) // 2, y + 32))
        y += image.height + 32
    return sheet


def positive(text):
    value = float(text)
    if not math.isfinite(value) or value <= 0:
        raise argparse.ArgumentTypeError("expected a positive finite number")
    return value


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    modes = parser.add_subparsers(dest="mode", required=True)
    drawing = modes.add_parser("draw")
    drawing.add_argument("plan", type=Path)
    drawing.add_argument("mesh", type=Path, help="CSV: x,y,z,shade per skin sample")
    drawing.add_argument("output", type=Path)
    drawing.add_argument("--scale", type=positive, required=True, help="pixels per metre")
    drawing.add_argument("--depth", type=positive, required=True, help="depth tolerance in metres")
    checking = modes.add_parser("check")
    checking.add_argument("plan", type=Path)
    checking.add_argument("paint", type=Path, help="CSV: x,y,z per painted line sample")
    checking.add_argument("--tolerance", type=positive, required=True, help="match radius in metres")
    args = parser.parse_args()
    try:
        plan = json.loads(args.plan.read_text(encoding="utf-8"))
        if args.mode == "draw":
            draw(plan, rows(args.mesh, 4), args.scale, args.depth).save(args.output)
        else:
            faults = list(check(plan, rows(args.paint, 3), args.tolerance))
            for fault in faults:
                print(fault)
            if not faults:
                print("Paint matches the plan")
            return int(bool(faults))
    except (OSError, TypeError, ValueError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    raise SystemExit(main())
