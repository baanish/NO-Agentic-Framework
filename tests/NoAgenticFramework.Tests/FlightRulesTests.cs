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
    };

    static void HoldAimLeadsDive()
    {
        static bool WingsLevel(double aimDeg, double pathDeg)
        {
            double errDeg = pathDeg - aimDeg;
            return errDeg <= 0 || Math.Sin(errDeg * Math.PI / 180) < 1 / Math.Max(errDeg, 5);
        }

        const double dt = 0.02;
        foreach (double path in new[] { -60.0, -25, -5, 0, 5, 30 })
        {
            foreach (double held in new[] { -89.0, -25, -20, -3, 0, 20, 89 })
            {
                double aim = FlightRules.HoldAimClimbDeg(held, -89, path, dt);
                Expect(WingsLevel(aim, path), $"held {held} from a flight path of {path}: aim {aim} asks AutoAim for a bank");
            }
        }

        double last = 0;
        for (int i = 0; i < 250; i++)
        {
            double next = FlightRules.HoldAimClimbDeg(-20, last, 0, dt);
            Expect(last - next <= FlightRules.HoldDiveRateDps * dt + 1e-9, $"step {i}: the aim fell from {last} to {next}, faster than the rate");
            last = next;
        }

        Expect(last == -FlightRules.HoldDiveLeadDeg, $"a -20 dive held from level settles at the lead, got {last}");
        Expect(FlightRules.HoldAimClimbDeg(-20, -20, -18, dt) == -20, "inside the lead the aim holds the angle");
        Expect(FlightRules.HoldAimClimbDeg(20, -20, -20, dt) == 20, "a climb aims at the held angle at once");
        Expect(FlightRules.HoldAimClimbDeg(-20, -15, -22, dt) == -20, "a flight path past the held angle aims back at it, not at the last aim");
        Expect(FlightRules.HoldAimClimbDeg(-20, -15, -18, dt) == -18 - FlightRules.HoldDiveRateDps * dt, "a flight path below the last aim ramps on from the flight path");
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
