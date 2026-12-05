using System.Globalization;
using System.Text;

namespace NoAgenticFramework.Runner;

/// <summary>
/// One figure of a mod's cost: its own runs' mean (<see cref="Mod"/>), its change over its dependency set (both taken against the
/// interpolated baseline), and the noise band that change must leave to count.
/// </summary>
public sealed record CostFigure(double Mod, double Change, double Band);

/// <summary>A condition's row: how many of its runs counted, its figures by metric (null where none counted), and why it has none, if so.</summary>
public sealed record CostRow(SweepCondition Condition, int Runs, IReadOnlyDictionary<string, CostFigure?> Figures, string? NotMeasured);

/// <summary>What a sweep's runs come to: the baselines that counted, the run-to-run noise of each metric, and a row per condition.</summary>
public sealed record CostSummary(int Baselines, IReadOnlyDictionary<string, double> NoiseSd, IReadOnlyList<CostRow> Rows);

/// <summary>
/// The cost of each mod in a sweep. Frame time drifts over a session (the PC warming, background work), so each run is taken
/// against the baseline interpolated at its start between the baselines around it, and a mod's cost is its own change less
/// its dependency set's. The noise band is twice the baselines' own run-to-run spread (each baseline against the interpolation
/// of the others), scaled by the runs behind each figure; a change inside it is no measurable cost.
/// </summary>
public static class ModCost
{
    public const string MeanMs = "mean_ms", P95Ms = "p95_ms", P99Ms = "p99_ms", GcCount = "gc_count", PmMeanMs = "pm_mean_ms", PmP95Ms = "pm_p95_ms", PmLow1Fps = "pm_low1_fps", PmGpuBusyMs = "pm_gpu_busy_ms";

    /// <summary>A run's figure for each metric: the mean over its perf windows, the sampler's or PresentMon's; null when the run has none.</summary>
    public static readonly (string Key, Func<SweepRun, double?> Of)[] Metrics =
    {
        (MeanMs, r => r.Windows.Average(w => w.MeanMs)),
        (P95Ms, r => r.Windows.Average(w => w.P95Ms)),
        (P99Ms, r => r.Windows.Average(w => w.P99Ms)),
        (GcCount, r => r.Windows.Average(w => w.GcCount)),
        (PmMeanMs, r => r.PresentMon is { Count: > 0 } pm ? pm.Average(w => w.MeanMs) : null),
        (PmP95Ms, r => r.PresentMon is { Count: > 0 } pm ? pm.Average(w => w.P95Ms) : null),
        (PmLow1Fps, r => r.PresentMon is { Count: > 0 } pm ? pm.Average(w => w.Low1Fps) : null),
        (PmGpuBusyMs, r => r.PresentMon?.Select(w => w.GpuBusyMs).OfType<double>().ToList() is { Count: > 0 } busy ? busy.Average() : null),
    };

    /// <summary>
    /// The baseline at <paramref name="t"/>: on the line between the last baseline at or before it and the first after it, or
    /// the nearest one when it has baselines on one side only.
    /// </summary>
    public static double Interpolate(IReadOnlyList<(double T, double Value)> baselines, double t)
    {
        var before = baselines.Where(b => b.T <= t).ToList();
        var after = baselines.Where(b => b.T > t).ToList();
        if (before.Count > 0 && after.Count > 0)
        {
            var (a, b) = (before[^1], after[0]);
            return a.Value + (t - a.T) / (b.T - a.T) * (b.Value - a.Value);
        }

        return before.Count > 0 ? before[^1].Value : after[0].Value;
    }

    /// <summary>
    /// The baselines' run-to-run spread: the population SD of each baseline less the interpolation of the others at its time;
    /// NaN with fewer than two.
    /// </summary>
    public static double NoiseSd(IReadOnlyList<(double T, double Value)> baselines)
    {
        if (baselines.Count < 2)
        {
            return double.NaN;
        }

        var residuals = baselines.Select((b, i) => b.Value - Interpolate(baselines.Where((_, j) => j != i).ToList(), b.T)).ToList();
        double mean = residuals.Average();
        return Math.Sqrt(residuals.Average(r => (r - mean) * (r - mean)));
    }

    /// <summary>
    /// Each condition's figures from the runs that counted (<see cref="SweepRun.Measured"/>). A mod with dependencies has its
    /// change over the condition loading them, with the band widened for both counts (2 SD times the root of 1/n plus 1/n
    /// of the dependency set); one without has it over the baseline (2 SD over the root of n).
    /// </summary>
    public static CostSummary Summarize(SweepPlan plan, IReadOnlyList<SweepRun> runs)
    {
        static double Seconds(DateTime utc) => (utc - DateTime.UnixEpoch).TotalSeconds;
        var measured = runs.Where(r => r.Measured).OrderBy(r => r.StartedUtc).ToList();
        var baselines = measured.Where(r => r.Condition == Sweep.Baseline).ToList();
        var points = Metrics.ToDictionary(m => m.Key, m => baselines.Select(b => (T: Seconds(b.StartedUtc), Value: m.Of(b))).Where(p => p.Value is not null)
            .Select(p => (p.T, Value: p.Value!.Value)).ToList());
        var noise = Metrics.ToDictionary(m => m.Key, m => NoiseSd(points[m.Key]));

        // Each condition's mean change over the baseline per metric, with the run count behind it.
        var raw = plan.Conditions.Skip(1).ToDictionary(c => c.Name, c => Metrics.ToDictionary(m => m.Key, m =>
        {
            var values = measured.Where(r => r.Condition == c.Name).Select(r => (T: Seconds(r.StartedUtc), Value: m.Of(r))).Where(v => v.Value is not null).ToList();
            return values.Count == 0 || points[m.Key].Count == 0 ? ((double Mod, double Change, int N)?)null
                : (values.Average(v => v.Value!.Value), values.Average(v => v.Value!.Value - Interpolate(points[m.Key], v.T)), values.Count);
        }));

        var rows = plan.Conditions.Skip(1).Select(c =>
        {
            var figures = Metrics.ToDictionary(m => m.Key, m =>
            {
                if (raw[c.Name][m.Key] is not { } own) return null;
                double sd = noise[m.Key];
                if (c.Over is null) return new CostFigure(own.Mod, own.Change, 2 * sd / Math.Sqrt(own.N));
                return raw[c.Over][m.Key] is { } over ? new CostFigure(own.Mod, own.Change - over.Change, 2 * sd * Math.Sqrt(1.0 / own.N + 1.0 / over.N)) : null;
            });
            int count = measured.Count(r => r.Condition == c.Name);
            string? why = figures[MeanMs] is not null ? null
                : count == 0 ? runs.LastOrDefault(r => r.Condition == c.Name) is { } last ? $"no run counted; the last read {last.Verdict} {last.Reason}" : "never ran"
                : baselines.Count == 0 ? "no baseline counted" : $"its dependency set, {c.Over}, was not measured";
            return new CostRow(c, count, figures, why);
        }).ToList();

        return new CostSummary(baselines.Count, noise, rows);
    }

    /// <summary>
    /// A frame-time figure as frames a second: the baseline's (the mod's mean less its change), the mod's, the change, and the
    /// band as the FPS change a frame time change of exactly the band would make on the change's side of the baseline, so the
    /// FPS change leaves its band exactly when the frame time change leaves its own (<see cref="Verdict"/>). A band reaching zero
    /// frame time on the faster side has no FPS edge, so it is infinite.
    /// </summary>
    public static (double Baseline, double Mod, double Change, double Band) Fps(CostFigure ms)
    {
        double baseline = ms.Mod - ms.Change;
        double edge = baseline + (ms.Change >= 0 ? ms.Band : -ms.Band);
        return (1000 / baseline, 1000 / ms.Mod, 1000 / ms.Mod - 1000 / baseline, edge <= 0 ? double.PositiveInfinity : Math.Abs(1000 / baseline - 1000 / edge));
    }

    /// <summary>What a mean frame time change says: a cost or a gain only outside the noise band.</summary>
    public static string Verdict(CostFigure? mean) => mean is null ? "not measured"
        : double.IsNaN(mean.Band) ? "no noise band: fewer than two baselines counted"
        : mean.Change > mean.Band ? "measurable cost" : mean.Change < -mean.Band ? "measurably faster" : "no measurable cost";

    /// <summary>
    /// The report: average and 5% low FPS first, each as baseline, mod and change with its band, then the frame time changes in
    /// ms, then PresentMon's when it ran, ranked by the biggest drop in average FPS; then the scenario's records per condition,
    /// so a reader can see whether the conditions ran comparable fights; then every run.
    /// </summary>
    public static string Report(SweepPlan plan, IReadOnlyList<SweepRun> runs)
    {
        var summary = Summarize(plan, runs);
        bool pm = runs.Any(r => r.PresentMon is not null);
        static string N(double v, string format) => v.ToString(format, CultureInfo.InvariantCulture);
        static string Signed(double v, string digits) => N(v, $"+{digits};-{digits};{digits}");
        string Change(CostFigure? f, string digits) => f is null ? "-" : $"{Signed(f.Change, digits)} (band {N(f.Band, digits)})";

        var text = new StringBuilder();
        text.AppendLine($"# Mod cost sweep: {plan.Name}");
        text.AppendLine();
        text.AppendLine($"Scenario {Path.GetFileName(plan.Scenario)}, {plan.Tier} tier, {plan.Repeats} run{(plan.Repeats == 1 ? "" : "s")} of each mod, "
            + $"{summary.Baselines} of {runs.Count(r => r.Condition == Sweep.Baseline)} baselines counted.");
        text.AppendLine($"Each change is the mod's frame time over its dependency set's (the baseline's when it has none), both against the baseline interpolated "
            + $"between the runs around them. The band is twice the baselines' run-to-run SD (mean {N(summary.NoiseSd[MeanMs], "0.000")} ms, "
            + $"p95 {N(summary.NoiseSd[P95Ms], "0.000")} ms, p99 {N(summary.NoiseSd[P99Ms], "0.000")} ms, GC count {N(summary.NoiseSd[GcCount], "0.00")}), "
            + "scaled by the runs behind each figure; a change inside it is no measurable cost.");
        if (pm)
        {
            text.AppendLine($"PresentMon lined up with {runs.Count(r => r.Measured && r.PresentMon is { Count: > 0 })} of the {runs.Count(r => r.Measured)} runs that counted.");
            foreach (var (r, i) in runs.Select((r, i) => (r, i)).Where(x => x.r.Measured && x.r.PresentMonFailure is not null))
            {
                text.AppendLine($"- PresentMon failed on run {i + 1}, {r.Condition}: {r.PresentMonFailure}.");
            }
        }

        text.AppendLine();

        var header = new List<string> { "Rank", "Mod", "Over", "Runs", "Avg FPS baseline", "Avg FPS mod", "Avg FPS change", "5% low FPS baseline", "5% low FPS mod",
            "5% low FPS change", "Mean ms change", "p95 ms change", "p99 ms change", "GC count change" };
        if (pm) header.AddRange(["PresentMon mean ms change", "PresentMon p95 ms change", "PresentMon 1% low FPS change", "PresentMon GPU busy ms change"]);
        header.Add("Verdict");
        text.AppendLine("| " + string.Join(" | ", header) + " |");
        text.AppendLine("|" + string.Concat(header.Select(_ => " --- |")));

        // A dependency set the sweep added is a reference for its dependents, not a mod: it follows the ranked mods, unranked.
        bool Added(CostRow r) => r.Condition.Name.StartsWith('+');
        var ranked = summary.Rows.Where(r => r.NotMeasured is null && !Added(r)).OrderBy(r => Fps(r.Figures[MeanMs]!).Change)
            .Concat(summary.Rows.Where(r => r.NotMeasured is null && Added(r))).Concat(summary.Rows.Where(r => r.NotMeasured is not null)).ToList();
        int mods = summary.Rows.Count(r => r.NotMeasured is null && !Added(r));
        for (int i = 0; i < ranked.Count; i++)
        {
            var row = ranked[i];
            var cells = new List<string> { i < mods ? (i + 1).ToString(CultureInfo.InvariantCulture) : "-", row.Condition.Name, row.Condition.Over ?? Sweep.Baseline,
                row.Runs.ToString(CultureInfo.InvariantCulture) };
            foreach (var key in new[] { MeanMs, P95Ms })
            {
                if (row.Figures[key] is { } f)
                {
                    var fps = Fps(f);
                    cells.AddRange([N(fps.Baseline, "0.0"), N(fps.Mod, "0.0"), $"{Signed(fps.Change, "0.0")} (band {N(fps.Band, "0.0")})"]);
                }
                else cells.AddRange(["-", "-", "-"]);
            }

            cells.AddRange([Change(row.Figures[MeanMs], "0.00"), Change(row.Figures[P95Ms], "0.00"), Change(row.Figures[P99Ms], "0.00"), Change(row.Figures[GcCount], "0.0")]);
            if (pm) cells.AddRange([Change(row.Figures[PmMeanMs], "0.00"), Change(row.Figures[PmP95Ms], "0.00"), Change(row.Figures[PmLow1Fps], "0.0"), Change(row.Figures[PmGpuBusyMs], "0.00")]);
            cells.Add(row.NotMeasured is null ? Verdict(row.Figures[MeanMs]) : "not measured: " + row.NotMeasured);
            text.AppendLine("| " + string.Join(" | ", cells.Select(c => c.Replace("|", "/"))) + " |");
        }

        var counted = runs.Where(r => r.Measured).ToList();
        var labels = counted.SelectMany(r => r.Records?.Keys ?? []).Distinct().ToList();
        if (labels.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("## Records");
            text.AppendLine();
            text.AppendLine("Each record the scenario read, per condition: the mean over the runs that counted, with the lowest and highest in brackets when "
                + "several read it. \"missing\" marks a record no counted run read, and \"missing in n\" the counted runs that did not read it; a condition with no counted run shows -.");
            text.AppendLine();
            text.AppendLine("| Condition | Runs | " + string.Join(" | ", labels.Select(l => l.ReplaceLineEndings(" ").Replace("|", "/"))) + " |");
            text.AppendLine("| --- | --- |" + string.Concat(labels.Select(_ => " --- |")));
            foreach (var condition in plan.Conditions)
            {
                var own = counted.Where(r => r.Condition == condition.Name).ToList();
                var cells = labels.Select(label =>
                {
                    if (own.Count == 0) return "-";
                    var values = own.Select(r => r.Records?.GetValueOrDefault(label)).OfType<double>().ToList();
                    if (values.Count == 0) return "missing";
                    string cell = N(values.Average(), "0.##") + (values.Count > 1 ? $" ({N(values.Min(), "0.##")} to {N(values.Max(), "0.##")})" : "");
                    return values.Count < own.Count ? $"{cell}, missing in {own.Count - values.Count}" : cell;
                });
                text.AppendLine($"| {condition.Name} | {own.Count} | {string.Join(" | ", cells)} |");
            }
        }

        text.AppendLine();
        text.AppendLine("## Runs");
        text.AppendLine();
        text.AppendLine("| # | Condition | Started (UTC) | Verdict | Counted | Mean ms | p95 ms | p99 ms | GC count | Run folder |");
        text.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |");
        for (int i = 0; i < runs.Count; i++)
        {
            var r = runs[i];
            text.AppendLine($"| {i + 1} | {r.Condition} | {r.StartedUtc:yyyy-MM-dd HH:mm:ss} | {r.Verdict} | {(r.Measured ? "yes" : r.Contaminated ? "no, input touched a window" : "no")} | "
                + $"{(r.Windows.Count > 0 ? N(r.Windows.Average(w => w.MeanMs), "0.000") : "-")} | {(r.Windows.Count > 0 ? N(r.Windows.Average(w => w.P95Ms), "0.000") : "-")} | "
                + $"{(r.Windows.Count > 0 ? N(r.Windows.Average(w => w.P99Ms), "0.000") : "-")} | {(r.Windows.Count > 0 ? N(r.Windows.Average(w => w.GcCount), "0.#") : "-")} | {Path.GetFileName(r.Folder)} |");
        }

        return text.ToString();
    }
}
