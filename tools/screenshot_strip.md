# Screenshot strip

`screenshot_strip.py` turns a set of screenshots into one image, the previews stacked in a vertical strip, plus a full-resolution crop of the same area from each. Use it to review the screenshots of a visual check. A check that doesn't depend on the picture doesn't need screenshots.

It needs Python 3.10 or later with Pillow. From the repository root:

```sh
python tools/screenshot_strip.py review before.png after.png --crop 100 50 240 80
```

- `review` is the output folder. It must not exist yet, and its parent must.
- The screenshots follow, in the order you want them, as RGB or RGBA PNGs.
- `--crop` takes left, top, width and height in the screenshots' own pixels, from the top-left corner. The same rectangle must fit inside every screenshot.

The output folder gets `strip.png`, with each screenshot scaled down to at most 480 by 270 pixels under a `Frame 1`, `Frame 2`, ... label, and `crop-1.png`, `crop-2.png`, ... at full resolution. The JSON printed to stdout lists the strip and, for each frame, its label, original path and crop path. Use the crops for detail and go back to the originals for anything they don't settle.

The tool never overwrites a file. If a write fails partway, the output folder may be left half written, so run it again with a new folder name.

Run its tests with `python tools/test_screenshot_strip.py -v`. They need no game.
