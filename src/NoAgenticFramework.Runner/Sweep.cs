using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// One condition a sweep runs: its name, its plugins entries (its dependencies' first), the aircraft the player flies (null keeps
/// the scenario's), and the condition its cost is taken over: the one loading exactly its dependency set, or null for the
/// baseline itself and for a mod with no dependencies, whose cost is taken over the baseline.
/// </summary>
public sealed record SweepCondition(string Name, IReadOnlyList<string> Plugins, string? Aircraft, string? Over);

/// <summary>
/// A sweep file (<c>&lt;name&gt;.sweep.jsonc</c>): the scenario every condition runs, the tier each run's profile is built in, how
/// many runs each condition gets, how many condition runs go between two baselines, and the conditions, baseline first.
/// </summary>
public sealed record SweepPlan(string Name, string Scenario, string Tier, int Repeats, int BaselineEvery, IReadOnlyList<SweepCondition> Conditions);

/// <summary>
/// A perf window of one run: the sampler's frame count, mean, 95th and 99th percentiles, the garbage collections in it, and its
/// wall-clock bounds in the trace (<c>rt</c>).
/// </summary>
public sealed record SweepWindow(string Label, int Frames, double MeanMs, double P95Ms, double P99Ms, double GcCount, double StartRt, double EndRt);

/// <summary>PresentMon's frames inside one perf window: their count, mean and 95th percentile frame time, 1% low FPS and mean GPU busy time.</summary>
public sealed record PresentMonWindow(int Frames, double MeanMs, double P95Ms, double Low1Fps, double? GpuBusyMs);

/// <summary>
/// One run of a sweep as <c>sweep.json</c> lists it: the condition, when the run started, its run folder, its verdict and
/// reason, whether a person's input touched a perf window, the perf windows, PresentMon's figures for them when it ran,
/// with the root mean square of the per-window frame count mismatch its alignment left, and the scenario's records by label: a
/// reading of something other than a number, such as a perf window's figures, is left out, then the first of a repeated label is
/// kept, null when it read nothing.
/// </summary>
public sealed record SweepRun(string Condition, DateTime StartedUtc, string Folder, string Verdict, string Reason, bool Contaminated,
    IReadOnlyList<SweepWindow> Windows, IReadOnlyList<PresentMonWindow>? PresentMon = null, double? PresentMonCountRms = null, int NotRun = 0,
    string? PresentMonFailure = null, IReadOnlyDictionary<string, double?>? Records = null, bool Interrupted = false)
{
    /// <summary>
    /// A run counts when every step ran and it ended PASS, FAIL or MEASURED (a FAIL from another mod's log line still measured its
    /// frames), it has a perf window, and no person's input touched one.
    /// </summary>
    public bool Measured => Verdict != NoAgenticFramework.Shared.Verdict.Word(Outcome.Inconclusive) && NotRun == 0 && !Interrupted && Windows.Count > 0 && !Contaminated;
}

public static class Sweep
{
    public const string Extension = ".sweep.jsonc";
    public const string Baseline = "baseline";
    public const string DefaultScenario = "war";
    public const int DefaultBaselineEvery = 3;

    /// <summary>
    /// A file of this name in the sweep's folder ends the sweep before its next run: a runner with no console can't send Ctrl+C,
    /// and Ctrl+C also ends the run in progress as INCONCLUSIVE.
    /// </summary>
    public const string StopFile = "stop";

    static readonly string[] Fields = { "scenario", "tier", "repeats", "baseline_every", "mods" };
    static readonly string[] ModFields = { "name", "plugins", "deps", "aircraft" };
    static readonly string[] Tiers = { Profile.Clean, Profile.Mirror };
    static readonly Regex ModName = new("^[A-Za-z0-9._@-]+$");

    public static SweepPlan Load(string path, string templatesDir)
    {
        string full = Path.GetFullPath(path);
        string name = Path.GetFileName(full);
        return Parse(File.ReadAllText(full), Path.GetDirectoryName(full)!,
            name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? name[..^Extension.Length] : Path.GetFileNameWithoutExtension(name), templatesDir);
    }

    /// <summary>
    /// Reads a sweep file. A bare scenario name is a template (<c>templates/&lt;name&gt;.scenario.jsonc</c>, <c>war</c> unless
    /// named); anything else is a path from the sweep file's folder, as a folder plugins entry and a content file are. Each
    /// mod's dependencies load with it, theirs too, and its cost is taken over the condition that loads exactly that set: a
    /// listed mod with no aircraft of its own when one matches, else a condition the sweep adds for the set, named for its mods
    /// each after a +, a character no mod name holds.
    /// </summary>
    public static SweepPlan Parse(string json, string baseDir, string name, string templatesDir)
    {
        var errors = new List<string>();
        JsonElement root;
        try
        {
            root = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }).RootElement;
        }
        catch (JsonException e)
        {
            throw new ScenarioException(new[] { "not valid JSONC: " + e.Message });
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new ScenarioException(new[] { "the sweep must be one JSON object" });
        }

        errors.AddRange(root.EnumerateObject().Where(p => !Fields.Contains(p.Name)).Select(p => $"{p.Name}: not a sweep field (valid: {string.Join(", ", Fields)})"));
        string scenario = Text(root, "scenario", errors) ?? DefaultScenario;
        scenario = scenario.IndexOfAny(['/', '\\', '.']) < 0 ? Path.Combine(templatesDir, scenario + ScenarioFile.Extension) : Path.GetFullPath(scenario, baseDir);
        string tier = Text(root, "tier", errors) ?? Profile.Clean;
        if (!Tiers.Contains(tier))
        {
            errors.Add($"tier: \"{tier}\" is not one a sweep builds each run's profile in (valid: {string.Join(", ", Tiers)}); live would write the install");
        }

        int repeats = Count(root, "repeats", 1, errors), every = Count(root, "baseline_every", DefaultBaselineEvery, errors);
        var mods = new List<(string Name, List<string> Plugins, List<string> Deps, string? Aircraft)>();
        if (!root.TryGetProperty("mods", out var modsJson) || modsJson.ValueKind != JsonValueKind.Array || modsJson.GetArrayLength() == 0)
        {
            errors.Add("mods: a list of { \"name\", \"plugins\", \"deps\", \"aircraft\" }, at least one");
        }
        else
        {
            int i = 0;
            foreach (var mod in modsJson.EnumerateArray())
            {
                string at = $"mods[{i++}]";
                if (mod.ValueKind != JsonValueKind.Object)
                {
                    errors.Add($"{at}: an object with name and plugins");
                    continue;
                }

                errors.AddRange(mod.EnumerateObject().Where(p => !ModFields.Contains(p.Name)).Select(p => $"{at}.{p.Name}: not a mod field (valid: {string.Join(", ", ModFields)})"));
                string? modName = Text(mod, "name", errors, at);
                if (modName is null || !ModName.IsMatch(modName) || modName == Baseline || mods.Any(m => m.Name == modName))
                {
                    errors.Add($"{at}.name: a unique name of letters, digits and . _ @ -, not \"{Baseline}\" (+ names a dependency set the sweep adds)");
                    continue;
                }

                var plugins = Strings(mod, "plugins", at, errors).Select(p => Absolute(p, baseDir)).ToList();
                if (plugins.Count == 0)
                {
                    errors.Add($"{at}.plugins: at least one plugins entry, in the forms a scenario's plugins takes");
                }

                mods.Add((modName, plugins, Strings(mod, "deps", at, errors), Text(mod, "aircraft", errors, at)));
            }
        }

        errors.AddRange(mods.SelectMany(m => m.Deps.Where(d => !mods.Any(o => o.Name == d)).Select(d => $"mods.{m.Name}.deps: \"{d}\" is not a mod in this sweep")));
        if (errors.Count > 0)
        {
            throw new ScenarioException(errors);
        }

        // A dependency set: every mod the deps reach, in the order the sweep lists them.
        var byName = mods.ToDictionary(m => m.Name);
        List<string> Closure(IEnumerable<string> deps)
        {
            var seen = new HashSet<string>();
            var stack = new Stack<string>(deps);
            while (stack.TryPop(out var dep))
            {
                if (seen.Add(dep)) byName[dep].Deps.ForEach(stack.Push);
            }

            return mods.Select(m => m.Name).Where(seen.Contains).ToList();
        }

        errors.AddRange(mods.Where(m => Closure(m.Deps).Contains(m.Name)).Select(m => $"mods.{m.Name}.deps: it depends on itself through its dependencies"));
        if (errors.Count > 0)
        {
            throw new ScenarioException(errors);
        }

        List<string> Plugins(IEnumerable<string> set) => set.SelectMany(m => byName[m].Plugins).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var conditions = new List<SweepCondition> { new(Baseline, [], null, null) };
        var added = new List<SweepCondition>();
        foreach (var mod in mods)
        {
            var deps = Closure(mod.Deps);
            string? over = null;
            if (deps.Count > 0)
            {
                var plugins = Plugins(deps);
                over = mods.Where(m => m.Aircraft is null).Select(m => m.Name)
                    .FirstOrDefault(m => Plugins(Closure([m]).Append(m)).ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(plugins)) ?? "+" + string.Join("+", deps);
                if (!mods.Any(m => m.Name == over) && !added.Any(c => c.Name == over))
                {
                    added.Add(new SweepCondition(over, plugins, null, null));
                }
            }

            conditions.Add(new SweepCondition(mod.Name, Plugins(deps.Append(mod.Name)), mod.Aircraft, over));
        }

        return new SweepPlan(name, scenario, tier, repeats, every, [.. conditions, .. added]);
    }

    /// <summary>
    /// The order the runs go in: a baseline, then each round of the conditions with a baseline after every
    /// <see cref="SweepPlan.BaselineEvery"/> condition runs, ending on a baseline, so every condition run sits between the two
    /// baselines its interpolation reads.
    /// </summary>
    public static List<string> Order(SweepPlan plan)
    {
        var order = new List<string> { Baseline };
        var runs = Enumerable.Repeat(plan.Conditions.Skip(1).Select(c => c.Name), plan.Repeats).SelectMany(c => c).ToList();
        for (int i = 0; i < runs.Count; i++)
        {
            order.Add(runs[i]);
            if ((i + 1) % plan.BaselineEvery == 0 || i == runs.Count - 1) order.Add(Baseline);
        }

        return order;
    }

    /// <summary>Why the sweep in <paramref name="folder"/> ends before its run <paramref name="next"/> of <paramref name="count"/>, or null while it goes on.</summary>
    public static string? Stopped(string folder, int next, int count) =>
        File.Exists(Path.Combine(folder, StopFile)) ? $"Stopped before run {next} of {count}: the sweep folder holds a {StopFile} file." : null;

    /// <summary>
    /// The plan's scenario for one condition: the sweep's tier and the condition's plugins and aircraft set in the scenario's
    /// header, then read and linted as a run reads it, the scenario's own relative paths against its own folder. A condition's
    /// aircraft also replaces the header's aircraft in each own.type require that named it while the player flies the mission's
    /// starting aircraft: from the start and after a restart, never after a hangar step that presses Fly, which flies its own; a custom check's
    /// args are its own.
    /// </summary>
    public static Scenario Scenario(SweepPlan plan, SweepCondition condition, string templatesDir, string? gameDir)
    {
        JsonObject header;
        try
        {
            header = JsonNode.Parse(File.ReadAllText(plan.Scenario), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                ?? throw new ScenarioException(new[] { $"{plan.Scenario}: the scenario must be one JSON object" });
        }
        catch (JsonException e)
        {
            throw new ScenarioException(new[] { $"{plan.Scenario}: not valid JSONC: {e.Message}" });
        }

        header["mods"] = plan.Tier;
        header["plugins"] = new JsonArray(condition.Plugins.Select(p => (JsonNode?)p).ToArray());
        if (condition.Aircraft is not null)
        {
            string? original = (header["aircraft"] as JsonValue)?.TryGetValue<string>(out var a) == true ? a : null;
            header["aircraft"] = condition.Aircraft;
            bool starting = true;
            foreach (var step in (header["steps"] as JsonArray ?? []).OfType<JsonObject>())
            {
                starting = step.ContainsKey(CommandNames.Restart)
                    || starting && (step[CommandNames.Hangar] as JsonObject)?.ContainsKey(CommandArgs.FlyNow) != true;
                if (starting) Retype(step["require"], original, condition.Aircraft);
            }
        }

        string scenarioName = Path.GetFileName(plan.Scenario);
        scenarioName = scenarioName.EndsWith(ScenarioFile.Extension, StringComparison.OrdinalIgnoreCase) ? scenarioName[..^ScenarioFile.Extension.Length] : Path.GetFileNameWithoutExtension(scenarioName);
        var scenario = ScenarioFile.Parse(header.ToJsonString(), Path.GetDirectoryName(plan.Scenario)!, $"{scenarioName}_{condition.Name}", templatesDir, gameDir: gameDir);
        if (!scenario.Steps.Any(s => s.Kind == StepKinds.Slices)
            && !scenario.Steps.SkipWhile(s => s.Kind != CommandNames.Perf).Skip(1).Any(s => s.Kind == CommandNames.Perf && s.Args.Any(a => a.StartsWith(CommandArgs.Label + "=", StringComparison.Ordinal))))
        {
            throw new ScenarioException(new[] { $"{plan.Scenario}: no labelled perf step after another perf step, and no slices step, so no run would measure a frame" });
        }

        // Mirror loads every enabled plugin in each run, the baseline's included, and swaps a build in for an enabled copy of the
        // same plugin GUID or content addon (Profile.Build), so an entry the install already enables, or a new version of one,
        // would read as the difference between two copies of the mod instead of its cost.
        string enabled = Path.Combine(gameDir ?? "", "BepInEx", "plugins");
        if (plan.Tier != Profile.Mirror || gameDir is null || !Directory.Exists(enabled))
        {
            return scenario;
        }

        var guids = Profile.Declared(enabled).Select(id => id.Guid).ToHashSet(StringComparer.Ordinal);
        var addons = Directory.GetFiles(enabled, "*", SearchOption.AllDirectories).Select(Profile.AddonName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return scenario.Plugins.FirstOrDefault(p => (p.Location + Path.DirectorySeparatorChar).StartsWith(enabled + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || (p.IsContent ? addons.Contains(Profile.AddonName(p.Location)) : Profile.Declared(p.Location).Any(id => guids.Contains(id.Guid)))) is { } mirrored
            ? throw new ScenarioException(new[] { $"{condition.Name}: {mirrored.Source} is, or replaces, a plugin the install enables, and mirror loads that one in every run, the baseline's too; sweep it in clean" })
            : scenario;
    }

    /// <summary>
    /// A finished run as the sweep records it: every <c>frames</c> event in its trace is a perf window that starts at the perf
    /// command before it (<see cref="MeasurementWindows.Frames"/>), and PresentMon's CSV, when it ran, is lined up with them.
    /// </summary>
    public static SweepRun Read(string condition, DateTime startedUtc, string folder, Verdict verdict, string? presentMonCsv, string? recorder = null)
    {
        var trace = new TraceFile(Path.Combine(folder, Protocol.TraceFileName));
        trace.ReadNew();
        var records = trace.Records;
        var windows = new List<SweepWindow>();
        bool contaminated = false;
        for (int i = 0; i < records.Count; i++)
        {
            if (records[i].Kind != RecordKinds.Event || records[i].Text(RecordFields.Name) != EventNames.Frames) continue;
            var start = records.Take(i).LastOrDefault(r => r.Kind == RecordKinds.Command && r.Text(RecordFields.Name) == CommandNames.Perf);
            contaminated |= MeasurementWindows.Frames(records, records[i]).Contaminated;
            windows.Add(new SweepWindow(records[i].Text(RecordFields.Label), (int)Number(records[i], EventFields.Frames), Number(records[i], EventFields.MeanMs),
                Number(records[i], EventFields.P95Ms), Number(records[i], EventFields.P99Ms), Number(records[i], EventFields.GcCount), start is null ? double.NaN : Number(start, RecordFields.WallTime), Number(records[i], RecordFields.WallTime)));
        }

        var summary = Digest.Read(folder);
        var run = new SweepRun(condition, startedUtc, folder, Verdict.Word(verdict.Outcome), verdict.Reason, contaminated, windows,
            Interrupted: verdict.GameCrashed || summary?.Steps.Any(s => StepKinds.IsScenarioStep(s.Kind) && s.Outcome == Outcome.Inconclusive) == true,
            NotRun: summary?.NotRun.Count ?? 0, Records: summary?.Records.Where(r => r.Value is null or JsonElement { ValueKind: JsonValueKind.Number or JsonValueKind.Null })
                .GroupBy(r => r.Label).Select(g => g.First()).ToDictionary(r => r.Label, r => r.Value is JsonElement { ValueKind: JsonValueKind.Number } n ? n.GetDouble() : (double?)null));
        if (presentMonCsv is null)
        {
            return run;
        }

        List<(double T, double FrameMs, double? GpuBusyMs)> frames = [];
        string? header = null, failure = null, applications = null;
        try
        {
            if (File.Exists(presentMonCsv))
            {
                int? pid = null;
                try
                {
                    string record = Path.Combine(folder, Runs.Record);
                    pid = File.Exists(record) && (JsonNode.Parse(File.ReadAllText(record)) as JsonObject)?["pid"] is JsonValue v && v.TryGetValue<int>(out var p) ? p : null;
                }
                catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
                {
                }

                header = File.ReadLines(presentMonCsv).FirstOrDefault();
                frames = PresentMon.Read(presentMonCsv, pid);
                applications = frames.Count == 0 ? PresentMon.Applications(presentMonCsv) : null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            failure = "the capture could not be read: " + e.Message;
        }

        var (pm, rms) = PresentMon.Align(frames, windows);
        failure ??= !File.Exists(presentMonCsv) ? "PresentMon wrote no capture"
            : frames.Count == 0 ? header?.Split(',') switch
            {
                null => "the capture is empty",
                var columns when new[] { "Application", "CPUStartTime", "FrameTime" }.All(columns.Contains) => $"the capture holds no usable {PresentMon.Process} frames (by application: {applications})",
                _ => "the capture lacks Application, CPUStartTime or FrameTime",
            }
            : pm.Count > 0 ? null
            : rms is null ? "the run has no perf window to line the capture up with"
            : FormattableString.Invariant($"its frame counts gave no single offset onto the perf windows (closest count RMS {rms:0.0})");
        return run with { PresentMon = pm, PresentMonCountRms = rms, PresentMonFailure = recorder is null ? failure
            : failure is not null ? $"{failure} ({recorder})" : recorder == PresentMon.ExitNote(0) ? null : $"the capture lined up, but {recorder}" };
    }

    static void Retype(JsonNode? node, string? from, string to)
    {
        if (node is not JsonObject o) return;
        if ((o["path"] as JsonValue)?.TryGetValue<string>(out var path) == true && path == "own.type"
            && (o["eq"] as JsonValue)?.TryGetValue<string>(out var eq) == true && eq == from)
        {
            o["eq"] = to;
        }

        foreach (var part in new[] { o["all"], o["any"] }.OfType<JsonArray>().SelectMany(a => a)) Retype(part, from, to);
        Retype(o["not"], from, to);
    }

    static double Number(TraceRecord record, string field) => record.Fields.TryGetValue(field, out var v) && v is double d ? d : double.NaN;

    /// <summary>A plugins entry from the sweep file made absolute against its folder; an <c>installed:</c> entry names the install's own.</summary>
    static string Absolute(string entry, string baseDir)
    {
        const string content = "content:", host = " host=";
        if (entry.StartsWith("installed:", StringComparison.Ordinal)) return entry;
        if (!entry.StartsWith(content, StringComparison.Ordinal)) return Path.GetFullPath(entry, baseDir);
        int at = entry.IndexOf(host, StringComparison.Ordinal);
        return at < 0 ? entry : content + Path.GetFullPath(entry[content.Length..at], baseDir) + entry[at..];
    }

    static string? Text(JsonElement e, string field, List<string> errors, string at = "")
    {
        if (!e.TryGetProperty(field, out var v)) return null;
        if (v.ValueKind == JsonValueKind.String && v.GetString()!.Trim().Length > 0) return v.GetString();
        errors.Add($"{(at.Length > 0 ? at + "." : "")}{field}: a nonempty string");
        return null;
    }

    static List<string> Strings(JsonElement e, string field, string at, List<string> errors)
    {
        if (!e.TryGetProperty(field, out var v)) return [];
        if (v.ValueKind == JsonValueKind.Array && v.EnumerateArray().All(x => x.ValueKind == JsonValueKind.String)) return v.EnumerateArray().Select(x => x.GetString()!).ToList();
        errors.Add($"{at}.{field}: a list of strings");
        return [];
    }

    static int Count(JsonElement e, string field, int fallback, List<string> errors)
    {
        if (!e.TryGetProperty(field, out var v)) return fallback;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) && n >= 1) return n;
        errors.Add($"{field}: a whole number from 1");
        return fallback;
    }
}

/// <summary>
/// PresentMon's CSV lined up with a run's perf windows. Its clock (<c>CPUStartTime</c>, ms from its own start) and the trace's
/// (<c>rt</c>, the runner's seconds) differ by an offset nothing records, so the offset is the one, in 10 ms steps over the 30 s
/// from 2 s before PresentMon's first frame, at which each window holds the frame count the game's own sampler gave it. A
/// capture where some window misses its count by more than 1% even there (cut short, or of another process) gives no figures.
/// </summary>
public static class PresentMon
{
    public const string Process = "NuclearOption.exe";

    /// <summary>What a run's PresentMon note says of the recorder's exit; a clean exit after a capture that lines up is no failure.</summary>
    public static string ExitNote(int code) => $"PresentMon exit code {code}";

    /// <summary>
    /// The game's frames in a capture of every process. With the run's game PID and a ProcessID column, the rows of that PID named
    /// <see cref="Process"/> or <c>&lt;unknown&gt;</c>, since an unelevated PresentMon can name the game so; without them, the
    /// rows named <see cref="Process"/>.
    /// </summary>
    public static List<(double T, double FrameMs, double? GpuBusyMs)> Read(string csv, int? pid = null)
    {
        var lines = File.ReadLines(csv).ToList();
        var header = lines.FirstOrDefault()?.Split(',') ?? [];
        int app = Array.IndexOf(header, "Application"), start = Array.IndexOf(header, "CPUStartTime"), frame = Array.IndexOf(header, "FrameTime"), gpu = Array.IndexOf(header, "GPUBusy");
        int id = Array.IndexOf(header, "ProcessID");
        string? game = pid?.ToString(CultureInfo.InvariantCulture);
        var frames = new List<(double, double, double?)>();
        if (app < 0 || start < 0 || frame < 0)
        {
            return frames;
        }

        foreach (var cells in lines.Skip(1).Select(l => l.Split(',')))
        {
            if (cells.Length < header.Length) continue;
            bool ours = game is not null && id >= 0 ? cells[id] == game && cells[app] is Process or "<unknown>" : cells[app] == Process;
            if (!ours
                || !double.TryParse(cells[start], NumberStyles.Float, CultureInfo.InvariantCulture, out double t)
                || !double.TryParse(cells[frame], NumberStyles.Float, CultureInfo.InvariantCulture, out double ms)) continue;
            frames.Add((t / 1000, ms, gpu >= 0 && double.TryParse(cells[gpu], NumberStyles.Float, CultureInfo.InvariantCulture, out double busy) ? busy : null));
        }

        return frames;
    }

    /// <summary>The capture's rows by application, the five most first, for a capture that held none of the game's frames.</summary>
    public static string Applications(string csv)
    {
        var lines = File.ReadLines(csv).Select(l => l.Split(',')).ToList();
        int app = lines.Count > 0 ? Array.IndexOf(lines[0], "Application") : -1;
        var counts = lines.Skip(1).Where(c => app >= 0 && c.Length > app).GroupBy(c => c[app]).OrderByDescending(g => g.Count()).Take(5).Select(g => $"{g.Key}={g.Count()}").ToList();
        return counts.Count > 0 ? string.Join(", ", counts) : "no rows";
    }

    public static (List<PresentMonWindow> Windows, double? CountRms) Align(IReadOnlyList<(double T, double FrameMs, double? GpuBusyMs)> frames, IReadOnlyList<SweepWindow> windows)
    {
        if (frames.Count == 0 || windows.Count == 0 || windows.Any(w => double.IsNaN(w.StartRt)))
        {
            return ([], null);
        }


        var t = frames.Select(f => f.T).ToArray();
        (int, int) Segment(SweepWindow w, double c) => (LowerBound(t, w.StartRt + c), LowerBound(t, w.EndRt + c));
        double bestErr = double.MaxValue, anyErr = double.MaxValue;
        int bestK = 0, lastBestK = 0;
        for (int k = 0; k < 3000; k++)
        {
            double c = t[0] - 2.0 + k * 0.01, err = 0;
            bool within = true;
            foreach (var w in windows)
            {
                var (a, b) = Segment(w, c);
                err += Math.Pow(b - a - w.Frames, 2);
                within &= b > a && Math.Abs(b - a - w.Frames) <= 0.01 * w.Frames;
            }

            anyErr = Math.Min(anyErr, err);
            if (!within) continue;

            if (err < bestErr) (bestErr, bestK, lastBestK) = (err, k, k);
            else if (err == bestErr) lastBestK = k;
        }

        // Offsets over half a second apart that fit equally well mean the frame counts don't fix the clock offset (one window at a
        // steady frame rate), so the capture gives no figures rather than frames from the wrong time.
        double bestC = t[0] - 2.0 + bestK * 0.01;
        if (bestErr == double.MaxValue)
        {
            return ([], Math.Sqrt(anyErr / windows.Count));
        }

        if (lastBestK - bestK > 50)
        {
            return ([], Math.Sqrt(bestErr / windows.Count));
        }

        var result = new List<PresentMonWindow>();
        foreach (var w in windows)
        {
            var (a, b) = Segment(w, bestC);
            var segment = frames.Skip(a).Take(b - a).ToList();
            var sorted = segment.Select(f => f.FrameMs).Order().ToList();
            var busy = segment.Select(f => f.GpuBusyMs).OfType<double>().ToList();
            result.Add(new PresentMonWindow(segment.Count, segment.Average(f => f.FrameMs), sorted[(int)(0.95 * (sorted.Count - 1))],
                1000 / sorted[(int)(0.99 * (sorted.Count - 1))], busy.Count > 0 ? busy.Average() : null));
        }

        return (result, Math.Sqrt(bestErr / windows.Count));
    }

    /// <summary>The first index whose time is at or after <paramref name="x"/>.</summary>
    static int LowerBound(double[] t, double x)
    {
        int lo = 0, hi = t.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (t[mid] < x) lo = mid + 1; else hi = mid;
        }

        return lo;
    }
}
