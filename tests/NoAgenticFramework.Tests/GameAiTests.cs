using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The game-AI layer's pure rules: path points, the shot oracle's verdict and the check over it, and how truth records read and tell.</summary>
internal static class GameAiTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("an ai path's points read as x,z,alt_m triples in order, and anything else is refused with why", PathPoints),
        ("idle routes require a named unit and exact enable or disable arguments", RouteArgs),
        ("idle guidance follows synthetic positions through 180 seconds and clears on disable or restart", IdleRoute),
        ("only an eligible pilot inside its idle call can block landing", IdleGuard),
        ("a path point is reached within 1,000 m measured level", PointReached),
        ("a helicopter's path point is reached within 100 m measured level", HelicopterPointReached),
        ("AI orders validate duration, station, target lists and hold-fire switches", AircraftOrders),
        ("the shot verdict names the first limit a planned shot breaks, and only an intercept the weapon has counts", ShotVerdict),
        ("shot_valid judges the latest analyze reply for its target, and with none it is unreadable, so not stays false", ShotValidCheck),
        ("ai_launch tells a launch by an aircraft no player holds, never the local player's or another peer's", LaunchesCounted),
        ("a truth record keys AI aircraft, units and spawned missiles by name, counts any other missile, and holds whether the enemy tracks the player", TruthRecordPaths),
        ("a truth record gives each AI aircraft its position and its range from the player, the player's own pilot range 0, and the nearest AI aircraft's range leaving the own pilot out", TruthAiRangeAndPos),
        ("story.md tells, labelled truth, an AI aircraft's intent, a missile in flight and whether the enemy tracks the player, each when it changes", StoryTruthLines),
    };

    static void LaunchesCounted()
    {
        Expect(AiRules.AiLaunched(ownAircraft: false, hasPlayer: false), "an AI unit's launch counts");
        Expect(!AiRules.AiLaunched(ownAircraft: true, hasPlayer: true), "the local player's launch does not");
        Expect(!AiRules.AiLaunched(ownAircraft: false, hasPlayer: true), "another peer's player's launch does not");
    }

    static void RouteArgs()
    {
        var args = new Dictionary<string, string> { ["unit"] = "Tour", ["route"] = "true", ["points"] = "1,2,3000;4,5,2500" };
        Expect(AiRules.ArgsError(args) == null, "enable with global points");
        foreach (string bad in new[] { "1,2,0", "1,2,3000,140", "NaN,2,3000", "" })
        {
            args["points"] = bad;
            Expect(AiRules.ArgsError(args) != null, "refuse invalid route " + bad);
        }
        args["points"] = "1,2,3000";
        args["route"] = "false";
        Expect(AiRules.ArgsError(args) != null, "disable takes no points");
        args.Remove("points");
        Expect(AiRules.ArgsError(args) == null, "disable by name");
        foreach (string bad in new[] { "true", "yes", "False", "" })
        {
            args["route"] = bad;
            Expect(AiRules.ArgsError(args) != null, "refuse switch without points " + bad);
        }
        args["route"] = "false";
        args["unit"] = " ";
        Expect(AiRules.ArgsError(args) != null, "no blank name");
        args["unit"] = "own";
        Expect(AiRules.ArgsError(args) != null, "the player is not an AI aircraft");
        Expect(CliArguments.Validate(["call", "ai", "unit=Tour", "route=true", "points=1,2,3000"]) == null, "route call");
        Expect(CliArguments.Validate(["call", "ai", "unit=Tour", "route=true", "points=1,2,0"]) == null, "the game refuses bad points in its JSON reply");
        Expect(CliArguments.Validate(["call", "ai", "unit=Tour", "route=false", "unit=Other"]) != null, "two units in one route call");
    }

    static void IdleGuard()
    {
        var pilot = new object();
        var other = new object();
        var route = new AiRules.Route<object>();
        route.Start(pilot, "1,2,3000");
        Expect(!route.Guiding(pilot), "stock outside idle");
        var before = route.BeginIdle(pilot, true);
        Expect(route.Guiding(pilot) && !route.Guiding(other), "only the named pilot");
        var nested = route.BeginIdle(other, false);
        Expect(!route.Guiding(pilot) && !route.Guiding(other), "nested unrelated call");
        route.EndIdle(nested);
        Expect(route.Guiding(pilot), "resume the outer call");
        route.EndIdle(before);
        Expect(!route.Guiding(pilot), "stock after idle");
        before = route.BeginIdle(pilot, false);
        Expect(!route.Guiding(pilot) && !route.Owns(pilot), "lost eligibility restores stock landing");
        route.EndIdle(before);
    }

    static void IdleRoute()
    {
        var pilot = new object();
        var other = new object();
        var route = new AiRules.Route<object>();
        route.Start(pilot, "2000,0,3000;6000,0,2500");
        Expect(!route.Start(other, "0,0,1000") && route.Owns(pilot), "a different pilot cannot replace the route");
        Expect(!route.Stop(other) && !route.Owns(other), "another pilot cannot use or cancel the route");
        for (int second = 0; second <= 180; second++)
        {
            var point = route.Next(second * 100, 0);
            Expect(point == (second <= 10 ? (2000d, 0d, 3000d) : (6000d, 0d, 2500d)), "leg at " + second);
        }
        Expect(route.Reached == 2 && route.Stop(pilot) && !route.Owns(pilot), "circle the last point until disabled");
        route.Start(other, "0,0,1000");
        Expect(route.Reached == 0 && route.Owns(other), "start fresh");
        route.Clear();
        Expect(!route.Owns(other), "restart forgets the pilot");
    }

    static void PathPoints()
    {
        var points = AiRules.ParsePoints("27342,-20000,3000; 35000.5,-12000,2500", out string why)!;
        Expect(points.Count == 2 && points[0] == (27342, -20000, 3000, (double?)null) && points[1] == (35000.5, -12000, 2500, (double?)null) && why.Length == 0, "two points in order");
        Expect(AiRules.ParsePoints("1,2,3000,150;4,5,2000", out why) is { } speeds && speeds[0].SpeedMps == 150 && speeds[1].SpeedMps == null,
            "speed is per point; an omitted speed retains cruise throttle");
        foreach (var (text, part) in new[] { ("", "1 to 16 points"), ("1,2", "\"1,2\" is not a point"), ("1,2,0", "\"1,2,0\" is not a point"), ("1,2,3;a,b,c", "\"a,b,c\" is not a point"),
            ("1,2,3,0", "is not a point"), ("1,2,3,-5", "is not a point"), ("1,2,3,NaN", "is not a point"), ("Infinity,2,3", "is not a point"),
            (string.Join(";", Enumerable.Repeat("1,2,3", 17)), "1 to 16 points") })
        {
            Expect(AiRules.ParsePoints(text, out why) is null, $"\"{text}\" is refused");
            ExpectContains(why, part);
        }
    }

    static void AircraftOrders()
    {
        Dictionary<string, string> Args(params string[] pairs) => pairs.Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1]);
        foreach (string action in ActRules.Held)
        {
            var args = action == CommandArgs.Fire ? Args("unit=Bandit1", "fire=2", "station=1", "target=own,T1") : Args("unit=Bandit1", action + "=2");
            Expect(AiRules.ArgsError(args) == null, action + " order accepted");
            foreach (string value in new[] { "0", "-1", "NaN", "Infinity", "31" })
            {
                args[action] = value;
                Expect(AiRules.ArgsError(args) != null, action + " refuses duration " + value);
            }
        }
        Expect(AiRules.ArgsError(Args("unit=B", "hold_fire=true")) == null && AiRules.ArgsError(Args("unit=B", "hold_fire=false")) == null
            && AiRules.ArgsError(Args("unit=B", "hold_fire=yes")) != null, "hold fire sets and unsets with booleans only");
        Expect(AiRules.ArgsError(Args("unit=B", "damage=all", "amount=0.5")) == null && AiRules.ArgsError(Args("unit=B", "damage=all", "amount=2")) != null
            && AiRules.ArgsError(Args("unit=B", "damage=all", "flares=2")) != null, "a damage order is its own shape beside the unit orders");
        foreach (var pairs in new[] { new[] { "unit=B", "fire=1", "target=T" }, new[] { "unit=B", "fire=1", "station=-1", "target=T" },
            new[] { "unit=B", "fire=1", "station=0", "target=T,T" }, new[] { "unit=B", "fire=1", "station=0", "target=all:aircraft" },
            new[] { "unit=B", "flares=1", "chaff=1" } })
            Expect(AiRules.ArgsError(Args(pairs)) != null, "incomplete or conflicting order refused");
    }

    static void PointReached() =>
        Expect(AiRules.Reached(600, 700) && !AiRules.Reached(800, 700) && AiRules.Reached(-999, 0), "level distance under 1,000 m");

    static void HelicopterPointReached() =>
        Expect(AiRules.Reached(60, 70, helicopter: true) && !AiRules.Reached(80, 70, helicopter: true) && AiRules.Reached(-99, 0, helicopter: true),
            "level distance under 100 m");

    static void ShotVerdict()
    {
        // opportunity, intercept, range, min, max, angle, max angle, speed, min speed
        string Why(double o, double? i, double r, double a = 5, double s = 250) => AiRules.Shot(o, i, r, 500, 10000, a, 30, s, 100).Why;
        ExpectText(Why(0.4, 0.5, 4000), "valid");
        ExpectText(Why(0.4, null, 4000), "valid");
        ExpectText(Why(0, 0.5, 12000), "out of range: 12,000 m, max 10,000");
        ExpectText(Why(0.4, 0.5, 300), "too close: 300 m, min 500");
        ExpectText(Why(0.4, 0.5, 4000, a: 95), "out of arc: 95 deg off the nose, max 30");
        ExpectText(Why(0.4, 0.5, 4000, s: 80), "too slow: 80 m/s, min 100");
        ExpectText(Why(0.4, -0.2, 4000), "it can't catch the target: intercept -0.2");
        ExpectContains(Why(0, 0.5, 4000), "no opportunity");
    }

    /// <summary>An analyze command record as the plugin writes it, cut down to what shot_valid reads.</summary>
    static TraceRecord Analyzed(double t, string target, double opportunity, double rangeM, bool ok = true) => TraceFile.Parse(
        $$$"""{"k":"c","t":{{{t}}},"name":"analyze","args":["target={{{target}}}"],"reply":{"ok":{{{(ok ? "true" : "false")}}},"station":2,"weapon":"MMR-S3","target":"{{{target}}}","opportunity":{{{opportunity}}},"threat":0.1,"intercept":0.6,"range_m":{{{rangeM}}},"min_range_m":300,"max_range_m":6000,"angle_deg":2.5,"max_angle_deg":30,"speed_mps":250,"min_speed_mps":0,"valid":true,"why":"valid"}}""");

    static void ShotValidCheck()
    {
        var sample = Record(RecordKinds.Sample, 20);
        var trace = new List<TraceRecord> { Analyzed(10, "T1", 0.5, 3000), Analyzed(12, "T2", 0, 15000), Analyzed(15, "T1", 0.4, 3500, ok: false) };
        var scope = new ConditionScope(trace, trace.Count);
        var t1 = new ShotValidCondition { Target = "T1" }.Read(sample, scope);
        Expect(t1.Ok, "T1's answered analyze is valid: " + t1.Detail);
        ExpectText(t1.Detail, "analyze T1 at t=10 with MMR-S3: valid (opportunity 0.5, intercept 0.6, 3,000 m of 300 to 6,000, 2.5 deg of 30)");
        var t2 = new ShotValidCondition { Target = "T2" }.Read(sample, scope);
        Expect(!t2.Ok && t2.Margin == -1, "T2 is out of range");
        ExpectContains(t2.Detail, "out of range: 15,000 m, max 6,000");
        Expect(new NotCondition(new ShotValidCondition { Target = "T2" }).Read(sample, scope).Ok, "not over an invalid shot holds");

        trace.Add(Analyzed(18, "T1", 0, 9000));
        Expect(!new ShotValidCondition { Target = "T1" }.Read(sample, new ConditionScope(trace, trace.Count)).Ok, "the latest answered analyze decides");
        Expect(new ShotValidCondition { Target = "T1" }.Read(Record(RecordKinds.Sample, 11), new ConditionScope(trace, trace.Count)).Ok, "an analyze after the sample doesn't count");

        var none = new ShotValidCondition { Target = "T3" }.Read(sample, scope);
        Expect(!none.Ok && double.IsNegativeInfinity(none.Margin), "no analyze of T3 is unreadable");
        Expect(!new NotCondition(new ShotValidCondition { Target = "T3" }).Read(sample, scope).Ok, "and not over it stays false");
    }

    /// <summary>A truth record shaped as Truth.cs and GameAi.WriteAi write it: every item carries its id, a missile its name only when a spawn named it.</summary>
    const string TruthRecord = """
        {"k":"truth","t":12,"truth":{"ai":[{"id":9,"name":"Bandit1","type":"Fighter1","state":"No Target","target":"","weapon":"AAM-29 Scythe"},
          {"id":131,"name":"Path1","type":"COIN","state":"agentic path","target":"","weapon":"","points_reached":1}],
         "units":[{"id":7,"name":"SAM1","type":"RadarSAM1","side":"hostile","alive":true,"pos":{"x":27342,"y":94.8,"z":-7910.8},
          "range_m":18100,"seen_by_enemy":false},{"id":9,"name":"Bandit1","type":"Fighter1","side":"hostile","alive":true,"pos":{"x":30000,"y":3000,"z":12000},
          "vel_mps":{"x":250,"y":0,"z":0},"range_m":38000,"track_error_m":2400.5,"seen_by_enemy":false}],
         "missiles":[{"id":140,"type":"AAM2","owner":"Bandit1","target":"Agentic_Own","seeker":"ARH","seeker_mode":"active_search","range_m":30000},
          {"id":141,"name":"m1","type":"AAM2","owner":"","target":"Agentic_Own","seeker":"ARH","seeker_mode":"active_lock","range_m":3200}],
         "seen_by_enemy":true,"seen_by_enemy_age_s":0.4}}
        """;

    static TraceRecord Truth(string record) => TraceFile.Parse(record.ReplaceLineEndings(" "));

    static void TruthRecordPaths()
    {
        var r = Truth(TruthRecord);
        ExpectText($"{r.Text("truth.ai.count")} {r.Text("truth.ai.Bandit1.state")} {r.Text("truth.ai.Bandit1.weapon")} {r.Text("truth.ai.Path1.points_reached")}", "2 No Target AAM-29 Scythe 1");
        ExpectText($"{r.Text("truth.units.count")} {r.Text("truth.units.SAM1.pos.z")} {r.Text("truth.units.Bandit1.track_error_m")} {r.Text("truth.units.Bandit1.vel_mps.x")}",
            "2 -7,910.8 2,400.5 250");
        ExpectText($"{r.Text("truth.missiles.count")} {r.Text("truth.missiles.m1.seeker_mode")} {r.Lists["truth.missiles"][0]["owner"]} {r.Text("truth.missiles.m1.range_m")}",
            "2 active_lock Bandit1 3,200");
        ExpectText($"{r.Text("truth.seen_by_enemy")} {r.Text("truth.seen_by_enemy_age_s")} {r.Text("truth.units.SAM1.seen_by_enemy")}", "true 0.4 false");
    }

    static void TruthAiRangeAndPos()
    {
        var r = Truth(File.ReadAllText(Fixture("ai_range.truth.jsonl")).Trim());
        ExpectText($"{r.Text("truth.ai.Bandit1.range_m")} {r.Text("truth.ai.Bandit1.pos.x")} {r.Text("truth.ai.Bandit1.pos.y")} {r.Text("truth.ai.Bandit1.pos.z")}", "2,002.5 1,200 3,100 1,600");
        ExpectText($"{r.Text("truth.ai.Bandit 1.A.range_m")} {r.Text("truth.ai.Bandit 1.A.pos.x")} {r.Text("truth.ai.own.range_m")}", "10,002 -6,000 0");
        ExpectText(r.Text("truth.ai.nearest_range_m"), "2,002.5");
        ExpectText(Truth("""{"k":"truth","t":1,"truth":{"ai":[{"name":"Far","range_m":9000},{"name":"Near","range_m":3000.5}]}}""").Text("truth.ai.nearest_range_m"), "3,000.5");

        bool Within(string name) => ScenarioFileTests.Parse($"{{ \"check\": {{ \"path\": \"truth.ai.{name}.range_m\", \"lt\": 4000 }} }}",
            "\"mission\": \"units.mission.json\", \"mods\": \"clean\",", Fixture("")).Steps[0].Condition!.Read(r, new ConditionScope(new List<TraceRecord> { r }, 1)).Ok;
        Expect(Within("Bandit1") && !Within("Bandit 1.A"), "a check on truth.ai range_m holds for the aircraft within the bound alone");
    }

    static void StoryTruthLines()
    {
        var first = Truth(TruthRecord);
        var same = Truth(TruthRecord.Replace("\"t\":12", "\"t\":12.1"));
        var locked = Truth(TruthRecord.Replace("\"t\":12", "\"t\":13").Replace("active_search", "active_lock")
            .Replace("\"state\":\"No Target\",\"target\":\"\"", "\"state\":\"Using Missiles\",\"target\":\"Agentic_Own\""));
        var gone = Truth("""{"k":"truth","t":20,"truth":{"ai":[],"units":[],"missiles":[],"seen_by_enemy":false}}""");
        var lines = Story.Build(new StoryRun { Scenario = "truth" }, null, Array.Empty<StepResult>(), new[] { first, same, locked, gone }).Split('\n')
            .Where(l => l.Contains(" truth ", StringComparison.Ordinal)).ToList();
        ExpectText(string.Join(" | ", lines), string.Join(" | ",
            "t=12    truth ai Bandit1: No Target, no target, weapon AAM-29 Scythe",
            "t=12    truth ai Path1: agentic path, no target, points reached 1",
            "t=12    truth missile id 140: AAM2 from Bandit1 at Agentic_Own, ARH active_search",
            "t=12    truth missile m1: AAM2 at Agentic_Own, ARH active_lock",
            "t=12    truth seen_by_enemy: true",
            "t=13    truth ai Bandit1: Using Missiles, target Agentic_Own, weapon AAM-29 Scythe",
            "t=13    truth missile id 140: AAM2 from Bandit1 at Agentic_Own, ARH active_lock",
            "t=20    truth seen_by_enemy: false",
            "t=20    truth ai Bandit1: gone",
            "t=20    truth ai Path1: gone",
            "t=20    truth missile id 140: gone",
            "t=20    truth missile m1: gone"));
    }
}
