using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>story.md built from a recorded smoke trace: what it says, and that it stays bounded.</summary>
internal static class StoryTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("the story distinguishes service with no rounds and a bound replacement aircraft", Respawn),
        ("the story tells the recorded smoke run in time order and names steps never run", TellsTheRun),
        ("a repeated log line appears once with its count", RepeatsCollapse),
        ("a log line the trace collapsed counts every repeat it stands for", CollapsedRepeatsCount),
        ("the header tells the notes, the reason, a locked session, the repo and other mods' noise, collapsed and capped", HeaderAndNoise),
        ("a flood of noise and log lines together still fits the cap, with the dropped range named and the footer last", BoundedWithNoise),
        ("the runner's quit is told after the last step, even when a pause froze sim time", QuitComesLast),
        ("a Unity exception from the plugin under test is told at its t, under the plugin's name", ExceptionIsTold),
        ("a session's story says how it ended, not a verdict, and tells every call after the ready gate in time order", SessionStory),
        ("a run sampled faster than 10 Hz tells its rate and what sampling cost under the header; a 10 Hz run says nothing of it", SamplingCost),
        ("the owner's panel and takeover key are told in time order: the takeover, views and hand-back by human, and each command the panel sent as the owner's", OwnerPanel),
        ("the header tells the run's speed line right under the reason, and a session's story has none", SpeedHeader),
        ("the header tells how the game was started, its extra arguments and how it ended, and a run folder that recorded none tells nothing", LaunchHeader),
        ("a seeded run's header names its seed, each mission start that pinned it and the cosmetic methods the build lacked; one that never pinned says so", SeedHeader),
        ("a video's encoded MP4 is told with its frames, wall time and size, though a passed command is otherwise told by its sent line", VideoLine),
    };

    static void Respawn()
    {
        var trace = new[]
        {
            """{"k":"c","t":1,"name":"act","args":["service=true"],"reply":{"ok":true,"rounds_supplied":false}}""",
            """{"k":"e","t":5,"name":"respawned","airbase":"Sandrift Airbase","type":"Multirole1","bound":"eject returned"}""",
        }.Select(TraceFile.Parse).ToList();
        string story = Build(trace);
        ExpectContains(story, "act service=true: ok (no rounds supplied)");
        ExpectContains(story, "event respawned airbase=Sandrift Airbase type=Multirole1 bound=eject returned");
    }

    static void VideoLine()
    {
        const string mp4 = "videos/flyby.mp4: 600 frames of 3840x2160 at 60 fps, recorded in 18.53 s wall, encoded in 13.2 s, 5 MB";
        var results = Results.Append(new StepResult(StepKinds.Gate, "encode video name=flyby", Outcome.Pass, 11.58, mp4)).ToList();
        string story = Story.Build(Run, new Verdict(Outcome.Pass, "3 steps passed"), results, Array.Empty<TraceRecord>());
        ExpectContains(story, mp4);
        Expect(!story.Contains("fly mode=hold alt_msl_m=3000 hdg_deg=0 throttle=0.8: sent", StringComparison.Ordinal), "a passed fly step is told by its sent line alone");
    }

    static void LaunchHeader()
    {
        string Header(StoryRun run) => Story.Build(run, new Verdict(Outcome.Pass, "3 steps passed"), Results, Array.Empty<TraceRecord>()).Split("\n\n")[0] + "\n";
        ExpectContains(Header(Run with { LaunchedBy = LaunchedBy.Direct }), "\nLaunch: direct (NuclearOption.exe started by the runner).\n");
        ExpectContains(Header(Run with { LaunchedBy = LaunchedBy.Steam, GameArgs = ["-force-d3d12", "\"Very High\""] }),
            "\nLaunch: through Steam (steam.exe -applaunch), with Steam's overlay and the player's Steam launch options. Extra game arguments: -force-d3d12 \"Very High\".\n");
        Expect(!Header(Run).Contains("Launch:", StringComparison.Ordinal), "an older run folder has no launch line");
        ExpectContains(Header(Run with { Units = "imperial" }), "\nHUD units: imperial.\n");
        Expect(!Header(Run).Contains("HUD units:", StringComparison.Ordinal), "an older run has no recorded units");
        ExpectContains(Header(Run with { LaunchedBy = LaunchedBy.Direct, Exit = "Exit: crashed with 0xC0000409." }), "started by the runner).\nExit: crashed with 0xC0000409.\n");
        Expect(!Header(Run).Contains("Exit:", StringComparison.Ordinal), "an older run folder has no exit line");
    }

    static void SeedHeader()
    {
        string Header(StoryRun run, IReadOnlyList<TraceRecord> trace) => Story.Build(run, new Verdict(Outcome.Pass, "3 steps passed"), Results, trace).Split("\n\n")[0] + "\n";
        var pins = new[]
        {
            """{"k":"e","t":12.5,"name":"seed","seed":7,"cosmetic_sites":90,"slow_updates":18,"missing":""}""",
            """{"k":"e","t":80.25,"name":"seed","seed":7,"cosmetic_sites":90,"slow_updates":18,"missing":"CloudLayer:Update,Gun:Awake"}""",
        }.Select(TraceFile.Parse).ToList();
        ExpectContains(Header(Run with { Seed = 7 }, pins), "\nSeed: 7 (--seed), pinned at t=12.5, 80.25, one physics step a frame. A run of the same seed repeats this one until a split point (docs/REFERENCE.md, \"Seeded runs\")."
            + " Left on the game's stream, missing in this build: CloudLayer:Update, Gun:Awake.\n");
        ExpectContains(Header(Run with { Seed = 7 }, pins.Take(1).ToList()), "split point (docs/REFERENCE.md, \"Seeded runs\").\n");
        ExpectContains(Header(Run with { Seed = 0 }, Array.Empty<TraceRecord>()), "\nSeed: 0 (--seed), never pinned: no mission started.\n");
        Expect(!Header(Run, pins).Contains("Seed:", StringComparison.Ordinal), "a run without --seed has no seed line");
    }

    static void SpeedHeader()
    {
        const string speed = "Speed: 4x (default), sampled at 40 Hz on wall time. Switches: t=3.2 1 to 4.";
        var lines = Story.Build(Run with { Speed = speed }, new Verdict(Outcome.Pass, "3 steps passed"), Results, Array.Empty<TraceRecord>()).Split('\n');
        ExpectText(lines[2], "Reason: 3 steps passed");
        ExpectText(lines[3], speed);
        Expect(!Build(Array.Empty<TraceRecord>()).Contains("Speed:", StringComparison.Ordinal), "a story with no speed line has none");
    }

    static void OwnerPanel()
    {
        var trace = new[]
        {
            """{"k":"e","t":30,"name":"owner_view","view":"behind 150 m","by":"human"}""",
            """{"k":"e","t":31.5,"name":"owner_takeover","button":"Hold here","by":"human"}""",
            """{"k":"c","t":31.5,"name":"fly","args":["mode=hold","alt_msl_m=3000"],"reply":{"ok":true},"by":"human"}""",
            """{"k":"c","t":32,"name":"mark","args":["label=x"],"reply":{"ok":true}}""",
            """{"k":"e","t":33,"name":"owner_return","takeover_key":"F6","mission_time_s":28,"by":"human"}""",
        }.Select(TraceFile.Parse).ToList();
        ExpectContains(Build(trace), "t=30    event owner_view view=behind 150 m by=human\nt=31.5  event owner_takeover button=Hold here by=human\n"
            + "t=31.5  owner fly mode=hold alt_msl_m=3000: ok\nt=32    sent  mark label=x: ok\nt=33    event owner_return takeover_key=F6 mission_time_s=28 by=human\n");
    }

    static readonly (string Source, string[] FramePrefixes)[] Tested = { ("NO Missile Indicators", new[] { "NoMissileIndicators." }) };

    static readonly StoryRun Run = new()
    {
        Scenario = "smoke", Tier = "clean", GameBuild = "24724372 (cb745d6c44f1)", Folder = @"C:\runs\smoke", DurationS = 72.7,
        TestedSources = Tested, Files = new[] { "story.md", "trace.jsonl" },
    };

    static readonly StepResult[] Results =
    {
        new(StepKinds.Gate, "ready", Outcome.Pass, 1.6, "_agentic airborne, Fighter1; loaded NO Missile Indicators"),
        new(CommandNames.Fly, "mode=hold alt_msl_m=3000 hdg_deg=0 throttle=0.8", Outcome.Pass, 1.68, "sent"),
        new(StepKinds.Wait, "level at 3,000 m", Outcome.Pass, 2.1, "worst own.alt_msl_m 2,997.48 (3,000 +/- 100)", "own.alt_msl_m 2,997.48"),
        new(StepKinds.Builtin, "no errors from NO Missile Indicators", Outcome.Pass, null, "0 lines"),
    };

    static string Build(IReadOnlyList<TraceRecord> trace) =>
        Story.Build(Run, new Verdict(Outcome.Pass, "3 steps passed"), Results, trace);

    static void SamplingCost()
    {
        IReadOnlyList<TraceRecord> Trace(int hz) => new[] { $"{{\"k\":\"h\",\"t\":0,\"hz\":{hz}}}" }
            .Concat(new[] { "0.3", "0.1", "0.4", "0.2" }.Select((ms, i) => $"{{\"k\":\"s\",\"t\":{i},\"sample_ms\":{ms}}}")).Select(TraceFile.Parse).ToList();
        ExpectContains(Build(Trace(50)), "\nSampling: 50 Hz, 4 samples, sample_ms median 0.2, p95 0.4, max 0.4: 12.5 ms a second.\n");
        Expect(!Build(Trace(Protocol.TraceHz)).Contains("Sampling:"), "a 10 Hz run's story has no sampling line");
    }

    static void TellsTheRun()
    {
        var lines = Build(LoadTrace("smoke.trace.jsonl")).Split('\n');
        ExpectText(lines[0], "# smoke: PASS");
        int fly = Array.FindIndex(lines, l => l.StartsWith("t=1.68  sent  fly mode=hold alt_msl_m=3000 hdg_deg=0 throttle=0.8: ok", StringComparison.Ordinal));
        int wait = Array.FindIndex(lines, l => l.StartsWith("t=2.1   PASS wait    level at 3,000 m: worst own.alt_msl_m 2,997.48", StringComparison.Ordinal));
        int builtin = Array.FindIndex(lines, l => l.StartsWith("end     PASS builtin no errors from NO Missile Indicators", StringComparison.Ordinal));
        Expect(fly > 0 && wait > fly && builtin > wait, $"expected fly, then wait, then builtin in order: {fly}, {wait}, {builtin}");
        ExpectText(lines[wait + 1], "              state: own.alt_msl_m 2,997.48");
        Expect(!lines.Any(l => l.Contains("sent  ready", StringComparison.Ordinal)), "ready polls stay out of the story");
        Expect(!lines.Any(l => l.Contains("PASS fly", StringComparison.Ordinal)), "a sent command is told once, by its sent line");

        var stopped = Story.Build(new StoryRun { Scenario = "smoke", NotRun = new[] { "check   Fly holds 3,000 m" } },
            new Verdict(Outcome.Inconclusive, "setup: not met"), Results.Take(3).ToList(), LoadTrace("smoke.trace.jsonl"));
        ExpectContains(stopped, "\nend     NOT RUN check   Fly holds 3,000 m\n");
    }

    static TraceRecord LogRecord(double t, string level, string text) =>
        Record(RecordKinds.Log, t, (RecordFields.Level, level), (RecordFields.Source, "NO Missile Indicators"), (RecordFields.Text, text));

    static void RepeatsCollapse()
    {
        var trace = Enumerable.Range(0, 50).Select(i => LogRecord(5 + i, "Error", "Disabled after an error; the game is unaffected.\n  at X")).ToList();
        var lines = Build(trace).Split('\n').Where(l => l.Contains("Disabled after an error", StringComparison.Ordinal)).ToList();
        ExpectText(string.Join("|", lines), "t=5     log   Error NO Missile Indicators: Disabled after an error; the game is unaffected. (x50)");
    }

    /// <summary>The plugin's shape: the line once, then a record per run of repeats with its count, one of them after an unrelated sample.</summary>
    static void CollapsedRepeatsCount()
    {
        var trace = new[]
        {
            """{"k":"l","t":5,"rt":6,"f":300,"level":"Warning","source":"NO Missile Indicators","text":"Lost the HUD"}""",
            """{"k":"s","t":5.1,"rt":6.1,"f":306}""",
            """{"k":"l","t":5.02,"rt":6.02,"f":301,"level":"Warning","source":"NO Missile Indicators","text":"Lost the HUD","repeat":59,"last_t":5.98}""",
            """{"k":"l","t":6,"rt":7,"f":360,"level":"Warning","source":"NO Missile Indicators","text":"Lost the HUD","repeat":149940,"last_t":2504.98}""",
        }.Select(TraceFile.Parse).ToList();
        var lines = Build(trace).Split('\n').Where(l => l.Contains("Lost the HUD", StringComparison.Ordinal)).ToList();
        ExpectText(string.Join("|", lines), "t=5     log   Warning NO Missile Indicators: Lost the HUD (x150000)");
    }

    static readonly StoryRun Mirror = new()
    {
        Scenario = "smoke", Tier = "mirror", Window = "minimized", Repo = "C:/mods/NO-Missile-Indicators at cd17b20, dirty",
        TestedSources = Tested,
        Noise = new[] { new NoiseLine("Error", "NO_Tactitools", "Failed to patch CombatHUD.Update", 2), new NoiseLine("Error", "NoWingmen", "Error on quit", 1) },
    };

    /// <summary>The notes come right under the title and the lock after the reason; an event line leaves out the fields its event didn't write.</summary>
    static void HeaderAndNoise()
    {
        var trace = new List<TraceRecord>
        {
            new() { Kind = RecordKinds.Log, T = 4.5, Fields = new Dictionary<string, object> { [RecordFields.Level] = "Error", [RecordFields.Source] = "NO_Tactitools", [RecordFields.Text] = "Failed to patch CombatHUD.Update" } },
            TraceFile.Parse("""{"k":"e","t":9.1,"rt":9.4,"f":91,"name":"warning_on","type":"AAM1","missile_id":42}"""),
        };
        var run = Mirror with { Notes = new[] { "player aircraft destroyed at t=8.5, during the step from t=1.3 to t=9 that did not pass" }, Locked = "locked at 12.3 s, unlocked at 40.1 s after launch" };
        var lines = Story.Build(run, new Verdict(Outcome.Pass, "3 steps passed"), Results, trace).Split('\n');
        ExpectText(lines[1], "Note: player aircraft destroyed at t=8.5, during the step from t=1.3 to t=9 that did not pass");
        ExpectText(lines[2].Split(". ")[0], "0 s, tier mirror, focused 0 s, window minimized");
        ExpectText(lines[3], "Reason: 3 steps passed");
        ExpectText(lines[4], "Locked: the Windows session was locked during the run (locked at 12.3 s, unlocked at 40.1 s after launch); a screenshot taken while it was may be blank.");
        ExpectText(lines[5], "Repo: C:/mods/NO-Missile-Indicators at cd17b20, dirty");
        ExpectText(lines[6], "Other-mod noise, not judged: 3 error lines from NO_Tactitools, NoWingmen");
        ExpectText(lines[7], "  2x Error NO_Tactitools: Failed to patch CombatHUD.Update (first at t=4.5)");
        ExpectText(lines[8], "  1x Error NoWingmen: Error on quit (not in the trace)");
        Expect(!lines.Skip(9).Any(l => l.Contains("Failed to patch", StringComparison.Ordinal)), "noise is told once, in the block, not again in the play-by-play");
        Expect(lines.Contains("t=9.1   event warning_on missile_id=42 type=AAM1"), "an event line tells only the catalog fields its record carries, in catalog order");

        var many = Story.Build(Mirror with { Noise = Enumerable.Range(0, 30).Select(i => new NoiseLine("Error", "Mod" + i, "boom", 1)).ToList() },
            new Verdict(Outcome.Pass, "ok"), Results, trace);
        ExpectContains(many, "\n  ... 10 more distinct lines in verdict.json\n");
    }

    /// <summary>As in 20261001-162712-paused_wait: the stalled wait and the quit after it both carry the frozen t=3.43.</summary>
    static void QuitComesLast()
    {
        var trace = new List<TraceRecord>
        {
            new() { Kind = RecordKinds.Command, T = 3.43, Fields = new Dictionary<string, object> { [RecordFields.Name] = CommandNames.Quit, [RecordFields.Args] = "", ["reply.ok"] = true } },
        };
        var stalled = new StepResult(StepKinds.Wait, "holds 3,000 m while paused", Outcome.Inconclusive, 3.43, "harness: sim time stopped at t=3.43 for 5 s (paused or hung)");
        var lines = Story.Build(Run, new Verdict(Outcome.Inconclusive, stalled.Detail), new[] { stalled }, trace).Split('\n').ToList();
        int wait = lines.FindIndex(l => l.StartsWith("t=3.43  INCONCLUSIVE wait", StringComparison.Ordinal));
        int quit = lines.IndexOf("end     sent  quit: ok");
        Expect(wait > 0 && quit > wait, $"expected the stalled wait, then quit: {wait}, {quit}");

        // From t=100 the stamp fills its column, and a space still parts it from the line.
        var late = new List<TraceRecord> { Record(RecordKinds.Event, 107.71, (RecordFields.Name, EventNames.Mark), (RecordFields.Label, "after-fire")) };
        ExpectContains(Story.Build(Run, null, Array.Empty<StepResult>(), late), "\nt=107.71 event mark label=after-fire\n");
    }

    /// <summary>The log check FAILs the plugin on this exception by its frame, so the story must tell it at its t, not only at the end.</summary>
    static void ExceptionIsTold()
    {
        var trace = new List<TraceRecord>
        {
            new() { Kind = RecordKinds.Log, T = 5, Fields = new Dictionary<string, object> { [RecordFields.Level] = "Error", [RecordFields.Source] = "Unity Log",
                [RecordFields.Text] = "NullReferenceException: Object reference not set to an instance of an object\nStack trace:\nNoMissileIndicators.Plugin.LateUpdate () (at <0>:0)" } },
        };
        ExpectContains(Build(trace), "\nt=5     log   Error NO Missile Indicators: NullReferenceException: Object reference not set to an instance of an object\n");
    }

    static TraceRecord Sent(double t, string name, string args, bool ok, bool? ready = null, string refused = "")
    {
        var fields = new Dictionary<string, object> { [RecordFields.Name] = name, [RecordFields.Args] = args, ["reply.ok"] = ok };
        if (ready is { } r)
        {
            fields["reply.ready"] = r;
        }

        if (!ok)
        {
            fields["reply.refused"] = refused;
        }

        return new TraceRecord { Kind = RecordKinds.Command, T = t, Fields = fields };
    }

    /// <summary>The launch's ready polls stay out; the agent's own ready call, made once the gate passed, is told like any other.</summary>
    static void SessionStory()
    {
        var trace = new List<TraceRecord>
        {
            Sent(0, CommandNames.Ready, "", true, ready: false), Sent(1.5, CommandNames.Ready, "", true, ready: true),
            Sent(4, CommandNames.Ready, "", true, ready: true), Sent(5, CommandNames.Catalog, "kind=aircraft", true),
            Sent(6, CommandNames.Time, "scale=2", false, refused: "scale=2 is refused"), Sent(9, CommandNames.Quit, "", true),
        };
        var lines = Story.Build(Run with { Ended = "stop, quit" }, null, Array.Empty<StepResult>(), trace).Split('\n').ToList();
        ExpectText(lines[0], "# smoke: session");
        ExpectText(lines[2], "Ended: stop, quit");
        var sent = lines.Where(l => l.Contains(" sent  ", StringComparison.Ordinal)).ToList();
        ExpectText(string.Join("|", sent), "t=4     sent  ready: ok|t=5     sent  catalog kind=aircraft: ok|t=6     sent  time scale=2: refused: scale=2 is refused|end     sent  quit: ok");
        ExpectText(lines[^3], "Session ended: stop, quit");
    }

    static void BoundedWithNoise()
    {
        var trace = Enumerable.Range(0, 1000).Select(i => LogRecord(i * 0.1, "Warning", $"warning {i}")).ToList();
        var run = Mirror with { Folder = @"C:\runs\smoke", Noise = Enumerable.Range(0, 300).Select(i => new NoiseLine("Error", "Mod" + i, "boom", 1)).ToList() };
        var lines = Story.Build(run, new Verdict(Outcome.Pass, "ok"), Results, trace).TrimEnd('\n').Split('\n');
        Expect(lines.Length <= Story.MaxLines, $"{lines.Length} lines");
        ExpectContains(lines.Single(l => l.Contains("... dropped", StringComparison.Ordinal)), "lines from t=");
        Expect(lines[^1].StartsWith(@"Run folder C:\runs\smoke:", StringComparison.Ordinal), "the footer, naming the run folder, stays the last line: " + lines[^1]);
    }
}
