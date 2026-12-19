using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// <c>no-agentic batch</c>: several offline single-player runs at once on one PC, each a child <c>no-agentic run</c> with its
/// own scenario, game, run folder and verdict. The batch holds the session, runs the preflight and snapshots PlayerPrefs and
/// the Missions folder once; each member removes its own mission folder when its run ends, and the batch restores PlayerPrefs
/// and checks Missions once every member has exited, since every game writes the same PlayerPrefs key.
/// </summary>
internal static class BatchRun
{
    /// <summary>Set on a member's process: the batch folder its run folder goes in, and the member's name (m1, m2, ...).</summary>
    internal const string DirVariable = "NO_AGENTIC_BATCH_DIR", MemberVariable = "NO_AGENTIC_BATCH_MEMBER";

    /// <summary>Set on a member's process: its window's cell of the batch's tiled windows, as "&lt;index&gt; &lt;count&gt;".</summary>
    internal const string TileVariable = "NO_AGENTIC_BATCH_TILE";

    /// <summary>This member's cell of the batch's tiled windows, null outside a batch.</summary>
    internal static (int Index, int Count)? Tile() =>
        Environment.GetEnvironmentVariable(TileVariable)?.Split(' ') is [var i, var n] && int.TryParse(i, out int index) && int.TryParse(n, out int count) ? (index, count) : null;

    /// <summary>Written in the batch folder on Ctrl+C: each member's game runs without the batch's console, so it watches for this.</summary>
    internal const string CancelFile = "cancel";

    const string GamesFile = Session.BatchGamesFile;
    internal const string Summary = "batch.json";

    /// <summary>
    /// The most games a batch may run at once on this PC, a whole number above 0, set outside the repo since what a PC holds
    /// varies by PC and by what else it is doing; unset, it is <see cref="DefaultLimit"/>, a conservative default.
    /// </summary>
    internal const string LimitVariable = "NO_AGENTIC_BATCH_MAX";
    internal const int DefaultLimit = 2;

    /// <summary>Why a batch of <paramref name="count"/> scenarios can't start under <paramref name="setting"/>, the limit variable's value, or null.</summary>
    internal static string? LimitRefusal(int count, string? setting)
    {
        bool unset = string.IsNullOrWhiteSpace(setting);
        int limit = DefaultLimit;
        if (!unset && !(int.TryParse(setting, NumberStyles.None, CultureInfo.InvariantCulture, out limit) && limit > 0))
            return $"{LimitVariable}={setting} is not a whole number of games above 0";

        return count <= limit ? null
            : $"a batch of {count} games is above this PC's limit of {limit} ({(unset ? LimitVariable + " is unset" : $"{LimitVariable}={setting}")}); "
            + $"run at most {limit} at once, or set {LimitVariable} to the number of games this PC keeps up with";
    }

    /// <summary>
    /// Launches a member's game, one member at a time: the launch refuses a Nuclear Option it did not start, so it is told
    /// every sibling's game, which each launch adds to the batch's games file while it still holds the lock.
    /// </summary>
    internal static Process LaunchMember(string batchDir, Func<IReadOnlyCollection<int>, Process> launch)
    {
        using var mutex = new Mutex(false, @"Local\no-agentic-batch-launch");
        try
        {
            mutex.WaitOne();
        }
        catch (AbandonedMutexException)
        {
        }

        try
        {
            string games = Path.Combine(batchDir, GamesFile);
            var game = launch(File.Exists(games) ? File.ReadAllLines(games).Select(int.Parse).ToList() : []);
            File.AppendAllLines(games, [game.Id.ToString()]);
            return game;
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    /// <summary>Why <paramref name="scenario"/> can't be a batch member, or null when it can.</summary>
    internal static string? Refusal(Scenario scenario, bool headless) =>
        scenario.Peers.Count > 0 ? "it is a group; a batch member is one offline game"
        : scenario.Tier == Profile.Live ? "it runs in live, which writes the install every member shares"
        : scenario.Steps.FirstOrDefault(s => s.Kind is CommandNames.Perf or StepKinds.Slices) is { } timed
            ? $"its {timed.Kind} step {timed.Label} measures frame times, which the other members' games would skew"
        : headless && scenario.Steps.FirstOrDefault(s => s.Kind is CommandNames.Screenshot or CommandNames.Video) is { } capture
            ? $"--headless draws no scene, so its {capture.Kind} step {capture.Label} would capture an empty frame"
        : null;

    /// <summary>
    /// The batch's exit code: the worst member's (FAIL 1, INCONCLUSIVE 2), or 2 when the restore did not check out. A member
    /// that ended with any other code crashed or was killed, so it counts as INCONCLUSIVE.
    /// </summary>
    internal static int ExitCode(IEnumerable<int> members, bool restored) =>
        restored ? members.Select(c => c is 0 or 1 ? c : 2).DefaultIfEmpty(0).Max() : 2;

    /// <summary>A member's own restore: its mission folder only, since the batch restores PlayerPrefs once every member has exited.</summary>
    internal static Dictionary<string, object> RestoreMember(string batchDir, string? missionFolder, Action<StepResult> report)
    {
        var record = new Dictionary<string, object> { ["batch"] = "PlayerPrefs are restored once every member has exited" };
        try
        {
            record["restored"] = Game.RestoreBatchMissions(batchDir, missionFolder is null ? [] : [missionFolder]).Select(m => "removed " + m).ToList();
        }
        catch (Exception e) when (e is HarnessException or IOException or UnauthorizedAccessException)
        {
            report(new StepResult(StepKinds.Gate, Verdict.RestoreLabel, Outcome.Inconclusive, null, "harness: the member's mission folder was not removed: " + e.Message));
        }

        return record;
    }

    /// <summary>The batch's flags each member's own <c>run</c> gets, every <c>--game-arg</c> value included.</summary>
    internal static List<string> MemberFlags(string[] args) =>
        CliArguments.Flags["batch"].Where(f => f != CliArguments.GameArg && CliArguments.Has(args, f))
            .SelectMany(f => CliArguments.Values.Contains(f) ? new[] { "--" + f, CliArguments.Value(args, f)! } : ["--" + f])
            .Concat(CliArguments.GameArgs(args).SelectMany(a => new[] { "--" + CliArguments.GameArg, a })).ToList();

    internal static int Run(IReadOnlyList<string> paths, IReadOnlyList<Scenario> scenarios, string[] args, string gameDir, Func<bool> cancelled)
    {
        string cwd = Directory.GetCurrentDirectory();
        if ((cwd + Path.DirectorySeparatorChar).StartsWith(Path.GetFullPath(gameDir).TrimEnd('\\') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new HarnessException($"the current directory {cwd} is inside the game install; run from the mod repo, since BepInEx would load the run folders' plugin copies");
        }

        using var session = Session.Take(Session.Run, marker => Interactive.Recover(marker, Console.WriteLine));
        Game.Preflight(gameDir, live: false, steam: false);
        string batchDir = Program.RunFolder("batch");
        Directory.CreateDirectory(batchDir);
        var prefsBefore = Game.ReadPrefs();
        var missionsBefore = Game.MissionNames();
        File.WriteAllText(Path.Combine(batchDir, Runs.PrefsJson), JsonSerializer.Serialize(prefsBefore, Runs.Json));
        Game.ExportPrefs(Path.Combine(batchDir, Runs.PrefsReg));
        Session.CommandFolder = batchDir;
        var missions = scenarios.Select((s, i) => s.BuiltIn ? null : Game.MissionFolder($"{s.MissionName} m{i + 1}")).OfType<string>().ToArray();
        if (missions.Concat(missions.Select(m => Game.BatchStaging(m, batchDir))).FirstOrDefault(Directory.Exists) is { } existing)
        {
            throw new HarnessException($"{existing} already exists and no session owns it; remove it by hand");
        }

        var marker = new SessionMarker(Session.Run, batchDir, "", BatchMissions: missions);
        session.Write(marker);
        Console.WriteLine($"batch of {paths.Count} in {batchDir}");

        var flags = MemberFlags(args);
        var members = paths.Select((path, i) =>
        {
            string name = $"m{i + 1}", log = Path.Combine(batchDir, $"{name}.log");
            var psi = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
                Environment = { [DirVariable] = batchDir, [MemberVariable] = name, [TileVariable] = $"{i} {paths.Count}" },
            };
            new[] { "run", path, "--digest" }.Concat(flags).ToList().ForEach(psi.ArgumentList.Add);
            var process = Process.Start(psi)!;
            var output = Task.WhenAll(process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
            Console.WriteLine($"{name}: {scenarios[i].Name} started (pid {process.Id})");
            return (Name: name, Scenario: scenarios[i].Name, Process: process, Output: output.ContinueWith(t =>
            {
                process.WaitForExit();
                string text = string.Concat(t.Result);
                File.WriteAllText(log, text);
                lock (paths)
                {
                    Console.WriteLine($"--- {name}: {scenarios[i].Name} exited {process.ExitCode} ---");
                    Console.Write(text);
                }

                return process.ExitCode;
            }));
        }).ToList();

        var all = Task.WhenAll(members.Select(m => m.Output));
        while (!all.Wait(250))
        {
            if (cancelled() && !File.Exists(Path.Combine(batchDir, CancelFile)))
            {
                File.WriteAllText(Path.Combine(batchDir, CancelFile), "");
            }
        }

        var codes = all.Result;
        var ours = Session.BatchGames(batchDir);
        for (var until = DateTime.UtcNow.AddSeconds(30); DateTime.UtcNow < until && Game.RunningGamePids().Any(ours.Contains);)
        {
            Thread.Sleep(250);
        }

        var results = new List<StepResult>();
        var restore = RunEnding.Restore(session.Release, prefsBefore, null, missionsBefore, batchDir, null, results.Add, batchMissions: missions);
        bool restored = results.Count == 0;
        results.ForEach(r => Console.WriteLine(RunEnding.StepLine(r)));
        int exit = ExitCode(codes, restored);
        File.WriteAllText(Path.Combine(batchDir, Summary), JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["members"] = members.Select((m, i) => new Dictionary<string, object> { ["member"] = m.Name, ["scenario"] = m.Scenario, ["path"] = paths[i], ["exit_code"] = codes[i] }).ToList(),
            ["restore"] = restore, ["exit_code"] = exit,
        }, Runs.Json));
        Console.WriteLine($"batch: {string.Join(", ", members.Select((m, i) => $"{m.Name} {m.Scenario} {Word(codes[i])}"))}; restore {(restored ? "checked out" : "incomplete")}; exit {exit}");
        return exit;
    }

    static string Word(int code) => code switch { 0 => "PASS/MEASURED", 1 => "FAIL", _ => "INCONCLUSIVE" };
}
