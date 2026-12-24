using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The pure rule of fly: each mode's arguments.</summary>
internal static class FlightRulesTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("vertical landing cleanup keeps earlier entries and other aircraft in order", LandingQueue),
        ("path takes one of a heading, turn or complete point, only on fixed wings", PathArguments),
        ("path limits bank and pull together and gives terrain clearance priority", PathLimits),
        ("path points stand alone and each needs a speed, and the throttle reaches idle or full 5 m/s off it", PathPoints),
        ("gun takes a target and throttle with the path's limits, only on fixed wings", GunArguments),
        ("gun rolls the lead into the lift plane and pulls it onto the gun line within the bank and g limits", GunSteering),
        ("helicopter heading holds and takeoff use AGL without throttle, pitch only during hold", Helicopter),
        ("fly's arguments: hold and takeoff take the hold's three numbers, hold also a face or ground point with a height, ai and land an optional target, taxi and off nothing", Args),
        ("a face hold's height is above 0 and at most the game AI's 1,000 m, and its ground point is finite, each as a float", FaceNumbers),
        ("a pitch_deg hold lowers its aim at a set rate, never below the depth under the flight path where AutoAim stays wings level", HoldAimLeadsDive),
        ("an altitude hold far above its altitude lowers its aim by the pitch_deg dive's rule, and climbs at once", HoldAltitudeAimLeadsDescent),
        ("under negative g the hold rolls toward wings level, and otherwise keeps AutoAim's roll", HoldRollLevelUnderNegativeG),
        ("a hold's throttle_ramp_s moves the throttle in a straight line over its sim seconds, above 0 and at most 30", ThrottleRamp),
    };

    static void PathArguments()
    {
        string? Error(params string[] keys) => FlightRules.ArgsError("path", new[] { "mode", "agl_m", "throttle" }.Concat(keys));
        Expect(Error("hdg_deg") is null && Error("turn", "bank_deg", "max_g", "floor_m") is null
            && Error("x", "z") is null, "all three path shapes");
        Expect(Error("turn", "hdg_deg") != null && Error("x") != null && Error("x", "z", "face") != null
            && Error() != null, "one complete direction only");
        Expect(FlightRules.HelicopterError("path", false, false) != null, "no path on a helicopter");
    }

    static void PathLimits()
    {
        var args = new Dictionary<string, string> { ["mode"] = "path", ["turn"] = "left", ["agl_m"] = "150", ["throttle"] = "0.6" };
        Expect(FlightPath.Parse(args, out var path) == null, "left turn");
        Expect(path.Demand(0, 0.5f, 1, 1) == (-60, 2), "level turn at the default bank");
        Expect(path.Demand(0, 0.5f, path.VerticalG(150, 0, 6), 1) == (0, 6), "level the wings for a pull at the g limit");
        Expect(path.Demand(0, -1, 6, 1) == (0, 0), "roll upright before pulling");
        Expect(path.Demand(0, 0, 6, 0) == (0, 6), "pull out of a vertical dive even with no vertical lift component");
        Expect(path.Demand(0, 1, -0.5f, 1) == (0, -0.5f), "no bank during a push");
        Expect(path.Demand(0, 0.5f, 3, 0.5f) == (0, 6), "at 60 degrees pitch all six g are needed for three vertical");
        Expect(path.VerticalG(110, 0, 1) > 2 && path.VerticalG(190, 0, 1) == 1, "rise ahead, but no push through the floor");
        foreach (var (key, value) in new[] { ("floor_m", "151"), ("max_g", "1"), ("bank_deg", "90"), ("turn", "up"),
            ("agl_m", "NaN"), ("throttle", "1.1"), ("hdg_deg", "-1"), ("x", "1e50") })
        {
            var bad = new Dictionary<string, string>(args) { [key] = value };
            Expect(FlightPath.Parse(bad, out _) != null, key + " out of range");
        }
    }

    static void PathPoints()
    {
        ExpectText(FlightRules.ArgsError("path", new[] { "mode", "points" }) ?? "taken", "taken");
        foreach (var other in new[] { "throttle", "agl_m", "hdg_deg", "bank_deg", "max_g", "floor_m" })
        {
            ExpectText(FlightRules.ArgsError("path", new[] { "mode", "points", other })!, "mode=path with points takes no other argument: each point has its own height and speed");
        }

        string? Error(string points, out FlightPath path) => FlightPath.Parse(new Dictionary<string, string> { ["mode"] = "path", ["points"] = points }, out path);
        Expect(Error("27342,-14000,3000,220;12342.5,-14000,3400,250", out var path) is null && path.Points!.SequenceEqual(new[] { (27342d, -14000d, 3000d, 220d), (12342.5, -14000d, 3400d, 250d) }), "two points in order with their speeds");
        ExpectText(Error("1,2,3000,150;4,5,2000", out _)!, "mode=path needs a speed on every point: x,z,alt_m,speed_mps");
        ExpectContains(Error("1,2,3000,0", out _)!, "\"1,2,3000,0\" is not a point");
        ExpectContains(Error("1,2,3000,0", out _)!, "; mode=path needs a speed on every point: x,z,alt_m,speed_mps");
        Expect(FlightPath.Parse(new Dictionary<string, string> { ["mode"] = "path", ["turn"] = "left", ["agl_m"] = "150", ["throttle"] = "0.6" }, out path) is null && path.Points is null, "a path over the ground has no points");

        Expect(AiRules.SpeedThrottle(200, 200) == 0.5f && AiRules.SpeedThrottle(195, 200) == 1 && AiRules.SpeedThrottle(205, 200) == 0
            && AiRules.SpeedThrottle(150, 200) == 1 && AiRules.SpeedThrottle(300, 200) == 0, "half throttle at the speed, full or idle from 5 m/s off");
    }

    static void GunArguments()
    {
        string? Error(params string[] keys) => FlightRules.ArgsError("gun", new[] { "mode" }.Concat(keys));
        Expect(Error("target", "throttle") is null && Error("target", "throttle", "bank_deg", "max_g", "floor_m") is null, "a target, a throttle and the limits");
        Expect(Error("throttle") != null && Error("target") != null && Error("target", "throttle", "agl_m") != null
            && Error("target", "throttle", "hdg_deg") != null, "no missing target or throttle, and no path direction or height");
        Expect(FlightRules.HelicopterError("gun", false, true) != null, "no gun aim on a helicopter");
        var args = new Dictionary<string, string> { ["mode"] = "gun", ["target"] = "bandit", ["throttle"] = "1", ["floor_m"] = "300" };
        Expect(FlightPath.Parse(args, out var gun) == null && gun.Gun && gun.Target == "bandit" && gun.FloorM == 300, "a floor above the path's default height");
        Expect(FlightPath.Parse(new Dictionary<string, string>(args) { ["floor_m"] = "5001" }, out _) != null
            && FlightPath.Parse(new Dictionary<string, string>(args) { ["target"] = "" }, out _) != null, "floor_m at most 5000, and a named target");
    }

    static void GunSteering()
    {
        var args = new Dictionary<string, string> { ["mode"] = "gun", ["target"] = "bandit", ["throttle"] = "1", ["bank_deg"] = "70", ["max_g"] = "7" };
        Expect(FlightPath.Parse(args, out var gun) == null, "gun");
        static bool Near(float a, float b) => MathF.Abs(a - b) < 1e-3f;
        var (bank, elev) = gun.GunSteer(10, 1, 45);
        Expect(bank == 10 && Near(elev, MathF.Cos(MathF.PI / 4)), "near the gun line the bank holds and the pitch takes the lead's height");
        (bank, elev) = gun.GunSteer(0, 14, -45);
        Expect(Near(bank, -45) && Near(elev, 14 * MathF.Cos(MathF.PI / 4)), "roll the lead above the gun line, pulling on its height in the current lift plane");
        (bank, elev) = gun.GunSteer(0, 31.6f, 161.6f);
        Expect(Near(bank, -18.4f) && elev < -29, "a lead below the wings even at the bank limit: roll it below and push");
        (bank, elev) = gun.GunSteer(0, 30, 80);
        Expect(bank == 70 && elev > 0, "a lead abeam: bank to the limit toward it and pull, as a slice turn");
        (bank, elev) = gun.GunSteer(69, 30, 42);
        Expect(bank == 70 && elev > 0, "a lead above the wings past the bank limit: keep the bank and pull, never a push");
        Expect(MathF.Abs(gun.GunSteer(5, 30, 179).Bank - gun.GunSteer(5, 30, -179).Bank) < 3, "a lead straight below gives one bank, not a flip between sides");
        Expect(gun.GunLoad(1, 250, 0, 0) == 1, "on the lead, hold the gravity the wings carry");
        Expect(MathF.Abs(gun.GunLoad(1, 250, 1, 0) - (1 + 250 * FlightPath.GunRatePerS * MathF.PI / 180 / 9.81f)) < 1e-4f, "one degree above asks for its pitch rate");
        Expect(gun.GunLoad(0.5f, 250, 30, 0) == 7 && gun.GunLoad(1, 250, -30, 0) == -0.5f, "the full max_g to track, a -0.5 g push");
        Expect(FlightPath.GunIntegral(0, 2, 2, 1) > 0 && FlightPath.GunIntegral(0.1f, 6, 0, 1) == 0
            && FlightPath.GunIntegral(0.15f, 5, 5, 10) == FlightPath.GunIntegralLimitRps, "the integral runs near the lead, resets away from it on any side and is capped");
    }

    static void ThrottleRamp()
    {
        Expect(FlightRules.RampedThrottle(0, 1, 0, 3) == 0, "a ramp starts at the throttle held when it was set");
        Expect(Math.Abs(FlightRules.RampedThrottle(0, 1, 1.5, 3) - 0.5) < 1e-9, "halfway through a 3 s ramp from idle the throttle is 0.5");
        Expect(Math.Abs(FlightRules.RampedThrottle(1, 0.2, 2, 4) - 0.6) < 1e-9, "a ramp down moves the same way");
        Expect(FlightRules.RampedThrottle(0, 1, 3, 3) == 1 && FlightRules.RampedThrottle(0, 1, 10, 3) == 1, "past its seconds the ramp holds the hold's throttle");
        Expect(FlightRules.RampedThrottle(0.3, 1, 0, 0) == 1, "with no ramp the hold's throttle is set at once");

        string? Error(string value) => FlightRules.ThrottleRampError(new Dictionary<string, string> { [CommandArgs.ThrottleRampS] = value });
        Expect(Error("3") is null && Error("30") is null, "3 and 30 seconds ramp");
        Expect(FlightRules.ThrottleRampError(new Dictionary<string, string>()) is null, "a hold with no ramp");
        ExpectText(Error("0")!, "throttle_ramp_s=0: sim seconds above 0, at most 30");
        ExpectText(Error("31")!, "throttle_ramp_s=31: sim seconds above 0, at most 30");
        ExpectText(Error("NaN")!, "throttle_ramp_s=NaN: sim seconds above 0, at most 30");

        string[] ramped = { CommandArgs.Mode, CommandArgs.AltMslM, CommandArgs.HdgDeg, CommandArgs.Throttle, CommandArgs.ThrottleRampS };
        Expect(FlightRules.ArgsError(CommandArgs.ModeHold, ramped) is null
            && FlightRules.ArgsError(CommandArgs.ModeHold, new[] { CommandArgs.PitchDeg, CommandArgs.HdgDeg, CommandArgs.Throttle, CommandArgs.ThrottleRampS }) is null, "an altitude or pitch hold with a ramp");
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeTakeoff, ramped)!, "mode=takeoff takes alt_msl_m, hdg_deg, throttle or alt_agl_m, hdg_deg, not throttle_ramp_s");
    }

    static void HoldRollLevelUnderNegativeG()
    {
        Expect(FlightRules.HoldRollErrDeg(0.2, 7, -1.5) == -7, "a push banked 7 degrees right rolls back left to level, not on to AutoAim's 7.2");
        Expect(FlightRules.HoldRollErrDeg(0.2, -7, -0.1) == 7, "a push banked 7 degrees left rolls back right to level");
        Expect(FlightRules.HoldRollErrDeg(0.2, 7, 0.5) == 0.2, "with the load positive the hold keeps AutoAim's roll");
        Expect(FlightRules.HoldRollErrDeg(30, 0, 1) == 30, "a turn under positive g keeps AutoAim's bank");
    }

    static bool WingsLevel(double aimDeg, double pathDeg)
    {
        double errDeg = pathDeg - aimDeg;
        return errDeg <= 0 || Math.Sin(errDeg * Math.PI / 180) < 1 / Math.Max(errDeg, 5);
    }

    static double Deg(double rad) => rad * 180 / Math.PI;

    static void HoldAltitudeAimLeadsDescent()
    {
        const double dt = 0.02;
        foreach (double path in new[] { -25.0, -5, 0, 5, 15 })
        {
            foreach (double toGo in new[] { -23000.0, -2500, -1000, -200, 0, 1500 })
            {
                double aim = FlightRules.HoldAimClimbDeg(null, toGo, path, path, dt);
                Expect(WingsLevel(aim, path), $"{toGo} m to go from a flight path of {path}: aim {aim} asks AutoAim for a bank");
            }
        }

        double last = 0;
        for (int i = 0; i < 250; i++)
        {
            double next = FlightRules.HoldAimClimbDeg(null, -2000, last, 0, dt);
            Expect(last - next <= FlightRules.HoldDiveRateDps * dt + 1e-9, $"step {i}: the aim fell from {last} to {next}, faster than the rate");
            last = next;
        }

        Expect(last == -FlightRules.HoldDiveLeadDeg, $"a 2,000 m descent held from level settles at the lead, got {last}");
        Expect(FlightRules.HoldAimClimbDeg(null, 1500, 0, 0, dt) == Deg(Math.Atan2(1500, FlightRules.HoldAimAheadM)), "a climb aims at the altitude at once");
        Expect(FlightRules.HoldAimClimbDeg(null, -200, -2.29, -3, dt) == Deg(Math.Atan2(-200, FlightRules.HoldAimAheadM)), "inside the lead the aim is the altitude itself");
    }

    static void HoldAimLeadsDive()
    {
        const double dt = 0.02;
        foreach (double path in new[] { -60.0, -25, -5, 0, 5, 30 })
        {
            foreach (double held in new[] { -89.0, -25, -20, -3, 0, 20, 89 })
            {
                double aim = FlightRules.HoldAimClimbDeg(held, 0, -89, path, dt);
                Expect(WingsLevel(aim, path), $"held {held} from a flight path of {path}: aim {aim} asks AutoAim for a bank");
            }
        }

        double last = 0;
        for (int i = 0; i < 250; i++)
        {
            double next = FlightRules.HoldAimClimbDeg(-20, 0, last, 0, dt);
            Expect(last - next <= FlightRules.HoldDiveRateDps * dt + 1e-9, $"step {i}: the aim fell from {last} to {next}, faster than the rate");
            last = next;
        }

        Expect(last == -FlightRules.HoldDiveLeadDeg, $"a -20 dive held from level settles at the lead, got {last}");
        Expect(FlightRules.HoldAimClimbDeg(-20, 0, -20, -18, dt) == -20, "inside the lead the aim holds the angle");
        Expect(FlightRules.HoldAimClimbDeg(20, 0, -20, -20, dt) == 20, "a climb aims at the held angle at once");
        Expect(FlightRules.HoldAimClimbDeg(-20, 0, -15, -22, dt) == -20, "a flight path past the held angle aims back at it, not at the last aim");
        Expect(FlightRules.HoldAimClimbDeg(-20, 0, -15, -18, dt) == -18 - FlightRules.HoldDiveRateDps * dt, "a flight path below the last aim ramps on from the flight path");
    }

    static void FaceNumbers()
    {
        string? Error(params (string Key, string Value)[] args) => FlightRules.FaceError(args.ToDictionary(a => a.Key, a => a.Value));
        Expect(Error((CommandArgs.Face, "T1"), (CommandArgs.AltAglM, "150")) is null && Error((CommandArgs.Face, "T1"), (CommandArgs.AltAglM, "1000")) is null, "a unit at 150 m and at the 1,000 m limit");
        Expect(Error((CommandArgs.X, "27877"), (CommandArgs.Z, "-19300.5"), (CommandArgs.AltAglM, "0.5")) is null, "a ground point just off the ground");
        Expect(Error((CommandArgs.AltMslM, "nope"), (CommandArgs.HdgDeg, "0")) is null, "an altitude hold is not a face hold's to judge");
        foreach (var agl in new[] { "0", "-5", "1000.1", "NaN", "high", "1e-100" })
        {
            ExpectText(Error((CommandArgs.Face, "T1"), (CommandArgs.AltAglM, agl))!, $"alt_agl_m={agl}: metres above the ground, above 0 and at most 1000");
        }

        ExpectText(Error((CommandArgs.X, "Infinity"), (CommandArgs.Z, "0"), (CommandArgs.AltAglM, "150"))!, "x=Infinity: a global coordinate in metres");
        ExpectText(Error((CommandArgs.X, "0"), (CommandArgs.Z, "south"), (CommandArgs.AltAglM, "150"))!, "z=south: a global coordinate in metres");
        ExpectText(Error((CommandArgs.X, "1e100"), (CommandArgs.Z, "0"), (CommandArgs.AltAglM, "150"))!, "x=1e100: a global coordinate in metres");
    }

    static void LandingQueue()
    {
        var own = new object();
        var first = new object();
        var last = new object();
        var queue = new Queue<object>(new[] { first, own, own, last });
        FlightRules.LeaveLandingQueue(queue, own, 1);
        Expect(queue.SequenceEqual(new[] { first, own, last }), "only the added entry leaves");
        FlightRules.LeaveLandingQueue(queue, own, 0);
        Expect(queue.SequenceEqual(new[] { first, last }), "the other aircraft keep their order");
    }

    static void Helicopter()
    {
        string[] heading = { "alt_agl_m", "hdg_deg" };
        foreach (string mode in new[] { "hold", "takeoff" })
        {
            Expect(FlightRules.ArgsError(mode, heading) is null, mode);
            Expect(FlightRules.ArgsError(mode, heading.Append("throttle")) != null, mode + " with throttle");
            Expect((FlightRules.ArgsError(mode, heading.Append("pitch_deg")) is null) == (mode == "hold"), mode + " with pitch");
        }

        ExpectText(ObservationRules.PilotWord("AIHeloTakeoffState", false), "takeoff");
        ExpectText(ObservationRules.PilotWord("AIHeloLandingState", false), "landing");
    }

    static void Args()
    {
        string[] hold = { CommandArgs.Mode, CommandArgs.AltMslM, CommandArgs.HdgDeg, CommandArgs.Throttle };
        Expect(FlightRules.ArgsError(CommandArgs.ModeHold, hold) is null && FlightRules.ArgsError(CommandArgs.ModeTakeoff, hold) is null, "hold and takeoff with the hold's numbers");
        Expect(FlightRules.ArgsError(CommandArgs.ModeHold, new[] { CommandArgs.Mode, CommandArgs.Face, CommandArgs.AltAglM }) is null
            && FlightRules.ArgsError(CommandArgs.ModeHold, new[] { CommandArgs.Mode, CommandArgs.X, CommandArgs.Z, CommandArgs.AltAglM }) is null, "hold facing a unit or a ground point at a height");
        Expect(FlightRules.ArgsError(CommandArgs.ModeAi, new[] { CommandArgs.Mode }) is null && FlightRules.ArgsError(CommandArgs.ModeAi, new[] { CommandArgs.Mode, CommandArgs.Target }) is null, "ai with or without a target");
        Expect(FlightRules.ArgsError(CommandArgs.ModeLand, new[] { CommandArgs.Mode }) is null && FlightRules.ArgsError(CommandArgs.ModeLand, new[] { CommandArgs.Mode, CommandArgs.Target }) is null, "land with or without a target");
        Expect(FlightRules.ArgsError(CommandArgs.ModeTaxi, new[] { CommandArgs.Mode }) is null && FlightRules.ArgsError(CommandArgs.ModeOff, new string[0]) is null, "taxi and off alone");
        const string takeoffTakes = "mode=takeoff takes alt_msl_m, hdg_deg, throttle or alt_agl_m, hdg_deg";
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeTakeoff, new[] { CommandArgs.Mode, CommandArgs.AltMslM })!, takeoffTakes);
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeTakeoff, new[] { CommandArgs.Points, CommandArgs.Throttle })!, takeoffTakes + ", not points");
        const string holdTakes = "mode=hold takes alt_msl_m or pitch_deg with hdg_deg and throttle (and an optional throttle_ramp_s), or alt_agl_m with face or with x and z or with hdg_deg and optional pitch_deg";
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeHold, hold.Append(CommandArgs.Target))!, holdTakes + ", not target");
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeHold, new[] { CommandArgs.Mode, CommandArgs.Points, CommandArgs.Throttle })!, holdTakes + ", not points");
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeHold, new[] { CommandArgs.Face, CommandArgs.AltAglM, CommandArgs.HdgDeg })!, holdTakes);
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeHold, new[] { CommandArgs.Face, CommandArgs.X, CommandArgs.Z, CommandArgs.AltAglM })!, holdTakes);
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeHold, new[] { CommandArgs.Face })!, holdTakes);
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeTakeoff, new[] { CommandArgs.Face, CommandArgs.AltAglM })!, takeoffTakes + ", not face");
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeAi, new[] { CommandArgs.Mode, CommandArgs.Throttle })!, "mode=ai takes an optional target, not throttle");
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeLand, new[] { CommandArgs.Mode, CommandArgs.Throttle })!, "mode=land takes an optional target, not throttle");
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeTaxi, new[] { CommandArgs.Target })!, "mode=taxi takes no other argument, not target");
        ExpectText(FlightRules.ArgsError("loiter", new string[0])!, "mode=loiter is not a mode: use mode=hold|path|gun|ai|takeoff|land|taxi|off");
        ExpectText(FlightRules.ArgsError(null, new string[0])!, "mode= is not a mode: use mode=hold|path|gun|ai|takeoff|land|taxi|off");
    }
}
