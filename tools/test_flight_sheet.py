import unittest

from flight_sheet import headline, read_flight, release_metrics


def sample(t):
    own = dict(id=1, name="Jet", type="Fighter", pos=dict(x=t, y=100, z=0),
               station=dict(name="Rocket", ammo=int(t < 0.2)), pitch_deg=10, tas_mps=100)
    contacts = [dict(id=2, name="Truck", type="Truck", live=True, pos=dict(x=40, y=0, z=0))]
    if t >= 0.2:
        contacts.append(dict(id=3, name="", type="Rocket", live=True, pos=dict(x=10, y=50, z=0)))
    return dict(k="s", t=t, own=own, contacts=contacts)


def launch():
    return [sample(0), dict(k="e", t=0.2, name="own_launch", missile_id=3, type="Rocket", target="Truck"),
            sample(0.2), sample(0.4)]


def end(result):
    return dict(k="e", name="missile_end", missile_id=3, t=0.45, f=12,
                result=result, struck="", reason="impact", flight_s=0.25)


class FlightSheetTests(unittest.TestCase):
    def test_restart_does_not_borrow_an_end_from_the_next_attempt(self):
        rows = launch() + [dict(k="c", name="restart", reply={"ok": True}), end("miss")]
        flight = read_flight(rows, {}, {})
        self.assertTrue(flight.restarted)
        self.assertEqual(flight.shot.outcome, "Incomplete")
        self.assertEqual(flight.shot.rounds[0].time[-1], 0.4)

    def test_miss_and_nearby_explosion_do_not_credit_a_kill(self):
        kill = dict(k="e", name="kill", unit="Truck", by="Jet", f=12)
        self.assertEqual(read_flight(launch() + [end("miss"), kill], {}, {}).shot.outcome, "Miss")
        self.assertEqual(read_flight(launch() + [end("hit")], {}, {}).shot.outcome, "Unconfirmed")
        self.assertEqual(read_flight(launch() + [end("hit"), kill], {}, {}).shot.outcome, "Destroyed")

    def test_second_round_gets_the_kill_but_range_is_at_first_release(self):
        rows = launch()
        rows[3:3] = [dict(rows[1], missile_id=4, t=0.3), sample(0.3)]
        rows[-2]["contacts"][0]["pos"]["x"] = 70
        rows[-1]["contacts"][0]["pos"]["x"] = 100
        for row in rows[-2:]:
            row["contacts"].append(dict(row["contacts"][-1], id=4))
        rows.extend([end("miss"), dict(end("hit"), missile_id=4, flight_s=0.15),
                     dict(k="e", name="kill", unit="Truck", by="Jet", f=12)])
        flight = read_flight(rows, {}, {})
        self.assertEqual(flight.shot.main, 1)
        self.assertEqual(flight.duration, 0.45)
        self.assertIn("0.15 s", headline(flight)[1])
        self.assertEqual(release_metrics(flight)[0], ("Target range", "0.11 km"))

    def test_same_frame_trigger_uses_station_selected_since_last_sample(self):
        rows = launch()
        rows[2] = sample(0.25)
        rows[0]["own"].update(station=dict(name="Gun", ammo=90), stations=[dict(name="1", weapon="Rocket")])
        rows[1:1] = [dict(k="c", name="act", args=[arg], t=t, reply={"ok": True})
                     for t, arg in [(0.1, "station=1"), (0.2, "fire=1")]]
        shot = read_flight(rows, {}, {}).shot
        self.assertEqual(shot.weapon, "Rocket")
        self.assertEqual(shot.attempts, [(0.2, 100, 10)])

    def test_target_survives_first_strike_and_is_still_tracked_at_second_miss(self):
        rows = launch()
        rows.insert(2, dict(rows[1], missile_id=4))
        for row in rows[-2:]:
            row["contacts"].append(dict(row["contacts"][-1], id=4))
        rows.append(dict(end("hit"), struck="Truck"))
        for t in (0.6, 0.8, 1.0):
            row = sample(t)
            row["contacts"][-1]["id"] = 4
            rows.append(row)
        rows.append(dict(end("miss"), t=1.1, missile_id=4))
        shot = read_flight(rows, {}, {}).shot
        self.assertEqual(shot.outcome, "Hit")
        self.assertEqual(shot.contact.time[-1], 1.0)

    def test_missing_missile_positions_stop_the_sheet(self):
        rows = launch()
        for row in rows:
            if row["k"] == "s":
                row["contacts"] = row["contacts"][:1]
        with self.assertRaisesRegex(ValueError, "Missing weapon contact"):
            read_flight(rows, {}, {})

    def test_touchdown_uses_the_event_not_the_last_speed(self):
        rows = [dict(k="h", hz=1), sample(0), dict(k="e", name="touchdown", t=0.1, gs_mps=60, vs_mps=-2.3), sample(1)]
        flight = read_flight(rows, {}, {})
        self.assertIsNone(flight.shot)
        self.assertEqual(flight.touchdown["vs_mps"], -2.3)


if __name__ == "__main__":
    unittest.main()
