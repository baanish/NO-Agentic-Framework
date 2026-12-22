using System.Globalization;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

internal static class CliArguments
{
    internal static readonly Dictionary<string, string[]> Flags = new()
    {
        ["run"] = ["game-dir", "show", "resolution", "monitor", "digest", "steam-mp", "save-mission", "speed", "realtime", "uncapped", "steam", "no-rawinput", "game-arg", "join", "activate", "no-activate", "sound", "potato", "headless", "units", "seed"],
        ["launch"] = ["game-dir", "show", "resolution", "monitor", "input", "stage", "sound", "steam-mp", "save-mission", "uncapped", "steam", "no-rawinput", "game-arg", "activate", "potato", "headless", "units", "seed"],
        ["smoke"] = ["live", "game-dir", "show", "resolution", "monitor", "digest", "uncapped", "no-rawinput", "game-arg", "potato"],
        ["selftest"] = ["game-dir", "show", "resolution", "monitor", "digest", "uncapped", "no-rawinput", "game-arg", "potato"],
        ["lint"] = ["list", "game-dir", "save-mission", "steam-mp", "join"],
        ["queue"] = ["game-dir", "show", "resolution", "monitor", "digest", "speed", "realtime", "uncapped", "steam", "no-rawinput", "game-arg", "activate", "no-activate", "sound", "potato", "headless", "units", "seed", "stop-if-running", "stop-on-failure", "rerun", "receipt"],
        ["batch"] = ["game-dir", "resolution", "speed", "realtime", "uncapped", "no-rawinput", "game-arg", "potato", "headless", "units", "seed"],
        ["prune"] = ["root", "older-than", "media", "all", "apply"],
        ["replay"] = ["game-dir"],
        ["doctor"] = ["game-dir"], ["game-version"] = ["game-dir"], ["status"] = [], ["digest"] = [], ["trace"] = ["grep", "kind", "peer", "limit"], ["call"] = [], ["stop"] = ["any-folder"], ["mcp"] = [], ["version"] = [],
    };
    internal static readonly string[] Values = ["units", "seed", "game-dir", "resolution", "monitor", "save-mission", "speed", "game-arg", "join", "grep", "kind", "peer", "limit", "root", "older-than", "stop-if-running"];

    internal const string Usage = """
        usage: no-agentic <command> [options]

        run <check>.scenario.jsonc: runs a scenario on the game and prints its verdict.
            [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--digest] [--steam-mp]
            [--save-mission <title>] [--speed <n>|--realtime] [--uncapped] [--steam] [--no-rawinput] [--game-arg <arg> ...]
            [--sound] [--join <SteamID64>|<address>:<port>|@<file>] [--activate|--no-activate] [--potato|--headless]
            [--units imperial|metric] [--seed <n>]
        queue <queue file>: runs the scenarios a file lists, one path a line, one after another.
            [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--digest] [--receipt]
            [--speed <n>|--realtime] [--uncapped] [--steam] [--no-rawinput] [--game-arg <arg> ...] [--sound]
            [--activate|--no-activate] [--potato|--headless] [--units imperial|metric] [--seed <n>]
            [--stop-if-running <name>[,<name>...]] [--stop-on-failure] [--rerun]
        batch <check>.scenario.jsonc ...: runs several single-player scenarios at once, each in its own game.
            [--game-dir <dir>] [--resolution <w>x<h>] [--speed <n>|--realtime] [--uncapped] [--no-rawinput]
            [--game-arg <arg> ...] [--potato|--headless] [--units imperial|metric] [--seed <n>]
        smoke <build folder>|installed:<id>: loads a mod with no scenario and checks its log for errors.
            [--live] [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--digest]
            [--uncapped] [--no-rawinput] [--game-arg <arg> ...] [--potato]
        selftest: runs the framework's own six scenarios on the game and checks each exit code.
            [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--digest] [--uncapped]
            [--no-rawinput] [--game-arg <arg> ...] [--potato]
        lint <check>.scenario.jsonc: checks a scenario and its mission without the game.
            [--game-dir <dir>] [--save-mission <title>] [--steam-mp|--join <SteamID64>|<address>:<port>|@<file>]
        lint <file>.queue [--game-dir <dir>]: checks a queue file and every scenario it lists.
        lint --list: prints every step, argument, condition, path and event a scenario can use.
        launch <check>.scenario.jsonc: boots a scenario's mission and keeps the game running for call.
            [--game-dir <dir>] [--show] [--resolution <w>x<h>] [--monitor <w>x<h>|primary] [--input] [--stage] [--sound]
            [--steam-mp] [--save-mission <title>] [--uncapped] [--steam] [--no-rawinput] [--game-arg <arg> ...]
            [--activate] [--potato|--headless] [--units imperial|metric] [--seed <n>]
        call <command> [key=value ...]: sends one command to the launched game and prints its JSON reply.
        stop [--any-folder]: ends the live session and restores the PC.
        status [<run folder>]: prints whether a session is live and whether the last restore finished.
        digest <run folder>: prints a finished run's verdict and every step that did not pass.
        trace <run folder> [--grep <text>] [--kind h|s|e|c|l|truth] [--peer <name>] [--limit <n>]: prints matching trace lines.
        replay <run folder> [--game-dir <dir>]: runs a seeded run again with the same commands.
        doctor [--game-dir <dir>]: checks everything a launch needs, without launching.
        game-version [<file or mod folder> ...] [--game-dir <dir>]: prints the game's version, or checks a mod's labels against it.
        prune [--root <dir>] [--older-than <days>] [--media|--all] [--apply]: prints what it would clear from old run folders, and clears it only when told to apply.
        version: prints the version of the tool and its plugin.
        mcp: serves these commands as MCP tools over stdio.

        A run exits 0 PASS or MEASURED, 1 FAIL, 2 INCONCLUSIVE or refused. Runs are written to .agentic/runs/ in the current directory.
        What each option does: https://github.com/baanish/no-agentic-framework/blob/main/docs/REFERENCE.md
        """;

    /// <summary>The one flag given once per value; its value may start with "--", so a Doorstop flag reaches <see cref="Game.GameArgError"/> to be refused by name.</summary>
    internal const string GameArg = "game-arg";

    /// <summary>Every value of <c>--game-arg</c>, in order.</summary>
    internal static List<string> GameArgs(string[] args) =>
        args.Select((a, i) => (a, i)).Where(p => p.a == "--" + GameArg && p.i + 1 < args.Length).Select(p => args[p.i + 1]).ToList();

    /// <summary>
    /// Whether the plugin refuses the game window's activations but a click in it (<see cref="Protocol.NoActivateFlag"/>).
    /// On by default, so a run, smoke, selftest or launch nobody watches leaves the person's window in front. A launch a
    /// person plays (<c>--input</c>, <c>--stage</c>) and <c>--activate</c> turn the refusal
    /// off; the runner's own focus hand-back still applies. <c>--no-activate</c> is the default spelled out.
    /// </summary>
    internal static bool NoActivate(string[] args) =>
        !Has(args, "activate") && !(args is ["launch", ..] && (Has(args, "input") || Has(args, "stage")));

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

    /// <summary><c>--seed</c>'s value, which <see cref="Validate"/> has already checked is a whole number; null without it.</summary>
    internal static int? Seed(string[] args) => Value(args, "seed") is { } seed ? int.Parse(seed, CultureInfo.InvariantCulture) : null;

    /// <summary>The value after <c>--&lt;flag&gt;</c>, null without one.</summary>
    internal static string? Value(string[] args, string flag) => IndexOf(args, flag) is >= 0 and var at && at + 1 < args.Length ? args[at + 1] : null;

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
            return $"unknown command '{args.FirstOrDefault()}'; valid commands: {string.Join(", ", Flags.Keys)}";
        }

        bool queueLint = args is ["lint", var path, ..] && RunQueue.IsQueuePath(path);
        if (queueLint) flags = ["game-dir"];
        string valid = $"valid arguments for {args[0]}: " + (queueLint ? "<file>.queue " : args[0] is "run" or "launch" or "lint" ? "<scenario> " : args[0] == "batch" ? "<scenario> ... " : args[0] == "game-version" ? "<file or mod folder> ... "
            : args[0] == "smoke" ? "<entry> " : args[0] == "queue" ? "<queue file> " : args[0] is "digest" or "trace" or "replay" ? "<run folder> " : args[0] == "call" ? "<command> key=value ... " : "")
            + string.Join(", ", flags.Select(f => "--" + f));
        int positional = args[0] is "run" or "launch" or "smoke" or "queue" or "digest" or "trace" or "replay" or "call" || args[0] == "lint" && (queueLint || !args.Contains("--list")) ? 1 : 0;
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
            if (flag is "root" or "game-dir" && DrivePathError(args[i]) is { } error) return error;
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
