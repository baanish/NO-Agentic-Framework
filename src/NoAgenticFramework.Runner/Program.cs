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
/// How a run treats the PC: <paramref name="Show"/> keeps the game window restored and hands focus back instead of
/// minimizing it; <paramref name="EndGameAfterMark"/> is the selftest's stand-in for a crash (<see cref="SelfTest"/>);
/// <paramref name="Launch"/> boots the scenario's mission and hands the ready game to call and stop instead of running steps;
/// <paramref name="Input"/> leaves a launch session's physical input on, for a person who wants to take over;
/// <paramref name="SteamMp"/> hosts the scenario's mission as a Steam game and allows multiplayer outside a private loopback group;
/// <paramref name="Digest"/> prints the digest at the end instead of a line per step (<see cref="Runner.Digest"/>);
/// <paramref name="Window"/> requests a borderless window of that size instead of the 1280x720 one, for a person watching (with
/// <paramref name="Show"/>); screenshots use the actual frame size;
/// <paramref name="ComputerUse"/>, for <c>launch --computer-use</c>, is the app ids Codex's computer use needs allowed, the
/// game first: the session keeps the window restored and in front with input on, for Codex to drive (decision 15);
/// <paramref name="Monitor"/>, from <c>--monitor</c>, is the monitor the window is moved onto, shown as with
/// <paramref name="Show"/> and at the monitor's size unless <c>--resolution</c> names another (a group tiles its work area);
/// <paramref name="Speed"/>, from <c>--speed</c> or <c>--realtime</c>, overrides the scenario's speed (<see cref="SpeedPlan.Choose"/>);
/// <paramref name="Steam"/> starts the game through Steam instead of directly (<see cref="Game.Launch"/>), with nothing else changed;
/// <paramref name="Potato"/>, from <c>--potato</c>, has the plugin cut the game's graphics for a weak GPU (<see cref="Protocol.PotatoFlag"/>);
/// <paramref name="Headless"/>, from <c>--headless</c>, cuts them as potato does and draws no scene as well (<see cref="Protocol.HeadlessFlag"/>);
/// <paramref name="GameArgs"/>, from <c>--game-arg</c>, go on the game's command line after the runner's own;
/// <paramref name="Resolution"/> is <c>--resolution</c>'s size alone, the only size a group's window takes, and only when the
/// host is its one windowed peer, since <paramref name="Window"/> also carries the monitor's or computer use's default.
/// </summary>
internal sealed record RunOptions(string? GameDir, bool Show, string? EndGameAfterMark = null, bool Launch = false, bool Input = false, bool Digest = false,
    (int Width, int Height)? Window = null, IReadOnlyList<string>? ComputerUse = null, bool SteamMp = false, Display? Monitor = null,
    bool Uncapped = false, SpeedFlag? Speed = null, bool Stage = false, bool Mute = false, bool Sound = false, bool Steam = false, IReadOnlyList<string>? GameArgs = null,
    string? Join = null, bool NoActivate = false, bool Potato = false, bool Headless = false, (int Width, int Height)? Resolution = null);

internal static class Program
{
    const string Usage = """
        usage: no-agentic run <check>.scenario.jsonc [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--digest] [--steam-mp]
                                 [--save-mission <title>] [--speed <n>|--realtime] [--uncapped] [--steam] [--game-arg <arg> ...]
                                 [--sound] [--join <SteamID64>|<address>:<port>|@<file>] [--activate] [--potato|--headless]
               no-agentic queue <queue file> [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--digest] [--speed <n>|--realtime]
                                 [--uncapped] [--steam] [--game-arg <arg> ...] [--sound] [--activate] [--potato|--headless]
               no-agentic batch <check>.scenario.jsonc <check>.scenario.jsonc ... [--game-dir <dir>] [--speed <n>|--realtime] [--uncapped] [--potato|--headless]
               no-agentic smoke <build folder>|installed:<id> [--live] [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--digest] [--uncapped] [--potato]
               no-agentic lint <check>.scenario.jsonc [--game-dir <dir>] [--save-mission <title>] [--steam-mp|--join <SteamID64>|<address>:<port>|@<file>]
               no-agentic lint --list
               no-agentic selftest [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--digest] [--uncapped] [--potato]
               no-agentic sweep <name>.sweep.jsonc [--game-dir <dir>] [--monitor <w>x<h>|primary] [--presentmon <PresentMon exe>] [--potato]
               no-agentic digest <run folder>
               no-agentic trace <run folder> [--grep <text>] [--kind h|s|e|c|l|truth] [--peer <name>] [--limit <n>]
               no-agentic launch <check>.scenario.jsonc [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--input] [--stage] [--sound|--mute]
                                 [--computer-use [--allow-apps <exe or app id>,...]] [--steam-mp] [--save-mission <title>] [--uncapped]
                                 [--steam] [--game-arg <arg> ...] [--activate] [--potato|--headless]
               no-agentic call <command> [key=value ...]
               no-agentic stop
               no-agentic doctor [--game-dir <dir>]
               no-agentic status [<run folder>]
               no-agentic version
               no-agentic prune [--root <dir>] [--older-than <days>] [--media|--all] [--apply]
               no-agentic mcp
        Exit code 0 PASS (or MEASURED), 1 FAIL, 2 INCONCLUSIVE; lint exits 0 when clean, 2 on errors. Run folders go
        under .agentic/runs/ in the current directory. smoke runs in mirror; smoke installed:<id> --live runs the real install in live. The game window is minimized as soon as it appears,
        without activating another; --show keeps it restored and hands focus back to the window that had it, as does a monitor that shows
        no other app's window. The window is 1280x720; --resolution <w>x<h> on run, smoke, selftest or launch requests a
        borderless window of that size instead. Unity can clamp sizes that exceed the monitor.
        --monitor <w>x<h> (the one monitor of that size and orientation, such as
        2560x1440) or --monitor primary moves the window onto that monitor, borderless at its full size unless --resolution
        names another, and keeps it shown there with focus handed back, as --show does. A group's windows tile the host's
        monitor, or the --monitor one; a group whose only windowed peer is the host takes --resolution for that window.
        run plays the scenario at 4x sim speed by default, switching after its first wait step and running perf brackets, screenshots,
        slices and restarts at 1x; --speed <n> (above 0, up to 4) or --realtime (1x) overrides the scenario's "speed". A scenario
        with fly mode=ai, a held act or peers plays at 1x unless its "speed" says otherwise; its own time steps are never overridden.
        --digest prints only the verdict line, every step that did not pass with the values that decided it, the steps
        never run, other mods' noise as one count and the run folder; digest prints the same for a finished run's folder.
        The plugin refuses every activation of the game window but a click in it, from the moment it loads until the owner takes
        over, so neither the game's own request for the foreground nor one Windows makes later moves the person's focus. launch --input, --stage and --computer-use
        turn the refusal off, as does --activate on run or launch. --no-activate on run is the default spelled out.
        launch boots the scenario's mission, ignoring its steps, and prints {"pid", "port", "run"} once it is ready.
        --stage runs every step with input locked first, then freezes at 0x and gives the person free camera and input.
        call prints the plugin's JSON reply (exit 0 ok, 1 refused by the game, 2 not delivered); stop quits, restores and writes
        story.md. A launch session ends after 600 s without a call, a --computer-use one included, and the next run, smoke,
        selftest, launch, call or stop recovers it. launch --input and a completed --stage never idle-quit.
        doctor tests launch permissions and prerequisites without launching; exit 0 when all are ok, 2 when blocked.
        status reads session and restore state without changing it; an optional run folder selects a finished run.
        version (or --version) prints the runner's version, its bundled plugin's version and the commit it was built from, when known.
        --steam-mp on run or launch hosts the scenario's mission as a Steam game (another PC joins with -autoConnect <host
        SteamID64> from a different Steam account) and allows Steam or UDP multiplayer; it refuses peers. The game has no
        password: any account that knows the host's SteamID64 can join while it runs.
        --join on run is the other half: the game boots to its menu, waits there until the game lists the units it needs (up to
        60 s) and the aircraft catalog settles, joins the target as the game's -autoConnect would (a SteamID64 over Steam,
        <address>:<port> over UDP), and runs the steps as that client at 1x, net.* in its sample; it quits if the host drops
        or refuses it, and refuses time, restart and spawn steps. @<file> (a relative path is taken from the current directory) deletes the file and <file>.menu, writes a fresh
        <file>.menu when the menu is ready, then joins once the file holds the same target on two reads a second apart:
        write it whole after the marker appears, with a password after a space only there, never on the command line. The ready
        gate waits the scenario's whole timeout. It refuses peers and --steam-mp. Use lint --join to check the client scenario.
        --steam on run or launch starts the game through Steam (steam.exe -applaunch) instead of directly, so Steam's overlay
        and its FPS counter come up and the player's Steam launch options apply; the run is otherwise the same offline one.
        It refuses peers. It is not --steam-mp, which changes how the mission is hosted, not how the game is started.
        --game-arg <arg>, once per argument, adds it to the game's command line after the runner's own (such as
        --game-arg -force-d3d12); an argument the runner sets itself is refused.
        --potato on run, launch, smoke, selftest or sweep cuts the game's graphics for a PC with a weak GPU, in that game only and
        never in the player's settings: no shadows, extra lights, MSAA, anisotropic filtering, post processing or grass, render
        scale 0.5, LOD bias 0.25, the shortest tree range and the least cloud detail. Flight, AI and every value a check reads except
        frame times are unchanged; frame times and pictures compare only with other --potato runs. launch --stage refuses it.
        --headless on run or launch is --potato with no scene drawn: every camera culls everything, and screenshot and video
        are refused. Frame times compare only with other --headless runs. launch --stage refuses it.
        A different mission still fails the ready gate. For a person to pick their own aircraft, launch a scenario on the
        menu_start template with "observe": true, which starts on the game's faction screen with no aircraft, or write the
        mission with --save-mission <title> and let them open it from the game's menu.
        Physical input stays off in every run and session; launch --input leaves it on for a person to take over.
        The game's sound stays off in every run and session, by AudioListener.volume in the game, never the PC's volume;
        --sound on run or launch leaves it on, for a person listening. --mute, the default, says so explicitly.
        In every run and session the takeover key (F6 by default) in the game window hands the owner their input and the
        game's sound until it is pressed again, and the panel key (F8 by default) opens the in-game panel: camera views of
        the player's aircraft, and flight, combat and spawn buttons. The takeover key or
        a panel button takes a scripted run over from the scenario, which then ends INCONCLUSIVE owner:.
        launch --computer-use leaves it on for Codex's computer use, in a 1920x1080 window kept in front unless --resolution
        names another, and prints the always_allowed_app_ids entries Codex needs (NuclearOption.exe, plus each --allow-apps
        one, for a mod's own window) and the prompt that points Codex at the game.
        --save-mission <title> on lint, run or launch writes the scenario's mission as Missions/<title>/ for the player, its
        aircraft, vehicle and ship spawns carried over as mission units (timed by the mission's own objectives), never over a
        folder already there and never removed; fly, act, ai, config and missile spawns are a run's commands and stay out.
        sweep measures what each mod in a sweep file costs in frame time: it runs the sweep's scenario (the war template unless it
        names another) once a condition, a baseline with no mod between every few, each mod's profile built from its own plugins
        and its dependencies' in clean or mirror, and writes report.md under .agentic/sweeps/: each mod's change in average and
        5% low FPS over its dependency set against the interpolated baseline, with the baselines' noise band, then each
        condition's scenario records. --presentmon adds
        PresentMon's frame times, GPU busy time and 1% low FPS. Exit 0 with a report, 2 when fewer than two baselines counted.
        queue runs the scenarios a queue file lists, one path a line (blank lines and lines starting with # skipped), one run
        after another with the queue's flags, reading the file again before each run, so a line appended meanwhile runs too.
        A line may add run flags after its path (perf.scenario.jsonc --realtime), which replace the queue's of the same kind.
        .agentic/queues/<file name>/ keeps each line's run and verdict, so a queue started again skips the lines already run; a
        stop file there ends the queue before its next run. Exit 0 when every run passed or measured, 1 on a FAIL, 2 on an
        INCONCLUSIVE or a stop.
        mcp serves these commands as MCP tools over stdio, for an agent's MCP client.
        """;

    static readonly string Templates = Path.Combine(AppContext.BaseDirectory, "templates");
    static readonly string FrameworkDll = Path.Combine(AppContext.BaseDirectory, "plugin", "NoAgenticFramework.dll");

    /// <summary>
    /// A computer-use session's window unless --resolution names another: Codex reads the game from its screenshots, so the
    /// window is big enough for the HUD and menu text to read there; a smaller screen takes --resolution.
    /// </summary>
    static readonly (int, int) ComputerUseWindow = (1920, 1080);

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
            Console.WriteLine(Usage);
            return args.Length == 0 ? 2 : 0;
        }

        if (CliArguments.Validate(args) is { } argumentError)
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

        int at = CliArguments.IndexOf(args, "game-dir");
        int res = CliArguments.IndexOf(args, "resolution");
        (int, int)? window = null;
        if (res >= 0)
        {
            if (!(res + 1 < args.Length && args[res + 1].Split('x') is [var w, var h]
                && int.TryParse(w, out int width) && width > 0 && int.TryParse(h, out int height) && height > 0))
            {
                Console.WriteLine(Usage);
                return 2;
            }

            window = (width, height);
        }

        int mon = CliArguments.IndexOf(args, "monitor");
        Display? monitor = null;
        if (mon >= 0)
        {
            try
            {
                monitor = WindowLayout.PickDisplay(mon + 1 < args.Length ? args[mon + 1] : "", WindowLayout.Displays());
            }
            catch (ArgumentException e)
            {
                Console.WriteLine(e.Message);
                return 2;
            }
        }

        int allow = CliArguments.IndexOf(args, "allow-apps");
        string[]? computerUse = CliArguments.Has(args, "computer-use")
            ? new[] { Game.ProcessName + ".exe" }.Concat(allow >= 0 && allow + 1 < args.Length ? args[allow + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [])
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            : null;
        if (allow >= 0 && (computerUse is null || allow + 1 >= args.Length))
        {
            Console.WriteLine(Usage);
            return 2;
        }

        int save = CliArguments.IndexOf(args, "save-mission");
        string? saveTitle = save >= 0 && save + 1 < args.Length ? args[save + 1] : null;
        if (save >= 0 && (saveTitle is null || args is not ["lint" or "run" or "launch", not "--list", ..]))
        {
            Console.WriteLine(Usage);
            return 2;
        }

        bool steamMp = CliArguments.Has(args, "steam-mp");
        if (steamMp && args is not ["run" or "launch" or "lint", _, ..])
        {
            Console.Error.WriteLine("--steam-mp requires run, launch or lint");
            return 2;
        }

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

        var options = new RunOptions(at >= 0 && at + 1 < args.Length ? args[at + 1] : null, CliArguments.Has(args, "show") || monitor is not null, Input: CliArguments.Has(args, "input"),
            Digest: CliArguments.Has(args, "digest"), Window: window ?? monitor?.Bounds.Size, SteamMp: steamMp, Monitor: monitor,
            Uncapped: CliArguments.Has(args, "uncapped"), Speed: speedFlag, Stage: CliArguments.Has(args, "stage"), Mute: CliArguments.Has(args, "mute"),
            Sound: CliArguments.Has(args, "sound"), Steam: CliArguments.Has(args, "steam"), GameArgs: gameArgs, Join: join, NoActivate: CliArguments.NoActivate(args),
            Potato: CliArguments.Has(args, "potato") || CliArguments.Has(args, "headless"), Headless: CliArguments.Has(args, "headless"), Resolution: window);
        if (options.Stage && (computerUse is not null || steamMp))
        {
            Console.Error.WriteLine("--stage needs offline single player and hands control to a person; drop --computer-use and --steam-mp");
            return 2;
        }
        if (options.Stage && options.Potato)
        {
            string flag = options.Headless ? "--headless" : "--potato";
            Console.Error.WriteLine($"--stage stages a scene for a picture, which {flag} would spoil; drop {flag}");
            return 2;
        }
        if (options.Sound && options.Mute)
        {
            Console.Error.WriteLine("--sound and --mute contradict each other; give one");
            return 2;
        }
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancelled = true;
        };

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

        Scenario LoadRunScenario(string path)
        {
            var scenario = ScenarioFile.Load(path, Templates, gameDir: install, steamHost: options.SteamMp || options.Join is not null, joined: options.Join is not null);
            return options.Join is null ? scenario : ScenarioFile.Joined(scenario);
        }

        // A run's verdict, or null when it was refused before launch, with the reason printed.
        Verdict? RunScenario(string path, RunOptions options)
        {
            if (Load(() => LoadRunScenario(path), launching: true) is not { } scenario)
            {
                return null;
            }

            if (GroupRun.ResolutionRefusal(scenario, args) is { } resolution)
            {
                Console.Error.WriteLine(resolution);
                return null;
            }

            if (options.Headless && scenario.Steps.FirstOrDefault(s => s.Kind is CommandNames.Screenshot or CommandNames.Video) is { } capture)
            {
                Console.Error.WriteLine($"--headless draws no scene, so the {capture.Kind} step {capture.Label} would capture an empty frame; run without --headless");
                return null;
            }

            return SaveMission(scenario, saveTitle, launching: true) ? Execute(scenario, options) : null;
        }

        switch (args)
        {
            case ["lint", "--list", ..]:
                Console.Write(ScenarioFile.List(Templates));
                return 0;
            case ["lint", var path, ..]:
                var linted = Load(() => LoadRunScenario(path), launching: false);
                if (linted is null)
                {
                    return 2;
                }

                Console.WriteLine($"OK {path}: {linted.Steps.Count} steps, mission {(linted.BuiltIn ? ScenarioFile.BuiltIn : "")}{linted.MissionName}, tier {linted.Tier}");
                return SaveMission(linted, saveTitle, launching: false) ? 0 : 2;
            case ["selftest", ..]:
                return SelfTest.Run(Templates, scenario => Execute(scenario, options with { EndGameAfterMark = SelfTest.EndGameMark, Speed = NormalSpeed }));
            case ["run", var path, ..]:
                return RunScenario(path, options)?.ExitCode ?? 2;
            case ["queue", var path, ..]:
                return RunQueueFile(path, install, RunQueue.ProcessNames(CliArguments.Value(args, "stop-if-running")), (scenario, flags) => RunScenario(scenario, LineOptions(options, RunQueue.RunFlags(args[2..], flags))));
            case ["batch", .. var rest]:
                var paths = rest.TakeWhile(a => !a.StartsWith("--")).ToList();
                var members = new List<Scenario>();
                foreach (string path in paths)
                {
                    if (Load(() => LoadRunScenario(path), launching: true) is not { } member)
                    {
                        return 2;
                    }

                    if (BatchRun.Refusal(member, options.Headless) is { } why)
                    {
                        Console.WriteLine($"INCONCLUSIVE setup: {path} can't run in a batch: {why}; nothing was launched");
                        return 2;
                    }

                    members.Add(member);
                }

                try
                {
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
                return Load(() => ScenarioFile.Load(path, Templates, launch: true, gameDir: install, steamHost: options.SteamMp, stage: options.Stage), launching: true) is { } session && SaveMission(session, saveTitle, launching: true)
                    ? Execute(session, options with { Launch = true, ComputerUse = computerUse, Window = options.Window ?? (computerUse is null ? null : ComputerUseWindow), Speed = NormalSpeed }).ExitCode : 2;
            case ["call", var command, .. var arguments]:
                return Interactive.Call(command, arguments);
            case ["stop", ..]:
                return Interactive.Stop();
            case ["sweep", var path, ..]:
                return RunSweep(path, options, install, CliArguments.Value(args, "presentmon"));
            case ["digest", var folder, ..]:
                return PrintDigest(folder);
            case ["trace", var folder, ..]:
                return PrintTrace(folder, CliArguments.Value(args, "grep"), CliArguments.Value(args, "kind"), CliArguments.Value(args, "peer"), CliArguments.Value(args, "limit"));
            case ["mcp", ..]:
                return Mcp.Serve();
            default:
                Console.WriteLine(Usage);
                return 2;
        }
    }

    /// <summary>Loads and lints a scenario or a sweep file, printing every error; null when it has any.</summary>
    static T? Load<T>(Func<T> load, bool launching) where T : class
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
    /// mission units (<see cref="SavedMission.WithSpawns"/>), as <c>Missions/&lt;title&gt;/</c> for the player to keep, and
    /// prints the folder and what the mission holds. False, with the reason printed, when the title is refused.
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

    /// <summary><c>no-agentic digest &lt;run folder&gt;</c>: the digest a finished run printed with --digest; exit the run's own code.</summary>
    /// <summary>
    /// Prints which run folders under the root prune would empty of bulk, or with --apply empties them. Exit 0 when the plan
    /// printed or every target was deleted, 2 on a bad argument or a target it could not delete.
    /// </summary>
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
            plan = RunPrune.Plan(root, olderThan, scope, DateTime.UtcNow, marker?.Run);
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
    /// <c>no-agentic sweep</c>: lints every condition's scenario first, then runs the plan's order one game at a time, each
    /// condition's profile built in the run's own folder (<see cref="Profile.Build"/>), PresentMon recording the game beside it
    /// when given, and writes <c>sweep.json</c> after every run, so a sweep cut short keeps what it measured, and
    /// <c>report.md</c> at the end (<see cref="ModCost.Report"/>), or before the next run when <see cref="Sweep.StopFile"/> appears.
    /// </summary>
    static int RunSweep(string path, RunOptions options, string? install, string? presentMon)
    {
        if (presentMon is not null && (!File.Exists(presentMon) || !presentMon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine($"INCONCLUSIVE setup: --presentmon {presentMon} is not an .exe file; pass PresentMon's console executable");
            return 2;
        }

        presentMon = presentMon is null ? null : Path.GetFullPath(presentMon);

        if (Load(() => Sweep.Load(path, Templates), launching: true) is not { } plan)
        {
            return 2;
        }

        var scenarios = new Dictionary<string, Scenario>();
        foreach (var condition in plan.Conditions)
        {
            Console.WriteLine($"lint {condition.Name}");
            if (Load(() => Sweep.Scenario(plan, condition, Templates, install), launching: true) is not { } scenario)
            {
                return 2;
            }

            scenarios[condition.Name] = scenario;
        }

        string cwd = Directory.GetCurrentDirectory();
        if (install is null)
        {
            Console.WriteLine("INCONCLUSIVE harness: no Nuclear Option install found; pass --game-dir <dir> or set NUCLEAR_OPTION_DIR");
            return 2;
        }

        if ((cwd + Path.DirectorySeparatorChar).StartsWith(Path.GetFullPath(install).TrimEnd('\\') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"INCONCLUSIVE harness: the current directory {cwd} is inside the game install; run the sweep from the mod repo");
            return 2;
        }

        string folder = Path.Combine(cwd, ".agentic", "sweeps", $"{DateTime.Now:yyyyMMdd-HHmmss}-{plan.Name}");
        string runsDir = Path.Combine(cwd, ".agentic", "runs");
        Directory.CreateDirectory(folder);
        Session.CommandFolder = folder;
        Console.WriteLine($"sweep folder {folder}: a {Sweep.StopFile} file there ends the sweep before its next run");
        var order = Sweep.Order(plan);
        var runs = new List<SweepRun>();
        string? stopReason = null;
        for (int i = 0; i < order.Count && !cancelled; i++)
        {
            if (Sweep.Stopped(folder, i + 1, order.Count) is { } why)
            {
                stopReason = why;
                File.WriteAllText(Path.Combine(folder, "sweep.json"), JsonSerializer.Serialize(runs, Runs.Json));
                break;
            }

            string condition = order[i];
            Console.WriteLine($"[{i + 1}/{order.Count}] {condition}");
            var before = Directory.Exists(runsDir) ? Directory.GetDirectories(runsDir).ToHashSet() : [];
            string? csv = presentMon is null ? null : Path.Combine(folder, "presentmon", $"{i + 1:000}-{condition}.csv");
            Process? recorder = null;
            string? recorderNote = null;
            string session = $"no-agentic-{Environment.ProcessId}-{i + 1}";
            if (csv is not null && Game.AnyGameRunning())
            {
                recorderNote = "not started, since a Nuclear Option was already running";
            }
            else if (csv is not null)
            {
                // Every process is recorded and the game's frames are picked out afterwards by name or by the run's game PID: an
                // unelevated PresentMon can list the game as <unknown>, and then --process_name never matches it, nor does
                // --terminate_on_proc_exit see it exit, so the sweep stops the session itself after the run.
                Directory.CreateDirectory(Path.GetDirectoryName(csv)!);
                try
                {
                    recorder = Process.Start(new ProcessStartInfo(presentMon!, ["--output_file", csv, "--no_console_stats", "--v2_metrics", "--stop_existing_session", "--session_name", session])
                        { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetDirectoryName(csv)! });
                    recorderNote = recorder is null ? "PresentMon did not start" : null;
                }
                catch (Win32Exception e)
                {
                    recorderNote = "PresentMon did not start: " + e.Message;
                }

                Thread.Sleep(2000);
            }

            var started = DateTime.UtcNow;
            Verdict verdict;
            try
            {
                verdict = Execute(scenarios[condition], options with { Digest = true });
            }
            finally
            {
                if (recorder is not null)
                {
                    string stopped = "";
                    try
                    {
                        using var stop = Process.Start(new ProcessStartInfo(presentMon!, ["--terminate_existing_session", "--session_name", session]) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
                        stopped = stop is null ? "; its session stop did not start"
                            : !stop.WaitForExit(10_000) ? "; its session stop still ran after 10 s"
                            : stop.ExitCode != 0 ? $"; its session stop exited with code {stop.ExitCode}" : "";
                    }
                    catch (Win32Exception e)
                    {
                        stopped = $"; stopping its session failed: {e.Message}";
                    }

                    bool exited = recorder.WaitForExit(10_000);
                    recorderNote = exited ? PresentMon.ExitNote(recorder.ExitCode) : "PresentMon still ran 10 s after its session stop";
                    try
                    {
                        if (!exited)
                        {
                            recorder.Kill();
                            recorderNote += " and was killed";
                        }
                    }
                    catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                    {
                        recorderNote += $"; killing it failed: {e.Message}";
                    }

                    recorderNote += stopped;
                }
            }

            string? runDir = Directory.Exists(runsDir) ? Directory.GetDirectories(runsDir).Where(d => !before.Contains(d)).OrderBy(d => d).LastOrDefault() : null;
            var run = runDir is null ? new SweepRun(condition, started, "", Verdict.Word(verdict.Outcome), verdict.Reason, false, [], csv is null ? null : [])
                : Sweep.Read(condition, started, runDir, verdict, csv, recorderNote);
            runs.Add(run);
            File.WriteAllText(Path.Combine(folder, "sweep.json"), JsonSerializer.Serialize(runs, Runs.Json));
        }

        string report = (stopReason is null ? "" : stopReason + Environment.NewLine + Environment.NewLine)
            + (options.Potato ? Story.PotatoNote + Environment.NewLine + Environment.NewLine : "") + ModCost.Report(plan, runs);
        File.WriteAllText(Path.Combine(folder, "report.md"), report);
        Console.WriteLine(report);
        Console.WriteLine(Path.Combine(folder, "report.md"));
        return stopReason is null && ModCost.Summarize(plan, runs).Baselines >= 2 ? 0 : 2;
    }

    /// <summary>
    /// <c>no-agentic queue</c>: each line an ordinary run (<paramref name="run"/>, the run command's own path), one game at a time,
    /// the file read again before each run (<see cref="RunQueue.Drive"/>), and the queue's state written after every run, so a
    /// queue cut short keeps what ran. Before each run it checks the PC is free (<see cref="RunQueue.PcBusy"/>) and stops if not.
    /// Prints and writes the summary at the end or on a stop.
    /// </summary>
    static int RunQueueFile(string path, string? install, IReadOnlyList<string> stopIfRunning, Func<string, IReadOnlyList<string>, Verdict?> run)
    {
        string file = Path.GetFullPath(path);
        if (!File.Exists(file))
        {
            Console.WriteLine($"INCONCLUSIVE setup: {file} does not exist");
            return 2;
        }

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

        string folder = RunQueue.Folder(cwd, file), state = Path.Combine(folder, RunQueue.StateFile), runsDir = Path.Combine(cwd, ".agentic", "runs");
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

        Session.CommandFolder = folder;
        Console.WriteLine($"queue folder {folder}: a {RunQueue.StopFile} file there ends the queue before its next run"
            + (done.Count > 0 ? $"; {done.Count} line(s) already ran and are skipped" : ""));
        var (runs, stopped) = RunQueue.Drive(done, () => ReadQueueFile(file), () => RunQueue.StopRequested(folder), () => cancelled,
            line =>
            {
                Console.WriteLine($"[line {line.Number}] {line.Text}{string.Concat(line.Flags.Select(f => " " + f))}");
                if (line.Error is { } error)
                {
                    Console.WriteLine($"INCONCLUSIVE setup: line {line.Number}: {error}");
                    return ("", new Verdict(Outcome.Inconclusive, $"setup: line {line.Number}: {error}"));
                }

                var before = Directory.Exists(runsDir) ? Directory.GetDirectories(runsDir).ToHashSet() : [];
                var verdict = run(Path.GetFullPath(line.Text, Path.GetDirectoryName(file)!), line.Flags) ?? new Verdict(Outcome.Inconclusive, "setup: refused before launch; the queue's output above says why");

                string? runDir = Directory.Exists(runsDir) ? Directory.GetDirectories(runsDir).Where(d => !before.Contains(d)).OrderBy(d => d).LastOrDefault() : null;
                return (runDir ?? "", verdict);
            },
            runs =>
            {
                File.WriteAllText(state + ".tmp", RunQueue.StateJson(file, runs));
                File.Move(state + ".tmp", state, overwrite: true);
            },
            () => RunQueue.PcBusy(stopIfRunning, Game.ProcessPids, Game.SteamRunningAppId));

        string summary = RunQueue.Summary(file, runs, stopped);
        File.WriteAllText(Path.Combine(folder, RunQueue.SummaryFile), summary);
        Console.WriteLine(summary);
        Console.WriteLine(Path.Combine(folder, RunQueue.SummaryFile));
        return RunQueue.ExitCode(runs, stopped is not null);
    }

    /// <summary>The queue's options with one line's run flags (<see cref="RunQueue.RunFlags"/>, merged with the queue's) setting what they set.</summary>
    static RunOptions LineOptions(RunOptions queue, List<string> flags)
    {
        string[] args = ["run", "", .. flags];
        return queue with
        {
            Speed = SpeedPlan.ParseFlag(args).Flag, Uncapped = CliArguments.Has(args, "uncapped"), Steam = CliArguments.Has(args, "steam"), GameArgs = CliArguments.GameArgs(args),
            NoActivate = CliArguments.NoActivate(args), Sound = CliArguments.Has(args, "sound"), Potato = CliArguments.Has(args, "potato") || CliArguments.Has(args, "headless"),
            Headless = CliArguments.Has(args, "headless"),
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

    static Verdict Execute(Scenario scenario, RunOptions options)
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
        if (group && options.Steam)
        {
            throw new HarnessException("--steam cannot be combined with scenario peers: Steam starts one copy of the game per account; run the group without it");
        }

        if (group && options.Launch)
        {
            throw new HarnessException("launch boots a single-player scenario; run a group with no-agentic run");
        }

        var speed = SpeedPlan.Choose(scenario, options.Speed, joined: options.Join is not null);
        if (group && speed.Speed > 1)
        {
            throw new HarnessException($"a group refuses time, so {speed.Why} cannot speed it up; drop it or run with --realtime");
        }

        int sampleHz = SpeedPlan.SampleHz(scenario, speed.Speed);

        // A batch member: the batch holds the session, ran the preflight and restores PlayerPrefs once every member has exited.
        string? batchDir = Environment.GetEnvironmentVariable(BatchRun.DirVariable);
        string member = Environment.GetEnvironmentVariable(BatchRun.MemberVariable) ?? "";
        if (batchDir is not null)
        {
            new Thread(() =>
            {
                while (!File.Exists(Path.Combine(batchDir, BatchRun.CancelFile)))
                {
                    Thread.Sleep(250);
                }

                cancelled = true;
            }) { IsBackground = true }.Start();
        }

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
        string runDir = batchDir is null ? RunFolder(scenario.Name) : Path.Combine(batchDir, $"{member}-{scenario.Name}"), missionFolder = scenario.BuiltIn || options.Join is not null ? "" : Game.MissionFolder(scenario.MissionName);
        string missionArg = scenario.BuiltIn ? scenario.MissionName : Path.GetFileName(missionFolder);

        // Refused before the marker names it: a dead session's recovery deletes the marker's mission folder, and Session.Take
        // has already recovered any, so a folder here is one no run made.
        if (Directory.Exists(missionFolder))
        {
            throw new HarnessException($"{missionFolder} already exists and no session owns it; remove it by hand");
        }

        session?.Write(new SessionMarker(kind, runDir, missionFolder, LiveGameDir: live ? gameDir : null));
        Directory.CreateDirectory(runDir);
        var peers = GroupRun.Peers(scenario, runDir);
        var host = peers[0];
        string repo = Repo(scenario.RepoDir);
        var record = new Dictionary<string, object?>
        {
            ["scenario"] = scenario.Name, ["tier"] = scenario.Tier, ["game_dir"] = gameDir, ["game_build"] = Game.Build(gameDir),
            ["framework"] = Protocol.PluginVersion, ["mission"] = scenario.BuiltIn ? ScenarioFile.BuiltIn + scenario.MissionName : scenario.MissionFile, ["repo"] = repo, ["steam_mp"] = options.SteamMp,
            ["launch_kind"] = options.Launch ? "launch" : "run", ["launched_by"] = options.Steam ? LaunchedBy.Steam : LaunchedBy.Direct,
            ["game_args"] = options.GameArgs ?? [], ["potato"] = options.Potato, ["headless"] = options.Headless,
            ["join"] = options.Join is { } joinTarget ? JoinRules.RecordKind(joinTarget) : null,
        };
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

        // The game asks for the foreground about 3 s after launch whatever the flags; Windows grants it or, for a game launched
        // from a background shell, often refuses and leaves the window up behind. So the runner minimizes the window, without
        // activating another, as soon as it exists, and the moment Windows reports the game taking the foreground it hands
        // focus back to the window that had it first; with --show it hands focus back alone. Both act until the steps start, and the first time after that if they haven't yet; a
        // later grab is a person's click. Without --show, a game whose monitor shows no other app's window (alone) stays
        // restored instead, its focus handed back as with --show; a group's windows tile the work area of the monitor its host's
        // window lands on (hostArea). A computer-use session instead brings the restored game to the front once its ready
        // gate passes, for Codex. run.json records which path ran, when it acted, and every move of the foreground between
        // the game and other apps that Windows reports (Game.ForegroundWatch), never which app: that would log what the person at the PC was doing.
        bool computerUse = options.ComputerUse is not null;
        var focusTimes = new List<double>();
        var foreground = new List<string>();
        Game.ForegroundWatch? foregroundWatch = null;
        var focus = new Dictionary<string, object?>
        {
            ["window"] = computerUse ? "computer use" : options.Show ? "shown" : "minimized",
            [computerUse ? "in_front_s" : options.Show ? "handed_back_s" : "minimized_s"] = focusTimes, ["refused"] = 0,
            ["foreground"] = foreground,
        };
        record["focus"] = focus;

        // Runs go on with the PC locked; the lock is sampled with the focus, so a blank screenshot or a stall is explained.
        var lockChanges = new List<string>();
        bool locked = false;
        record["lock_changes"] = lockChanges;

        var trace = host.Trace;
        var prefsBefore = Game.ReadPrefs();
        var missionsBefore = Game.MissionNames();
        bool prefsSaved = false, missionOwned = false, handedOff = false;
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

            File.WriteAllText(Path.Combine(runDir, Runs.Record), JsonSerializer.Serialize(record, Runs.Json));
            File.WriteAllText(Path.Combine(runDir, Runs.PrefsJson), JsonSerializer.Serialize(prefsBefore, Runs.Json));
            Game.ExportPrefs(Path.Combine(runDir, Runs.PrefsReg));
            prefsSaved = true;
            missionOwned = missionFolder.Length > 0 && !Directory.Exists(missionFolder);
            string? installedMission = missionFolder.Length > 0 ? Game.InstallMission(scenario.MissionFile, scenario.MissionName, scenario.Aircraft, scenario.Livery, scenario.Wind) : null;

            Game.ClearJoinFiles(options.Join, target: true);

            // A group's peers share its run token, the host's password and HMAC key, and its UDP port on loopback (decision 11).
            string token = Guid.NewGuid().ToString("N");
            foreach (var peer in peers.Where(p => group && !p.Bare))
            {
                GroupRun.WritePeerFile(peer, token, udp, peers.Count, scenario.Lag);
            }

            // A launch session has no end time to give -closeafter: the plugin's idle watchdog ends one nobody calls. Physical
            // input is locked in every run and session (decision 7), unless launch --input leaves it on for a person to take over,
            // or launch --computer-use for Codex, whose presses the plugin still records (decision 15). Truth records are
            // written only for a scenario whose steps read truth paths (decision 5). A group's peers run at 60 fps, which several
            // rendered processes need, unless a slices step measures frame times.
            bool inputOn = options.Launch && !options.Stage && (options.Input || computerUse);
            Rect? hostArea = options.Monitor?.Work;
            var windowed = peers.Where(p => !p.Spec.Headless).ToList();
            var hostWindow = windowed.Count == 1 ? options.Resolution : null;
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
                peer.Bare ? ["--doorstop-enabled", "false"] : live ? null : ["--doorstop-enabled", "true", "--doorstop-target-assembly", Profile.Preloader(peer.Dir)],
                peer.Bare ? null : [Protocol.LaunchFlag, peer.Dir], peer.Bare || inputOn ? null : [Protocol.LockInputFlag], !peer.Bare && scenario.ReadsTruth ? [Protocol.TruthFlag] : null,
                !peer.Bare && sampleHz != Protocol.TraceHz ? [Protocol.SampleHzFlag, $"{sampleHz}"] : null,
                computerUse ? [Protocol.ComputerUseFlag] : null, !peer.Bare && options.Sound ? [Protocol.SoundFlag] : null,
                !peer.Bare && options.NoActivate ? [Protocol.NoActivateFlag] : null, !peer.Bare && options.Potato ? [Protocol.PotatoFlag] : null, !peer.Bare && options.Headless ? [Protocol.HeadlessFlag] : null,
                peer.Spec.SpawnAt is { } spawnAt ? [Protocol.SpawnAtFlag, spawnAt] : null,
                peer.Channel is null ? null : ["-ServerRemoteCommands", $"{peer.Channel.Port}"],
                group ? GroupRun.NetArgs(peer, missionArg, udp, token, scenario.Lag is not null) : Game.SessionNetArgs(options.SteamMp, recorded ? Game.RecordedJoin(options.Join) : options.Join, missionArg),
                options.Launch ? null : ["-closeafter", $"{(int)scenario.TimeoutS + 60}"], ["-screen-fullscreen", "0"],
                // The game keeps the menu's 60 fps cap into a mission unless told otherwise, so a launch measured from
                // outside, such as by PresentMon, asks for --uncapped.
                options.Uncapped || scenario.Steps.Any(s => s.Kind is CommandNames.Perf or StepKinds.Slices) ? ["-limitframerate", $"{Interpreter.UncappedFrameRate}"] : group || batchDir is not null ? ["-limitframerate", "60"] : null,
                peer.Spec.Headless ? ["-batchmode", "-nographics"]
                    : (group ? hostWindow ?? WindowLayout.Cell(hostArea ?? WindowLayout.WorkArea(IntPtr.Zero), windowed.IndexOf(peer), windowed.Count).Size : options.Window) is { } size
                    ? ["-popupwindow", "-screen-width", $"{size.Width}", "-screen-height", $"{size.Height}"] : ["-screen-width", "1280", "-screen-height", "720"],
                ["-logFile", Path.Combine(peer.Dir, Runs.PlayerLog)],
                options.GameArgs,
            }.OfType<IEnumerable<string>>().SelectMany(a => a).ToList();
            record["args"] = Args(host, recorded: true);
            if (group)
            {
                record["peers"] = launched;
            }

            record["input"] = computerUse ? "computer_use" : inputOn ? "on" : "locked";
            if (options.ComputerUse is { } apps)
            {
                record["computer_use_apps"] = apps;
            }

            record["truth"] = scenario.ReadsTruth;
            var placed = new List<string>();
            Rect? target = options.Monitor is { } display && !group ? WindowLayout.Centered(display.Bounds, options.Window!.Value) : null;
            if (options.Monitor is { } chosen)
            {
                record["monitor"] = new Dictionary<string, object?> { ["device"] = chosen.Device, ["bounds"] = chosen.Bounds.ToString(), ["window"] = target?.ToString(), ["placed"] = placed };
            }

            var previousWindow = Game.GetForegroundWindow();
            if (options.Show)
            {
                focus["previous_window"] = previousWindow != IntPtr.Zero;
            }

            if (cancelled)
            {
                throw new HarnessException("cancelled before launch");
            }

            // The host first: each client launches once every peer before it has passed its gate (Interpreter.Run).
            void Launch(RunPeer peer)
            {
                // A bare peer has no plugin to silence it, so the game's own master volume is 0 from its launch on; the peers
                // before it have passed their gates with the player's volume in their mixers, so the takeover key on the host still brings
                // the sound back. The whole-key restore puts the player's value back, after a killed run on the next command.
                if (peer.Bare && !options.Sound)
                {
                    Game.MuteMasterVolume();
                }

                var args = Args(peer);
                var ours = peers.Where(p => p.Game is not null).Select(p => p.Game!.Id).ToList();
                peer.Game = batchDir is null ? Game.Launch(gameDir, args, ours, options.Steam)
                    : BatchRun.LaunchMember(batchDir, siblings => Game.Launch(gameDir, args, [.. ours, .. siblings], options.Steam));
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

                // Written at once, so a live run's run.json names its games. The foreground watch writes focus from its own thread.
                games.Add(RunGame.Launched(group ? peer.Name : null, peer.Game));
                lock (focus)
                lock (foreground)
                {
                    File.WriteAllText(Path.Combine(runDir, Runs.Record), JsonSerializer.Serialize(record, Runs.Json));
                }

                if (group)
                {
                    launched.Add(new() { ["name"] = peer.Name, ["role"] = peer.Spec.Role, ["tier"] = peer.Spec.Tier, ["pid"] = peer.Game.Id, ["plugins"] = peer.Entries, ["args"] = args, ["audio"] = peer.Audio });
                }

                progress.WriteLine($"launched pid {peer.Game.Id}{(group ? $" ({peer.Name})" : "")}, run folder {runDir}");
            }

            // The empty-monitor rule, checked once, as soon as the host's window shows; the group's own games are no other app.
            // Null under --show, in computer use, and until then.
            bool? alone = null;
            bool? MonitorEmpty()
            {
                if (alone is null && !options.Show && !computerUse && game is { HasExited: false }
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

            // A group's windows take their cells on the host's monitor as they appear and go down unless it is empty, every
            // peer's audio sessions are read (never set) into run.json, and the game port's binds are read from outside on every
            // tick from the host's launch on, through every gate's wait: the port held anywhere but the bind patch's address kills every process of the group.
            void GroupTick()
            {
                foreach (var bare in peers.Where(p => p.Bare && p.Game is not null))
                {
                    GroupRun.TickBare(bare, started);
                }

                AudioSession.Look(peers);

                foreach (var peer in windowed.Where(p => !p.Placed && p.Game is { HasExited: false }))
                {
                    var window = Game.MainWindow(peer.Game!);
                    if (window != IntPtr.Zero)
                    {
                        hostArea ??= WindowLayout.WorkArea(window);
                        WindowLayout.Place(window, hostWindow is { } size
                            ? WindowLayout.Centered(options.Monitor?.Bounds ?? WindowLayout.MonitorBounds(window), size)
                            : WindowLayout.Cell(hostArea.Value, windowed.IndexOf(peer), windowed.Count));
                        peer.Placed = true;
                    }
                }

                lock (focus)
                {
                    foreach (var peer in peers.Where(p => p.Placed && !p.Minimized && p.Game is { HasExited: false } && MonitorEmpty() == false))
                    {
                        peer.Minimized = Game.Minimize(peer.Game!) == true;
                    }
                }

                if (GroupRun.OutsideBind(udp) is { } bind)
                {
                    peers.Where(p => p.Game is { HasExited: false }).Reverse().ToList().ForEach(p => RunEnding.Kill(p));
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
                bool due = computerUse ? interpreter?.Ready == true && pid != game.Id : front is not null || !show;
                bool? done = null;
                // Once the owner has taken over, the window and its focus are theirs.
                if (due && interpreter?.TakenOver != true && (interpreter?.FirstStepT is null || focusTimes.Count == 0) && (grab || (DateTime.UtcNow - lastFocusAction).TotalSeconds > 1))
                {
                    if (computerUse)
                    {
                        done = Game.BringToFront(game);
                    }
                    else if (show)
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

                    if (game is null)
                    {
                        return;
                    }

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
                Report, () => cancelled, speed: speed.Speed, stage: options.Stage, readyTimeoutS: options.Join is not null ? scenario.TimeoutS : null);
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
                record["under_test"] = host.UnderTest.Select(u => new { u.Source, u.FramePrefixes });
                record["loaded"] = host.Loaded.Select(u => new { u.Source, u.FramePrefixes });
                record["plugin_lines"] = host.PluginLines;
                File.WriteAllText(Path.Combine(runDir, Runs.Record), JsonSerializer.Serialize(record, Runs.Json));
                artifactLines.ForEach(Console.Error.WriteLine);
                if (options.ComputerUse is { } allowed)
                {
                    ComputerUseLines(allowed, game!.Id, runDir).ForEach(Console.WriteLine);
                }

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

            // A launch that reached ready leaves its game, PlayerPrefs and mission to stop (or to the next command's recovery).
            if (!handedOff)
            {
                if (!options.Show && game is { HasExited: false })
                {
                    focus["minimized_at_end"] = Game.IsMinimized(game);
                }

                // A game the runner killed earlier has exited by the time it is stopped; it keeps the kill as its cause.
                string StopPeer(RunPeer peer)
                {
                    var (how, cause) = RunEnding.Stop(peer.Game, peer.Channel);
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
                    peers.Where(p => p.Game is { HasExited: false } && (outside || (!p.Bare && p.Trace.Header is null))).Reverse().ToList().ForEach(p => RunEnding.Kill(p));
                    record["port_binds"] = GroupRun.PortBinds(udp);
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

                record["duration_s"] = Math.Round((DateTime.UtcNow - started).TotalSeconds, 1);
                record["restore"] = session is null
                    ? BatchRun.RestoreMember(runDir, missionOwned ? missionFolder : null, Report)
                    : RunEnding.Restore(session.Release, prefsSaved ? prefsBefore : null, missionOwned ? missionFolder : null, missionsBefore, runDir, live ? gameDir : null, Report);
                RunEnding.Collect(runDir, Report, batchMember: session is null);
            }

            Game.ClearJoinFiles(options.Join, target: false);
        }

        trace.ReadNew();
        var underTest = peers.SelectMany(p => p.UnderTest).ToList();
        var noise = peers.Where(p => !p.Bare).SelectMany(p => RunEnding.JudgeLogs(p.Dir, p.UnderTest, p.Loaded, r => Report(group ? r with { Label = $"{p.Name}: {r.Label}" } : r))).ToList();
        var verdict = Verdict.Decide(results, scenario.Steps.Count, interpreter?.OutsideTouches() ?? new(), scenario.Measure);
        double focused = RunEnding.FocusedSeconds(trace.Records);
        RunEnding.CompressTraces(peers.Select(p => p.Dir), results, verdict.Reason);
        var files = RunEnding.Files(runDir, verdict: true);
        string tested = string.Join(", ", underTest.Select(u => u.Source).Distinct());
        var speedReport = SpeedPlan.Report(speed, sampleHz, trace.Records);
        var summary = new RunSummary
        {
            Verdict = Verdict.Word(verdict.Outcome), Reason = verdict.Reason, ExitCode = verdict.ExitCode,
            Headline = $"{Verdict.Word(verdict.Outcome)} {scenario.Name}  {record["duration_s"]} s  {scenario.Tier}  focused {Format.Number(focused)} s  game build {record["game_build"]}{(tested.Length > 0 ? "  " + tested : "")}",
            Notes = new[] { Verdict.RestoreProblem(results, verdict), Verdict.PlayerLoss(results, trace.Records), options.SteamMp ? "Multiplayer allowed under --steam-mp." : null,
                options.Headless ? Story.HeadlessNote : options.Potato ? Story.PotatoNote : null }.OfType<string>().ToList(),
            Steps = results, Records = interpreter?.Records ?? new(), Noise = noise, Speed = speedReport,
            Artifacts = artifactLines,
            NotRun = scenario.Steps.Skip(results.Count(r => StepKinds.IsScenarioStep(r.Kind))).Select(s => $"{s.Kind,-7} {s.Label}".TrimEnd()).ToList(),
        };
        File.WriteAllText(Path.Combine(runDir, Runs.Verdict), JsonSerializer.Serialize(summary, Runs.Json));
        File.WriteAllText(Path.Combine(runDir, Runs.Record), JsonSerializer.Serialize(record, Runs.Json));
        File.WriteAllText(Path.Combine(runDir, Runs.Story), Story.Build(new StoryRun
        {
            Scenario = scenario.Name, Tier = scenario.Tier, GameBuild = (string)record["game_build"]!, Folder = runDir,
            DurationS = (double)record["duration_s"]!, FocusedS = focused, Window = (string)focus["window"]!, Repo = repo,
            Plugins = peers.SelectMany(p => p.PluginLines.Select(line => group ? $"{p.Name}: {line}" : line)).ToList(), TestedSources = underTest, Files = files, Noise = noise,
            Artifacts = artifactLines,
            NotRun = summary.NotRun, Notes = summary.Notes, Speed = SpeedPlan.Line(speedReport),
            Locked = lockChanges.Count > 0 ? string.Join(", ", lockChanges) + " after launch" : "",
            Install = RunEnding.InstallLine(record.GetValueOrDefault("install_writes") as List<string> ?? new(), (Dictionary<string, object>)record["restore"]!),
            LaunchedBy = (string)record["launched_by"]!, Exit = RunGame.ExitLine(games), GameArgs = options.GameArgs ?? [],
        }, verdict, results, trace.Records));

        (options.Digest ? Digest.Lines(summary, runDir) : Digest.VerdictBlock(summary, runDir, files)).ForEach(Console.WriteLine);
        return verdict;
    }

    /// <summary>
    /// What a computer-use session prints at its hand-off (decision 15): the always_allowed_app_ids entries that let Codex's
    /// computer use act on the session's apps without asking, which Codex keeps in <c>$CODEX_HOME/config.toml</c> and the
    /// framework never writes, and the prompt that points Codex at the game. A JSON array of strings is a TOML array as written.
    /// </summary>
    static List<string> ComputerUseLines(IReadOnlyList<string> apps, int pid, string runDir) =>
    [
        "computer use: Codex asks before it uses an app; choose Always allow for these, or merge this into $CODEX_HOME/config.toml:",
        "  [computer_use.windows]",
        $"  always_allowed_app_ids = {JsonSerializer.Serialize(apps, Runs.OneLine)}",
        "computer use: prompt Codex in the ChatGPT desktop app (Codex mode, Computer Use on) like this:",
        $"  @Computer In the Nuclear Option window ({apps[0]}, pid {pid}), <the UI interaction>. Drive only that "
            + "interaction, never the flight controls. After each action read what changed with no-agentic call state (or call ui filter=<name>, "
            + $"call config); call something at least every 10 minutes or the session quits. When done, run no-agentic stop and read story.md in {runDir}.",
    ];

    /// <summary>
    /// The path of <c>.agentic/runs/&lt;stamp&gt;-&lt;scenario&gt;/</c> under the current directory, created once the session is
    /// taken. <c>.agentic</c> ignores itself in git, so a mod repo needs no edit.
    /// </summary>
    internal static string RunFolder(string scenario) => Path.Combine(AgenticRoot(), "runs", $"{DateTime.Now:yyyyMMdd-HHmmss}-{scenario}");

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
