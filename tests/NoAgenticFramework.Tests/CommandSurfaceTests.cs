using System.Reflection;
using System.Text.Json.Nodes;
using NoAgenticFramework.Runner;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

internal static class CommandSurfaceTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("CLI refuses ignored arguments before any launch", Arguments),
        ("every launch CLI flag has an MCP parameter", Parity),
        ("status distinguishes live, pending, complete and unknown restore", Status),
        ("MCP reports its runner identity and a newer installed copy", Identity),
        ("version prints the runner, the bundled plugin and the build's commit", Version),
        ("only a launch a person plays or --activate lets the game window activate", Activation),
    };

    static void Activation()
    {
        foreach (string[] args in new string[][] { ["run", "x"], ["run", "x", "--show"], ["run", "x", "--no-activate"], ["launch", "x"], ["smoke", "x"], ["selftest"], ["sweep", "x"], ["queue", "x"] })
            Expect(CliArguments.NoActivate(args), string.Join(' ', args));
        foreach (string[] args in new string[][] { ["run", "x", "--activate"], ["launch", "x", "--activate"], ["launch", "x", "--input"], ["launch", "x", "--stage"], ["launch", "x", "--computer-use"] })
            Expect(!CliArguments.NoActivate(args), string.Join(' ', args));
    }

    static void Arguments()
    {
        foreach (string[] args in new string[][] { ["run", "x", "realtime=true"], ["launch", "x", "--typo"], ["stop", "extra"], ["selftest", "--game-dir"], ["smoke", "x", "--show", "--show"], ["doctor", "--game-dir", "--show"] })
            ExpectContains(CliArguments.Validate(args) ?? "", "valid arguments");
        foreach (string[] args in new string[][] { ["run", "x", "--realtime", "--uncapped"], ["launch", "x", "--input"], ["sweep", "x", "--potato"], ["queue", "x", "--realtime", "--headless"], ["run", "x", "--headless"], ["launch", "x", "--headless"], ["doctor", "--game-dir", "x"], ["status"], ["status", "folder"], ["call", "state", "tier=truth"], ["trace", "x", "--kind", "s", "--grep", "fly", "--peer", "host"] })
            Expect(CliArguments.Validate(args) is null, string.Join(' ', args));
        ExpectContains(CliArguments.Validate(["bogus"])!, "valid commands");
        foreach (string[] args in new string[][] { ["batch"], ["batch", "x"], ["batch", "x", "--headless", "y"] })
            ExpectContains(CliArguments.Validate(args) ?? "", "a batch needs two or more scenarios");
        ExpectContains(CliArguments.Validate(["batch", "x", "y", "--steam"]) ?? "", "valid arguments");
        Expect(CliArguments.Validate(["batch", "x", "y", "z", "--speed", "4", "--uncapped", "--headless"]) is null, "batch of three");
        string[] shadowed = ["run", "x", "--game-arg", "--steam-mp", "--game-arg", "--live", "--digest"];
        Expect(!CliArguments.Has(shadowed, "steam-mp") && !CliArguments.Has(shadowed, "live") && CliArguments.Has(shadowed, "digest")
            && CliArguments.IndexOf(shadowed, "digest") == 6, "a --game-arg value is never read as the runner's own flag");
        ExpectText(string.Join(' ', CliArguments.PositionalFirst(["launch", "--stage", "--monitor", "3840x2160", "scene.jsonc", "--mute"])),
            "launch scene.jsonc --stage --monitor 3840x2160 --mute");
        ExpectText(string.Join(' ', CliArguments.PositionalFirst(["launch", "--stage", "scene.jsonc"])), "launch scene.jsonc --stage");
        ExpectText(string.Join(' ', CliArguments.PositionalFirst(["lint", "--list"])), "lint --list");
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
            foreach (string flag in CliArguments.Flags[verb]) Expect(properties.ContainsKey(flag.Replace('-', '_')), $"{verb} missing {flag}");
            var given = new JsonObject { [verb == "smoke" ? "entry" : "path"] = "scenario", ["uncapped"] = true };
            Expect(Mcp.Arguments(verb, given).Contains("--uncapped"), $"{verb} forwards uncapped");
        }
        foreach (string verb in new[] { "doctor", "status" }) Expect(tools.Any(t => t!["name"]!.GetValue<string>() == verb), verb);
        ExpectContains(tools.Single(t => t!["name"]!.GetValue<string>() == "launch")!["description"]!.GetValue<string>(), "input=true or stage=true never idle-quits");
        ExpectText(string.Join(' ', Mcp.Arguments("launch", new JsonObject { ["path"] = "scene", ["stage"] = true })), "launch scene --stage");
        ExpectText(string.Join(' ', Mcp.Arguments("trace", new JsonObject { ["folder"] = "run", ["grep"] = "fly", ["kind"] = "c", ["peer"] = "host" })), "trace run --grep fly --kind c --peer host --limit 1000");
        ExpectText(string.Join(' ', Mcp.Arguments("trace", new JsonObject { ["folder"] = "run", ["kind"] = "e", ["limit"] = 50 })), "trace run --kind e --limit 50");
    }

    static void Status()
    {
        var marker = new SessionMarker("launch", "folder", "mission", 42);
        var record = JsonNode.Parse("""{"pid":42,"tier":"mirror","input":"on","launch_kind":"launch","args":"-input","games":[{"pid":42,"launched_utc":"2026-12-06T14:30:05Z","exited_utc":null}],"restore":{"prefs_differ":[],"missions_match":true}}""")!.AsObject();
        var live = RunnerDiagnostics.Describe(marker, true, "folder", record);
        ExpectText(live["live"]!.ToJsonString(), "true");
        ExpectText(live["pid"]!.ToJsonString(), "42");
        ExpectText(live["tier"]!.GetValue<string>(), "mirror");
        ExpectText(live["input"]!.GetValue<string>(), "on");
        ExpectText(live["kind"]!.GetValue<string>(), "launch");
        ExpectText(live["launch_args"]!.GetValue<string>(), "-input");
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
        ExpectText(RunnerDiagnostics.Identity()["commit"]?.GetValue<string>() ?? "", RunnerDiagnostics.Commit ?? "");
        Expect(RunnerDiagnostics.PluginVersion(Path.Combine(Path.GetTempPath(), "no such plugin.dll")) is null, "a missing plugin reads as missing");
        Expect(CliArguments.Validate(["version"]) is null, "version takes no arguments");
        ExpectContains(CliArguments.Validate(["version", "--x"]) ?? "", "valid arguments for version");
    }
}
