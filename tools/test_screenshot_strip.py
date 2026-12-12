import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

from PIL import Image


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

    def test_output_containing_original_is_refused(self):
        before = self.source.read_bytes()
        files = set(self.source.parent.iterdir())
        result = self.invoke(self.source.parent, self.source)
        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(self.source.read_bytes(), before)
        self.assertEqual(set(self.source.parent.iterdir()), files)

    def test_crop_outside_second_image(self):
        small = fixture("narrow.png")
        output = self.root / "review"
        result = self.invoke(output, self.source, small)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Crop exceeds", result.stderr)
        self.assertFalse(output.exists())


if __name__ == "__main__":
    unittest.main()
