using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;

// The foreground window and the PlayerPrefs registry key are Windows; so is the game.
[assembly: SupportedOSPlatform("windows")]

namespace NoAgenticFramework.Runner;

/// <summary>
/// How a run treats the PC, from the command line. <paramref name="EndGameAfterMark"/> is the selftest's stand-in for a crash
/// (<see cref="SelfTest"/>); <paramref name="Launch"/> hands the ready game to call and stop instead of running steps;
/// <paramref name="Window"/> is the borderless size asked for, or the monitor's with <c>--monitor</c>;
/// <paramref name="Resolution"/> is <c>--resolution</c>'s size alone, the only size a group's window takes, and only when the
/// host is its one windowed peer.
/// </summary>
internal sealed record RunOptions(string? GameDir, bool Show, string? EndGameAfterMark = null, bool Launch = false, bool Input = false, bool Digest = false,
    (int Width, int Height)? Window = null, bool SteamMp = false, Display? Monitor = null,
    bool Uncapped = false, SpeedFlag? Speed = null, bool Stage = false, bool Sound = false, bool Tacview = false, bool Steam = false, IReadOnlyList<string>? GameArgs = null,
    string? Join = null, bool NoActivate = false, bool Potato = false, bool Headless = false, (int Width, int Height)? Resolution = null,
    Action<string, bool>? OnAttempt = null, string? Units = null, int? Seed = null, bool NoRawInput = false, bool Share = false, SharedPc? QueueShare = null);

internal static class Program
{
    static readonly string Templates = Path.Combine(AppContext.BaseDirectory, "templates");
    static readonly string FrameworkDll = Path.Combine(AppContext.BaseDirectory, "plugin", "NoAgenticFramework.dll");

    /// <summary>What smoke, selftest and launch play at: they check the framework or poke a live game, not a scenario's behaviour, so none is accelerated.</summary>
    static readonly SpeedFlag NormalSpeed = new(1, "this command plays at 1x");

    static volatile bool cancelled;

    static int Main(string[] args)
    {
        args = CliArguments.PositionalFirst(args);
        if (Environment.GetEnvironmentVariable(Mcp.ChildEnv) is not null)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
        }

        // What a newcomer tries first answers with the usage, not "unknown command".
        if (args is ["--version"]) args = ["version"];
        if (args.Length == 0 || args[0] is "help" or "--help" or "-h" or "/?")
        {
            Console.WriteLine(CliArguments.Usage);
            return args.Length == 0 ? 2 : 0;
        }

        if ((CliArguments.Validate(args) ?? CliArguments.InputFileError(args)) is { } argumentError)
        {
            Console.Error.WriteLine(argumentError);
            return 2;
        }

        Session.Command = args[0];
        if (args[0] == "version")
        {
            Console.WriteLine(RunnerDiagnostics.VersionLine());
            return 0;
        }
        if (args[0] == "game-version") return CheckGameVersion(args, Console.Out, Console.Error);
        if (!OperatingSystem.IsWindows() && (args[0] is not ("lint" or "digest" or "trace" or "prune" or "mcp") || CliArguments.IndexOf(args, "save-mission") >= 0))
        {
            Console.Error.WriteLine($"no-agentic {args[0]}{(args[0] == "lint" ? " --save-mission" : "")} needs Windows; lint, digest, trace and prune run anywhere");
            return 2;
        }
        if (args[0] == "status")
        {
            try { Console.WriteLine(RunnerDiagnostics.Status(args.ElementAtOrDefault(1)).ToJsonString(Runs.Json)); return 0; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or System.ComponentModel.Win32Exception)
            { Console.Error.WriteLine(e.Message); return 2; }
        }
        if (args[0] == "prune") return Prune(args);
        if (args[0] == "doctor") return RunnerDiagnostics.Doctor(args.Length > 1 ? args[2] : null);

        (int, int)? window = null;
        if (CliArguments.Value(args, "resolution") is { } resolution)
        {
            if (!(resolution.Split('x') is [var w, var h]
                && int.TryParse(w, out int width) && width > 0 && int.TryParse(h, out int height) && height > 0))
            {
                Console.WriteLine(CliArguments.Usage);
                return 2;
            }

            window = (width, height);
        }

        Display? monitor = null;
        if (CliArguments.Value(args, "monitor") is { } selector)
        {
            try
            {
                monitor = WindowLayout.PickDisplay(selector, WindowLayout.Displays());
            }
            catch (ArgumentException e)
            {
                Console.WriteLine(e.Message);
                return 2;
            }
        }

        string? saveTitle = CliArguments.Value(args, "save-mission");
        if (saveTitle is not null && args is not ["lint" or "run" or "launch", not "--list", ..])
        {
            Console.WriteLine(CliArguments.Usage);
            return 2;
        }

        bool steamMp = CliArguments.Has(args, "steam-mp");
        var (join, joinError) = CliArguments.Join(args, Directory.GetCurrentDirectory());
        if (joinError is not null || join is not null && steamMp)
        {
            Console.Error.WriteLine(joinError ?? "--join is the client half and --steam-mp the host's; give one");
            return 2;
        }

        var (speedFlag, speedError) = SpeedPlan.ParseFlag(args);
        if (speedError is not null)
        {
            Console.Error.WriteLine(speedError);
            return 2;
        }

        var gameArgs = CliArguments.GameArgs(args);
        if (gameArgs.Select(Game.GameArgError).OfType<string>().FirstOrDefault() is { } gameArgError)
        {
            Console.Error.WriteLine(gameArgError);
            return 2;
        }

        var options = new RunOptions(CliArguments.Value(args, "game-dir"), CliArguments.Has(args, "show") || monitor is not null, Input: CliArguments.Has(args, "input"),
            Digest: CliArguments.Has(args, "digest"), Window: window ?? monitor?.Bounds.Size, SteamMp: steamMp, Monitor: monitor,
            Uncapped: CliArguments.Has(args, "uncapped"), Speed: speedFlag, Stage: CliArguments.Has(args, "stage"),
            Sound: CliArguments.Has(args, "sound"), Steam: CliArguments.Has(args, "steam"), GameArgs: gameArgs, Join: join, NoActivate: CliArguments.NoActivate(args),
            NoRawInput: CliArguments.Has(args, "no-rawinput"), Tacview: CliArguments.Has(args, "tacview"),
            Potato: CliArguments.Has(args, "potato") || CliArguments.Has(args, "headless"), Headless: CliArguments.Has(args, "headless"), Resolution: window,
            Units: CliArguments.Value(args, "units"), Seed: CliArguments.Seed(args), Share: CliArguments.Has(args, "share"));
        if (Refused(SharedPc.Refusal(options)))
        {
            return 2;
        }
        if (options.Stage && steamMp)
        {
            Console.Error.WriteLine("--stage needs offline single player and hands control to a person; drop --steam-mp");
            return 2;
        }
        if (options.Stage && options.Potato)
        {
            string flag = options.Headless ? "--headless" : "--potato";
            Console.Error.WriteLine($"--stage stages a scene for a picture, which {flag} would spoil; drop {flag}");
            return 2;
        }
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancelled = true;
        };

        if (args[0] == "stop") return Interactive.Stop(CliArguments.Has(args, "any-folder"));

        // Lint looks installed: entries up in the install; without one it says so for each. A given folder that holds no game
        // is named once here, on stderr, which launch keeps clear of its hand-off object.
        string? install = null;
        try
        {
            install = Game.FindGameDir(options.GameDir);
        }
        catch (HarnessException e)
        {
            if ((options.GameDir ?? Environment.GetEnvironmentVariable("NUCLEAR_OPTION_DIR")) is not null)
            {
                Console.Error.WriteLine(e.Message);
            }
        }

        Scenario LoadRunScenario(string path, RunOptions options)
        {
            var scenario = ScenarioFile.Load(path, Templates, gameDir: install, steamHost: options.SteamMp || options.Join is not null, joined: options.Join is not null, speedFlag: options.Speed);
            return options.Join is null ? scenario : ScenarioFile.Joined(scenario);
        }

        // A run's verdict, or null when it was refused before launch, with the reason printed.
        Verdict? RunScenario(string path, RunOptions options)
        {
            if (Load(() => LoadRunScenario(path, options), launching: true) is not { } scenario)
            {
                return null;
            }

            if (Refused(SharedPc.Refusal(options)))
            {
                return null;
            }

            if (GroupRun.ResolutionRefusal(scenario, args) is { } resolution)
            {
                Console.Error.WriteLine(resolution);
                return null;
            }

            if (ScenarioFile.HeadlessRefusal(scenario, options.Headless) is { } headless)
            {
                Console.Error.WriteLine(headless);
                return null;
            }

            if (Refused(ScenarioFile.SeedRefusal(scenario, options.Seed, options.Uncapped, options.SteamMp || options.Join is not null)))
            {
                return null;
            }

            return SaveMission(scenario, saveTitle, launching: true) ? Execute(scenario, options) : null;
        }

        // Why a queue that shares the PC can't run a line. A scenario that doesn't load is left for its own run to refuse.
        string? Unshareable(string path, IReadOnlyList<string> flags)
        {
            var line = LineOptions(options, RunQueue.RunFlags(args[2..], flags));
            if (SharedPc.Refusal(line) is { } flag)
            {
                return flag;
            }

            try
            {
                var scenario = LoadRunScenario(path, line);
                return BatchRun.Refusal(scenario, line.Headless) is { } why ? $"{scenario.Name} can't share the PC: {why}" : null;
            }
            catch (Exception e) when (e is ScenarioException or IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }

        switch (args)
        {
            case ["lint", "--list", ..]:
                Console.Write(ScenarioFile.List(Templates));
                return 0;
            case ["lint", var path, ..] when RunQueue.IsQueuePath(path):
                var errors = RunQueue.LintErrors(path, Templates, install);
                foreach (string error in errors) Console.WriteLine($"  {error}");
                Console.WriteLine(errors.Count == 0 ? $"OK {path}" : $"{errors.Count} lint error(s)");
                return errors.Count == 0 ? 0 : 2;
            case ["lint", var path, ..]:
                var linted = Load(() => LoadRunScenario(path, options), launching: false);
                if (linted is null)
                {
                    return 2;
                }

                foreach (string warning in MissionLint.Warnings(linted)) Console.WriteLine($"warning: {warning}");
                Console.WriteLine($"OK {path}: {linted.Steps.Count} steps, mission {(linted.BuiltIn ? ScenarioFile.BuiltIn : "")}{linted.MissionName}, tier {linted.Tier}");
                return SaveMission(linted, saveTitle, launching: false) ? 0 : 2;
            case ["selftest", ..]:
                return SelfTest.Run(Templates, scenario => Execute(scenario, options with { EndGameAfterMark = SelfTest.EndGameMark, Speed = NormalSpeed }));
            case ["run", var path, ..]:
                return RunScenario(path, options)?.ExitCode ?? 2;
            case ["queue", var path, ..]:
                return RunQueueFile(path, install, CliArguments.Has(args, "receipt"), RunQueue.ProcessNames(CliArguments.Value(args, "stop-if-running")),
                    CliArguments.Has(args, "stop-on-failure"), CliArguments.Has(args, "rerun"),
                    (scenario, flags, attempt, share) => RunScenario(scenario, LineOptions(options, RunQueue.RunFlags(args[2..], flags)) with { OnAttempt = attempt, QueueShare = share }),
                    options.Share ? new QueueSharing(Unshareable, siblings => Game.Preflight(install!, live: false, steam: false, siblings)) : null);
            case ["batch", .. var rest]:
                var paths = rest.TakeWhile(a => !a.StartsWith("--")).ToList();
                if (BatchRun.LimitRefusal(paths.Count, Environment.GetEnvironmentVariable(BatchRun.LimitVariable)) is { } over)
                {
                    Console.WriteLine($"INCONCLUSIVE setup: {over}; nothing was launched");
                    return 2;
                }

                var members = new List<Scenario>();
                foreach (string path in paths)
                {
                    if (Load(() => LoadRunScenario(path, options), launching: true) is not { } member)
                    {
                        return 2;
                    }

                    if ((BatchRun.Refusal(member, options.Headless) ?? ScenarioFile.SeedRefusal(member, options.Seed, options.Uncapped, online: false)) is { } why)
                    {
                        Console.WriteLine($"INCONCLUSIVE setup: {path} can't run in a batch: {why}; nothing was launched");
                        return 2;
                    }

                    members.Add(member);
                }

                try
                {
                    if (members.Count == 1) return Execute(members[0], options).ExitCode;
                    if (!options.Headless && options.Resolution is { } size && WindowLayout.WorkArea(IntPtr.Zero) is var work
                        && !WindowLayout.TileFits(work, members.Count, WindowLayout.Frame(), size))
                    {
                        var (columns, rows) = WindowLayout.Grid(members.Count);
                        Console.Error.WriteLine($"warning: {members.Count} windows of {size.Width}x{size.Height} with their borders do not fit a {columns}x{rows} grid on the primary monitor's {work.Width}x{work.Height} work area, so they overlap; give a smaller --resolution, or none to size them to the grid.");
                    }
                    else if (!options.Headless && options.Resolution is null && WindowLayout.TiledClient(WindowLayout.WorkArea(IntPtr.Zero), 0, members.Count, WindowLayout.Frame(), null) is { Width: < 1280 } small)
                    {
                        Console.Error.WriteLine($"warning: each game's frame is {small.Width}x{small.Height}, smaller than a single run's 1280x720, so pixel coordinates in input steps and screenshots differ from one; give --resolution 1280x720 to keep that size, with the windows overlapping.");
                    }
                    return BatchRun.Run(paths, members, args, Game.FindGameDir(options.GameDir), () => cancelled);
                }
                catch (HarnessException e)
                {
                    Console.WriteLine("INCONCLUSIVE harness: " + e.Message);
                    return 2;
                }
            case ["smoke", var entry, ..]:
                return Load(() => ScenarioFile.Smoke(entry, Templates, install, CliArguments.Has(args, "live")), launching: true) is { } smoke ? Execute(smoke, options with { Speed = NormalSpeed }).ExitCode : 2;
            case ["launch", var path, ..]:
                // stdout carries the hand-off object alone (Run writes it to the standard output stream itself); every line of
                // text, scenario errors and the verdict of a failed launch included, goes to stderr.
                Console.SetOut(Console.Error);
                return Load(() => ScenarioFile.Load(path, Templates, launch: true, gameDir: install, steamHost: options.SteamMp, stage: options.Stage, speedFlag: NormalSpeed), launching: true) is { } session
                    && !Refused(ScenarioFile.SeedRefusal(session, options.Seed, options.Uncapped, options.SteamMp)) && SaveMission(session, saveTitle, launching: true)
                    ? Execute(session, options with { Launch = true, Speed = NormalSpeed }).ExitCode : 2;
            case ["call", var command, .. var arguments]:
                return Interactive.Call(command, arguments);
            case ["digest", var folder, ..]:
                return PrintDigest(folder);
            case ["trace", var folder, ..]:
                return PrintTrace(folder, CliArguments.Value(args, "grep"), CliArguments.Value(args, "kind"), CliArguments.Value(args, "peer"), CliArguments.Value(args, "limit"));
            case ["mcp", ..]:
                return Mcp.Serve();
            default:
                Console.WriteLine(CliArguments.Usage);
                return 2;
        }
    }

    /// <summary>Loads and lints a scenario, printing every error; null when it has any.</summary>
    static Scenario? Load(Func<Scenario> load, bool launching)
    {
        try
        {
            return load();
        }
        catch (ScenarioException e)
        {
            e.Errors.ToList().ForEach(error => Console.WriteLine("  " + error));
            Console.WriteLine(launching ? $"INCONCLUSIVE setup: the scenario has {e.Errors.Count} error(s); nothing was launched" : $"{e.Errors.Count} lint error(s)");
            return null;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            Console.WriteLine((launching ? "INCONCLUSIVE setup: " : "") + e.Message);
            return null;
        }
    }

    /// <summary>
    /// <c>--save-mission &lt;title&gt;</c>, before anything launches: writes the scenario's mission, with its unit spawns as
    /// mission units (<see cref="SavedMission.WithSpawns"/>), for the player to keep. False, with the reason printed, when
    /// the title is refused.
    /// </summary>
    static bool SaveMission(Scenario scenario, string? title, bool launching)
    {
        if (title is null)
        {
            return true;
        }

        if (scenario.BuiltIn)
        {
            Console.WriteLine((launching ? "INCONCLUSIVE setup: " : "") + $"--save-mission: {ScenarioFile.BuiltIn}{scenario.MissionName} is the game's own mission, which the player opens from its menu");
            return false;
        }

        try
        {
            var carried = SavedMission.WithSpawns(SavedMission.WithWind(SavedMission.WithAircraft(File.ReadAllText(scenario.MissionFile), scenario.Aircraft, scenario.Livery), scenario.Wind), scenario.Steps);
            string folder = Game.SaveMission(carried.Json, title);
            Console.WriteLine($"saved mission {scenario.MissionName} as {folder}; the framework never removes it. It holds "
                + (carried.Units.Count > 0
                    ? $"the mission file's units plus the scenario's unit spawns as mission units placed from the player's start pose ({string.Join(", ", carried.Units)}), "
                        + "each timed at the earliest its step could run (hold, for and slices time counted, every wait, check and require taken as met at once)"
                    : "only the mission file's units" + (scenario.Steps.Count == 0 ? " (launch reads no steps; lint --save-mission carries a scenario's unit spawns)" : ""))
                + (carried.LeftOut.Count > 0 ? $"; left out (a run's commands, or what the mission can't place): {string.Join(", ", carried.LeftOut)}" : ""));
            return true;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            Console.WriteLine((launching ? "INCONCLUSIVE setup: " : "") + e.Message + (launching ? "; nothing was launched" : ""));
            return false;
        }
    }

    /// <summary>
    /// <c>no-agentic trace &lt;run folder&gt;</c>: the matching lines, written as UTF-8 since the console's code page may lack the
    /// trace's text, and at most <paramref name="limit"/> of them, with a note on stderr when more matched.
    /// </summary>
    static int PrintTrace(string folder, string? grep, string? kind, string? peer, string? limit)
    {
        int max = int.MaxValue;
        if (limit is not null && !(int.TryParse(limit, out max) && max > 0))
        {
            Console.Error.WriteLine($"--limit takes a whole number above 0, not '{limit}'");
            return 2;
        }

        var (lines, error) = TraceFile.Search(folder, peer, grep, kind);
        if (lines is null)
        {
            Console.Error.WriteLine(error);
            return 2;
        }

        int printed = 0;
        using (var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)))
        {
            foreach (string line in lines)
            {
                if (printed == max)
                {
                    Console.Error.WriteLine($"stopped at --limit {max} lines; more match, so narrow with --grep or --kind, or raise --limit");
                    break;
                }

                stdout.WriteLine(line);
                printed++;
            }
        }

        return 0;
    }

    /// <summary>
    /// Prints the installed game's version alone, for a release script or template to take; with files or mod folders,
    /// checks each game version label in them against it (exit 0 all match, 1 a mismatch, 2 no label or no game).
    /// </summary>
    internal static int CheckGameVersion(string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            string installed = GameVersion.Read(Game.FindGameDir(CliArguments.Value(args, "game-dir")));
            var paths = args.Skip(1).TakeWhile(a => !a.StartsWith("--")).ToList();
            if (paths.Count == 0)
            {
                output.WriteLine(installed);
                return 0;
            }
            return GameVersion.Check(installed, paths, output);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or HarnessException)
        {
            error.WriteLine(e.Message);
            return 2;
        }
    }

    static int Prune(string[] args)
    {
        string root;
        try
        {
            root = Path.GetFullPath(CliArguments.Value(args, "root") ?? Path.Combine(Directory.GetCurrentDirectory(), ".agentic", "runs"));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Console.Error.WriteLine($"--root is not a usable path: {e.Message}");
            return 2;
        }

        string? olderText = CliArguments.Value(args, "older-than");
        double olderThan = RunPrune.DefaultOlderThanDays;
        if (olderText is not null && !(double.TryParse(olderText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out olderThan) && olderThan >= 0))
        {
            Console.Error.WriteLine($"--older-than takes a number of days, 0 or more; got '{olderText}'");
            return 2;
        }

        if (CliArguments.Has(args, "media") && CliArguments.Has(args, "all"))
        {
            Console.Error.WriteLine("--media and --all are two scopes; pass one");
            return 2;
        }

        if (!Directory.Exists(root))
        {
            Console.Error.WriteLine($"{root} is not a folder");
            return 2;
        }

        var scope = CliArguments.Has(args, "all") ? PruneScope.All : CliArguments.Has(args, "media") ? PruneScope.Media : PruneScope.Bulk;
        bool apply = CliArguments.Has(args, "apply");
        FileStream? held = null;
        if (apply)
        {
            try
            {
                held = Session.OpenLock();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"cannot take the session lock, held through a scripted run and while a launch starts; nothing deleted, try again once it is done: {e.Message}");
                return 2;
            }
        }

        using var _ = held;
        SessionMarker? marker;
        try
        {
            marker = Session.ReadMarker();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine($"cannot read the session marker, so the session's run is unknown; nothing planned: {e.Message}");
            return 2;
        }

        int runFolders;
        List<PruneRun> plan;
        try
        {
            runFolders = RunPrune.RunFolders(root).Count();
            plan = RunPrune.Plan(root, olderThan, scope, DateTime.UtcNow, marker?.Run, SharedPc.Runs(marker).Select(r => r.Marker.Run));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"cannot read a folder under the root; nothing planned: {e.Message}");
            return 2;
        }

        held?.Dispose();

        RunPrune.Lines(root, runFolders, olderThan, scope, plan).ForEach(Console.WriteLine);
        if (!apply)
        {
            Console.WriteLine("Nothing was deleted; add --apply to delete it.");
            return 0;
        }

        var (freed, errors) = RunPrune.Apply(plan);
        errors.ForEach(error => Console.WriteLine("  not deleted: " + error));
        Console.WriteLine($"Freed {RunPrune.Bytes(freed)}" + (errors.Count == 0 ? "." : $"; {errors.Count} path(s) not deleted."));
        return errors.Count == 0 ? 0 : 2;
    }

    static int PrintDigest(string folder)
    {
        if (!Directory.Exists(folder))
        {
            Console.WriteLine($"{Path.GetFullPath(folder)} is not a folder");
            return 2;
        }

        if (Digest.Read(folder) is not { } run)
        {
            Console.WriteLine($"{folder} has no {Runs.Verdict}: a launch session's folder or a run still going; read its {Runs.Story}");
            string record = Path.Combine(folder, Runs.Record);
            if (File.Exists(record))
            {
                using var json = JsonDocument.Parse(File.ReadAllText(record));
                if (json.RootElement.TryGetProperty("artifact_lines", out var lines))
                {
                    foreach (var line in lines.EnumerateArray()) Console.WriteLine(line.GetString());
                }
            }
            return 2;
        }

        Digest.Lines(run, Path.GetFullPath(folder)).ForEach(Console.WriteLine);
        return run.ExitCode;
    }

    /// <summary>
    /// <c>no-agentic queue</c>: each line an ordinary run (<paramref name="run"/>), the file read again before each
    /// (<see cref="RunQueue.Drive"/>), and the queue's state written after every run, so a queue cut short keeps what ran.
    /// Before each run it checks the PC is free (<see cref="RunQueue.PcBusy"/>) and stops if not. With <c>--share</c>
    /// (<paramref name="sharing"/>) it registers once in the shared session before its first run and leaves after its last.
    /// </summary>
    internal static int RunQueueFile(string path, string? install, bool receipt, IReadOnlyList<string> stopIfRunning, bool stopOnFailure, bool rerun,
        Func<string, IReadOnlyList<string>, Action<string, bool>, SharedPc?, Verdict?> run, QueueSharing? sharing)
    {
        string file = Path.GetFullPath(path);
        string cwd = Directory.GetCurrentDirectory();
        if (install is null)
        {
            Console.WriteLine("INCONCLUSIVE harness: no Nuclear Option install found; pass --game-dir <dir> or set NUCLEAR_OPTION_DIR");
            return 2;
        }

        if ((cwd + Path.DirectorySeparatorChar).StartsWith(Path.GetFullPath(install).TrimEnd('\\') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"INCONCLUSIVE harness: the current directory {cwd} is inside the game install; run the queue from the mod repo");
            return 2;
        }

        string folder = RunQueue.Folder(cwd, file), state = Path.Combine(folder, RunQueue.StateFile);
        if (RunQueue.StopRequested(folder))
        {
            Console.WriteLine($"INCONCLUSIVE setup: {Path.Combine(folder, RunQueue.StopFile)} is left from an earlier stop; delete it to run the queue");
            return 2;
        }

        AgenticRoot();
        Directory.CreateDirectory(folder);
        using var held = TakeQueueLock(folder);
        if (held is null)
        {
            Console.WriteLine($"INCONCLUSIVE setup: the queue in {folder} is already running in another process");
            return 2;
        }

        List<QueueRun> done;
        try
        {
            done = RunQueue.ParseState(File.Exists(state) ? File.ReadAllText(state) : null, file);
        }
        catch (Exception e) when (e is InvalidDataException or JsonException)
        {
            Console.WriteLine($"INCONCLUSIVE setup: {state}: {e.Message}");
            return 2;
        }

        if (sharing is not null)
        {
            var refused = RunQueue.NotRun(RunQueue.Lines(ReadQueueFile(file)), rerun ? [] : done.Where(r => r.Folder.Length > 0).ToList()).Where(l => l.Error is null)
                .Select(l => (l.Number, Why: sharing.Refusal(RunQueue.ScenarioPath(file, l), l.Flags))).Where(l => l.Why is not null).ToList();
            if (refused.Count > 0)
            {
                var why = refused.Select(l => $"INCONCLUSIVE setup: line {l.Number}: {l.Why}; nothing was launched").ToList();
                if (receipt)
                {
                    File.AppendAllLines(Path.Combine(folder, RunQueue.OutputFile), why);
                    why = [$"INCONCLUSIVE setup: {why.Count} queue line(s) can't share the PC, so nothing was launched; see {Path.Combine(folder, RunQueue.OutputFile)}"];
                }

                why.ForEach(Console.WriteLine);
                return 2;
            }
        }

        Session.CommandFolder = folder;
        SharedPc? share = null;

        string? Busy()
        {
            if (sharing is null) return RunQueue.PcBusy(stopIfRunning, Game.ProcessPids, Game.SteamRunningAppId);
            try
            {
                if (SharedPc.WithGames(share, games => RunQueue.PcBusy(stopIfRunning, Game.ProcessPids, Game.SteamRunningAppId, games)) is { } busy) return busy;
                share ??= SharedPc.Join(Session.Run, "", null, sharing.Preflight, Console.Error.WriteLine, folder);

                // Every line left would be refused for it, one after another.
                using var held = SharedPc.Lock();
                return PrefsGuard.Blocked(share.Dir);
            }
            catch (HarnessException e)
            {
                return e.Message;
            }
        }

        int skipped = rerun ? 0 : done.Count(r => r.Folder.Length > 0);
        if (!receipt) Console.WriteLine($"queue folder {folder}: a {RunQueue.StopFile} file there ends the queue before its next run"
            + (skipped > 0 ? $"; {skipped} line(s) already ran and are skipped" : ""));
        string? prepared = null;
        var saved = done;
        string? lastRead = null;
        (List<QueueRun>, string?) Drive() => RunQueue.Drive(done, () => lastRead = ReadQueueFile(file), () => RunQueue.StopRequested(folder), () => cancelled,
            line =>
            {
                prepared = null;
                Console.WriteLine($"[line {line.Number}] {line.Text}{string.Concat(line.Flags.Select(f => " " + f))}");
                if (line.Error is { } error)
                {
                    Console.WriteLine($"INCONCLUSIVE setup: line {line.Number}: {error}");
                    return ("", new Verdict(Outcome.Inconclusive, $"setup: line {line.Number}: {error}"));
                }

                string runDir = "";
                var verdict = run(RunQueue.ScenarioPath(file, line), line.Flags, (dir, launched) =>
                    {
                        if (launched) runDir = dir;
                        else prepared = dir;
                    }, share)
                    ?? new Verdict(Outcome.Inconclusive, receipt ? $"setup: refused before launch; see {RunQueue.OutputFile}"
                        : "setup: refused before launch; the queue's output above says why");
                share?.BetweenRuns();
                return (runDir, verdict);
            },
            runs =>
            {
                File.WriteAllText(state + ".tmp", RunQueue.StateJson(file, runs));
                File.Move(state + ".tmp", state, overwrite: true);
                saved = runs;
            },
            Busy, stopOnFailure, () => prepared, rerun);

        string? note = null;
        (List<QueueRun>, string?) DriveAndLeave()
        {
            try
            {
                var (ran, why) = Drive();
                note = share?.Leave(r => why = $"The queue's cleanup had a problem: {r.Detail} {why}".TrimEnd()).GetValueOrDefault(RunEnding.RestoreNote) as string;
                return (ran, why);
            }
            finally
            {
                share?.Dispose();
            }
        }

        var (runs, stopped) = receipt ? RunQueue.LogOutput(folder, DriveAndLeave) : DriveAndLeave();
        string summary = RunQueue.Summary(file, runs, stopped) + (note is null ? "" : Environment.NewLine + note + Environment.NewLine);
        File.WriteAllText(Path.Combine(folder, RunQueue.SummaryFile), summary);
        if (receipt) Console.Write(RunQueue.Receipt(folder, saved, stopped, done, () => stopped is null ? lastRead! : ReadQueueFile(file), lastRead));
        else
        {
            Console.WriteLine(summary);
            Console.WriteLine(Path.Combine(folder, RunQueue.SummaryFile));
        }
        return RunQueue.ExitCode(runs, stopped is not null);
    }

    /// <summary>Prints why a launch is refused, if it is.</summary>
    static bool Refused(string? why)
    {
        if (why is not null) Console.Error.WriteLine(why);
        return why is not null;
    }

    /// <summary>The queue's options with one line's run flags (<see cref="RunQueue.RunFlags"/>, merged with the queue's) setting what they set.</summary>
    static RunOptions LineOptions(RunOptions queue, List<string> flags)
    {
        string[] args = ["run", "", .. flags];
        return queue with
        {
            Speed = SpeedPlan.ParseFlag(args).Flag, Uncapped = CliArguments.Has(args, "uncapped"), Steam = CliArguments.Has(args, "steam"), GameArgs = CliArguments.GameArgs(args),
            NoRawInput = CliArguments.Has(args, "no-rawinput"),
            NoActivate = CliArguments.NoActivate(args), Sound = CliArguments.Has(args, "sound"), Potato = CliArguments.Has(args, "potato") || CliArguments.Has(args, "headless"),
            Headless = CliArguments.Has(args, "headless"), Seed = CliArguments.Seed(args),
        };
    }

    /// <summary>The queue file's text, read again for a short while when its writer holds it open without sharing.</summary>
    static string ReadQueueFile(string file)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return File.ReadAllText(file);
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(250);
            }
        }
    }

    /// <summary>The queue folder's lock, held open for the whole queue so a second process on the same queue is refused; null when another holds it.</summary>
    static FileStream? TakeQueueLock(string folder)
    {
        try
        {
            return new FileStream(Path.Combine(folder, "queue.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException)
        {
            return null;
        }
    }

    internal static Verdict Execute(Scenario scenario, RunOptions options)
    {
        try
        {
            return Run(scenario, options);
        }
        catch (HarnessException e)
        {
            Console.WriteLine("INCONCLUSIVE harness: " + e.Message);
            return new Verdict(Outcome.Inconclusive, "harness: " + e.Message);
        }
    }

    static Verdict Run(Scenario scenario, RunOptions options)
    {
        string? batchDir = Environment.GetEnvironmentVariable(BatchRun.DirVariable);
        if ((batchDir is not null || options.Share) && BatchRun.Refusal(scenario, options.Headless) is { } why)
        {
            string reason = $"setup: {scenario.Name} can't {(options.Share ? "share the PC" : "run in a batch")}: {why}";
            Console.WriteLine("INCONCLUSIVE " + reason);
            return new Verdict(Outcome.Inconclusive, reason);
        }

        if (!File.Exists(FrameworkDll))
        {
            throw new HarnessException($"{FrameworkDll} is missing; build with pwsh ./build/Build.ps1");
        }

        string gameDir = Game.FindGameDir(options.GameDir);
        string cwd = Directory.GetCurrentDirectory();
        if ((cwd + Path.DirectorySeparatorChar).StartsWith(Path.GetFullPath(gameDir).TrimEnd('\\') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new HarnessException($"the current directory {cwd} is inside the game install; run from the mod repo, since BepInEx would load the run folders' plugin copies");
        }

        if (scenario.Plugins.Concat(scenario.Peers.SelectMany(p => p.Plugins))
            .FirstOrDefault(p => (cwd + Path.DirectorySeparatorChar).StartsWith(p.Location + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) is { } inside)
        {
            throw new HarnessException($"the current directory {cwd} is inside the plugins entry {inside.Source}; run from the mod repo root, or the run folder is copied into its own profile");
        }

        string kind = options.Launch ? Session.Launch : Session.Run;
        bool live = scenario.Tier == Profile.Live, group = scenario.Peers.Count > 0;
        if (group && options.SteamMp)
        {
            throw new HarnessException("--steam-mp cannot be combined with scenario peers; a loopback group keeps its own rules");
        }

        // Steam starts one copy of a game per account, so in a group only the host could go through it and its peers would
        // run under two launch kinds on one GPU.
        if (GroupRun.SteamRefusal(group, options.Steam) is { } steam)
        {
            throw new HarnessException(steam);
        }

        if (group && options.Launch)
        {
            throw new HarnessException("launch boots a single-player scenario; run a group with no-agentic run");
        }

        // A batch's members and a group's windowed peers tile the monitor as normal windows a person can see and move, so none is
        // minimized, and focus is handed back whenever one takes it, as with --show.
        var batchTile = options.Headless ? null : BatchRun.Tile();
        if (batchTile is not null || group && scenario.Peers.Count(p => !p.Headless) > 1)
        {
            options = options with { Show = true };
        }

        var speed = SpeedPlan.Choose(scenario, options.Speed, joined: options.Join is not null);
        if (GroupRun.SpeedRefusal(group, speed) is { } groupSpeed)
        {
            throw new HarnessException(groupSpeed);
        }

        int sampleHz = SpeedPlan.SampleHz(scenario, speed.Speed);

        // A batch member: the batch holds the session and ran the preflight. A shared run is one whose batch is the shared session,
        // which it joins here and leaves below.
        // A queue's run plays under the queue's own registration.
        string? sharedMission = scenario.BuiltIn ? null : scenario.MissionName;
        void SharedPreflight(IReadOnlyCollection<int> siblings) => Game.Preflight(gameDir, live, options.Steam, siblings);
        options.QueueShare?.Next(scenario.Name, sharedMission, SharedPreflight);
        using var joined = options.Share && options.QueueShare is null ? SharedPc.Join(kind, scenario.Name, sharedMission, SharedPreflight, Console.Error.WriteLine) : null;
        var share = options.QueueShare ?? joined;
        batchDir = share?.Dir ?? batchDir;
        string member = share?.Name ?? Environment.GetEnvironmentVariable(BatchRun.MemberVariable) ?? "";
        if (batchDir is not null && !scenario.BuiltIn)
        {
            scenario = scenario with { MissionName = $"{scenario.MissionName} {member}" };
        }

        using var session = batchDir is null ? Session.Take(kind, marker => Interactive.Recover(marker, Console.WriteLine)) : null;
        if (batchDir is null)
        {
            Game.Preflight(gameDir, live, options.Steam);
        }

        if (!options.Headless && (group ? options.Resolution : options.Window) is { } requested)
        {
            IReadOnlyList<Display> displays = options.Monitor is { } monitor ? [monitor] : WindowLayout.Displays();
            if (displays.Count > 0 && !displays.Any(d => requested.Width <= d.Bounds.Width && requested.Height <= d.Bounds.Height))
            {
                string sizes = string.Join(", ", displays.Select(d => $"{d.Bounds.Width}x{d.Bounds.Height}").Distinct());
                string targetMonitor = options.Monitor is null ? "any detected monitor" : "the selected monitor";
                string captureSizes = string.Join(", ", displays.Select(d =>
                    $"{Math.Min(requested.Width, d.Bounds.Width)}x{Math.Min(requested.Height, d.Bounds.Height)}").Distinct());
                Console.Error.WriteLine($"warning: requested window {requested.Width}x{requested.Height} does not fit {targetMonitor} ({sizes}). "
                    + $"If Unity clamps the window to the monitor, expect screenshots at {captureSizes}. Use a --resolution that fits the monitor.");
            }
        }

        // Built-in missions load from the game's data. Joined clients load the host's mission.
        string runDir = share?.Marker.Run ?? (batchDir is null ? RunFolder(scenario.Name) : Path.Combine(batchDir, $"{member}-{scenario.Name}")), missionFolder = scenario.BuiltIn || options.Join is not null ? "" : Game.MissionFolder(scenario.MissionName);
        string missionArg = scenario.BuiltIn ? scenario.MissionName : Path.GetFileName(missionFolder);
        using var membership = batchDir is null || share is not null ? null : Session.HoldBatch(batchDir, recovering: false);
        if (batchDir is not null && !(Session.ReadMarker() is { } batch && batch.Run == batchDir &&
            batch.BatchMissions is { } missions && (missionFolder.Length == 0 || missions.Contains(missionFolder))))
        {
            throw new HarnessException($"{missionFolder} is not in the batch's session marker; check whether the scenario changed after the batch started");
        }

        // Refused before the marker names it: a dead session's recovery deletes the marker's mission folder, and Session.Take
        // has already recovered any, so a folder here is one no run made.
        if (Directory.Exists(missionFolder))
        {
            throw new HarnessException($"{missionFolder} already exists and no session owns it; remove it by hand");
        }

        Directory.CreateDirectory(runDir);
        RunPrune.ExpireTacview(Path.GetDirectoryName(share is null ? batchDir ?? runDir : runDir)!, DateTime.UtcNow);
        session?.Write(new SessionMarker(kind, runDir, missionFolder, LiveGameDir: live ? gameDir : null));
        options.OnAttempt?.Invoke(runDir, false);
        StepResult? OperatorStop() => options.Launch ? null : Session.OperatorStop(runDir, share is null ? batchDir : null);
        bool Cancelled() => cancelled || batchDir is not null && File.Exists(Path.Combine(batchDir, BatchRun.CancelFile));

        var peers = GroupRun.Peers(scenario, runDir);
        var host = peers[0];
        string repo = Repo(scenario.RepoDir);
        var gameArgs = Game.LaunchArgs(options.GameArgs ?? [], options.NoRawInput);
        var record = new Dictionary<string, object?>
        {
            ["scenario"] = scenario.Name, ["tier"] = scenario.Tier, ["game_dir"] = gameDir, ["game_build"] = Game.Build(gameDir),
            ["framework"] = Protocol.PluginVersion, ["mission"] = scenario.BuiltIn ? ScenarioFile.BuiltIn + scenario.MissionName : scenario.MissionFile, ["repo"] = repo, ["steam_mp"] = options.SteamMp,
            ["launch_kind"] = options.Launch ? "launch" : "run", ["launched_by"] = options.Steam ? LaunchedBy.Steam : LaunchedBy.Direct,
            ["share"] = options.Share, ["game_args"] = gameArgs, ["potato"] = options.Potato, ["headless"] = options.Headless, ["seed"] = options.Seed,
            ["join"] = options.Join is { } joinTarget ? JoinRules.RecordKind(joinTarget) : null,
        };
        if (options.Tacview) record["tacview"] = Array.Empty<string>();
        var results = new List<StepResult>();
        var progress = options.Digest ? TextWriter.Null : Console.Out;
        var artifacts = new Dictionary<string, ArtifactManifest>();
        var artifactLines = new List<string>();
        record["artifacts"] = artifacts;
        record["artifact_lines"] = artifactLines;
        void Report(StepResult r)
        {
            results.Add(r);
            progress.WriteLine(RunEnding.StepLine(r));
        }

        // The game asks for the foreground about 3 s after launch whatever the flags; Windows grants it or, for a game
        // launched from a background shell, often refuses and leaves the window up behind. So the runner minimizes the window
        // without activating another, and hands focus back the moment the game takes it; with --show, or on a monitor with no
        // other app's window (alone), it hands focus back alone. Both act until the steps start, and the first time after
        // that if they haven't yet; a later grab is a person's click. run.json records every move of the foreground between
        // the game and other apps (Game.ForegroundWatch), never which app: that would log what the person at the PC was
        // doing.
        var focusTimes = new List<double>();
        var foreground = new List<string>();
        Game.ForegroundWatch? foregroundWatch = null;
        var focus = new Dictionary<string, object?>
        {
            ["window"] = options.Show ? "shown" : "minimized",
            [options.Show ? "handed_back_s" : "minimized_s"] = focusTimes, ["refused"] = 0,
            ["foreground"] = foreground,
        };
        record["focus"] = focus;

        // Runs go on with the PC locked; the lock is sampled with the focus, so a blank screenshot or a stall is explained.
        var lockChanges = new List<string>();
        bool locked = false;
        record["lock_changes"] = lockChanges;

        var trace = host.Trace;
        void WriteRecord()
        {
            // The foreground watch writes focus from its own thread.
            lock (focus)
            lock (foreground)
            {
                File.WriteAllText(Path.Combine(runDir, Runs.Record), JsonSerializer.Serialize(record, Runs.Json));
            }
        }

        var missionsBefore = Game.MissionNames();
        bool missionOwned = false, handedOff = false;
        Process? game = null;
        Interpreter? interpreter = null;
        var started = DateTime.UtcNow;
        var launched = new List<Dictionary<string, object?>>();
        var games = new List<RunGame>();
        record["games"] = games;
        int udp = group ? GroupRun.FreeUdpPort() : 0;
        try
        {
            foreach (var peer in peers.Where(p => !p.Bare))
            {
                var profile = live ? LiveInstall.Prepare(runDir, gameDir, FrameworkDll, scenario.Plugins, scenario.Config,
                        scenario.Steps.Where(s => s.Kind is CommandNames.Config or StepKinds.Slices).SelectMany(s => s.Args).Where(a => a.StartsWith(CommandArgs.Guid + "=")).Select(a => a[(CommandArgs.Guid.Length + 1)..]))
                    : Profile.Build(peer.Dir, gameDir, FrameworkDll, peer.Spec.Plugins, peer.Spec.Tier, peer.Spec.Config);
                peer.Entries = profile.Entries;
                peer.BepInExLog = live ? Path.Combine(gameDir, "BepInEx", Runs.LogOutput) : Profile.LogOutput(peer.Dir);
                var manifest = ArtifactManifest.Capture(profile, Path.Combine(live ? Path.Combine(gameDir, "BepInEx") : Profile.BepInExDir(peer.Dir), "plugins"));
                artifacts[group ? peer.Name : "own"] = manifest;
                artifactLines.AddRange(manifest.Lines().Select(line => group ? $"{peer.Name}: {line}" : line));
                peer.Channel = new Channel(Channel.FreePort());
                if (peer == host)
                {
                    record["config"] = scenario.Config;
                    record["plugins"] = profile.Entries;
                    record["mirrored"] = profile.Mirrored;
                    record["replaced"] = profile.Replaced;
                    record["outputs"] = profile.Outputs;
                    record["install_writes"] = profile.Written;
                }

                foreach (var (installed, swap) in profile.Replaced)
                {
                    progress.WriteLine($"{swap.By} replaces the installed plugins/{installed} ({(swap.Guid.Length > 0 ? "same GUID " + swap.Guid : "same addon")}: {swap.InstalledVersion} installed, {swap.BuildVersion} built)");
                }
            }

            WriteRecord();
            missionOwned = missionFolder.Length > 0 && !Directory.Exists(missionFolder);
            string? installedMission = missionFolder.Length > 0 ? Game.InstallMission(scenario.MissionFile, missionFolder, scenario.Aircraft, scenario.Livery, scenario.Wind, batchDir) : null;

            Game.ClearJoinFiles(options.Join, target: true);

            // A group's peers share its run token, the host's password and HMAC key, and its UDP port on loopback (decision 11).
            string token = Guid.NewGuid().ToString("N");
            foreach (var peer in peers.Where(p => group && !p.Bare))
            {
                GroupRun.WritePeerFile(peer, token, udp, peers.Count, scenario.Lag);
            }

            // A launch session has no end time to give -closeafter: the plugin's idle watchdog ends one nobody calls. Physical
            // input is locked in every run and session (decision 7), unless launch --input leaves it on for a person to take over.
            // Truth records are written only for a scenario whose steps read truth paths (decision 5). A group's peers run at 60 fps, which several
            // rendered processes need, unless a slices step measures frame times.
            bool inputOn = options.Launch && !options.Stage && options.Input;
            Rect? hostArea = options.Monitor?.Work;
            var windowed = peers.Where(p => !p.Spec.Headless).ToList();
            var hostWindow = windowed.Count == 1 ? options.Resolution : null;
            var frame = WindowLayout.Frame();
            Rect? Tile(RunPeer peer) => peer.Spec.Headless ? null
                : group ? windowed.Count > 1 ? WindowLayout.TiledClient(hostArea ?? WindowLayout.WorkArea(IntPtr.Zero), windowed.IndexOf(peer), windowed.Count, frame, null) : null
                : batchTile is { } cell ? WindowLayout.TiledClient(WindowLayout.WorkArea(IntPtr.Zero), cell.Index, cell.Count, frame, options.Resolution) : null;
            // A mod registers its units after the main menu loads, so the host's start, or a joined client's join, waits for every
            // unit type the mission places (only the host loads it), the player's aircraft, and every key the ready gate will look
            // for. A joined run installs no mission, so it reads the mission file its scenario names as it stands.
            string? missionJson = installedMission ?? (File.Exists(scenario.MissionFile) ? File.ReadAllText(scenario.MissionFile) : null);
            var missionTypes = missionJson is null ? new List<string>() : MissionLint.UnitTypes(missionJson);
            foreach (var peer in peers.Where(p => !p.Bare))
            {
                File.WriteAllLines(Path.Combine(peer.Dir, Protocol.AwaitKeysFileName),
                    peer.Entries.Where(e => e.IsContent).SelectMany(e => e.Keys!).Concat(peer == host ? missionTypes : new List<string>()).Prepend(scenario.Aircraft).OfType<string>().Distinct());
            }

            List<string> Args(RunPeer peer, bool recorded = false) => new IEnumerable<string>?[]
            {
                ["--doorstop-enabled", "true", "--doorstop-target-assembly", FrameworkDll],
                peer.Bare ? null : [Protocol.LaunchFlag, peer.Dir, Protocol.BepInExFlag, live ? Path.Combine(gameDir, "BepInEx") : Profile.BepInExDir(peer.Dir)], peer.Bare || inputOn ? null : [Protocol.LockInputFlag], !peer.Bare && scenario.ReadsTruth ? [Protocol.TruthFlag] : null,
                !peer.Bare && sampleHz != Protocol.TraceHz ? [Protocol.SampleHzFlag, $"{sampleHz}"] : null,
                options.Sound ? [Protocol.SoundFlag] : null,
                !peer.Bare && options.NoActivate ? [Protocol.NoActivateFlag] : null, !peer.Bare && options.Potato ? [Protocol.PotatoFlag] : null, !peer.Bare && options.Headless ? [Protocol.HeadlessFlag] : null,
                peer.Spec.SpawnAt is { } spawnAt ? [Protocol.SpawnAtFlag, spawnAt] : null,
                peer.Bare ? null : Game.ThrottleArgs(scenario.ThrottleRelative, scenario.ThrottleNegative),
                !peer.Bare && options.Units is { } units ? [Protocol.ImperialFlag, units == "imperial" ? "1" : "0"] : null,
                !peer.Bare && options.Seed is { } seed ? [Protocol.SeedFlag, seed.ToString(System.Globalization.CultureInfo.InvariantCulture)] : null,
                peer.Channel is null ? null : ["-ServerRemoteCommands", $"{peer.Channel.Port}"],
                group ? GroupRun.NetArgs(peer, missionArg, udp, token, scenario.Lag is not null)
                    : Game.SessionNetArgs(options.SteamMp, recorded ? Game.RecordedJoin(options.Join) : options.Join, missionArg, scenario.HideJoinNotice),
                options.Launch ? null : ["-closeafter", $"{(int)scenario.TimeoutS + 60}"], ["-screen-fullscreen", "0"],
                // The game keeps the menu's 60 fps cap into a mission unless told otherwise, so a launch measured from
                // outside, such as by PresentMon, asks for --uncapped.
                options.Uncapped || scenario.Steps.Any(s => s.Kind is CommandNames.Perf or StepKinds.Slices) ? ["-limitframerate", $"{Interpreter.UncappedFrameRate}"] : group || batchDir is not null ? ["-limitframerate", "60"] : null,
                peer.Spec.Headless ? ["-batchmode", "-nographics"]
                    : Tile(peer) is { } tile ? ["-screen-width", $"{tile.Width}", "-screen-height", $"{tile.Height}"]
                    : (group ? hostWindow ?? WindowLayout.TiledClient(hostArea ?? WindowLayout.WorkArea(IntPtr.Zero), windowed.IndexOf(peer), windowed.Count, default, null).Size : options.Window) is { } size
                    ? ["-popupwindow", "-screen-width", $"{size.Width}", "-screen-height", $"{size.Height}"] : ["-screen-width", "1280", "-screen-height", "720"],
                ["-logFile", Path.Combine(peer.Dir, Runs.PlayerLog)],
                ["-crash-report-folder", Path.Combine(peer.Dir, Runs.Crashes)],
                options.Tacview && peer == host ? ["-RecordTacview", Path.Combine(runDir, "tacview")] : null,
                gameArgs,
            }.OfType<IEnumerable<string>>().SelectMany(a => a).ToList();
            record["args"] = Args(host, recorded: true);
            if (group)
            {
                record["peers"] = launched;
            }

            record["input"] = inputOn ? "on" : "locked";
            record["truth"] = scenario.ReadsTruth;
            var placed = new List<string>();
            Rect? target = options.Monitor is { } display && !group ? WindowLayout.Centered(display.Bounds, options.Window!.Value) : null;
            if (options.Monitor is { } chosen)
            {
                record["monitor"] = new Dictionary<string, object?> { ["device"] = chosen.Device, ["bounds"] = chosen.Bounds.ToString(), ["window"] = target?.ToString(), ["placed"] = placed };
            }

            var previousWindow = Game.GetForegroundWindow();

            if (Cancelled())
            {
                throw new HarnessException("cancelled before launch");
            }

            // The host first: each client launches once every peer before it has passed its gate (Interpreter.Run).
            void Launch(RunPeer peer)
            {
                var args = Args(peer);
                var ours = peers.Where(p => p.Game is not null).Select(p => p.Game!.Id).ToList();
                var asked = Stopwatch.StartNew();
                Process Start(IReadOnlyCollection<int> siblings)
                {
                    peer.Prefs = new PrefsGuard(batchDir ?? runDir, peer.Dir, mayLaunch: () =>
                    {
                        // A group's peers share a runner: the peer before this one settles here, since nothing else ticks while this waits.
                        if (PrefsTick()) throw new HarnessException("a game of this run wrote into the player's PlayerPrefs, so no other was launched");
                        if (Cancelled()) throw new HarnessException("cancelled before launch");
                        if (OperatorStop() is not null) throw new OperationCanceledException();
                        Game.RefuseOwnerGame([.. ours, .. siblings]);
                    });
                    peer.LaunchWait = asked.Elapsed;
                    return peer.Prefs.AwaitCopy(Game.Launch(gameDir, args, options.Steam, () => options.OnAttempt?.Invoke(runDir, true)), options.Steam);
                }
                peer.Game = share is not null ? share.Launch(peer.Channel!.Port, Start) : batchDir is null ? Start([]) : BatchRun.LaunchMember(batchDir, Start);
                if (peer == host)
                {
                    game = peer.Game;
                    session?.SetGame(game.Id, peer.Channel!.Port);
                    record["pid"] = game.Id;
                }
                else
                {
                    session?.Write(session.Marker! with { ClientPids = peers.Skip(1).Where(p => p.Game is not null).Select(p => p.Game!.Id).ToArray() });
                }

                // Written at once, so a live run's run.json names its games.
                games.Add(RunGame.Launched(group ? peer.Name : null, peer.Game));
                WriteRecord();

                if (group)
                {
                    launched.Add(new() { ["name"] = peer.Name, ["role"] = peer.Spec.Role, ["tier"] = peer.Spec.Tier, ["pid"] = peer.Game.Id, ["plugins"] = peer.Entries, ["args"] = args, ["audio"] = peer.Audio });
                }

                progress.WriteLine($"launched pid {peer.Game.Id}{(group ? $" ({peer.Name})" : "")}, run folder {runDir}");
            }

            // The empty-monitor rule, checked once, as soon as the host's window shows; the group's own games are no other app.
            // Null under --show and until then.
            bool? alone = null;
            bool? MonitorEmpty()
            {
                if (alone is null && !options.Show && game is { HasExited: false }
                    && WindowLayout.MonitorEmpty(Game.MainWindow(game), peers.Where(p => p.Game is not null).Select(p => p.Game!.Id).ToHashSet()) is { } empty)
                {
                    alone = empty;
                    if (empty)
                    {
                        focus["window"] = "restored on an empty monitor";
                        focus["handed_back_s"] = focusTimes;
                        focus.Remove("minimized_s");
                    }
                }

                return alone;
            }

            // A group's windows, and a batch member's, take their cells as they appear: a tiled window's client area is moved and
            // sized onto its cell, a group's only window is sized and moved onto the host's monitor.
            void PlaceWindows()
            {
                foreach (var peer in windowed.Where(p => !p.Placed && p.Game is { HasExited: false }))
                {
                    var window = Game.MainWindow(peer.Game!);
                    if (window != IntPtr.Zero)
                    {
                        hostArea ??= WindowLayout.WorkArea(window);
                        if (Tile(peer) is { } tile)
                        {
                            WindowLayout.PlaceClient(window, tile);
                        }
                        else
                        {
                            WindowLayout.Place(window, hostWindow is { } size
                                ? WindowLayout.Centered(options.Monitor?.Bounds ?? WindowLayout.MonitorBounds(window), size)
                                : WindowLayout.TiledClient(hostArea.Value, windowed.IndexOf(peer), windowed.Count, default, null));
                        }

                        peer.Placed = true;
                    }
                }
            }

            // Each game shows once where its PlayerPrefs writes land, and by when: a framework peer before its trace starts, a bare
            // one before the steps. One that doesn't keep to its private copy ends the run, and what it wrote goes back at once.
            // Returns whether one didn't.
            bool PrefsTick()
            {
                bool leaked = false;
                foreach (var peer in peers.Where(p => p.Prefs is not null && p.Game is not null))
                {
                    bool marked = peer.Bare ? interpreter?.Ready == true : peer.Trace.Header is not null;
                    if (peer.Prefs!.Leak(peer.Game!.Id, marked) is { } leak)
                    {
                        peers.Where(p => p.Game is { HasExited: false }).Reverse().ToList().ForEach(p => p.ExitCause = RunEnding.Kill(p.Game!));
                        Report(new StepResult(StepKinds.Gate, "player settings", Outcome.Inconclusive, null, "harness: " + peer.Prefs.PutBack(leak)));
                        peer.Prefs = null;
                        leaked = true;
                    }
                    else if (peer.Prefs.Shown(peer.Game.Id))
                    {
                        peer.Prefs.Settle();
                        peer.Prefs = null;
                    }
                }

                return leaked;
            }

            // A group's windows are placed and go down unless the monitor is empty, every peer's audio sessions are read (never
            // set) into run.json, and the game port's binds are read from outside on every tick from the host's launch on, through
            // every gate's wait: the port held anywhere but the bind patch's address kills every process of the group.
            void GroupTick()
            {
                foreach (var bare in peers.Where(p => p.Bare && p.Game is not null))
                {
                    GroupRun.TickBare(bare, started);
                }

                AudioSession.Look(peers);
                PlaceWindows();

                lock (focus)
                {
                    foreach (var peer in peers.Where(p => p.Placed && !p.Minimized && p.Game is { HasExited: false } && MonitorEmpty() == false))
                    {
                        peer.Minimized = Game.Minimize(peer.Game!) == true;
                    }
                }

                if (GroupRun.OutsideBind(udp) is { } bind)
                {
                    peers.Where(p => p.Game is { HasExited: false }).Reverse().ToList().ForEach(p => p.ExitCause = RunEnding.Kill(p.Game!));
                    record["bind_violation"] = bind;
                    Report(new StepResult(StepKinds.Gate, "loopback", Outcome.Inconclusive, null, $"harness: {bind}; every process of the group was killed"));
                }
            }

            Game.KeepAwake(true);
            started = DateTime.UtcNow;
            DateTime lastFocusAction = DateTime.MinValue;
            // Called from the tick and, the moment the game takes the foreground, from the foreground watch's thread (grab), which
            // acts at once: the tick can wait seconds on a ready request while the game's main thread loads, when the game makes
            // its grab. A group's client that takes the foreground has it handed back too.
            void FocusAct(Process game, int pid, double elapsed, bool grab)
            {
                var front = peers.FirstOrDefault(p => p.Game?.Id == pid)?.Game;
                bool show = options.Show || MonitorEmpty() == true;
                bool due = front is not null || !show;
                bool? done = null;
                // Once the owner has taken over, the window and its focus are theirs.
                if (due && interpreter?.TakenOver != true && (interpreter?.FirstStepT is null || focusTimes.Count == 0) && (grab || (DateTime.UtcNow - lastFocusAction).TotalSeconds > 1))
                {
                    if (show)
                    {
                        done = Game.HandBackFocus(front!, previousWindow);
                    }
                    else
                    {
                        // SW_SHOWMINNOACTIVE leaves a game that holds the foreground holding it, minimized, so its focus is handed back first.
                        bool? handed = front is null ? null : Game.HandBackFocus(front, previousWindow);
                        bool? minimized = Game.Minimize(game);
                        done = handed == false || minimized == false ? false : handed ?? minimized;
                    }

                    if (done is not null)
                    {
                        lastFocusAction = DateTime.UtcNow;
                    }
                }

                if (done == true)
                {
                    focusTimes.Add(elapsed);
                }
                else if (done == false)
                {
                    focus["refused"] = (int)focus["refused"]! + 1;
                }
            }

            string holder = "";
            void NoteForeground(int pid, string how = "")
            {
                string now = pid == 0 ? "none" : pid == game?.Id ? "the game" : "other";
                lock (foreground)
                {
                    if (now != holder)
                    {
                        holder = now;
                        foreground.Add($"{Math.Round((DateTime.UtcNow - started).TotalSeconds, 1)} {now}{how}");
                    }
                }
            }

            void ForegroundMoved(int pid)
            {
                NoteForeground(pid);
                if (pid != 0 && game is { } launched && peers.Any(p => p.Game?.Id == pid))
                {
                    lock (focus)
                    {
                        FocusAct(launched, pid, Math.Round((DateTime.UtcNow - started).TotalSeconds, 1), grab: true);
                    }
                }
            }

            ForegroundMoved(Game.ForegroundPid());
            foregroundWatch = new Game.ForegroundWatch(ForegroundMoved);
            DateTime? markSeen = null;
            DateTime lastPlaced = DateTime.MinValue;
            interpreter = new Interpreter(scenario, peers, options.Launch && !options.Stage ? DateTime.MaxValue : started.AddSeconds(scenario.TimeoutS),
                () =>
                {
                    if (group)
                    {
                        GroupTick();
                    }
                    else if (batchTile is not null)
                    {
                        PlaceWindows();
                    }

                    if (game is null)
                    {
                        return;
                    }

                    PrefsTick();
                    double elapsed = Math.Round((DateTime.UtcNow - started).TotalSeconds, 1);
                    int pid = Game.ForegroundPid();

                    if (Game.SessionLocked() is { } lockedNow && lockedNow != locked)
                    {
                        locked = lockedNow;
                        lockChanges.Add($"{(lockedNow ? "locked" : "unlocked")} at {elapsed} s");
                    }

                    // --monitor: the window is moved onto its monitor whenever it sits anywhere else or at another size, until the
                    // steps start (a later move is a person's); run.json's placed says when and from where.
                    if (target is { } want && interpreter?.FirstStepT is null && (DateTime.UtcNow - lastPlaced).TotalSeconds > 1
                        && Game.MainWindow(game) is var gameWindow && gameWindow != IntPtr.Zero && !Game.IsMinimized(game)
                        && WindowLayout.Bounds(gameWindow) is { } at && at != want)
                    {
                        lastPlaced = DateTime.UtcNow;
                        placed.Add($"{elapsed} s from {at}");
                        WindowLayout.Place(gameWindow, want);
                    }

                    lock (focus)
                    {
                        FocusAct(game, pid, elapsed, grab: false);
                    }

                    if (options.EndGameAfterMark is { } mark && !record.ContainsKey("ended_by_selftest"))
                    {
                        markSeen ??= trace.Records.Any(r => r.Kind == RecordKinds.Event && r.Text(RecordFields.Name) == EventNames.Mark
                            && r.Text(RecordFields.Label) == mark) ? DateTime.UtcNow : null;
                        if ((DateTime.UtcNow - markSeen)?.TotalSeconds > SelfTest.EndGameAfterS)
                        {
                            host.ExitCause = game.HasExited ? GameExit.Itself : GameExit.Killed;
                            game.Kill();
                            record["ended_by_selftest"] = $"killed pid {game.Id} {SelfTest.EndGameAfterS} s after the mark \"{mark}\"";
                        }
                    }
                },
                Report, Cancelled, speed: speed.Speed, stage: options.Stage, readyTimeoutS: options.Join is not null ? scenario.TimeoutS : null,
                operatorStop: OperatorStop, onHudUnits: units =>
                {
                    record["units"] = units;
                    WriteRecord();
                });
            interpreter.Run(Launch);
            // Before a staged hand-off brings the game to the front, which would read as a grab to undo.
            foregroundWatch.Dispose();
            // A hand-back Windows reports no move for, or reports after the watch stopped, would leave the game as the last holder.
            NoteForeground(Game.ForegroundPid(), ", read at the end");
            if (options.Launch && interpreter.Ready && (!options.Stage || interpreter.Completed && results.All(s => s.Outcome == Outcome.Pass)))
            {
                if (options.Stage)
                {
                    var reply = host.Channel!.Send(CommandNames.Handoff, Array.Empty<string>());
                    if (!reply.GetProperty(ReplyFields.Ok).GetBoolean())
                        throw new HarnessException("staging handoff refused: " + reply.GetProperty(ReplyFields.Refused).GetString());
                    Game.BringToFront(game!);
                    record["input"] = "on";
                }
                // The game stays up for call. What stop needs to judge the session later, in another process, goes into run.json.
                record["under_test"] = host.UnderTest.Select(u => new { u.Source, u.Guid, u.FramePrefixes });
                record["loaded"] = host.Loaded.Select(u => new { u.Source, u.Guid, u.FramePrefixes });
                record["plugin_lines"] = host.PluginLines;
                record["expected_errors"] = scenario.ExpectedErrors;
                WriteRecord();
                share?.HandOff();
                artifactLines.ForEach(Console.Error.WriteLine);
                using (var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true })
                {
                    stdout.WriteLine(JsonSerializer.Serialize(new { pid = game!.Id, port = host.Channel!.Port, run = runDir }, Runs.OneLine));
                }

                handedOff = true;
                return new Verdict(Outcome.Pass, "launched");
            }
        }
        catch (Exception e)
        {
            // The finally block still restores; the run still gets its verdict and story.
            Report(new StepResult(StepKinds.Gate, "setup", Outcome.Inconclusive, null, "harness: " + (e is HarnessException ? e.Message : e.ToString())));
        }
        finally
        {
            Game.KeepAwake(false);
            foregroundWatch?.Dispose();

            // A launch that reached ready leaves its game and mission to stop (or to the next command's recovery).
            if (!handedOff)
            {
                // A game the runner killed earlier has exited by the time it is stopped; it keeps the kill as its cause.
                string StopPeer(RunPeer peer)
                {
                    var (how, cause) = RunEnding.Stop(peer.Game, peer.Channel, peer.Dir);
                    peer.ExitCause ??= cause;
                    return how;
                }

                // The clients first, so a client's quit on a lost host doesn't log the end of the run as its error.
                if (group)
                {
                    // A framework peer that never wrote its trace header has no plugin to hear a quit and no bind patch (a stock
                    // -autoHost -socket UDP host binds every interface), so it is killed rather than waited on; a bind outside
                    // loopback kills the whole group, as GroupTick does.
                    bool outside = GroupRun.OutsideBind(udp) is not null;
                    peers.Where(p => p.Game is { HasExited: false } && (outside || (!p.Bare && p.Trace.Header is null))).Reverse().ToList().ForEach(p => p.ExitCause = RunEnding.Kill(p.Game!));
                    record["client_exits"] = peers.Skip(1).ToDictionary(p => p.Name, StopPeer);
                }

                record["exit"] = StopPeer(host);
                foreach (var g in games)
                {
                    var peer = peers.First(p => p.Game?.Id == g.Pid);
                    if (RunGame.Ended(peer.Game, peer.ExitCause!) is { } end)
                    {
                        g.Stamp(end);
                    }
                }

                foreach (var peer in peers.Where(p => p.Prefs is not null))
                {
                    if (peer.Prefs!.Changed())
                    {
                        Report(new StepResult(StepKinds.Gate, "player settings", Outcome.Inconclusive, null, "harness: " + peer.Prefs.PutBack("the game wrote into the player's PlayerPrefs")));
                    }

                    peer.Prefs.Settle();
                }

                record["duration_s"] = Math.Round((DateTime.UtcNow - started).TotalSeconds, 1);
                record["restore"] = share is not null ? share.EndRun(Report) : session is null
                    ? BatchRun.RestoreMember(batchDir!, missionOwned ? missionFolder : null, Report)
                    : RunEnding.Restore(session.Release, session.Marker! with { Mission = missionOwned ? missionFolder : "" }, missionsBefore, Report);
                RunEnding.Collect(runDir, Report);
                RunPrune.NoteTacview(runDir, record);
            }

            Game.ClearJoinFiles(options.Join, target: false);
        }

        // Recorded before the judging, so a run whose judging throws still says what its restore did.
        WriteRecord();
        trace.ReadNew();
        var underTest = peers.SelectMany(p => p.UnderTest).ToList();
        var gameExit = RunGame.UnexpectedExit(games, runDir, scenario.Peers);
        bool judged = gameExit is null && Verdict.JudgesExpectedErrors(results, scenario.Steps.Count);
        var noise = peers.Where(p => p.NeedsLog).SelectMany(p => RunEnding.JudgeLogs(p.Dir, p.UnderTest, p.Loaded, scenario.ExpectedErrors, judged, r => Report(group ? r with { Label = $"{p.Name}: {r.Label}" } : r))).ToList();
        var verdict = Verdict.Decide(results, scenario.Steps.Count, interpreter?.OutsideTouches() ?? new(), scenario.Measure, gameExit);
        double focused = RunEnding.FocusedSeconds(trace.Records);
        RunEnding.CompressTraces(peers.Select(p => p.Dir), results, verdict.Reason);
        var files = RunEnding.Files(runDir, verdict: true);
        string tested = string.Join(", ", underTest.Select(u => u.Source).Distinct());
        var speedReport = SpeedPlan.Report(speed, sampleHz, trace.Records,
            headlessHelps: !options.Headless && !options.Stage && SpeedPlan.HeadlessHelps(Session.Command!, scenario));
        var summary = new RunSummary
        {
            Verdict = Verdict.Word(verdict.Outcome), Reason = verdict.Reason, ExitCode = verdict.ExitCode,
            Headline = $"{Verdict.Word(verdict.Outcome)} {scenario.Name}  {record["duration_s"]} s  {scenario.Tier}  focused {Format.Number(focused)} s  game build {record["game_build"]}{(tested.Length > 0 ? "  " + tested : "")}",
            Notes = new[] { Verdict.RestoreProblem(results, verdict), Verdict.PlayerLoss(results, trace.Records),
                options.Share ? Story.ShareNote : null, ((Dictionary<string, object>)record["restore"]!).GetValueOrDefault(RunEnding.RestoreNote) as string, options.SteamMp ? "Multiplayer allowed under --steam-mp." : null,
                options.Headless ? Story.HeadlessNote : options.Potato ? Story.PotatoNote : null, Story.StaleSeedNote(trace.Records) }.OfType<string>().ToList(),
            Steps = results, Records = interpreter?.Records ?? new(), Noise = noise, Speed = speedReport,
            Artifacts = artifactLines,
            NotRun = scenario.Steps.Skip(results.Count(r => StepKinds.IsScenarioStep(r.Kind))).Select(s => $"{s.Kind,-7} {s.Label}".TrimEnd()).ToList(),
        };
        File.WriteAllText(Path.Combine(runDir, Runs.Verdict), JsonSerializer.Serialize(summary, Runs.Json));
        WriteRecord();
        File.WriteAllText(Path.Combine(runDir, Runs.Story), Story.Build(new StoryRun
        {
            Scenario = scenario.Name, Tier = scenario.Tier, GameBuild = (string)record["game_build"]!, Folder = runDir,
            DurationS = (double)record["duration_s"]!, FocusedS = focused, Window = (string)focus["window"]!, Repo = repo,
            Plugins = peers.SelectMany(p => p.PluginLines.Select(line => group ? $"{p.Name}: {line}" : line)).ToList(), TestedSources = underTest.Select(u => (u.Source, u.FramePrefixes)).ToList(), Files = files, Noise = noise,
            FrameworkFrames = peers.SelectMany(p => p.Loaded).FirstOrDefault(p => p.Guid == Protocol.PluginGuid).FramePrefixes ?? Verdict.FrameworkPrefixes,
            Artifacts = artifactLines,
            NotRun = summary.NotRun, Notes = summary.Notes, Speed = SpeedPlan.Line(speedReport),
            Locked = lockChanges.Count > 0 ? string.Join(", ", lockChanges) + " after launch" : "",
            Install = RunEnding.InstallLine(record.GetValueOrDefault("install_writes") as List<string> ?? new(), (Dictionary<string, object>)record["restore"]!),
            LaunchedBy = (string)record["launched_by"]!, Exit = RunGame.ExitLine(games), GameArgs = gameArgs,
            Units = record.GetValueOrDefault("units") as string ?? "", Seed = options.Seed,
        }, verdict, results, trace.Records));

        (options.Digest ? Digest.Lines(summary, runDir) : Digest.VerdictBlock(summary, runDir, files)).ForEach(Console.WriteLine);
        return verdict;
    }

    /// <summary>
    /// The path of <c>.agentic/runs/&lt;stamp&gt;-&lt;scenario&gt;/</c> under the current directory, created once the session is
    /// taken. <c>.agentic</c> ignores itself in git, so a mod repo needs no edit.
    /// </summary>
    internal static string RunFolder(string scenario)
    {
        string folder = Path.Combine(AgenticRoot(), "runs", $"{DateTime.Now:yyyyMMdd-HHmmss}-{scenario}");
        return Directory.Exists(folder) ? $"{folder}-{Guid.NewGuid():N}" : folder;
    }

    /// <summary><c>.agentic/</c> under the current directory, created with a <c>.gitignore</c> that ignores the whole folder.</summary>
    static string AgenticRoot()
    {
        string agentic = Path.Combine(Directory.GetCurrentDirectory(), ".agentic");
        Directory.CreateDirectory(agentic);
        string ignore = Path.Combine(agentic, ".gitignore");
        if (!File.Exists(ignore))
        {
            File.WriteAllText(ignore, "*\n");
        }

        return agentic;
    }

    /// <summary>"root at commit, clean|dirty" for the git repo holding <paramref name="dir"/>; empty outside a repo or without git.</summary>
    static string Repo(string dir)
    {
        string? Git(params string[] args) => Game.Tool("git", ["-C", dir, .. args]) is (0, var output, _) ? output.Trim() : null;

        try
        {
            if (dir.Length == 0 || Git("rev-parse", "--show-toplevel") is not { } root)
            {
                return "";
            }

            return $"{root} at {Git("rev-parse", "--short", "HEAD") ?? "no commit yet"}, {(Git("status", "--porcelain") is { Length: > 0 } ? "dirty" : "clean")}";
        }
        catch (Win32Exception)
        {
            return "";
        }
    }
}
