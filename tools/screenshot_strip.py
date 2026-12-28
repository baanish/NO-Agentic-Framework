"""Make a preview strip from PNGs or compare named shots across runs at native size."""

import argparse
import json
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


def crop_box(sources, crop):
    x, y, width, height = crop
    if min(x, y) < 0 or min(width, height) < 1:
        raise ValueError("Use nonnegative coordinates and positive dimensions")
    box = x, y, x + width, y + height
    for path in sources:
        with Image.open(path, formats=["PNG"]) as image:
            if box[2] > image.width or box[3] > image.height:
                raise ValueError(f"Crop exceeds {path} ({image.width}x{image.height})")
    return box


def prepare(output, sources, crop):
    box = crop_box(sources, crop)
    output.mkdir()
    strip = Image.new("RGB", (480, 300 * len(sources)), "black")
    draw = ImageDraw.Draw(strip)
    frames = []
    for number, path in enumerate(sources, 1):
        label = f"Frame {number}"
        top = (number - 1) * 300
        draw.text((8, top + 6), label, fill="white")
        with Image.open(path, formats=["PNG"]) as image:
            detail = output / f"crop-{number}.png"
            image.crop(box).save(detail)
            preview = image.convert("RGBA")
            preview.thumbnail((480, 270))
            strip.paste(preview, (0, top + 30), preview)
        frames.append(dict(label=label, original=str(path.absolute()), crop=str(detail)))
    overview = output / "strip.png"
    strip.save(overview)
    return dict(strip=str(overview), frames=frames)


def compare(output, runs, crop):
    columns = [(label, Path(run) / "shots") for label, run in runs]
    names = sorted({path.name for _, folder in columns for path in folder.glob("*.png")})
    if not names:
        raise ValueError("No shots/*.png found in the runs")
    for label, folder in columns:
        if not label.strip():
            raise ValueError(f"Give run {folder.parent} a label")
        for name in names:
            if not (folder / name).is_file():
                raise ValueError(f"{label} ({folder.parent}) is missing {name}")
    sources = (folder / name for _, folder in columns for name in names)
    box = crop_box(sources, crop) if crop else None
    font = ImageFont.load_default(size=24)
    output.mkdir()
    for name in names:
        frames = []
        for label, folder in columns:
            with Image.open(folder / name, formats=["PNG"]) as image:
                frame = image.crop(box)
                frames.append((label, frame, max(frame.width, font.getbbox(label)[2] + 16)))
        size = sum(width for _, _, width in frames), 48 + max(frame.height for _, frame, _ in frames)
        sheet = Image.new("RGB", size)
        draw = ImageDraw.Draw(sheet)
        left = 0
        for label, frame, width in frames:
            draw.text((left + 8, 8), label, font=font, fill="white")
            sheet.paste(frame, (left, 48))
            left += width
        sheet.save(output / name)
    return dict(sheets=[str(output / name) for name in names])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="new directory")
    parser.add_argument("sources", nargs="*", type=Path)
    parser.add_argument("--run", action="append", nargs=2, metavar=("LABEL", "FOLDER"),
                        help="compare two or three runs, one --run per column")
    parser.add_argument("--crop", nargs=4, type=int,
                        metavar=("X", "Y", "WIDTH", "HEIGHT"))
    args = parser.parse_args()
    try:
        if args.run:
            if args.sources or not 2 <= len(args.run) <= 3:
                parser.error("Give two or three --run LABEL FOLDER pairs and no PNG arguments")
            result = compare(args.output.absolute(), args.run, args.crop)
        else:
            if not args.sources or not args.crop:
                parser.error("A preview strip needs PNG files and --crop X Y WIDTH HEIGHT")
            result = prepare(args.output.absolute(), args.sources, args.crop)
        print(json.dumps(result))
    except (OSError, ValueError, Image.DecompressionBombError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
