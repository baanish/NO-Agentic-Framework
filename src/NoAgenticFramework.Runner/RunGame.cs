using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// One game process a run started, an entry of run.json's <c>games</c>. The runner writes the PID and launch time as soon as
/// the game starts, so whoever must end only a run's own games matches its PIDs rather than a start time read off the clock.
/// </summary>
internal sealed class RunGame
{
    /// <summary>The group peer's name; null, and left out, for a single-player run's game.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Peer { get; init; }

    public int Pid { get; init; }

    /// <summary>When Windows started the process, in UTC.</summary>
    public DateTime LaunchedUtc { get; init; }

    /// <summary>
    /// When the process exited, in UTC. Null while it runs, and when no runner saw it end: a launch session's game that quit
    /// without <c>stop</c>, or a run whose runner died, ended later by the next command's recovery.
    /// </summary>
    public DateTime? ExitedUtc { get; set; }

    /// <summary>The process's exit code; null exactly when <see cref="ExitedUtc"/> is.</summary>
    public int? ExitCode { get; set; }

    /// <summary>Who ended the game, a <see cref="GameExit"/> word; null exactly when <see cref="ExitedUtc"/> is.</summary>
    public string? ExitCause { get; set; }

    /// <summary>Whether the game crashed; null while it runs and when no runner saw it end.</summary>
    public bool? Crashed => ExitCode is { } code && ExitCause is { } cause ? GameExit.Crashed(code, cause, CrashDump) : null;

    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CrashDump { get; private set; }

    /// <summary>The file name of the module Windows says a crash faulted in; null, and left out, when Windows logged none for this process.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CrashModule { get; set; }

    /// <summary>The entry for a game just started. A Steam launch's game, opened by PID, already holds the handle the times need.</summary>
    public static RunGame Launched(string? peer, Process game) => new() { Peer = peer, Pid = game.Id, LaunchedUtc = game.StartTime.ToUniversalTime() };

    /// <summary>
    /// How the game ended once it has exited, else null. Every game the runner ends holds a process handle (a Steam launch's
    /// and stop's, opened by PID, take one), so its exit code stays readable after it exits.
    /// </summary>
    public static GameEnd? Ended(Process? game, string cause) => game is { HasExited: true } ? new(game.ExitTime.ToUniversalTime(), game.ExitCode, cause) : null;

    public void Stamp(GameEnd end) => (ExitedUtc, ExitCode, ExitCause) = (end.Utc, end.Code, end.Cause);

    static void CheckCrashes(IReadOnlyList<RunGame> games, string runDir)
    {
        foreach (var game in games.Where(g => g.ExitCause == GameExit.Itself && g.Crashed == false))
        {
            string dir = game.Peer is null ? runDir : Path.Combine(runDir, "peers", game.Peer);
            string folder = Path.Combine(dir, Runs.Crashes);
            game.CrashDump = Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.dmp",
                new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .Any(path => File.GetLastWriteTimeUtc(path) >= game.LaunchedUtc);
        }

        foreach (var game in games.Where(g => g.Crashed == true))
        {
            game.CrashModule ??= FaultingModule(ApplicationErrors(), game);
        }
    }

    /// <summary>The newest Application Error events (ID 1000) in Windows' Application log as XML, newest first; empty when they can't be read.</summary>
    static string ApplicationErrors()
    {
        try
        {
            return Game.Tool("wevtutil", ["qe", "Application", "/q:*[System[Provider[@Name='Application Error'] and EventID=1000]]", "/rd:true", "/c:50", "/f:xml", "/e:Events"]) is (0, var events, _) ? events : "";
        }
        catch (Win32Exception)
        {
            return "";
        }
    }

    /// <summary>
    /// The faulting module of the newest event that is this game's own: its PID and its exact start time, since Windows reuses
    /// PIDs, and its exit code, unless a dump alone told the crash. Null with no such event, or when Windows knew no module.
    /// </summary>
    internal static string? FaultingModule(string applicationErrors, RunGame game)
    {
        XNamespace ns = "http://schemas.microsoft.com/win/2004/08/events/event";
        try
        {
            foreach (var data in XDocument.Parse(applicationErrors).Descendants(ns + "EventData"))
            {
                // By position: Windows 10 writes the same values in the same order as Windows 11, but without their names.
                string Field(int index) => data.Elements(ns + "Data").ElementAtOrDefault(index)?.Value ?? "";
                long Hex(int index) => long.TryParse(Field(index).Replace("0x", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long value) ? value : 0;
                const int moduleName = 3, exceptionCode = 6, processId = 8, processCreationTime = 9;
                if (Hex(processId) == game.Pid && Hex(processCreationTime) == game.LaunchedUtc.Ticks - DateTime.FromFileTimeUtc(0).Ticks
                    && (game.CrashDump || (int)Hex(exceptionCode) == game.ExitCode))
                {
                    return Field(moduleName) is "" or "unknown" ? null : Field(moduleName);
                }
            }
        }
        catch (XmlException)
        {
        }

        return null;
    }

    public static Verdict? UnexpectedExit(IReadOnlyList<RunGame> games, string runDir, IReadOnlyList<PeerSpec>? peers = null)
    {
        CheckCrashes(games, runDir);
        var early = games.Where(g => g.ExitCause == GameExit.Itself).ToList();
        var exited = early.FirstOrDefault(g => g.Crashed == true) ?? early.FirstOrDefault(g => g.ExitCode != 0)
            ?? early.FirstOrDefault(g => peers?.Any(p => p.Name == g.Peer && p.Bare) != true);
        if (exited is null) return null;

        string who = exited.Peer is null ? "the game" : $"peer {exited.Peer}";
        const string when = "before the runner asked it to quit";
        return exited.Crashed == true ? new Verdict(Outcome.Fail, $"{who} {GameExit.Describe(exited)} {when}") { GameCrashed = true }
            : exited.ExitCode == 0 ? new Verdict(Outcome.Inconclusive, $"{Verdict.OwnerPrefix} {who} closed {when}")
            : new Verdict(Outcome.Inconclusive, $"harness: {who} exited with code {exited.ExitCode} {when}");
    }

    /// <summary>The story's Exit line: each game's end, by peer in a group; empty when the record lists no games.</summary>
    public static string ExitLine(IReadOnlyList<RunGame> games) => games.Count == 0 ? ""
        : "Exit: " + string.Join("; ", games.Select(g => (g.Peer is null ? "" : g.Peer + " ") + GameExit.Describe(g))) + ".";

    /// <summary>
    /// Writes <paramref name="exits"/> (PID to how its game ended) into the <c>games</c> of a run.json read back as JSON elements, for
    /// <c>stop</c>, which ends a launch session's games in another process than the one that wrote the record. A game already
    /// given an exit time keeps it.
    /// </summary>
    public static List<RunGame> StampExits(Dictionary<string, object?> record, IReadOnlyDictionary<int, GameEnd> exits, string? runDir = null)
    {
        if (record.GetValueOrDefault("games") is not JsonElement { ValueKind: JsonValueKind.Array } list)
        {
            return new();
        }

        var games = list.Deserialize<List<RunGame>>(Runs.Json)!;
        foreach (var game in games.Where(g => g.ExitedUtc is null && exits.ContainsKey(g.Pid)))
        {
            game.Stamp(exits[game.Pid]);
        }

        if (runDir is not null) CheckCrashes(games, runDir);
        record["games"] = games;
        return games;
    }
}

/// <summary>When a game exited, in UTC, its exit code, and who ended it (a <see cref="GameExit"/> word).</summary>
internal sealed record GameEnd(DateTime Utc, int Code, string Cause);

/// <summary>
/// Who ended a game, as run.json's <c>exit_cause</c> and the story's Exit line tell it, and whether its exit code is a crash.
/// </summary>
internal static class GameExit
{
    /// <summary>The game ended without the runner asking: a crash, the plugin's idle watchdog, a person.</summary>
    public const string Itself = "itself";

    /// <summary>The runner asked it to quit (the plugin's quit command, or a bare peer's window close) and it did.</summary>
    public const string Quit = "quit";

    /// <summary>
    /// The runner killed it: a game that didn't quit within 30 s of being asked, a group peer with no plugin or one bound outside
    /// loopback, a stopped session's clients, selftest's end of the game.
    /// </summary>
    public const string Killed = "killed";

    /// <summary>
    /// A crash: a dump or an NTSTATUS error code (0xC0000000 and up) from a game that ended by itself.
    /// The runner's own kill leaves 0xFFFFFFFF, in the same range, and a game that faults while shutting down after the runner
    /// asked it to quit (a headless client's 0xC000041D) did what it was asked, so neither is a crash; the code stays recorded.
    /// </summary>
    public static bool Crashed(int code, string cause, bool dump = false) => cause == Itself && (Fault(code) || dump);

    static bool Fault(int code) => (uint)code >= 0xC0000000;

    static string Module(RunGame game) => game.CrashModule is { } module ? $" in {module}" : "";

    /// <summary>One game's end in words, with a crash's or a shutdown fault's code in hex.</summary>
    public static string Describe(RunGame game) => (game.ExitCode, game.ExitCause) switch
    {
        ({ } c, { } k) when Crashed(c, k) => $"crashed with 0x{(uint)c:X8}{Module(game)}",
        ({ } c, Itself) when game.CrashDump => $"crashed{Module(game)} (Unity dump, exit code {c})",
        (_, Killed) => "killed by the runner",
        ({ } c, Quit) when Fault(c) => $"quit when the runner asked, then faulted while shutting down with 0x{(uint)c:X8}",
        ({ } c, Quit) => $"quit when the runner asked, code {c}",
        ({ } c, Itself) => $"exited by itself, code {c}",
        _ => "not seen by the runner (the game was gone before stop or recovery looked)",
    };
}
