using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using A = NoAgenticFramework.Shared.CommandArgs;

namespace NoAgenticFramework.Shared;

public sealed class FlightPath
{
    public float AglM, Throttle, Heading, X, Z, BankDeg, MaxG, FloorM;
    public int Turn;
    public bool Point, Gun;
    public string Target = "";

    /// <summary>
    /// The points to fly in order at their speeds, or null for a height above the ground. The hold's AutoAim flies them, so
    /// every other field but the mode is unused.
    /// </summary>
    public List<(double X, double Z, double AltM, double SpeedMps)>? Points;

    /// <summary>
    /// A gun aim's pitch loop: the pitch rate it asks for per radian of elevation error, and the integral that removes the
    /// steady error of tracking a line of sight that keeps turning (and any shortfall between the asked and flown load).
    /// The integral runs within <see cref="GunIntegralDeg"/> of the lead point and resets outside it.
    /// </summary>
    public const float GunRatePerS = 1.5f, GunIntegralPerS2 = 0.5f, GunIntegralLimitRps = 0.15f, GunIntegralDeg = 5;

    public static string? Parse(IReadOnlyDictionary<string, string> args, out FlightPath path)
    {
        path = new FlightPath();
        if (args.TryGetValue(A.Points, out var text))
        {
            const string speeds = "mode=path needs a speed on every point: x,z,alt_m,speed_mps";
            if (AiRules.ParsePoints(text, out string why) is not { } points) return $"{why}; {speeds}";
            if (points.Any(p => p.SpeedMps is null)) return speeds;
            path.Points = points.Select(p => (p.X, p.Z, p.AltM, p.SpeedMps!.Value)).ToList();
            return null;
        }

        string? error = null;
        float Number(string key, float fallback, float min, float max)
        {
            if (!args.TryGetValue(key, out var text)) return fallback;
            if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float n) && n >= min && n <= max) return n;
            error ??= FormattableString.Invariant($"{key}={text}: use a number from {min} to {max}");
            return fallback;
        }

        path.AglM = Number(A.AglM, 0, 20, 5000);
        path.Throttle = Number(A.Throttle, 0, 0, 1);
        path.BankDeg = Number(A.BankDeg, 60, 1, 85);
        path.MaxG = Number(A.MaxG, 6, 1.5f, 9);
        path.Gun = args.TryGetValue(A.Mode, out var mode) && mode == A.ModeGun;
        path.Target = args.TryGetValue(A.Target, out var target) ? target : "";
        if (path.Gun && path.Target.Length == 0) error = "target names a live unit's UniqueName";
        path.FloorM = Number(A.FloorM, 20, 10, path.Gun ? 5000 : path.AglM);
        path.Heading = Number(A.HdgDeg, 0, 0, 360);
        path.Point = args.ContainsKey(A.X);
        path.X = Number(A.X, 0, -1000000, 1000000);
        path.Z = Number(A.Z, 0, -1000000, 1000000);
        if (args.TryGetValue(A.Turn, out var turn))
        {
            if (turn is not ("left" or "right")) return "turn takes left or right";
            path.Turn = turn == "right" ? 1 : -1;
        }
        return error;
    }

    public float VerticalG(float clearanceM, float climbMps, float floorG)
    {
        float climb = Math.Clamp((AglM - clearanceM) / 2, -45, 60);
        return Math.Max(floorG, 1 + (climb - climbMps) / 9.81f);
    }

    public (float Bank, float Load) Demand(float headingError, float upY, float verticalG, float cosPitch)
    {
        if (cosPitch < 0.01f) return (0, verticalG > 0 ? MaxG : -0.5f);
        if (upY <= 0) return (0, 0);
        float available = MaxG * cosPitch;
        float limit = verticalG <= 0 || verticalG >= available ? 0
            : Math.Min(BankDeg, MathF.Acos(verticalG / available) * 180 / MathF.PI);
        float bank = Turn == 0 ? Math.Clamp(headingError * 2, -limit, limit) : Turn * limit;
        return (bank, Math.Clamp(verticalG / Math.Max(0.1f, upY), -0.5f, MaxG));
    }

    /// <summary>
    /// The bank that lines the lift up with the lead point, and the lead's height above the gun line in the current lift
    /// plane, which the pitch loop pulls (or, negative, pushes) onto. The lead sits <paramref name="errDeg"/> off the gun
    /// line at <paramref name="rollToDeg"/>, the roll that would put it straight above the gun line (0 above, 90 right, 180
    /// below). A lead that stays below the wings even at <see cref="BankDeg"/> is rolled straight below for a push, when that
    /// bank is within the limit. The choice depends on the current roll, so a lead straight below gives one bank, not a flip
    /// between the two sides. Within 2 degrees the bank holds, and it blends in fully by 8, so the roll does not hunt around
    /// a point on the gun line.
    /// </summary>
    public (float Bank, float ElevDeg) GunSteer(float rollDeg, float errDeg, float rollToDeg)
    {
        float pull = rollDeg + rollToDeg, push = pull - 180 * MathF.Sign(rollToDeg);
        float wanted = Math.Abs(pull) - BankDeg < 90 || Math.Abs(push) > BankDeg ? pull : push;
        float bank = Math.Clamp(rollDeg + (wanted - rollDeg) * GunRollWeight(errDeg), -BankDeg, BankDeg);
        return (bank, errDeg * MathF.Cos(rollToDeg * MathF.PI / 180));
    }

    /// <summary>
    /// The normal load that turns the gun line onto the lead point at <see cref="GunRatePerS"/> plus the integral, on top
    /// of the gravity the wings already hold (<paramref name="upY"/>), between -0.5 g and <see cref="MaxG"/>. Unlike a
    /// level turn, whose load is capped at 1 / cos(bank), the whole of <see cref="MaxG"/> is there to track.
    /// <paramref name="elevDeg"/> is <see cref="GunSteer"/>'s.
    /// </summary>
    public float GunLoad(float upY, float speedMps, float elevDeg, float integralRps) =>
        Math.Clamp(upY + speedMps * (GunRatePerS * elevDeg * MathF.PI / 180 + integralRps) / 9.81f, -0.5f, MaxG);

    public static float GunIntegral(float integralRps, float errDeg, float elevDeg, float dtS) => errDeg > GunIntegralDeg ? 0
        : Math.Clamp(integralRps + GunIntegralPerS2 * elevDeg * MathF.PI / 180 * dtS, -GunIntegralLimitRps, GunIntegralLimitRps);

    static float GunRollWeight(float errDeg) => Math.Clamp((errDeg - 2) / 6, 0, 1);
}
