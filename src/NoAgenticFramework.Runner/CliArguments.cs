using System.Globalization;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

internal static class CliArguments
{
    internal static readonly Dictionary<string, string[]> Flags = new()
    {
        ["run"] = ["game-dir", "show", "resolution", "monitor", "digest", "steam-mp", "save-mission", "speed", "realtime", "uncapped", "steam", "no-rawinput", "game-arg", "join", "activate", "no-activate", "sound", "potato", "headless", "units", "seed"],
        ["launch"] = ["game-dir", "show", "resolution", "monitor", "input", "stage", "mute", "sound", "computer-use", "allow-apps", "steam-mp", "save-mission", "uncapped", "steam", "no-rawinput", "game-arg", "activate", "potato", "headless", "units", "seed"],
        ["smoke"] = ["live", "game-dir", "show", "resolution", "monitor", "digest", "uncapped", "no-rawinput", "game-arg", "potato"],
        ["selftest"] = ["game-dir", "show", "resolution", "monitor", "digest", "uncapped", "no-rawinput", "game-arg", "potato"],
        ["lint"] = ["list", "game-dir", "save-mission", "steam-mp", "join"],
        ["sweep"] = ["game-dir", "monitor", "presentmon", "no-rawinput", "game-arg", "potato"],
        ["queue"] = ["game-dir", "show", "resolution", "monitor", "digest", "speed", "realtime", "uncapped", "steam", "no-rawinput", "game-arg", "activate", "no-activate", "sound", "potato", "headless", "units", "seed", "stop-if-running", "stop-on-failure", "rerun", "receipt"],
        ["batch"] = ["game-dir", "resolution", "speed", "realtime", "uncapped", "no-rawinput", "game-arg", "potato", "headless", "units", "seed"],
        ["prune"] = ["root", "older-than", "media", "all", "apply"],
        ["replay"] = ["game-dir"],
        ["doctor"] = ["game-dir"], ["game-version"] = ["game-dir"], ["status"] = [], ["digest"] = [], ["trace"] = ["grep", "kind", "peer", "limit"], ["call"] = [], ["stop"] = ["any-folder"], ["mcp"] = [], ["version"] = [],
    };
    internal static readonly string[] Values = ["units", "seed", "game-dir", "resolution", "monitor", "save-mission", "speed", "allow-apps", "game-arg", "join", "presentmon", "grep", "kind", "peer", "limit", "root", "older-than", "stop-if-running"];

    internal const string Usage = """
        usage: no-agentic run <check>.scenario.jsonc [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--digest] [--steam-mp]
                                 [--save-mission <title>] [--speed <n>|--realtime] [--uncapped] [--steam] [--no-rawinput] [--game-arg <arg> ...]
                                 [--sound] [--join <SteamID64>|<address>:<port>|@<file>] [--activate|--no-activate] [--potato|--headless] [--units imperial|metric]
                                 [--seed <n>]
               no-agentic queue <queue file> [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--digest] [--receipt] [--speed <n>|--realtime]
                                 [--uncapped] [--steam] [--no-rawinput] [--game-arg <arg> ...] [--sound] [--activate|--no-activate] [--potato|--headless] [--units imperial|metric]
                                 [--seed <n>] [--stop-if-running <name>[,<name>...]] [--stop-on-failure] [--rerun]
               no-agentic batch <check>.scenario.jsonc ... [--game-dir <dir>] [--resolution <w>x<h>] [--speed <n>|--realtime] [--uncapped] [--no-rawinput] [--game-arg <arg> ...] [--potato|--headless] [--units imperial|metric] [--seed <n>]
               no-agentic smoke <build folder>|installed:<id> [--live] [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--digest] [--uncapped] [--no-rawinput] [--game-arg <arg> ...] [--potato]
               no-agentic lint <check>.scenario.jsonc [--game-dir <dir>] [--save-mission <title>] [--steam-mp|--join <SteamID64>|<address>:<port>|@<file>]
               no-agentic lint <file>.queue [--game-dir <dir>]
               no-agentic lint --list
               no-agentic selftest [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--digest] [--uncapped] [--no-rawinput] [--game-arg <arg> ...] [--potato]
               no-agentic sweep <name>.sweep.jsonc [--game-dir <dir>] [--monitor <w>x<h>|primary] [--presentmon <PresentMon exe>] [--no-rawinput] [--game-arg <arg> ...] [--potato]
               no-agentic replay <run folder> [--game-dir <dir>]
               no-agentic digest <run folder>
               no-agentic trace <run folder> [--grep <text>] [--kind h|s|e|c|l|truth] [--peer <name>] [--limit <n>]
               no-agentic launch <check>.scenario.jsonc [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--input] [--stage] [--sound|--mute]
                                 [--computer-use [--allow-apps <exe or app id>,...]] [--steam-mp] [--save-mission <title>] [--uncapped]
                                 [--steam] [--no-rawinput] [--game-arg <arg> ...] [--activate] [--potato|--headless] [--units imperial|metric] [--seed <n>]
               no-agentic call <command> [key=value ...]
               no-agentic stop [--any-folder]
               no-agentic doctor [--game-dir <dir>]
               no-agentic game-version [<file or mod folder> ...] [--game-dir <dir>]
               no-agentic status [<run folder>]
               no-agentic version
               no-agentic prune [--root <dir>] [--older-than <days>] [--media|--all] [--apply]
               no-agentic mcp
        Exit code 0 PASS (or MEASURED), 1 FAIL, 2 INCONCLUSIVE; lint exits 0 when clean, 2 on errors. Run folders go
        under .agentic/runs/ in the current directory. smoke runs in mirror; smoke installed:<id> --live runs the real install in live. The game window is minimized as soon as it appears,
        without activating another; --show keeps it restored and hands focus back to the window that had it, as does a monitor that shows
        no other app's window. The window is 1280x720; --resolution <w>x<h> on run, batch, queue, smoke, selftest or launch requests a
        borderless window of that size instead. Unity can clamp sizes that exceed the monitor. A batch's games and a group's
        windowed peers tile the monitor as normal windows with a title bar, restored with focus handed back; on batch,
        --resolution sets each game's frame size.
        --monitor <w>x<h> (the one monitor of that size and orientation, such as
        2560x1440) or --monitor primary moves the window onto that monitor, borderless at its full size unless --resolution
        names another, and keeps it shown there with focus handed back, as --show does. A group's windows tile the host's
        monitor, or the --monitor one; a group whose only windowed peer is the host takes --resolution for that window.
        run plays the scenario at 4x sim speed by default, switching after its first wait step and running perf brackets, screenshots,
        slices and restarts at 1x; --speed <n> (above 0, up to 4) or --realtime (1x) overrides the scenario's "speed". A scenario
        with fly mode=ai, a held act or peers plays at 1x unless its "speed" says otherwise; its own time steps are never overridden.
        --digest prints only the verdict line, the speed the run played at, every step that did not pass with the values that
        decided it, the steps never run, other mods' noise as one count and the run folder; digest prints the same for a finished run's folder.
        The plugin refuses every activation of the game window but a click in it, from the moment it loads until the owner takes
        over, so neither the game's own request for the foreground nor one Windows makes later moves the person's focus. launch --input, --stage and --computer-use
        turn the refusal off, as does --activate on run or launch. --no-activate on run is the default spelled out.
        launch boots the scenario's mission, ignoring its steps, and prints {"pid", "port", "run"} once it is ready.
        --stage runs every step with input locked first, then freezes at 0x and gives the person free camera and input.
        For a helicopter, call fly mode=hold alt_agl_m=150 hdg_deg=90 [pitch_deg=5]. See lint --list for takeoff and landing.
        call prints the plugin's JSON reply (exit 0 ok, 1 refused by the game, 2 not delivered); stop quits, restores and writes
        story.md, and refuses a live session started in another folder unless --any-folder is given.
        A launch session ends after 600 s without a call, a --computer-use one included, and the next run, smoke,
        selftest, launch, call or stop recovers it. launch --input and a completed --stage never idle-quit.
        doctor tests launch permissions and prerequisites without launching; exit 0 when all are ok, 2 when blocked.
        status reads session and restore state without changing it; an optional run folder selects a finished run.
        version (or --version) prints the runner's version, its bundled plugin's version and the commit it was built from, when known.
        --steam-mp on run or launch hosts the scenario's mission as a Steam game (another PC joins with -autoConnect <host
        SteamID64> from a different Steam account) and allows Steam or UDP multiplayer; it refuses peers and restart. The game has no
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
        --no-rawinput keeps the game's saved input source instead of adding -rawinput to avoid slow DirectInput startup.
        --game-arg <arg>, once per argument, adds it to the game's command line after the runner's own (such as
        --game-arg -force-d3d12); an argument the runner sets itself is refused.
        --potato on run, launch, smoke, selftest or sweep cuts the game's graphics for a PC with a weak GPU, in that game only and
        never in the player's settings: no shadows, extra lights, MSAA, anisotropic filtering, post processing or grass, render
        scale 0.5, LOD bias 0.25, the shortest tree range and the least cloud detail. Flight, AI and every value a check reads except
        frame times are unchanged; frame times and pictures compare only with other --potato runs. launch --stage refuses it.
        --headless on run or launch is --potato with no scene drawn: every camera culls everything, and screenshot and video
        are refused. Frame times compare only with other --headless runs. launch --stage refuses it.
        --seed <n> on run, launch, batch or queue pins the game's random stream to n at each mission start and runs one physics
        step a frame, the frame cap setting sim speed, so two runs of one seed repeat each other until the first command that
        changes the sim, or another split docs/REFERENCE.md names. It needs offline single player and refuses --uncapped and
        perf or slices steps, since it paces the frames.
        In single player or on the host, use call act service=true for parked resupply. After leaving the aircraft,
        call respawn "airbase=<name>" aircraft=<owned jsonKey> requests another. Scenario steps wait for respawned.
        A different mission still fails the ready gate. For a person to pick their own aircraft, launch a scenario on the
        menu_start template with "observe": true, which starts on the game's faction screen with no aircraft, or write the
        mission with --save-mission <title> and let them open it from the game's menu.
        Physical input stays off in every run and session; launch --input leaves it on for a person to take over.
        The game's sound stays off in every run and session, by AudioListener.volume in the game, never the PC's volume;
        --sound on run or launch leaves it on, for a person listening. --mute, the default, says so explicitly.
        In every run and session the takeover key (F6 by default) in the game window hands the owner their input and the
        game's sound until it is pressed again, and the panel key (F7 by default) opens the in-game panel: camera views of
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
        --stop-on-failure ends the queue after the first new FAIL or INCONCLUSIVE, including a refused line.
        .agentic/queues/<file name>/ keeps each line's run and verdict, so a queue started again skips the lines already run; a
        stop file there ends the queue before its next run. Exit 0 when every run passed or measured, 1 on a FAIL, 2 on an
        INCONCLUSIVE or a stop.
        mcp serves these commands as MCP tools over stdio, for an agent's MCP client.
        """;

    /// <summary>The one flag given once per value; its value may start with "--", so a Doorstop flag reaches <see cref="Game.GameArgError"/> to be refused by name.</summary>
    internal const string GameArg = "game-arg";

    /// <summary>Every value of <c>--game-arg</c>, in order.</summary>
    internal static List<string> GameArgs(string[] args) =>
        args.Select((a, i) => (a, i)).Where(p => p.a == "--" + GameArg && p.i + 1 < args.Length).Select(p => args[p.i + 1]).ToList();

    /// <summary>
    /// Whether the plugin refuses the game window's activations but a click in it (<see cref="Protocol.NoActivateFlag"/>).
    /// On by default, so a run, smoke, selftest, sweep or launch nobody watches leaves the person's window in front. A launch a
    /// person plays or Codex drives (<c>--input</c>, <c>--stage</c>, <c>--computer-use</c>) and <c>--activate</c> turn the refusal
    /// off; the runner's own focus hand-back still applies. <c>--no-activate</c> is the default spelled out.
    /// </summary>
    internal static bool NoActivate(string[] args) =>
        !Has(args, "activate") && !(args is ["launch", ..] && (Has(args, "input") || Has(args, "stage") || Has(args, "computer-use")));

    /// <summary>Where <c>--&lt;flag&gt;</c> stands among the arguments, never a <c>--game-arg</c> value that happens to spell it; -1 without one.</summary>
    internal static int IndexOf(string[] args, string flag)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--" + GameArg)
            {
                i++;
            }
            else if (args[i] == "--" + flag)
            {
                return i;
            }
        }

        return -1;
    }

    internal static bool Has(string[] args, string flag) => IndexOf(args, flag) >= 0;

    /// <summary>The value after <c>--&lt;flag&gt;</c>, never a <c>--game-arg</c> value that happens to spell the flag; null without one.</summary>
    /// <summary><c>--seed</c>'s value, which <see cref="Validate"/> has already checked is a whole number; null without it.</summary>
    internal static int? Seed(string[] args) => Value(args, "seed") is { } seed ? int.Parse(seed, CultureInfo.InvariantCulture) : null;

    internal static string? Value(string[] args, string flag)
    {
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--" + GameArg)
            {
                i++;
            }
            else if (args[i] == "--" + flag)
            {
                return i + 1 < args.Length ? args[i + 1] : null;
            }
        }

        return null;
    }

    /// <summary>
    /// <c>--join</c>'s target as the game gets it, or why it is refused: a SteamID64 or <c>&lt;address&gt;:&lt;port&gt;</c> with no
    /// password, since the command line lands in run.json, <c>status</c> and the game's own logs; or <c>@&lt;file&gt;</c> made a full
    /// path against <paramref name="cwd"/>, since the game resolves a relative one against its own folder. A password goes only in
    /// that file's body, which is never logged or recorded.
    /// </summary>
    internal static (string? Join, string? Error) Join(string[] args, string cwd)
    {
        if (Value(args, "join") is not { } value)
        {
            return (null, null);
        }

        if (value.StartsWith(JoinRules.FilePrefix, StringComparison.Ordinal))
        {
            string file = value[JoinRules.FilePrefix.Length..];
            return file.Length == 0 ? (null, "--join @<file> needs a file path") : (JoinRules.FilePrefix + Path.GetFullPath(file, cwd), null);
        }

        var target = JoinRules.Parse(value);
        return target.Error is { } error ? (null, "--join: " + error)
            : target.Password is not null ? (null, "--join: a password goes only in the body of an @<file> target, never on the command line")
            : (value.Trim(), null);
    }

    /// <summary>
    /// The arguments with a command's positional (the scenario, entry or folder) moved straight after the command, so options
    /// may come before it: <c>launch --stage --monitor 3840x2160 scene.scenario.jsonc</c>. The first argument that is neither a
    /// flag nor a flag's value is the positional; anything else is left for <see cref="Validate"/> to judge.
    /// </summary>
    internal static string[] PositionalFirst(string[] args)
    {
        if (args.Length < 3 || args[0] is "call" or "batch" or "game-version" || !Flags.ContainsKey(args[0]) || !args[1].StartsWith("--")) return args;
        for (int i = 1; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) return args.Take(1).Append(args[i]).Concat(args.Skip(1).Take(i - 1)).Concat(args.Skip(i + 1)).ToArray();
            if (Values.Contains(args[i][2..])) i++;
        }
        return args;
    }

    static string? DrivePathError(string path, string prefix = "")
    {
        if (!OperatingSystem.IsWindows() || path is not ['/', var drive, '/', ..] || !char.IsAsciiLetter(drive)) return null;
        string rooted = Path.GetFullPath(path[..3]).Replace('\\', '/');
        return $"Ambiguous {prefix}{path[..3]} prefix: use {prefix}{char.ToUpperInvariant(drive)}:/ for the drive or {prefix}{rooted} for the folder on the current drive";
    }

    internal static string? Validate(string[] args)
    {
        if (args.Length == 0 || !Flags.TryGetValue(args[0], out var flags))
        {
            return $"unknown command; valid commands: {string.Join(", ", Flags.Keys)}";
        }

        bool queueLint = args is ["lint", var path, ..] && RunQueue.IsQueuePath(path);
        if (queueLint) flags = ["game-dir"];
        string valid = $"valid arguments for {args[0]}: " + (queueLint ? "<file>.queue " : args[0] is "run" or "launch" or "lint" ? "<scenario> " : args[0] == "batch" ? "<scenario> ... " : args[0] == "game-version" ? "<file or mod folder> ... "
            : args[0] == "smoke" ? "<entry> " : args[0] == "sweep" ? "<sweep file> " : args[0] == "queue" ? "<queue file> " : args[0] is "digest" or "trace" or "replay" ? "<run folder> " : args[0] == "call" ? "<command> key=value ... " : "")
            + string.Join(", ", flags.Select(f => "--" + f));
        int positional = args[0] is "run" or "launch" or "smoke" or "sweep" or "queue" or "digest" or "trace" or "replay" or "call" || args[0] == "lint" && (queueLint || !args.Contains("--list")) ? 1 : 0;
        if (args[0] is "batch" or "game-version") positional = args.Skip(1).TakeWhile(a => !a.StartsWith("--")).Count();
        if (args[0] == "batch" && positional == 0) return "a batch needs at least one scenario; " + valid;
        if (positional == 1 && (args.Length < 2 || args[1].StartsWith("--"))) return "missing argument; " + valid;
        var seen = new HashSet<string>();
        if (args[0] == "status" && args.Length == 2 && !args[1].StartsWith("--")) return DrivePathError(args[1]);
        for (int i = 1; i <= positional && args[0] != "call"; i++)
        {
            string prefix = args[0] == "smoke" && args[i].StartsWith("content:", StringComparison.Ordinal) ? "content:" : "";
            if (DrivePathError(args[i][prefix.Length..], prefix) is { } error) return error;
        }
        for (int i = 1 + positional; i < args.Length; i++)
        {
            if (args[0] == "call" && !args[i].StartsWith("--") && args[i].Contains('=')) continue;
            string flag = args[i].StartsWith("--") ? args[i][2..] : "";
            if (!flags.Contains(flag) || !seen.Add(flag) && flag != GameArg) return $"unknown or repeated argument '{args[i]}'; {valid}";
            if (Values.Contains(flag) && (++i == args.Length || args[i].StartsWith("--") && flag != GameArg)) return $"--{flag} needs a value; {valid}";
            if (flag == "units" && args[i] is not ("imperial" or "metric")) return "--units must be imperial or metric";
            if (flag is "root" or "game-dir" or "presentmon" && DrivePathError(args[i]) is { } error) return error;
            if (flag == "join" && args[i].StartsWith('@') && DrivePathError(args[i][1..], "@") is { } joinError) return joinError;
            if (flag == "seed" && !int.TryParse(args[i], NumberStyles.None, CultureInfo.InvariantCulture, out _)) return "--seed must be a whole number from 0 to 2147483647";
        }
        if (args is ["call", CommandNames.Ai, ..] && args.Skip(2).Any(a => a.StartsWith(CommandArgs.Route + "=", StringComparison.Ordinal)))
        {
            foreach (string pair in args.Skip(2))
            {
                string key = pair[..pair.IndexOf('=')];
                if (!seen.Add(key)) return $"repeated ai argument {key}";
            }
        }
        return null;
    }

    internal static string? InputFileError(string[] args)
    {
        const int SharingViolation = unchecked((int)0x80070020);
        const int LockViolation = unchecked((int)0x80070021);
        var paths = args switch
        {
            ["queue" or "run" or "launch", var path, ..] => [path],
            ["batch", .. var rest] => rest.TakeWhile(arg => !arg.StartsWith("--")),
            _ => Array.Empty<string>(),
        };
        foreach (string path in paths)
        {
            string file = path;
            try
            {
                file = Path.GetFullPath(path);
                FileAttributes attributes = File.GetAttributes(file);
                if ((attributes & FileAttributes.Directory) != 0) return $"Expected a file: {file}";
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    using var handle = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                }
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                return $"File not found: {file}";
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException)
            {
                return $"Invalid file path: '{path}'";
            }
            catch (IOException e) when (args[0] == "queue" && e.HResult is SharingViolation or LockViolation)
            {
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return e.Message;
            }
        }
        return null;
    }
}
