using System.Diagnostics;
using Microsoft.Win32;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>
/// Shared runs (--share) joining, leaving and dying on a stand-in PC: a temp session folder and Missions folder, a scratch
/// registry key for PlayerPrefs, and a copy of ping.exe under its own name for the game, so nothing here reads or writes the player's.
/// </summary>
internal static class SharedPcTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("three shared runs leaving in any order end the session once, at the last leave", LeaveInAnyOrder),
        ("a runner that dies first, in the middle or last neither restores early nor costs the restore", RunnerDies),
        ("a dead runner's game keeps the restore waiting until it ends, and the next command makes it", OrphanedGame),
        ("a game no shared run recorded refuses a join and a launch, but doesn't hold up the last run's end", ForeignGame),
        ("a launch that died before its game had its private copy leaves an export, which the next command restores once no game runs", OwedExport),
        ("a launch beside a run that died owing the player's settings puts them back before it takes its own export", OwedBesideLiveRun),
        ("after play by hand, a launch beside such a run is refused and the export kept, whose restore command the last run tells", OwedThenPlayed),
        ("a launch is refused, and the export kept, when an owed restore doesn't go through", OwedNotRestored),
        ("a launch on a live shared run's command port is refused before its game starts", SamePort),
        ("a game under a registered PID but another start time is not a sibling", ReusedPid),
        ("a run that doesn't share is refused while shared runs live, and a shared one beside a run that doesn't", NeverMixed),
        ("another framework build can't join, and a runner from before --share can't recover a session whose runner lives", OtherBuild),
        ("a folder holds one shared run, and the PC's limit counts every folder's", FolderAndLimit),
        ("stop and call pick the run started in their folder and otherwise refuse with the list", PickRun),
        ("stop and call act only on the shared launch started here, and the other plays on", StopOne),
        ("stop on the only live run also ends the ones that died beside it, and restores", StopSweeps),
        ("stop says whether the settings went back when another command ends its run first", StopRaced),
        ("stop on a shared scripted run waits for its runner to exit, and fails when it never left", StopScripted),
        ("stop on a shared scripted run whose runner died before the restore says it is pending", StopUnrestored),
        ("an unreadable run file and a dead run beside the only live one block neither the restore nor --any-folder", BrokenFile),
        ("settings changed by hand since an export was left stay, and the export's restore command is told", PlayedByHand),
        ("a run that fails before its game starts still leaves the shared session", FailedStart),
        ("--share refuses Steam and multiplayer flags, and prune keeps every shared run", FlagsAndPrune),
    };

    internal sealed class Pc : IDisposable
    {
        readonly (string Dir, string LocalLow, string PrefsKey, string ProcessName, string Cwd, string? Limit) before =
            (Session.Dir, Game.LocalLow, Game.PrefsKey, Game.ProcessName, Directory.GetCurrentDirectory(), Environment.GetEnvironmentVariable(BatchRun.LimitVariable));
        readonly string root = Directory.CreateTempSubdirectory("no-agentic-share-").FullName;
        readonly List<Process> games = new();
        readonly List<SharedPc> runs = new();
        readonly string original;
        int ports;

        public Pc()
        {
            WindowsOnly("PlayerPrefs are a registry key");
            string id = Guid.NewGuid().ToString("N")[..8];
            (Session.Dir, Game.LocalLow, Game.PrefsKey, Game.ProcessName) = (Path.Combine(root, "state"), Path.Combine(root, "locallow"), @"Software\no-agentic-tests-" + id, "standin" + id);
            Environment.SetEnvironmentVariable(BatchRun.LimitVariable, "4");
            Directory.CreateDirectory(Game.MissionsDir);
            File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), Exe);
            using (var key = Registry.CurrentUser.CreateSubKey(Game.PrefsKey))
            {
                key.SetValue("Width_h1", 2560, RegistryValueKind.DWord);
                key.SetValue("Binds_h2", new byte[] { 1, 2, 0, 255 }, RegistryValueKind.Binary);
            }

            original = Prefs();
        }

        string Exe => Path.Combine(root, Game.ProcessName + ".exe");

        string Prefs()
        {
            string file = Path.Combine(root, "now.reg");
            Game.ExportPrefs(file);
            return File.ReadAllText(file);
        }

        /// <summary>The session has ended with nothing of any run left: no mission folder, and the player's settings as they were.</summary>
        public bool Restored => Ended && Game.MissionNames().Count == 0 && Prefs() == original;

        public static void SetPref(string name, int value)
        {
            using var key = Registry.CurrentUser.OpenSubKey(Game.PrefsKey, writable: true)!;
            key.SetValue(name, value, RegistryValueKind.DWord);
        }

        public static void PlayByHand(DateTime at)
        {
            string log = Path.Combine(Game.LocalLow, "Player.log");
            File.WriteAllText(log, "");
            File.SetLastWriteTimeUtc(log, at);
        }

        public bool Ended => Session.ReadMarker() is null;

        public string Folder(string name) => Directory.CreateDirectory(Path.Combine(root, name)).FullName;

        public SharedPc Join(string folder, string kind = Session.Run)
        {
            Directory.SetCurrentDirectory(Folder(folder));
            var run = SharedPc.Join(kind, "check", "airborne", siblings => Game.RefuseOwnerGame(siblings), _ => { });
            runs.Add(run);
            Game.InstallMission(Fixture("staged.mission.json"), run.Marker.Mission, batchDir: run.Dir);
            return run;
        }

        public Process Start(int seconds = 120)
        {
            var game = Process.Start(new ProcessStartInfo(Exe, $"-n {seconds} 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
            games.Add(game);
            return game;
        }

        /// <summary>A registered game, which like the real one leaves the player's settings alone.</summary>
        public Process Play(SharedPc run, int seconds = 120, int? port = null) => run.Launch(port ?? ++ports, siblings =>
        {
            Game.RefuseOwnerGame(siblings);
            return Start(seconds);
        });

        /// <summary>The same, watched as a real launch is, by a game that has its private copy at once and keeps to it.</summary>
        public Process PlayGuarded(SharedPc run) => run.Launch(++ports, siblings =>
        {
            var guard = new PrefsGuard(run.Dir, run.Marker.Run, () => Game.RefuseOwnerGame(siblings));
            File.WriteAllText(Path.Combine(run.Marker.Run, Protocol.PrivatePrefsState), Protocol.PrivatePrefsReady);
            var game = guard.AwaitCopy(Start());
            guard.Settle();
            return game;
        });

        /// <summary>What a launch leaves behind when its runner dies before the game has its private copy: the export, and a game's writes in the key.</summary>
        public static void DieLaunching(SharedPc run)
        {
            new PrefsGuard(run.Dir, run.Marker.Run, () => { }).LetGo();
            SetPref("Width_h1", 1280);
            SetPref("Session_h3", 1);
            Die(run);
        }

        /// <summary>Another command's runner, which no launch or restore takes for a game.</summary>
        public Process StartRunner()
        {
            var runner = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "PING.EXE"), "-n 120 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
            games.Add(runner);
            return runner;
        }

        public static void Quit(Process game)
        {
            game.Kill();
            game.WaitForExit();
        }

        /// <summary>What a killed runner leaves behind: its registration with no live runner, and no Leave.</summary>
        public static void Die(SharedPc run)
        {
            run.HandOff();
            run.Dispose();
        }

        /// <summary>The next ordinary command: takes the session, which recovers what it finds, and gives it back.</summary>
        public static void NextCommand() => Session.Take(Session.Run, m => Interactive.Recover(m, _ => { })).Dispose();

        public void Dispose()
        {
            // A failed test leaves runs registered, whose open lock would hide its message behind this folder's delete.
            runs.ForEach(Die);
            foreach (var game in games.Where(g => !g.HasExited)) Quit(game);
            Registry.CurrentUser.DeleteSubKeyTree(Game.PrefsKey, throwOnMissingSubKey: false);
            Directory.SetCurrentDirectory(before.Cwd);
            Environment.SetEnvironmentVariable(BatchRun.LimitVariable, before.Limit);
            (Session.Dir, Game.LocalLow, Game.PrefsKey, Game.ProcessName) = (before.Dir, before.LocalLow, before.PrefsKey, before.ProcessName);
            Directory.Delete(root, recursive: true);
        }
    }

    static List<StepResult> Leave(SharedPc run)
    {
        var results = new List<StepResult>();
        run.Leave(results.Add);
        return results;
    }

    internal static void ExpectRefused(Action act, string text)
    {
        try { act(); }
        catch (HarnessException e)
        {
            ExpectContains(e.Message, text);
            return;
        }

        throw new Exception($"not refused; expected: {text}");
    }

    static void LeaveInAnyOrder()
    {
        foreach (int[] order in new int[][] { [0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0] })
        {
            using var pc = new Pc();
            var runs = new List<(SharedPc Run, Process Game)>();
            foreach (string folder in new[] { "a", "b", "c" })
            {
                var run = pc.Join(folder);
                runs.Add((run, pc.Play(run)));
            }

            Expect(Game.MissionNames().Count == 3, "three runs of one mission get a folder each");
            foreach (int i in order)
            {
                Pc.Quit(runs[i].Game);
                Expect(!pc.Ended && !pc.Restored, "nothing is restored while a run is left");
                Expect(Leave(runs[i].Run).Count == 0, "a leave with the restore still to come is no problem of its own");
                Expect(!Directory.Exists(runs[i].Run.Marker.Mission), "a leaving run takes its own mission folder");
            }

            Expect(pc.Restored && pc.Ended, $"the last of {string.Join(",", order)} ends the session");
        }
    }

    static void RunnerDies()
    {
        for (int dead = 0; dead < 3; dead++)
        {
            using var pc = new Pc();
            for (int i = 0; i < 3; i++)
            {
                using var stay = pc.Join("stay");
                var game = pc.Play(stay);
                if (i != dead)
                {
                    Pc.Quit(game);
                    Expect(Leave(stay).Count == 0, "a run beside or after a dead one leaves cleanly");
                    continue;
                }

                using var beside = pc.Join("beside");
                Pc.Quit(game);
                Pc.Die(stay);
                Expect(!pc.Restored && !pc.Ended, "a dead runner restores nothing");
                Expect(Leave(beside).Count == 0 && pc.Restored && pc.Ended, "the live run beside it ends it and restores");
                Expect(Game.MissionNames().Count == 0, "the dead run's mission folder goes too");
            }

            var last = pc.Join("last");
            Pc.Quit(pc.Play(last));
            Pc.Die(last);
            Expect(!pc.Restored, "the only run died before its restore");
            Pc.NextCommand();
            Expect(pc.Restored && pc.Ended && Game.MissionNames().Count == 0, "the next command recovers it");
        }
    }

    static void OrphanedGame()
    {
        using var pc = new Pc();
        var dies = pc.Join("a");
        var orphan = pc.Play(dies);
        Pc.Die(dies);
        var run = pc.Join("b");
        Pc.Quit(pc.Play(run));
        Expect(Leave(run).Count == 0 && !pc.Restored && !orphan.HasExited, "the live game keeps its settings");
        ExpectRefused(Pc.NextCommand, "runs started with --share are playing on this PC");
        Directory.SetCurrentDirectory(pc.Folder("a"));
        ExpectContains(Printed(() => Interactive.Call("ready", [])), "a scripted run whose runner is gone; no-agentic stop ends it");
        Pc.Quit(orphan);
        Pc.NextCommand();
        Expect(pc.Restored && pc.Ended, "restored once the orphan is gone");
    }

    static void ForeignGame()
    {
        using var pc = new Pc();
        var owners = pc.Start();
        ExpectRefused(() => pc.Join("a"), $"(pid {owners.Id})");
        Pc.Quit(owners);
        var run = pc.Join("a");
        var game = pc.Play(run);
        owners = pc.Start();
        ExpectRefused(() => pc.Join("b"), $"(pid {owners.Id})");
        Pc.Quit(owners);
        var late = pc.Join("b");
        owners = pc.Start();
        ExpectRefused(() => pc.Play(late), $"(pid {owners.Id})");
        Expect(Leave(late).Count == 0, "the refused run leaves");
        Pc.Quit(game);
        Expect(Leave(run).Count == 0 && pc.Restored && !owners.HasExited, "the last run ends whole while the owner plays on");
        ExpectText(RunnerDiagnostics.Status()["restore_completed"]?.ToJsonString() ?? "null", "true");
    }

    static void OwedExport()
    {
        using var pc = new Pc();
        Pc.DieLaunching(pc.Join("a"));
        var running = pc.Start();
        ExpectRefused(Pc.NextCommand, "didn't finish its restore");
        Expect(!pc.Ended && Game.MissionNames().Count == 0, "a running game holds up the settings, not the mission folder");
        Pc.Quit(running);
        Pc.NextCommand();
        Expect(pc.Restored, "the export goes back whole, the added value deleted");
    }

    static void OwedBesideLiveRun()
    {
        using var pc = new Pc();
        var beside = pc.Join("beside");
        Pc.DieLaunching(pc.Join("dies"));
        var next = pc.Join("next");
        Pc.Quit(pc.PlayGuarded(next));
        Expect(Leave(next).Count == 0 && Leave(beside).Count == 0 && pc.Restored, "the player's own values are back, the added one deleted");
    }

    static void OwedThenPlayed()
    {
        using var pc = new Pc();
        var beside = pc.Join("beside");
        Pc.DieLaunching(pc.Join("dies"));
        string file = Path.Combine(beside.Dir, Runner.Runs.PrefsReg), export = File.ReadAllText(file);
        Pc.PlayByHand(DateTime.UtcNow.AddSeconds(1));
        Pc.SetPref("Width_h1", 3840);
        var next = pc.Join("next");
        ExpectRefused(() => pc.PlayGuarded(next), "To roll back to the pre-run snapshot: reg import");
        Leave(next);
        ExpectContains((string)beside.Leave(_ => { })[RunEnding.RestoreNote], "reg import \"" + file);
        Expect(pc.Ended && File.ReadAllText(file) == export && Game.ReadPlayerPrefs()["Width_h1"].Hex == "000f0000", "the export is whole and the player's change stays");
    }

    static void OwedNotRestored()
    {
        using var pc = new Pc();
        var beside = pc.Join("beside");
        Pc.DieLaunching(pc.Join("dies"));
        string file = Path.Combine(beside.Dir, Runner.Runs.PrefsReg), export = File.ReadAllText(file);
        string broken = export.Replace("Width_h1", "Width_h9");
        File.WriteAllText(file, broken);
        var next = pc.Join("next");
        ExpectRefused(() => pc.PlayGuarded(next), "putting them back from " + beside.Dir + " didn't work");
        Expect(File.ReadAllText(file) == broken && File.Exists(Path.Combine(beside.Dir, Runner.Runs.PrefsJson)), "the refused launch leaves the export as it was");
        File.WriteAllText(file, export);
        Leave(next);
        Expect(Leave(beside).Count == 0 && pc.Restored, "the last run restores from it");
    }

    static void SamePort()
    {
        using var pc = new Pc();
        var a = pc.Join("a");
        var game = pc.Play(a, port: 5000);
        var b = pc.Join("b");
        ExpectRefused(() => pc.Play(b, port: 5000), "command port 5000 is already used by another shared run");
        Expect(Process.GetProcessesByName(Game.ProcessName).Single().Id == game.Id, "no second game starts");
        Pc.Quit(game);
        Pc.Quit(pc.Play(b, port: 5000));
        Expect(Leave(a).Count == 0 && Leave(b).Count == 0 && pc.Restored, "the port is free again once its game is gone");
    }

    static void ReusedPid()
    {
        using var pc = new Pc();
        var run = pc.Join("a");
        var game = pc.Play(run);
        string file = Path.Combine(run.Dir, run.Name + ".json");
        Session.WriteMarker(file, run.Marker with { GameStarted = run.Marker.GameStarted.AddSeconds(-1) });
        ExpectRefused(() => pc.Join("b"), $"(pid {game.Id})");
        Pc.Quit(game);
        Leave(run);
    }

    static void NeverMixed()
    {
        using var pc = new Pc();
        var run = pc.Join("a");
        foreach (string command in new[] { Session.Run, Session.Launch })
            ExpectRefused(() => Session.Take(command, _ => throw new Exception("recovered a live run")).Dispose(), "runs started with --share are playing on this PC");
        Expect(Leave(run).Count == 0, "the refusals cost the shared run nothing");

        using var alone = Session.Take(Session.Run, _ => { });
        alone.Write(new SessionMarker(Session.Run, pc.Folder("alone"), ""));
        ExpectRefused(() => pc.Join("b"), "another no-agentic command");
        alone.Write(new SessionMarker(Session.Launch, pc.Folder("alone"), "", pc.Start().Id));
        alone.Dispose();
        ExpectRefused(() => pc.Join("b"), "a launch session is live");
    }

    static void OtherBuild()
    {
        using var pc = new Pc();
        var run = pc.Join("a");
        var marker = Session.ReadMarker()!;
        Expect(marker.Pids.All(p => p == 0) && marker.BatchMissions is not null, "an older runner reads a batch with no live game, so it can end none");
        ExpectRefused(() => Session.HoldBatch(marker.Run, recovering: true).Dispose(), "still has a member running");
        using (var session = new FileStream(Session.LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            Session.WriteMarker(Path.Combine(Session.Dir, "session.json"), marker with { Framework = "no-agentic 0.0.1" });
        ExpectRefused(() => pc.Join("b"), "another framework build (no-agentic 0.0.1;");
        Leave(run);
    }

    static void FolderAndLimit()
    {
        using var pc = new Pc();
        using var a = pc.Join("a");
        ExpectRefused(() => pc.Join("a"), "this folder already has a shared run");
        Environment.SetEnvironmentVariable(BatchRun.LimitVariable, "2");
        using var b = pc.Join("b");
        ExpectRefused(() => pc.Join("c"), "a shared session of 3 games is above this PC's limit of 2 (NO_AGENTIC_BATCH_MAX=2)");
        Leave(a);
        using var c = pc.Join("c");
        Expect(c.Name == "m1", "a name is free again once its run has left");
    }

    static void PickRun()
    {
        using var pc = new Pc();
        using var a = pc.Join("a");
        var runs = SharedPc.Runs(Session.ReadMarker());
        string other = pc.Folder("other");
        ExpectRefused(() => SharedPc.Pick(runs, other, anyFolder: false), $"no shared run was started in {other}, so nothing was done");
        Expect(SharedPc.Pick(runs, other, anyFolder: true).Marker.Run == a.Marker.Run, "the only run needs no folder");
        using var b = pc.Join("b");
        runs = SharedPc.Runs(Session.ReadMarker());
        ExpectRefused(() => SharedPc.Pick(runs, other, anyFolder: true), "--any-folder can't tell which of 2 is meant");
        ExpectRefused(() => SharedPc.Pick(runs, other, anyFolder: true), b.Marker.Run);
        Expect(SharedPc.Pick(runs, pc.Folder("b"), anyFolder: true).Marker.Run == b.Marker.Run, "the caller's own run is never in doubt");
    }

    static void StopOne()
    {
        using var pc = new Pc();
        var a = pc.Join("a", Session.Launch);
        var mine = pc.Play(a, seconds: 8);
        Pc.Die(a);
        var b = pc.Join("b", Session.Launch);
        var theirs = pc.Play(b);
        Pc.Die(b);
        Directory.SetCurrentDirectory(pc.Folder("other"));
        ExpectContains(Printed(() => Expect(Interactive.Call("ready", []) == 2, "call refuses")), "no shared run was started in");
        Expect(Interactive.Stop(anyFolder: true) == 2 && !mine.HasExited && !theirs.HasExited, "stop refuses too, with two to choose from");
        Directory.SetCurrentDirectory(pc.Folder("a"));
        ExpectContains(Printed(() => Interactive.Call("ready", [])), "the game didn't answer");
        Expect(Interactive.Stop(anyFolder: true) == 0 && mine.HasExited && !theirs.HasExited, "stop ends this folder's game alone");
        Expect(SharedPc.Runs(Session.ReadMarker()).Single().Marker.Run == b.Marker.Run && !pc.Restored, "the other stays registered with its settings");
        Pc.Quit(theirs);
        Pc.NextCommand();
        Expect(pc.Restored && pc.Ended, "the last one's recovery restores");
    }

    static void StopSweeps()
    {
        using var pc = new Pc();
        var idle = pc.Join("a", Session.Launch);
        var gone = pc.Play(idle);
        var live = pc.Join("b", Session.Launch);
        pc.Play(live, seconds: 4);
        Pc.Die(idle);
        Pc.Die(live);
        Pc.Quit(gone);
        Expect(Interactive.Stop(anyFolder: false) == 0 && pc.Restored && pc.Ended, "no game is left, so stop restores");
        Expect(Game.MissionNames().Count == 0, "the dead run's mission folder goes too");
    }

    static void StopRaced()
    {
        foreach (bool restored in new[] { true, false })
        {
            using var pc = new Pc();
            var run = pc.Join("a", Session.Launch);
            var game = pc.Play(run);
            Pc.Die(run);
            var other = Task.Run(() =>
            {
                Thread.Sleep(1000);
                // An older runner's recovery restores and ends the session but leaves the run's file.
                File.Delete(restored ? Path.Combine(Session.Dir, "session.json") : Path.Combine(run.Dir, run.Name + ".json"));
                Pc.Quit(game);
            });
            string said = Printed(() => Expect(Interactive.Stop(anyFolder: false) == (restored ? 0 : 2), $"exit with the restore {(restored ? "made" : "pending")}"));
            other.Wait();
            ExpectContains(said, restored ? "another command has already ended" : "restore didn't go through");
        }
    }

    static string Printed(Action act)
    {
        var before = Console.Out;
        var text = new StringWriter();
        Console.SetOut(text);
        try { act(); }
        finally { Console.SetOut(before); }
        return text.ToString();
    }

    static void StopScripted()
    {
        foreach (bool leaves in new[] { true, false })
        {
            using var pc = new Pc();
            var run = pc.Join("a");
            var runner = pc.StartRunner();
            Session.WriteMarker(Path.Combine(run.Dir, run.Name + ".json"), run.Marker with { RunnerPid = runner.Id, RunnerStarted = runner.StartTime.ToUniversalTime() });
            bool returned = false, early = false;
            var ending = Task.Run(() =>
            {
                while (!File.Exists(Path.Combine(run.Marker.Run, "stop"))) Thread.Sleep(20);
                if (leaves) Leave(run);
                Thread.Sleep(1000);
                early = Volatile.Read(ref returned);
                Pc.Quit(runner);
            });
            string said = Printed(() =>
            {
                int exit = Interactive.Stop(anyFolder: false);
                Volatile.Write(ref returned, true);
                Expect(exit == (leaves ? 0 : 2), $"exit {exit} for a run that {(leaves ? "left" : "died")}");
            });
            ending.Wait();
            Expect(!early, "stop waits for the runner, which writes the verdict after it leaves");
            ExpectContains(said, leaves ? "left the shared session" : "could not confirm restore");
            if (!leaves) run.HandOff();
            run.Dispose();
        }
    }

    static void StopUnrestored()
    {
        using var pc = new Pc();
        var run = pc.Join("a");
        Pc.Quit(pc.Play(run));
        var runner = pc.StartRunner();
        string file = Path.Combine(run.Dir, run.Name + ".json");
        Session.WriteMarker(file, run.Marker with { RunnerPid = runner.Id, RunnerStarted = runner.StartTime.ToUniversalTime() });
        var dying = Task.Run(() =>
        {
            while (!File.Exists(Path.Combine(run.Marker.Run, "stop"))) Thread.Sleep(20);
            File.Delete(file);
            Pc.Quit(runner);
        });
        string said = Printed(() => Expect(Interactive.Stop(anyFolder: false) == 2, "exit with the restore pending"));
        dying.Wait();
        ExpectContains(said, "restore didn't go through");
        Expect(!pc.Restored && !pc.Ended, "the session is kept for the next command");
        Pc.Die(run);
        Pc.NextCommand();
        Expect(pc.Restored && pc.Ended, "which restores");
    }

    static void BrokenFile()
    {
        using var pc = new Pc();
        var dead = pc.Join("a");
        Pc.Quit(pc.Play(dead));
        Pc.Die(dead);
        var live = pc.Join("b");
        Session.WriteMarker(Path.Combine(live.Dir, "m9.json"), dead.Marker with { StartedIn = "gone" });
        var runs = SharedPc.Runs(Session.ReadMarker());
        Expect(runs.Count == 2 && SharedPc.Pick(runs, pc.Folder("other"), anyFolder: true).Marker.Run == live.Marker.Run, "the only live run is the one meant");
        File.WriteAllText(Path.Combine(live.Dir, "m9.json"), "\0\0");
        Expect(Leave(live).Count == 0 && pc.Restored && pc.Ended, "the last live run restores");
        ExpectText(RunnerDiagnostics.Status()["restore_completed"]?.ToJsonString() ?? "null", "true");
    }

    static void PlayedByHand()
    {
        using var pc = new Pc();
        Pc.DieLaunching(pc.Join("a"));
        Pc.PlayByHand(Session.ReadMarker()!.Written.AddMilliseconds(1));
        Pc.SetPref("Width_h1", 3840);
        var said = new List<string>();
        Session.Take(Session.Run, m => Interactive.Recover(m, said.Add)).Dispose();
        Expect(pc.Ended && Game.ReadPlayerPrefs()["Width_h1"].Hex == "000f0000", "the owner's settings are left as he left them");
        ExpectContains(string.Join("\n", said), "PlayerPrefs left as they are. To roll back to the pre-run snapshot: reg import");
    }

    static void FailedStart()
    {
        using var pc = new Pc();
        var a = pc.Join("a");
        Pc.Quit(pc.Play(a));
        using (pc.Join("b")) Leave(a);
        Expect(pc.Restored && pc.Ended && Game.MissionNames().Count == 0, "the run that never launched restores as the last one out");
    }

    static void FlagsAndPrune()
    {
        var share = new RunOptions(null, false, Share: true);
        Expect(SharedPc.Refusal(share) is null && SharedPc.Refusal(new RunOptions(null, false, Steam: true)) is null, "each is fine alone");
        ExpectContains(SharedPc.Refusal(share with { Steam = true }) ?? "", "drop --steam");
        ExpectContains(SharedPc.Refusal(share with { SteamMp = true }) ?? "", "drop --steam-mp");
        ExpectContains(SharedPc.Refusal(share with { Join = "1.2.3.4:5" }) ?? "", "drop --join");
        string root = Fixture("prune"), solo = Path.Combine(root, "20261101-100000-solo");
        var plan = RunPrune.Plan(root, 7, PruneScope.All, new DateTime(2099, 1, 1), null, [solo]);
        Expect(plan.Single(r => r.Folder.EndsWith("-solo")).Kept == RunPrune.SessionKept, "a shared run is kept");
    }
}
