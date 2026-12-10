using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The pure rule of fly: each mode's arguments.</summary>
internal static class FlightRulesTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("fly's arguments: hold and takeoff take the hold's three numbers, ai and land an optional target, taxi and off nothing", Args),
        ("a pitch_deg hold lowers its aim at a set rate, never below the depth under the flight path where AutoAim stays wings level", HoldAimLeadsDive),
        ("an altitude hold far above its altitude lowers its aim by the pitch_deg dive's rule, and climbs at once", HoldAltitudeAimLeadsDescent),
        ("under negative g the hold rolls toward wings level, and otherwise keeps AutoAim's roll", HoldRollLevelUnderNegativeG),
    };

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

    static void Args()
    {
        string[] hold = { CommandArgs.Mode, CommandArgs.AltMslM, CommandArgs.HdgDeg, CommandArgs.Throttle };
        Expect(FlightRules.ArgsError(CommandArgs.ModeHold, hold) is null && FlightRules.ArgsError(CommandArgs.ModeTakeoff, hold) is null, "hold and takeoff with the hold's numbers");
        Expect(FlightRules.ArgsError(CommandArgs.ModeAi, new[] { CommandArgs.Mode }) is null && FlightRules.ArgsError(CommandArgs.ModeAi, new[] { CommandArgs.Mode, CommandArgs.Target }) is null, "ai with or without a target");
        Expect(FlightRules.ArgsError(CommandArgs.ModeLand, new[] { CommandArgs.Mode }) is null && FlightRules.ArgsError(CommandArgs.ModeLand, new[] { CommandArgs.Mode, CommandArgs.Target }) is null, "land with or without a target");
        Expect(FlightRules.ArgsError(CommandArgs.ModeTaxi, new[] { CommandArgs.Mode }) is null && FlightRules.ArgsError(CommandArgs.ModeOff, new string[0]) is null, "taxi and off alone");
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeTakeoff, new[] { CommandArgs.Mode, CommandArgs.AltMslM })!, "mode=takeoff takes alt_msl_m, hdg_deg, throttle");
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeTakeoff, new[] { CommandArgs.Points, CommandArgs.Throttle })!, "mode=takeoff takes alt_msl_m, hdg_deg, throttle, not points");
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeHold, hold.Append(CommandArgs.Target))!, "mode=hold takes alt_msl_m, hdg_deg, throttle, pitch_deg (alt_msl_m or pitch_deg, never both), not target");
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeHold, new[] { CommandArgs.Mode, CommandArgs.Points, CommandArgs.Throttle })!, "mode=hold takes alt_msl_m, hdg_deg, throttle, pitch_deg (alt_msl_m or pitch_deg, never both), not points");
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeAi, new[] { CommandArgs.Mode, CommandArgs.Throttle })!, "mode=ai takes an optional target, not throttle");
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeLand, new[] { CommandArgs.Mode, CommandArgs.Throttle })!, "mode=land takes an optional target, not throttle");
        ExpectText(FlightRules.ArgsError(CommandArgs.ModeTaxi, new[] { CommandArgs.Target })!, "mode=taxi takes no other argument, not target");
        ExpectText(FlightRules.ArgsError("loiter", new string[0])!, "mode=loiter is not a mode: use mode=hold|ai|takeoff|land|taxi|off");
        ExpectText(FlightRules.ArgsError(null, new string[0])!, "mode= is not a mode: use mode=hold|ai|takeoff|land|taxi|off");
    }
}
