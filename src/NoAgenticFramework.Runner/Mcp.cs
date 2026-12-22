using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// <c>no-agentic mcp</c> (decision 14): the CLI as an MCP server over stdio, newline-delimited JSON-RPC 2.0. Each tool runs
/// its verb as a child no-agentic process and returns what that prints, so the server is never a second implementation of a
/// command. A client cuts a slow tool call off (Codex at 60 s by default; Claude Code after about 28 h), so a call waits at
/// most <see cref="WaitS"/> for its child, and <c>result</c> answers for an <see cref="Outlasting"/> verb still running.
/// </summary>
internal static class Mcp
{
    const int WaitS = 40;

    static readonly string Cwd = Directory.GetCurrentDirectory();
    static readonly string RunsDir = Path.Combine(Cwd, ".agentic", "runs");
    static readonly object Gate = new();
    static Job? pending;
    static long jobSequence;
    static readonly List<Job> liveJobs = new();

    /// <summary>
    /// Set in a child's environment, so the child writes its console text as UTF-8 (<see cref="Program"/>): its own console,
    /// hidden by CreateNoWindow, would otherwise write in the OEM code page, which has no Cyrillic or CJK.
    /// </summary>
    internal const string ChildEnv = "NO_AGENTIC_MCP";

    /// <summary>The trace tool's line limit when the call gives none, since its whole answer is held in memory and handed to the agent.</summary>
    internal const int TraceLimit = 1000;

    /// <summary>The verbs that may outlast a tool call, and so answer through <c>result</c>.</summary>
    static readonly string[] Outlasting = { "run", "smoke", "selftest", "sweep", "queue", "launch", "stop" };

    /// <summary>The verbs that run one game after another, releasing the session lock between runs.</summary>
    static readonly string[] Sequences = { "sweep", "queue" };

    /// <summary>A tool: its verb, what it tells an agent, its parameters, the required ones, and whether its exit code is a verdict rather than a refusal.</summary>
    sealed record Tool(string Name, string Description, string[] Args, string[] Required, bool Verdict = false);

    static readonly Dictionary<string, (string Type, string Description)> Params = new()
    {
        ["path"] = ("string", $"A scenario file (<check>.scenario.jsonc), a queue file (<file>.queue) for lint or queue, or a sweep file (<name>.sweep.jsonc) for sweep. Absolute or relative to {Cwd}."),
        ["presentmon"] = ("string", "PresentMon's executable, which records each run's frames from outside the game for the report's PresentMon columns (mean, p95, 1% low FPS, GPU busy)."),
        ["list"] = ("boolean", "Print every step kind, argument, condition, sample path and event a scenario may use, instead of linting a file."),
        ["entry"] = ("string", $"A mod's build folder (absolute or relative to {Cwd}), or installed:<id> for a plugin already in the game's BepInEx/plugins."),
        ["live"] = ("boolean", "Smoke installed:<id> in the live tier: the player's real install with the framework added for the run and restored after. Without it, a copy of the install."),
        ["any_folder"] = ("boolean", "End the live session even when it was started in another folder, as another agent's is on a shared PC. Without it stop refuses such a session and names it."),
        ["folder"] = ("string", $"A run folder, such as {Path.Combine(RunsDir, "<stamp>-<scenario>")}."),
        ["grep"] = ("string", "Only the trace lines that contain this text, matched as written (case-sensitive, no patterns)."),
        ["kind"] = ("string", $"Only the trace records of this kind: {RecordKinds.Header} header, {RecordKinds.Sample} sample, {RecordKinds.Event} event, {RecordKinds.Command} command, {RecordKinds.Log} log line, {RecordKinds.Truth} truth."),
        ["peer"] = ("string", "In a group's run folder, the peer whose trace to read, as the scenario names it."),
        ["limit"] = ("integer", $"The most trace lines to return, {TraceLimit} when not given; the answer says so when more matched."),
        ["command"] = ("string", $"The command: {string.Join(", ", Session.CallCommands)}."),
        ["args"] = ("object", "The command's arguments as key: value pairs (strings, numbers or true/false): the keys of the scenario step of that name, "
            + "where there is one; config reads a setting without value and checks one with dry_run=true."),
        ["game_dir"] = ("string", "The Nuclear Option install folder, when the Steam lookup fails."),
        ["show"] = ("boolean", "Keep the game window restored instead of minimizing it."),
        ["resolution"] = ("string", "Request a borderless window of <w>x<h>, such as 2560x1440, instead of 1280x720. Unity can clamp sizes that exceed the monitor."),
        ["monitor"] = ("string", "The monitor the game window opens on: <w>x<h>, the one monitor of that size and orientation (such as 2560x1440), or primary. "
            + "The window is borderless at that monitor's size unless resolution names another, and stays shown there with focus handed back, as show does."),
        ["input"] = ("boolean", "Leave physical input on, so a person can take over the game window."),
        ["mute"] = ("boolean", "Keep the game's sound off, the default in every run and session."),
        ["sound"] = ("boolean", "Leave the game's sound on, for a person listening; every run and session is silent without it."),
        ["stage"] = ("boolean", "Run every scenario step with input locked, then freeze at 0x and hand the person the game's free camera. A failed step ends the session."),
        ["steam_mp"] = ("boolean", "Host the scenario's mission as a Steam game instead of offline single player, and allow Steam or UDP multiplayer; "
            + "another PC joins with -autoConnect <host SteamID64> from a different Steam account (the same account disconnects the player). "
            + "It has no password: any account that knows the host's SteamID64 can join while it runs. Refused with peers."),
        ["join"] = ("string", "Run the scenario as a client of a host on another PC (that PC's run with steam_mp): a SteamID64, or <address>:<port> for UDP, with no password; or @<file>, "
            + "which the game waits at its menu for, writing <file>.menu once ready to join (a relative path is taken from this MCP server's current directory, so give a full one); "
            + "a password goes only in that file's body, after the target and a space. Refused with peers and steam_mp."),
        ["steam"] = ("boolean", "Start the game through Steam (steam.exe -applaunch) instead of directly, so Steam's overlay and its FPS counter come up and the player's "
            + "Steam launch options apply; the run is otherwise the same offline one. Not steam_mp, which changes how the mission is hosted. Refused with peers. "
            + "Compare frame times only between runs started the same way."),
        ["receipt"] = ("boolean", "Return a short report in place of the summary table: counts by verdict, restore status, any stop reason, the first failure with its actual value, and paths to the evidence. Progress goes to output.log in the queue's folder."),
        ["stop_if_running"] = ("string", "Process names, comma separated, such as a game started outside Steam: the queue stops before its next run while any of them runs."),
        ["rerun"] = ("boolean", "Start the queue from its first line instead of resuming saved progress."),
        ["stop_on_failure"] = ("boolean", "End the queue after the first new FAIL or INCONCLUSIVE, including a refused line."),
        ["no_rawinput"] = ("boolean", "Keep the saved input source instead of adding -rawinput to avoid slow DirectInput startup."),
        ["game_arg"] = ("array", "Extra arguments for the game's command line, one per item, after the runner's own, such as [\"-force-d3d12\"]. "
            + "An argument the runner sets itself (the mission, network, window, frame cap and log flags, -agentic and --doorstop- ones) is refused."),
        ["computer_use"] = ("boolean", "A session for Codex's computer use to drive a UI no command reaches: input on, a 1920x1080 window kept in front, "
            + "and the always_allowed_app_ids entries and Codex prompt printed."),
        ["save_mission"] = ("string", "Also write the scenario's mission as Missions/<title>/ in the game's mission list, for the player to play, with its aircraft, vehicle "
            + "and ship spawns as mission units timed by the mission's own objectives (fly, act, ai, config and missile spawns stay out). Refused when the folder exists; never removed."),
        ["speed"] = ("number", $"Sim speed for the run, {CommandArgs.SpeedRange}. Without it a run plays at 4x after its first wait (1x for fly mode=ai, held acts and groups), and a scenario's \"speed\" field applies; this overrides both."),
        ["realtime"] = ("boolean", "Play the run at 1x, the same as speed=1: for final checks, debugging, and breakup distributions."),
        ["uncapped"] = ("boolean", "Launch with -limitframerate 1000 for frame-cost measurements."),
        ["potato"] = ("boolean", "Cut the game's graphics for a PC with a weak GPU, in that game only (no shadows, extra lights, MSAA, post processing or grass, half render scale, "
            + "lowest LOD and detail). Flight, AI and check values other than frame times are unchanged; frame times and pictures compare only with other potato runs. Never for a run whose picture a person judges. Refused with stage."),
        ["units"] = ("string", "HUD units for this run: imperial or metric. Omit to use the game's saved setting. Samples stay in SI."),
        ["seed"] = ("integer", "Pin the game's random stream to this seed at each mission start and run one physics step a frame, the frame cap setting sim speed, "
            + "so two runs of one seed repeat each other until the first command that changes the sim or another known split. Offline single player only; refused with uncapped and with perf or slices steps."),
        ["headless"] = ("boolean", "Potato graphics with no scene drawn: every camera culls everything, for the lightest load a check can run at. Screenshot and video are refused; frame times compare only with other headless runs. Refused with stage."),
        ["activate"] = ("boolean", "Turn off the plugin's refusal of the game window's activations, for a session a person plays or watches: the game may take the foreground at launch, and the runner "
            + "hands it back as usual. Without it the game's own foreground request leaves the person's window in front. input, stage and computer_use on launch imply it."),
        ["no_activate"] = ("boolean", "The default, spelled out: refuse every activation of the game window but a click in it, for the whole run."),
        ["digest"] = ("boolean", "Return the compact verdict digest. MCP verdict tools always return it."),
        ["allow_apps"] =("string", "With computer_use, more executables or app ids Codex may use besides NuclearOption.exe, comma-separated, for a mod's own window."),
    };

    static readonly string Still = "It takes longer than a tool call may last, so it answers that it is still running, and result returns its output once it ends.";

    static readonly Tool[] Tools =
    {
        new("lint", "Checks a <check>.scenario.jsonc and its mission without starting the game: OK with the step count, or every error with the valid "
            + "choices (exit 2). A <file>.queue checks each line's path, run flags and scenario and reports errors with queue line numbers. "
            + "For a queue lint that outlasts its call, the reply says whether to get its output with result. "
            + "With join, checks a single scenario as a joined client. With list=true, prints every name a scenario may use instead.",
            ["path", "list", "game_dir", "save_mission", "steam_mp", "join"], []),
        new("run", "Runs a scenario on the real game for a verdict: PASS (exit 0), FAIL (1) or INCONCLUSIVE (2), or MEASURED (0) for a measurement. It "
            + "lints, launches Nuclear Option minimized with physical input locked, runs the steps on sim time at 4x by default (realtime=true for 1x, in a final check), restores the PC and returns the digest: the "
            + $"verdict line, every step that did not pass with the values that decided it, and the run folder under {RunsDir}, whose story.md tells the "
            + $"whole run. INCONCLUSIVE setup: means fix the scenario; harness: means the framework or the PC. A run takes one to five minutes. {Still}",
            ["path", "game_dir", "show", "resolution", "monitor", "save_mission", "steam_mp", "speed", "realtime", "uncapped", "steam", "no_rawinput", "game_arg", "join", "activate", "no_activate", "sound", "potato", "headless", "units", "seed", "digest"], ["path"], Verdict: true),
        new("smoke", "Smoke-tests a mod with no scenario: loads it with the installed mod stack, holds 3,000 m for 60 s and checks its log for errors; "
            + $"returns the digest, the run folder under {RunsDir}. Takes about 90 s. {Still}", ["entry", "live", "game_dir", "show", "resolution", "monitor", "uncapped", "no_rawinput", "game_arg", "potato", "digest"], ["entry"], Verdict: true),
        new("selftest", "Runs the framework's six self-test scenarios on the real game (six launches, about six minutes) and prints each one's expected and "
            + $"actual exit code, exit 0 when all match: use it when verdicts look wrong or after a game update. {Still}", ["game_dir", "show", "resolution", "monitor", "uncapped", "no_rawinput", "game_arg", "potato", "digest"], [], Verdict: true),
        new("sweep", "Measures what each mod in a <name>.sweep.jsonc costs in frame time: runs its scenario (the war template unless it names another) once a condition, "
            + "with a baseline between every few, each mod with its dependencies in clean or mirror, and writes report.md under .agentic/sweeps/: each mod's average and 5% low FPS "
            + $"change over its dependency set against the interpolated baseline, with the noise band, then each condition's scenario records. A sweep is one run per condition, two to five minutes each. "
            + $"To end it before its next run, put a file named {Sweep.StopFile} in the newest folder under .agentic/sweeps/. {Still}",
            ["path", "game_dir", "monitor", "presentmon", "no_rawinput", "game_arg", "potato"], ["path"]),
        new("queue", "Runs the scenarios a queue file lists, one path a line relative to the file (blank lines and lines starting with # skipped), one ordinary run after another, "
            + "each line optionally followed by its own run flags (--speed, --realtime, --uncapped, --steam, --no-rawinput, --game-arg, --activate, --no-activate, --sound, --potato, --headless), "
            + "which replace the queue's of the same kind for that run; a path holding spaces goes in double quotes. "
            + "reading the file again before each run, so a line appended while the queue runs is run too. .agentic/queues/<file name>/ keeps each line's run folder and verdict "
            + $"in {RunQueue.StateFile}, so a queue started again skips the lines already run, and {RunQueue.SummaryFile} with each run's line, run folder, verdict and duration. "
            + $"To end it before its next run, put a file named {RunQueue.StopFile} in that folder. Before each run it also stops when a Nuclear Option runs, "
            + $"when Steam reports a running game, or when a process named in stop_if_running runs, with the reason in {RunQueue.SummaryFile}; started again, it resumes at that line. Exit 0 when every run passed or measured, 1 on a FAIL, 2 on an INCONCLUSIVE, a stop, or a start that ran nothing because every line had already run. {Still}",
            ["path", "game_dir", "show", "resolution", "monitor", "speed", "realtime", "uncapped", "steam", "no_rawinput", "game_arg", "activate", "no_activate", "sound", "potato", "headless", "units", "seed", "stop_if_running", "stop_on_failure", "rerun", "digest", "receipt"], ["path"], Verdict: true),
        new("digest", "Prints a finished run's digest from its folder: the verdict line, the speed the run played at, every step that did not pass with the values that decided it, the "
            + "steps never run. A launch session's folder has none; read its story.md.", ["folder"], ["folder"], Verdict: true),
        new("launch", "Boots a scenario's mission on the real game and leaves it running for call, ignoring the scenario's steps (a draft with none "
            + "launches). Prints {\"pid\", \"port\", \"run\"} once the mission is ready, usually within 30 s; when it takes longer, result returns that line. "
            + "While the session is live, run, smoke and launch refuse. End it with stop; a session with no call for 600 s quits by itself, computer_use=true included, and the next "
            + "run, smoke, selftest, launch, call or stop restores the PC. input=true or stage=true never idle-quits. stage=true runs the steps first and hands over only if every step passes.", ["path", "game_dir", "show", "resolution", "monitor", "input", "stage", "mute", "sound", "computer_use", "allow_apps", "save_mission", "steam_mp", "uncapped", "steam", "no_rawinput", "game_arg", "activate", "potato", "headless", "units", "seed"], ["path"]),
        new("trace", "Prints the lines of a run's trace (trace.jsonl, or the trace.jsonl.gz a finished run leaves) that contain grep and are records of "
            + "kind, one JSON object per line; give at least one, since a whole trace runs to hundreds of megabytes. A group's run takes peer.", ["folder", "grep", "kind", "peer", "limit"], ["folder"]),
        new("doctor", "Tests the session lock, PlayerPrefs export, game and BepInEx files, Missions write access, Steam and game build id without launching. Each probe reports ok or blocked with its path and error; exit 0 all ok, 2 otherwise.", ["game_dir"], []),
        new("status", "Reads session state without recovery, from any install on this PC: live, PID, run folder, the command that started it (run, launch, sweep, queue, batch, smoke or selftest) with its sweep, queue or batch folder and the runner that started it, tier, launch kind, input, launch arguments, how the game was started (direct or steam) with any extra game arguments, and restore completion. Includes the MCP server's runner version, SHA-256 and newer-installed-copy notice. With no folder, the open session's run, else the run whose session ended last, else the newest run under the current directory. Optional folder selects a finished run.", ["folder"], []),
        new("call", "Sends one command to the live launch session and returns the game's JSON reply: exit 0 ok, 1 refused by the game (refused says "
            + "why), 2 not delivered. state returns the latest sample (own, contacts, threats, fly), the quickest way to learn the paths a check reads, "
            + "and state args={tier: truth} adds the truth block beside it; "
            + "spawn args={kind: missile, type: AAM2, faction: Boscali, back_m: 3000, left_m: 1500, speed_mps: 450, name: m1} puts a missile behind the "
            + "player; ui args={filter: <part of a name>} finds a mod's UI element names.", ["command", "args"], ["command"]),
        new("stop", "For run or batch, asks the runner to stop all active games as INCONCLUSIVE owner: and waits up to 120 s for restore. "
            + "While this server runs a queue or sweep, use no-agentic stop in another shell to interrupt the current run. "
            + "For a launch, quits the game if still running, restores PlayerPrefs, the mission folder and in the live tier the install, and "
            + "writes the launch session's story.md (every call in time order, no verdict) in its run folder. Exit 0 if the session ends or there is nothing to stop. "
            + $"Refuses a live session started in a folder other than {Cwd}, where this server's own launches start, unless any_folder is true. "
            + "A refusal to stop or a restore left for retry exits nonzero.", ["any_folder"], []),
        new("result", $"Returns the output of the latest run, smoke, selftest, sweep, queue, launch or stop, or a queue lint that outlasted its call. "
            + $"Waits up to {WaitS} s. If the command is still running, call result again.", [], []),
    };

    static readonly string Instructions = "no-agentic playtests Nuclear Option mods: it launches the game into a mission, runs a <check>.scenario.jsonc "
        + "against it on sim time and returns PASS, FAIL or INCONCLUSIVE with the evidence. Write a scenario with lint list=true at hand and lint it; "
        + "launch it and poke the live game with call (state, spawn, fly, act) to learn names and geometry, then stop; run it for the verdict. "
        + $"Every run and session writes a folder under {RunsDir}: read its story.md first, and never read its trace whole: search it with the trace tool (grep, kind). One game at a time. "
        + "AGENTS.md and docs/WRITING-SCENARIOS.md in the NO-Agentic-Framework repo are the full guide.";

    public static int Serve()
    {
        _ = RunnerDiagnostics.Identity();
        // The protocol owns stdout; nothing else in this process may write there.
        var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        Console.SetOut(Console.Error);
        var calls = new List<Task>();
        using var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        while (stdin.ReadLine() is { } line)
        {
            calls.Add(Task.Run(() =>
            {
                if (line.Trim().Length > 0 && Reply(line) is { } reply)
                {
                    lock (stdout)
                    {
                        stdout.WriteLine(reply.ToJsonString(Runs.OneLine));
                    }
                }
            }));
        }

        Task.WaitAll(calls.ToArray());
        return 0;
    }

    /// <summary>The answer to one message; null for a notification (initialized, cancelled), which takes none.</summary>
    static JsonObject? Reply(string line)
    {
        JsonObject request;
        try
        {
            request = JsonNode.Parse(line) as JsonObject ?? throw new JsonException("not an object");
        }
        catch (JsonException e)
        {
            return Message(null, Error(-32700, "not a JSON-RPC message: " + e.Message), "error");
        }

        if (!request.TryGetPropertyValue("id", out var id))
        {
            return null;
        }

        var p = request["params"] as JsonObject;
        try
        {
            return request["method"]?.GetValue<string>() switch
            {
                "initialize" => Message(id, new JsonObject
                {
                    // A version this server doesn't speak gets one it does; 2025-03-26 is left out, since it requires JSON-RPC batches.
                    ["protocolVersion"] = p?["protocolVersion"]?.GetValue<string>() is ("2024-11-05" or "2025-06-18" or "2025-11-25") and var asked ? asked : "2025-06-18",
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "no-agentic", ["version"] = RunnerDiagnostics.Version, ["description"] = RunnerDiagnostics.Identity().ToJsonString() }, ["instructions"] = Instructions,
                }),
                "ping" => Message(id, new JsonObject()),
                "tools/list" => Message(id, new JsonObject { ["tools"] = new JsonArray(Tools.Select(Schema).ToArray<JsonNode?>()) }),
                "tools/call" => Message(id, Call(p)),
                var method => Message(id, Error(-32601, $"no method \"{method}\" (this server answers initialize, ping, tools/list and tools/call)"), "error"),
            };
        }
        catch (Exception e)
        {
            // Every request gets an answer, or the client waits out its timeout: a bad argument is the caller's error, anything
            // else (a child that would not start) the server's.
            return Message(id, Error(e is ArgumentException or InvalidOperationException or FormatException ? -32602 : -32603, e.Message), "error");
        }
    }

    static JsonObject Message(JsonNode? id, JsonNode body, string kind = "result") => new() { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), [kind] = body };

    static JsonObject Error(int code, string message) => new() { ["code"] = code, ["message"] = message };

    static JsonObject Schema(Tool tool) => new()
    {
        ["name"] = tool.Name, ["description"] = tool.Description,
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object", ["additionalProperties"] = false, ["required"] = new JsonArray(tool.Required.Select(r => (JsonNode?)r).ToArray()),
            ["properties"] = new JsonObject(tool.Args.Select(a => KeyValuePair.Create(a, (JsonNode?)Property(Params[a])))),
        },
    };

    /// <summary>A parameter's schema; the one array, game_arg, holds strings.</summary>
    static JsonObject Property((string Type, string Description) p) => p.Type == "array"
        ? new() { ["type"] = p.Type, ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = p.Description }
        : new() { ["type"] = p.Type, ["description"] = p.Description };

    /// <summary>A tools/call: an unknown tool or argument is a protocol error naming the valid ones; a command the CLI refuses is a result with isError.</summary>
    static JsonObject Call(JsonObject? p)
    {
        string name = p?["name"]?.GetValue<string>() ?? throw new ArgumentException("tools/call needs a name");
        var tool = Tools.FirstOrDefault(t => t.Name == name) ?? throw new ArgumentException($"unknown tool \"{name}\" (valid: {string.Join(", ", Tools.Select(t => t.Name))})");
        var given = p["arguments"] as JsonObject ?? new JsonObject();
        if (given.Select(a => a.Key).Where(a => !tool.Args.Contains(a)).Concat(tool.Required.Where(r => given[r] is null).Select(r => r + " (required)")).ToList() is { Count: > 0 } wrong)
        {
            throw new ArgumentException($"{tool.Name} takes {(tool.Args.Length > 0 ? string.Join(", ", tool.Args) : "no arguments")}; got {string.Join(", ", wrong)}");
        }

        // A dropped argument would send the command bare, and an optional one (state's tier, ui's filter) would answer as if right.
        if (given["args"] is { } args && args is not JsonObject)
        {
            throw new ArgumentException("call's args is an object of key: value pairs, such as {\"tier\": \"truth\"}");
        }

        if ((given["args"] as JsonObject)?.FirstOrDefault(a => a.Value is not JsonValue).Key is { } notScalar)
        {
            throw new ArgumentException($"args.{notScalar} must be a string, number or true/false");
        }

        var cli = Arguments(name, given);

        // Pending from its start, so result answers for a job whose own call the client cut short (Esc, a shorter timeout), even
        // one that ends inside that call; a job still running stays pending, since a second one started meanwhile is refused by
        // the session lock, and an ended one gives way, so it never answers for a newer one. A sweep or queue releases the lock between
        // its runs, so while one runs another outlasting job is refused here instead, and a sweep or queue waits for a running job.
        Job? job = null;
        string? refused = null;
        lock (Gate)
        {
            liveJobs.RemoveAll(j => j.Process.HasExited);
            if (tool.Name != "result" && Outlasting.Contains(tool.Name) && liveJobs.FirstOrDefault(j => Sequences.Contains(j.Tool.Name) || Sequences.Contains(tool.Name)) is { } running)
            {
                refused = $"{running.Tool.Name} is running (no-agentic pid {running.Process.Id}), so {tool.Name} did not start: call it again once {running.Tool.Name} ends";
            }
            else
            {
                job = tool.Name == "result" ? pending : Job.Start(tool, cli, ++jobSequence);
                if (Outlasting.Contains(tool.Name))
                {
                    liveJobs.Add(job!);
                    if (Sequences.Contains(tool.Name) || pending is not { Process.HasExited: false, QueueLint: false })
                    {
                        pending = job;
                    }
                }
            }
        }

        var (text, exit, isError) = refused is not null ? (refused, (int?)null, true)
            : job is null ? ($"nothing is pending: {string.Join(", ", Outlasting)} and queue lint answer here when they outlast a tool call", (int?)null, false) : Answer(job);
        var content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text });
        var identity = RunnerDiagnostics.Identity();
        if (name == "status" || identity["installed_newer"]?.GetValue<bool>() == true)
            content.Add(new JsonObject { ["type"] = "text", ["text"] = "MCP server runner: " + identity.ToJsonString() });
        if (exit is not null)
        {
            content.Add(new JsonObject { ["type"] = "text", ["text"] = $"exit {exit}" });
        }

        return new JsonObject { ["content"] = content, ["isError"] = isError };
    }

    internal static List<string> Arguments(string name, JsonObject given)
    {
        var tool = Tools.Single(t => t.Name == name);
        string? Text(string key) => given[key] is JsonValue v ? Scalar(v) : null;
        var cli = new List<string> { name };
        cli.AddRange(Text("list") == "true" ? new[] { "--list" } : new[] { "path", "entry", "folder", "command" }.Select(Text).OfType<string>());
        cli.AddRange((given["args"] as JsonObject ?? new JsonObject()).Select(a => $"{a.Key}={Scalar((JsonValue)a.Value!)}"));
        foreach (string flag in CliArguments.Flags.GetValueOrDefault(name) ?? [])
        {
            if (flag == "list") continue;
            string key = flag.Replace('-', '_');
            if (flag == "digest" && tool.Verdict) continue;
            if (given[key] is JsonArray items)
            {
                foreach (var item in items)
                {
                    cli.Add("--" + flag);
                    cli.Add(item is JsonValue v ? Scalar(v) : throw new ArgumentException($"{key} holds strings, one game argument each"));
                }
            }
            else if (Params.TryGetValue(key, out var parameter) && Text(key) is { } value)
            {
                if (parameter.Type == "boolean") { if (value == "true") cli.Add("--" + flag); }
                else { cli.Add("--" + flag); cli.Add(value); }
            }
        }
        if (name == "trace" && Text("limit") is null) cli.AddRange(["--limit", TraceLimit.ToString()]);
        if (tool.Verdict && name != "digest") cli.Add("--digest");
        return cli;
    }

    /// <summary>An argument as the CLI takes it: a string as it is, a number or true/false as JSON writes it.</summary>
    static string Scalar(JsonValue v) => v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : v.ToJsonString();

    /// <summary>
    /// What the CLI printed and its exit code once the job ends within <see cref="WaitS"/>; else the job stays (or becomes) the
    /// pending one and the answer says it is still running. An ended job stays pending, so result can still return it.
    /// </summary>
    static (string Text, int? Exit, bool IsError) Answer(Job job)
    {
        bool ended = job.Process.WaitForExit(WaitS * 1000);
        bool retrievable;
        lock (Gate)
        {
            if (!ended && job.QueueLint && (pending is null || pending.Sequence < job.Sequence && pending.Process.HasExited))
            {
                pending = job;
            }
            else if (!ended && Outlasting.Contains(job.Tool.Name) && job.Tool.Name != "stop"
                && (pending == job || pending is not { Process.HasExited: false } running || !Sequences.Contains(running.Tool.Name)))
            {
                pending = job;
            }
            retrievable = pending == job;
        }

        if (!ended)
        {
            string next = !retrievable && job.Tool.Name == "stop" ? " Use status to check the restore. The interrupted run keeps its result."
                : retrievable || Outlasting.Contains(job.Tool.Name) ? " " + Still
                : job.QueueLint ? " Another command holds the result. Use no-agentic lint from the command line to get the diagnostics." : "";
            return ($"{job.Tool.Name} is still running (no-agentic pid {job.Process.Id}, started {job.Process.StartTime:HH:mm:ss}).{next}", null, false);
        }

        string[] output = job.Output.Result;
        int exit = job.Process.ExitCode;
        return (string.Join("\n", output.Select(o => o.Replace("\r\n", "\n").TrimEnd()).Where(o => o.Length > 0)), exit, AnswerIsError(job.Tool.Name, job.Tool.Verdict, exit, output));
    }

    /// <summary>
    /// Whether a finished verb's answer is an MCP error: any nonzero exit except a verdict's 1 or 2. A verb that refuses its input
    /// before launching (exit 2 with stderr and no stdout, such as a refused game_arg) is an error, not an INCONCLUSIVE.
    /// </summary>
    internal static bool AnswerIsError(string tool, bool verdict, int exit, string[] output)
    {
        bool inputRefusal = exit == 2 && (tool is "run" or "queue" or "smoke" or "selftest")
            && !string.IsNullOrWhiteSpace(output[0]) && string.IsNullOrWhiteSpace(output[1]);
        return exit != 0 && !(verdict && exit is 1 or 2 && !inputRefusal);
    }

    /// <summary>
    /// One verb run as a child no-agentic process: its stderr, then its stdout, which is the order the CLI prints them in. The
    /// child writes both as UTF-8 (<see cref="ChildEnv"/>), the hand-off line launch writes itself included.
    /// </summary>
    sealed record Job(Tool Tool, Process Process, Task<string[]> Output, bool QueueLint, long Sequence)
    {
        public static Job Start(Tool tool, List<string> args, long sequence)
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false), Environment = { [ChildEnv] = "1" },
            };
            args.ForEach(psi.ArgumentList.Add);
            var process = Process.Start(psi)!;
            process.StandardInput.Close();
            bool queueLint = tool.Name == "lint" && args.Count > 1 && RunQueue.IsQueuePath(args[1]);
            return new Job(tool, process, Task.WhenAll(process.StandardError.ReadToEndAsync(), process.StandardOutput.ReadToEndAsync()), queueLint, sequence);
        }
    }
}
