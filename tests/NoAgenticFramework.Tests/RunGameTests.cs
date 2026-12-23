using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using NoAgenticFramework.Runner;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>run.json's games: each game's PID with its launch and exit times in UTC, as the runner and stop write them.</summary>
internal static class RunGameTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("a started game is written with its pid and its process start time in UTC, and no exit time while it runs", Launched),
        ("a single-player game's entry has no peer name, a group peer's names its peer, both in snake_case", Written),
        ("stop writes each exit it saw by pid into run.json's games, keeps an exit already written and ignores a pid no game has", StampExits),
        ("stop credits a new dump to the game it saw exit without a quit acknowledgement", StopDump),
        ("a run.json written before games existed is left without them", OlderRecord),
        ("a game that exited has its exit time, exit code and the cause the runner gives it", ExitRead),
        ("a game that exits with no quit delivered, or before its kill, ended by itself", EndedItself),
        ("a killed game Windows takes 12 s to finish ending is gone from the process list when stop returns", SlowKill),
        ("a quit accepted in the trace still counts when the reply is lost", LostQuitReply),
        ("an NTSTATUS error code is a crash only from a game that ended by itself, not one killed (0xFFFFFFFF) or asked to quit", CrashCodes),
        ("the story's Exit line tells each game's end by peer and names a crash's or a shutdown fault's code in hex", ExitLine),
        ("a crash names the module Windows logged for that very process, and none for another process, code or an unknown module", CrashModule),
    };

    static void Launched()
    {
        using var self = Process.GetCurrentProcess();
        var game = RunGame.Launched("host", self);
        ExpectText($"{game.Peer}|{game.Pid}|{game.LaunchedUtc.Kind}|{game.ExitedUtc is null}", $"host|{self.Id}|Utc|True");
        Expect(game.LaunchedUtc == self.StartTime.ToUniversalTime(), "the launch time is the process's own start time");
        Expect(RunGame.Ended(self, GameExit.Quit) is null && RunGame.Ended(null, GameExit.Quit) is null, "a running or never launched game has no end");
    }

    static readonly JsonSerializerOptions Compact = new(Runs.Json) { WriteIndented = false };

    static void Written()
    {
        var at = new DateTime(2026, 12, 6, 14, 30, 5, DateTimeKind.Utc);
        ExpectText(JsonSerializer.Serialize(new RunGame { Pid = 42, LaunchedUtc = at }, Compact),
            """{"pid":42,"launched_utc":"2026-12-06T14:30:05Z","exited_utc":null,"exit_code":null,"exit_cause":null,"crashed":null}""");
        var client = new RunGame { Peer = "client", Pid = 43, LaunchedUtc = at };
        client.Stamp(new GameEnd(at.AddMinutes(2), unchecked((int)0xC0000409), GameExit.Itself));
        ExpectText(JsonSerializer.Serialize(client, Compact),
            """{"peer":"client","pid":43,"launched_utc":"2026-12-06T14:30:05Z","exited_utc":"2026-12-06T14:32:05Z","exit_code":-1073740791,"exit_cause":"itself","crashed":true}""");
    }

    static void StampExits()
    {
        var record = JsonSerializer.Deserialize<Dictionary<string, object?>>("""
            {"games":[{"peer":"host","pid":42,"launched_utc":"2026-12-06T14:30:05Z","exited_utc":null},
                      {"peer":"client","pid":43,"launched_utc":"2026-12-06T14:30:20Z","exited_utc":"2026-12-06T14:31:00Z"}]}
            """)!;
        var stop = new DateTime(2026, 12, 6, 14, 40, 0, DateTimeKind.Utc);
        var games = RunGame.StampExits(record, new Dictionary<int, GameEnd> { [42] = new(stop, 0, GameExit.Quit), [43] = new(stop, -1, GameExit.Killed), [44] = new(stop, 0, GameExit.Quit) });
        using var written = JsonDocument.Parse(JsonSerializer.Serialize(record, Runs.Json));
        ExpectText(string.Join(" ", written.RootElement.GetProperty("games").EnumerateArray().Select(g => $"{g.GetProperty("pid")}:{g.GetProperty("exited_utc")}:{g.GetProperty("exit_code")}:{g.GetProperty("exit_cause")}")),
            "42:2026-12-06T14:40:00Z:0:quit 43:2026-12-06T14:31:00Z::");
        Expect(ReferenceEquals(games, record["games"]), "stop tells its story from the games it wrote");
    }

    static void StopDump()
    {
        var record = JsonSerializer.Deserialize<Dictionary<string, object?>>("""{"games":[{"pid":42,"peer":"client"}]}""")!;
        var exits = new Dictionary<int, GameEnd> { [42] = new(DateTime.UtcNow, 0, GameExit.Itself) };
        var game = RunGame.StampExits(record, exits, Fixture("early_exit")).Single();
        Expect(game.Crashed == true, "stop uses dump evidence even on exit code zero");
        ExpectContains(JsonSerializer.Serialize(record, Compact), "\"crashed\":true");
    }

    static void OlderRecord()
    {
        var record = JsonSerializer.Deserialize<Dictionary<string, object?>>("""{"pid":42}""")!;
        RunGame.StampExits(record, new Dictionary<int, GameEnd> { [42] = new(DateTime.UtcNow, 0, GameExit.Quit) });
        Expect(!record.ContainsKey("games"), "no games entry is made up for an older run folder");
    }

    static void ExitRead()
    {
        using var child = Process.Start(OperatingSystem.IsWindows() ? new ProcessStartInfo("cmd.exe", "/c exit 3") : new ProcessStartInfo("sh", "-c \"exit 3\""))!;
        child.WaitForExit();
        var end = RunGame.Ended(child, GameExit.Itself)!;
        ExpectText($"{end.Code}|{end.Cause}|{end.Utc.Kind}", "3|itself|Utc");
        Expect(end.Utc == child.ExitTime.ToUniversalTime(), "the exit time is the process's own");
    }

    static Process Child(string seconds, int code) => Process.Start(OperatingSystem.IsWindows()
        ? new ProcessStartInfo("powershell.exe", $"-NoProfile -Command \"Start-Sleep {seconds}; exit {code}\"")
        : new ProcessStartInfo("sh", $"-c \"sleep {seconds}; exit {code}\""))!;

    static void EndedItself()
    {
        using (var unasked = Child("1", 3))
        {
            ExpectText(RunEnding.Stop(unasked, new Channel(Channel.FreePort())).ToString(), "(exited by itself, code 3, itself)");
        }

        using (var exited = Child("0", 0))
        {
            exited.WaitForExit();
            ExpectText(RunEnding.Kill(exited), GameExit.Itself);
        }

        using var running = Child("30", 0);
        ExpectText(RunEnding.Kill(running), GameExit.Killed);
    }

    [DllImport("kernel32.dll")]
    static extern bool DebugActiveProcess(int pid);

    [DllImport("kernel32.dll")]
    static extern bool WaitForDebugEvent(byte[] debugEvent, uint milliseconds);

    [DllImport("kernel32.dll")]
    static extern bool ContinueDebugEvent(int pid, int thread, uint status);

    static void SlowKill()
    {
        WindowsOnly("a debugger holds the process in the list after its exit code is set");
        using var game = Child("60", 0);
        int pid = game.Id;
        string name = game.ProcessName;
        var attached = new ManualResetEventSlim();
        bool held = false;
        var debugger = new Thread(() =>
        {
            const int ExitProcess = 5;
            const uint Continue = 0x00010002;
            var debugEvent = new byte[256];
            if (!DebugActiveProcess(pid))
            {
                return;
            }

            while (!held && WaitForDebugEvent(debugEvent, 30_000))
            {
                attached.Set();
                held = BitConverter.ToInt32(debugEvent, 0) == ExitProcess;
                Thread.Sleep(held ? 12_000 : 0);
                ContinueDebugEvent(BitConverter.ToInt32(debugEvent, 4), BitConverter.ToInt32(debugEvent, 8), Continue);
            }
        }) { IsBackground = true };
        debugger.Start();
        bool ready = attached.Wait(10_000);
        game.Kill();
        Expect(ready, "the debugger attached");
        RunEnding.Stop(game, null);
        bool listed = Game.ProcessPids(name).Contains(pid);
        debugger.Join();
        Expect(held && !listed, $"exit held {held}, still listed after the stop {listed}");
    }

    sealed class LostReply(Process game) : Channel(0)
    {
        public override JsonElement Send(string command, IReadOnlyList<string> args, int timeoutMs)
        {
            game.StandardInput.Close();
            throw new IOException("lost reply");
        }
    }

    static void LostQuitReply()
    {
        foreach (var path in new[] { "early_exit/peers/host", "early_exit" })
        {
            using var game = Process.Start(new ProcessStartInfo(OperatingSystem.IsWindows() ? "cmd.exe" : "sh") { RedirectStandardInput = true })!;
            ExpectText(RunEnding.Stop(game, new LostReply(game), Fixture(path)).Cause, GameExit.Quit);
        }
    }

    static void CrashCodes()
    {
        int stackBuffer = unchecked((int)0xC0000409), access = unchecked((int)0xC0000005), below = unchecked((int)0xBFFFFFFF);
        ExpectText(string.Join(" ", new[] { (stackBuffer, GameExit.Itself), (access, GameExit.Quit), (-1, GameExit.Itself), (-1, GameExit.Killed), (stackBuffer, GameExit.Killed),
            (below, GameExit.Itself), (0, GameExit.Itself), (1, GameExit.Quit) }.Select(c => GameExit.Crashed(c.Item1, c.Item2) ? "crash" : "-")),
            "crash - crash - - - - -");
        var killed = new RunGame { Pid = 42 };
        killed.Stamp(new GameEnd(DateTime.UtcNow, -1, GameExit.Killed));
        Expect(killed.Crashed == false && new RunGame().Crashed is null, "a killed game is no crash, and a running one is neither");
    }

    static void ExitLine()
    {
        RunGame Game(string? peer, int? code, string? cause) => new() { Peer = peer, ExitCode = code, ExitCause = cause, ExitedUtc = code is null ? null : DateTime.UtcNow };
        ExpectText(RunGame.ExitLine([Game(null, 0, GameExit.Quit)]), "Exit: quit when the runner asked, code 0.");
        ExpectText(RunGame.ExitLine([Game(null, unchecked((int)0xC0000409), GameExit.Itself)]), "Exit: crashed with 0xC0000409.");
        ExpectText(RunGame.ExitLine([Game("host", unchecked((int)0xC0000005), GameExit.Quit), Game("client", -1, GameExit.Killed), Game("bare", 1, GameExit.Itself), Game("late", null, null)]),
            "Exit: host quit when the runner asked, then faulted while shutting down with 0xC0000005; client killed by the runner; bare exited by itself, code 1; "
            + "late not seen by the runner (the game was gone before stop or recovery looked).");
        ExpectText(RunGame.ExitLine([]), "");
    }

    static void CrashModule()
    {
        string events = File.ReadAllText(Fixture("application_errors.xml"));
        var launched = new DateTime(2026, 12, 6, 14, 30, 5, DateTimeKind.Utc).AddTicks(1234567);
        RunGame Crash(int pid, DateTime at, uint code)
        {
            var game = new RunGame { Pid = pid, LaunchedUtc = at };
            game.Stamp(new GameEnd(at.AddSeconds(20), unchecked((int)code), GameExit.Itself));
            game.CrashModule = RunGame.FaultingModule(events, game);
            return game;
        }

        var crash = Crash(4242, launched, 0xC0000409);
        ExpectText(RunGame.ExitLine([crash]), "Exit: crashed with 0xC0000409 in example_sdk.dll.");
        ExpectText(RunGame.ExitLine([Crash(4343, launched, 0xC0000374)]), "Exit: crashed with 0xC0000374 in unnamed_fields.dll.");
        var verdict = RunGame.UnexpectedExit([crash], Fixture("queue"))!;
        ExpectText($"{verdict.Outcome} {verdict.Reason}", "Fail the game crashed with 0xC0000409 in example_sdk.dll before the runner asked it to quit");
        ExpectContains(JsonSerializer.Serialize(crash, Compact), "\"crash_module\":\"example_sdk.dll\"");
        foreach (var other in new[] { Crash(4243, launched, 0xC0000409), Crash(4242, launched.AddTicks(1), 0xC0000409), Crash(4242, launched, 0xC0000374), Crash(5151, launched, 0xC0000005) })
        {
            ExpectText(RunGame.ExitLine([other]), $"Exit: crashed with 0x{(uint)other.ExitCode!:X8}.");
        }

        Expect(RunGame.FaultingModule("", crash) is null, "a log that can't be read names nothing");
    }
}
