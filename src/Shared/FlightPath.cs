using System;
using System.Collections.Generic;
using System.Globalization;
using A = NoAgenticFramework.Shared.CommandArgs;

namespace NoAgenticFramework.Shared;

public sealed class FlightPath
{
    public float AglM, Throttle, Heading, X, Z, BankDeg, MaxG, FloorM;
    public int Turn;
    public bool Point, Gun;
    public string Target = "";

    /// <summary>
    /// A gun aim's pitch loop: the pitch rate it asks for per radian of elevation error, and the integral that removes the
    /// steady error of tracking a line of sight that keeps turning (and any shortfall between the asked and flown load).
    /// The integral runs within <see cref="GunIntegralDeg"/> of the lead point and resets outside it.
    /// </summary>
    public const float GunRatePerS = 1.5f, GunIntegralPerS2 = 0.5f, GunIntegralLimitRps = 0.15f, GunIntegralDeg = 5;

    public static string? Parse(IReadOnlyDictionary<string, string> args, out FlightPath path)
    {
        path = new FlightPath();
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
    /// The bank that rolls the lead point into the lift plane: toward its side of the gun line, never past
    /// <see cref="BankDeg"/>. Within 2 degrees the bank holds, and it blends in fully by 8, so the roll does not hunt
    /// around a point on the gun line. A point below the gun line rolls toward its side too, while the pitch loop pushes.
    /// </summary>
    public float GunBank(float rollDeg, float elevDeg, float azDeg)
    {
        float error = MathF.Sqrt(elevDeg * elevDeg + azDeg * azDeg);
        float weight = Math.Clamp((error - 2) / 6, 0, 1);
        float toward = MathF.Atan2(azDeg, Math.Abs(elevDeg)) * 180 / MathF.PI;
        return Math.Clamp(rollDeg + toward * weight, -BankDeg, BankDeg);
    }

    /// <summary>
    /// The normal load that turns the gun line onto the lead point at <see cref="GunRatePerS"/> plus the integral, on top
    /// of the gravity the wings already hold (<paramref name="upY"/>), between -0.5 g and <see cref="MaxG"/>. Unlike a
    /// level turn, whose load is capped at 1 / cos(bank), the whole of <see cref="MaxG"/> is there to track. A point more
    /// than 90 degrees below the gun line, behind the aircraft, gets a pull, since a push turns too slowly to reach it.
    /// </summary>
    public float GunLoad(float upY, float speedMps, float elevDeg, float integralRps)
    {
        float elev = elevDeg < -90 ? -elevDeg : elevDeg;
        return Math.Clamp(upY + speedMps * (GunRatePerS * elev * MathF.PI / 180 + integralRps) / 9.81f, -0.5f, MaxG);
    }

    public static float GunIntegral(float integralRps, float elevDeg, float dtS) => Math.Abs(elevDeg) > GunIntegralDeg ? 0
        : Math.Clamp(integralRps + GunIntegralPerS2 * elevDeg * MathF.PI / 180 * dtS, -GunIntegralLimitRps, GunIntegralLimitRps);
}
