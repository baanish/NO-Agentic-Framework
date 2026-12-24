using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NoAgenticFramework.Shared;

/// <summary>The pure rule of <c>fly</c>'s arguments (decision 1), which the plugin applies in game and lint before launch.</summary>
public static class FlightRules
{
    /// <summary>Why <paramref name="args"/> fit none of <paramref name="mode"/>'s shapes in the switch below, or null when one fits.</summary>
    public static string? ArgsError(string? mode, IEnumerable<string> args)
    {
        if (mode == CommandArgs.ModePath)
        {
            if (args.Contains(CommandArgs.Points))
                return args.All(k => k is CommandArgs.Mode or CommandArgs.Points) ? null : "mode=path with points takes no other argument: each point has its own height and speed";
            var keys = args.Where(k => k is not (CommandArgs.Mode or CommandArgs.BankDeg or CommandArgs.MaxG or CommandArgs.FloorM)).ToList();
            if (keys.Remove(CommandArgs.AglM) && keys.Remove(CommandArgs.Throttle)
                && (keys.Count == 1 && keys[0] is CommandArgs.HdgDeg or CommandArgs.Turn
                    || keys.Count == 2 && keys.Contains(CommandArgs.X) && keys.Contains(CommandArgs.Z))) return null;
            return "mode=path takes agl_m and throttle with hdg_deg, turn or x and z, and optional bank_deg, max_g and floor_m, or points alone";
        }

        if (mode == CommandArgs.ModeGun)
        {
            var keys = args.Where(k => k is not (CommandArgs.Mode or CommandArgs.BankDeg or CommandArgs.MaxG or CommandArgs.FloorM)).ToList();
            if (keys.Remove(CommandArgs.Target) && keys.Remove(CommandArgs.Throttle) && keys.Count == 0) return null;
            return "mode=gun takes target and throttle, and optional bank_deg, max_g and floor_m";
        }

        string[] hold = { CommandArgs.AltMslM, CommandArgs.HdgDeg, CommandArgs.Throttle };
        string[] pitchHold = { CommandArgs.PitchDeg, CommandArgs.HdgDeg, CommandArgs.Throttle };
        string[] helicopter = { CommandArgs.AltAglM, CommandArgs.HdgDeg };
        string[][]? shapes = mode switch
        {
            CommandArgs.ModeHold => new[]
            {
                helicopter, helicopter.Append(CommandArgs.PitchDeg).ToArray(),
                hold, pitchHold, hold.Append(CommandArgs.ThrottleRampS).ToArray(), pitchHold.Append(CommandArgs.ThrottleRampS).ToArray(),
                new[] { CommandArgs.Face, CommandArgs.AltAglM }, new[] { CommandArgs.X, CommandArgs.Z, CommandArgs.AltAglM },
            },
            CommandArgs.ModeTakeoff => new[] { hold, helicopter },
            CommandArgs.ModeAi or CommandArgs.ModeLand => new[] { new string[0], new[] { CommandArgs.Target } },
            CommandArgs.ModeTaxi or CommandArgs.ModeOff => new[] { new string[0] },
            _ => null,
        };
        if (shapes is null)
        {
            return $"mode={mode} is not a mode: use mode={string.Join("|", CommandArgs.FlyModes)}";
        }

        var given = args.Where(a => a != CommandArgs.Mode).ToList();
        if (shapes.Any(shape => shape.Length == given.Count && shape.All(given.Contains)))
        {
            return null;
        }

        var known = shapes.SelectMany(s => s).Distinct().ToList();
        var extra = given.Where(g => !known.Contains(g)).ToList();
        string takes = mode == CommandArgs.ModeHold ? $"{CommandArgs.AltMslM} or {CommandArgs.PitchDeg} with {CommandArgs.HdgDeg} and {CommandArgs.Throttle} (and an optional {CommandArgs.ThrottleRampS}), or {CommandArgs.AltAglM} with {CommandArgs.Face} or with {CommandArgs.X} and {CommandArgs.Z} or with {CommandArgs.HdgDeg} and optional {CommandArgs.PitchDeg}"
            : mode == CommandArgs.ModeTakeoff ? $"{string.Join(", ", hold)} or {string.Join(", ", helicopter)}"
            : known.Count == 0 ? "no other argument" : shapes.Any(s => s.Length == 0) ? $"an optional {string.Join(", ", known)}" : string.Join(", ", known);
        return $"mode={mode} takes {takes}{(extra.Count > 0 ? $", not {string.Join(", ", extra)}" : "")}";
    }

    /// <summary>Keep the aircraft's earlier entries and the relative order of every other aircraft.</summary>
    public static void LeaveLandingQueue<T>(Queue<T> queue, T aircraft, int keep) where T : class
    {
        if (queue.Count(entry => ReferenceEquals(entry, aircraft)) <= keep) return;
        for (int i = queue.Count; i > 0; i--)
        {
            var entry = queue.Dequeue();
            if (!ReferenceEquals(entry, aircraft) || keep-- > 0) queue.Enqueue(entry);
        }
    }

    public const string TiltwingError = "tiltwing flight is unsupported: its autopilot steers to a waypoint, ignores aim direction and changes flight assist";

    public static string? HelicopterError(string? mode, bool agl, bool named) => mode switch
    {
        CommandArgs.ModePath or CommandArgs.ModeGun => $"fly mode={mode} requires a fixed-wing aircraft",
        CommandArgs.ModeAi => "fly mode=ai is refused on a helicopter: the game's helicopter AI leaves an aircraft event callback attached when it exits",
        CommandArgs.ModeTaxi => "fly mode=taxi is refused on a helicopter: the helicopter pilot has no taxi state",
        CommandArgs.ModeLand when named => "helicopters land at the nearest suitable vertical point and take no target",
        CommandArgs.ModeHold or CommandArgs.ModeTakeoff when !agl => "helicopters need alt_agl_m instead of throttle and alt_msl_m",
        _ => null,
    };

    /// <summary>The highest <c>alt_agl_m</c> a face hold takes: the game's helicopter combat AI clamps its own desired height to it (AIHeloCombatState.cs).</summary>
    public const double FaceMaxAglM = 1000;

    /// <summary>
    /// Why a helicopter command's numbers are out of range, or null: <c>alt_agl_m</c> above 0 and at most <see cref="FaceMaxAglM"/>, and a
    /// ground point's <c>x</c> and <c>z</c> finite, each as a float. Null for a command without AGL, whose shape <see cref="ArgsError"/> has already checked.
    /// </summary>
    public static string? FaceError(IReadOnlyDictionary<string, string> args)
    {
        if (!args.TryGetValue(CommandArgs.AltAglM, out var agl))
        {
            return null;
        }

        // Read as the plugin reads them, as floats, so a number past a float's range or too small for one is refused here.
        static bool Finite(string text, out float n) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out n) && !float.IsNaN(n) && !float.IsInfinity(n);

        if (!Finite(agl, out float aglM) || aglM <= 0 || aglM > FaceMaxAglM)
        {
            return $"{CommandArgs.AltAglM}={agl}: metres above the ground, above 0 and at most {FaceMaxAglM:0}";
        }

        foreach (var key in new[] { CommandArgs.X, CommandArgs.Z })
        {
            if (args.TryGetValue(key, out var text) && !Finite(text, out _))
            {
                return $"{key}={text}: a global coordinate in metres";
            }
        }

        return null;
    }

    /// <summary>
    /// Why a hold's <c>throttle_ramp_s</c> is out of range, or null: sim seconds above 0 and at most <see cref="CommandArgs.MaxHoldS"/>,
    /// as a float. Null when the hold has none.
    /// </summary>
    public static string? ThrottleRampError(IReadOnlyDictionary<string, string> args) =>
        !args.TryGetValue(CommandArgs.ThrottleRampS, out var text)
        || float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float s) && s > 0 && s <= CommandArgs.MaxHoldS ? null
            : $"{CommandArgs.ThrottleRampS}={text}: sim seconds above 0, at most {CommandArgs.MaxHoldS}";

    /// <summary>
    /// The throttle a ramped hold holds <paramref name="elapsedS"/> sim seconds after it was set: a straight line over
    /// <paramref name="rampS"/> seconds, then the hold's own. Without a ramp a new throttle is a step, and a nozzle or
    /// afterburner drawn from the input jumps with it (JetNozzle.cs).
    /// </summary>
    public static double RampedThrottle(double from, double to, double elapsedS, double rampS) =>
        elapsedS >= rampS ? to : from + (to - from) * Math.Max(elapsedS, 0) / rampS;

    /// <summary>How far ahead the hold aims, on its heading.</summary>
    public const double HoldAimAheadM = 5000;

    /// <summary>How far below the flight path the hold aims at most.</summary>
    public const double HoldDiveLeadDeg = 5;

    /// <summary>How fast the hold lowers its aim, in degrees a second.</summary>
    public const double HoldDiveRateDps = 4;

    /// <summary>
    /// The climb angle the hold aims AutoAim at this step: the held angle (for an altitude hold, the angle to its altitude
    /// <see cref="HoldAimAheadM"/> ahead), but lowered toward it at no more than <see cref="HoldDiveRateDps"/> from the last
    /// aim or the flight path, whichever is lower, and never more than <see cref="HoldDiveLeadDeg"/> below the flight path.
    /// AutoAim banks to put the lift toward its aim after biasing the aim up by 1 / max(error, 5 deg) (AutopilotPlane.cs),
    /// so an aim more than about 7.6 degrees below the flight path asks for an inverted bank. The rate keeps the push near
    /// -1 g at 300 m/s, short of the negative g that yaws a jet off its heading. A climb aims at the held angle at once,
    /// since the bias only adds to it.
    /// </summary>
    public static double HoldAimClimbDeg(double? pitchDeg, double altToGoM, double lastAimDeg, double flightPathDeg, double dtS) =>
        Math.Max(pitchDeg ?? Math.Atan2(altToGoM, HoldAimAheadM) * 180 / Math.PI,
            Math.Max(Math.Min(lastAimDeg, flightPathDeg) - HoldDiveRateDps * dtS, flightPathDeg - HoldDiveLeadDeg));


    /// <summary>
    /// The roll error the hold passes to AutoAim's controller, in degrees with positive rolling right: AutoAim's own, but the
    /// way to wings level while the load is negative. AutoAim corrects the heading by banking the lift toward it, and under
    /// negative g the banked lift turns the jet the other way, so the drift and the bank would grow together.
    /// </summary>
    public static double HoldRollErrDeg(double autoAimRollErrDeg, double rollDeg, double loadG) => loadG < 0 ? -rollDeg : autoAimRollErrDeg;
}
