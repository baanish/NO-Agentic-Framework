using System;
using System.Linq;
using System.Text.Json;
using NoAgenticFramework.Shared;

public static class HelicopterPitch
{
    public static Reading PitchSamples(TraceRecord sample, ConditionScope scope, JsonElement args)
    {
        if (scope.Since("pulse", sample) is not int start)
            return new Reading(false, double.NegativeInfinity, "missing pulse mark");
        var touches = MeasurementWindows.Touches(scope.Records, start, scope.Records.Count);
        if (touches.Count > 0)
            return new Reading(false, -1, "stick response" + MeasurementWindows.Detail(touches));
        var samples = scope.Records.Skip(start).Where(r => r.Kind == RecordKinds.Sample).ToArray();
        string[] fields = { "own.ctl.in.pitch", "own.ctl.out.pitch", "own.pitch_rate_dps", "own.pitch_deg", "sample_ms" };
        foreach (var field in fields)
            if (samples.Any(r => !r.Fields.TryGetValue(field, out var v) || v is not double))
                return new Reading(false, double.NegativeInfinity, $"missing {field} during stick response");

        bool Held(TraceRecord r) => Math.Abs((double)r.Fields["own.ctl.in.pitch"] + 0.25) <= 0.01;
        int first = Array.FindIndex(samples, Held);
        int last = Array.FindLastIndex(samples, Held);
        int count = last - first + 1;
        if (first < 0 || count < 20 || samples[last].T - samples[first].T < 0.9 - 1e-6 || !samples[first..(last + 1)].All(Held))
            return new Reading(false, -1, "need 20 consecutive samples spanning at least 0.9 s of stick input");
        double gap = samples.Zip(samples.Skip(1), (a, b) => Math.Round(b.T - a.T, 3)).Max();
        var costs = samples.Select(r => (double)r.Fields["sample_ms"]).OrderBy(ms => ms).ToArray();
        double p95 = costs[(int)Math.Ceiling(0.95 * costs.Length) - 1];
        double margin = Math.Min(0.1 - gap, 2 - p95);
        return new Reading(margin >= 0, margin, $"{count} held samples, longest gap {gap:0.000} s (limit 0.1), p95 {p95:0.000} ms (limit 2)");
    }
}
