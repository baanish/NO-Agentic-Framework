using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// A scenario line of a queue file: its line number as the file stands, the path as written, which occurrence of that same path
/// it is (1 for the first), its run flags, and why the line is refused (null when it is not). A line is identified by its path and
/// occurrence alone, so a scenario listed twice runs twice, a line inserted above shifts no run onto another, and a line whose
/// flags change is still the line that ran. A line that cannot be read is identified by its whole text.
/// </summary>
public sealed record QueueLine(int Number, string Text, int Occurrence, IReadOnlyList<string> Flags, string? Error = null);

/// <summary>One run of a queue as <c>queue.json</c> lists it: the line as it stood when the run started, its run folder ("" when the run was refused before launch), its verdict and reason, and how long it took.</summary>
public sealed record QueueRun(int Line, string Text, int Occurrence, string Folder, string Verdict, string Reason, DateTime StartedUtc, double Seconds)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RefusedFolder { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int FailureDetailOffset { get; init; }
}

/// <summary>
/// <c>no-agentic queue &lt;file&gt;</c>: ordinary runs one after another, the queue file read again before each, so a line appended
/// while the queue runs is run too. Its folder keeps each finished line's run, so a queue started again skips those lines.
/// </summary>
public static class RunQueue
{
    const int ReasonLimit = 500;
    /// <summary>A file of this name in the queue's folder ends the queue before its next run, as <see cref="Sweep.StopFile"/> ends a sweep.</summary>
    public const string StopFile = Sweep.StopFile;

    public const string StateFile = "queue.json";
    public const string SummaryFile = "summary.md";
    internal const string OutputFile = "output.log";

    sealed record State(string File, List<QueueRun> Runs, string[]? IncompleteRestores = null);

    /// <summary>The queue's folder: one per queue file name under <c>.agentic/queues/</c>, beside the run root, so a restarted queue finds its state.</summary>
    public static string Folder(string cwd, string file) => Path.Combine(cwd, ".agentic", "queues", Path.GetFileName(file));

    /// <summary>
    /// The run flags a queue line may carry after its path: those that change how one run plays. The queue's display and output
    /// flags and stop conditions hold for the whole queue.
    /// </summary>
    public static readonly string[] LineFlags = ["speed", "realtime", "uncapped", "steam", "no-rawinput", "game-arg", "activate", "no-activate", "sound", "potato", "headless", "seed"];

    /// <summary>Line flags that set one thing between them: a line giving any of a group replaces the queue's flags of that group.</summary>
    static readonly string[][] FlagGroups = [["speed", "realtime"], ["potato", "headless"], ["activate", "no-activate"], ["no-rawinput"], ["game-arg"], ["uncapped"], ["steam"], ["sound"], ["seed"]];

    /// <summary>
    /// The scenario lines of a queue file: every line but blank ones and those starting with #, each a scenario path and then its
    /// run flags, split at spaces with a double-quoted path or value kept whole, as a shell passes the CLI its arguments.
    /// </summary>
    public static List<QueueLine> Lines(string text)
    {
        var lines = new List<QueueLine>();
        string[] raw = text.Split('\n');
        for (int i = 0; i < raw.Length; i++)
        {
            string line = raw[i].Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var (tokens, error) = Split(line);
            bool pathFirst = tokens[0].Length > 0 && !tokens[0].StartsWith("--");
            string path = error is null && pathFirst ? tokens[0] : line;
            error ??= pathFirst ? FlagError(tokens.Skip(1).ToArray()) : "a queue line starts with its scenario path, then the run's flags";
            lines.Add(new QueueLine(i + 1, path, lines.Count(l => l.Text == path) + 1, error is null ? tokens.Skip(1).ToList() : [], error));
        }

        return lines;
    }

    internal static bool IsQueuePath(string path) => path.EndsWith(".queue", StringComparison.OrdinalIgnoreCase);

    internal static string ScenarioPath(string file, QueueLine line) => Path.GetFullPath(line.Text, Path.GetDirectoryName(file)!);

    internal static List<string> LintErrors(string path, string templatesDir, string? gameDir)
    {
        string file;
        List<QueueLine> lines;
        try
        {
            file = Path.GetFullPath(path);
            lines = Lines(File.ReadAllText(file));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return [e.Message];
        }

        if (lines.Count == 0) return ["the queue file lists no scenario"];

        var errors = new List<string>();
        foreach (var line in lines)
        {
            if (line.Error is { } error)
            {
                errors.Add($"line {line.Number}: {error}");
                continue;
            }

            string at = $"line {line.Number} ({line.Text})";
            string[] args = ["run", .. line.Flags];
            var speedFlag = SpeedPlan.ParseFlag(args).Flag;
            Scenario scenario;
            try
            {
                scenario = ScenarioFile.Load(ScenarioPath(file, line), templatesDir, gameDir: gameDir, speedFlag: speedFlag);
                foreach (string warning in MissionLint.Warnings(scenario)) Console.WriteLine($"warning: {at}: {warning}");
            }
            catch (ScenarioException e)
            {
                errors.AddRange(e.Errors.Select(error => $"{at}: {error}"));
                continue;
            }
            catch (Exception e)
            {
                errors.Add($"{at}: could not lint the scenario: {e.Message}");
                continue;
            }

            bool group = scenario.Peers.Count > 0;
            var speed = SpeedPlan.Choose(scenario, speedFlag);
            string? refusal = ScenarioFile.HeadlessRefusal(scenario, CliArguments.Has(args, "headless"))
                ?? GroupRun.SteamRefusal(group, CliArguments.Has(args, "steam"))
                ?? GroupRun.SpeedRefusal(group, speed)
                ?? ScenarioFile.SeedRefusal(scenario, CliArguments.Seed(args), CliArguments.Has(args, "uncapped"), online: false);
            if (refusal is not null) errors.Add($"{at}: {refusal}");
        }

        return errors;
    }

    static (List<string> Tokens, string? Error) Split(string line)
    {
        var tokens = new List<string>();
        var token = new StringBuilder();
        bool quoted = false, started = false;
        foreach (char c in line)
        {
            if (c == '"')
            {
                quoted = !quoted;
                started = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (started) tokens.Add(token.ToString());
                token.Clear();
                started = false;
            }
            else
            {
                token.Append(c);
                started = true;
            }
        }

        if (started) tokens.Add(token.ToString());
        return quoted ? (tokens, "a double quote is not closed") : (tokens, null);
    }

    /// <summary>Why a line's flags are refused, null when they are not: only <see cref="LineFlags"/>, each once (<c>--game-arg</c> as often as needed), with valid values.</summary>
    static string? FlagError(string[] flags)
    {
        string valid = "a queue line takes " + string.Join(", ", LineFlags.Select(f => "--" + f));
        var seen = new HashSet<string>();
        for (int i = 0; i < flags.Length; i++)
        {
            if (!flags[i].StartsWith("--")) return $"'{flags[i]}' is not a flag; a path that holds spaces goes in double quotes";
            string flag = flags[i][2..];
            if (!LineFlags.Contains(flag))
                return CliArguments.Flags["queue"].Contains(flag) ? $"{flags[i]} holds for the whole queue; give it on the queue command" : $"{flags[i]} is not a run flag a queue line takes; {valid}";
            if (!seen.Add(flag) && flag != CliArguments.GameArg) return $"{flags[i]} is given twice";
            if (CliArguments.Values.Contains(flag) && ++i == flags.Length) return $"--{flag} needs a value";
            if (flag == "game-arg" && Game.GameArgError(flags[i]) is { } gameArgError) return gameArgError;
            if (flag == "seed" && CliArguments.Validate(["run", "a", "--seed", flags[i]]) is { } seedError) return seedError;
        }

        if (seen.Contains("activate") && seen.Contains("no-activate")) return "--activate and --no-activate contradict each other; give one";
        return SpeedPlan.ParseFlag(["run", .. flags]).Error;
    }

    /// <summary>The flags one line's run takes: the queue's, with every group the line names (<see cref="FlagGroups"/>) replaced by the line's.</summary>
    public static List<string> RunFlags(IReadOnlyList<string> queue, IReadOnlyList<string> line)
    {
        var given = new HashSet<string>();
        for (int i = 0; i < line.Count; i++)
        {
            given.Add(line[i][2..]);
            if (CliArguments.Values.Contains(line[i][2..])) i++;
        }

        var named = FlagGroups.Where(g => g.Any(given.Contains)).SelectMany(g => g).ToHashSet();
        var flags = new List<string>();
        for (int i = 0; i < queue.Count; i++)
        {
            bool value = queue[i].StartsWith("--") && CliArguments.Values.Contains(queue[i][2..]) && i + 1 < queue.Count;
            if (!(queue[i].StartsWith("--") && named.Contains(queue[i][2..])))
            {
                flags.Add(queue[i]);
                if (value) flags.Add(queue[i + 1]);
            }

            if (value) i++;
        }

        return [.. flags, .. line];
    }

    /// <summary>The first line no run in <paramref name="done"/> ran, by its text and occurrence, or null when every line has run.</summary>
    public static QueueLine? Next(IReadOnlyList<QueueLine> lines, IReadOnlyList<QueueRun> done) =>
        lines.FirstOrDefault(l => !done.Any(d => d.Text == l.Text && d.Occurrence == l.Occurrence));

    /// <summary>Whether the queue in <paramref name="folder"/> holds a stop file.</summary>
    public static bool StopRequested(string folder) => File.Exists(Path.Combine(folder, StopFile));

    /// <summary>
    /// Runs the queue: before each run reads the file again (<paramref name="read"/>) and starts its first line not yet run, saving
    /// every run as it ends. Ends when every line has run, or before the next run on a stop file or Ctrl+C, with why it stopped.
    /// A queue started again that runs nothing, every line already run or none listed, ends with why too, so its exit code is 2 and not the earlier runs'.
    /// </summary>
    public static (List<QueueRun> Runs, string? Stopped) Drive(IEnumerable<QueueRun> done, Func<string> read, Func<bool> stopRequested, Func<bool> cancelled,
        Func<QueueLine, (string Folder, Verdict Verdict)> run, Action<List<QueueRun>> save, Func<string?>? pcBusy = null, bool stopOnFailure = false, Func<string?>? prepared = null, bool rerun = false)
    {
        var runs = rerun ? [] : done.Where(r => r.Folder.Length > 0).ToList();
        var pending = done.Where(r => r.Folder.Length == 0).ToList();
        int earlier = runs.Count;
        List<QueueLine> lines;
        while (Next(lines = Lines(read()), runs) is { } line)
        {
            if (rerun && runs.Count == 0) save([.. pending]);
            if (stopRequested()) return (runs, $"Stopped before line {line.Number}: the queue folder holds a {StopFile} file.");
            if (pcBusy?.Invoke() is { } busy) return (runs, $"Stopped before line {line.Number}: {busy}.");
            if (cancelled()) return (runs, $"Stopped before line {line.Number}: Ctrl+C.");

            var started = DateTime.UtcNow;
            var (folder, verdict) = run(line);
            var prior = pending.Find(r => r.Text == line.Text && r.Occurrence == line.Occurrence);
            runs.Add(new QueueRun(line.Number, line.Text, line.Occurrence, folder, Verdict.Word(verdict.Outcome), verdict.Reason, started, (DateTime.UtcNow - started).TotalSeconds)
            {
                RefusedFolder = folder.Length == 0 ? prepared?.Invoke() ?? prior?.RefusedFolder : null,
                FailureDetailOffset = verdict.Reason.Length > ReasonLimit ? verdict.FailureDetailOffset : 0,
            });
            if (prior is not null) pending.Remove(prior);
            save([.. runs, .. pending]);
            if (stopOnFailure && verdict.ExitCode != 0)
            {
                if (pending.Count > 0)
                {
                    if (Evidence(read) is not { } current)
                        return (runs, $"Stopped after line {line.Number}: could not reread the queue to check pending refusals.");
                    lines = Lines(current);
                }
                return ([.. runs, .. pending.Where(r => lines.Any(l => l.Text == r.Text && l.Occurrence == r.Occurrence))],
                    cancelled() ? $"Stopped after line {line.Number}: Ctrl+C." : null);
            }
        }

        if (cancelled()) return (runs, "Stopped after the last line: Ctrl+C.");
        if (runs.Count > earlier) return (runs, null);
        return (runs, lines.Count == 0 ? "Ran nothing: the queue file lists no scenario."
            : $"Ran nothing: every line had already run in an earlier start of this queue, as {StateFile} lists. "
            + "Changing flags does not reset progress. Use --rerun to start from the first line.");
    }

    /// <summary>The attempts a queue folder's state holds, none when it has no state yet; refused when the state is another queue file's.</summary>
    public static List<QueueRun> ParseState(string? json, string file) => ParseState(json, file, out _);

    internal static List<QueueRun> ParseState(string? json, string file, out string[] incomplete)
    {
        incomplete = [];
        if (json is null) return [];
        var state = JsonSerializer.Deserialize<State>(json, Runs.Json) ?? throw new InvalidDataException("the queue state is empty");
        if (!string.Equals(Path.GetFullPath(state.File), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"the queue folder holds the state of {state.File}, another queue file of the same name; rename this one");
        incomplete = state.IncompleteRestores ?? [];
        return state.Runs;
    }

    public static string StateJson(string file, List<QueueRun> runs, string[]? incomplete = null) =>
        JsonSerializer.Serialize(new State(Path.GetFullPath(file), runs, incomplete is { Length: > 0 } ? incomplete : null), Runs.Json);

    internal static string[] IncompleteRestores(IEnumerable<QueueRun> done, string[] earlier) =>
        earlier.Where(dir => Evidence<bool?>(() => Restore(dir)) != true)
            .Union(done.Select(r => r.Folder).Where(dir => dir.Length > 0 && Evidence<bool?>(() => Restore(dir)) == false),
                StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>
    /// The process names of <c>--stop-if-running</c>, comma separated, each trimmed and without a trailing <c>.exe</c>, as
    /// <see cref="System.Diagnostics.Process.GetProcessesByName(string)"/> takes them.
    /// </summary>
    public static List<string> ProcessNames(string? list) =>
        (list ?? "").Split(',').Select(n => n.Trim()).Select(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n).Where(n => n.Length > 0).ToList();

    /// <summary>
    /// Why the PC is not free for the queue's next run, or null when it is: a Nuclear Option running, Steam naming a running game in
    /// HKCU\Software\Valve\Steam RunningAppID (0 or absent when none), or a process named in <paramref name="stopIfRunning"/>, for a
    /// game outside Steam. Checked before every run, since a person may start a game on this PC while the queue runs, and never
    /// waited out: the queue stops and a restart resumes at that line. <paramref name="pids"/> and <paramref name="steamRunningAppId"/>
    /// stand in for the process list and the registry in tests.
    /// </summary>
    public static string? PcBusy(IReadOnlyList<string> stopIfRunning, Func<string, IReadOnlyList<int>> pids, Func<object?> steamRunningAppId)
    {
        if (pids(Game.ProcessName) is { Count: > 0 } game) return $"Nuclear Option is running (PID {string.Join(", ", game)})";
        if (steamRunningAppId()?.ToString() is { } appId && appId != "0") return $"Steam reports a running game, RunningAppID {appId}";
        foreach (string name in stopIfRunning)
        {
            if (pids(name) is { Count: > 0 } running) return $"{name} is running (PID {string.Join(", ", running)}), named in --stop-if-running";
        }

        return null;
    }

    /// <summary>The exit code: 2 when the queue stopped or ran nothing (<see cref="Drive"/> reports a restart that ran nothing as a stop), else the worst run's (0 PASS or MEASURED, 1 FAIL, 2 INCONCLUSIVE).</summary>
    public static int ExitCode(IReadOnlyList<QueueRun> runs, bool stopped) =>
        stopped || runs.Count == 0 ? 2 : runs.Max(r => r.Verdict switch { "PASS" or "MEASURED" => 0, "FAIL" => 1, _ => 2 });

    // Preserve diagnostics even for lines refused before a run folder exists.
    internal static (List<QueueRun>, string?) LogOutput(string folder, Func<(List<QueueRun>, string?)> drive)
    {
        using var log = new StreamWriter(Path.Combine(folder, OutputFile), append: true) { AutoFlush = true };
        var stdout = Console.Out;
        var stderr = Console.Error;
        try
        {
            Console.SetOut(log);
            Console.SetError(Console.Out);
            return drive();
        }
        finally
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
        }
    }

    static T? Evidence<T>(Func<T?> read)
    {
        try { return read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException)
        {
            return default;
        }
    }

    static bool? Restore(string dir)
    {
        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, Runs.Record)));
        bool? complete = record?["restore"]?["completed"]?.GetValue<bool>();
        if (complete != true || record?["tier"]?.GetValue<string>() != Profile.Live) return complete;
        if (!LiveInstall.SnapshotComplete(dir) || record["install_writes"] is not JsonArray { Count: > 0 } writes) return null;
        var created = JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(dir, LiveInstall.Created)));
        if (created is null) return null;
        foreach (var item in writes)
        {
            string? path = item?.GetValue<string>();
            if (path is null || !path.StartsWith("BepInEx/", StringComparison.Ordinal)) return null;
            string file = path["BepInEx/".Length..].Replace('/', Path.DirectorySeparatorChar);
            if (!created.Contains(file, StringComparer.OrdinalIgnoreCase) && !File.Exists(Path.Combine(dir, "snapshot", file))) return null;
        }
        return true;
    }

    internal static string Receipt(string folder, IReadOnlyList<QueueRun> state, string? stopped, IReadOnlyList<QueueRun>? prior = null, Func<string>? read = null, string? lastRead = null, string[]? incomplete = null)
    {
        // Budget each field separately so a long reason cannot crowd out the reading or paths.
        static string Clip(string value, int limit) => value.Length <= limit ? value : value[..(limit - 3)] + "...";
        static string Location(string path) => path.Length <= 360 ? path : Path.GetRelativePath(Directory.GetCurrentDirectory(), path);

        var pending = prior?.Where(r => r.Folder.Length == 0).ToHashSet();
        var lines = pending is { Count: > 0 } && read is not null && (Evidence(read) ?? lastRead) is { } current
            ? Lines(current).Select(l => (l.Text, l.Occurrence)).ToHashSet() : null;
        var runs = state.Where(r => lines is null || !pending!.Contains(r) || lines.Contains((r.Text, r.Occurrence))).ToList();
        var launched = runs.Where(r => r.Folder.Length > 0).ToList();
        int Count(string verdict) => launched.Count(r => r.Verdict == verdict);
        var text = new StringBuilder();
        text.AppendLine($"{launched.Count} runs: {Count("PASS")} PASS, {Count("MEASURED")} MEASURED, {Count("FAIL")} FAIL, {Count("INCONCLUSIVE")} INCONCLUSIVE, {runs.Count - launched.Count} refused");
        if (stopped is not null) text.AppendLine(Clip(stopped, 180));
        var restores = state.Select(r => r.RefusedFolder ?? r.Folder).Where(dir => dir.Length > 0).Concat(incomplete ?? [])
            .Select(dir => Evidence<bool?>(() => Restore(dir))).ToList();
        text.AppendLine($"Restore: {restores.Count(x => x == true)} complete, {restores.Count(x => x == false)} incomplete, {restores.Count(x => x is null)} unknown");
        var first = runs.FirstOrDefault(r => r.Verdict == "FAIL") ?? runs.FirstOrDefault(r => r.Verdict == "INCONCLUSIVE");
        if (first is not null)
        {
            text.AppendLine($"{first.Verdict} line {first.Line}: {Clip(first.Text, 140)}");
            string reason = first.Reason;
            string dir = first.RefusedFolder ?? first.Folder;
            string path = Path.Combine(dir, Runs.Verdict);
            if (first.Verdict == "FAIL" && reason.Length > ReasonLimit && dir.Length > 0)
            {
                int offset = first.FailureDetailOffset;
                if (offset == 0)
                {
                    var run = Evidence(() => JsonSerializer.Deserialize<RunSummary>(File.ReadAllText(path), Runs.Json));
                    var step = run?.Steps?.FirstOrDefault(s => s?.Outcome == Outcome.Fail && $"{s.Kind} {s.Label}: {s.Detail}" == reason);
                    if (step?.Detail is { } detail) offset = reason.Length - detail.Length;
                }
                if (offset > 100 && offset < reason.Length) reason = Clip(reason, 100) + ": " + reason[offset..];
                if (reason.Length > ReasonLimit) reason = Clip(reason, ReasonLimit - 300) + reason[^300..];
            }
            text.AppendLine(Clip(reason, ReasonLimit));
            if (dir.Length > 0)
            {
                string location = Location(path);
                string index = first.Folder.Length == 0 ? StateFile : SummaryFile;
                text.AppendLine(location.Length <= 400 ? location : $"{Runs.Verdict}: see line {first.Line} in {index}");
            }
        }
        text.AppendLine(Location(Path.Combine(folder, SummaryFile)));
        text.AppendLine($"Also in that folder: {StateFile}, {OutputFile}");
        return Clip(text.ToString(), 2000);
    }

    /// <summary>The summary: why it stopped, when it did, then one row per run: line, scenario, run folder, verdict and duration.</summary>
    public static string Summary(string file, IReadOnlyList<QueueRun> runs, string? stopped)
    {
        var text = new StringBuilder();
        var launched = runs.Where(r => r.Folder.Length > 0).ToList();
        text.AppendLine($"Queue {file}: {launched.Count} run{(launched.Count == 1 ? "" : "s")}"
            + string.Concat(launched.GroupBy(r => r.Verdict).Select(g => $", {g.Count()} {g.Key}")) + ".");
        if (stopped is not null) text.AppendLine(stopped);
        foreach (var refused in runs.Where(r => r.Folder.Length == 0))
            text.AppendLine($"Refused line {refused.Line} ({refused.Text}): {refused.Reason}");
        text.AppendLine();
        text.AppendLine("| line | scenario | run folder | verdict | duration |");
        text.AppendLine("| --- | --- | --- | --- | --- |");
        foreach (var r in launched)
        {
            text.AppendLine($"| {r.Line} | {r.Text} | {r.Folder} | {r.Verdict} | {r.Seconds.ToString("0", CultureInfo.InvariantCulture)} s |");
        }

        return text.ToString();
    }
}
