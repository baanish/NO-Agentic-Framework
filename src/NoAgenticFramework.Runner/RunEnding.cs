using System.Diagnostics;
using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// How a run ends, for a scripted run (<see cref="Program"/>) and a launch session's stop or recovery (<see cref="Interactive"/>)
/// alike: the game stopped, the PC restored, the logs collected and judged, and what story.md and the verdict block list.
/// </summary>
internal static class RunEnding
{
    /// <summary>
    /// How long to wait for a game that was killed or has its exit code to leave the process list. Windows can take over 10 s to
    /// finish ending one, and a restore refuses while any game is listed.
    /// </summary>
    internal const int ExitWaitMs = 60_000;

    /// <summary>
    /// Asks the plugin to quit, then kills the game by PID if it hasn't exited 30 s later. Returns how it went, for run.json's
    /// exit, and who ended the game, a <see cref="GameExit"/> word.
    /// </summary>
    internal static (string How, string Cause) Stop(Process? game, Channel? channel, string? dir = null)
    {
        if (game is null)
        {
            return ("not launched", GameExit.Itself);
        }

        if (game.HasExited)
        {
            // HasExited turns true once the exit code is set; a killed or crashed game still holds its files and its place in
            // the process list until the wait returns, and the restore refuses while it is listed.
            game.WaitForExit(ExitWaitMs);
            return ($"exited by itself, code {game.ExitCode}", GameExit.Itself);
        }

        bool asked = false;
        try
        {
            // A group's bare peer has no command port: its window's close quits it.
            if (channel is null)
            {
                asked = game.CloseMainWindow();
            }
            else
            {
                var reply = channel.Send(CommandNames.Quit, Array.Empty<string>(), timeoutMs: 5000);
                asked = reply.ValueKind == JsonValueKind.Object && reply.TryGetProperty(ReplyFields.Ok, out var ok) && ok.ValueKind == JsonValueKind.True;
            }
        }
        catch (IOException)
        {
            // Still running but not answering: the kill below handles it.
        }

        if (game.WaitForExit(30_000))
        {
            if (!asked && channel is not null && dir is not null) asked = QuitRecorded(dir);
            return asked ? ("quit", GameExit.Quit) : ($"exited by itself, code {game.ExitCode}", GameExit.Itself);
        }

        game.Kill();
        game.WaitForExit(ExitWaitMs);
        return ("killed after 30 s", GameExit.Killed);
    }

    static bool QuitRecorded(string dir)
    {
        try
        {
            string? host = null;
            if (Directory.Exists(Path.Combine(dir, "peers")))
            {
                using var record = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, Runs.Record)));
                if (record.RootElement.TryGetProperty("games", out var games) && games.GetArrayLength() > 0
                    && games[0].TryGetProperty("peer", out var peer)) host = peer.GetString();
            }

            var (lines, _) = TraceFile.Search(dir, host, CommandNames.Quit, RecordKinds.Command);
            return lines?.Select(TraceFile.Parse).Any(r => r.Text(RecordFields.Name) == CommandNames.Quit
                && r.Fields.GetValueOrDefault(RecordFields.Reply + "." + ReplyFields.Ok) is true) == true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Kills a game, waits up to 10 s for it to go, and returns who ended it: <see cref="GameExit.Itself"/> when it had already
    /// exited, so a game that crashed while the runner was stopping another keeps its crash. A group's games are killed one after
    /// another, so the longer <see cref="ExitWaitMs"/> is left to <see cref="Stop"/>, once every one has been killed.
    /// </summary>
    internal static string Kill(Process game)
    {
        string cause = game.HasExited ? GameExit.Itself : GameExit.Killed;
        game.Kill();
        game.WaitForExit(10_000);
        return cause;
    }

    /// <summary>
    /// Puts the PC back: the mission folders the run made, in live the install (its log taken only with <paramref name="takeLog"/>),
    /// and the player's PlayerPrefs when the run folder still holds their export, which means a launch ended before it had shown
    /// that its game kept to its private copy (<see cref="PrefsGuard"/>), or that an older runner launched it. Each is then checked.
    /// A restore that doesn't match is reported as INCONCLUSIVE harness, so it can't pass unnoticed. <paramref name="released"/>
    /// runs once the restore went through and checked out; a skipped, failed or incomplete one leaves the session marker for the
    /// next call. The player's own game may be running: it holds up only the install and an owed PlayerPrefs restore.
    /// </summary>
    internal static Dictionary<string, object> Restore(Action released, SessionMarker marker, IReadOnlyList<string> missionsBefore, Action<StepResult> report, bool takeLog = true)
    {
        string runDir = marker.Run, prefsFile = Path.Combine(runDir, Runs.PrefsJson);
        string? liveGameDir = marker.LiveGameDir;
        bool owed = File.Exists(prefsFile) && File.Exists(Path.Combine(runDir, Runs.PrefsReg)), played = owed && Interactive.PlayedSince(marker.Written);
        var running = Game.RunningGamePids();
        bool ours = running.Any(marker.Pids.Concat(Session.BatchGames(runDir)).Contains), waits = ours || running.Count > 0 && (liveGameDir is not null || owed && !played);
        string still = $"Nuclear Option is still running (PID {string.Join(", ", running)})";
        if (waits)
        {
            report(new StepResult(StepKinds.Gate, Verdict.RestoreLabel, Outcome.Inconclusive, null, $"harness: {still}, so "
                + (ours ? "everything the run changed is" : liveGameDir is not null ? "the live install is" : "PlayerPrefs are") + " left for the next no-agentic call to restore"));
            if (ours)
            {
                return new() { ["completed"] = false, ["skipped"] = still };
            }
        }

        var prefsBefore = owed && !played && !waits ? JsonSerializer.Deserialize<SortedDictionary<string, string>>(File.ReadAllText(prefsFile)) : null;
        var restored = new List<string>();
        var install = new List<string>();
        bool wentThrough = false;
        try
        {
            restored = Game.RestoreRun(runDir, marker.Mission, prefs: prefsBefore is not null);
            if (marker.BatchMissions is not null)
            {
                var removed = Game.RestoreBatchMissions(runDir, marker.BatchMissions);
                missionsBefore = missionsBefore.Except(removed.Select(m => Path.GetFileName(m))).ToList();
                restored.AddRange(removed.Select(m => "removed " + m));
            }

            install = liveGameDir is null || waits ? install : LiveInstall.Restore(runDir, liveGameDir, takeLog);
            wentThrough = true;
        }
        catch (Exception e) when (e is HarnessException or IOException or UnauthorizedAccessException)
        {
            report(new StepResult(StepKinds.Gate, Verdict.RestoreLabel, Outcome.Inconclusive, null, "harness: restore failed, the next no-agentic call retries it: " + e.Message));
        }

        var after = prefsBefore is null ? null : Game.ReadPrefs();
        var prefsDiff = prefsBefore is null ? new List<string>()
            : prefsBefore.Keys.Union(after!.Keys).Where(k => !prefsBefore.TryGetValue(k, out var v) || !after.TryGetValue(k, out var w) || v != w).ToList();
        bool missionsMatch = Game.MissionNames().SequenceEqual(missionsBefore);
        bool completed = false;
        if (prefsDiff.Count > 0 || !missionsMatch)
        {
            report(new StepResult(StepKinds.Gate, Verdict.RestoreLabel, Outcome.Inconclusive, null,
                $"harness: restore incomplete, the next no-agentic call retries it: {prefsDiff.Count} PlayerPrefs values differ ({string.Join(", ", prefsDiff.Take(5))}), Missions {(missionsMatch ? "match" : "differ")}"));
        }
        else if (wentThrough && !waits)
        {
            released();
            completed = liveGameDir is null || LiveInstall.SnapshotComplete(runDir);
            if (liveGameDir is not null && LiveInstall.Unrestored(runDir, liveGameDir, takeLog, launched: marker.GamePid != 0) is { } unrestored)
            {
                report(new StepResult(StepKinds.Gate, Verdict.RestoreLabel, Outcome.Inconclusive, null,
                    $"harness: {runDir} doesn't hold the whole snapshot of the install, so the restore couldn't finish; check in {Path.Combine(liveGameDir, "BepInEx")} by hand: {unrestored}"));
            }
        }

        if (running.Count == 0 && !Game.WaitSteamCleared(Game.SteamRunningAppId, Thread.Sleep))
        {
            restored.Add($"Steam still named the game in RunningAppID {Game.SteamClearWaitS} s after it exited");
        }

        var record = new Dictionary<string, object> { ["completed"] = completed, ["restored"] = restored, ["install"] = install, ["prefs_differ"] = prefsDiff, ["missions_match"] = missionsMatch };
        if (waits)
        {
            record["skipped"] = still;
        }

        if (played)
        {
            record[RestoreNote] = Interactive.PlayedNote(runDir);
        }

        return record;
    }

    /// <summary>In a run's <c>restore</c> record, what its story says about PlayerPrefs that were left as the player's own game had them.</summary>
    internal const string RestoreNote = "note";

    /// <summary>The story's line about the install in live: every file the run wrote into it, then what <see cref="Restore"/> put back.</summary>
    internal static string InstallLine(IReadOnlyList<string> written, Dictionary<string, object> restore) => written.Count == 0 ? ""
        : $"wrote {string.Join(", ", written)}; restore: {(restore.GetValueOrDefault("install") is List<string> { Count: > 0 } lines ? string.Join(", ", lines) : "nothing put back")}";

    /// <summary>
    /// Keeps LogOutput.log beside each run's or peer's evidence, then removes its throwaway profile. After the restore,
    /// so a locked file costs the run's evidence, never the PC's state.
    /// </summary>
    internal static void Collect(string runDir, Action<StepResult> report)
    {
        try
        {
            string profileLog = Profile.LogOutput(runDir);
            if (File.Exists(profileLog))
            {
                File.Copy(profileLog, Path.Combine(runDir, Runs.LogOutput), overwrite: true);
            }

            string profile = Path.Combine(runDir, "profile");
            if (Directory.Exists(profile))
            {
                Directory.Delete(profile, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            report(new StepResult(StepKinds.Gate, "collect", Outcome.Inconclusive, null, "harness: collecting the run's files failed: " + e.Message));
        }

        string peers = Path.Combine(runDir, "peers");
        if (Directory.Exists(peers))
        {
            foreach (string peer in Directory.GetDirectories(peers))
            {
                Collect(peer, report);
            }
        }
    }

    /// <summary>
    /// The built-in log checks over the run's LogOutput.log: one result per plugin under test, one per
    /// <paramref name="expected"/> error, and one for any error the framework logged about itself. A miss is judged only when
    /// <paramref name="judged"/> and the framework logged no error, since a framework error means the run can't be judged. A
    /// missing log stops the run even when only the framework needs checking. Returns everyone else's errors as noise.
    /// </summary>
    internal static List<NoiseLine> JudgeLogs(string runDir, IReadOnlyList<(string Source, string Guid, string[] FramePrefixes)> underTest,
        IReadOnlyList<(string Source, string Guid, string[] FramePrefixes)> loaded, IReadOnlyList<ExpectedError> expected, bool judged, Action<StepResult> report)
    {
        string logPath = Path.Combine(runDir, Runs.LogOutput);
        if (!File.Exists(logPath))
        {
            if (expected.Any(e => underTest.Any(u => u.Source == e.Source)))
            {
                report(new StepResult(StepKinds.Gate, "expected errors", Outcome.Inconclusive, null, $"harness: the run has no {Runs.LogOutput} to count its expected errors in"));
            }
            else
            {
                report(new StepResult(StepKinds.Gate, "log", Outcome.Inconclusive, null, $"harness: the run has no {Runs.LogOutput} for the built-in log checks"));
            }

            return new();
        }

        var log = Verdict.ParseBepInExLog(File.ReadAllText(logPath));
        var frameworkFrames = loaded.FirstOrDefault(p => p.Guid == Protocol.PluginGuid).FramePrefixes;
        var frameworkError = Verdict.FrameworkErrors(log, frameworkFrames);
        foreach (var (source, guid, framePrefixes) in underTest)
        {
            var namesakes = Verdict.Namesakes(loaded, source);
            report(Verdict.LogCheck(log, source, framePrefixes, expected, guid, namesakes));
            foreach (var result in Verdict.ExpectedErrors(log, source, framePrefixes, expected, judged && frameworkError is null, namesakes))
            {
                report(result);
            }
        }

        if (frameworkError is not null)
        {
            report(frameworkError);
        }

        return Verdict.Noise(log, underTest.Select(u => (u.Source, u.FramePrefixes)).ToList(), loaded.Select(l => (l.Source, l.FramePrefixes)).ToList(), frameworkFrames);
    }

    /// <summary>
    /// Compresses each finished trace in <paramref name="dirs"/> (<see cref="TraceFile.Compress"/>) once the run is judged
    /// and restored, since an hour's can pass half a gigabyte. A run the framework could not judge or put back keeps its
    /// plain trace for whoever looks into it.
    /// </summary>
    internal static void CompressTraces(IEnumerable<string> dirs, IReadOnlyList<StepResult> results, string? reason)
    {
        if (reason?.StartsWith("harness:", StringComparison.Ordinal) == true
            || results.Any(r => r.Outcome == Outcome.Inconclusive && r.Detail.StartsWith("harness:", StringComparison.Ordinal)))
        {
            return;
        }

        foreach (string dir in dirs)
        {
            TraceFile.Compress(Path.Combine(dir, Protocol.TraceFileName));
        }
    }

    /// <summary>
    /// The run folder's files story.md lists: the ones written at the end, the logs and trace that exist, and the screenshots,
    /// a group's from each <c>peers/&lt;name&gt;/shots/</c> too, so every screenshot is named relative to the run folder.
    /// </summary>
    internal static List<string> Files(string runDir, bool verdict)
    {
        string peers = Path.Combine(runDir, "peers");
        var shotFolders = new[] { Protocol.ShotsFolder }
            .Concat(Directory.Exists(peers) ? Directory.GetDirectories(peers).Select(p => "peers/" + Path.GetFileName(p)).Order(StringComparer.Ordinal).Select(p => p + "/" + Protocol.ShotsFolder) : Array.Empty<string>());
        return new[] { Runs.Story, Runs.Verdict, Runs.Record, Protocol.TraceFileName, Protocol.TraceFileName + TraceFile.GzSuffix, Runs.PlayerLog, Runs.LogOutput }
            .Where(f => f is Runs.Story or Runs.Record || (f == Runs.Verdict ? verdict : File.Exists(Path.Combine(runDir, f))))
            .Concat(shotFolders.Where(s => Directory.Exists(Path.Combine(runDir, s))).SelectMany(s => Directory.GetFiles(Path.Combine(runDir, s)).Order(StringComparer.Ordinal).Select(f => s + "/" + Path.GetFileName(f))))
            .ToList();
    }

    internal static string StepLine(StepResult r) => $"  {Verdict.Word(r.Outcome),-12} {r.Kind,-7} {r.Label}  {r.Detail}";

    /// <summary>Seconds of sim time the game window had focus, from consecutive samples.</summary>
    internal static double FocusedSeconds(IReadOnlyList<TraceRecord> trace)
    {
        var samples = trace.Where(r => r.Kind == RecordKinds.Sample).ToList();
        return Math.Round(samples.Zip(samples.Skip(1)).Where(p => p.First.Fields.TryGetValue(SampleFields.Focused, out var f) && f is true)
            .Sum(p => p.Second.T - p.First.T), 1);
    }
}
