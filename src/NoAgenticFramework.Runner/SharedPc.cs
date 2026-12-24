using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>One run in a shared session: its marker, and the file in the shared folder that holds it while the run is registered.</summary>
internal sealed record SharedRun(string File, SessionMarker Marker)
{
    /// <summary>False once a launch has handed its game over, since its runner exits then.</summary>
    public bool RunnerAlive
    {
        get
        {
            try
            {
                using var runner = Process.GetProcessById(Marker.RunnerPid);
                return Marker.RunnerPid != 0 && Started(runner, Marker.RunnerStarted);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// True until the game leaves the process list, as a launch and a restore refuse until then. Windows can take over 10 s to
    /// finish ending one, and GetProcessById stops finding it as soon as it has its exit code.
    /// </summary>
    public bool GameAlive
    {
        get
        {
            var listed = Process.GetProcessesByName(Game.ProcessName);
            try { return listed.Any(p => p.Id == Marker.GamePid && Started(p, Marker.GameStarted)); }
            finally { Array.ForEach(listed, p => p.Dispose()); }
        }
    }

    public bool Live => RunnerAlive || GameAlive;

    /// <summary>Waits for the game to leave the process list, at most as long as a stopped game gets to exit.</summary>
    public void WaitGameGone()
    {
        for (var wait = Stopwatch.StartNew(); GameAlive && wait.ElapsedMilliseconds < RunEnding.ExitWaitMs;)
        {
            Thread.Sleep(250);
        }
    }

    /// <summary>By start time as well as PID, so neither a reused PID nor the owner's own game ever counts as a registered run's.</summary>
    static bool Started(Process process, DateTime startedUtc)
    {
        try { return process.StartTime.ToUniversalTime() == startedUtc; }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { return false; }
    }

    public override string ToString() => $"{Marker.StartedIn} ({Marker.Kind}, {(GameAlive ? $"game pid {Marker.GamePid}" : "no game running")}, run folder {Marker.Run})";
}

/// <summary>
/// <c>--share</c> on <c>run</c> and <c>launch</c>: independent commands, each in its own folder, whose games play at the same
/// time. The shared session is a batch (<see cref="BatchRun"/>) that runs join and leave one by one. Its marker in session.json
/// names a folder under <see cref="Session.Dir"/>, outside every run's own folder so that deleting one can't lose it, which holds
/// a marker file for each registered run, and the PlayerPrefs export while a launch still needs one (<see cref="PrefsGuard"/>).
/// The last run to leave ends the session. session.lock is held only while a run joins, launches or leaves; the batch's members.lock
/// is held by each runner until its run leaves, which is what keeps a runner from before --share from recovering the session.
/// </summary>
internal sealed class SharedPc : IDisposable
{
    /// <summary>The <see cref="SessionMarker.Kind"/> of a shared session's own marker, and the command a joining run takes the session with.</summary>
    internal const string Kind = "share";

    /// <summary>Longer than a sibling holds the lock: a leaving one may wait 60 s for its restore's games to go, then 10 s for Steam.</summary>
    const int LockWaitS = 120;

    readonly FileStream membership;
    SharedRun run;
    bool ended;

    SharedPc(string dir, SharedRun run, FileStream membership, string? queue) => (Dir, this.run, this.membership, Queue) = (dir, run, membership, queue);

    internal string Dir { get; }

    /// <summary>
    /// For a queue, which registers once for all its runs so that no other run can take its place between two of them: its
    /// folder, which the registration names while none plays. Null for a lone run.
    /// </summary>
    internal string? Queue { get; }

    internal string Name => Path.GetFileNameWithoutExtension(run.File);
    internal SessionMarker Marker => run.Marker;

    /// <summary>Why the command line can't share the PC, or null; <see cref="BatchRun.Refusal"/> judges the scenario.</summary>
    internal static string? Refusal(RunOptions options) =>
        !options.Share ? null
        : options.SteamMp || options.Join is not null || options.Steam
            ? "--share runs offline single-player games side by side, each started directly; drop " + (options.SteamMp ? "--steam-mp" : options.Join is not null ? "--join" : "--steam")
        : null;

    /// <summary>Every run registered in the shared session <paramref name="marker"/> names, dead ones included; none for any other session.</summary>
    internal static List<SharedRun> Runs(SessionMarker? marker) => marker?.Kind != Kind || !Directory.Exists(marker.Run) ? []
        : Directory.GetFiles(marker.Run, "m*.json").Order(StringComparer.Ordinal)
            .Select(ReadRun).OfType<SharedRun>().ToList();

    /// <summary>A file a power cut left unreadable is no run: nothing could end it, and the restore still waits for every game.</summary>
    static SharedRun? ReadRun(string file)
    {
        try { return Session.Read(file) is { } marker ? new SharedRun(file, marker) : null; }
        catch (JsonException) { return null; }
    }

    internal static string List(IEnumerable<SharedRun> runs) => string.Join("; ", runs);

    /// <summary>
    /// The run stop or call means: the one started in <paramref name="folder"/>, or with <paramref name="anyFolder"/> the only
    /// live one. Anything else is refused with the list, so neither ever acts on a run nobody named.
    /// </summary>
    internal static SharedRun Pick(IReadOnlyList<SharedRun> runs, string folder, bool anyFolder) =>
        runs.FirstOrDefault(r => RunnerDiagnostics.SameFolder(folder, r.Marker.StartedIn))
        ?? (anyFolder && runs.Where(r => r.Live).ToList() is [var only] ? only : throw new HarnessException($"no shared run was started in {folder}"
            + (anyFolder ? $", and --any-folder can't tell which of {runs.Count} is meant" : "") + $", so nothing was done; run this in the folder of the one you mean: {List(runs)}"));

    /// <summary>Takes session.lock through <paramref name="take"/>, waiting while a sibling holds it to join, launch or leave.</summary>
    static T WaitForLock<T>(Func<T?> take) where T : class
    {
        for (var wait = Stopwatch.StartNew(); ; Thread.Sleep(100))
        {
            if (take() is { } held)
            {
                return held;
            }

            if (Session.ReadMarker() is { Kind: not Kind } || wait.Elapsed.TotalSeconds > LockWaitS)
            {
                throw new HarnessException(Session.LockHeld);
            }
        }
    }

    internal static FileStream Lock() => WaitForLock(() =>
    {
        try { return Session.OpenLock(); }
        catch (IOException) { return null; }
    });

    /// <summary>session.lock, for a run already registered in <paramref name="dir"/>'s session.</summary>
    static FileStream Hold(string dir)
    {
        var held = Lock();
        if (RunnerDiagnostics.SameFolder(dir, Session.ReadMarker()?.Run))
        {
            return held;
        }

        held.Dispose();
        throw new HarnessException($"the shared session in {dir} has ended");
    }

    /// <summary>Under session.lock: every run in <paramref name="dir"/>'s session has left, but its last restore didn't go through.</summary>
    internal static bool RestorePending(string dir) =>
        Session.ReadMarker() is { } marker && RunnerDiagnostics.SameFolder(dir, marker.Run) && Runs(marker).Count == 0;

    /// <summary>
    /// Registers this run: starts a shared session when none is live, or joins the live one. <paramref name="mission"/> is null for a
    /// built-in one; <paramref name="preflight"/> gets the PIDs of the games registered runs launched.
    /// </summary>
    internal static SharedPc Join(string kind, string scenario, string? mission, Action<IReadOnlyCollection<int>> preflight, Action<string> say, string? queue = null)
    {
        using var session = WaitForLock(() => Session.TryTake(Kind, m => Interactive.Recover(m, say)));
        string framework = RunnerDiagnostics.VersionLine(), folder = Directory.GetCurrentDirectory();
        if (session.Marker is { } other && other.Framework != framework)
        {
            throw new HarnessException($"the runs sharing this PC use another framework build ({other.Framework}; this is {framework}), so this one can't join them; wait for them to end: {List(Runs(other))}");
        }

        EndDead(session.Marker, say);
        var marker = Session.ReadMarker();
        var runs = Runs(marker);
        if (runs.FirstOrDefault(r => RunnerDiagnostics.SameFolder(folder, r.Marker.StartedIn)) is { } same)
        {
            throw new HarnessException($"this folder already has a shared run: {same}. A folder holds one at a time, so stop and call know which is meant; wait for it, end it with no-agentic stop, or use another folder");
        }

        if (BatchRun.LimitRefusal(runs.Count + 1, Environment.GetEnvironmentVariable(BatchRun.LimitVariable), "a shared session") is { } over)
        {
            throw new HarnessException(over);
        }

        preflight(Games(runs));
        string dir = marker?.Run ?? Path.Combine(Session.Dir, "shared", $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}");
        string file = Enumerable.Range(1, runs.Count + 1).Select(i => Path.Combine(dir, $"m{i}.json")).First(f => runs.All(r => r.File != f));
        string missionFolder = NewMission(mission, file, dir, marker);
        string runDir = queue ?? Program.RunFolder(scenario);
        Directory.CreateDirectory(runDir);
        Directory.CreateDirectory(dir);
        var membership = Session.HoldBatch(dir, recovering: false);
        try
        {
            marker ??= new SessionMarker(Kind, dir, "", BatchMissions: [], Framework: framework);
            session.Write(Owning(marker, missionFolder));
            using var self = Process.GetCurrentProcess();
            var run = new SharedRun(file, Session.Stamp(new SessionMarker(kind, runDir, missionFolder, RunnerPid: self.Id, RunnerStarted: self.StartTime.ToUniversalTime())));
            Session.WriteMarker(run.File, run.Marker);
            return new SharedPc(dir, run, membership, queue);
        }
        catch
        {
            membership.Dispose();
            throw;
        }
    }

    /// <summary>The folder of this run's mission, free again when a run before it in the session couldn't remove its own.</summary>
    static string NewMission(string? mission, string file, string dir, SessionMarker? marker)
    {
        if (mission is null)
        {
            return "";
        }

        string folder = Game.MissionFolder($"{mission} {Path.GetFileNameWithoutExtension(file)}");
        if (marker?.BatchMissions?.Contains(folder) == true)
        {
            try
            {
                Game.RestoreBatchMissions(dir, [folder]);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new HarnessException($"an earlier shared run's mission folder {folder} can't be removed yet: {e.Message}");
            }
        }

        return new[] { folder, Game.BatchStaging(folder, dir) }.FirstOrDefault(Directory.Exists) is { } existing
            ? throw new HarnessException($"{existing} already exists and no session owns it; remove it by hand") : folder;
    }

    static SessionMarker Owning(SessionMarker marker, string missionFolder) =>
        marker with { BatchMissions = marker.BatchMissions!.Append(missionFolder).Where(m => m.Length > 0).Distinct().ToArray() };

    /// <summary>Points a queue's registration at its next run, with a run folder of its own.</summary>
    internal void Next(string scenario, string? mission, Action<IReadOnlyCollection<int>> preflight)
    {
        using var held = Hold(Dir);
        var marker = Session.ReadMarker()!;
        preflight(Games(Siblings(marker)));
        string missionFolder = NewMission(mission, run.File, Dir, marker), runDir = Program.RunFolder(scenario);
        try
        {
            Directory.CreateDirectory(runDir);
            Session.WriteMarker(Session.MarkerPath, Owning(marker, missionFolder));
            Save(run.Marker with { Run = runDir, Mission = missionFolder });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new HarnessException("the shared session couldn't record the queue's next run: " + e.Message);
        }
    }

    /// <summary>A queue's run is over, its verdict and story written.</summary>
    internal void BetweenRuns()
    {
        try
        {
            Save(run.Marker with { Run = Queue!, Mission = "" });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The file still names the run that ended, which only stop reads until the next one is recorded.
        }
    }

    /// <summary>
    /// What <paramref name="read"/> makes of the games of every registered run but <paramref name="self"/>, whose own must be gone
    /// before its next; under session.lock so that none is launched but not yet registered.
    /// </summary>
    internal static T WithGames<T>(SharedPc? self, Func<IReadOnlyCollection<int>, T> read)
    {
        using var held = Lock();
        var marker = Session.ReadMarker();
        return read(Games(self?.Siblings(marker) ?? Runs(marker)));
    }

    IEnumerable<SharedRun> Siblings(SessionMarker? marker) => Runs(marker).Where(r => r.File != run.File);

    static List<int> Games(IEnumerable<SharedRun> runs) => runs.Where(r => r.GameAlive).Select(r => r.Marker.GamePid).ToList();

    /// <summary>Launches this run's game, telling <paramref name="start"/> the registered runs' games so any other refuses it, and records it before the lock goes.</summary>
    internal Process Launch(int port, Func<IReadOnlyCollection<int>, Process> start)
    {
        using var held = Hold(Dir);
        var siblings = Siblings(Session.ReadMarker()).ToList();
        if (siblings.FirstOrDefault(r => r.Marker.Port == port && r.GameAlive) is { } holder)
        {
            throw new HarnessException($"command port {port} is already used by another shared run, so nothing was launched; run it again: {holder}");
        }

        var game = start(Games(siblings));
        try
        {
            Save(run.Marker with { GamePid = game.Id, GameStarted = game.StartTime.ToUniversalTime(), Port = port });
        }
        catch
        {
            // Unregistered, it would refuse every launch on the PC until it ended by itself.
            game.Kill();
            game.WaitForExit(RunEnding.ExitWaitMs);
            throw;
        }

        return game;
    }

    /// <summary>A launch that reached ready leaves its registration to stop, or to the next command once its game is gone.</summary>
    internal void HandOff()
    {
        Save(run.Marker with { RunnerPid = 0 });
        ended = true;
    }

    void Save(SessionMarker marker) => Session.WriteMarker(run.File, (run = run with { Marker = marker }).Marker);

    /// <summary>The end of one run, once its game is gone: a queue keeps its registration for the next one, and any other run leaves.</summary>
    internal Dictionary<string, object> EndRun(Action<StepResult> report)
    {
        if (Queue is null)
        {
            return Leave(report);
        }

        run.WaitGameGone();
        try
        {
            using var held = Hold(Dir);
            var record = BatchRun.RestoreMember(Dir, run.Marker.Mission.Length == 0 ? null : run.Marker.Mission, report);
            Save(run.Marker with { Mission = "" });
            return record;
        }
        catch (Exception e) when (e is HarnessException or IOException or UnauthorizedAccessException or JsonException)
        {
            report(new StepResult(StepKinds.Gate, Verdict.RestoreLabel, Outcome.Inconclusive, null, "harness: ending this run in the shared session failed: " + e.Message));
            return new() { ["completed"] = false, ["skipped"] = e.Message };
        }
    }

    /// <summary>This run's restore, once its game is gone (<see cref="Release"/>), after ending every run that died without leaving.</summary>
    internal Dictionary<string, object> Leave(Action<StepResult> report)
    {
        ended = true;
        try
        {
            using var held = Hold(Dir);
            EndDead(Session.ReadMarker(), Console.Error.WriteLine, except: run.File);
            return Release(run, report);
        }
        catch (Exception e) when (e is HarnessException or IOException or UnauthorizedAccessException or JsonException)
        {
            report(new StepResult(StepKinds.Gate, Verdict.RestoreLabel, Outcome.Inconclusive, null, "harness: leaving the shared session failed, the next no-agentic call finishes the restore: " + e.Message));
            return new() { ["completed"] = false, ["skipped"] = e.Message };
        }
        finally
        {
            membership.Dispose();
        }
    }

    /// <summary>Under session.lock, before a run leaves: a dead one still registered would leave the restore to a run that never comes.</summary>
    internal static void EndDead(SessionMarker? marker, Action<string> say, string? except = null) => Runs(marker).Where(r => !r.Live && r.File != except).ToList().ForEach(r => End(r, Interactive.GoneEnding, say));

    /// <summary>
    /// Ends a registered run whose runner and game are both gone, under session.lock: its logs, story and record as
    /// <see cref="Interactive.End"/> writes them, and its <see cref="Release"/>. A run folder that can't be read or written costs
    /// that run its story, never another run's restore. Returns whether everything went through.
    /// </summary>
    internal static bool End(SharedRun run, string how, Action<string> say, IReadOnlyDictionary<int, GameEnd>? exits = null)
    {
        try
        {
            return Interactive.End(run.Marker, how, playedSince: false, say, exits, report => Release(run, report)).Whole;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            say($"  the run in {run.Marker.Run} left the shared session, but its record is incomplete: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Takes <paramref name="run"/> off the shared session, under session.lock: its mission folder goes, and the last one
    /// registered ends the session, with whatever a launch that died left to restore.
    /// </summary>
    static Dictionary<string, object> Release(SharedRun run, Action<StepResult> report)
    {
        var marker = Session.ReadMarker()!;
        var record = BatchRun.RestoreMember(marker.Run, run.Marker.Mission.Length == 0 ? null : run.Marker.Mission, report);
        File.Delete(run.File);
        if (Runs(marker).Count > 0)
        {
            return record;
        }

        var restore = RunEnding.Restore(Session.End, marker, Game.MissionNames(), report);
        SaveRestore(marker, restore);
        return restore;
    }

    /// <summary>Where status looks for the last session's restore.</summary>
    internal static void SaveRestore(SessionMarker marker, Dictionary<string, object> restore)
    {
        if (Directory.Exists(marker.Run))
        {
            File.WriteAllText(Path.Combine(marker.Run, BatchRun.Summary), JsonSerializer.Serialize(new Dictionary<string, object> { ["restore"] = restore }, NoAgenticFramework.Runner.Runs.Json));
        }
    }

    public void Dispose()
    {
        if (!ended)
        {
            Leave(r => Console.Error.WriteLine(RunEnding.StepLine(r)));
        }

        membership.Dispose();
    }
}
