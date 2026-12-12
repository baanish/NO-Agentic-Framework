using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NoAgenticFramework.Shared;

/// <summary>
/// The pure rule of <c>fly</c>'s arguments (decision 1): which ones each mode takes. Unit-tested outside Unity; the plugin
/// applies it in game and lint applies it before launch.
/// </summary>
public static class FlightRules
{
    /// <summary>Why <paramref name="args"/> fit none of <paramref name="mode"/>'s shapes in the switch below, or null when one fits.</summary>
    public static string? ArgsError(string? mode, IEnumerable<string> args)
    {
        string[] hold = { CommandArgs.AltMslM, CommandArgs.HdgDeg, CommandArgs.Throttle };
        string[] pitchHold = { CommandArgs.PitchDeg, CommandArgs.HdgDeg, CommandArgs.Throttle };
        string[] hover = { CommandArgs.AltAglM, CommandArgs.HdgDeg };
        var attitude = hover.Append(CommandArgs.PitchDeg).ToArray();
        string[][]? shapes = mode switch
        {
            CommandArgs.ModeHold => new[]
            {
                hold, pitchHold, hold.Append(CommandArgs.ThrottleRampS).ToArray(), pitchHold.Append(CommandArgs.ThrottleRampS).ToArray(),
                hover, attitude, new[] { CommandArgs.Face, CommandArgs.AltAglM }, new[] { CommandArgs.X, CommandArgs.Z, CommandArgs.AltAglM },
            },
            CommandArgs.ModeTakeoff => new[] { hold, hover, attitude },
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
        string takes = mode == CommandArgs.ModeHold ? $"{CommandArgs.AltMslM} or {CommandArgs.PitchDeg} with {CommandArgs.HdgDeg} and {CommandArgs.Throttle} (and an optional {CommandArgs.ThrottleRampS}), or {CommandArgs.AltAglM} with {CommandArgs.Face} or with {CommandArgs.X} and {CommandArgs.Z} or with hdg_deg and optional pitch_deg"
            : mode == CommandArgs.ModeTakeoff ? "alt_msl_m, hdg_deg, throttle or alt_agl_m, hdg_deg and optional pitch_deg"
            : known.Count == 0 ? "no other argument" : shapes.Any(s => s.Length == 0) ? $"an optional {string.Join(", ", known)}" : string.Join(", ", known);
        return $"mode={mode} takes {takes}{(extra.Count > 0 ? $", not {string.Join(", ", extra)}" : "")}";
    }

    public enum PilotKind { Unknown, Plane, Helicopter, Tiltwing }

    // A mod's jsonKey says nothing about its autopilot. Leave those checks to the plugin.
    public static PilotKind StockPilot(string? type) => type switch
    {
        "AttackHelo1" or "UtilityHelo1" => PilotKind.Helicopter,
        "QuadVTOL1" => PilotKind.Tiltwing,
        "Multirole1" or "Fighter1" or "COIN" or "CAS1" or "SmallFighter1" or "FastBomber1" or "EW1" or "Darkreach" or "trainer" => PilotKind.Plane,
        _ => PilotKind.Unknown,
    };

    public static string? AircraftError(PilotKind kind, string? mode, bool agl, bool named) =>
        mode == CommandArgs.ModeOff ? null : kind switch
        {
            PilotKind.Tiltwing => "a tiltwing allows only fly mode=off: its guidance can ignore the aim direction and change flight assist, so fly it with act",
            PilotKind.Plane when agl => "alt_agl_m needs a helicopter; use alt_msl_m or pitch_deg with hdg_deg and throttle",
            PilotKind.Helicopter when mode == CommandArgs.ModeAi => "fly mode=ai is refused on a helicopter: the game's helicopter combat AI can leave an event subscription attached after it exits. Use a helicopter hold",
            PilotKind.Helicopter when mode == CommandArgs.ModeTaxi => "fly mode=taxi is refused on a helicopter: helicopters take off vertically and have no taxi state",
            PilotKind.Helicopter when mode == CommandArgs.ModeLand && named => "a helicopter lands at the nearest suitable vertical point, so omit target",
            PilotKind.Helicopter when !agl && mode is CommandArgs.ModeHold or CommandArgs.ModeTakeoff =>
                "a helicopter can't fly a fixed-wing hold; use alt_agl_m with hdg_deg and optional pitch_deg, without throttle",
            _ => null,
        };

    public static void RemoveRegistration<T>(Queue<T> queue, T aircraft) where T : class
    {
        if (!queue.Contains(aircraft)) return;
        bool removed = false;
        for (int i = queue.Count; i > 0; i--)
        {
            var entry = queue.Dequeue();
            if (!removed && ReferenceEquals(entry, aircraft)) removed = true;
            else queue.Enqueue(entry);
        }
    }

    public static bool TakeoffComplete(float radarAlt) => radarAlt >= 20f;

    public static float? AltitudeError(float? agl, float radarAlt, bool holdsAltitude, float msl, float targetMsl) =>
        agl.HasValue ? radarAlt - agl.Value : holdsAltitude ? msl - targetMsl : null;

    public static float GroundHeight(float altitude, float radarAlt) => altitude - radarAlt;

    /// <summary>The highest <c>alt_agl_m</c> a helicopter hold takes: the game's helicopter combat AI clamps its own desired height to it (AIHeloCombatState.cs:567).</summary>
    public const double FaceMaxAglM = 1000;

    /// <summary>
    /// Why a helicopter hold's numbers are out of range, or null: <c>alt_agl_m</c> above 0 and at most <see cref="FaceMaxAglM"/>, and a
    /// ground point's <c>x</c> and <c>z</c> finite, each as a float. Null for any other hold, whose shape <see cref="ArgsError"/> has already checked.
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
    /// The throttle a ramped hold holds <paramref name="elapsedS"/> sim seconds after it was set: a straight line from the
    /// throttle the inputs held then to the hold's, over <paramref name="rampS"/> seconds, then the hold's. The hold itself
    /// writes the input each frame, so without a ramp a new throttle is a step the engine spools after, and a nozzle or
    /// afterburner drawn from the input jumps with it (JetNozzle.cs:402).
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
    /// The climb angle the hold aims AutoAim at this step, from the one it aimed at last: the held angle, which for an altitude
    /// hold is the angle to its altitude <see cref="HoldAimAheadM"/> ahead, but
    /// lowered toward it at no more than <see cref="HoldDiveRateDps"/> from the last aim or the flight path, whichever is lower,
    /// and never more than <see cref="HoldDiveLeadDeg"/> below the flight path. AutoAim banks to put the lift toward its aim after biasing the aim up by 1 / max(error, 5 deg)
    /// (AutopilotPlane.cs:79), so an aim more than about 7.6 degrees below the flight path asks for an inverted bank (clamped to
    /// its bank allowance, AutopilotPlane.cs:105-108) and cuts the pitch error to a tenth until the bank is reached (:116): a
    /// -25 degree hold from level flight rolled to 140 degrees one way and 80 the other before it pushed. Within the lead the
    /// bias keeps the wanted bank level and the push comes from pitch alone. An aim held at the lead's full depth pushed a
    /// Multirole1 at 300 m/s to -5.6 g, where it yawed off the heading and rolled 50 degrees to turn back, so the aim also
    /// descends at a set rate (about -1 g at that speed). A climb aims at the held angle at once, since the bias only adds to it. An altitude hold 2,000 m above its
    /// altitude asks for 22 degrees below level flight, so a large descent gets the same lead and rate.
    /// </summary>
    public static double HoldAimClimbDeg(double? pitchDeg, double altToGoM, double lastAimDeg, double flightPathDeg, double dtS) =>
        Math.Max(pitchDeg ?? Math.Atan2(altToGoM, HoldAimAheadM) * 180 / Math.PI,
            Math.Max(Math.Min(lastAimDeg, flightPathDeg) - HoldDiveRateDps * dtS, flightPathDeg - HoldDiveLeadDeg));


    /// <summary>
    /// The roll error the hold passes to AutoAim's controller, in degrees with positive rolling right: AutoAim's own, but the way
    /// to wings level while the load is negative. AutoAim corrects the heading by banking the lift toward it, and under negative
    /// g the banked lift turns the jet the other way, so a heading drift and the bank grow together until the load turns
    /// positive: a Multirole1 pushing from a 30 degree climb at 325 m/s held -1.5 to -2 g for 8 s and banked 7.5 degrees.
    /// </summary>
    public static double HoldRollErrDeg(double autoAimRollErrDeg, double rollDeg, double loadG) => loadG < 0 ? -rollDeg : autoAimRollErrDeg;
}
