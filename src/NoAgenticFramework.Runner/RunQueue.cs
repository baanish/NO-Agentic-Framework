using System.Globalization;
using System.Text;
using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// A scenario line of a queue file: its line number as the file stands, the path as written, and which occurrence of that same
/// text it is (1 for the first), so a scenario listed twice runs twice and a line inserted above shifts no run onto another.
/// </summary>
public sealed record QueueLine(int Number, string Text, int Occurrence);

/// <summary>One run of a queue as <c>queue.json</c> lists it: the line as it stood when the run started, its run folder ("" when the run was refused before launch), its verdict and reason, and how long it took.</summary>
public sealed record QueueRun(int Line, string Text, int Occurrence, string Folder, string Verdict, string Reason, DateTime StartedUtc, double Seconds);

/// <summary>
/// <c>no-agentic queue &lt;file&gt;</c>: ordinary runs one after another, the queue file read again before each, so a line appended
/// while the queue runs is run too. Its folder keeps each finished line's run, so a queue started again skips those lines.
/// </summary>
public static class RunQueue
{
    /// <summary>A file of this name in the queue's folder ends the queue before its next run, as <see cref="Sweep.StopFile"/> ends a sweep.</summary>
    public const string StopFile = Sweep.StopFile;

    public const string StateFile = "queue.json";
    public const string SummaryFile = "summary.md";

    sealed record State(string File, List<QueueRun> Runs);

    /// <summary>The queue's folder: one per queue file name under <c>.agentic/queues/</c>, beside the run root, so a restarted queue finds its state.</summary>
    public static string Folder(string cwd, string file) => Path.Combine(cwd, ".agentic", "queues", Path.GetFileName(file));

    /// <summary>The scenario lines of a queue file: every line but blank ones and those starting with #, trimmed.</summary>
    public static List<QueueLine> Lines(string text)
    {
        var lines = new List<QueueLine>();
        string[] raw = text.Split('\n');
        for (int i = 0; i < raw.Length; i++)
        {
            string line = raw[i].Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            lines.Add(new QueueLine(i + 1, line, lines.Count(l => l.Text == line) + 1));
        }

        return lines;
    }

    /// <summary>The first line no run in <paramref name="done"/> ran, by its text and occurrence, or null when every line has run.</summary>
    public static QueueLine? Next(IReadOnlyList<QueueLine> lines, IReadOnlyList<QueueRun> done) =>
        lines.FirstOrDefault(l => !done.Any(d => d.Text == l.Text && d.Occurrence == l.Occurrence));

    /// <summary>Whether the queue in <paramref name="folder"/> holds a stop file.</summary>
    public static bool StopRequested(string folder) => File.Exists(Path.Combine(folder, StopFile));

    /// <summary>
    /// Runs the queue: before each run reads the file again (<paramref name="read"/>) and starts its first line not yet run, saving
    /// every run as it ends. Ends when every line has run, or before the next run on a stop file or Ctrl+C, with why it stopped.
    /// </summary>
    public static (List<QueueRun> Runs, string? Stopped) Drive(IEnumerable<QueueRun> done, Func<string> read, Func<bool> stopRequested, Func<bool> cancelled,
        Func<QueueLine, (string Folder, Verdict Verdict)> run, Action<List<QueueRun>> save, Func<string?>? pcBusy = null)
    {
        var runs = done.ToList();
        while (Next(Lines(read()), runs) is { } line)
        {
            if (stopRequested()) return (runs, $"Stopped before line {line.Number}: the queue folder holds a {StopFile} file.");
            if (pcBusy?.Invoke() is { } busy) return (runs, $"Stopped before line {line.Number}: {busy}.");
            if (cancelled()) return (runs, $"Stopped before line {line.Number}: Ctrl+C.");

            var started = DateTime.UtcNow;
            var (folder, verdict) = run(line);
            runs.Add(new QueueRun(line.Number, line.Text, line.Occurrence, folder, Verdict.Word(verdict.Outcome), verdict.Reason, started, (DateTime.UtcNow - started).TotalSeconds));
            save(runs);
        }

        return (runs, cancelled() ? "Stopped after the last line: Ctrl+C." : null);
    }

    /// <summary>The runs a queue folder's state holds, none when it has no state yet; refused when the state is another queue file's.</summary>
    public static List<QueueRun> ParseState(string? json, string file)
    {
        if (json is null) return [];
        var state = JsonSerializer.Deserialize<State>(json, Runs.Json) ?? throw new InvalidDataException("the queue state is empty");
        if (!string.Equals(Path.GetFullPath(state.File), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"the queue folder holds the state of {state.File}, another queue file of the same name; rename this one");
        return state.Runs;
    }

    public static string StateJson(string file, List<QueueRun> runs) => JsonSerializer.Serialize(new State(Path.GetFullPath(file), runs), Runs.Json);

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

    /// <summary>The exit code: 2 when the queue stopped or ran nothing, else the worst run's (0 PASS or MEASURED, 1 FAIL, 2 INCONCLUSIVE).</summary>
    public static int ExitCode(IReadOnlyList<QueueRun> runs, bool stopped) =>
        stopped || runs.Count == 0 ? 2 : runs.Max(r => r.Verdict switch { "PASS" or "MEASURED" => 0, "FAIL" => 1, _ => 2 });

    /// <summary>The summary: why it stopped, when it did, then one row per run: line, scenario, run folder, verdict and duration.</summary>
    public static string Summary(string file, IReadOnlyList<QueueRun> runs, string? stopped)
    {
        var text = new StringBuilder();
        text.AppendLine($"Queue {file}: {runs.Count} run{(runs.Count == 1 ? "" : "s")}"
            + string.Concat(runs.GroupBy(r => r.Verdict).Select(g => $", {g.Count()} {g.Key}")) + ".");
        if (stopped is not null) text.AppendLine(stopped);
        text.AppendLine();
        text.AppendLine("| line | scenario | run folder | verdict | duration |");
        text.AppendLine("| --- | --- | --- | --- | --- |");
        foreach (var r in runs)
        {
            text.AppendLine($"| {r.Line} | {r.Text} | {(r.Folder.Length > 0 ? r.Folder : "none")} | {r.Verdict} | {r.Seconds.ToString("0", CultureInfo.InvariantCulture)} s |");
        }

        return text.ToString();
    }
}
