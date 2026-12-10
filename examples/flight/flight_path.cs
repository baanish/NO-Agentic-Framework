// The scenario-local check pitch_hold.scenario.jsonc lists in its "checks": the flight-path angle a pitch_deg hold holds, from
// the ground velocity's vertical and horizontal parts, since own.pitch_deg is the nose and sits the angle of attack above it.
using System;
using System.Text.Json;
using NoAgenticFramework.Shared;

public static class FlightPath
{
    /// <summary>The flight-path angle, atan2(own.vs_mps, own.gs_mps) in degrees, within args.tol of args.deg.</summary>
    public static Reading FlightPathNear(TraceRecord sample, ConditionScope scope, JsonElement args)
    {
        double deg = args.GetProperty("deg").GetDouble(), tol = args.GetProperty("tol").GetDouble();
        if (!(sample.Fields.TryGetValue("own.vs_mps", out var v) && v is double vs && sample.Fields.TryGetValue("own.gs_mps", out var g) && g is double gs))
        {
            return new Reading(false, double.NegativeInfinity, "own.vs_mps or own.gs_mps is missing");
        }

        double path = Math.Atan2(vs, gs) * 180 / Math.PI, margin = tol - Math.Abs(path - deg);
        return new Reading(margin >= 0, margin, $"flight path {Format.Number(path)} deg ({Format.Number(deg)} +/- {Format.Number(tol)})");
    }
}
