using System;
using System.Linq;
using System.Text.Json;
using NoAgenticFramework.Shared;

public static class LoadoutStations
{
    public static Reading StationSamples(TraceRecord sample, ConditionScope scope, JsonElement args)
    {
        if (scope.Since("listed", sample) is not int start)
            return new Reading(false, double.NegativeInfinity, "missing listed mark");
        var samples = scope.Records.Skip(start).Where(r => r.Kind == RecordKinds.Sample).ToArray();
        if (samples.Length < 100)
            return new Reading(false, -1, $"{samples.Length} samples since listed, need 100");
        string[] fields = Enumerable.Range(0, 4).SelectMany(i => new[] { $"own.stations.{i}.weapon", $"own.stations.{i}.ammo", $"own.stations.{i}.ready" }).Append("sample_ms").ToArray();
        foreach (var field in fields)
            if (samples.Any(r => !r.Fields.ContainsKey(field)))
                return new Reading(false, double.NegativeInfinity, $"a sample lacks {field}");
        double gap = samples.Zip(samples.Skip(1), (a, b) => Math.Round(b.T - a.T, 3)).Max();
        var costs = samples.Select(r => (double)r.Fields["sample_ms"]).OrderBy(ms => ms).ToArray();
        double median = costs[costs.Length / 2], p95 = costs[(int)Math.Ceiling(0.95 * costs.Length) - 1];
        double margin = Math.Min(0.1 - gap, 2 - p95);
        return new Reading(margin >= 0, margin,
            $"{samples.Length} samples list all 4 stations, longest gap {gap:0.000} s (limit 0.1), sample_ms median {median:0.000}, p95 {p95:0.000} ms (limit 2), max {costs[^1]:0.000}");
    }
}
