"""A flat wing with one spar on top. Run with python tests/test_panel_plan.py."""

import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "skills/nuclear-option-modding/scripts"))
from panel_plan import check, draw


PLAN = {"spar": [[-1, 0.25, 0], [1, 0.25, 0]]}
PAINT = [(x / 20, 0.25, 0) for x in range(-20, 21)]


class PanelPlan(unittest.TestCase):
    def test_spar_covers_the_span(self):
        self.assertEqual(list(check(PLAN, PAINT, 0.05)), [])

    def test_gap_between_endpoints(self):
        paint = [p for p in PAINT if abs(p[0]) > 0.2]
        faults = list(check(PLAN, paint, 0.05))
        self.assertEqual(len(faults), 1)
        self.assertIn("spar: missing paint", faults[0])

    def test_extra_paint_under_the_spar(self):
        paint = PAINT + [(0, -0.25, 0)]
        self.assertEqual(list(check(PLAN, paint, 0.05)), [
            "paint outside the plan at (0, -0.25, 0)"
        ])

    def test_top_line_does_not_show_through_the_wing(self):
        mesh = [(x / 20, y, z / 20, shade) for x in range(-20, 21) for z in range(-10, 11)
                for y, shade in [(0.25, 180), (-0.25, 150)]]
        sheet = draw(PLAN, mesh, 20, 0.002)
        centre = sheet.width // 2
        self.assertEqual(sheet.getpixel((centre, 32 + 10)), 0)
        self.assertEqual(sheet.getpixel((centre, 32 + 21 + 32 + 10)), 150)

    def test_skin_thinner_than_a_pixel_still_hides_the_spar(self):
        plan = {"spar": [[-1, 0.005, 0], [1, 0.005, 0]]}
        mesh = [(x / 40, y, z / 40, 180) for x in range(-40, 41) for z in range(-10, 11)
                for y in [0.005, -0.005]]
        sheet = draw(plan, mesh, 40, 0.002)
        centre = sheet.width // 2
        self.assertEqual(sheet.getpixel((centre, 32 + 10)), 0)
        self.assertEqual(sheet.getpixel((centre, 32 + 21 + 32 + 10)), 180)


if __name__ == "__main__":
    unittest.main()
