using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NoAgenticFramework.Runner;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

internal static class CommandSurfaceTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("CLI refuses ignored arguments before any launch", Arguments),
        ("Windows path arguments suggest a drive letter for Git Bash paths", DrivePaths),
        ("HUD units accept only metric or imperial and reach the CLI from MCP", HudUnits),
        ("--seed takes a whole number on run, launch, queue and batch and reaches the CLI from MCP", Seeds),
        ("queue reports the full path of a missing queue file", () => MissingInputFile("queue", "missing.queue")),
        ("run reports the full path of a missing scenario file", () => MissingInputFile("run", "missing.scenario.jsonc")),
        ("launch reports the full path of a missing scenario file", () => MissingInputFile("launch", "missing.scenario.jsonc")),
        ("batch reports the full path of a missing later scenario file", () => MissingInputFile("batch", "missing.scenario.jsonc")),
        ("the CLI reports an empty scenario path without throwing", EmptyInputFile),
        ("queue rejects both a dangling file link and a link cycle", UnreadableInputLinks),
        ("every launch CLI flag has an MCP parameter", Parity),
        ("MCP answers a refused input as an error and an INCONCLUSIVE verdict as a result, on every verb that refuses input", McpRefusals),
        ("the usage says what each command does, lists every flag it accepts and links the reference", UsageFlags),
        ("status distinguishes live, pending, complete and unknown restore", Status),
        ("status names the command, its folder and the runner behind a session, live or ended", StatusOwner),
        ("MCP reports its runner identity and a newer installed copy", Identity),
        ("version prints the runner, the bundled plugin and the build's commit", Version),
        ("only a launch a person plays or --activate lets the game window activate", Activation),
        ("doctor reads a game folder with no Steam manifest as ok and blocks on a manifest it can't read or with no build id", DoctorBuildId),
        ("doctor blocks on a Missions folder that refuses a new folder, reads a missing one from the folder above, and adds nothing", DoctorMissions),
    };

    static void McpRefusals()
    {
        string[] refused = ["--game-arg -logFile: the runner owns this argument", ""], inconclusive = ["", "INCONCLUSIVE harness: the run hit its 150 s timeout"];
        foreach (string tool in new[] { "run", "queue", "smoke", "selftest" })
        {
            Expect(Mcp.AnswerIsError(tool, verdict: true, 2, refused), $"{tool}: a refused input is an error");
            Expect(!Mcp.AnswerIsError(tool, verdict: true, 2, inconclusive), $"{tool}: an INCONCLUSIVE verdict is a result");
        }
    }

    static void DrivePaths()
    {
        WindowsOnly("Windows interprets /c/ as a folder on the current drive");
        ExpectText(CliArguments.Validate(["prune", "--root", @"/c/runs\archive"]) ?? "",
            $"Ambiguous /c/ prefix: use C:/ for the drive or {Path.GetPathRoot(Environment.CurrentDirectory)!.Replace('\\', '/').TrimEnd('/')}/c/ for the folder on the current drive");
        ExpectContains(CliArguments.Validate(["doctor", "--game-dir", "/d/game"]) ?? "", "D:/");
        ExpectContains(CliArguments.Validate(["run", "a", "--join", "@/e/address"]) ?? "", "@E:/");
        ExpectContains(CliArguments.Validate(["batch", "a", "/f/b"]) ?? "", "F:/");
        ExpectContains(CliArguments.Validate(["smoke", "content:/c/mod.nobp host=x keys=y"]) ?? "", "content:C:/");
        Expect(CliArguments.Validate(["trace", "C:/runs", "--grep", "/c/runs"]) is null, "grep takes literal text");
    }

    static void HudUnits()
    {
        foreach (string verb in new[] { "run", "launch", "queue", "batch" })
        {
            string[] command = verb == "batch" ? [verb, "a", "b"] : [verb, "a"];
            foreach (string units in new[] { "metric", "imperial" })
                Expect(CliArguments.Validate([.. command, "--units", units]) is null, $"{verb} accepts {units}");
            ExpectContains(CliArguments.Validate([.. command, "--units", "feet"]) ?? "", "--units must be imperial or metric");
            if (verb != "batch")
                ExpectContains(string.Join(' ', Mcp.Arguments(verb, new JsonObject { ["path"] = "a", ["units"] = "imperial" })), "--units imperial");
        }
    }

    static void Seeds()
    {
        foreach (string verb in new[] { "run", "launch", "queue", "batch" })
        {
            string[] command = verb == "batch" ? [verb, "a", "b"] : [verb, "a"];
            Expect(CliArguments.Validate([.. command, "--seed", "2147483647"]) is null, $"{verb} accepts a seed");
            Expect(CliArguments.Seed([.. command, "--seed", "7"]) == 7, $"{verb} reads the seed");
            foreach (string bad in new[] { "-1", "1.5", "seven", "2147483648" })
                ExpectContains(CliArguments.Validate([.. command, "--seed", bad]) ?? "", "--seed must be a whole number from 0 to 2147483647");
            if (verb != "batch")
                ExpectContains(string.Join(' ', Mcp.Arguments(verb, new JsonObject { ["path"] = "a", ["seed"] = 7 })), "--seed 7");
        }

        Expect(CliArguments.Seed(["run", "a"]) is null, "no seed without the flag");
        ExpectContains(CliArguments.Validate(["smoke", "a", "--seed", "1"]) ?? "", "unknown or repeated argument '--seed'");
    }

    static void DoctorBuildId()
    {
        string game(string library) => Fixture(Path.Combine("build_id", library, "steamapps", "common", "game"));
        ExpectText(RunnerDiagnostics.BuildIdProbe(game("library")), $"20553317 (3f729f837227); hash file {Path.Combine(game("library"), "build-hash.txt")}");
        ExpectText(RunnerDiagnostics.BuildIdProbe(Fixture(Path.Combine("build_id", "copy", "game"))),
            "unknown (3f729f837227): no Steam manifest, as for a game folder outside a Steam library; runs record the build hash only");
        foreach (string folder in new[] { "no_hash", "empty_hash" })
            ExpectText(RunnerDiagnostics.BuildIdProbe(Fixture(Path.Combine("build_id", "copy", folder))),
                $"unknown ({(folder == "no_hash" ? "unknown" : "")}): no Steam manifest, as for a game folder outside a Steam library; runs record neither build id nor build hash");
        ExpectText(Blocked(game("no_buildid")), "IOException: build id unavailable: unknown (3f729f837227)");
        ExpectContains(Blocked(game("unreadable")), "UnauthorizedAccessException");
    }

    static void DoctorMissions()
    {
        WindowsOnly("the right to add a folder is a Windows access check");
        var root = Directory.CreateTempSubdirectory("no-agentic-doctor-");
        try
        {
            string missing = Path.Combine(root.FullName, "NuclearOption", "Missions");
            var written = root.LastWriteTimeUtc = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            ExpectText(RunnerDiagnostics.AddFolderProbe(root.FullName), "a folder can be added");
            ExpectText(RunnerDiagnostics.AddFolderProbe(missing), $"missing, and a launch can create it in {root.FullName}");
            var access = root.GetAccessControl();
            access.AddAccessRule(new(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateDirectories, AccessControlType.Deny));
            root.SetAccessControl(access);
            foreach (string folder in new[] { root.FullName, missing })
                ExpectContains(Blocked(() => RunnerDiagnostics.AddFolderProbe(folder)), $"IOException: can't add a folder to {root.FullName}: ");
            Expect(Directory.GetLastWriteTimeUtc(root.FullName) == written, "the probe adds nothing, not even for a moment");
        }
        finally { root.Delete(recursive: true); }
    }

    static string Blocked(string install) => Blocked(() => RunnerDiagnostics.BuildIdProbe(install));

    static string Blocked(Func<string> probe)
    {
        try { return $"passed: {probe()}"; }
        catch (Exception e) { return $"{e.GetType().Name}: {e.Message}"; }
    }

    static void Activation()
    {
        foreach (string[] args in new string[][] { ["run", "x"], ["run", "x", "--show"], ["run", "x", "--no-activate"], ["launch", "x"], ["smoke", "x"], ["selftest"], ["queue", "x"] })
            Expect(CliArguments.NoActivate(args), string.Join(' ', args));
        foreach (string[] args in new string[][] { ["run", "x", "--activate"], ["launch", "x", "--activate"], ["launch", "x", "--input"], ["launch", "x", "--stage"] })
            Expect(!CliArguments.NoActivate(args), string.Join(' ', args));
    }

    static void Arguments()
    {
        foreach (string[] args in new string[][] { ["run", "x", "realtime=true"], ["launch", "x", "--typo"], ["stop", "extra"], ["selftest", "--game-dir"], ["smoke", "x", "--show", "--show"], ["doctor", "--game-dir", "--show"] })
            ExpectContains(CliArguments.Validate(args) ?? "", "valid arguments");
        foreach (string[] args in new string[][] { ["run", "x", "--realtime", "--uncapped"], ["launch", "x", "--input"], ["smoke", "x", "--potato"], ["queue", "x", "--realtime", "--headless"], ["run", "x", "--headless"], ["launch", "x", "--headless"], ["doctor", "--game-dir", "x"], ["status"], ["status", "folder"], ["call", "state", "tier=truth"], ["trace", "x", "--kind", "s", "--grep", "fly", "--peer", "host"] })
            Expect(CliArguments.Validate(args) is null, string.Join(' ', args));
        ExpectContains(CliArguments.Validate(["bogus"])!, "unknown command 'bogus'; valid commands: run, ");
        ExpectContains(CliArguments.Validate(["batch"]) ?? "", "a batch needs at least one scenario");
        Expect(CliArguments.Validate(["batch", "x"]) is null, "one scenario runs alone");
        ExpectContains(CliArguments.Validate(["batch", "x", "--headless", "y"]) ?? "", "unknown or repeated argument 'y'");
        Expect(CliArguments.Validate(["batch", "x", "y", "--resolution", "1280x720"]) is null, "batch window size");
        ExpectContains(CliArguments.Validate(["batch", "x", "y", "--steam"]) ?? "", "valid arguments");
        Expect(CliArguments.Validate(["batch", "x", "y", "z", "--speed", "4", "--uncapped", "--headless"]) is null, "batch of three");
        string[] shadowed = ["run", "x", "--game-arg", "--steam-mp", "--game-arg", "--live", "--digest"];
        Expect(!CliArguments.Has(shadowed, "steam-mp") && !CliArguments.Has(shadowed, "live") && CliArguments.Has(shadowed, "digest")
            && CliArguments.IndexOf(shadowed, "digest") == 6, "a --game-arg value is never read as the runner's own flag");
        ExpectText(string.Join(' ', CliArguments.PositionalFirst(["launch", "--stage", "--monitor", "3840x2160", "scene.jsonc", "--sound"])),
            "launch scene.jsonc --stage --monitor 3840x2160 --sound");
        ExpectText(string.Join(' ', CliArguments.PositionalFirst(["launch", "--stage", "scene.jsonc"])), "launch scene.jsonc --stage");
        ExpectText(string.Join(' ', CliArguments.PositionalFirst(["lint", "--list"])), "lint --list");
        ExpectText(string.Join(' ', CliArguments.PositionalFirst(["lint", "--game-dir", "game", "--list"])), "lint --list --game-dir game");
    }

    static void MissingInputFile(string command, string file)
    {
        string full = Fixture(file);
        string relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), full);
        string[] args = command == "batch" ? [command, Fixture("measure_without_record.scenario.jsonc"), relative] : [command, relative];
        ExpectText(CliArguments.InputFileError(args) ?? "", $"File not found: {full}");
    }

    static void EmptyInputFile()
    {
        ExpectContains(CliArguments.InputFileError(["run", ""]) ?? "", "Invalid file path");
    }

    static void UnreadableInputLinks()
    {
        var folder = Directory.CreateTempSubdirectory();
        string link = Path.Combine(folder.FullName, "linked.queue");
        try
        {
            try
            {
                File.CreateSymbolicLink(link, Path.Combine(folder.FullName, "missing.queue"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new SkipException("cannot create a symbolic link: " + e.Message);
            }
            ExpectText(CliArguments.InputFileError(["queue", link]) ?? "", $"File not found: {link}");
            File.Delete(link);
            File.CreateSymbolicLink(link, link);
            Expect(CliArguments.InputFileError(["queue", link]) is not null, "a link cycle is a file error, not a reason to retry reading the queue");
        }
        finally
        {
            File.Delete(link);
            folder.Delete();
        }
    }

    static void UsageFlags()
    {
        ExpectContains(CliArguments.Usage, "https://github.com/baanish/no-agentic-framework/blob/main/docs/REFERENCE.md");
        var synopsis = new Dictionary<string, string>();
        string verb = "";
        foreach (string line in CliArguments.Usage.ReplaceLineEndings("\n").Split("\n\n")[1].Split('\n'))
        {
            if (!line.StartsWith(' '))
            {
                verb = line.Split(' ', ':')[0];
                Expect(Regex.IsMatch(line, @": [a-z].+\.$"), $"usage says what {verb} does: {line}");
            }
            synopsis[verb] = synopsis.GetValueOrDefault(verb, "") + " " + line;
        }
        foreach (var (command, flags) in CliArguments.Flags)
        {
            Expect(synopsis.ContainsKey(command), $"usage has no line for {command}");
            foreach (string flag in flags)
                Expect(Regex.IsMatch(synopsis.GetValueOrDefault(command, ""), $@"--{Regex.Escape(flag)}(?![a-z-])"), $"usage of {command} omits --{flag}");
        }
    }

    static JsonObject Reply(string method) => (JsonObject)typeof(Mcp).GetMethod("Reply", BindingFlags.NonPublic | BindingFlags.Static)!
        .Invoke(null, [$"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"{method}\"}}"] )!;

    static void Parity()
    {
        ExpectText(string.Join(' ', Mcp.Arguments("lint", new JsonObject { ["list"] = true })), "lint --list");
        var tools = Reply("tools/list")["result"]!["tools"]!.AsArray();
        foreach (string verb in new[] { "run", "launch", "smoke", "selftest", "queue" })
        {
            var properties = tools.Single(t => t!["name"]!.GetValue<string>() == verb)!["inputSchema"]!["properties"]!.AsObject();
            foreach (string flag in CliArguments.Flags[verb].Where(f => f != "digest")) Expect(properties.ContainsKey(flag.Replace('-', '_')), $"{verb} missing {flag}");
            var given = new JsonObject { [verb == "smoke" ? "entry" : "path"] = "scenario", ["uncapped"] = true };
            Expect(Mcp.Arguments(verb, given).Contains("--uncapped"), $"{verb} forwards uncapped");
        }
        foreach (string verb in new[] { "doctor", "status" }) Expect(tools.Any(t => t!["name"]!.GetValue<string>() == verb), verb);
        ExpectContains(tools.Single(t => t!["name"]!.GetValue<string>() == "launch")!["description"]!.GetValue<string>(), "input=true or stage=true never idle-quits");
        ExpectText(string.Join(' ', Mcp.Arguments("launch", new JsonObject { ["path"] = "scene", ["stage"] = true })), "launch scene --stage");
        ExpectText(string.Join(' ', Mcp.Arguments("stop", new JsonObject { ["any_folder"] = true })), "stop --any-folder");
        ExpectText(string.Join(' ', Mcp.Arguments("trace", new JsonObject { ["folder"] = "run", ["grep"] = "fly", ["kind"] = "c", ["peer"] = "host" })), "trace run --grep fly --kind c --peer host --limit 1000");
        ExpectText(string.Join(' ', Mcp.Arguments("trace", new JsonObject { ["folder"] = "run", ["kind"] = "e", ["limit"] = 50 })), "trace run --kind e --limit 50");
    }

    static void Status()
    {
        var batch = Path.GetDirectoryName(Fixture(Path.Combine("restored-batch", "batch.json")))!;
        ExpectText(RunnerDiagnostics.Status(batch)["restore_completed"]?.ToJsonString() ?? "null", "true");
        var incomplete = Path.GetDirectoryName(Fixture(Path.Combine("incomplete-batch", "batch.json")))!;
        Expect(RunnerDiagnostics.Status(incomplete)["restore_completed"] is null, "a partial batch summary cannot confirm restoration");
        var marker = new SessionMarker("launch", "folder", "mission", 42);
        var record = JsonNode.Parse("""{"pid":42,"tier":"mirror","input":"on","launch_kind":"launch","launched_by":"steam","args":"-input","game_args":["-force-d3d12"],"games":[{"pid":42,"launched_utc":"2026-12-06T14:30:05Z","exited_utc":null}],"restore":{"prefs_differ":[],"missions_match":true}}""")!.AsObject();
        var live = RunnerDiagnostics.Describe(marker, true, "folder", record);
        ExpectText(live["live"]!.ToJsonString(), "true");
        ExpectText(live["pid"]!.ToJsonString(), "42");
        ExpectText(live["tier"]!.GetValue<string>(), "mirror");
        ExpectText(live["input"]!.GetValue<string>(), "on");
        ExpectText(live["kind"]!.GetValue<string>(), "launch");
        ExpectText(live["launch_args"]!.GetValue<string>(), "-input");
        ExpectText($"{live["launched_by"]!.GetValue<string>()} {live["game_args"]!.ToJsonString()}", "steam [\"-force-d3d12\"]");
        ExpectText(live["games"]!.ToJsonString(), """[{"pid":42,"launched_utc":"2026-12-06T14:30:05Z","exited_utc":null}]""");
        ExpectText(RunnerDiagnostics.Describe(marker, false, "folder", record)["restore_pending"]!.ToJsonString(), "true");
        ExpectText(RunnerDiagnostics.Describe(marker, false, "folder", record)["restore_completed"]!.ToJsonString(), "false");
        ExpectText(RunnerDiagnostics.Describe(null, false, "folder", record)["restore_completed"]!.ToJsonString(), "true");
        record["restore"]!["missions_match"] = false;
        ExpectText(RunnerDiagnostics.Describe(null, false, "folder", record)["restore_completed"]!.ToJsonString(), "false");
        Expect(RunnerDiagnostics.Describe(null, false, null, null)["restore_completed"] is null, "missing evidence is unknown");
        var other = RunnerDiagnostics.Describe(new SessionMarker("launch", "another folder", "mission", 7), true, "folder", record);
        ExpectText($"{other["live"]!.ToJsonString()}|{other["pid"]!.ToJsonString()}|{other["kind"]!.GetValue<string>()}|{other["restore_pending"]!.ToJsonString()}|"
            + $"{other["other_session"]!["run"]!.GetValue<string>()}|{other["other_session"]!["pid"]!.ToJsonString()}|{other["other_session"]!["live"]!.ToJsonString()}",
            "false|42|launch|false|another folder|7|true");
        var same = RunnerDiagnostics.Describe(new SessionMarker("launch", Path.GetFullPath("Folder") + Path.DirectorySeparatorChar, "mission", 7), true, "folder", record);
        ExpectText($"{same["live"]!.ToJsonString()}|{same["pid"]!.ToJsonString()}|{same["other_session"] is null}", "true|7|True");
    }

    static void StatusOwner()
    {
        var queue = Session.ParseMarker(File.ReadAllText(Fixture(Path.Combine("status", "queue.session.json"))))!;
        static string Owner(JsonObject o) => string.Join('|', new[] { "live", "pid", "kind", "command", "command_folder", "session_runner", "restore_pending" }
            .Select(k => o[k]?.ToJsonString() ?? "null"));
        ExpectText(Owner(RunnerDiagnostics.Describe(queue, true, queue.Run, null)),
            """true|4242|"run"|"queue"|"C:\\mod\\.agentic\\queues\\nightly.queue"|"C:\\scratch\\tool\\NoAgenticFramework.Runner.exe"|false""");
        ExpectText(Owner(RunnerDiagnostics.Describe(null, false, queue.Run, null, last: queue)),
            """false|null|null|"queue"|"C:\\mod\\.agentic\\queues\\nightly.queue"|"C:\\scratch\\tool\\NoAgenticFramework.Runner.exe"|false""");
        ExpectText(Owner(RunnerDiagnostics.Describe(null, false, "another folder", null, last: queue)), "false|null|null|null|null|null|false");
        var other = RunnerDiagnostics.Describe(queue, true, "another folder", null)["other_session"]!;
        ExpectText($"{other["live"]}|{other["command"]}|{other["command_folder"]}", @"true|queue|C:\mod\.agentic\queues\nightly.queue");
        var older = Session.ParseMarker(File.ReadAllText(Fixture(Path.Combine("status", "older-runner.session.json"))))!;
        ExpectText(Owner(RunnerDiagnostics.Describe(older, true, older.Run, null)), """true|7|"launch"|null|null|null|false""");
        ExpectText(string.Join(',', Session.BatchGames(Fixture(Path.Combine("status", "batch")))), "4242,4343");
        Expect(!Session.BatchGames(Fixture("status")).Any(), "a batch with no game launched yet lists none");
    }

    static void Identity()
    {
        var identity = RunnerDiagnostics.Identity();
        Expect(identity["sha256"]!.GetValue<string>().Length == 64, "SHA-256 identity");
        var now = new DateTime(2026, 11, 2);
        Expect(RunnerDiagnostics.InstalledNewer("new", now, "old", now.AddDays(-1)), "different newer build");
        Expect(!RunnerDiagnostics.InstalledNewer("same", now, "same", now.AddDays(-1)), "identical build");
        Expect(!RunnerDiagnostics.InstalledNewer("old", now.AddDays(-1), "new", now), "older build");
        ExpectText(Reply("initialize")["result"]!["serverInfo"]!["version"]!.GetValue<string>(), RunnerDiagnostics.Version);
        ExpectContains(Reply("initialize")["result"]!["serverInfo"]!["description"]!.GetValue<string>(), identity["sha256"]!.GetValue<string>());
    }

    static void Version()
    {
        ExpectText(RunnerDiagnostics.VersionLine("0.2.0", "0.2.0", "2264b3799d1be251d3452453cf52d3bd64b8a3e2"),
            "no-agentic 0.2.0, plugin 0.2.0, commit 2264b3799d1be251d3452453cf52d3bd64b8a3e2");
        ExpectText(RunnerDiagnostics.VersionLine("0.2.0", null, null), "no-agentic 0.2.0, plugin missing");
        Expect(RunnerDiagnostics.PluginVersion(Path.Combine(Path.GetTempPath(), "no such plugin.dll")) is null, "a missing plugin reads as missing");
        Expect(CliArguments.Validate(["version"]) is null, "version takes no arguments");
        ExpectContains(CliArguments.Validate(["version", "--x"]) ?? "", "valid arguments for version");
    }
}
