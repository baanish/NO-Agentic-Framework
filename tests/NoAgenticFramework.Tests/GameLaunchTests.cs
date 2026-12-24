using System.Text.Json.Nodes;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>How the game is started: through Steam with <c>--steam</c>, and with <c>--game-arg</c> arguments after the runner's own.</summary>
internal static class GameLaunchTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("a Steam launch hands steam.exe the game's arguments unchanged after -applaunch and the app id", SteamArguments),
        ("a direct and a Steam launch pass each argument whole, one with a space and a trailing backslash included", StartInfoArguments),
        ("a batch member refuses a scenario changed from clean to live before writing anything", BatchChangedToLive),
        ("a batch above the PC's game limit is refused, 2 when the limit is unset, and a limit that is no whole number above 0 is refused", BatchLimit),
        ("the launch flag for hiding the join notice goes only to the opted-in offline game", HideJoinNotice),
        ("each throttle setting a scenario names becomes its flag with 1 or 0, and one it leaves out adds nothing", ThrottleSettings),
        ("a Steam launch's game is the one whose command line names the run's log, whether the player's own starts before or after it", SteamGame),
        ("a Steam launch that finds no game of its own ends harness: after the bounded wait, and leaves the player's or an unreadable one alone", NoSteamGame),
        ("a running process's command line is read whole, and an exited one's is null", ReadsCommandLine),
        ("a run's end waits until Steam's RunningAppID stops naming the game, for at most 10 s", SteamCleared),
        ("launches select Raw Input unless the caller keeps the saved setting or names an input source", InputSource),
        ("--game-arg refuses an argument the runner sets, in any case", GameArgRefusals),
        ("--game-arg refuses the game's mission writers before launch", MissionWriters),
        ("--game-arg repeats, on smoke, selftest and batch too, and reaches each batch member; it may carry a --doorstop- value to its refusal; --steam is run's and launch's", CliFlags),
        ("MCP passes steam and each game_arg item to the CLI", McpFlags),
        ("status reports how the game was started and its extra arguments", Status),
        ("the session rule refuses session 0, where ssh shells run, naming the desktop session to run from, and passes any other session id", DesktopSession),
        ("the command-line start waits for the main menu's last startup step as well as the awaited keys, and goes on after the timeout", StartWaitsForMenu),
        ("the command-line start waits for the startup load to end when a temporary game inside it has already set a game state", StartWaitsForStartupLoad),
    };

    static void StartWaitsForMenu()
    {
        Expect(!StartRules.StartGoesOn(menuStarted: false, startupLoaded: true, missingKeys: 0, heldS: 2), "every key listed while the menu is still starting up holds the start");
        Expect(StartRules.StartGoesOn(menuStarted: true, startupLoaded: true, missingKeys: 0, heldS: 2), "the menu started up and every key is listed");
        Expect(!StartRules.StartGoesOn(menuStarted: true, startupLoaded: true, missingKeys: 1, heldS: 2), "a key still missing holds the start");
        Expect(StartRules.StartGoesOn(menuStarted: false, startupLoaded: false, missingKeys: 1, heldS: Protocol.AwaitKeysTimeoutS + 0.1), "the timeout releases the start");
    }

    static void StartWaitsForStartupLoad() =>
        Expect(!StartRules.StartGoesOn(menuStarted: true, startupLoaded: false, missingKeys: 0, heldS: 2), "a game state set before the startup load has ended holds the start");

    static void BatchLimit()
    {
        Expect(BatchRun.LimitRefusal(2, null) is null && BatchRun.LimitRefusal(2, " ") is null, "two games pass with the limit unset");
        ExpectText(BatchRun.LimitRefusal(3, null)!, "a batch of 3 games is above this PC's limit of 2 (NO_AGENTIC_BATCH_MAX is unset); run at most 2 at once, or set NO_AGENTIC_BATCH_MAX to the number of games this PC keeps up with");
        Expect(BatchRun.LimitRefusal(4, "4") is null, "a set limit allows that many");
        ExpectText(BatchRun.LimitRefusal(5, "4")!, "a batch of 5 games is above this PC's limit of 4 (NO_AGENTIC_BATCH_MAX=4); run at most 4 at once, or set NO_AGENTIC_BATCH_MAX to the number of games this PC keeps up with");
        foreach (string bad in new[] { "0", "-1", "two", "2.5", "+3" })
            ExpectText(BatchRun.LimitRefusal(1, bad) ?? "", $"NO_AGENTIC_BATCH_MAX={bad} is not a whole number of games above 0");
    }

    static void BatchChangedToLive()
    {
        Scenario Read(string tier) => ScenarioFile.Parse($$"""
            { "mission": "airborne", "mods": "{{tier}}", "steps": [ { "check": { "path": "own.alive", "eq": true } } ] }
            """, Templates, "member", Templates);
        Expect(BatchRun.Refusal(Read("clean"), headless: false) is null, "the parent accepts the clean scenario");

        var batch = Directory.CreateTempSubdirectory();
        string? previous = Environment.GetEnvironmentVariable(BatchRun.DirVariable);
        try
        {
            Environment.SetEnvironmentVariable(BatchRun.DirVariable, batch.FullName);
            var verdict = Runner.Program.Execute(Read("live"), new RunOptions(batch.FullName, Show: false));
            ExpectText(verdict.Reason, "setup: member can't run in a batch: it runs in live, which writes the install every member shares");
            Expect(verdict.ExitCode == 2, "the member is inconclusive");
            Expect(!batch.EnumerateFileSystemInfos().Any(), "the member wrote to the batch folder");
        }
        finally
        {
            Environment.SetEnvironmentVariable(BatchRun.DirVariable, previous);
            batch.Delete(recursive: true);
        }
    }

    static void HideJoinNotice()
    {
        Expect(Game.SessionNetArgs(false, null, "airborne", hideJoinNotice: true).Contains(Protocol.HideJoinNoticeFlag), "the offline game gets the requested flag");
        Expect(!Game.SessionNetArgs(false, null, "airborne").Contains(Protocol.HideJoinNoticeFlag), "the default omits the flag");
        Expect(!Game.SessionNetArgs(true, null, "airborne", hideJoinNotice: true).Contains(Protocol.HideJoinNoticeFlag), "a multiplayer host never gets the flag");
        Expect(!Game.SessionNetArgs(false, "192.0.2.10:7777", "", hideJoinNotice: true).Contains(Protocol.HideJoinNoticeFlag), "a multiplayer client never gets the flag");
    }

    static void ThrottleSettings()
    {
        Expect(Game.ThrottleArgs(null, null).Length == 0, "no setting named, no flag");
        ExpectText(string.Join(' ', Game.ThrottleArgs(true, null)), $"{Protocol.ThrottleRelativeFlag} 1");
        ExpectText(string.Join(' ', Game.ThrottleArgs(false, false)), $"{Protocol.ThrottleRelativeFlag} 0 {Protocol.ThrottleNegativeFlag} 0");
        ExpectText(string.Join(' ', Game.ThrottleArgs(null, true)), $"{Protocol.ThrottleNegativeFlag} 1");
    }

    static void DesktopSession()
    {
        ExpectText(Game.DesktopSessionProblem(0)!, "the runner is in Windows session 0, where services and ssh shells run. It has no desktop for the game's window, so the game would stall at startup with \"DX11 could not switch resolution\" in player.log. Run it from the signed-in user's desktop session: a terminal on the desktop, or a scheduled task that runs as that user with an interactive logon (docs/REFERENCE.md, \"How the game is started\", has the commands)");
        Expect(Game.DesktopSessionProblem(1) is null && Game.DesktopSessionProblem(2) is null, "a session other than 0 passes the rule");
    }

    static void SteamArguments() =>
        ExpectText(string.Join('|', Game.SteamArguments(["--doorstop-enabled", "true", "--doorstop-target-assembly", @"C:\r un\Preloader.dll", "-agentic", @"C:\r un", "-force-d3d12"])),
            @"-applaunch|2168680|--doorstop-enabled|true|--doorstop-target-assembly|C:\r un\Preloader.dll|-agentic|C:\r un|-force-d3d12");

    static void StartInfoArguments()
    {
        string[] args = ["-agentic", @"C:\r un", @"C:\some dir\", "-force-d3d12", "Very High", ""];
        var direct = Game.StartInfo(@"C:\game", args, steamExe: null);
        ExpectText(string.Join('|', direct.ArgumentList), string.Join('|', args));
        ExpectText(direct.Arguments, "");
        var steam = Game.StartInfo(@"C:\game", args, @"C:\Steam\steam.exe");
        ExpectText(string.Join('|', steam.ArgumentList), "-applaunch|2168680|" + string.Join('|', args));
        ExpectText(steam.Arguments, "");
    }

    const string SteamLog = @"C:\runs\one\player.log";
    static readonly string[] SteamArgs = ["-agentic", @"C:\runs\one", "-logFile", SteamLog, "-nosound"];

    static string? GameLine(int pid) => pid switch
    {
        1 => $@"""C:\Nuclear Option\NuclearOption.exe"" -agentic C:\runs\one -logFile {SteamLog}",
        2 => @"""C:\Nuclear Option\NuclearOption.exe"" -logFile C:\runs\two\player.log",
        _ => null,
    };

    static void SteamGame()
    {
        void Finds(string when, params int[][] polls)
        {
            var lists = new Queue<int[]>(polls);
            int pid = Game.SteamGamePid(SteamArgs, () => lists.Dequeue(), GameLine, _ => { });
            Expect(pid == 1 && lists.Count == 0, $"{when}: took PID {pid} with {lists.Count} polls left");
        }

        Finds("alone", [], [1]);
        Finds("the player's game first", [], [2], [2, 1]);
        Finds("the player's game second, but listed first", [], [2, 1]);
        Finds("an unreadable game first", [], [3], [3, 1]);
    }

    static void NoSteamGame()
    {
        string Refused(params int[] games)
        {
            int slept = 0;
            try
            {
                return "took PID " + Game.SteamGamePid(SteamArgs, () => games, GameLine, _ => slept++);
            }
            catch (HarnessException e)
            {
                ExpectText(slept.ToString(), "240");
                return e.Message;
            }
        }

        ExpectContains(Refused(), "--steam: no new NuclearOption process appeared within 60 s of steam.exe -applaunch 2168680");
        ExpectContains(Refused(), "A \"Game already running\" dialog means it still counts an earlier game as running: close the dialog");
        ExpectContains(Refused(2), "Another Nuclear Option runs and was left alone: PID 2, which this run did not start.");
        ExpectContains(Refused(2), "refuses a second with a \"Game already running\" dialog: close that game and any Steam dialog, then run again");
        ExpectContains(Refused(3), "Another Nuclear Option runs and was left alone: PID 3, whose command line can't be read.");
    }

    static void ReadsCommandLine()
    {
        WindowsOnly("a process's command line is read through ntdll");
        string log = Path.Combine(Path.GetTempPath(), "with a space", new string('x', 300), "player.log");
        using var game = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/d", "/c", "ping -n 30 127.0.0.1 >nul & rem", log]) { CreateNoWindow = true })!;
        try
        {
            ExpectContains(Game.CommandLine(game.Id) ?? "", log);
        }
        finally
        {
            game.Kill(entireProcessTree: true);
            game.WaitForExit();
        }

        Expect(Game.CommandLine(game.Id) is null, "an exited process has none");
    }

    static void SteamCleared()
    {
        var reads = new Queue<object?>([2168680, 2168680, 0]);
        int slept = 0;
        Expect(Game.WaitSteamCleared(() => reads.Dequeue(), _ => slept++), "cleared once Steam names no game");
        ExpectText(slept.ToString(), "2");

        slept = 0;
        Expect(Game.WaitSteamCleared(() => null, _ => slept++) && Game.WaitSteamCleared(() => 1001, _ => slept++), "no Steam, or another game, needs no wait");
        ExpectText(slept.ToString(), "0");

        Expect(!Game.WaitSteamCleared(() => 2168680, _ => slept++), "still named when the wait runs out");
        ExpectText(slept.ToString(), "40");
    }

    static void InputSource()
    {
        ExpectText(string.Join(' ', Game.LaunchArgs([], false)), "-rawinput");
        ExpectText(string.Join(' ', Game.LaunchArgs(["-force-d3d12"], false)), "-rawinput -force-d3d12");
        ExpectText(string.Join(' ', Game.LaunchArgs(["-force-d3d12"], true)), "-force-d3d12");
        foreach (var source in new[] { "-rawinput", "-directinput" })
            ExpectText(string.Join(' ', Game.LaunchArgs([source], false)), source);
        ExpectText(string.Join(' ', BatchRun.MemberFlags(["batch", "a", "b", "--no-rawinput"])), "--no-rawinput");
        ExpectText(string.Join(' ', Mcp.Arguments("run", new JsonObject { ["path"] = "scene", ["no_rawinput"] = true })), "run scene --no-rawinput --digest");
    }

    static void MissionWriters()
    {
        var args = CliArguments.GameArgs(["run", "scene", "--game-arg", "-upgradeMission", "--game-arg", "input.json", "--game-arg", "output.json"]);
        ExpectContains(args.Select(Game.GameArgError).OfType<string>().FirstOrDefault() ?? "", "--game-arg -upgradeMission:");
        ExpectContains(Game.GameArgError("-CreateTestMission") ?? "", "--game-arg -CreateTestMission:");
    }

    static void GameArgRefusals()
    {
        Expect(Game.GameArgError("-force-d3d12") is null, "-force-d3d12 goes through");
        Expect(Game.GameArgError("Very High") is null, "a value goes through");
        foreach (string owned in new[] { "-logfile", "-crash-report-folder", "-LimitFrameRate", "-socket", "-agenticTruth", "--doorstop-enabled", "--Doorstop-target-assembly", "-screen-width", "-joinlobby", "-SteamServerInit" })
        {
            ExpectContains(Game.GameArgError(owned) ?? "", $"--game-arg {owned}: the runner owns this argument");
        }

        Expect(Game.GameArgError("-a\"b") is null, "an argument holding a double quote goes through");
    }

    static void CliFlags()
    {
        Expect(CliArguments.Validate(["run", "x", "--steam", "--game-arg", "-force-d3d12", "--game-arg", "--doorstop-enabled"]) is null, "repeated --game-arg");
        Expect(CliArguments.Validate(["launch", "x", "--steam"]) is null, "launch --steam");
        Expect(CliArguments.Validate(["smoke", "x", "--game-arg", "-rawinput", "--game-arg", "-a"]) is null, "smoke --game-arg");
        Expect(CliArguments.Validate(["selftest", "--game-arg", "-rawinput", "--game-arg", "-a"]) is null, "selftest --game-arg");
        Expect(CliArguments.Validate(["batch", "a", "b", "--game-arg", "-rawinput", "--game-arg", "-a"]) is null, "batch --game-arg");
        ExpectText(string.Join(' ', BatchRun.MemberFlags(["batch", "a", "b", "--uncapped", "--game-arg", "-rawinput", "--game-arg", "-a"])), "--uncapped --game-arg -rawinput --game-arg -a");
        ExpectContains(CliArguments.Validate(["smoke", "x", "--steam"]) ?? "", "unknown or repeated argument '--steam'");
        ExpectContains(CliArguments.Validate(["run", "x", "--steam", "--steam"]) ?? "", "unknown or repeated argument '--steam'");
        ExpectContains(CliArguments.Validate(["run", "x", "--game-arg"]) ?? "", "--game-arg needs a value");
        ExpectText(string.Join(' ', CliArguments.GameArgs(["run", "x", "--game-arg", "-force-d3d12", "--steam", "--game-arg", "-a"])), "-force-d3d12 -a");
        ExpectText(string.Join(' ', CliArguments.PositionalFirst(["launch", "--game-arg", "-force-d3d12", "scene.jsonc"])), "launch scene.jsonc --game-arg -force-d3d12");
    }

    static void McpFlags()
    {
        ExpectText(string.Join(' ', Mcp.Arguments("run", new JsonObject { ["path"] = "scene", ["steam"] = true, ["game_arg"] = new JsonArray("-force-d3d12", "-a") })),
            "run scene --steam --game-arg -force-d3d12 --game-arg -a --digest");
        ExpectText(string.Join(' ', Mcp.Arguments("smoke", new JsonObject { ["entry"] = "build", ["game_arg"] = new JsonArray("-rawinput") })), "smoke build --game-arg -rawinput --digest");
        ExpectText(string.Join(' ', Mcp.Arguments("selftest", new JsonObject { ["game_arg"] = new JsonArray("-rawinput") })), "selftest --game-arg -rawinput --digest");
    }

    static void Status()
    {
        var record = JsonNode.Parse("""{"launched_by":"steam","game_args":["-force-d3d12"]}""")!.AsObject();
        var status = RunnerDiagnostics.Describe(null, false, "folder", record);
        ExpectText($"{status["launched_by"]!.GetValue<string>()} {status["game_args"]!.ToJsonString()}", $"{LaunchedBy.Steam} [\"-force-d3d12\"]");
    }
}
