using System;
using System.Linq;
using System.Text.Json;
using NoAgenticFramework.Shared;

public static class MapMoved
{
    /// <summary>How far the full map's image has moved on screen since the last sample before a mark: args since, dx, dy, tol, y down as in y_px.</summary>
    public static Reading MapImageMoved(TraceRecord sample, ConditionScope scope, JsonElement args)
    {
        if (scope.Since(args.GetProperty("since").GetString(), sample.T) is not int start)
            return new Reading(false, double.NegativeInfinity, "missing mark");
        var before = scope.Records.Take(start).LastOrDefault(r => r.Kind == RecordKinds.Sample);
        if (At(before) is not { } a || At(sample) is not { } b)
            return new Reading(false, double.NegativeInfinity, "mapImage is not in the sample");
        double dx = b.X - a.X, dy = b.Y - a.Y, tol = args.GetProperty("tol").GetDouble();
        double margin = tol - Math.Max(Math.Abs(dx - args.GetProperty("dx").GetDouble()), Math.Abs(dy - args.GetProperty("dy").GetDouble()));
        return new Reading(margin >= 0, margin, $"mapImage moved {dx:0.0},{dy:0.0} px");
    }

    static (double X, double Y)? At(TraceRecord r) =>
        r != null && r.Lists.TryGetValue("ui.mapImage", out var items) && items.Count > 0
            && items[0].TryGetValue(SampleFields.XPx, out var x) && items[0].TryGetValue(SampleFields.YPx, out var y) ? ((double)x, (double)y) : null;
}
