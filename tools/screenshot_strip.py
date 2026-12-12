"""Prepare a labeled overview and native detail crops from local screenshots."""

import argparse
import json
from pathlib import Path

from PIL import Image, ImageDraw


def save(image, path):
    with path.open("xb") as stream:
        image.save(stream, format="PNG")
    return str(path)


def prepare(output, sources, crop):
    x, y, width, height = crop
    if min(x, y) < 0 or min(width, height) < 1:
        raise ValueError("Use nonnegative coordinates and positive dimensions")
    box = x, y, x + width, y + height
    for path in sources:
        with Image.open(path, formats=["PNG"]) as image:
            if box[2] > image.width or box[3] > image.height:
                raise ValueError(f"Crop exceeds {path} ({image.width}x{image.height})")

    output.mkdir()
    strip = Image.new("RGB", (480, 300 * len(sources)), "black")
    draw = ImageDraw.Draw(strip)
    frames = []
    for number, path in enumerate(sources, 1):
        label = f"Frame {number}"
        top = (number - 1) * 300
        draw.text((8, top + 6), label, fill="white")
        with Image.open(path, formats=["PNG"]) as image:
            detail = save(image.crop(box), output / f"crop-{number}.png")
            preview = image.convert("RGBA")
            preview.thumbnail((480, 270))
            strip.paste(preview, (0, top + 30), preview)
        frames.append(dict(label=label, original=str(path.absolute()), crop=detail))
    return dict(strip=save(strip, output / "strip.png"), frames=frames)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="new directory")
    parser.add_argument("sources", nargs="+", type=Path)
    parser.add_argument("--crop", required=True, nargs=4, type=int,
                        metavar=("X", "Y", "WIDTH", "HEIGHT"))
    args = parser.parse_args()
    try:
        print(json.dumps(prepare(args.output.absolute(), args.sources, args.crop)))
    except (OSError, ValueError, Image.DecompressionBombError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
