import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


def fixture(name):
    return Path(__file__).resolve().parents[1] / "tests/NoAgenticFramework.Tests/Fixtures/screenshot_strip" / name


class ScreenshotStripTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.source = fixture("strip.png")

    def invoke(self, output, *sources):
        tool = Path(__file__).with_name("screenshot_strip.py")
        return subprocess.run(
            [sys.executable, tool, output, *sources, "--crop", "10", "20", "3", "2"],
            capture_output=True, text=True)

    def test_order_labels_and_native_pixels(self):
        second = fixture("color key.png")
        originals = [self.source.read_bytes(), second.read_bytes()]
        output = self.root / "review"
        result = self.invoke(output, self.source, second)
        self.assertEqual(result.returncode, 0, result.stderr)
        report = json.loads(result.stdout)
        first, last = report["frames"]
        self.assertEqual(first["label"], "Frame 1")
        self.assertEqual(last["label"], "Frame 2")
        self.assertEqual([first["original"], last["original"]], list(map(str, [self.source, second])))
        with Image.open(report["strip"]) as strip:
            self.assertEqual(strip.size, (480, 600))
            self.assertTrue(strip.crop((0, 0, 480, 30)).getbbox())
            self.assertTrue(strip.crop((0, 300, 480, 330)).getbbox())
            self.assertEqual(strip.getpixel((479, 299)), (255, 0, 0))
            self.assertEqual(strip.getpixel((0, 330)), (0, 0, 255))
            self.assertEqual(strip.getpixel((1, 330)), (0, 0, 0))
        with Image.open(first["crop"]) as detail:
            self.assertEqual(detail.size, (3, 2))
            self.assertEqual(detail.getpixel((1, 1)), (0, 255, 0))
        with Image.open(last["crop"]) as detail:
            self.assertEqual(detail.getpixel((2, 1)), (0, 0, 255))
        self.assertEqual(originals, [self.source.read_bytes(), second.read_bytes()])

    def test_existing_output_directory_is_refused(self):
        result = self.invoke(self.root, self.source)
        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(list(self.root.iterdir()), [])

    def test_crop_outside_second_image(self):
        small = fixture("narrow.png")
        output = self.root / "review"
        result = self.invoke(output, self.source, small)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Crop exceeds", result.stderr)
        self.assertFalse(output.exists())

    def test_named_sheets_preserve_labels_order_and_native_pixels(self):
        tool = Path(__file__).with_name("screenshot_strip.py")
        runs = []
        labels = ["Old", "New", "Stock"]
        names = ["tail.png", "nose.png"]
        for index, label in enumerate(labels):
            run = self.root / label
            (run / "shots").mkdir(parents=True)
            runs.extend(["--run", label, run])
            for view, name in enumerate(names):
                image = Image.new("RGB", (110, 12), (index, view, 128))
                image.putpixel((8, 5), (255, 255, 255))
                image.save(run / "shots" / name)

        for folder, flags, box in [("full", [], (0, 0, 110, 12)),
                                   ("detail", ["--crop", "5", "3", "100", "6"], (5, 3, 105, 9))]:
            output = self.root / folder
            result = subprocess.run([sys.executable, tool, output, *runs, *flags],
                                    capture_output=True, text=True)
            self.assertEqual(result.returncode, 0, result.stderr)
            width, height = box[2] - box[0], box[3] - box[1]
            for name in names:
                with Image.open(output / name) as sheet:
                    self.assertEqual(sheet.size, (3 * width, 48 + height))
                    for index, label in enumerate(labels):
                        left = index * width
                        header = Image.new("RGB", (width, 48))
                        ImageDraw.Draw(header).text((8, 8), label, font=ImageFont.load_default(size=24))
                        self.assertEqual(sheet.crop((left, 0, left + width, 48)), header)
                        with Image.open(self.root / label / "shots" / name) as source:
                            self.assertEqual(sheet.crop((left, 48, left + width, sheet.height)), source.crop(box))

    def test_shot_only_in_second_run_names_the_missing_run(self):
        for run in ["first", "second"]:
            shots = self.root / run / "shots"
            shots.mkdir(parents=True)
            Image.new("RGB", (10, 10)).save(shots / "nose.png")
        Image.new("RGB", (10, 10)).save(self.root / "second" / "shots" / "tail.png")
        output = self.root / "review"
        result = subprocess.run(
            [sys.executable, Path(__file__).with_name("screenshot_strip.py"), output,
             "--run", "Old", self.root / "first", "--run", "New", self.root / "second"],
            capture_output=True, text=True)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("first", result.stderr)
        self.assertIn("tail.png", result.stderr)
        self.assertFalse(output.exists())


if __name__ == "__main__":
    unittest.main()
