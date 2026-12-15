using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NoAgenticFramework.Shared;

/// <summary>
/// The pure rules of the game-AI layer (decision 1): reading an <c>ai path</c>'s points, when a point counts as reached, and
/// the verdict on a planned shot from the numbers <c>analyze</c> takes from the game's CombatAI. Unit-tested outside Unity;
/// the plugin applies them in game, and the runner's <c>shot_valid</c> check applies the same verdict to a recorded reply.
/// </summary>
public static class AiRules
{
    /// <summary>A path holds at most this many points, well inside the command server's 2,048-byte request cap.</summary>
    public const int MaxPathPoints = 16;

    /// <summary>A path point counts as reached once the aircraft passes within this many metres of it, measured level.</summary>
    public const double PointReachedM = 1000;

    /// <summary>
    /// A helicopter's path point counts as reached within this many metres, measured level: its autopilot flies to the point
    /// and slows over the last 300 m (AutopilotHelo.cs:163-165), so it gets there, where a jet's turn needs the 1 km.
    /// </summary>
    public const double HelicopterPointReachedM = 100;

    /// <summary>
    /// <c>points=x,z,alt_m[,speed_mps];...</c>: global metres and optional speed for the leg to each point.
    /// Omitting speed uses cruise throttle. Null, with <paramref name="why"/>, for invalid or nonfinite numbers.
    /// </summary>
    public static List<(double X, double Z, double AltM, double? SpeedMps)>? ParsePoints(string text, out string why)
    {
        var points = new List<(double X, double Z, double AltM, double? SpeedMps)>();
        string[] parts = text.Split(';');
        if (text.Trim().Length == 0 || parts.Length > MaxPathPoints)
        {
            why = $"points takes 1 to {MaxPathPoints} points as x,z,alt_m;x,z,alt_m (global metres, altitude above sea level)";
            return null;
        }

        foreach (string part in parts)
        {
            string[] n = part.Split(',');
            double x = 0, z = 0, alt = 0, speed = 0;
            if (n.Length is not (3 or 4) || !Number(n[0], out x) || !Number(n[1], out z) || !Number(n[2], out alt) || alt <= 0
                || n.Length == 4 && (!Number(n[3], out speed) || speed <= 0))
            {
                why = $"\"{part}\" is not a point: use x,z,alt_m[,speed_mps], finite numbers with altitude and optional speed above 0";
                return null;
            }

            points.Add((x, z, alt, n.Length == 4 ? speed : null));
        }

        why = "";
        return points;
    }

    /// <summary>Whether an aircraft <paramref name="dx"/> east and <paramref name="dz"/> north of a point has reached it.</summary>
    public static bool Reached(double dx, double dz) => Reached(dx, dz, helicopter: false);

    /// <summary>Whether an aircraft, a helicopter when <paramref name="helicopter"/>, <paramref name="dx"/> east and <paramref name="dz"/> north of a point has reached it.</summary>
    public static bool Reached(double dx, double dz, bool helicopter) =>
        dx * dx + dz * dz < Math.Pow(helicopter ? HelicopterPointReachedM : PointReachedM, 2);

    /// <summary>One pilot by identity. Keep steering toward the last point after reaching it.</summary>
    public sealed class Route<T> where T : class
    {
        public T? Owner { get; private set; }
        T? guiding;
        List<(double X, double Z, double AltM, double? SpeedMps)> points = new();
        public int Reached { get; private set; }
        public bool Owns(T pilot) => Owner != null && ReferenceEquals(Owner, pilot);

        // Nested idle calls must never inherit another pilot's landing guard.
        public T? BeginIdle(T pilot, bool eligible)
        {
            var previous = guiding;
            guiding = null;
            if (Owns(pilot))
            {
                if (eligible) guiding = pilot;
                else Clear();
            }
            return previous;
        }

        public bool Guiding(T pilot) => Owns(pilot) && ReferenceEquals(guiding, pilot);
        public void EndIdle(T? previous) => guiding = previous;

        public bool Start(T pilot, string text)
        {
            if (Owner != null && !Owns(pilot)) return false;
            points = ParsePoints(text, out string why) ?? throw new ArgumentException(why);
            Owner = pilot;
            Reached = 0;
            return true;
        }

        public (double X, double Z, double AltM) Next(double x, double z)
        {
            if (Reached < points.Count && AiRules.Reached(points[Reached].X - x, points[Reached].Z - z))
                Reached++;
            var point = points[Math.Min(Reached, points.Count - 1)];
            return (point.X, point.Z, point.AltM);
        }

        public bool Stop(T pilot)
        {
            if (!Owns(pilot)) return false;
            Clear();
            return true;
        }

        public void Clear()
        {
            Owner = guiding = null;
            points.Clear();
            Reached = 0;
        }
    }

    /// <summary>A nautical mile, for ai_launch's range_nm.</summary>
    public const double MetresPerNm = 1852;

    /// <summary>
    /// A planned shot from the player's selected station. The range, minimum range, arc and own-speed limits are the checks
    /// the game's AI makes before it fires (AIPilotCombatModes.cs:305, 904); the minimum range, arc and own speed are also the
    /// HUD shoot cue's (HUDMissileState.cs:221-232), while the HUD's maximum comes from Missile.CalcRange, which varies with
    /// launch speed and altitude, and this one is the AI's static targetRequirements.maxRange, the one its opportunity and
    /// intercept are tied to. <c>intercept</c> above 0 (CombatAI.InterceptViability; null for a weapon it doesn't apply to)
    /// is the framework's own pessimistic gate, not a game check: the game applies it only to missile targets
    /// (CombatAI.cs:151-168), and called with the target's current speed it assumes the target runs from the missile. Last,
    /// an opportunity above 0, the AI's score, which is 0 for a target outside the weapon's altitude, speed, signature or armor
    /// limits, or with enough of the side's missiles already in flight at it (CombatAI.cs:112). The first reason that fails is
    /// the why.
    /// </summary>
    public static (bool Valid, string Why) Shot(double opportunity, double? intercept, double rangeM, double minRangeM, double maxRangeM,
        double angleDeg, double maxAngleDeg, double speedMps, double minSpeedMps)
    {
        string why = rangeM > maxRangeM ? $"out of range: {N(rangeM)} m, max {N(maxRangeM)}"
            : rangeM < minRangeM ? $"too close: {N(rangeM)} m, min {N(minRangeM)}"
            : angleDeg > maxAngleDeg ? $"out of arc: {N(angleDeg)} deg off the nose, max {N(maxAngleDeg)}"
            : speedMps < minSpeedMps ? $"too slow: {N(speedMps)} m/s, min {N(minSpeedMps)}"
            : intercept is <= 0 ? $"it can't catch the target: intercept {N(intercept.Value)}"
            : opportunity <= 0 ? "no opportunity: the game's AI scores it 0, outside this weapon's altitude, speed, signature or armor limits or with enough of the side's missiles already in flight at it"
            : "";
        return (why.Length == 0, why.Length == 0 ? "valid" : why);
    }

    public static string? ArgsError(IReadOnlyDictionary<string, string> args)
    {
        bool Shape(params string[] keys) => args.Count == keys.Length && keys.All(args.ContainsKey);
        if (args.TryGetValue(CommandArgs.Route, out var route))
        {
            if (!args.TryGetValue(CommandArgs.Unit, out var name) || string.IsNullOrWhiteSpace(name) || name == CommandArgs.Own)
                return "route requires a named AI aircraft";
            if (route == "false" && Shape(CommandArgs.Unit, CommandArgs.Route)) return null;
            if (route != "true" || !Shape(CommandArgs.Unit, CommandArgs.Route, CommandArgs.Points))
                return "use unit with route=true and points, or route=false alone";
            if (ParsePoints(args[CommandArgs.Points], out string why) is not { } points) return why;
            return points.Any(p => p.SpeedMps.HasValue) ? "route takes x,z,alt_m only; the pilot controls speed" : null;
        }
        if (Shape(CommandArgs.Pin, CommandArgs.Target) || Shape(CommandArgs.Path, CommandArgs.Points) || Shape(CommandArgs.Release)) return null;
        if (Shape(CommandArgs.Unit, CommandArgs.HoldFire)) return HoldFireError(args[CommandArgs.HoldFire]);
        if (Shape(CommandArgs.Unit, CommandArgs.Damage, CommandArgs.Amount))
            return ActRules.DamageError(new Dictionary<string, string> { [CommandArgs.Damage] = args[CommandArgs.Damage], [CommandArgs.Amount] = args[CommandArgs.Amount] });
        foreach (string action in ActRules.Held)
        {
            if (action == CommandArgs.Fire ? Shape(CommandArgs.Unit, action, CommandArgs.Target, CommandArgs.Station) : Shape(CommandArgs.Unit, action))
            {
                if (action == CommandArgs.Fire)
                {
                    if (!int.TryParse(args[CommandArgs.Station], NumberStyles.None, CultureInfo.InvariantCulture, out _)) return "station must be a nonnegative index; use catalog to inspect the aircraft";
                    if (CommandArgs.ParseActTargets(args[CommandArgs.Target], out _, out var kind) is { } why) return why;
                    if (kind != null) return "ai fire takes exact target UniqueNames; list them separated by commas";
                }
                return ActRules.ArgsError(new Dictionary<string, string> { [action] = args[action] });
            }
        }
        return "takes pin with target, path with points, or release alone; or unit with route=true points=x,z,alt_m;..., route=false, hold_fire=true|false, flares/chaff/jammer=<s>, fire=<s> target=<UniqueName>[,...] station=<i>, or damage=<part|all> amount=<0..1>";
    }

    public static string? HoldFireError(string value) => value is "true" or "false" ? null : "hold_fire takes true or false; use false to restore combat AI firing";

    static bool Number(string text, out double value) => double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        && !double.IsNaN(value) && !double.IsInfinity(value) && Math.Abs(value) <= float.MaxValue;

    /// <summary>Format.Number's style, which the plugin can't call: it compiles Protocol, ObservationRules and this file only.</summary>
    static string N(double v) => v.ToString("#,0.##", CultureInfo.InvariantCulture);
}
