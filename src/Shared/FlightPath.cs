using System;
using System.Collections.Generic;
using System.Globalization;
using A = NoAgenticFramework.Shared.CommandArgs;

namespace NoAgenticFramework.Shared;

public sealed class FlightPath
{
    public float AglM, Throttle, Heading, X, Z, BankDeg, MaxG, FloorM;
    public int Turn;
    public bool Point;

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
        path.FloorM = Number(A.FloorM, 20, 10, path.AglM);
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
}
