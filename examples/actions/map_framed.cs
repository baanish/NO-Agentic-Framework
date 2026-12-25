using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NoAgenticFramework.Shared;

public static class MapFramed
{
    // DynamicMap.LoadMapImage sizes the image at 900 units for 81,920 m, the panel is 900 units wide, and mapBackground adds
    // a border of 10 units a side.
    const double HeartlandM = 81920, PanelOfBackground = 900.0 / 920;

    /// <summary>
    /// Whether the full map's panel shows km across, within 1%, with a unit's true position within tol pixels of its middle:
    /// args unit (a UniqueName or own), km, tol. For Heartland, whose image is 81,920 m wide. Needs watches on mapImage and
    /// mapBackground and, for a unit other than own, a step that reads a truth path. An enemy with an old track reads off
    /// the middle, since its icon is where the player's side last tracked it.
    /// </summary>
    public static Reading MapFramedOn(TraceRecord sample, ConditionScope scope, JsonElement args)
    {
        string unit = args.GetProperty("unit").GetString();
        var (from, pos) = unit == "own" ? (sample, "own.pos") : (scope.Records.LastOrDefault(r => r.Kind == RecordKinds.Truth), $"truth.units.{unit}.pos");
        if (Rect(sample, "mapImage") is not { } image || Rect(sample, "mapBackground") is not { } back || from == null
            || !from.Fields.TryGetValue(pos + ".x", out var east) || !from.Fields.TryGetValue(pos + ".z", out var north))
            return new Reading(false, double.NegativeInfinity, $"no mapImage, mapBackground or {pos} in the sample");
        double pxPerM = image.W / HeartlandM, km = back.W * PanelOfBackground / pxPerM / 1000;
        double dx = image.X + (double)east * pxPerM - back.X, dy = image.Y - (double)north * pxPerM - back.Y;
        double tol = args.GetProperty("tol").GetDouble(), wanted = args.GetProperty("km").GetDouble();
        double off = Math.Max(Math.Abs(dx), Math.Abs(dy));
        bool ok = off <= tol && Math.Abs(km - wanted) <= wanted * 0.01;
        return new Reading(ok, Math.Min(tol - off, (wanted * 0.01 - Math.Abs(km - wanted)) * pxPerM * 1000), $"the panel shows {km:0.00} km, {unit} {dx:0.0},{dy:0.0} px from its middle");
    }

    static (double X, double Y, double W)? Rect(TraceRecord r, string name) =>
        r.Lists.TryGetValue("ui." + name, out var items) && items.Count > 0
            ? ((double)items[0][SampleFields.XPx], (double)items[0][SampleFields.YPx], (double)items[0][SampleFields.WPx]) : null;
}
