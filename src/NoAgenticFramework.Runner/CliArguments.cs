using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

internal static class CliArguments
{
    internal static readonly Dictionary<string, string[]> Flags = new()
    {
        ["run"] = ["game-dir", "show", "resolution", "monitor", "digest", "steam-mp", "save-mission", "speed", "realtime", "uncapped", "steam", "game-arg", "join", "activate", "no-activate", "sound", "potato", "headless"],
        ["launch"] = ["game-dir", "show", "resolution", "monitor", "input", "stage", "mute", "sound", "computer-use", "allow-apps", "steam-mp", "save-mission", "uncapped", "steam", "game-arg", "activate", "potato", "headless"],
        ["smoke"] = ["live", "game-dir", "show", "resolution", "monitor", "digest", "uncapped", "potato"],
        ["selftest"] = ["game-dir", "show", "resolution", "monitor", "digest", "uncapped", "potato"],
        ["lint"] = ["list", "game-dir", "save-mission", "steam-mp", "join"],
        ["sweep"] = ["game-dir", "monitor", "presentmon", "potato"],
        ["queue"] = ["game-dir", "show", "resolution", "monitor", "digest", "speed", "realtime", "uncapped", "steam", "game-arg", "activate", "no-activate", "sound", "potato", "headless", "stop-if-running"],
        ["batch"] = ["game-dir", "speed", "realtime", "uncapped", "potato", "headless"],
        ["prune"] = ["root", "older-than", "media", "all", "apply"],
        ["doctor"] = ["game-dir"], ["status"] = [], ["digest"] = [], ["trace"] = ["grep", "kind", "peer", "limit"], ["call"] = [], ["stop"] = [], ["mcp"] = [], ["version"] = [],
    };
    internal static readonly string[] Values = ["game-dir", "resolution", "monitor", "save-mission", "speed", "allow-apps", "game-arg", "join", "presentmon", "grep", "kind", "peer", "limit", "root", "older-than", "stop-if-running"];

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
        if (args.Length < 3 || args[0] is "call" or "batch" || !Flags.ContainsKey(args[0]) || !args[1].StartsWith("--")) return args;
        for (int i = 1; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) return args.Take(1).Append(args[i]).Concat(args.Skip(1).Take(i - 1)).Concat(args.Skip(i + 1)).ToArray();
            if (Values.Contains(args[i][2..])) i++;
        }
        return args;
    }

    internal static string? Validate(string[] args)
    {
        if (args.Length == 0 || !Flags.TryGetValue(args[0], out var flags))
        {
            return $"unknown command; valid commands: {string.Join(", ", Flags.Keys)}";
        }

        string valid = $"valid arguments for {args[0]}: " + (args[0] is "run" or "launch" or "lint" ? "<scenario> " : args[0] == "batch" ? "<scenario> <scenario> ... "
            : args[0] == "smoke" ? "<entry> " : args[0] == "sweep" ? "<sweep file> " : args[0] == "queue" ? "<queue file> " : args[0] is "digest" or "trace" ? "<run folder> " : args[0] == "call" ? "<command> key=value ... " : "")
            + string.Join(", ", flags.Select(f => "--" + f));
        int positional = args[0] is "run" or "launch" or "smoke" or "sweep" or "queue" or "digest" or "trace" or "call" || args[0] == "lint" && !args.Contains("--list") ? 1 : 0;
        if (args[0] == "batch") positional = args.Skip(1).TakeWhile(a => !a.StartsWith("--")).Count();
        if (args[0] == "batch" && positional < 2) return "a batch needs two or more scenarios; " + valid;
        if (positional == 1 && (args.Length < 2 || args[1].StartsWith("--"))) return "missing argument; " + valid;
        var seen = new HashSet<string>();
        if (args[0] == "status" && args.Length == 2 && !args[1].StartsWith("--")) return null;
        for (int i = 1 + positional; i < args.Length; i++)
        {
            if (args[0] == "call" && !args[i].StartsWith("--") && args[i].Contains('=')) continue;
            string flag = args[i].StartsWith("--") ? args[i][2..] : "";
            if (!flags.Contains(flag) || !seen.Add(flag) && flag != GameArg) return $"unknown or repeated argument '{args[i]}'; {valid}";
            if (Values.Contains(flag) && (++i == args.Length || args[i].StartsWith("--") && flag != GameArg)) return $"--{flag} needs a value; {valid}";
        }
        return null;
    }
}
