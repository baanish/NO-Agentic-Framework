using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;
using Rules = NoAgenticFramework.Shared.ObservationRules;

namespace NoAgenticFramework.Tests;

/// <summary>The observation rules the plugin applies to game values, and how the runner reads the sample they make.</summary>
internal static class ObservationTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("compass degrees run clockwise from north, in [0, 360), with 359.999 reading 0", Compass),
        ("a relative bearing is clockwise from the nose, so behind-left reads about 210", Relative),
        ("pitch is nose up positive and roll is right wing down positive", Attitude),
        ("the gear's game states read as up, down, extending, retracting or unknown", Gear),
        ("truth.units lists another player's aircraft and leaves out the local player's own, missiles and scenery", TruthUnits),
        ("a missile ends as a hit only within 200 m of its target, and its reason follows Detonate's arguments", MissileEnd),
        ("a missile's closing speed is its velocity relative to its target along the line to it, negative while the range opens", ClosingSpeed),
        ("a missile's marker is outdated by the 2D marker's flag under the 2D HUD and by an unobserved track under the 3D HUD", MissileMarker),
        ("a part counts by its hit points as a fraction of new, and none once detached", PartHealth),
        ("a list of strings reads as one string and its count, a keyed list keys only the items with a name, and a watched name counts its visible instances", Flattening),
        ("every field a recorded sample holds is in the catalog", RecordedSampleMatchesCatalog),
        ("a catalog path no recorded sample holds fails, and reads as SKIP only when uncaptured paths are allowed", UncapturedSamplePaths),
        ("body rates, attack and sideslip read in the attitude's signs, and every pilot state is a word lint knows", FlightSigns),
        ("a runway offset reads right of the centreline and short of the touchdown point as positive, whatever way the runway runs", RunwayOffsets),
        ("mass properties weigh each body's centre and move each body's rotated tensor to the common centre by the parallel axis theorem", MassOfBodies),
        ("mass properties of one body, as on simple physics, are that body's own mass, centre and rotated tensor", MassOfOneBody),
        ("the UI name sweep reads every renderer's name again within its period and one sample, at 1, 10 and 100 Hz and on uneven frames, a slice at a time", NameSweep),
    };

    static string Tensor(double[,] inertia) => string.Join(" ", new[] { inertia[0, 0], inertia[1, 1], inertia[2, 2], inertia[0, 1], inertia[0, 2], inertia[1, 2], inertia[1, 0], inertia[2, 0], inertia[2, 1] }
        .Select(v => Number(Math.Round(v, 6))));

    static string Number(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

    static void MassOfBodies()
    {
        double[][] identity = { new double[] { 1, 0, 0 }, new double[] { 0, 1, 0 }, new double[] { 0, 0, 1 } };
        double[][] yawed = { new double[] { 0, 1, 0 }, new double[] { -1, 0, 0 }, new double[] { 0, 0, 1 } };
        var (massKg, com, inertia) = Rules.MassProperties(new[]
        {
            (1000.0, new double[] { 0, 0, 3 }, new double[] { 10, 20, 30 }, identity),
            (2000.0, new double[] { 1.5, 0, 0 }, new double[] { 100, 200, 300 }, yawed),
        });
        ExpectText(Number(massKg), "3000");
        ExpectText(string.Join(" ", com.Select(Number)), "1 0 1");
        ExpectText(Tensor(inertia), "6210 7620 1830 0 3000 0 0 3000 0");
    }

    static void MassOfOneBody()
    {
        double h = Math.Sqrt(0.5);
        var (massKg, com, inertia) = Rules.MassProperties(new[]
        {
            (9000.0, new double[] { 0.2, -0.1, 0.5 }, new double[] { 1000, 2000, 4000 }, new[] { new double[] { 1, 0, 0 }, new double[] { 0, h, h }, new double[] { 0, -h, h } }),
        });
        ExpectText(Number(massKg), "9000");
        ExpectText(string.Join(" ", com.Select(Number)), "0.2 -0.1 0.5");
        ExpectText(Tensor(inertia), "1000 3000 3000 0 0 -1000 0 0 -1000");
    }

    /// <summary>
    /// Eight samples: one recorded in a real fixture run while m1 closed (observe.sample.jsonl), one recorded from a stock jet in a hold
    /// with its flight fields (flight.sample.jsonl, run 20261012-113600-flight_telemetry), and one from a stock jet in a 4 g pull with an
    /// attached camera's block (camera.sample.jsonl, run 20261019-115715-attached_pull_push), and one from an observer in the open aircraft menu with the
    /// KR-67 bought (hangar.sample.jsonl, run 20261129-155123-take_an_aircraft, its installed workshop liveries left out), one from a
    /// Fighter1 with its air brake open (airbrake.sample.jsonl, run 20261201-231115-airbrake_fighter1), and one from a stock jet the game's
    /// landing AI flies 6 km short of Sandrift's runway (landing.sample.jsonl, run 20261201-222106-landing), and one from a stock jet
    /// with the full map closed (open_map.sample.jsonl, run 20261203-020611-open_map), and one from a stock helicopter in a face hold
    /// (face.sample.jsonl, run 20261210-024913-face_target), and one from a stock jet just after it launched an IRM-S2
    /// (own_missiles.sample.jsonl, run 20261210-220834-missile_speed), and one from a stock jet at its mission's first physics step
    /// (mission_step.sample.jsonl, run 20261215-121807-stamped_hold), and one from a stock jet with a custom loadout's four stations just after
    /// it fired one of them (stations.sample.jsonl, run 20261215-175016-loadout_stations). Every path they hold is in the catalog, a keyed item's paths (the missile
    /// m1, the contacts m1 and T1, the watched UI names, the compass among them, the twin-engine jet's engines 0 and 1, the helicopter's rotor and tail rotor 2 and 3, the player's missile 1, the jet's stations 0 to 3) as their catalog template, and every catalog path is in one of them,
    /// so the plugin and the catalog lint reads can't drift apart.
    /// </summary>
    static void RecordedSampleMatchesCatalog()
    {
        var samples = new[] { "observe.sample.jsonl", "flight.sample.jsonl", "camera.sample.jsonl", "observer.sample.jsonl", "hangar.sample.jsonl", "airbrake.sample.jsonl", "afterburner.sample.jsonl", "landing.sample.jsonl", "open_map.sample.jsonl", "face.sample.jsonl", "own_missiles.sample.jsonl", "mission_step.sample.jsonl", "stations.sample.jsonl", "hud.sample.jsonl" }.Select(f => LoadTrace(f).Single(r => r.Kind == RecordKinds.Sample));
        var keyed = new[]
            {
                (SampleFields.ThreatsMissiles, "m1"), (SampleFields.Contacts, "m1"), (SampleFields.Contacts, "T1"), (SampleFields.Ui, "AgenticFixtureArrow"), (SampleFields.Ui, "AgenticFixtureLabel"), (SampleFields.Ui, "compass"),
                (SampleFields.OwnEngines, "0"), (SampleFields.OwnEngines, "1"), (SampleFields.OwnEngines, "2"), (SampleFields.OwnEngines, "3"), (SampleFields.OwnMissiles, "1"),
                (SampleFields.OwnStations, "0"), (SampleFields.OwnStations, "1"), (SampleFields.OwnStations, "2"), (SampleFields.OwnStations, "3"),
            }
            .Select(k => (List: k.Item1, Prefix: $"{k.Item1}.{k.Item2}.")).ToList();
        string Template(string path) => keyed.FirstOrDefault(k => path.StartsWith(k.Prefix, StringComparison.Ordinal)) is { List: not null } k
            ? $"{k.List}.{SampleFields.AnyKey}.{path[k.Prefix.Length..]}" : path;
        // An empty list of objects (no contacts, no missiles) reads as "" beside its count, as an empty list of strings must; only
        // own.target is a list of strings in the catalog.
        var written = samples.SelectMany(s => s.Fields.Where(f => !(f.Value is "" && s.Fields.ContainsKey(f.Key + "." + SampleFields.Count) && !SampleFields.All.Contains(f.Key))))
            .Select(f => f.Key).Where(k => k is not (RecordFields.Kind or RecordFields.SimTime or RecordFields.WallTime or RecordFields.Frame))
            .Select(Template).Distinct().Order().ToList();
        MatchCatalog(written, SampleFields.All, AllowUncapturedSamplePaths);
    }

    /// <summary>
    /// Fails unless the recorded fields are exactly the catalog. With allowUncaptured, a catalog path no recorded sample holds reads as SKIP
    /// naming it, for a branch that adds a sample path before a run captures it; a recorded field the catalog lacks still fails.
    /// </summary>
    static void MatchCatalog(IReadOnlyList<string> written, IReadOnlyList<string> catalog, bool allowUncaptured)
    {
        var uncaptured = catalog.Except(written).Order().ToList();
        if (allowUncaptured && uncaptured.Count > 0 && !written.Except(catalog).Any())
        {
            throw new SkipException($"no recorded sample holds {string.Join(", ", uncaptured)}; capture one before merge (docs/REFERENCE.md, \"A new sample path\")");
        }

        ExpectText(string.Join(", ", written), string.Join(", ", catalog.Order()));
    }

    static void UncapturedSamplePaths()
    {
        var catalog = new[] { "a", "b", "c" };
        string Outcome(string[] written, bool allowUncaptured)
        {
            try
            {
                MatchCatalog(written, catalog, allowUncaptured);
                return "pass";
            }
            catch (SkipException skip)
            {
                return "skip: " + skip.Message;
            }
            catch (InvalidOperationException)
            {
                return "fail";
            }
        }

        ExpectText(Outcome(new[] { "a", "b", "c" }, false), "pass");
        ExpectText(Outcome(new[] { "a", "b", "c" }, true), "pass");
        ExpectText(Outcome(new[] { "a" }, false), "fail");
        ExpectContains(Outcome(new[] { "a" }, true), "skip: no recorded sample holds b, c;");
        ExpectText(Outcome(new[] { "a", "x" }, true), "fail");
    }

    static void MissileMarker()
    {
        ExpectText(Rules.MissileMarker(hud3d: false, markerOutdated: true, trackObserved: true), "outdated");
        ExpectText(Rules.MissileMarker(hud3d: false, markerOutdated: false, trackObserved: false), "live");
        ExpectText(Rules.MissileMarker(hud3d: true, markerOutdated: false, trackObserved: false), "outdated");
        ExpectText(Rules.MissileMarker(hud3d: true, markerOutdated: true, trackObserved: true), "live");
    }

    static void Compass()
    {
        ExpectText(string.Join(" ", new[] { (0.0, 1.0), (1.0, 0.0), (0.0, -1.0), (-1.0, 0.0), (1.0, 1.0) }.Select(v => Format.Number(Rules.CompassDeg(v.Item1, v.Item2)))), "0 90 180 270 45");
        ExpectText(Format.Number(Rules.CompassDeg(-0.00001, 1)), "0");
        ExpectText(Format.Number(Rules.CompassDeg(-0.0001, 1)), "359.99");

        // As run 20261001-184811-own_aircraft's state reply read before: 0.01 + 360 taken modulo 360 is 0.00999999999999091.
        Expect(Rules.CompassDeg(Math.Tan(0.01 * Math.PI / 180), 1) == 0.01 && Rules.CompassDeg(-Math.Tan(0.01 * Math.PI / 180), 1) == 359.99, "two decimals exactly");
    }

    /// <summary>The spawn the missile scenario makes: 3,000 m back and 1,500 m left of a north-flying player.</summary>
    static void Relative()
    {
        double bearing = Rules.CompassDeg(-1500, -3000);
        ExpectText(Format.Number(Rules.RelativeDeg(bearing, 0)), "206.57");
        ExpectText(Format.Number(Rules.RelativeDeg(30, 350)), "40");
        ExpectText(Format.Number(Rules.RelativeDeg(350, 30)), "320");
        ExpectText(Format.Number(Rules.RelativeDeg(90, 90)), "0");
        ExpectText(Format.Number(Rules.RelativeDeg(89.999, 90)), "0");
    }

    static void Attitude()
    {
        ExpectText(Format.Number(Rules.PitchDeg(Math.Sin(10 * Math.PI / 180))), "10");
        ExpectText(Format.Number(Rules.PitchDeg(1.0000001)), "90");

        // Banked 30 deg right: the right wing points down (right.y negative), the lift vector still mostly up.
        double bank = 30 * Math.PI / 180;
        ExpectText(Format.Number(Rules.RollDeg(-Math.Sin(bank), Math.Cos(bank))), "30");
        ExpectText(Format.Number(Rules.RollDeg(Math.Sin(bank), Math.Cos(bank))), "-30");
        ExpectText(Format.Number(Math.Abs(Rules.RollDeg(0, -1))), "180");
    }

    /// <summary>
    /// Unity turns positive about each axis clockwise looking along it: about x (right) the nose goes down, about y (up) it goes
    /// right, about z (forward) the right wing goes up.
    /// </summary>
    static void FlightSigns()
    {
        double rad = Math.PI / 180;
        var (pitch, roll, yaw) = Rules.BodyRatesDps(-10 * rad, 5 * rad, -20 * rad);
        ExpectText($"{Format.Number(Math.Round(pitch, 2))} {Format.Number(Math.Round(roll, 2))} {Format.Number(Math.Round(yaw, 2))}", "10 20 5");

        // Flying level with the nose 5 deg up, the air comes from below the nose; drifting right, it comes from the right.
        var (aoa, sideslip) = Rules.AirAnglesDeg(0, -Math.Sin(5 * rad) * 200, Math.Cos(5 * rad) * 200);
        ExpectText($"{Format.Number(Math.Round(aoa, 2))} {Format.Number(Math.Round(sideslip, 2))}", "5 0");
        ExpectText(Format.Number(Math.Round(Rules.AirAnglesDeg(Math.Sin(3 * rad) * 200, 0, Math.Cos(3 * rad) * 200).SideslipDeg, 2)), "3");
        ExpectText($"{Format.Number(Rules.EasMps(200, Rules.SeaLevelDensity))} {Format.Number(Rules.EasMps(200, Rules.SeaLevelDensity / 4))}", "200 100");

        var words = new[] { "PilotPlayerState", "AIPilotCombatModes", "AIPilotTakeoffState", "AIPilotLandingState", "AIPilotShortLandingState", "AIPilotTaxiState", "PilotParkedState", null }
            .Select(c => Rules.PilotWord(c, holding: false)).Append(Rules.PilotWord("PilotPlayerState", holding: true)).ToList();
        ExpectText(string.Join(" ", words), "player combat takeoff landing landing taxi parked other hold");
        Expect(words.All(SampleFields.PilotStates.Contains), "every word is one lint knows");
    }

    /// <summary>
    /// Landing east on a 300 m runway, 2,000 m short and 40 m south: right of the centreline. Landing north, 10 m west and 50 m
    /// past: left of it and past. On a carrier's angled deck running 084, 2,000 m short and 48 m left of its line.
    /// </summary>
    static void RunwayOffsets()
    {
        string Offsets(double dx, double dz, double fx, double fz) =>
            Rules.RunwayOffsetsM(dx, dz, fx, fz) is var (lateral, toTouchdown) ? $"{Format.Number(Math.Round(lateral, 2))} {Format.Number(Math.Round(toTouchdown, 2))}" : "";
        ExpectText(Offsets(-2000, -40, 300, 0), "40 2,000");
        ExpectText(Offsets(-10, 50, 0, 1), "-10 -50");

        double deck = 84 * Math.PI / 180, fx = Math.Sin(deck), fz = Math.Cos(deck);
        ExpectText(Offsets(-2000 * fx - 48 * fz, -2000 * fz + 48 * fx, 250 * fx, 250 * fz), "-48 2,000");
    }

    static void TruthUnits()
    {
        Expect(ObservationRules.TruthListsUnit(missileOrScenery: false, localPlayersAircraft: false), "another player's aircraft, or any other unit, is listed");
        Expect(!ObservationRules.TruthListsUnit(missileOrScenery: false, localPlayersAircraft: true), "the local player's own aircraft is left out");
        Expect(!ObservationRules.TruthListsUnit(missileOrScenery: true, localPlayersAircraft: false), "a missile or scenery is left out");
    }

    static void Gear()
    {
        var words = new[] { "LockedRetracted", "LockedExtended", "Extending", "Retracting", "Uninitialized" }.Select(Rules.GearWord).ToList();
        ExpectText(string.Join(" ", words), "up down extending retracting unknown");
        Expect(words.All(SampleFields.GearStates.Contains), "every word is one lint knows");
    }

    static void MissileEnd()
    {
        const string fuse = "proximity", armor = "impact";
        ExpectText($"{Rules.MissileResult(150, fuse)} {Rules.MissileResult(200, armor)} {Rules.MissileResult(200.5, armor)} {Rules.MissileResult(null, fuse)}", "hit hit miss miss");
        ExpectText($"{Rules.MissileResult(150, "shot_down")} {Rules.MissileResult(150, "terrain")} {Rules.MissileResult(150, "removed")} {Rules.MissileResult(150, "self_destruct")}",
            "miss miss miss miss");

        // Shot down outranks the rest: a missile killed by flak inside 200 m of its target is no proximity hit.
        var reasons = new[]
        {
            Rules.MissileReason((false, false, false), 40), Rules.MissileReason((true, false, false), 3), Rules.MissileReason((false, true, false), 2),
            Rules.MissileReason((true, true, false), 900), Rules.MissileReason((false, false, false), 1500), Rules.MissileReason((false, false, false), null),
            Rules.MissileReason(null, 40), Rules.MissileReason((false, false, true), 40), Rules.MissileReason((false, true, true), 1500),
        };
        ExpectText(string.Join(" ", reasons), "proximity impact terrain terrain self_destruct self_destruct removed shot_down shot_down");
        Expect(reasons.All(EventNames.Choices[EventFields.Reason].Contains), "every reason is one lint knows");
    }

    static void ClosingSpeed()
    {
        var closing = new[]
        {
            Rules.ClosingMps((0, 0, 1000), (0, 0, 600 - -200)),
            Rules.ClosingMps((0, 0, 1000), (0, 0, 600 - 250)),
            Rules.ClosingMps((3000, 0, 4000), (0, 0, 600)),
            Rules.ClosingMps((0, 0, -1000), (0, 0, 600)),
            Rules.ClosingMps((0, 0, 0), (0, 0, 600)),
        };
        ExpectText(string.Join(" ", closing.Select(Number)), "800 350 480 -600 0");
    }

    static void NameSweep()
    {
        var uneven = new Random(7);
        foreach (var (label, step) in new (string, Func<double>)[] { ("1 Hz", () => 1), ("10 Hz", () => 0.1), ("100 Hz", () => 0.01), ("uneven", () => 0.005 + uneven.NextDouble() * 0.3) })
        {
            const int renderers = 1234;
            var sweep = new UiNameSweep();
            var readAt = new double[renderers];
            double now = 0, maxStep = 0;
            Expect(sweep.Next(renderers, now).Count == 0, $"{label}: the first sample, after the watch read every name, reads none");
            while (now < 20)
            {
                double dt = step();
                now += dt;
                maxStep = Math.Max(maxStep, dt);
                var (start, count) = sweep.Next(renderers, now);
                Expect(count <= Math.Ceiling(renderers * dt / UiNameSweep.PeriodS), $"{label}: {count} names at a sample {dt} s after the last is more than its share");
                for (int k = 0; k < count; k++)
                {
                    readAt[(start + k) % renderers] = now;
                }

                for (int i = 0; i < renderers; i++)
                {
                    Expect(now - readAt[i] <= UiNameSweep.PeriodS + maxStep, $"{label}: renderer {i} unread for {now - readAt[i]:0.###} s at {now:0.###} s");
                    Expect(UiNameSweep.Covers((start, count), i, renderers) == (readAt[i] == now), $"{label}: Covers disagrees with the slice for renderer {i}");
                }
            }
        }
    }

    static void PartHealth()
    {
        ExpectText(string.Join(" ", new[] { Rules.PartHealth(100, false), Rules.PartHealth(25, false), Rules.PartHealth(-20, false), Rules.PartHealth(140, false), Rules.PartHealth(100, true) }
            .Select(Format.Number)), "1 0.25 0 1 0");
    }

    /// <summary>A sample as the plugin writes it, cut down: a contact named "" and a missile with no name beside named ones (Observation.cs writes UniqueName ?? ""), and no target.</summary>
    static void Flattening()
    {
        var r = TraceFile.Parse("""
            {"k":"s","own":{"target":[]},"contacts":[{"id":7,"name":"Agentic_Bandit","range_m":9000},{"id":8,"name":"","range_m":12000}],
             "threats":{"missiles":[{"id":41,"name":"m1","range_m":2400.5},{"id":42,"range_m":5000}]},"ui":{"Arrow":[{"visible":true},{"visible":false}],"Gone":[]}}
            """);
        ExpectText($"{r.Text("ui.Arrow.count")} {r.Text("ui.Arrow.enabled_count")} {r.Text("ui.Gone.count")} {r.Text("ui.Gone.enabled_count")}", "1 2 0 0");
        ExpectText(string.Join(" ", r.Fields.Keys.Where(k => k.StartsWith("contacts.", StringComparison.Ordinal) || k.StartsWith("threats.", StringComparison.Ordinal)).Order(StringComparer.Ordinal)),
            "contacts.Agentic_Bandit.id contacts.Agentic_Bandit.name contacts.Agentic_Bandit.range_m contacts.count threats.missiles.count threats.missiles.m1.id threats.missiles.m1.name threats.missiles.m1.range_m");
        ExpectText($"{r.Text("contacts.count")} {r.Text("threats.missiles.count")}", "2 2");
        Expect(r.Fields["own.target"] is "" && r.Fields["own.target.count"] is 0.0, "an empty list of names is \"\" and a count of 0");
        var named = TraceFile.Parse("""{"k":"s","own":{"target":["Bandit1","Bandit2"]}}""");
        Expect(named.Fields["own.target"] is "Bandit1 Bandit2" && named.Fields["own.target.count"] is 2.0, "two targets: both names, and a count of 2");
    }
}
