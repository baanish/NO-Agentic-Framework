import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

from PIL import Image


class ScreenshotStripTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.source = self.root / "strip.png"
        image = Image.new("RGB", (960, 540), "red")
        image.putpixel((11, 21), (0, 255, 0))
        image.save(self.source)

    def invoke(self, output, *sources):
        tool = Path(__file__).with_name("screenshot_strip.py")
        return subprocess.run(
            [sys.executable, tool, output, *sources, "--crop", "10", "20", "3", "2"],
            capture_output=True, text=True)

    def test_order_labels_and_native_pixels(self):
        second = self.root / "another frame.png"
        Image.new("RGB", (13, 22), "blue").save(second)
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
        with Image.open(first["crop"]) as detail:
            self.assertEqual(detail.size, (3, 2))
            self.assertEqual(detail.getpixel((1, 1)), (0, 255, 0))
        with Image.open(last["crop"]) as detail:
            self.assertEqual(detail.getpixel((2, 1)), (0, 0, 255))
        self.assertEqual(originals, [self.source.read_bytes(), second.read_bytes()])

    def test_output_containing_original_is_refused(self):
        before = self.source.read_bytes()
        result = self.invoke(self.root, self.source)
        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(self.source.read_bytes(), before)
        self.assertEqual(list(self.root.iterdir()), [self.source])

    def test_crop_outside_second_image(self):
        small = self.root / "small.png"
        Image.new("RGB", (12, 22)).save(small)
        output = self.root / "review"
        result = self.invoke(output, self.source, small)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Crop exceeds", result.stderr)
        self.assertFalse(output.exists())


if __name__ == "__main__":
    unittest.main()
