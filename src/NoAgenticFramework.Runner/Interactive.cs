using System.Diagnostics;
using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// The interactive half of decision 12, after <c>launch</c> (<see cref="Program"/>'s run with <see cref="RunOptions.Launch"/>)
/// has handed its ready game over: <c>call</c> pokes the live session, <c>stop</c> ends it, and <see cref="Recover"/> ends a
/// session whose game went away on its own for whichever command finds it next.
/// </summary>
internal static class Interactive
{
    /// <summary>
    /// no-agentic call: sends one command to the live launch session and prints the plugin's JSON reply. Exit 0 when it
    /// answered ok, 1 when it refused (the reply says why), 2 when the runner didn't deliver the call, printed in the same
    /// shape with the reason.
    /// </summary>
    public static int Call(string command, IReadOnlyList<string> arguments)
    {
        static int NotDelivered(string why)
        {
            Console.WriteLine(JsonSerializer.Serialize(new Dictionary<string, object> { [ReplyFields.Ok] = false, [ReplyFields.Refused] = why }, Runs.OneLine));
            return 2;
        }

        if (Session.CallRefusal(command) is { } refusal)
        {
            return NotDelivered(refusal);
        }

        SessionMarker? marker;
        try
        {
            var shared = SharedPc.Runs(Session.ReadMarker());
            if (shared.Any(r => r.Live))
            {
                var run = SharedPc.Pick(shared, Directory.GetCurrentDirectory(), anyFolder: false);
                if (run.Marker.Kind != Session.Launch || run.RunnerAlive || !run.GameAlive)
                {
                    return NotDelivered($"the shared run started here takes no calls ({(run.RunnerAlive ? "a scripted run, or a launch still booting" : $"{(run.GameAlive ? "a scripted run whose runner is gone" : "its game has exited")}; no-agentic stop ends it")}): {run}");
                }

                marker = run.Marker;
            }
            else
            {
                using var session = Session.Take(Session.Call, m => Recover(m, Console.Error.WriteLine));
                marker = session.Marker;
            }
        }
        catch (HarnessException e)
        {
            return NotDelivered(e.Message);
        }

        if (marker is null)
        {
            return NotDelivered("no session is live: its game had exited, so this call recovered the session instead");
        }

        if (Channel.SizeError(command, arguments) is { } sizeError)
        {
            return NotDelivered(sizeError);
        }

        // In live, BepInEx saves a set value into the install's config of that plugin.
        if (marker.LiveGameDir is not null && command == CommandNames.Config && arguments.Any(a => a.StartsWith(CommandArgs.Value + "="))
            && arguments.LastOrDefault(a => a.StartsWith(CommandArgs.DryRun + "=", StringComparison.Ordinal)) is null or (CommandArgs.DryRun + "=false")
            && arguments.LastOrDefault(a => a.StartsWith(CommandArgs.Guid + "=")) is { } guid)
        {
            string given = guid[(CommandArgs.Guid.Length + 1)..];
            if (Profile.GuidError(given) is { } why)
            {
                Console.WriteLine(JsonSerializer.Serialize(new Dictionary<string, object> { [ReplyFields.Ok] = false, [ReplyFields.Refused] = why }, Runs.OneLine));
                return 1;
            }

            LiveInstall.Track(marker.Run, given);
        }

        try
        {
            var reply = new Channel(marker.Port).Send(command, arguments);
            Console.WriteLine(reply.GetRawText());
            return reply.GetProperty(ReplyFields.Ok).GetBoolean() ? 0 : 1;
        }
        catch (IOException e)
        {
            return NotDelivered("the game didn't answer: " + e.Message);
        }
    }

    /// <summary>no-agentic stop: ends or recovers the session. Exit 0 when there is nothing to stop or the restore succeeds.</summary>
    public static int Stop(bool anyFolder)
    {
        void RefuseOtherFolder(SessionMarker? live)
        {
            if (!anyFolder && Session.StopRefusal(live, Directory.GetCurrentDirectory()) is { } why)
            {
                throw new HarnessException(why);
            }
        }

        try
        {
            var shared = SharedPc.Runs(Session.ReadMarker());
            if (shared.Any(r => r.Live))
            {
                return StopShared(SharedPc.Pick(shared, Directory.GetCurrentDirectory(), anyFolder));
            }

            bool recovered = false, recoveredWhole = true;
            using var session = Session.TryTake(Session.Stop, m =>
            {
                recoveredWhole = Recover(m, Console.WriteLine);
                recovered = true;
            });
            if (session is null)
            {
                var running = Session.ReadMarker();
                RefuseOtherFolder(running);
                return ConfirmRestore(Session.RequestStop(running), Console.WriteLine, endQueue: EndQueue(running));
            }

            if (session.Marker is not { } marker)
            {
                if (!recovered)
                {
                    Console.WriteLine("no session is live; nothing to stop");
                }
                return recoveredWhole ? 0 : 2;
            }

            RefuseOtherFolder(marker);

            // A scripted group whose runner died may have lost its host and kept a client, which has no port in the marker.
            var exits = new Dictionary<int, GameEnd>();
            foreach (int pid in (marker.ClientPids ?? Array.Empty<int>()).Where(Session.GameAlive))
            {
                using var client = Process.GetProcessById(pid);
                _ = client.SafeHandle;
                string cause = RunEnding.Kill(client);
                client.WaitForExit(RunEnding.ExitWaitMs);
                if (RunGame.Ended(client, cause) is { } end) exits[pid] = end;
            }

            string how = Session.GameAlive(marker.GamePid) ? StopGame(marker, exits) : "the game had exited";
            var (closed, whole) = End(marker, "stop, " + how, playedSince: false, Console.WriteLine, exits);
            if (closed)
            {
                session.Release();
            }

            return whole ? 0 : 2;
        }
        catch (Exception e) when (e is HarnessException or IOException or UnauthorizedAccessException or JsonException)
        {
            Console.WriteLine("stop: " + e.Message);
            return 2;
        }
    }

    /// <summary>stop ends one run of a queue; this says how to end the queue. Empty for any other run.</summary>
    static string EndQueue(SessionMarker? marker) => marker is { Command: "queue", CommandFolder: { } folder }
        ? $". A queue goes on after stop; to end it before its next run, create the file {Path.Combine(folder, RunQueue.StopFile)}" : "";

    static int Finished(string line)
    {
        Console.WriteLine(line);
        return 0;
    }

    /// <summary>A shared run leaves confirmation to StopShared. Otherwise stop needs the runner's verdict or batch summary to confirm the restore.</summary>
    internal static int ConfirmRestore(string run, Action<string> say, bool shared = false, string endQueue = "")
    {
        var summary = Digest.Read(run);
        if (summary?.Steps.FirstOrDefault(r => r.Kind == StepKinds.Gate && r.Label == Verdict.RestoreLabel && r.Outcome == Outcome.Inconclusive) is { } problem)
        {
            say($"the runner finished {run}, but {problem.Detail}");
            return 2;
        }

        if (shared) return 0;

        if (summary is null && !File.Exists(Path.Combine(run, BatchRun.Summary)))
        {
            say($"INCONCLUSIVE harness: the runner ended {run} without a verdict, so its restore isn't confirmed; no-agentic status \"{run}\" shows what it restored and what it couldn't");
            return 2;
        }

        say($"the runner finished and verified the restore for {run}" + endQueue);
        return 0;
    }

    /// <summary>Quits a session's live game, or kills it, and records its end in <paramref name="exits"/>. Returns how it went.</summary>
    static string StopGame(SessionMarker marker, Dictionary<int, GameEnd> exits)
    {
        using var game = Process.GetProcessById(marker.GamePid);

        // A Process opened by PID holds no handle, and without one ExitCode throws once the game has exited.
        _ = game.SafeHandle;
        var (how, cause) = RunEnding.Stop(game, new Channel(marker.Port), marker.Run);
        if (RunGame.Ended(game, cause) is { } end) exits[marker.GamePid] = end;
        return how;
    }

    /// <summary>
    /// stop for one run of a shared session, leaving the others playing: a scripted run's own runner ends it, and a launch, or
    /// a run whose runner died, is ended here.
    /// </summary>
    static int StopShared(SharedRun run)
    {
        string name = run.Marker.Run, dir = Path.GetDirectoryName(run.File)!;
        if (run.RunnerAlive)
        {
            if (run.Marker.Kind == Session.Launch)
            {
                throw new HarnessException($"the launch in {name} is still booting; stop it once its game is ready");
            }

            if (name == run.Marker.CommandFolder)
            {
                return Finished($"no run of the queue in {name} is playing; nothing to stop" + EndQueue(run.Marker));
            }

            Session.RequestStop(run.Marker, run);
            if (ConfirmRestore(name, Console.WriteLine, shared: true) != 0)
            {
                return 2;
            }

            // The lock only when it looks pending: a sibling may be restoring right now, and a run that needs the PC alone keeps the lock.
            string ended = $"the runner finished {name}";
            if (!SharedPc.RestorePending(dir))
            {
                return Finished(ended + (run.Marker.CommandFolder is null ? " and left the shared session" : EndQueue(run.Marker)));
            }

            using var restoring = SharedPc.Lock();
            return EndedElsewhere(dir, ended);
        }

        // Before the lock, which another run's launch or leave may be waiting for: a hung game takes over 30 s to end.
        var exits = new Dictionary<int, GameEnd>();
        string how = "the game had exited";
        try
        {
            if (run.GameAlive) how = StopGame(run.Marker, exits);
        }
        catch (ArgumentException)
        {
            // Closing: it has its exit code, and the wait below sees it out of the process list.
        }

        run.WaitGameGone();

        using var held = SharedPc.Lock();
        if (!RunnerDiagnostics.SameFolder(dir, Session.ReadMarker()?.Run) || Session.Read(run.File)?.Run != name)
        {
            return EndedElsewhere(dir, $"another command has already ended {name}");
        }

        SharedPc.EndDead(Session.ReadMarker(), Console.WriteLine, except: run.File);
        return SharedPc.End(run, "stop, " + how, Console.WriteLine, exits) ? 0 : 2;
    }

    /// <summary>Under session.lock: stop's answer for a run it didn't take off the shared session itself.</summary>
    static int EndedElsewhere(string dir, string line)
    {
        if (!SharedPc.RestorePending(dir))
        {
            return Finished(line);
        }

        Console.WriteLine(line + ", but the shared session's restore didn't go through; the next no-agentic call retries it");
        return 2;
    }

    internal const string GoneEnding = "the game exited without stop, and the next no-agentic command recovered the session";

    /// <summary>
    /// Every framework game logs into its run folder, so a LocalLow Player.log written after <paramref name="utc"/> means Nuclear
    /// Option ran by hand since. An export of PlayerPrefs from before would roll back what that play changed and delete what it
    /// added, such as a new joystick's bindings.
    /// </summary>
    internal static bool PlayedSince(DateTime utc) => File.GetLastWriteTimeUtc(Path.Combine(Game.LocalLow, "Player.log")) > utc;

    internal static string PlayedNote(string exportDir) =>
        $"Nuclear Option ran outside no-agentic since; PlayerPrefs left as they are. To roll back to the pre-run snapshot: reg import \"{Path.Combine(exportDir, Runs.PrefsReg)}\"";

    /// <summary>
    /// Ends a session whose game is gone, for the command that found it: a scripted run whose runner died, or a launch session
    /// whose game quit without stop (the plugin's idle watchdog, a crash, a kill). Throws to keep the marker when the restore
    /// didn't go through, so the next command retries it. Returns whether the restore put everything back.
    /// </summary>
    public static bool Recover(SessionMarker marker, Action<string> say)
    {
        say($"recovering the {marker.Kind} session in {marker.Run}, whose game is gone");
        if (SharedPc.Runs(marker) is { Count: > 0 } shared)
        {
            // The last one to end ends the session, with any settings restore a launch left owed.
            bool all = shared.Select(r => SharedPc.End(r, GoneEnding, say)).ToList().TrueForAll(ok => ok);
            return Session.ReadMarker() is null ? all : throw Unfinished(marker);
        }

        // A killed game stays in the process list a moment after it exits, and the restore refuses while one is listed.
        for (var until = DateTime.UtcNow.AddMilliseconds(RunEnding.ExitWaitMs); DateTime.UtcNow < until && Process.GetProcessesByName(Game.ProcessName).Any(p => marker.Pids.Contains(p.Id));)
        {
            Thread.Sleep(250);
        }

        bool playedSince = PlayedSince(marker.Written);
        if (marker.LiveGameDir is not null && playedSince)
        {
            say($"  that play ran with the scenario's seeds and the framework's BepInEx.cfg keys, recording into {Path.Combine(marker.Run, "outputs")}; the install's configs go back "
                + "to the pre-run snapshot, so a setting changed by hand since is lost, and its LogOutput.log stays as that play left it, not judged as the session's");
        }

        var (closed, whole) = End(marker, GoneEnding, playedSince, say);
        return closed ? whole : throw Unfinished(marker);
    }

    static HarnessException Unfinished(SessionMarker marker) => new($"recovering the session in {marker.Run} didn't finish its restore; the next no-agentic command retries it");

    /// <summary>
    /// The end of a session once its game is gone, for stop and recovery alike: restore and collect as a scripted run does,
    /// leaving the install's LogOutput.log alone when the game was <paramref name="playedSince"/> by hand. A
    /// launch session that reached ready also gets its built-in log checks, from the plugins its ready gate found, with every
    /// expected error's miss judged, since the calls made to a session are what provoke it, and story.md told from its trace
    /// with no verdict, since a session checks nothing. Returns whether the session is over (the restore went through, or can't
    /// be retried) and whether the restore put everything back. A shared run leaves through <paramref name="release"/> instead of
    /// restoring, and is over whatever that reports.
    /// </summary>
    internal static (bool Closed, bool Whole) End(SessionMarker marker, string ended, bool playedSince, Action<string> say, IReadOnlyDictionary<int, GameEnd>? exits = null,
        Func<Action<StepResult>, Dictionary<string, object>>? release = null)
    {
        string runDir = marker.Run, recordFile = Path.Combine(runDir, Runs.Record);
        var results = new List<StepResult>();
        bool restored = release is not null;
        string mission = Path.GetFileName(marker.Mission);
        var restore = release is not null ? release(results.Add) : RunEnding.Restore(() => restored = true, marker, Game.MissionNames().Where(m => m != mission).ToList(), results.Add, takeLog: !playedSince);
        bool whole = restored && results.Count == 0;
        RunEnding.Collect(runDir, results.Add);
        new[] { "restored", "install" }.SelectMany(k => restore.GetValueOrDefault(k) as List<string> ?? new()).ToList().ForEach(line => say("  " + line));
        if (restore.GetValueOrDefault(RunEnding.RestoreNote) is string note)
        {
            say("  " + note);
        }

        if (marker.Kind == SharedPc.Kind)
        {
            SharedPc.SaveRestore(marker, restore);
        }

        // A failed gate ends like a run with its own verdict and story; recovery only restores it, and records the restore for status.
        if (marker.Kind != Session.Launch || !File.Exists(recordFile) || File.Exists(Path.Combine(runDir, Runs.Verdict)))
        {
            if (File.Exists(recordFile))
            {
                var run = JsonSerializer.Deserialize<Dictionary<string, object?>>(File.ReadAllText(recordFile))!;
                RunPrune.NoteTacview(runDir, run);
                run["restore"] = restore;
                RunGame.StampExits(run, exits ?? new Dictionary<int, GameEnd>(), runDir);
                File.WriteAllText(recordFile, JsonSerializer.Serialize(run, Runs.Json));
            }

            results.ForEach(r => say(RunEnding.StepLine(r)));
            return (restored, whole);
        }

        var record = JsonSerializer.Deserialize<Dictionary<string, object?>>(File.ReadAllText(recordFile))!;
        RunPrune.NoteTacview(runDir, record);
        var games = RunGame.StampExits(record, exits ?? new Dictionary<int, GameEnd>(), runDir);
        // The ready gate saves under_test at handoff. A launch interrupted during boot has only the artifact record.
        if (!record.ContainsKey("under_test"))
        {
            File.WriteAllText(recordFile, JsonSerializer.Serialize(record, Runs.Json));
            results.ForEach(r => say(RunEnding.StepLine(r)));
            return (restored, whole);
        }

        JsonElement Field(string key) => record.TryGetValue(key, out var v) && v is JsonElement e ? e : default;
        var trace = new TraceFile(Path.Combine(runDir, Protocol.TraceFileName));
        trace.ReadNew();
        var underTest = Sources(Field("under_test"));
        var expected = Field("expected_errors") is { ValueKind: JsonValueKind.Array } e ? e.Deserialize<List<ExpectedError>>(Runs.Json)! : new();
        var loaded = Sources(Field("loaded"));
        var noise = RunEnding.JudgeLogs(runDir, underTest, loaded, expected, judged: true, results.Add);
        results.ForEach(r => say(RunEnding.StepLine(r)));

        // The game's own clock: a recovered session's game may have died long before the command that found it.
        double duration = trace.Records.LastOrDefault()?.Fields.GetValueOrDefault(RecordFields.WallTime) is double rt ? Math.Round(rt, 1) : 0;

        // A retried restore keeps the ending the first attempt recorded: a stop whose restore failed was still a stop.
        if (Field("ended") is { ValueKind: JsonValueKind.String } told)
        {
            ended = told.GetString()!;
        }

        record["ended"] = ended;
        record["duration_s"] = duration;
        record["restore"] = restore;
        File.WriteAllText(recordFile, JsonSerializer.Serialize(record, Runs.Json));
        RunEnding.CompressTraces([runDir], results, null);

        var files = RunEnding.Files(runDir, verdict: false);
        File.WriteAllText(Path.Combine(runDir, Runs.Story), Story.Build(new StoryRun
        {
            Scenario = Field("scenario").GetString()!, Tier = Field("tier").GetString()!, GameBuild = Field("game_build").GetString()!, Folder = runDir,
            DurationS = duration, FocusedS = RunEnding.FocusedSeconds(trace.Records), Window = Field("focus").GetProperty("window").GetString()!,
            Repo = Field("repo").GetString()!, Plugins = Field("plugin_lines").EnumerateArray().Select(p => p.GetString()!).ToList(),
            LaunchedBy = Field("launched_by") is { ValueKind: JsonValueKind.String } by ? by.GetString()! : "", Exit = RunGame.ExitLine(games),
            Units = Field("units") is { ValueKind: JsonValueKind.String } units ? units.GetString()! : "",
            Seed = Field("seed") is { ValueKind: JsonValueKind.Number } seed ? seed.GetInt32() : null,
            GameArgs = Field("game_args") is { ValueKind: JsonValueKind.Array } ga ? ga.EnumerateArray().Select(a => a.GetString()!).ToList() : new(),
            TestedSources = underTest.Select(u => (u.Source, u.FramePrefixes)).ToList(), Files = files, Noise = noise, Ended = ended,
            FrameworkFrames = loaded.FirstOrDefault(p => p.Guid == Protocol.PluginGuid).FramePrefixes ?? Verdict.FrameworkPrefixes,
            Artifacts = Field("artifact_lines") is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray().Select(l => l.GetString()!).ToList() : new(),
            Notes = new[] { Field("share") is { ValueKind: JsonValueKind.True } ? Story.ShareNote : null, restore.GetValueOrDefault(RunEnding.RestoreNote) as string,
                Field("steam_mp") is { ValueKind: JsonValueKind.True } ? "Multiplayer allowed under --steam-mp." : null,
                Field("headless") is { ValueKind: JsonValueKind.True } ? Story.HeadlessNote : Field("potato") is { ValueKind: JsonValueKind.True } ? Story.PotatoNote : null, Story.StaleSeedNote(trace.Records) }.OfType<string>().ToList(),
            Locked = Field("lock_changes") is { ValueKind: JsonValueKind.Array } lc && lc.GetArrayLength() > 0
                ? string.Join(", ", lc.EnumerateArray().Select(c => c.GetString())) + " while it booted" : "",
            Install = RunEnding.InstallLine(Field("install_writes") is { ValueKind: JsonValueKind.Array } w ? w.EnumerateArray().Select(f => f.GetString()!).ToList() : new(), restore),
        }, null, results, trace.Records));
        say($"session {Field("scenario").GetString()} ended: {ended}");
        if (Field("artifact_lines") is { ValueKind: JsonValueKind.Array } lines)
        {
            foreach (var line in lines.EnumerateArray())
            {
                say(line.GetString()!);
            }
        }
        say($"{runDir}  {string.Join(" ", files)}");
        return (restored, whole);
    }

    /// <summary>
    /// run.json's under_test and loaded lists back into the (source, GUID, frame prefixes) the log checks take. A record with
    /// no GUID reads it as empty, so its names count as unshared.
    /// </summary>
    static List<(string Source, string Guid, string[] FramePrefixes)> Sources(JsonElement list) => list.ValueKind != JsonValueKind.Array ? new()
        : list.EnumerateArray().Select(s => (s.GetProperty("source").GetString()!, s.TryGetProperty("guid", out var guid) ? guid.GetString()! : "",
            s.GetProperty("frame_prefixes").EnumerateArray().Select(p => p.GetString()!).ToArray())).ToList();
}
