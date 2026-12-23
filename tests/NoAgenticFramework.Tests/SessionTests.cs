using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The session rules every command follows, and what call refuses before sending, without touching session.json.</summary>
internal static class SessionTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("with no session, run and launch start one, call refuses, and stop proceeds", NoSession),
        ("a live launch session is call's and stop's, and refuses run and launch with the way out", LiveLaunch),
        ("a scripted run whose runner exited while its game runs is stop's alone", OrphanedRun),
        ("stop refuses a live session started in another folder and names it, and takes one from its own folder or an older runner", StopOtherFolder),
        ("a scripted stop outranks a failed check", OperatorStop),
        ("stop from another shell calls a restore verified only when the run left a verdict or its batch a summary", RestoreConfirmed),
        ("batch members take the stop request from the batch folder", BatchStop),
        ("a session whose game is gone refuses no command, since Take recovers it first", GameGone),
        ("an interrupted marker rewrite leaves the previous recovery record intact", MarkerRewrite),
        ("marker replacement retries Windows sharing violations but not disk errors", ReplacementBlocked),
        ("call refuses quit and unknown commands before sending, naming stop and the valid commands", CallRefusals),
        ("a game this run did not start refuses the launch with its pid, one it started does not", OwnerGame),
        ("the lock state reads WTSSessionInfoEx at the offsets that hold this process's own session id", LockStateLayout),
        ("batch recovery removes a crashed member's mission but not a replacement at a sibling's path", BatchRecovery),
        ("batch recovery waits for surviving members even before their games launch", BatchLock),
        ("batch recovery cleans interrupted staging and retries a locked mission", InterruptedBatch),
        ("batch staging fits a mission whose published file uses the full filename limit", LongBatchName),
        ("a mission folder with a file another process has open is moved once that file closes", MissionStillOpen),
    };

    static void OperatorStop()
    {
        var stop = Session.OperatorStop(Fixture(Path.Combine("queue", "stopped")), null);
        Expect(stop is not null, "the run folder holds a stop file");
        var verdict = Verdict.Decide([new StepResult(StepKinds.Check, "check", Outcome.Fail, 1, "failed"), stop!], 1, []);
        Expect(verdict.Outcome == Outcome.Inconclusive, "a stop cannot fail the mod");
        ExpectText(verdict.Reason, "owner: stopped by no-agentic stop");
    }

    static void RestoreConfirmed()
    {
        foreach (var (folder, exit, word) in new[] { (Path.Combine("queue", "stopped"), 2, "INCONCLUSIVE harness:"), (Path.Combine("queue", "failure"), 0, "verified"), ("restored-batch", 0, "verified") })
        {
            var said = new List<string>();
            ExpectText($"{folder}: {Interactive.ConfirmRestore(Fixture(folder), said.Add)}", $"{folder}: {exit}");
            ExpectContains(said.Single(), word);
        }
    }

    static void BatchStop()
    {
        string batch = Fixture(Path.Combine("queue", "stopped"));
        Expect(Session.OperatorStop(Fixture("queue"), batch) is not null, "the batch stop reaches its member");
        Expect(Session.OperatorStop(batch, Fixture("queue")) is null, "only the batch folder controls its members");
    }

    /// <summary>
    /// The level-1 data sits 8-byte aligned, so reading the flags at offset 12 took SessionState, 0 for an active session, and
    /// every active session read as locked. A null here means the session id isn't where the layout says, so the flags aren't either.
    /// </summary>
    static void LockStateLayout()
    {
        WindowsOnly("the lock state is read through wtsapi32");
        Expect(Game.SessionLocked() is not null, "WTSINFOEX's SessionId at offset 8 is this process's session");
    }

    static readonly string[] Commands = { Session.Run, Session.Launch, Session.Call, Session.Stop };
    static readonly SessionMarker Launched = new(Session.Launch, @"C:\runs\poke", @"C:\Missions\_agentic airborne", 4242, 51000);

    static string Decisions(SessionMarker? marker, bool alive) =>
        string.Join(", ", Commands.Select(c => $"{c} {(Session.Refusal(c, marker, alive) is null ? "goes" : "refused")}"));

    static void ReplacementBlocked()
    {
        Expect(Session.ReplacementBlocked(new IOException("sharing violation", unchecked((int)0x80070020))), "a reader can block replacement");
        Expect(!Session.ReplacementBlocked(new IOException("disk full", unchecked((int)0x80070070))), "a full disk is not a reader");
    }

    static void MarkerRewrite()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string path = Path.Combine(dir, "session.json");
            Session.WriteMarker(path, Launched with { GamePid = 0 });
            using (File.Create(path + ".tmp"))
            {
                try
                {
                    Session.WriteMarker(path, Launched);
                    throw new Exception("the locked temporary file should prevent the update");
                }
                catch (IOException)
                {
                }

                Expect(Session.ParseMarker(File.ReadAllText(path)) == (Launched with { GamePid = 0 }), "a failed write must not truncate the old marker");
            }

            Session.WriteMarker(path, Launched);
            Expect(Session.ParseMarker(File.ReadAllText(path)) == Launched, "recovery sees the new marker with the game PID");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    static void NoSession()
    {
        ExpectText(Decisions(null, false), "run goes, launch goes, call refused, stop goes");
        ExpectContains(Session.Refusal(Session.Call, null, false) ?? "", "no-agentic launch");
    }

    static void LiveLaunch()
    {
        ExpectText(Decisions(Launched, true), "run refused, launch refused, call goes, stop goes");
        ExpectText(Session.Refusal(Session.Run, Launched, true) ?? "", @"a launch session is live (game pid 4242, run folder C:\runs\poke); end it with no-agentic stop");
    }

    /// <summary>A live scripted run holds session.lock, so Take never reaches these rules for it; a marker read here has lost its runner.</summary>
    static void OrphanedRun()
    {
        var orphaned = Launched with { Kind = Session.Run };
        ExpectText(Decisions(orphaned, true), "run refused, launch refused, call refused, stop goes");
        ExpectContains(Session.Refusal(Session.Call, orphaned, true) ?? "", "end it with no-agentic stop");
    }

    static void StopOtherFolder()
    {
        string own = Path.GetFullPath("own"), other = Path.GetFullPath("other");
        var launch = Launched with { Command = "launch", StartedIn = own };
        ExpectText(Session.StopRefusal(launch, other) ?? "", $"the live session was started in another folder, {own} (launch, game pid 4242, run folder {launch.Run}), "
            + "so nothing was stopped; run stop in that folder, or pass --any-folder (any_folder=true over MCP) to end it from here");
        string batch = Fixture(Path.Combine("status", "batch"));
        ExpectContains(Session.StopRefusal(new SessionMarker(Session.Run, batch, "", Command: "batch", StartedIn: own), other) ?? "", $"(batch, game pid 4242, 4343, run folder {batch})");
        ExpectContains(Session.StopRefusal(launch with { GamePid = 0 }, other) ?? "", "(launch, no game yet, run folder ");
        Expect(Session.StopRefusal(launch, own.ToUpperInvariant() + Path.DirectorySeparatorChar) is null, "the session's own folder stops it");
        Expect(Session.StopRefusal(Session.ParseMarker(File.ReadAllText(Fixture(Path.Combine("status", "older-runner.session.json")))), other) is null, "an older runner's marker names no folder");
        Expect(Session.StopRefusal(null, other) is null, "no session refuses nothing");
        ExpectContains(Session.StopRefusal(Session.Stamp(Launched), other) ?? "", $"started in another folder, {Directory.GetCurrentDirectory()} (");
    }

    /// <summary>A crashed scripted run's marker refuses nobody either, so a dead run never locks commands out; Take recovers it.</summary>
    static void GameGone()
    {
        ExpectText(Decisions(Launched, false), "run goes, launch goes, call goes, stop goes");
        ExpectText(Decisions(Launched with { Kind = Session.Run }, false), "run goes, launch goes, call goes, stop goes");
    }

    /// <summary>The refusal before every launch: a group's host (ours) beside the owner's game (not ours), none running, and ours alone.</summary>
    static void OwnerGame()
    {
        static string? Refused(int[] ours, int[] running)
        {
            try
            {
                Game.RefuseOwnerGame(ours, () => running);
                return null;
            }
            catch (HarnessException e)
            {
                return e.Message;
            }
        }

        Expect(Refused([], []) is null, "no game running launches");
        Expect(Refused([4242], [4242]) is null, "a group's own host, already launched, does not refuse its clients");
        ExpectContains(Refused([], [7001]) ?? "", "Nuclear Option is already running (pid 7001) and this run did not start it: the owner's game or another run's; wait for it to end or close it");
        ExpectContains(Refused([4242], [4242, 7001, 7002]) ?? "", "(pid 7001, 7002)");
    }

    static void CallRefusals()
    {
        Expect(Session.CallRefusal("fly") is null && Session.CallRefusal("ready") is null && Session.CallRefusal("state") is null, "ready, state and the step commands go through");
        ExpectContains(Session.CallRefusal("quit") ?? "", "no-agentic stop");
        ExpectContains(Session.CallRefusal("status") ?? "", "unknown command \"status\" (valid: ready, ");
    }

    static void BatchLock()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            using (Session.HoldBatch(dir, recovering: false))
            using (Session.HoldBatch(dir, recovering: false))
            {
                try
                {
                    using var recovery = Session.HoldBatch(dir, recovering: true);
                    throw new Exception("recovery started while the members were running");
                }
                catch (HarnessException) { }
            }

            using var after = Session.HoldBatch(dir, recovering: true);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    static void LongBatchName()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string folder = Path.Combine(dir, "_agentic " + new string('x', 238) + " m1");
            Game.InstallMission(Fixture("staged.mission.json"), folder, batchDir: dir);
            Game.RestoreBatchMissions(dir, [folder]);
            Expect(!Directory.Exists(folder), "a 255-character filename fits both installation and recovery");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    static void MissionStillOpen()
    {
        WindowsOnly("elsewhere an open file doesn't hold its folder");
        string dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string from = Path.Combine(dir, "staging"), to = Path.Combine(dir, "published");
            Directory.CreateDirectory(from);
            var open = new FileStream(Path.Combine(from, "meta.json"), FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            var closing = Task.Run(() =>
            {
                Thread.Sleep(300);
                open.Dispose();
            });
            Game.MoveOnceClosed(from, to);
            closing.Wait();
            Expect(File.Exists(Path.Combine(to, "meta.json")) && !Directory.Exists(from), "the folder moves whole");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    static void ExpectPending(string dir, string folder)
    {
        try { Game.RestoreBatchMissions(dir, [folder]); }
        catch (IOException) { return; }
        throw new Exception("ambiguous mission files must keep the session pending");
    }

    static void InterruptedBatch()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string folder = Path.Combine(dir, "_agentic airborne m1"), staging = Game.BatchStaging(folder, dir);
            Game.InstallMission(Fixture("staged.mission.json"), folder, batchDir: dir);
            string extra = Path.Combine(folder, "mission.part");
            File.Copy(Fixture("units.mission.json"), extra);
            ExpectPending(dir, folder);
            Expect(File.Exists(extra), "an unexpected partial must survive");
            File.Delete(extra);
            Directory.Move(folder, staging);
            string meta = Path.Combine(staging, "meta.json");
            File.Move(meta, meta + ".part");
            File.Copy(Fixture("not_json.mission.json"), meta + ".part", overwrite: true);
            ExpectPending(dir, folder);
            Expect(File.Exists(meta + ".part"), "an unrelated partial file must survive recovery");
            File.Delete(meta + ".part");
            Game.RestoreBatchMissions(dir, [folder]);
            Game.InstallMission(Fixture("staged.mission.json"), folder, batchDir: dir);
            Directory.Move(folder, staging);
            using (var partial = File.OpenWrite(meta)) { partial.SetLength(4); }
            ExpectPending(dir, folder);
            Expect(File.Exists(meta), "a prefix alone cannot establish ownership");
            File.Delete(meta);
            Game.RestoreBatchMissions(dir, [folder]);
            Expect(!Directory.Exists(staging), "an interrupted install must not leave a partial mission");
            Directory.CreateDirectory(staging);
            ExpectPending(dir, folder);
            Expect(Directory.Exists(staging), "an empty unmarked replacement is not the batch's to remove");
            Directory.Delete(staging);
            Game.InstallMission(Fixture("staged.mission.json"), folder, batchDir: dir);
            using (File.Open(Path.Combine(folder, "meta.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                ExpectPending(dir, folder);
            }

            Game.RestoreBatchMissions(dir, [folder]);
            Expect(!Directory.Exists(folder), "cleanup can retry after the reader closes");
            Game.InstallMission(Fixture("staged.mission.json"), folder, batchDir: dir);
            Directory.Move(folder, staging);
            File.Copy(Fixture("units.mission.json"), meta, overwrite: true);
            ExpectPending(dir, folder);
            Expect(File.Exists(meta), "an edit after interrupted removal must survive");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    static void BatchRecovery()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string first = Path.Combine(dir, "_agentic airborne m1"), second = Path.Combine(dir, "_agentic airborne m2");
            string third = Path.Combine(dir, "_agentic airborne m3"), fourth = Path.Combine(dir, "_agentic airborne m4");
            var marker = new SessionMarker(Session.Run, dir, "", BatchMissions: [first, second, third, fourth]);
            string json = System.Text.Json.JsonSerializer.Serialize(marker);
            Game.InstallMission(Fixture("staged.mission.json"), first, batchDir: dir);
            Game.InstallMission(Fixture("staged.mission.json"), second);
            Directory.CreateDirectory(third);
            Game.InstallMission(Fixture("staged.mission.json"), fourth, batchDir: "another-batch");
            var recovered = Session.ParseMarker(json)!;
            Game.RestoreBatchMissions(recovered.Run, recovered.BatchMissions!);
            Expect(!Directory.Exists(first), "the next batch must be able to install airborne m1");
            Expect(File.Exists(Path.Combine(second, "meta.json")), "a folder the batch no longer owns must survive");
            Expect(Directory.Exists(third), "a planned path alone cannot establish ownership of an empty replacement");
            Expect(File.Exists(Path.Combine(fourth, "meta.json")), "another batch's mission must survive");

            Game.InstallMission(Fixture("staged.mission.json"), first, batchDir: dir);
            string meta = Path.Combine(first, "meta.json");
            File.Copy(Fixture("units.mission.json"), meta, overwrite: true);
            ExpectPending(dir, first);
            Expect(File.Exists(meta), "an edit after the crash belongs to the player");

            string retry = Path.Combine(dir, "retry");
            Game.InstallMission(Fixture("staged.mission.json"), retry, batchDir: dir);
            string extra = Directory.CreateDirectory(Path.Combine(retry, "extra")).FullName;
            ExpectPending(dir, retry);
            Expect(Game.OwnsBatchMission(retry, dir), "an extra entry must not cost recovery the ownership file");
            Directory.Delete(extra);
            Game.RestoreBatchMissions(dir, [retry]);
            Expect(!Directory.Exists(retry), "the next recovery can finish cleanup");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
