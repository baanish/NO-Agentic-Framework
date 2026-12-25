using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace NoAgenticFramework.Shared;

/// <summary>What story.md says about the run itself, besides the trace and the step results.</summary>
public sealed record StoryRun
{
    public string Scenario { get; init; } = "";
    public string Tier { get; init; } = "";
    public string GameBuild { get; init; } = "";
    public string Folder { get; init; } = "";
    public double DurationS { get; init; }
    public double FocusedS { get; init; }

    /// <summary>What the runner did with the game window: "minimized", or "shown" with <c>--show</c>.</summary>
    public string Window { get; init; } = "";

    /// <summary>The mod repo's root, commit and dirty flag ("E:\repo at 1a2b3c4, dirty"), or empty outside a git repo.</summary>
    public string Repo { get; init; } = "";

    /// <summary>One line per plugin under test: name, version, guid and where it was built.</summary>
    public IReadOnlyList<string> Plugins { get; init; } = new List<string>();

    public IReadOnlyList<string> Artifacts { get; init; } = new List<string>();

    /// <summary>Log source and stack-frame prefixes of each plugin under test: every Warning and above from them is told in time order.</summary>
    public IReadOnlyList<(string Source, string[] FramePrefixes)> TestedSources { get; init; } = new List<(string Source, string[] FramePrefixes)>();
    public string[] FrameworkFrames { get; init; } = Verdict.FrameworkPrefixes;

    /// <summary>Errors from everyone else, from LogOutput.log; listed after the header, never judged.</summary>
    public IReadOnlyList<NoiseLine> Noise { get; init; } = new List<NoiseLine>();

    public IReadOnlyList<string> Files { get; init; } = new List<string>();

    /// <summary>"kind    label", padded like a step line, for each scenario step the run stopped before.</summary>
    public IReadOnlyList<string> NotRun { get; init; } = new List<string>();

    /// <summary>How an interactive session ended, told where a scripted run's story gives its verdict.</summary>
    public string Ended { get; init; } = "";

    /// <summary>
    /// What a reader needs before the reason, told right under the title: the player's aircraft lost before a step went wrong
    /// (<see cref="Verdict.PlayerLoss"/>).
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = new List<string>();

    /// <summary>When the Windows session was locked during the run, in wall seconds after launch; empty when it never was.</summary>
    public string Locked { get; init; } = "";

    /// <summary>The run's sim speed and every switch, told under the title so a 4x run reads differently from a 1x one; empty for a session.</summary>
    public string Speed { get; init; } = "";

    /// <summary>In the live tier, every file the run wrote into the install and what its restore put back; empty otherwise.</summary>
    public string Install { get; init; } = "";

    /// <summary>How the game was started, a <see cref="Shared.LaunchedBy"/> word; empty for a run folder from before the runner recorded it.</summary>
    public string LaunchedBy { get; init; } = "";
    public string Units { get; init; } = "";

    /// <summary>The <c>--seed</c> the run was given; null without one.</summary>
    public int? Seed { get; init; }

    /// <summary>How each game ended, with a crash's code named; empty for a run folder from before the runner recorded it.</summary>
    public string Exit { get; init; } = "";

    /// <summary>Extra game arguments in launch order, including the default input source when supplied.</summary>
    public IReadOnlyList<string> GameArgs { get; init; } = new List<string>();
}

/// <summary>
/// How the runner started the game, recorded in run.json, the story and status: frame times differ between the two, since a
/// Steam launch runs Steam's overlay and the player's Steam launch options, so a comparison holds only within one kind.
/// </summary>
public static class LaunchedBy
{
    /// <summary>NuclearOption.exe started by the runner, the default.</summary>
    public const string Direct = "direct";

    /// <summary><c>--steam</c>: started through <c>steam.exe -applaunch</c>.</summary>
    public const string Steam = "steam";
}

/// <summary>
/// Builds story.md (decision 8): a deterministic, time-ordered play-by-play from the trace and the step results. Samples
/// never appear except as the state at a step's decision. The same inputs always give the same text, capped at
/// <see cref="MaxLines"/> lines with a note naming the dropped sim-time range.
/// </summary>
public static class Story
{
    public const int MaxLines = 400;

    /// <summary>Noise lines shown in the story; verdict.json lists every one.</summary>
    public const int MaxNoiseLines = 20;

    /// <summary>
    /// A <c>--potato</c> run's note, in the story, verdict.json and the digest: its graphics were cut (<see cref="Protocol.PotatoFlag"/>), so
    /// its frame times and pictures hold only against other potato runs, while every other value it checks holds against any run.
    /// </summary>
    public const string PotatoNote = "Potato graphics (--potato): shadows, lights, post processing and detail cut. Frame times and pictures compare only with other --potato runs.";

    /// <summary>A <c>--headless</c> run's note, in place of <see cref="PotatoNote"/>: potato graphics with no scene drawn (<see cref="Protocol.HeadlessFlag"/>).</summary>
    public const string HeadlessNote = "Headless (--headless): potato graphics with no scene drawn, and no screenshots or video. Frame times compare only with other --headless runs.";

    /// <summary>A <c>--share</c> run's note: other runs' games may have played beside it, which no part of its own trace can show.</summary>
    public const string ShareNote = "Shared the PC (--share): other runs' games may have played beside this one, so its frame times and speed don't compare with a run that had the PC to itself.";

    /// <summary>The header's launch line, or null for a run folder that recorded no launch kind.</summary>
    public static string? LaunchLine(string launchedBy, IReadOnlyList<string> gameArgs) => launchedBy.Length == 0 ? null
        : (launchedBy == LaunchedBy.Steam ? "Launch: through Steam (steam.exe -applaunch), with Steam's overlay and the player's Steam launch options."
            : "Launch: direct (NuclearOption.exe started by the runner).")
        + (gameArgs.Count > 0 ? " Extra game arguments: " + string.Join(" ", gameArgs) + "." : "");

    /// <summary>
    /// The note that names the methods <c>--seed</c> should have changed and could not in this game build, from the last
    /// mission start's seed event; null when it changed them all.
    /// </summary>
    public static string? StaleSeedNote(IReadOnlyList<TraceRecord> trace) =>
        trace.LastOrDefault(r => r.Kind == RecordKinds.Event && r.Text(RecordFields.Name) == EventNames.Seed)?.Text(EventFields.Missing) is { Length: > 0 } missing
            ? $"--seed is out of date for this game build, so two runs of one seed may split sooner. Methods it could not find or change: {missing.Replace(",", ", ")}." : null;

    /// <summary>A <c>--seed</c> run's header line: the seed and where it was pinned (each mission start's seed event).</summary>
    public static string SeedLine(int seed, IReadOnlyList<TraceRecord> trace)
    {
        var pins = trace.Where(r => r.Kind == RecordKinds.Event && r.Text(RecordFields.Name) == EventNames.Seed).ToList();
        if (pins.Count == 0)
        {
            return $"Seed: {seed} (--seed), never pinned: no mission started.";
        }

        return $"Seed: {seed} (--seed), pinned at t={string.Join(", ", pins.Select(p => Format.Number(p.T)))}, one physics step a frame. A run of the same seed repeats this one until a split point (docs/REFERENCE.md, \"Seeded runs\").";
    }

    /// <summary>A null <paramref name="verdict"/> tells an interactive session, which checks nothing: it says how it ended instead.</summary>
    public static string Build(StoryRun run, Verdict? verdict, IReadOnlyList<StepResult> results, IReadOnlyList<TraceRecord> trace)
    {
        var head = new List<string> { $"# {run.Scenario}: {(verdict is null ? "session" : Verdict.Word(verdict.Outcome))}" };
        head.AddRange(run.Notes.Select(n => "Note: " + n));
        head.Add($"{Format.Number(run.DurationS)} s, tier {run.Tier}, focused {Format.Number(run.FocusedS)} s, window {run.Window}. Game build {run.GameBuild}.");
        head.Add(verdict is null ? $"Ended: {run.Ended}" : $"Reason: {verdict.Reason}");
        if (run.Speed.Length > 0)
        {
            head.Add(run.Speed);
        }

        if (LaunchLine(run.LaunchedBy, run.GameArgs) is { } launch)
        {
            head.Add(launch);
        }

        if (run.Units.Length > 0)
        {
            head.Add($"HUD units: {run.Units}.");
        }

        if (run.Seed is { } seed)
        {
            head.Add(SeedLine(seed, trace));
        }

        if (run.Exit.Length > 0)
        {
            head.Add(run.Exit);
        }

        if (run.Locked.Length > 0)
        {
            head.Add($"Locked: the Windows session was locked during the run ({run.Locked}); a screenshot taken while it was may be blank.");
        }

        if (SamplingLine(trace) is { } sampling)
        {
            head.Add(sampling);
        }

        if (run.Install.Length > 0)
        {
            head.Add("Install: " + run.Install);
        }

        if (run.Repo.Length > 0)
        {
            head.Add("Repo: " + run.Repo);
        }

        head.AddRange(run.Plugins.Select(p => "Plugin under test: " + p));
        head.AddRange(run.Artifacts);
        head.AddRange(NoiseLines(run.Noise, trace));
        head.Add("");

        var body = new List<(double T, string Line)>();
        var told = new Dictionary<string, string>();
        bool gated = false;
        foreach (var r in trace)
        {
            if (r.Kind == RecordKinds.Truth)
            {
                body.AddRange(TruthLines(r, told).Select(line => (r.T, Stamp(r.T) + line)));
                continue;
            }

            // The runner polls ready until the mission is ready, and those polls stay out; a ready after that is a call.
            if (r.Kind == RecordKinds.Command && r.Text(RecordFields.Name) == CommandNames.Ready && !gated)
            {
                gated = r.Fields.TryGetValue(RecordFields.Reply + "." + ReplyFields.Ready, out var ready) && ready is true;
            }
            else if (r.Kind == RecordKinds.Command)
            {
                string reply = r.Fields.TryGetValue(RecordFields.Reply + "." + ReplyFields.Ok, out var ok) && ok is true
                    ? "ok" : "refused: " + r.Text(RecordFields.Reply + "." + ReplyFields.Refused);

                if (r.Fields.TryGetValue(RecordFields.Reply + "." + ReplyFields.RoundsSupplied, out var supplied) && supplied is bool rounds)
                    reply += rounds ? " (rounds supplied)" : " (no rounds supplied)";

                // The runner's quit follows every step, even when a pause froze sim time at the last step's t.
                double t = r.Text(RecordFields.Name) == CommandNames.Quit ? double.MaxValue : r.T;
                string who = r.Text(RecordFields.By) == EventNames.ByHuman ? "owner " : "sent  ";
                body.Add((t, Stamp(t) + $"{who}{(r.Text(RecordFields.Name) + " " + r.Text(RecordFields.Args)).Trim()}: {reply}"));
            }
            else if (r.Kind == RecordKinds.Event)
            {
                string name = r.Text(RecordFields.Name);
                var fields = EventNames.Fields.TryGetValue(name, out var f) ? f : new string[0];
                body.Add((r.T, Stamp(r.T) + $"event {name}{string.Concat(fields.Where(r.Fields.ContainsKey).Select(k => $" {k}={r.Text(k)}"))}"));
            }
        }

        body.AddRange(LogLines(trace, run.TestedSources.Append((Protocol.PluginName, run.FrameworkFrames)).ToList()));

        // A command that went through already has its "sent" line from the trace; a video's results say more, its MP4 above all.
        foreach (var s in results.Where(s => !(StepKinds.IsCommand(s.Kind) && s.Outcome == Outcome.Pass && s.Kind != CommandNames.Video && !s.Contaminated)))
        {
            body.AddRange(ResultLines(s).Select(line => (s.T ?? double.MaxValue, line)));
        }

        body.AddRange(run.NotRun.Select(step => (double.MaxValue, NotRunLine(step))));

        // OrderBy is stable, so lines at the same t keep the order they were added in.
        var lines = body.OrderBy(b => b.T).ToList();
        var tail = new List<string>
        {
            "",
            verdict is null ? $"Session ended: {run.Ended}" : $"{Verdict.Word(verdict.Outcome)}: {verdict.Reason}",
            $"Run folder {run.Folder}: {string.Join(" ", run.Files)}",
        };

        int room = MaxLines - head.Count - tail.Count;
        if (lines.Count > room)
        {
            int keepHead = (room - 1) / 2, keepTail = room - 1 - keepHead;
            var dropped = lines.Skip(keepHead).Take(lines.Count - keepHead - keepTail).ToList();
            string note = $"... dropped {dropped.Count} lines from t={Format.Number(dropped[0].T)} to t={Format.Number(dropped[^1].T)}";
            lines = lines.Take(keepHead).Append((dropped[0].T, note)).Concat(lines.Skip(lines.Count - keepTail)).ToList();
        }

        var sb = new StringBuilder();
        foreach (var line in head.Concat(lines.Select(l => l.Line)).Concat(tail))
        {
            sb.Append(line).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>A step result as the story tells it, which the digest reuses: its line with the values that decided it, then the state at its decision.</summary>
    public static IEnumerable<string> ResultLines(StepResult s)
    {
        string label = s.Label.Length > 0 ? s.Label + ": " : "";
        yield return Stamp(s.T ?? double.MaxValue) + $"{Verdict.Word(s.Outcome)} {s.Kind,-7} {label}{s.Detail}";
        if (s.State.Length > 0)
        {
            yield return "              state: " + s.State;
        }
    }

    /// <summary>A scenario step the run stopped before, from its <see cref="StoryRun.NotRun"/> text.</summary>
    public static string NotRunLine(string step) => Stamp(double.MaxValue) + "NOT RUN " + step;

    /// <summary>
    /// The lines a truth record tells, each labelled truth, when it differs from what the story last told
    /// (<paramref name="told"/>, by key) and when something told before is gone: truth records come ten a second.
    /// </summary>
    static IEnumerable<string> TruthLines(TraceRecord truth, Dictionary<string, string> told)
    {
        var now = new Dictionary<string, string>();
        foreach (var ai in Items(truth, TruthFields.AiList))
        {
            string Text(string field) => ai.TryGetValue(field, out var v) ? Format.Value(v) : "";
            string target = Text(TruthFields.Target), weapon = Text(TruthFields.Weapon);
            now["ai " + Key(ai)] = Text(TruthFields.State) + (target.Length > 0 ? ", target " + target : ", no target") + (weapon.Length > 0 ? ", weapon " + weapon : "")
                + (ai.ContainsKey(TruthFields.PointsReached) ? ", points reached " + Text(TruthFields.PointsReached) : "");
        }

        foreach (var missile in Items(truth, TruthFields.MissileList))
        {
            string Text(string field) => missile.TryGetValue(field, out var v) ? Format.Value(v) : "";
            string owner = Text(TruthFields.Owner), target = Text(TruthFields.Target);
            now["missile " + Key(missile)] = Text(SampleFields.Type) + (owner.Length > 0 ? " from " + owner : "") + (target.Length > 0 ? " at " + target : ", no target")
                + $", {Text(TruthFields.Seeker)} {Text(TruthFields.SeekerMode)}";
        }

        if (truth.Fields.TryGetValue(TruthFields.SeenByEnemyPath, out var seen))
        {
            now[TruthFields.SeenByEnemy] = Format.Value(seen);
        }

        foreach (var (key, text) in now)
        {
            if (!told.TryGetValue(key, out var was) || was != text)
            {
                told[key] = text;
                yield return $"truth {key}: {text}";
            }
        }

        foreach (var gone in told.Keys.Where(k => !now.ContainsKey(k)).ToList())
        {
            told.Remove(gone);
            yield return $"truth {gone}: gone";
        }

        static IEnumerable<IReadOnlyDictionary<string, object>> Items(TraceRecord r, string list) =>
            r.Lists.TryGetValue(list, out var items) ? items : new List<IReadOnlyDictionary<string, object>>();

        static string Key(IReadOnlyDictionary<string, object> item) =>
            item.TryGetValue(SampleFields.Name, out var n) && Format.Value(n) is { Length: > 0 } named ? named : "id " + (item.TryGetValue(SampleFields.Id, out var id) ? Format.Value(id) : "");
    }

    /// <summary>
    /// For a run sampled faster than <see cref="Protocol.TraceHz"/> (<c>"sample_hz"</c>), the rate the plugin took (the header's
    /// <c>hz</c>) and what sampling cost: <c>sample_ms</c>'s median, 95th percentile (nearest rank) and maximum, and the mean
    /// times the rate, the wall milliseconds of game time it took each second. Null at the default rate.
    /// </summary>
    public static string? SamplingLine(IReadOnlyList<TraceRecord> trace)
    {
        var header = trace.FirstOrDefault(r => r.Kind == RecordKinds.Header);
        if (header is null || !header.Fields.TryGetValue(RecordFields.Hz, out var hzValue) || hzValue is not double hz || hz <= Protocol.TraceHz)
        {
            return null;
        }

        var ms = trace.Where(r => r.Kind == RecordKinds.Sample && r.Fields.TryGetValue(SampleFields.SampleMs, out var v) && v is double)
            .Select(r => (double)r.Fields[SampleFields.SampleMs]).OrderBy(v => v).ToList();
        string cost = ms.Count == 0 ? "no samples"
            : $"{ms.Count} samples, sample_ms median {Format.Number(Math.Round(ms[(ms.Count - 1) / 2], 3))}, p95 {Format.Number(Math.Round(ms[(int)Math.Ceiling(0.95 * ms.Count) - 1], 3))},"
            + $" max {Format.Number(Math.Round(ms[^1], 3))}: {Format.Number(Math.Round(ms.Average() * hz, 2))} ms a second";
        return $"Sampling: {Format.Number(hz)} Hz, {cost}.";
    }

    /// <summary>The state snapshot printed at a step's decision: the fields the condition read, then own altitude, heading and speed.</summary>
    public static string StateLine(TraceRecord sample, IEnumerable<string> read) => string.Join(", ",
        read.Concat(new[] { SampleFields.OwnAltMslM, SampleFields.OwnAltAglM, SampleFields.OwnHdgDeg, SampleFields.OwnTasMps, SampleFields.OwnRollDeg, SampleFields.FlyMode })
            .Distinct()
            .Where(sample.Fields.ContainsKey)
            .Select(p => $"{p} {sample.Text(p)}"));

    /// <summary>
    /// The other-mod noise block under the header, at most <see cref="MaxNoiseLines"/> lines, each with its count and the
    /// first sim time the trace saw it ("before the trace" for lines logged while plugins loaded or after the trace closed).
    /// </summary>
    static IEnumerable<string> NoiseLines(IReadOnlyList<NoiseLine> noise, IReadOnlyList<TraceRecord> trace)
    {
        if (noise.Count == 0)
        {
            yield break;
        }

        yield return $"Other-mod noise, not judged: {noise.Sum(n => n.Count)} error lines from {string.Join(", ", noise.Select(n => n.Source).Distinct())}";
        foreach (var n in noise.Take(MaxNoiseLines))
        {
            // By level and text: a Unity exception is listed under the mod it came from, but traced under "Unity Log".
            var seen = trace.FirstOrDefault(r => r.Kind == RecordKinds.Log && r.Text(RecordFields.Level) == n.Level
                && Verdict.Headline(r.Text(RecordFields.Text)) == n.Text);
            yield return $"  {n.Count}x {n.Level} {n.Source}: {n.Text} ({(seen is null ? "not in the trace" : "first at t=" + Format.Number(seen.T))})";
        }

        if (noise.Count > MaxNoiseLines)
        {
            yield return $"  ... {noise.Count - MaxNoiseLines} more distinct lines in verdict.json";
        }
    }

    /// <summary>
    /// Warning and above from the plugins under test and the framework, their Unity exceptions included (by stack frame, as
    /// the log check judges them), first line with text only, in time order. A repeated line is shown once, at its first time, with
    /// its count. Everyone else's errors are the noise block.
    /// </summary>
    static IEnumerable<(double T, string Line)> LogLines(IReadOnlyList<TraceRecord> trace, IReadOnlyList<(string Source, string[] FramePrefixes)> tested) => trace
        .Where(r => r.Kind == RecordKinds.Log && r.Text(RecordFields.Level) is "Fatal" or "Error" or "Warning")
        .Select(r => (Record: r, Owner: tested.FirstOrDefault(p => Verdict.IsFrom(r.Text(RecordFields.Source), r.Text(RecordFields.Text), p.Source, p.FramePrefixes)).Source))
        .Where(l => l.Owner is not null)
        .GroupBy(l => $"log   {l.Record.Text(RecordFields.Level)} {l.Owner}: {Verdict.Headline(l.Record.Text(RecordFields.Text))}", l => l.Record)
        .Select(g => (g.First().T, Stamp(g.First().T) + (g.Sum(r => r.Occurrences) is var n and > 1 ? $"{g.Key} (x{n})" : g.Key)));

    static string Stamp(double t) => t == double.MaxValue ? "end     " : ("t=" + Format.Number(t) + " ").PadRight(8);
}
