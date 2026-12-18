using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>run --join, the client half of a two-PC pair: what the runner takes from the command line and hands the game.</summary>
internal static class JoinTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("--join refuses an inline password and a bad target, and makes an @file a full path from the current directory", JoinCommandLine),
        ("--game-arg --join at the end of the command line is a game argument, not a join without a value", GameArgSpellingJoin),
        ("a join run launches multiplayer-allowed with its full @file path and no host flags, and run.json records only the join's kind", JoinLaunchArgs),
        ("run.json and status save a join's launch arguments with its kind in place of a direct target or an @file path", JoinRecordedArgs),
        ("a join client plays at 1x whatever the scenario or flag asks, and refuses time and restart steps", JoinSpeedAndRefusals),
        ("a joined client cannot spawn and can lint its steps without launching", JoinLint),
        ("a join run deletes an earlier run's address file and marker before launch, the marker alone after, and refuses a missing folder", StaleJoinFiles),
        ("an address file is final only when the same bytes parse twice running: empty, partial and changing files wait, a byte order mark is ignored", SettledAddressFile),
        ("a poll that can't read the address file forgets the previous read, so the first read after a gap is not the second match", PollGapForgets),
        ("the join cleanup deletes nothing for a blank or folder path or an existing file that is no address file, before launch or after", CleanupRefusesForeignFiles),
        ("the join cleanup deletes a .menu marker only when it holds the plugin's timestamp, and names any other to fix by hand", CleanupRefusesForeignMarker),
        ("a joined client whose game quit after the framework logged that the host closed its connection stops as setup, naming the host's end", HostEndedStop),
    };

    static void HostEndedStop()
    {
        string closed = JoinRules.HostEnded + " (RemoteConnectionClosed)";
        ExpectText(JoinRules.HostEndedStop([("Unity Log", "loaded"), (Protocol.PluginName, closed)], 1234.5) ?? "(none)",
            "setup: the host closed this client's connection at t=1,234.5: its run ended first, or it kicked this client (the host's net.error_kicks counts its error-rate kicks); end a host scenario after its clients, with a last wait for net.connections to drop to 1");
        Expect(JoinRules.HostEndedStop([(Protocol.PluginName, "Quitting: the joined host disconnected or refused this client (Timeout)")], 5) is null, "a timed-out connection stays a harness stop");
        Expect(JoinRules.HostEndedStop([("Some Mod", closed)], 5) is null, "only the framework's own line counts");
        Expect(JoinRules.HostEndedStop([], 5) is null, "a game that quit with no such line stays a harness stop");
    }

    /// <summary>A marker as the plugin writes it (RemoteJoin: DateTime.UtcNow round-trip).</summary>
    static readonly string Stamp = DateTime.UtcNow.ToString("o");

    static void CleanupRefusesForeignMarker()
    {
        string dir = Path.Combine(Path.GetTempPath(), "no-agentic-join-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "a.join"), marker = file + JoinRules.MenuSuffix;
            File.WriteAllText(file, "76561197960287930");
            File.WriteAllText(marker, "a file of the owner's that happens to end in .menu");
            string refused = Refused(() => Game.ClearJoinFiles(JoinRules.FilePrefix + file, target: true));
            ExpectContains(refused, marker + " exists and is not the game's .menu marker");
            ExpectContains(refused, "fix or remove it by hand");
            Game.ClearJoinFiles(JoinRules.FilePrefix + file, target: false);
            Expect(File.Exists(file) && File.Exists(marker), "nothing was deleted, before launch or after");

            File.WriteAllText(marker, Stamp + "\r\n");
            Game.ClearJoinFiles(JoinRules.FilePrefix + file, target: true);
            Expect(!File.Exists(file) && !File.Exists(marker), "a marker holding the plugin's timestamp is cleared with the address");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    static void PollGapForgets()
    {
        byte[] id = System.Text.Encoding.UTF8.GetBytes("76561197960287930");
        byte[]? previous = null;
        Expect(JoinRules.Poll(ref previous, id) is null, "a first read is never final");
        Expect(JoinRules.Poll(ref previous, null) is null, "a poll that could not read is never final");
        Expect(JoinRules.Poll(ref previous, id) is null, "the first read after a gap is a first read again");
        ExpectText(JoinRules.Poll(ref previous, id) ?? "(none)", "76561197960287930");
    }

    static void CleanupRefusesForeignFiles()
    {
        string dir = Path.Combine(Path.GetTempPath(), "no-agentic-join-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string notes = Path.Combine(dir, "notes.txt"), big = Path.Combine(dir, "big.join"), empty = Path.Combine(dir, "empty.join");
            File.WriteAllText(notes, "the owner's notes, not a join target");
            File.WriteAllText(notes + JoinRules.MenuSuffix, Stamp);
            string readme = Path.Combine(dir, "README.join");
            File.WriteAllText(readme, "README\nPort:7777");
            ExpectContains(Refused(() => Game.ClearJoinFiles(JoinRules.FilePrefix + readme, target: true)), "exists and is not an address file");
            Expect(File.Exists(readme), "a two-line text file with a colon in it is not taken for an address file");
            File.WriteAllText(big, "76561197960287930 " + new string('x', JoinRules.MaxAddressFileBytes));
            File.WriteAllText(empty, "");

            ExpectContains(Refused(() => Game.ClearJoinFiles(JoinRules.FilePrefix + notes, target: true)), "exists and is not an address file");
            ExpectContains(Refused(() => Game.ClearJoinFiles(JoinRules.FilePrefix + big, target: true)), "exists and is not an address file");
            ExpectContains(Refused(() => Game.ClearJoinFiles(JoinRules.FilePrefix + dir, target: true)), "blank or a folder");
            ExpectContains(Refused(() => Game.ClearJoinFiles(JoinRules.FilePrefix + "  ", target: true)), "blank or a folder");
            Game.ClearJoinFiles(JoinRules.FilePrefix + notes, target: false);
            Expect(File.Exists(notes) && File.Exists(notes + JoinRules.MenuSuffix) && File.Exists(big), "nothing was deleted, before launch or after");

            Game.ClearJoinFiles(JoinRules.FilePrefix + empty, target: true);
            Expect(!File.Exists(empty), "an empty address file is cleared");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    static void SettledAddressFile()
    {
        static byte[] Utf8(string s) => System.Text.Encoding.UTF8.GetBytes(s);
        byte[] id = Utf8("76561197960287930");
        byte[] bom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(id).ToArray();

        Expect(JoinRules.Settled(null, id) is null, "a first read is never final");
        Expect(JoinRules.Settled(Array.Empty<byte>(), Array.Empty<byte>()) is null, "an empty file is never final");
        Expect(JoinRules.Settled(Utf8("7656119796"), Utf8("7656119796")) is null, "a truncated id that holds still is not a target");
        Expect(JoinRules.Settled(Utf8("7656119796"), id) is null, "a file still being written is not final");
        Expect(JoinRules.Settled(Utf8("10.0.0.5:2"), Utf8("10.0.0.5:2")) is not null, "a short port is a real target, so it is taken once stable");
        ExpectText(JoinRules.Settled(id, id) ?? "(none)", "76561197960287930");
        ExpectText(JoinRules.Settled(bom, bom) ?? "(none)", "76561197960287930");
        byte[] utf16 = System.Text.Encoding.Unicode.GetPreamble().Concat(System.Text.Encoding.Unicode.GetBytes("10.0.0.5:27015 hunter2\r\n")).ToArray();
        ExpectText(JoinRules.Settled(utf16, utf16) ?? "(none)", "10.0.0.5:27015 hunter2");
    }

    static void StaleJoinFiles()
    {
        string dir = Path.Combine(Path.GetTempPath(), "no-agentic-join-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file = Path.Combine(dir, "a.join");
            File.WriteAllText(file, "76561197960287930");
            File.WriteAllText(file + JoinRules.MenuSuffix, Stamp);
            Game.ClearJoinFiles(JoinRules.FilePrefix + file, target: true);
            Expect(!File.Exists(file) && !File.Exists(file + JoinRules.MenuSuffix), "before launch, an earlier run's address and marker are gone");

            File.WriteAllText(file, "76561197960287930");
            File.WriteAllText(file + JoinRules.MenuSuffix, Stamp);
            Game.ClearJoinFiles(JoinRules.FilePrefix + file, target: false);
            Expect(File.Exists(file) && !File.Exists(file + JoinRules.MenuSuffix), "after the run, the marker alone is gone");

            Game.ClearJoinFiles("76561197960287930", target: true);
            ExpectContains(Refused(() => Game.ClearJoinFiles(JoinRules.FilePrefix + Path.Combine(dir, "missing", "a.join"), target: true)),
                "the folder for the address file does not exist");
            Game.ClearJoinFiles(JoinRules.FilePrefix + Path.Combine(dir, "missing", "a.join"), target: false);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    static string Refused(Action act)
    {
        try
        {
            act();
            return "(not refused)";
        }
        catch (HarnessException e)
        {
            return e.Message;
        }
    }

    static void JoinSpeedAndRefusals()
    {
        var fast = ScenarioFileTests.Parse("{ \"wait\": { \"path\": \"own.alive\", \"eq\": true }, \"timeout\": 5 }, " + ScenarioFileTests.Check, ScenarioFileTests.Top + " \"speed\": 4,");
        ExpectText(Format.Number(SpeedPlan.Choose(fast, null, joined: true).Speed), "1");
        ExpectText(Format.Number(SpeedPlan.Choose(fast, new SpeedFlag(3, "--speed 3"), joined: true).Speed), "1");
        ExpectText(Format.Number(SpeedPlan.Choose(fast, null).Speed), "4");

        var timed = ScenarioFileTests.Parse("{ \"time\": { \"scale\": 2 } }, { \"restart\": {} }, " + ScenarioFileTests.Check);
        var errors = ScenarioFileTests.Refused(() => ScenarioFile.Joined(timed));
        ExpectText(string.Join(" | ", errors),
            "steps[0].time: " + JoinRules.Refusal(CommandNames.Time) + " | steps[1].restart: " + JoinRules.Refusal(CommandNames.Restart));
        Expect(ScenarioFile.Joined(fast) == fast with { Joined = true }, "a scenario with neither passes unchanged but for its mark as joined");
    }

    static void JoinLint()
    {
        var spawning = ScenarioFileTests.Parse("""
            { "spawn": { "kind": "aircraft", "type": "COIN", "name": "other", "faction": "Boscali", "speed_mps": 100 } },
            """ + ScenarioFileTests.Check);
        ExpectText(ScenarioFileTests.Refused(() => ScenarioFile.Joined(spawning)).Single(),
            "steps[0].spawn: spawn runs on the host only, which owns the world");
        string[] args = ["lint", "x.scenario.jsonc", "--join", "76561197960287930"];
        Expect(CliArguments.Validate(args) is null, CliArguments.Validate(args) ?? "");
        ExpectText(string.Join(' ', Mcp.Arguments("lint", new System.Text.Json.Nodes.JsonObject { ["path"] = "x.scenario.jsonc", ["join"] = args[^1] })),
            string.Join(' ', args));
    }

    static void JoinLaunchArgs()
    {
        WindowsOnly("the @file path is resolved against a Windows drive path");
        var (join, error) = CliArguments.Join(new[] { "run", "x.scenario.jsonc", "--join", "@pairs/a.join" }, @"E:\mod");
        Expect(error is null, "the @file target is accepted");
        string args = string.Join('|', Game.SessionNetArgs(steamMp: false, join, "_agentic m"));
        ExpectText(args, $"{Protocol.SteamMpFlag}|{Protocol.JoinFlag}|@E:\\mod\\pairs\\a.join");
        foreach (string hostFlag in new[] { "-autoHost", "-mission", "-socket", "-state", "-autoConnect" })
        {
            Expect(!args.Contains(hostFlag), $"a join run passes no {hostFlag}");
        }

        ExpectText(JoinRules.RecordKind(join!), "file");
        ExpectText(JoinRules.RecordKind("76561197960287930"), JoinRules.Steam);
        ExpectText(JoinRules.RecordKind("10.0.0.5:27015"), JoinRules.Udp);
        ExpectText(string.Join('|', Game.SessionNetArgs(steamMp: true, null, "_agentic m")), $"{Protocol.SteamMpFlag}|-autoHost|-mission|_agentic m|-socket|Steam");
        ExpectText(string.Join('|', Game.SessionNetArgs(steamMp: false, null, "_agentic m")), "-autoHost|-mission|_agentic m|-state|SinglePlayer|-socket|Offline");
    }

    static void JoinRecordedArgs()
    {
        WindowsOnly("the @file path is resolved against a Windows drive path");
        ExpectText(string.Join('|', Game.SessionNetArgs(steamMp: false, Game.RecordedJoin("192.0.2.10:7777"), "_agentic m")), $"{Protocol.SteamMpFlag}|{Protocol.JoinFlag}|<{JoinRules.Udp}>");
        ExpectText(string.Join('|', Game.SessionNetArgs(steamMp: false, Game.RecordedJoin("76561197960287930"), "_agentic m")), $"{Protocol.SteamMpFlag}|{Protocol.JoinFlag}|<{JoinRules.Steam}>");
        var (join, _) = CliArguments.Join(new[] { "run", "x.scenario.jsonc", "--join", "@pairs/a.join" }, @"E:\mod");
        ExpectText(string.Join('|', Game.SessionNetArgs(steamMp: false, Game.RecordedJoin(join), "_agentic m")), $"{Protocol.SteamMpFlag}|{Protocol.JoinFlag}|<file>");
        Expect(Game.RecordedJoin(null) is null, "a run without --join saves no join flag");
    }

    static string Show((string? Join, string? Error) result) => result.Error ?? result.Join ?? "(none)";

    static void JoinCommandLine()
    {
        string cwd = Path.Combine(Path.GetTempPath(), "join-cwd");
        string Join(params string[] tail) => Show(CliArguments.Join(new[] { "run", "x.scenario.jsonc" }.Concat(tail).ToArray(), cwd));

        ExpectText(Join("--join", "76561197960287930"), "76561197960287930");
        ExpectText(Join("--join", "10.0.0.5:27015"), "10.0.0.5:27015");
        ExpectText(Join("--join", "10.0.0.5:27015 hunter2"), "--join: a password goes only in the body of an @<file> target, never on the command line");
        ExpectText(Join("--join", "76561197960287930 hunter2"), "--join: a password goes only in the body of an @<file> target, never on the command line");
        ExpectText(Join("--join", "nowhere"), "--join: join target nowhere is neither a SteamID64 (17 digits) nor <address>:<port>");
        ExpectText(Join("--join", "@"), "--join @<file> needs a file path");
        ExpectText(Join("--join", "@pairs/a.join"), "@" + Path.Combine(cwd, "pairs", "a.join"));
        if (OperatingSystem.IsWindows())
        {
            ExpectText(Join("--join", @"@C:\x\a.join"), @"@C:\x\a.join");
        }
        ExpectText(Join("--digest"), "(none)");
    }

    static void GameArgSpellingJoin()
    {
        var args = new[] { "run", "x.scenario.jsonc", "--game-arg", "--join" };
        Expect(CliArguments.Validate(args) is null, "the command line is valid: --join is --game-arg's value");
        ExpectText(Show(CliArguments.Join(args, Path.GetTempPath())), "(none)");
        ExpectText(string.Join(" ", CliArguments.GameArgs(args)), "--join");
        ExpectText(Show(CliArguments.Join(new[] { "run", "x.scenario.jsonc", "--game-arg", "--join", "--join", "76561197960287930" }, Path.GetTempPath())), "76561197960287930");
    }
}
