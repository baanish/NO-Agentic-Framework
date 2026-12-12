using System;
using System.Linq;
using System.Text.Json;
using NoAgenticFramework.Shared;

public static class HelicopterPitch
{
    public static Reading PitchSamples(TraceRecord sample, ConditionScope scope, JsonElement args)
    {
        if (scope.Since("pulse", sample) is not int start)
            return new Reading(false, -1, "missing pulse mark");
        var samples = scope.Records.Skip(start).Where(r => r.Kind == RecordKinds.Sample).ToArray();
        string[] fields = { "own.ctl.in.pitch", "own.ctl.out.pitch", "own.pitch_rate_dps", "own.pitch_deg", "sample_ms" };
        foreach (var field in fields)
            if (samples.Any(r => !r.Fields.TryGetValue(field, out var v) || v is not double))
                return new Reading(false, -1, $"missing {field} during stick response");

        var held = samples.Where(r => Math.Abs((double)r.Fields["own.ctl.in.pitch"] + 0.25) <= 0.01).ToArray();
        if (held.Length < 20 || held[^1].T - held[0].T < 0.9)
            return new Reading(false, -1, $"need at least 20 samples spanning 0.9 s of stick input, got {held.Length}");
        double gap = samples.Zip(samples.Skip(1), (a, b) => b.T - a.T).Max();
        var costs = samples.Select(r => (double)r.Fields["sample_ms"]).OrderBy(ms => ms).ToArray();
        double p95 = costs[(int)Math.Ceiling(0.95 * costs.Length) - 1];
        double margin = Math.Min(0.1 - gap, 2 - p95);
        return new Reading(margin >= 0, margin, $"{held.Length} held samples, longest gap {gap:0.000} s (limit 0.1), p95 {p95:0.000} ms (limit 2)");
    }
}
