using System.Diagnostics;
using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// session.json: the command that holds the session (<see cref="Session.Run"/> or <see cref="Session.Launch"/>), its run and
/// mission folders, the game's PID and command port once launched, and when it was last written, which recovery compares
/// with LocalLow's Player.log to tell whether the game was played by hand since. In the live tier, <see cref="LiveGameDir"/>
/// is the install recovery restores (<see cref="LiveInstall.Restore"/>), or names when the run folder is gone. A group's run
/// lists its clients' PIDs in <see cref="ClientPids"/>, and recovery waits until every one is gone. <see cref="Command"/> is the
/// command that wrote it (run, launch, sweep, queue, batch, smoke or selftest), <see cref="CommandFolder"/> the sweep, queue or
/// batch folder it runs in, and <see cref="Runner"/> the runner that wrote it, so status from any install names the owner.
/// <see cref="StartedIn"/> is the command's working folder, which <see cref="Session.StopRefusal"/> compares with the one stop runs
/// in. A marker from a runner before these fields has them null.
/// </summary>
public sealed record SessionMarker(string Kind, string Run, string Mission, int GamePid = 0, int Port = 0, DateTime Written = default, string? LiveGameDir = null,
    int[]? ClientPids = null, string? Command = null, string? CommandFolder = null, string? Runner = null, string[]? BatchMissions = null, string? StartedIn = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<int> Pids => (ClientPids ?? Array.Empty<int>()).Prepend(GamePid);
}

/// <summary>
/// The session every no-agentic process shares (decisions 9 and 12), in <c>%LOCALAPPDATA%\no-agentic</c>. session.json, the
/// marker, exists from before a run or launch changes anything outside its run folder until its restore succeeds. While the
/// marker's game is alive (by PID and process name) the session is live and is the lock: run and launch refuse, and call
/// and stop act on a launch session through its port and run folder. session.lock is held open only while one process
/// changes the session (a scripted run from start to end, a launch until its game is ready, a stop, a recovery), so two never
/// interleave and none mistakes a session still booting for an abandoned one. A marker whose game is gone belongs to a
/// crashed or abandoned session, and the next command recovers it. A marker whose session ended, by its restore or a
/// recovery, moves to last.json, so status names the last run whichever install started it.
/// </summary>
public sealed class Session : IDisposable
{
    public const string Run = "run", Launch = "launch", Call = "call", Stop = "stop";

    /// <summary>%LOCALAPPDATA%\no-agentic: the session files.</summary>
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "no-agentic");
    static readonly string MarkerPath = Path.Combine(Dir, "session.json");
    static readonly string LastPath = Path.Combine(Dir, "last.json");
    internal static readonly string LockPath = Path.Combine(Dir, "session.lock");

    /// <summary>
    /// The command this process runs and, for a sweep, queue or batch, its folder: <see cref="Write"/> stamps both on the marker.
    /// Set once by Main, and by the sweep, queue or batch before its first run.
    /// </summary>
    internal static string? Command { get; set; }

    internal static string? CommandFolder { get; set; }

    internal static SessionMarker? ReadMarker() => Read(MarkerPath);

    /// <summary>The marker of the session that ended last, from any install, or null before one has.</summary>
    internal static SessionMarker? ReadLast() => Read(LastPath);

    /// <summary>Retry unlocked reads of markers written in place by older runners.</summary>
    static SessionMarker? Read(string path)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { return ParseMarker(ReadShared(path)); }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
            catch (JsonException) when (attempt < 5) { Thread.Sleep(20); }
        }
    }

    /// <summary>Reads a file another runner may append to, replace or move meanwhile, without blocking that writer.</summary>
    static string ReadShared(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }

    internal static SessionMarker? ParseMarker(string json) => JsonSerializer.Deserialize<SessionMarker>(json);

    /// <summary>
    /// In a batch folder, the member games launched so far, one PID a line, which the batch's own marker does not list. A line
    /// still being appended reads as no game, since status reads it while the batch writes.
    /// </summary>
    internal const string BatchGamesFile = "games.txt";

    internal static FileStream HoldBatch(string batchDir, bool recovering)
    {
        try
        {
            return new FileStream(Path.Combine(batchDir, "members.lock"), FileMode.OpenOrCreate, FileAccess.Read,
                recovering ? FileShare.None : FileShare.Read);
        }
        catch (IOException)
        {
            throw new HarnessException($"the batch in {batchDir} still has a member running or is being recovered; try again once it finishes");
        }
    }

    internal static List<int> BatchGames(string batchDir)
    {
        string games = Path.Combine(batchDir, BatchGamesFile);
        return File.Exists(games) ? ReadShared(games).Split('\n').Select(l => int.TryParse(l, out int pid) ? pid : 0).Where(pid => pid != 0).ToList() : [];
    }

    static void End()
    {
        if (File.Exists(MarkerPath))
        {
            try { File.Move(MarkerPath, LastPath, overwrite: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { File.Delete(MarkerPath); }
        }
    }

    internal static FileStream OpenLock()
    {
        Directory.CreateDirectory(Dir);
        return new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    readonly FileStream held;
    bool released;

    Session(FileStream held, SessionMarker? marker)
    {
        this.held = held;
        Marker = marker;
    }

    /// <summary>The session this process holds, once <see cref="Write"/>n, or the live launch session call and stop act on.</summary>
    public SessionMarker? Marker { get; private set; }

    /// <summary>The commands call sends: ready, every command a scenario step can send, and the call-only ui, state and suggest.</summary>
    public static readonly IReadOnlyList<string> CallCommands = CommandNames.CallArgs.Keys.Prepend(CommandNames.Ready).ToList();

    /// <summary>
    /// The session rules, apart from the files: why <paramref name="command"/> may not go ahead, or null. No session: run and
    /// launch start one, and call and stop have nothing to act on. A session whose game is gone refuses nobody, since
    /// <see cref="Take"/> recovers it first. A live launch session is call's and stop's and refuses run and launch. A scripted
    /// run holds session.lock from start to end, so one seen here with its game alive has lost its runner: stop quits that game
    /// and restores, and everything else is refused.
    /// </summary>
    public static string? Refusal(string command, SessionMarker? marker, bool gameAlive)
    {
        bool acts = command is Call or Stop;
        if (marker is null)
        {
            return command == Call ? "no session is live; start one with no-agentic launch <check>.scenario.jsonc" : null;
        }

        if (!gameAlive)
        {
            return null;
        }

        string which = $"game pid {marker.GamePid}, run folder {marker.Run}";
        return marker.Kind != Launch ? command == Stop ? null : $"a scripted run's runner exited while its game still runs ({which}); end it with no-agentic stop"
            : acts ? null
            : $"a launch session is live ({which}); end it with no-agentic stop";
    }

    /// <summary>
    /// Why stop, run in <paramref name="folder"/>, may not end the live session in <paramref name="marker"/>, or null: a PC may be
    /// shared, so a session started in another folder ends only with --any-folder. A marker from before
    /// <see cref="SessionMarker.StartedIn"/> refuses nobody.
    /// </summary>
    public static string? StopRefusal(SessionMarker? marker, string folder)
    {
        if (marker?.StartedIn is not { } startedIn || RunnerDiagnostics.SameFolder(startedIn, folder))
        {
            return null;
        }

        string pids = string.Join(", ", marker.Pids.Concat(BatchGames(marker.Run)).Where(pid => pid != 0));
        return $"the live session was started in another folder, {startedIn} ({marker.Command}, {(pids.Length == 0 ? "no game yet" : "game pid " + pids)}, run folder {marker.Run}), "
            + "so nothing was stopped; run stop in that folder, or pass --any-folder (any_folder=true over MCP) to end it from here";
    }

    /// <summary>
    /// Why call won't send <paramref name="command"/>, or null. The game answers an unknown command with a bare status code, so
    /// the runner names the valid ones; quit would end the game with nothing put back, which is stop's job.
    /// </summary>
    public static string? CallRefusal(string command) => command == CommandNames.Quit
        ? "quit would end the game and leave PlayerPrefs and the mission for recovery; no-agentic stop quits, restores and writes story.md"
        : CallCommands.Contains(command) ? null
        : $"unknown command \"{command}\" (valid: {string.Join(", ", CallCommands)})";

    /// <summary>
    /// Takes session.lock and settles what session.json holds for <paramref name="command"/>: refuses with the
    /// <see cref="Refusal"/>, or recovers a session whose game is gone through <paramref name="recover"/> (which throws to keep
    /// the marker for the next command), or hands call and stop the live launch session in <see cref="Marker"/>.
    /// </summary>
    public static Session Take(string command, Action<SessionMarker> recover) =>
        TryTake(command, recover) ?? throw new HarnessException($"another no-agentic command (a scripted run, a launch still booting, or a stop) holds {LockPath}; try again once it returns");

    internal static Session? TryTake(string command, Action<SessionMarker> recover)
    {
        FileStream held;
        try
        {
            held = OpenLock();
        }
        catch (IOException)
        {
            return null;
        }

        try
        {
            var marker = ReadMarker();
            bool alive = marker is not null && marker.Pids.Any(GameAlive);
            if (Refusal(command, marker, alive) is { } why)
            {
                throw new HarnessException(why);
            }

            if (marker is not null && !alive)
            {
                using var batch = marker.BatchMissions is not null && Directory.Exists(marker.Run) ? HoldBatch(marker.Run, recovering: true) : null;
                recover(marker);
                End();
                marker = null;
            }

            return new Session(held, marker);
        }
        catch
        {
            held.Dispose();
            throw;
        }
    }

    static string StopFile(string run) => Path.Combine(run, "stop");

    internal static StepResult? OperatorStop(string run, string? batch) =>
        File.Exists(StopFile(batch ?? run)) ? new StepResult(StepKinds.Gate, "stop", Outcome.Inconclusive, null, $"{Verdict.OwnerPrefix} stopped by no-agentic stop") : null;

    internal static string RequestStop(SessionMarker? marker)
    {
        if (marker is not { Kind: Run })
            throw new HarnessException($"another command holds {LockPath}; only a scripted run can be stopped while it holds the lock");

        File.Open(StopFile(marker.Run), FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite).Dispose();
        var wait = Stopwatch.StartNew();
        while (ReadMarker()?.Run == marker.Run)
        {
            if (wait.Elapsed.TotalSeconds >= 120)
                throw new HarnessException($"timed out after 120 s waiting for the runner to restore {marker.Run}; check no-agentic status");
            Thread.Sleep(250);
        }

        if (ReadLast()?.Run != marker.Run)
            throw new HarnessException($"could not confirm restore for {marker.Run}; check no-agentic status");
        return marker.Run;
    }

    public void SetGame(int pid, int port) => Write(Marker! with { GamePid = pid, Port = port });

    /// <summary>
    /// The restore succeeded, so the marker goes on Dispose. Without this it stays: a launch hands its live session to call
    /// and stop that way, and a failed restore leaves it for the next command to retry.
    /// </summary>
    public void Release() => released = true;

    public void Dispose()
    {
        if (released)
        {
            End();
        }

        held.Dispose();
    }

    /// <summary>run and launch, and SetGame: the marker goes down before anything outside the run folder changes.</summary>
    public void Write(SessionMarker marker)
    {
        Marker = Stamp(marker);
        WriteMarker(MarkerPath, Marker);
    }

    internal static SessionMarker Stamp(SessionMarker marker) => marker with
    {
        Written = DateTime.UtcNow, Command = Command, CommandFolder = CommandFolder, Runner = Environment.ProcessPath, StartedIn = Directory.GetCurrentDirectory(),
    };

    internal static void WriteMarker(string path, SessionMarker marker)
    {
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(marker));
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(path + ".tmp", path, overwrite: true);
                return;
            }
            catch (Exception e) when (OperatingSystem.IsWindows() && attempt < 5 && ReplacementBlocked(e)) { Thread.Sleep(20); }
        }
    }

    internal static bool ReplacementBlocked(Exception error)
    {
        const int SharingViolation = unchecked((int)0x80070020);
        return error is UnauthorizedAccessException or IOException { HResult: SharingViolation };
    }

    /// <summary>By name as well as PID: after a reboot the PID may belong to another process, often one this user can't open.</summary>
    internal static bool GameAlive(int pid)
    {
        if (pid == 0)
        {
            return false;
        }

        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName == Game.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
