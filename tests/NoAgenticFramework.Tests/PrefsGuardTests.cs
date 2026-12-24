using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The watch over the player's PlayerPrefs around a launch, on <see cref="SharedPcTests.Pc"/>'s stand-in PC.</summary>
internal static class PrefsGuardTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("a game that writes before it has its private PlayerPrefs is ended at once, and what it wrote is put back", NoCopy),
        ("a game slow to make its private PlayerPrefs plays on, and one that never does is ended when the wait is over", SlowStart),
        ("what the player's own game changed before Steam started the test game doesn't end the test game, and a change after it does", ChangedInSteamWait),
        ("a game Steam started is ended when the player's settings can't be read", UnreadableAfterSteam),
        ("a game that says why it has no private PlayerPrefs has that told, and one that is ready plays on", CopyState),
        ("a game whose launch fails while it is watched, here on a locked export, is ended", WatchFails),
        ("while the player's own game runs, only values that still hold what the test game wrote are put back", PlayerRuns),
        ("a launch waits while the game before it could still write the player's settings, so two that both do lose nothing", TwoLeaks),
        ("a launch is refused when the game before it never shows where it writes, and goes on once it has", WaitForShown),
        ("a launch whose runner died refuses the next while its game runs, and its export is then put back", DeadRunner),
        ("a launch asks again whether it may go ahead while it waits and before its export, so a game the player started meanwhile stops it", OwnerStarts),
        ("a launch whose export fails doesn't hold up the next one", ExportFails),
        ("a group's peer settles the peer launched before it, which the same runner watches, while it waits", PeerSettlesPeer),
        ("the player's own game holds up an owed settings restore, not the mission folder", MissionGoesAnyway),
        ("a game's PID in the player's key, or missing from its private copy, tells that its writes went astray", WhereWritesLand),
    };

    static void NoCopy()
    {
        using var pc = new SharedPcTests.Pc();
        string run = pc.Folder("run");
        var guard = new PrefsGuard(run, run, () => { });
        var game = pc.Start();
        SharedPcTests.Pc.SetPref("Width_h1", 1280);
        SharedPcTests.Pc.SetPref("Session_h3", 1);
        var took = System.Diagnostics.Stopwatch.StartNew();
        ExpectContains(Refused(guard, game, waitMs: 20_000), "Doorstop did not start the framework), so the game was ended; 2 PlayerPrefs values it wrote were put back");
        Expect(took.Elapsed.TotalSeconds < 10, "it is ended at its first write, not once the wait is over");
        Expect(game.HasExited && pc.Restored, "the game is gone and the settings are as they were");
        Expect(!File.Exists(Path.Combine(run, Runs.PrefsReg)) && !guard.Changed(), "nothing is owed after it");
    }

    static void SlowStart()
    {
        using var pc = new SharedPcTests.Pc();
        string run = pc.Folder("run");
        var guard = new PrefsGuard(run, run, () => { });
        var late = Task.Delay(6000).ContinueWith(_ => File.WriteAllText(Path.Combine(run, Protocol.PrivatePrefsState), Protocol.PrivatePrefsReady));
        Expect(!guard.AwaitCopy(pc.Start()).HasExited, "a copy made after 6 s is in time");
        late.Wait();

        ExpectContains(Refused(new PrefsGuard(pc.Folder("silent"), pc.Folder("silent"), () => { }), pc.Start(), waitMs: 200), "0 PlayerPrefs values it wrote were put back");
    }

    static void ChangedInSteamWait()
    {
        using var pc = new SharedPcTests.Pc();
        PrefsGuard Started(string run)
        {
            var guard = new PrefsGuard(run, run, () => { });
            pc.Start();
            SharedPcTests.Pc.PlayByHand(DateTime.UtcNow);
            SharedPcTests.Pc.SetPref("Width_h1", run.Length);
            return guard;
        }

        string run = pc.Folder("run");
        var steam = Started(run);
        var ready = Task.Delay(500).ContinueWith(_ => File.WriteAllText(Path.Combine(run, Protocol.PrivatePrefsState), Protocol.PrivatePrefsReady));
        Expect(!steam.AwaitCopy(pc.Start(), steam: true).HasExited, "the test game plays on");
        ready.Wait();

        var late = Started(pc.Folder("other"));
        var change = Task.Delay(500).ContinueWith(_ => SharedPcTests.Pc.SetPref("Session_h3", 1));
        var took = System.Diagnostics.Stopwatch.StartNew();
        ExpectContains(Refused(late, pc.Start(), waitMs: 20_000, steam: true), "so the game was ended");
        change.Wait();
        Expect(took.Elapsed.TotalSeconds < 10, "it is ended at the change");
    }

    static void UnreadableAfterSteam()
    {
        using var pc = new SharedPcTests.Pc();
        string run = pc.Folder("run");
        var guard = new PrefsGuard(run, run, () => { });
        var game = pc.Start();
        Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(Game.PrefsKey);
        ExpectContains(Refused(guard, game, waitMs: 200, steam: true), "does not exist");
        Expect(game.HasExited, "the game nobody was handed is gone");
    }

    static void CopyState()
    {
        using var pc = new SharedPcTests.Pc();
        string run = pc.Folder("run"), state = Path.Combine(run, Protocol.PrivatePrefsState);
        File.WriteAllText(state, "UnityPlayer.dll no longer imports RegCreateKeyW");
        ExpectContains(Refused(new PrefsGuard(run, run, () => { }), pc.Start(), waitMs: 10_000), "UnityPlayer.dll no longer imports RegCreateKeyW, so the game was ended");

        File.WriteAllText(state, Protocol.PrivatePrefsReady);
        var game = new PrefsGuard(run, run, () => { }).AwaitCopy(pc.Start());
        Expect(!game.HasExited, "with the copy in place it plays on");
    }

    static void WatchFails()
    {
        using var pc = new SharedPcTests.Pc();
        string run = pc.Folder("run");
        File.WriteAllText(Path.Combine(run, Protocol.PrivatePrefsState), Protocol.PrivatePrefsReady);
        var guard = new PrefsGuard(run, run, () => { });
        var game = pc.Start();
        using (File.Create(Path.Combine(run, Runs.PrefsGame)))
        {
            try { guard.AwaitCopy(game); }
            catch (IOException) { }
        }

        Expect(game.HasExited, "the game nobody was handed is gone");
    }

    static void ExportFails()
    {
        using var pc = new SharedPcTests.Pc();
        string run = pc.Folder("run");
        bool failed = false;
        using (File.Create(Path.Combine(run, Runs.PrefsReg + ".tmp")))
        {
            try { _ = new PrefsGuard(run, run, () => { }); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or HarnessException) { failed = true; }
        }

        Expect(failed, "the locked file fails the export");
        using var free = File.Open(Path.Combine(run, Runs.PrefsJson), FileMode.Open, FileAccess.Read, FileShare.None);
    }

    static void PlayerRuns()
    {
        using var pc = new SharedPcTests.Pc();
        string run = pc.Folder("run");
        SharedPcTests.Pc.SetPref("Mode_h4", 1);
        var guard = new PrefsGuard(run, run, () => { });
        SharedPcTests.Pc.SetPref("Width_h1", 1280);
        SharedPcTests.Pc.SetPref("Mode_h4", 3);
        SharedPcTests.Pc.SetPref("Session_h3", 7);
        Expect(guard.Leak(1, marked: false) is null, "the test game's writes are seen before the player starts");

        pc.Start();
        SharedPcTests.Pc.PlayByHand(DateTime.UtcNow);
        SharedPcTests.Pc.SetPref("Width_h1", 3840);
        SharedPcTests.Pc.SetPref("Own_h5", 1);
        ExpectContains(guard.PutBack("why"), "2 PlayerPrefs values it wrote were put back, and 2 changed since the player's own game started were left as they are (Width_h1, Own_h5)");
        var now = Game.ReadPlayerPrefs();
        Expect(now["Mode_h4"].Hex == "01000000" && !now.ContainsKey("Session_h3"), "the test's own values are gone");
        Expect(now["Width_h1"].Hex == "000f0000" && now["Own_h5"].Hex == "01000000", "the player's stay");
        using var free = File.Open(Path.Combine(run, Runs.PrefsJson), FileMode.Open, FileAccess.Read, FileShare.None);
        Expect(File.Exists(Path.Combine(run, Runs.PrefsReg)), "the export stays, for the next launch to look at");
    }

    /// <summary>A launch into the folder two runs share, whose game says that its private copy is ready.</summary>
    static (PrefsGuard Guard, System.Diagnostics.Process Game) Boot(SharedPcTests.Pc pc, string name, Action? mayLaunch = null)
    {
        File.WriteAllText(Path.Combine(pc.Folder(name), Protocol.PrivatePrefsState), Protocol.PrivatePrefsReady);
        var guard = new PrefsGuard(pc.Folder("shared"), pc.Folder(name), mayLaunch ?? (() => { }));
        return (guard, guard.AwaitCopy(pc.Start()));
    }

    static void TwoLeaks()
    {
        using var pc = new SharedPcTests.Pc();
        var first = Boot(pc, "first").Guard;
        SharedPcTests.Pc.SetPref("Width_h1", 1280);
        var next = Task.Run(() => Boot(pc, "next").Guard);
        Thread.Sleep(1000);
        first.PutBack("why");
        var second = next.Result;
        SharedPcTests.Pc.SetPref("Width_h1", 1366);
        second.PutBack("why");
        Expect(pc.Restored, "the player's own value is back, not the first game's");
    }

    static void WaitForShown()
    {
        using var pc = new SharedPcTests.Pc();
        int limit = PrefsGuard.ShownWaitMs;
        var (first, game) = Boot(pc, "first");
        string file = Path.Combine(pc.Folder("shared"), Runs.PrefsReg), export = File.ReadAllText(file);
        try
        {
            PrefsGuard.ShownWaitMs = 300;
            SharedPcTests.ExpectRefused(() => Boot(pc, "next"), "hasn't shown");
            SharedPcTests.Pc.Quit(game);
            SharedPcTests.ExpectRefused(() => Boot(pc, "next"), "hasn't shown");
            Expect(File.ReadAllText(file) == export && !first.Shown(game.Id), "its export is left alone while its runner lives");
            Hive(pc.Folder("first"), key => key.SetValue(Protocol.PrefName(Protocol.PrivatePrefsMark), game.Id, Microsoft.Win32.RegistryValueKind.DWord));
            Expect(first.Shown(game.Id), "its PID is in its copy");
            first.Settle();
            Expect(!File.Exists(file), "no restore is owed");
            Boot(pc, "next").Guard.Settle();
        }
        finally
        {
            PrefsGuard.ShownWaitMs = limit;
        }
    }

    static void DeadRunner()
    {
        using var pc = new SharedPcTests.Pc();
        var (first, game) = Boot(pc, "first");
        first.LetGo();
        SharedPcTests.Pc.SetPref("Width_h1", 1280);
        SharedPcTests.ExpectRefused(() => Boot(pc, "next"), $"runner died before its game (pid {game.Id})");
        SharedPcTests.Pc.Quit(game);
        Boot(pc, "next").Guard.Settle();
        Expect(pc.Restored, "what the dead launch owed is back");
    }

    static void OwnerStarts()
    {
        using var pc = new SharedPcTests.Pc();
        var first = Boot(pc, "first").Guard;
        string file = Path.Combine(pc.Folder("shared"), Runs.PrefsReg);
        int asked = 0;
        SharedPcTests.ExpectRefused(() => Boot(pc, "next", () => { if (++asked == 3) throw new HarnessException("the owner's game"); }), "the owner's game");
        Expect(File.Exists(file), "asked during the wait, with the first game's export left alone");
        first.Settle();
        SharedPcTests.ExpectRefused(() => Boot(pc, "next", () => throw new HarnessException("the owner's game")), "the owner's game");
        Expect(!File.Exists(file), "asked with nothing to wait for, before any export");
    }

    static void PeerSettlesPeer()
    {
        using var pc = new SharedPcTests.Pc();
        var (host, game) = Boot(pc, "host");
        Hive(pc.Folder("host"), key => key.SetValue(Protocol.PrefName(Protocol.PrivatePrefsMark), game.Id, Microsoft.Win32.RegistryValueKind.DWord));
        Boot(pc, "client", () => { if (host.Shown(game.Id)) host.Settle(); }).Guard.Settle();
        Expect(!File.Exists(Path.Combine(pc.Folder("shared"), Runs.PrefsReg)), "both settled, on one thread");
    }

    static void Hive(string run, Action<Microsoft.Win32.RegistryKey> write)
    {
        Expect(RegLoadAppKey(Path.Combine(run, Protocol.PrivatePrefsFile), out var hive, 0xF003F, 0, 0) == 0, "a registry file is made");
        using var root = Microsoft.Win32.RegistryKey.FromHandle(hive);
        using var key = root.CreateSubKey(Game.PrefsKey);
        write(key);
    }

    static void WhereWritesLand()
    {
        using var pc = new SharedPcTests.Pc();
        string run = pc.Folder("run"), mark = Protocol.PrefName(Protocol.PrivatePrefsMark);
        var guard = new PrefsGuard(run, run, () => { });
        Expect(guard.Leak(42, marked: false) is null, "a game still booting has shown nothing yet");
        ExpectContains(guard.Leak(42, marked: true) ?? "", "not in its private copy");

        Hive(run, key =>
        {
            key.SetValue(mark, 41, Microsoft.Win32.RegistryValueKind.DWord);
            ExpectContains(guard.Leak(42, marked: true) ?? "", "not in its private copy");
            key.SetValue(mark, 42, Microsoft.Win32.RegistryValueKind.DWord);
            Expect(guard.Leak(42, marked: true) is null, "read while the game holds it, the copy has this game's PID");
        });

        SharedPcTests.Pc.PlayByHand(DateTime.UtcNow);
        SharedPcTests.Pc.SetPref(mark, 42);
        ExpectContains(guard.Leak(42, marked: true) ?? "", "wrote into the player's PlayerPrefs");
        Expect(guard.Changed(), "a game that ended before it was asked is caught too");
        guard.PutBack("why");
        Expect(!Game.ReadPlayerPrefs().ContainsKey(mark), "its PID is taken out again");
    }

    static void MissionGoesAnyway()
    {
        using var pc = new SharedPcTests.Pc();
        string run = pc.Folder("run"), mission = Path.Combine(Game.MissionsDir, "_agentic owed");
        Directory.CreateDirectory(mission);
        _ = new PrefsGuard(run, run, () => { });
        pc.Start();
        bool released = false;
        var results = new List<StepResult>();
        RunEnding.Restore(() => released = true, Session.Stamp(new SessionMarker(Session.Run, run, mission)), [], results.Add);
        Expect(!released && File.Exists(Path.Combine(run, Runs.PrefsReg)), "the settings wait for the next command");
        ExpectContains(results.Single().Detail, "PlayerPrefs are left for the next no-agentic call to restore");
        Expect(!Directory.Exists(mission), "the mission folder goes");
    }

    static string Refused(PrefsGuard guard, System.Diagnostics.Process game, int waitMs, bool steam = false)
    {
        int before = PrefsGuard.CopyWaitMs;
        PrefsGuard.CopyWaitMs = waitMs;
        try { guard.AwaitCopy(game, steam); }
        catch (HarnessException e) { return e.Message; }
        finally { PrefsGuard.CopyWaitMs = before; }
        throw new Exception("the launch was not refused");
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegLoadAppKeyW")]
    static extern int RegLoadAppKey(string file, out SafeRegistryHandle key, int access, int options, int reserved);
}
