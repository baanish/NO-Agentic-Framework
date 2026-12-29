using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The ready gate's config check: seeds and config steps against what a plugin binds, asked the way the game is asked.</summary>
internal static class InterpreterTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("a custom check reads a sample only once its truth record is in, though every poll lands between the two", CustomCheckWaitsForTruth),
        ("the ready gate refuses a seed, config step or slices value the plugin doesn't bind or can't convert, and a seed the game doesn't hold, and never sets", ConfigGate),
        ("the ready gate refuses an expected error whose source is no plugin under test, naming the ones that are, or a name more than one loaded plugin has", UntestedExpectedError),
        ("the ready gate refuses a log or log_value source that is no loaded plugin's name, a source the game logged from or Unity Log, under not, all and a record too", UnknownLogSource),
        ("consecutive command steps share an event window from the first, and a restart opens a fresh one at its own command", CommandWindows),
        ("respawn waits for the binding event and stops on refusal or timeout", Respawn),
        ("client damage as the first step waits for the client's aircraft and sends its name to the host", ClientDamage),
        ("a client's log require reads the line the client logged after the host's command, not one logged before it", ClientLogAfterHostCommand),
        ("a log check since launch is inconclusive on a LogOutput.log another run wrote", AnotherRunsLog),
        ("long windows keep every framework peer alive at 240 s intervals, including while a bare peer's window runs", LongWindows),
        ("low-rate windows allow three sample periods while rates of 10 Hz or more retain the 0.3 s gap limit", SampleGaps),
        ("4x windows pass at 10 wall Hz in both tiers and refuse a real sampling gap", AcceleratedWindows),
        ("owner takeover stops keepalives while the runner continues tracing", OwnerStopsKeepalives),
        ("a takeover key press ends the run INCONCLUSIVE at its mission time, and the hand-back ends the runner's wait", TakeoverHandBack),
        ("keepalives wait for a newly launched peer's trace header without shortening its startup allowance", StartupKeepalives),
        ("a ping the game doesn't answer leaves the window running and the next keepalive on schedule", DroppedPing),
        ("at 4x the runner sends time scale before the step the plan names, in the trace as the framework's own write, and nothing at 1x", SpeedSwitches),
        ("the speed plan never resumes the end screen's pause, and steps that need no sim time still run", EndScreenKeepsItsPause),
        ("a tap or a drag step ends on its input_up event, so the next step's input lands after the release, and a down ends at once", InputStepAwaitsRelease),
        ("an observer is ready once the mission's clock runs, with no aircraft and no bound events, in the game's own mission of the scenario's name, its later steps' events are checked once a hangar fly gives it an aircraft, and a hangar open asked too early is asked again for 30 s at most", ObserverGate),
        ("perf brackets reject VSync and frame caps with the slices setup message, and accept uncapped frames", PerfPacing),
        ("physical input marks the runner's record window while the following check still passes", MeasurementInput),
        ("a launch that waited longer than the scenario's timeout leaves the steps all of it, and the game's own start counts", LaunchWait),
        ("the ready gate refuses a saved loadout count mismatch before any scenario step", SavedLoadoutGate),
        ("one loaded plugin cannot hide a missing dependency, a shadowed copy or a broken plugin in the same folder", PluginGate),
        ("staging completes only after every step passes and stops at a failed check or require", StagingCompletion),
        ("a stop after a command prevents the next command and interrupts a final command", StopBetweenCommands),
        ("staging refuses an unknown catalog key and a different player aircraft before steps", StagedAircraftGate),
        ("a video failure during a wait counts the video once and leaves later steps unrun", VideoFailureStopsSteps),
        ("a recording that holds the game's frame past the stall limit is no stall: the wait after it passes once sim time moves again", RecordingHoldsFrame),
        ("while frozen a hold counts wall seconds on samples at one sim time, the speed plan sends nothing, and unfreeze puts back the scale the freeze found", FrozenWallClock),
        ("require, wait and check distinguish a missing field from a present false value", MissingPath),
        ("a freeze a failed step leaves standing is ended after the steps", ThawAfterFailure),
        ("a watch step starts at the sample after the previous one decided, so an excursion in the rest of that batch fails it, an event the previous one read is not read again but a touch is, and a bare peer's log is still read whole", WatchHandoff),
        ("at one frozen sim time a watch step reads events only up to its sample's frame, and the next step reads those of the frames after it", FrozenFrameHandoff),
        ("a truth step after a player step starts at the next sample's truth record, whether or not one read holds both of the deciding sample's records", TruthHandoff),
    };

    static void Respawn()
    {
        const string steps = """
            { "respawn": { "airbase": "Sandrift Airbase", "aircraft": "Multirole1" } },
            { "check": { "path": "own.alive", "eq": true } }
            """;
        foreach (var result in new[] { EventNames.Respawned, EventNames.RespawnFailed, "" })
        {
            var run = RunSteps(steps, 1, respawnEvents: result == "" ? [] : [result]);
            var command = run.Results.Single(r => r.Kind == CommandNames.Respawn);
            ExpectText(run.Sent.Single(), "respawn airbase=Sandrift Airbase aircraft=Multirole1");
            bool success = result == EventNames.Respawned;
            Expect(command.Outcome == (success ? Outcome.Pass : Outcome.Inconclusive), command.Detail);
            ExpectContains(command.Detail, success ? "Multirole1" : result == "" ? "no respawned event" : "hangar busy");
            Expect(run.Results.Any(r => r.Kind == StepKinds.Check) == success, "only a bound aircraft continues");
        }
        var takeover = RunSteps(steps, 1, respawnEvents: [EventNames.OwnerTakeover, EventNames.RespawnFailed, EventNames.OwnerReturn]);
        ExpectContains(takeover.Results.Single(r => r.Kind == CommandNames.Respawn).Detail, "owner:");
    }

    static void RecordingHoldsFrame()
    {
        const string steps = """
            { "video": { "name": "clip", "seconds": 1, "fps": 30, "resolution": "1280x720" } },
            { "wait": { "path": "own.alive", "eq": true }, "timeout": 30 },
            { "check": { "path": "own.alive", "eq": true } }
            """;
        var (_, results, _) = RunSteps(steps, 1, recordingHoldS: 8);
        var wait = results.Single(r => r.Kind == StepKinds.Wait);
        Expect(wait.Outcome == Outcome.Pass, $"the wait through an 8 s hold: {wait.Outcome}, {wait.Detail}");
    }

    static void VideoFailureStopsSteps()
    {
        const string steps = """
            { "video": { "name": "clip", "seconds": 1, "fps": 30, "resolution": "1280x720" } },
            { "wait": { "path": "own.alive", "eq": true }, "timeout": 5 },
            { "require": { "path": "own.alive", "eq": false } },
            { "check": { "path": "own.alive", "eq": true } }
            """;
        var (_, results, _) = RunSteps(steps, 1);
        ExpectText(string.Join(", ", results.Where(r => StepKinds.IsScenarioStep(r.Kind)).Select(r => r.Kind)), "video, wait");
        ExpectContains(results.Single(r => r.Outcome == Outcome.Inconclusive).Detail, "the recording stopped after 0 of 30 frames");
        ExpectContains(Verdict.Decide(results, 4, []).Reason, "the recording stopped after 0 of 30 frames");
    }

    static void StagedAircraftGate()
    {
        foreach (string requested in new[] { "Figher1", "Fighter1" })
        {
            var clock = new TestClock();
            using var process = Process.GetCurrentProcess();
            var peer = new RunPeer(new PeerSpec("", GroupRules.Host, "clean", [], []), Path.GetDirectoryName(Program.Fixture("long_run/trace.jsonl"))!);
            var scenario = new Scenario { MissionName = "long_run", Aircraft = requested };
            var results = new List<StepResult>();
            var interpreter = new Interpreter(scenario, new[] { peer }, clock.GetUtcNow().UtcDateTime.AddSeconds(60), () => { }, results.Add, () => false, clock, clock.Advance);
            interpreter.Run(p =>
            {
                p.Game = process;
                p.Trace.ReadNew();
                p.Channel = new TestChannel(clock, (_, _) => { }, process.Id, () => true, handle: (command, _) => command == CommandNames.Ready
                    ? JsonSerializer.SerializeToElement(new { ok = true, ready = true, aircraft = "Multirole1", aircraft_keys = new[] { "Fighter1", "COIN" },
                        mission = "_agentic long_run", disabled = Array.Empty<string>(), bound = Array.Empty<string>(), plugins = Array.Empty<string>(),
                        discovered = Array.Empty<string>(), dependency_errors = Array.Empty<string>(), mods = Array.Empty<string>() }) : null);
            });
            string expected = requested == "Figher1" ? "near matches: Fighter1" : "own.type must be Fighter1";
            Expect(!interpreter.Ready && results.Count == 1 && results[0].Outcome == Outcome.Inconclusive && results[0].Detail.Contains(expected),
                string.Join("; ", results.Select(r => r.Detail)));
        }

        // A content addon registers its aircraft after the game's catalog loads: absent before ready, present at ready, accepted.
        {
            var clock = new TestClock();
            using var process = Process.GetCurrentProcess();
            var peer = new RunPeer(new PeerSpec("", GroupRules.Host, "clean", [], []), Path.GetDirectoryName(Program.Fixture("long_run/trace.jsonl"))!);
            var results = new List<StepResult>();
            var readings = new List<string>();
            var interpreter = new Interpreter(new Scenario { MissionName = "long_run", Aircraft = "baanish_icarus" }, new[] { peer },
                clock.GetUtcNow().UtcDateTime.AddSeconds(60), () => { }, results.Add, () => false, clock, clock.Advance, onHudUnits: readings.Add);
            int asked = 0;
            interpreter.Run(p =>
            {
                p.Game = process;
                p.Trace.ReadNew();
                p.Channel = new TestChannel(clock, (_, _) => { }, process.Id, () => true, handle: (command, _) => command != CommandNames.Ready ? null
                    : ++asked == 1 ? JsonSerializer.SerializeToElement(new { ok = true, ready = false, units = "metric", gate = "loading", reason = "mission loading", aircraft_keys = new[] { "Fighter1" } })
                    : JsonSerializer.SerializeToElement(new { ok = true, ready = true, units = "imperial", aircraft = "baanish_icarus", aircraft_keys = new[] { "Fighter1", "baanish_icarus" },
                        mission = "_agentic long_run", disabled = Array.Empty<string>(), bound = Array.Empty<string>(), plugins = Array.Empty<string>(),
                        discovered = Array.Empty<string>(), dependency_errors = Array.Empty<string>(), mods = Array.Empty<string>() }));
            });
            Expect(!results.Any(r => r.Detail.Contains("absent from the game catalog")), "a key that appears by ready is accepted: " + string.Join("; ", results.Select(r => r.Detail)));
            ExpectText(string.Join(",", readings), "imperial");
        }
    }

    static void PerfPacing()
    {
        const string steps = "{ \"perf\": {} }, { \"perf\": { \"label\": \"cost\" } }, { \"check\": { \"path\": \"own.alive\", \"eq\": true } }";
        foreach (var (vsync, cap) in new[] { (0, 60), (1, 1000), (2, -1), (0, 999), (0, 1000), (0, -1), (0, 2000) })
        {
            var run = RunSteps(steps, 1, vsync, cap);
            var perf = run.Results.Where(r => r.Kind == CommandNames.Perf).ToList();
            Expect(perf.Count == 2 && perf[0].Outcome == Outcome.Pass, "starting the bracket does not judge earlier frames");
            bool paced = vsync > 0 || cap is >= 0 and < 1000;
            Expect(perf[1].Outcome == (paced ? Outcome.Inconclusive : Outcome.Pass), $"vsync {vsync}, cap {cap}: {perf[1]}");
            if (paced)
            {
                ExpectText(perf[1].Detail, $"setup: frames were paced (vsync {vsync}, fps cap {Format.Number(cap)}), which hides a cost under the cap; set VSync off and the FPS limit to Unlimited in the game's graphics settings");
                Expect(!run.Results.Any(r => r.Kind == StepKinds.Check), "a paced measurement stops before the later check");
            }
            else
            {
                Expect(run.Results.Any(r => r.Kind == StepKinds.Check && r.Outcome == Outcome.Pass), "uncapped measurements continue to the check");
            }
        }
    }

    static void MeasurementInput()
    {
        var clock = new TestClock();
        using var process = Process.GetCurrentProcess();
        var peer = new RunPeer(new PeerSpec("", GroupRules.Host, "clean", Array.Empty<PluginEntry>(), Array.Empty<ConfigSetting>()),
            Path.GetDirectoryName(Program.Fixture("long_run/trace.jsonl"))!);
        var records = (List<TraceRecord>)peer.Trace.Records;
        var scenario = new Scenario { MissionName = "long_run", Measure = true, Steps = new[]
        {
            new Step { Kind = StepKinds.Record, Label = "health", Condition = new RecordCondition { Path = "own.alive" } },
            new Step { Kind = StepKinds.Check, Condition = new FieldCondition { Path = "own.alive", Op = Comparator.Eq, Value = true } },
        } };
        double t = 0;
        var results = new List<StepResult>();
        var interpreter = new Interpreter(scenario, new[] { peer }, clock.GetUtcNow().UtcDateTime.AddSeconds(30), () =>
        {
            records.Add(Record(RecordKinds.Event, t += 0.1, (RecordFields.Name, EventNames.HumanInput)));
            records.Add(Record(RecordKinds.Sample, t, ("own.alive", true)));
        }, results.Add, () => false, clock, clock.Advance);
        interpreter.Run(p =>
        {
            p.Game = process;
            p.Channel = new TestChannel(clock, (_, _) => { }, process.Id, () => p.Trace.Header is not null);
            p.Trace.ReadNew();
        });
        Expect(interpreter.Records.Count == 1 && interpreter.Records[0].Contaminated
            && results.Single(r => r.Kind == StepKinds.Record).Detail.Contains("contaminated: human_input at t=")
            && results.Single(r => r.Kind == StepKinds.Check).Outcome == Outcome.Pass,
            string.Join("; ", results.Select(r => r.Detail)));
    }

    static void LaunchWait()
    {
        Expect(Checked(waitMs: 40_000, startMs: 0), "a wait of 40 s leaves a 30 s scenario its steps");
        Expect(!Checked(waitMs: 0, startMs: 40_000), "a game that takes 40 s to start uses up its 30 s");

        static bool Checked(int waitMs, int startMs)
        {
            var clock = new TestClock();
            using var process = Process.GetCurrentProcess();
            var peer = new RunPeer(new PeerSpec("", GroupRules.Host, "clean", [], []), Path.GetDirectoryName(Program.Fixture("long_run/trace.jsonl"))!);
            var records = (List<TraceRecord>)peer.Trace.Records;
            var scenario = new Scenario { MissionName = "long_run", Steps = [new Step { Kind = StepKinds.Check, Condition = new FieldCondition { Path = "own.alive", Op = Comparator.Eq, Value = true } }] };
            double t = 0;
            var results = new List<StepResult>();
            new Interpreter(scenario, [peer], clock.GetUtcNow().UtcDateTime.AddSeconds(30), () => records.Add(Record(RecordKinds.Sample, t += 0.1, ("own.alive", true))),
                results.Add, () => false, clock, clock.Advance).Run(p =>
            {
                clock.Advance(waitMs + startMs);
                p.LaunchWait = TimeSpan.FromMilliseconds(waitMs);
                p.Game = process;
                p.Channel = new TestChannel(clock, (_, _) => { }, process.Id, () => p.Trace.Header is not null);
                p.Trace.ReadNew();
            });
            return results.Any(r => r.Kind == StepKinds.Check && r.Outcome == Outcome.Pass);
        }
    }

    static void CustomCheckWaitsForTruth()
    {
        var clock = new TestClock();
        using var process = Process.GetCurrentProcess();
        var peer = new RunPeer(new PeerSpec("", GroupRules.Host, "clean", [], []), Path.GetDirectoryName(Program.Fixture("long_run/trace.jsonl"))!);
        var records = (List<TraceRecord>)peer.Trace.Records;
        var paired = new CustomCondition("Paired", (sample, scope, _) =>
            new Reading(scope.Records.Any(r => r.Kind == RecordKinds.Truth && r.T == sample.T), 0, $"truth beside the sample at t={Format.Number(sample.T)}"), default);
        var scenario = new Scenario { MissionName = "long_run", HasChecks = true, Steps = [new Step { Kind = StepKinds.Check, Condition = paired }] };
        double t = 1000;
        var results = new List<StepResult>();
        new Interpreter(scenario, [peer], clock.GetUtcNow().UtcDateTime.AddSeconds(30), () =>
        {
            // Every poll lands between a sample and its truth record.
            records.Add(Record(RecordKinds.Truth, t));
            records.Add(Record(RecordKinds.Sample, t += 0.1, ("own.alive", true)));
        }, results.Add, () => false, clock, clock.Advance).Run(p =>
        {
            p.Game = process;
            p.Channel = new TestChannel(clock, (_, _) => { }, process.Id, () => p.Trace.Header is not null);
            p.Trace.ReadNew();
        });
        var check = results.Single(r => r.Kind == StepKinds.Check);
        Expect(check.Outcome == Outcome.Pass, $"{check.Outcome}: {check.Detail}");
    }

    static void ObserverGate()
    {
        Expect(!Interpreter.ObserverReady(GateStates.Active, null, 3.2), "the first active reply only reads the clock");
        Expect(Interpreter.ObserverReady(GateStates.Active, 3.2, 3.7), "a clock past the last reply's runs");
        Expect(!Interpreter.ObserverReady(GateStates.Active, 3.2, 3.2), "a clock that stood still is paused");
        Expect(!Interpreter.ObserverReady(GateStates.NotReady, 3.2, 3.7) && !Interpreter.ObserverReady(GateStates.Active, 3.2, null), "a loading mission is not ready");

        var builtIn = new Scenario { MissionName = "Escalation", BuiltIn = true, Observe = true };
        Expect(Interpreter.MissionProblem(builtIn, "Escalation", ReplyFields.BuiltInGroup) is null, "Escalation from the game's own missions");
        ExpectText(Interpreter.MissionProblem(builtIn, "Free Flight", "Free Flight")!,
            "setup: the game loaded mission \"Free Flight\", not \"Escalation\"; builtin:Escalation names none of the game's own missions, which take their exact names from the game's mission menu");
        ExpectText(Interpreter.MissionProblem(builtIn, "Escalation", "User")!,
            "setup: the game loaded \"Escalation\" from its User missions, not its own; a mission of the player's with that name loads first, so rename it");
        ExpectText(Interpreter.MissionProblem(builtIn, "Escalation", null)!,
            "setup: the game loaded \"Escalation\" from its unknown missions, not its own; a mission of the player's with that name loads first, so rename it");
        var joined = ScenarioFile.Joined(builtIn);
        Expect(joined.Joined && Interpreter.MissionProblem(joined, "Escalation", null) is null, "a joined client loads the host's built-in mission, which has no group, by name");
        ExpectText(Interpreter.MissionProblem(joined, "Free Flight", null)!,
            "setup: the game loaded mission \"Free Flight\", not \"Escalation\"; builtin:Escalation names none of the game's own missions, which take their exact names from the game's mission menu");
        var installed = new Scenario { MissionName = "airborne" };
        Expect(Interpreter.MissionProblem(installed, "_agentic airborne", "User") is null, "a template as the run's temporary user mission");
        ExpectText(Interpreter.MissionProblem(installed, "Free Flight", "Free Flight")!,
            "setup: the game loaded mission \"Free Flight\", not \"_agentic airborne\"; open the mission in the editor to see why it failed to load");
        ExpectText(Interpreter.MissionProblem(installed, "airborne", "User")!,
            "setup: the game loaded mission \"airborne\", not \"_agentic airborne\"; open the mission in the editor to see why it failed to load");
        var joinedFile = ScenarioFile.Joined(installed);
        Expect(Interpreter.MissionProblem(joinedFile, "_agentic airborne", null) is null && Interpreter.MissionProblem(joinedFile, "airborne", null) is null,
            "a joined client accepts a framework host's installed name and the bare name a host that is no framework run plays it under");
        ExpectText(Interpreter.MissionProblem(joinedFile, "Free Flight", null)!,
            "setup: the game loaded mission \"Free Flight\", not \"_agentic airborne\"; open the mission in the editor to see why it failed to load");
        var saved = ScenarioFile.Joined(ScenarioFileTests.Parse(ScenarioFileTests.ObserverCheck,
            "\"mission\": \"Saved Watched.json\", \"observe\": true, \"mods\": \"clean\",", Path.GetDirectoryName(Fixture("Saved Watched.json"))!));
        Expect(saved.MissionName == "Saved Watched" && Interpreter.MissionProblem(saved, "Saved Watched", null) is null && Interpreter.MissionProblem(saved, "_agentic Saved Watched", null) is null,
            "a joined client naming a mission file as the game saves one, <name>.json, accepts the name a dedicated server or a framework host plays it under");
        ExpectText(Interpreter.MissionProblem(saved, "Free Flight", null)!,
            "setup: the game loaded mission \"Free Flight\", not \"_agentic Saved Watched\"; open the mission in the editor to see why it failed to load");

        // The wiring: the plugin says not ready for want of an aircraft, and the observer's gate passes on the clock alone. After a
        // hangar fly, ready reports the aircraft as flownReady says, with the events flownBound lists.
        (Interpreter Interpreter, List<StepResult> Results, Queue<double> Clocks, int FlownAsks) Run(string steps, bool flownReady = true, string[]? flownBound = null, int earlyOpens = 0, double timeoutS = 60)
        {
            var clock = new TestClock();
            using var process = Process.GetCurrentProcess();
            var peer = new RunPeer(new PeerSpec("", GroupRules.Host, "clean", Array.Empty<PluginEntry>(), Array.Empty<ConfigSetting>()),
                Path.GetDirectoryName(Program.Fixture("long_run/trace.jsonl"))!);
            var records = (List<TraceRecord>)peer.Trace.Records;
            var scenario = ScenarioFileTests.Parse(steps, ScenarioFileTests.Observer) with { TimeoutS = timeoutS };
            var clocks = new Queue<double>(new[] { 0.0, 0.0, 0.5 });
            bool flown = false;
            int flownAsks = 0;
            JsonElement? Handle(string command, IReadOnlyList<string> args)
            {
                if (command == CommandNames.Hangar && args.Contains($"{CommandArgs.Open}=Sandrift Airbase") && earlyOpens-- > 0)
                {
                    return JsonSerializer.SerializeToElement(new Dictionary<string, object?> { [ReplyFields.Ok] = false, [ReplyFields.Refused] = "ask again", [ReplyFields.Pending] = true });
                }

                if (command == CommandNames.Hangar)
                {
                    flown |= args.Contains($"{CommandArgs.FlyNow}=true");
                    return JsonSerializer.SerializeToElement(new Dictionary<string, object?> { [ReplyFields.Ok] = true });
                }

                if (command != CommandNames.Ready)
                {
                    return null;
                }

                flownAsks += flown ? 1 : 0;
                return JsonSerializer.SerializeToElement(new Dictionary<string, object?>
                {
                    [ReplyFields.Ok] = true, [ReplyFields.Ready] = flown && flownReady, [ReplyFields.Gate] = GateStates.Active, [ReplyFields.Reason] = "no player aircraft yet",
                    [ReplyFields.Mission] = "Escalation", [ReplyFields.MissionGroup] = ReplyFields.BuiltInGroup, [ReplyFields.MissionTimeS] = flown ? 1.0 : clocks.Dequeue(), [ReplyFields.Aircraft] = null,
                    [ReplyFields.Disabled] = Array.Empty<string>(), [ReplyFields.Bound] = flown ? flownBound ?? Array.Empty<string>() : Array.Empty<string>(), [ReplyFields.Plugins] = Array.Empty<string>(),
                    [ReplyFields.Discovered] = Array.Empty<string>(), [ReplyFields.DependencyErrors] = Array.Empty<string>(), [SampleFields.Mods] = Array.Empty<string>(),
                });
            }

            var results = new List<StepResult>();
            double t = 0;
            var interpreter = new Interpreter(scenario, new[] { peer }, clock.GetUtcNow().UtcDateTime.AddSeconds(scenario.TimeoutS),
                () => records.Add(Record(RecordKinds.Sample, t += 0.1, (SampleFields.MissionTimeS, t))), results.Add, () => false, clock, clock.Advance);
            interpreter.Run(p =>
            {
                p.Game = process;
                p.Channel = new TestChannel(clock, (_, _) => { }, process.Id, () => p.Trace.Header is not null, handle: Handle);
                p.Trace.ReadNew();
            });
            return (interpreter, results, clocks, flownAsks);
        }

        string Details(List<StepResult> results) => string.Join("; ", results.Select(r => $"{r.Kind} {r.Outcome} {r.Detail}"));
        var watched = Run(ScenarioFileTests.ObserverCheck);
        Expect(watched.Interpreter.Ready && watched.Clocks.Count == 0, Details(watched.Results));
        ExpectText(watched.Results[0].Detail, "Escalation, observing at mission time 0.5 s");
        Expect(watched.Results.Skip(1).All(r => r.Outcome == Outcome.Pass), Details(watched.Results));

        // An observer binds nothing at ready: a subscribed event after a hangar fly is checked once ready reports the aircraft.
        const string Fly = "{ \"hangar\": { \"open\": \"Sandrift Airbase\" } }, { \"hangar\": { \"fly\": true } }, { \"check\": { \"not\": { \"event\": \"touchdown\" } } }, ";
        var flown = Run(Fly + ScenarioFileTests.ObserverCheck, flownBound: new[] { "damage", "touchdown" });
        Expect(flown.Results.Count == 5 && flown.Results.All(r => r.Outcome == Outcome.Pass) && flown.FlownAsks == 1, Details(flown.Results));

        var unbound = Run(Fly + ScenarioFileTests.ObserverCheck, flownBound: new[] { "damage" });
        ExpectText(Details(unbound.Results.Skip(3).ToList()),
            "gate Inconclusive harness: the steps wait on touchdown, which the plugin couldn't bind (bound: damage; see LogOutput.log)");
        var observedKill = Run("{ \"check\": { \"not\": { \"event\": \"kill\" } } }, " + ScenarioFileTests.ObserverCheck);
        ExpectText(Details(observedKill.Results.Take(1).ToList()),
            "gate Inconclusive harness: the steps wait on kill, which the plugin couldn't bind (bound: ; see LogOutput.log)");

        // A spawn the server refuses never reports the aircraft: an event the later steps read can't be checked as bound, so the run
        // stops; with no event after Fly, the steps go on after the bound and the scenario's own wait reports it.
        var refused = Run(Fly + ScenarioFileTests.ObserverCheck, flownReady: false);
        ExpectText(Details(refused.Results.Skip(3).ToList()),
            "gate Inconclusive harness: no aircraft appeared within 10 s of Fly, so the later steps' events (touchdown) could not be checked as bound");
        Expect(refused.FlownAsks == 21, Details(refused.Results));
        var eventless = Run("{ \"hangar\": { \"open\": \"Sandrift Airbase\" } }, { \"hangar\": { \"fly\": true } }, " + ScenarioFileTests.ObserverCheck, flownReady: false);
        Expect(eventless.Results.Count == 4 && eventless.Results.All(r => r.Outcome == Outcome.Pass) && eventless.FlownAsks == 21, Details(eventless.Results));

        // An open the plugin refuses as pending is asked again until it takes it, and ends the run when that never comes.
        const string Open = "{ \"hangar\": { \"open\": \"Sandrift Airbase\" } }, ";
        var early = Run(Open + ScenarioFileTests.ObserverCheck, earlyOpens: 4);
        Expect(early.Results.Count == 3 && early.Results.All(r => r.Outcome == Outcome.Pass), Details(early.Results));
        var never = Run(Open + ScenarioFileTests.ObserverCheck, earlyOpens: int.MaxValue);
        ExpectText(Details(never.Results.Skip(1).ToList()), "hangar Inconclusive setup: hangar refused for 30 s: ask again");
        var outOfTime = Run(Open + ScenarioFileTests.ObserverCheck, earlyOpens: int.MaxValue, timeoutS: 10);
        ExpectText(Details(outOfTime.Results.Skip(1).ToList()), "hangar Inconclusive harness: the run hit its 10 s timeout");
    }

    static void PluginGate()
    {
        string folder = Path.GetFullPath("build"), other = Path.GetFullPath("build-fork");
        string Dll(string guid) => Path.Combine(folder, guid + ".dll");
        const string dependency = "Could not load [Two 1.0] because it has missing dependencies: absent";
        Verdict Run(string? secondFolder, string? error = null, string? olderFolder = null, bool filtered = false, string? namesakeFolder = null, bool unlisted = false,
            bool brokenCopy = false, bool oldReply = false)
        {
            var clock = new TestClock();
            using var process = Process.GetCurrentProcess();
            var peer = new RunPeer(new PeerSpec("", GroupRules.Host, "clean", [], []), Path.GetDirectoryName(Program.Fixture("long_run/trace.jsonl"))!);
            peer.Entries = [new PluginEntry("build", folder) { Folder = folder, Plugins = [new("one", "1.0"), new("two", "1.0")] }];
            var discovered = new List<object>
            {
                new { guid = "one", path = Dll("one"), plugin = "One 1.0", version = "1.0", process_filtered = false },
                new { guid = "two", path = Dll("two"), plugin = "Two 1.0", version = "1.0", process_filtered = filtered },
            };
            if (olderFolder != null)
            {
                var entry = peer.Entries.Single();
                if (olderFolder == folder)
                    peer.Entries = [entry with { Plugins = [.. entry.Plugins, new("two", "0.9")] }];
                else if (!unlisted)
                    peer.Entries = [entry, new PluginEntry("fork", olderFolder) { Folder = olderFolder, Plugins = [new("two", "0.9")] }];
                discovered.Add(new { guid = "two", path = Path.Combine(olderFolder, "old.dll"), plugin = "Two 0.9", version = "0.9", process_filtered = false });
            }
            if (namesakeFolder != null)
            {
                if (namesakeFolder == folder)
                {
                    var entry = peer.Entries.Single();
                    peer.Entries = [entry with { Plugins = [.. entry.Plugins, new("three", "1.0")] }];
                }
                discovered.Add(new { guid = "three", path = Path.Combine(namesakeFolder, "three.dll"), plugin = "Two 1.0", version = "1.0", process_filtered = false });
            }
            if (brokenCopy)
            {
                var entry = peer.Entries.Single();
                peer.Entries = [entry with { Plugins = [.. entry.Plugins, new("two", "2.0")] }];
            }
            if (oldReply)
                discovered = [new { path = Dll("two"), plugin = "Two 1.0" }];
            var scenario = new Scenario { MissionName = "long_run", Steps = ScenarioFileTests.Parse("""{ "check": { "path": "own.alive", "eq": true } }""").Steps };
            var results = new List<StepResult>();
            var plugins = new List<object> { new { guid = "one", name = "One", path = Dll("one"), version = "1.0", frame_prefixes = Array.Empty<string>() } };
            if (secondFolder != null)
            {
                plugins.Add(new { guid = "two", name = "Two", path = Path.Combine(secondFolder, "two.dll"), version = "1.0", frame_prefixes = Array.Empty<string>() });
            }
            var ready = JsonSerializer.SerializeToElement(new
            {
                ok = true, ready = true, mission = "_agentic long_run", aircraft = "Multirole1", disabled = Array.Empty<string>(), bound = Array.Empty<string>(), plugins,
                discovered, dependency_errors = error is null ? Array.Empty<string>() : new[] { error }, mods = Array.Empty<string>(),
            });
            double t = 0;
            void Tick() => ((List<TraceRecord>)peer.Trace.Records).Add(Record(RecordKinds.Sample, t += 0.1, ("own.alive", true)));
            var interpreter = new Interpreter(scenario, [peer], clock.GetUtcNow().UtcDateTime.AddSeconds(60), Tick, results.Add, () => false, clock, clock.Advance);
            interpreter.Run(p =>
            {
                p.Game = process;
                p.Trace.ReadNew();
                p.Channel = new TestChannel(clock, (_, _) => { }, process.Id, () => true, handle: (command, _) => command == CommandNames.Ready ? ready : null);
            });
            return Verdict.Decide(results, 1, []);
        }

        var missing = Run(null, dependency);
        Expect(missing.Outcome == Outcome.Inconclusive && missing.Reason.Contains("setup:") && missing.Reason.Contains(dependency), missing.ToString());
        ExpectText(Run(null, dependency, olderFolder: folder).Reason, $"setup: build (two): BepInEx reports a missing dependency: {dependency}");
        var superseded = Run(null, dependency, olderFolder: other);
        var unsupported = Run(null, filtered: true);
        var ambiguous = Run(null, dependency, namesakeFolder: folder);
        var mirrored = Run(null, dependency, namesakeFolder: other);
        Expect(superseded.Outcome == Outcome.Inconclusive && superseded.Reason.Contains(dependency), superseded.ToString());
        Expect(unsupported.Outcome == Outcome.Inconclusive && unsupported.Reason.Contains("process filter"), unsupported.ToString());
        ExpectContains(Run(null, olderFolder: other, filtered: true, unlisted: true).Reason, "process filter");
        var filteredAndBroken = Run(null, filtered: true, brokenCopy: true);
        var old = Run(folder, oldReply: true);
        Expect(filteredAndBroken.Outcome == Outcome.Fail && filteredAndBroken.Reason.Contains("two"), filteredAndBroken.ToString());
        Expect(old.Outcome == Outcome.Inconclusive && old.Reason.Contains("harness:") && old.Reason.Contains("older framework"), old.ToString());
        Expect(ambiguous.Outcome == Outcome.Fail && ambiguous.Reason.Contains("Two 1.0"), ambiguous.ToString());
        Expect(mirrored.Outcome == Outcome.Inconclusive && mirrored.Reason.Contains("could belong to another plugin"), mirrored.ToString());
        var shadowed = Run(other);
        Expect(shadowed.Outcome == Outcome.Inconclusive && shadowed.Reason.Contains($"shadowed by {Path.Combine(other, "two.dll")}"), shadowed.ToString());
        var broken = Run(null, "Skipping [One 1.0] because it has a dependency that was not loaded");
        Expect(broken.Outcome == Outcome.Fail && broken.Reason.Contains("two"), broken.ToString());
        Expect(Run(folder).Outcome == Outcome.Pass, "both plugins loaded and the check passed");
    }

    static void SavedLoadoutGate()
    {
        var clock = new TestClock();
        using var process = Process.GetCurrentProcess();
        var peer = new RunPeer(new PeerSpec("", GroupRules.Host, "clean", [], []), Path.GetDirectoryName(Program.Fixture("long_run/trace.jsonl"))!);
        var scenario = new Scenario { MissionName = "long_run", MissionFile = Program.Fixture("saved_loadouts.mission.json"), TimeoutS = 60 };
        var results = new List<StepResult>();
        var requests = new List<string>();
        JsonElement? Handle(string command, IReadOnlyList<string> args)
        {
            if (command != CommandNames.Catalog) return null;
            requests.Add(string.Join(" ", args));
            return JsonSerializer.SerializeToElement(new { ok = true, sets = new[] { 0, 1, 2, 3 } });
        }

        var interpreter = new Interpreter(scenario, new[] { peer }, clock.GetUtcNow().UtcDateTime.AddSeconds(60), () => { }, results.Add, () => false, clock, clock.Advance);
        interpreter.Run(p =>
        {
            p.Game = process;
            p.Channel = new TestChannel(clock, (_, _) => { }, process.Id, () => p.Trace.Header is not null, handle: Handle);
            p.Trace.ReadNew();
        });
        Expect(!interpreter.Ready && results.Single().Outcome == Outcome.Inconclusive && results[0].Detail.StartsWith("setup: aircraft Three"), "the loadout mismatch blocks readiness");
        ExpectText(string.Join("; ", requests), "kind=hardpoints type=mod_jet");
    }

    /// <summary>A drag's next step is sent only once the plugin says its button went up, the bug where a key landed mid-drag.</summary>
    static void InputStepAwaitsRelease()
    {
        const string steps = """
            { "input": { "drag": "200,200", "from": "100,100", "frames": 15 } },
            { "input": { "key": "Space", "press": "tap", "frames": 2 } },
            { "input": { "key": "A", "press": "down" } },
            { "input": { "key": "A", "press": "up" } },
            { "check": { "path": "own.alive", "eq": true } }
            """;
        var inputs = new List<(string Args, double T)>();
        var (_, results, trace) = RunSteps(steps, 1, inputs: inputs);
        Expect(results.All(r => r.Outcome == Outcome.Pass), string.Join("; ", results.Select(r => r.Detail)));
        var ups = trace.Where(r => r.Kind == RecordKinds.Event && r.Text(RecordFields.Name) == EventNames.InputUp).Select(r => r.T).ToList();
        Expect(inputs.Count == 4 && ups.Count == 2, $"{inputs.Count} inputs, {ups.Count} input_up events");
        Expect(inputs[1].T >= ups[0] && inputs[2].T >= ups[1], $"inputs at {string.Join(", ", inputs.Select(i => i.T))}, input_up at {string.Join(", ", ups)}");
        Expect(inputs[3].T == inputs[2].T, $"a down ends at once: up sent at {inputs[3].T}, down at {inputs[2].T}");
        ExpectText(results.First(r => r.Kind == CommandNames.Input).Detail, "input_up: Mouse0");
    }

    static void SpeedSwitches()
    {
        const string steps = "{ \"wait\": { \"path\": \"own.alive\", \"eq\": true }, \"timeout\": 5 }, { \"check\": { \"path\": \"own.alive\", \"eq\": true } }, "
            + "{ \"screenshot\": { \"name\": \"a\" } }, { \"check\": { \"path\": \"own.alive\", \"eq\": true } }";
        var (sent, results, trace) = RunSteps(steps, speed: 4);
        ExpectText(string.Join("; ", sent), "time scale=4; time scale=1; screenshot name=a; time scale=4");
        Expect(results.All(r => r.Outcome == Outcome.Pass), string.Join("; ", results.Select(r => r.Detail)));
        ExpectText(string.Join(" ", SpeedPlan.Switches(trace).Select(s => $"{s.From}>{s.To}")), "1>4 4>1 1>4");
        ExpectText(string.Join("; ", RunSteps(steps, speed: 1).Sent), "screenshot name=a");
    }

    static void EndScreenKeepsItsPause()
    {
        const string steps = "{ \"wait\": { \"path\": \"own.alive\", \"eq\": true }, \"timeout\": 5 }, { \"screenshot\": { \"name\": \"a\" } }, { \"check\": { \"path\": \"own.alive\", \"eq\": true } }";
        var (sent, results, _) = RunSteps(steps, speed: 4, endScreenAfterFirst: true);
        ExpectText(string.Join("; ", sent), "screenshot name=a");
        Expect(results.All(r => r.Outcome == Outcome.Pass), string.Join("; ", results.Select(r => r.Detail)));
    }

    /// <summary>A frozen game writes samples on frames, each at the same sim time and a later wall time.</summary>
    static void FrozenWallClock()
    {
        const string steps = """
            { "wait": { "path": "own.alive", "eq": true }, "timeout": 5 },
            { "freeze": {} },
            { "wait": { "path": "own.alive", "eq": true }, "timeout": 5, "hold": 3 },
            { "screenshot": { "name": "a" } },
            { "unfreeze": {} },
            { "check": { "path": "own.alive", "eq": true }, "for": 1 }
            """;
        var (sent, all, trace) = RunSteps(steps, speed: 4);
        var results = all.Where(r => StepKinds.IsScenarioStep(r.Kind)).ToList();
        Expect(all.All(r => r.Outcome == Outcome.Pass), string.Join("; ", all.Select(r => r.Detail)));
        ExpectText(string.Join("; ", sent), "time scale=4; freeze; screenshot name=a; unfreeze");
        ExpectContains(results[2].Detail, "held 3 s");
        Expect(results[2].T == results[1].T, $"the frozen wait is told at the sim time it froze at, t={results[1].T}, not t={results[2].T}");
        ExpectText(string.Join(" ", SpeedPlan.Switches(trace).Select(s => $"{s.From}>{s.To}")), "1>4 4>0 0>4");
    }

    static void MissingPath()
    {
        const string steps = """
            { "require": { "path": "own.station.ready", "missing": true } },
            { "wait": { "path": "own.station.ready", "missing": true }, "timeout": 1 },
            { "check": { "path": "own.station.ready", "missing": true } }
            """;
        var results = RunBatch(steps, (n, t) => [n is 1 or 3 ? Record(RecordKinds.Sample, t)
            : Record(RecordKinds.Sample, t, ("own.station.ready", false))]);
        ExpectText(string.Join(", ", results.Select(r => $"{r.Kind} {r.Outcome}")), "require Pass, wait Pass, check Fail");
        ExpectContains(results[2].Detail, "own.station.ready false");
    }

    static void ThawAfterFailure()
    {
        const string steps = """
            { "freeze": {} },
            { "require": { "path": "own.alive", "eq": false } },
            { "unfreeze": {} },
            { "check": { "path": "own.alive", "eq": true } }
            """;
        var (sent, results, _) = RunSteps(steps, speed: 1);
        ExpectText(string.Join("; ", sent), "freeze; unfreeze");
        var require = results.Single(r => r.Kind == StepKinds.Require);
        ExpectContains(require.Detail, $"at t={Format.Number(require.T!.Value)}");
        Expect(require.T < 1, $"the frozen require is told at the sim time it froze at, not t={require.T}");
        ExpectText(string.Join(", ", results.Where(r => StepKinds.IsScenarioStep(r.Kind)).Select(r => $"{r.Kind} {r.Outcome}")), "freeze Pass, require Inconclusive");
    }

    static void WatchHandoff()
    {
        const string holds = """
            { "check": { "path": "own.alive", "eq": true }, "for": 1 },
            { "check": { "path": "own.roll_deg", "lt": 30 }, "for": 1 }
            """;
        var excursion = RunBatch(holds, (n, t) => [Record(RecordKinds.Sample, t, ("own.alive", true), ("own.roll_deg", n == 12 ? 45.0 : 0.0))]);
        ExpectText(string.Join(", ", excursion.Select(r => r.Outcome)), "Pass, Fail");
        ExpectContains(excursion[1].Detail, "at t=1.2");

        const string events = """
            { "check": { "event": "mark" }, "within": 1 },
            { "check": { "not": { "event": "mark" } }, "for": 1 }
            """;
        var marked = RunBatch(events, (n, t) => n == 5
            ? [Record(RecordKinds.Sample, t, ("own.alive", true)), Record(RecordKinds.Event, t, (RecordFields.Name, EventNames.Mark))]
            : [Record(RecordKinds.Sample, t, ("own.alive", true))]);
        ExpectText(string.Join(", ", marked.Select(r => r.Outcome)), "Pass, Pass");

        const string record = """
            { "check": { "path": "own.alive", "eq": true } },
            { "record": { "path": "own.alive" }, "label": "alive" }
            """;
        var touched = RunBatch(record, (n, t) => n == 1
            ? [Record(RecordKinds.Sample, t, ("own.alive", true)), Record(RecordKinds.Event, t, (RecordFields.Name, EventNames.HumanInput))]
            : [Record(RecordKinds.Sample, t, ("own.alive", true))]);
        Expect(touched[1].Contaminated, $"a touch after the sample the check decided on, at its time, taints the record: {touched[1].Detail}");

        var vanilla = RunWindow(1, 1, 5, new[] { "host", "bare" }, bare: "bare", bareLog: "NullReferenceException while joining", steps: new[]
        {
            new Step { Kind = StepKinds.Check, On = "bare", HoldS = 5, Condition = new FieldCondition { Path = GroupRules.PeerAlive, Op = Comparator.Eq, Value = true } },
            new Step { Kind = StepKinds.Check, On = "bare", Condition = new NotCondition(new LogCondition { Pattern = new("Exception") }) },
        }).Results.Where(r => StepKinds.IsScenarioStep(r.Kind)).ToList();
        ExpectText(string.Join(", ", vanilla.Select(r => r.Outcome)), "Pass, Fail");
    }

    static void FrozenFrameHandoff()
    {
        const string steps = """
            { "check": { "not": { "event": "mark" } } },
            { "check": { "event": "mark" }, "within": 1 }
            """;
        double frozenT = 0;
        var results = RunBatch(steps, (n, t) =>
        {
            frozenT = n == 1 ? t : frozenT;
            var sample = Record(RecordKinds.Sample, n == 2 ? frozenT : t, ("own.alive", true), (RecordFields.Frame, (double)n));
            return n == 2 ? [sample, Record(RecordKinds.Event, frozenT, (RecordFields.Name, EventNames.Mark), (RecordFields.Frame, 2.0))] : [sample];
        });
        ExpectText(string.Join(", ", results.Select(r => r.Outcome)), "Pass, Pass");
    }

    /// <summary>The missile flies on in sample 1 and is gone from sample 2 on, 0.1 s later.</summary>
    static void TruthHandoff()
    {
        const string steps = """
            { "check": { "path": "own.missiles.count", "eq": 1 } },
            { "check": { "path": "truth.own_missiles.count", "eq": 1 } }
            """;
        TraceRecord Sample(int n, double t) => Record(RecordKinds.Sample, t, ("own.missiles.count", n == 1 ? 1.0 : 0.0), (RecordFields.Frame, (double)n));
        TraceRecord Truth(int n, double t) => Record(RecordKinds.Truth, t, ("truth.own_missiles.count", n == 1 ? 1.0 : 0.0), (RecordFields.Frame, (double)n));
        var together = RunBatch(steps, (n, t) => [Sample(n, t), Truth(n, t)]);
        ExpectText(string.Join(", ", together.Select(r => r.Outcome)), "Pass, Fail");
        Expect(Math.Abs(together[1].T!.Value - together[0].T!.Value - 0.1) < 1e-6, $"one sample apart, not t={together[0].T} and t={together[1].T}");

        // The first read ends between sample 1 and its truth record.
        TraceRecord? late = null;
        var split = RunBatch(steps, (n, t) =>
        {
            TraceRecord[] records = late is null ? [Sample(n, t)] : [late, Sample(n, t)];
            late = Truth(n, t);
            return records;
        }, firstRead: 1);
        ExpectText(string.Join(", ", split.Select(r => r.Outcome)), "Pass, Fail");
    }

    /// <summary>
    /// <paramref name="steps"/> against samples the game writes 0.1 s apart: the first <paramref name="firstRead"/>, from <paramref name="sample"/> by
    /// number and time since the first step began, land in one read inside the first step's window, then one a read.
    /// </summary>
    internal static List<StepResult> RunBatch(string steps, Func<int, double, TraceRecord[]> sample, bool measure = false, int firstRead = 30)
    {
        var clock = new TestClock();
        using var process = Process.GetCurrentProcess();
        var peer = new RunPeer(new PeerSpec("", GroupRules.Host, "clean", Array.Empty<PluginEntry>(), Array.Empty<ConfigSetting>()),
            Path.GetDirectoryName(Program.Fixture("long_run/trace.jsonl"))!);
        var records = (List<TraceRecord>)peer.Trace.Records;
        var scenario = new Scenario { MissionName = "long_run", TimeoutS = 30, Steps = ScenarioFileTests.Parse(steps).Steps, Measure = measure };
        var results = new List<StepResult>();
        Interpreter? interpreter = null;
        int readyTicks = 0, n = 0;
        double t0 = 0;

        // The tick right after the ready gate runs before the first step opens its window; the next is inside it.
        void Tick()
        {
            if (interpreter is not { Ready: true } || ++readyTicks < 2)
            {
                return;
            }

            t0 = readyTicks == 2 ? records[^1].T : t0;
            for (int i = 0; i < (readyTicks == 2 ? firstRead : 1); i++)
            {
                n++;
                records.AddRange(sample(n, t0 + Math.Round(n * 0.1, 3)));
            }
        }

        interpreter = new Interpreter(scenario, new[] { peer }, clock.GetUtcNow().UtcDateTime.AddSeconds(scenario.TimeoutS), Tick, results.Add, () => false, clock, clock.Advance);
        interpreter.Run(p =>
        {
            p.Game = process;
            p.Channel = new TestChannel(clock, (_, _) => { }, process.Id, () => p.Trace.Header is not null);
            p.Trace.ReadNew();
        });
        return results.Where(r => StepKinds.IsScenarioStep(r.Kind)).ToList();
    }

    static void StagingCompletion()
    {
        foreach (string kind in new[] { "check", "require" })
        {
            var failed = RunSteps("{ \"" + kind + "\": { \"path\": \"own.alive\", \"eq\": false } }, { \"screenshot\": { \"name\": \"a\" } }, { \"check\": { \"path\": \"own.alive\", \"eq\": true } }", 1,
                stage: true, finished: i => Expect(i.Ready && !i.Completed, "the ready gate passed but the scene did not complete"));
            Expect(failed.Sent.Count == 0 && failed.Results.Any(r => r.Outcome != Outcome.Pass), "failed staging stops before the screenshot");
        }
        RunSteps("{ \"screenshot\": { \"name\": \"a\" } }, { \"check\": { \"path\": \"own.alive\", \"eq\": true } }", 1,
            stage: true, finished: i => Expect(i.Completed, "successful staging completes after all steps"));
    }

    static void StopBetweenCommands()
    {
        const string first = """{ "check": { "path": "own.alive", "eq": true } }, { "screenshot": { "name": "a" } }""";
        foreach (string steps in new[] { first, first + """, { "screenshot": { "name": "b" } }""" })
        {
            var run = RunSteps(steps, 1, stopAfterScreenshot: true);
            Expect(run.Sent.Count == 1, "only the first screenshot was sent");
            Expect(run.Results.Last().Detail.StartsWith("owner:"), "the stop interrupted execution, not a harness error");
        }
    }

    /// <summary>The single-player scenario <paramref name="steps"/> run at <paramref name="speed"/> against a channel that answers time and screenshot as the plugin does.</summary>
    static (List<string> Sent, List<StepResult> Results, IReadOnlyList<TraceRecord> Trace) RunSteps(string steps, double speed, int vsync = 0, int cap = 1000, bool stage = false, Action<Interpreter>? finished = null,
        double recordingHoldS = 0, bool stopAfterScreenshot = false, string[]? respawnEvents = null, bool endScreenAfterFirst = false,
        List<(string Args, double T)>? inputs = null)
    {
        var clock = new TestClock();
        using var process = Process.GetCurrentProcess();
        var peer = new RunPeer(new PeerSpec("", GroupRules.Host, "clean", Array.Empty<PluginEntry>(), Array.Empty<ConfigSetting>()),
            Path.GetDirectoryName(Program.Fixture("long_run/trace.jsonl"))!);
        var records = (List<TraceRecord>)peer.Trace.Records;
        var scenario = new Scenario { MissionName = "long_run", TimeoutS = respawnEvents == null ? 60 : 90, Steps = ScenarioFileTests.Parse(steps).Steps };
        var sent = new List<string>();
        var results = new List<StepResult>();
        double sampleT = 0, unfreezeTo = 1;
        double? frozenFrom = null;
        bool respawning = false;
        bool videoRecording = false;
        double videoAtS = 0;
        const string videoFile = "videos/clip.rgb";

        double? inputUpAt = null;
        JsonElement? Handle(string command, IReadOnlyList<string> args)
        {
            if (inputs is not null && command == CommandNames.Input)
            {
                inputs.Add((string.Join(" ", args), sampleT));
                if (args.Any(a => a.StartsWith("drag=", StringComparison.Ordinal) || a == "press=tap"))
                    inputUpAt = sampleT + 0.5;
                return JsonSerializer.SerializeToElement(new Dictionary<string, object> { [ReplyFields.Ok] = true, [ReplyFields.Frame] = 100 });
            }

            if (command is not (CommandNames.Respawn or CommandNames.Time or CommandNames.Screenshot or CommandNames.Perf or CommandNames.Video or CommandNames.Freeze or CommandNames.Unfreeze))
            {
                return null;
            }

            sent.Add(string.Join(" ", args.Prepend(command)));
            var reply = new Dictionary<string, object> { [ReplyFields.Ok] = true };
            if (command is CommandNames.Time or CommandNames.Freeze or CommandNames.Unfreeze)
            {
                var latest = records.LastOrDefault(r => r.Kind == RecordKinds.Event && r.Text(RecordFields.Name) == EventNames.TimeScale);
                double from = latest?.Fields[RecordFields.To] is double to ? to : 1.0;
                frozenFrom = command == CommandNames.Freeze ? from : null;
                double scale = command == CommandNames.Time ? double.Parse(args[0][(CommandArgs.Scale.Length + 1)..]) : command == CommandNames.Freeze ? 0 : unfreezeTo;
                unfreezeTo = frozenFrom ?? 1;
                records.Add(Record(RecordKinds.Event, sampleT, (RecordFields.Name, EventNames.TimeScale),
                    (RecordFields.From, from), (RecordFields.To, scale), (RecordFields.By, EventNames.ByAgentic), (RecordFields.WallTime, 600 + clock.Seconds)));
            }
            else if (command == CommandNames.Respawn)
            {
                respawning = true;
                reply[ReplyFields.Accepted] = true;
            }
            else if (command == CommandNames.Perf)
            {
                // Old paced frames must not poison the start of a fresh bracket.
                if (args.Count == 0)
                {
                    records.Add(Record(RecordKinds.Event, sampleT, (RecordFields.Name, EventNames.Frames),
                        (EventFields.Vsync, 1.0), (EventFields.FpsCap, 60.0)));
                }
                else
                {
                    records.Add(Record(RecordKinds.Event, sampleT, (RecordFields.Name, EventNames.Frames),
                        (RecordFields.Label, "cost"), (EventFields.Vsync, (double)vsync), (EventFields.FpsCap, (double)cap)));
                }
            }
            else if (command == CommandNames.Video)
            {
                reply[ReplyFields.File] = videoFile;
                reply[EventFields.Frames] = 30;
                videoRecording = true;
                videoAtS = clock.Seconds;
            }
            else
            {
                string file = "shots/a.png";
                reply[ReplyFields.File] = file;
                records.Add(Record(RecordKinds.Event, sampleT, (RecordFields.Name, EventNames.Screenshot), (EventFields.File, file), (RecordFields.WallTime, 600 + clock.Seconds)));
            }

            return JsonSerializer.SerializeToElement(reply);
        }

        var interpreter = new Interpreter(scenario, new[] { peer }, clock.GetUtcNow().UtcDateTime.AddSeconds(scenario.TimeoutS), () =>
        {
            if (respawning && respawnEvents != null)
            {
                foreach (var name in respawnEvents)
                    records.Add(Record(RecordKinds.Event, sampleT, (RecordFields.Name, name),
                        (CommandArgs.Airbase, "Sandrift Airbase"), (EventFields.Type, "Multirole1"), (ReplyFields.Refused, "hangar busy")));
                respawning = false;
            }
            if (endScreenAfterFirst && results.Count == 1)
            {
                records.Add(Record(RecordKinds.Event, sampleT, (RecordFields.Name, EventNames.MissionEnd), (EventFields.Resolution, EventFields.Victory), (EventFields.MissionTimeS, 120.0)));
                records.Add(Record(RecordKinds.Event, sampleT, (RecordFields.Name, EventNames.TimeScale), (RecordFields.From, 4.0), (RecordFields.To, 0.0), (RecordFields.By, EventNames.ByGame)));
                endScreenAfterFirst = false;
            }
            if (inputUpAt is { } upAt && sampleT >= upAt)
            {
                records.Add(Record(RecordKinds.Event, sampleT, (RecordFields.Name, EventNames.InputUp), (EventFields.Key, "Mouse0")));
                inputUpAt = null;
            }
            if (videoRecording && clock.Seconds < videoAtS + recordingHoldS)
            {
                return;
            }

            if (videoRecording)
            {
                records.Add(Record(RecordKinds.Event, sampleT, (RecordFields.Name, EventNames.Video), (EventFields.File, videoFile), (EventFields.Stopped, "test capture failed")));
                videoRecording = false;
            }
            records.Add(Record(RecordKinds.Sample, sampleT += frozenFrom is null ? 0.1 : 0, ("own.alive", true), (RecordFields.WallTime, 600 + clock.Seconds)));
        }, results.Add, () => false, clock, clock.Advance, speed, stage,
            operatorStop: () => stopAfterScreenshot && results.Any(r => r.Kind == CommandNames.Screenshot) ? Session.OperatorStop(Program.Fixture("queue/stopped"), null) : null);
        interpreter.Run(p =>
        {
            p.Game = process;
            p.Channel = new TestChannel(clock, (_, _) => { }, process.Id, () => p.Trace.Header is not null, handle: Handle);
            p.Trace.ReadNew();
            if (respawnEvents != null)
                records.Add(Record(RecordKinds.Event, 0, (RecordFields.Name, EventNames.Respawned)));
        });
        Expect(interpreter.Ready, string.Join("; ", results.Select(r => r.Detail)));
        finished?.Invoke(interpreter);
        return (sent, results, records);
    }

    static void LongWindows()
    {
        foreach (var names in new[] { new[] { "" }, new[] { "host", "client" } })
        {
            var run = RunWindow(1, 1, 700, names);
            Expect(run.Results.All(r => r.Outcome == Outcome.Pass), string.Join("; ", run.Results.Select(r => r.Detail)));
            foreach (string name in names)
            {
                Expect(run.Sent.Where(s => s.Peer == name).Select(s => (s.Command, s.WallS)).SequenceEqual(new[]
                {
                    (CommandNames.Ready, 0.0), (CommandNames.Ping, 240.0), (CommandNames.Ping, 480.0),
                }), $"{name}: ready once, then two keepalives during the 700 s window");
            }
        }

        var bare = RunWindow(1, 1, 500, new[] { "host", "client", "bare" }, bare: "bare");
        Expect(bare.Results.All(r => r.Outcome == Outcome.Pass), string.Join("; ", bare.Results.Select(r => r.Detail)));
        Expect(!bare.Sent.Any(s => s.Peer == "bare"), "the bare peer receives no command");
        foreach (string name in new[] { "host", "client" })
        {
            Expect(bare.Sent.Where(s => s.Peer == name && s.Command == CommandNames.Ping).Select(s => s.WallS).SequenceEqual(new[] { 240.0, 480.0 }),
                "keepalives reach " + name + " while the current step reads the bare peer");
        }
    }

    static void SampleGaps()
    {
        foreach (var (hz, interval, expected) in new[]
        {
            (1, 1.0, Outcome.Pass), (1, 3.0, Outcome.Pass), (1, 4.0, Outcome.Inconclusive),
            (10, 0.2, Outcome.Pass), (10, 0.4, Outcome.Inconclusive), (100, 0.2, Outcome.Pass), (100, 0.4, Outcome.Inconclusive),
        })
        {
            var step = RunWindow(hz, interval, 6, new[] { "" }).Results.Last();
            Expect(step.Outcome == expected, $"{hz} Hz with {interval} s gaps: {step.Outcome}, {step.Detail}");
            if (expected == Outcome.Inconclusive)
            {
                Expect(step.Detail.StartsWith("harness: sample gap of ", StringComparison.Ordinal), step.Detail);
            }
        }
    }

    static void AcceleratedWindows()
    {
        foreach (bool truth in new[] { false, true })
        {
            var run = RunWindow(10, 0.1, 6, new[] { "" }, scale: 4, truth: truth);
            var step = run.Results.Last();
            Expect(step.Outcome == Outcome.Pass, step.Detail);
            ExpectText(Format.Number(step.T!.Value), "6.4");
            ExpectText(Format.Number(run.Clock.Seconds), "1.6");
            var gap = RunWindow(10, 0.4, 6, new[] { "" }, scale: 4, truth: truth).Results.Last();
            Expect(gap.Outcome == Outcome.Inconclusive, gap.Detail);
            ExpectContains(gap.Detail, "harness: sample gap of 1.6 s after t=0");

            var resumed = RunWindow(10, 0.1, 6, new[] { "" }, scale: 4, truth: truth, resumeAtS: 0.15).Results.Last();
            Expect(resumed.Outcome == Outcome.Pass, resumed.Detail);
            var resumedGap = RunWindow(10, 0.4, 6, new[] { "" }, scale: 4, truth: truth, resumeAtS: 0.1).Results.Last();
            Expect(resumedGap.Outcome == Outcome.Inconclusive, resumedGap.Detail);
            ExpectContains(resumedGap.Detail, "harness: sample gap of 0.7 s after t=0");
        }

        var paused = RunWindow(10, 0.1, 6, new[] { "" }, scale: 0).Results.Last();
        ExpectContains(paused.Detail, "harness: sim time stopped at t=0 for 5 s");
        var slow = RunWindow(10, 0.1, 20, new[] { "" }, scale: 0.5);
        Expect(slow.Results.Last().Outcome == Outcome.Inconclusive, slow.Results.Last().Detail);
        ExpectContains(slow.Results.Last().Detail, "the run hit its 30 s timeout");
    }

    static void OwnerStopsKeepalives()
    {
        var run = RunWindow(1, 1, 700, new[] { "host", "client", "bare" }, bare: "bare", takeoverS: 300);
        Expect(run.Results.Last().Outcome == Outcome.Inconclusive && run.Results.Last().Detail.StartsWith("owner:", StringComparison.Ordinal),
            string.Join("; ", run.Results.Select(r => r.Detail)));
        Expect(run.Clock.Seconds >= 710, "the runner keeps tracing through its deadline after takeover");
        Expect(run.Sent.Where(s => s.Command == CommandNames.Ping).Select(s => s.WallS).SequenceEqual(new[] { 240.0, 240.0 }),
            "the keepalive due at 480 s must not override the owner's control");
    }

    static void TakeoverHandBack()
    {
        var run = RunWindow(1, 1, 700, new[] { "" }, takeoverS: 300, handBackS: 400);
        ExpectText(run.Results.Last().Detail, "owner: taken over by the player at mission time 295 s (t=300) with F6, so the steps from there did not run and the run"
            + " can't PASS or FAIL; story.md tells what the player did; run the scenario again for a verdict");
        Expect(run.Clock.Seconds is >= 400 and < 402, $"the runner stops waiting once the owner hands back, not at its deadline (stopped at {run.Clock.Seconds} s)");
    }

    static void StartupKeepalives()
    {
        var run = RunWindow(1, 1, 400, new[] { "host", "client" }, delayedClient: true);
        Expect(run.Results.All(r => r.Outcome == Outcome.Pass), string.Join("; ", run.Results.Select(r => r.Detail)));
        Expect(run.Sent.Where(s => s.Peer == "host").Select(s => (s.Command, s.WallS)).SequenceEqual(new[]
        {
            (CommandNames.Ready, 0.0), (CommandNames.Ping, 240.0), (CommandNames.Ping, 480.0),
        }), "the host stays alive while the client boots");
        Expect(run.Sent.Where(s => s.Peer == "client").Select(s => (s.Command, s.WallS)).SequenceEqual(new[]
        {
            (CommandNames.Ready, 250.0), (CommandNames.Ping, 480.0),
        }), "the client's command listener receives nothing before its header at 250 s");
    }

    static void DroppedPing()
    {
        var run = RunWindow(1, 1, 700, new[] { "" }, dropPingS: 240);
        Expect(run.Results.All(r => r.Outcome == Outcome.Pass), string.Join("; ", run.Results.Select(r => r.Detail)));
        Expect(run.Sent.Where(s => s.Command == CommandNames.Ping).Select(s => s.WallS).SequenceEqual(new[] { 480.0 }), "the keepalive after the dropped one");
    }

    static void ClientDamage()
    {
        var hit = new Step { On = "client", Kind = CommandNames.Act, Args = ["damage=engine_L", "amount=0.2"] };
        var run = RunWindow(1, 1, 5, ["host", "client"], steps: [hit]);
        Expect(run.Results.Last().Outcome == Outcome.Pass, run.Results.Last().Detail);
        var sent = run.Sent.Single(s => s.Command.StartsWith("ai "));
        ExpectText($"{sent.Peer} {sent.Command}", "host ai damage=engine_L amount=0.2 unit=client_jet");

        var interrupted = RunWindow(1, 1, 5, ["host", "client"], steps: [hit], takeoverS: 1, handBackS: 2);
        Expect(interrupted.Results.Last().Outcome == Outcome.Inconclusive && !interrupted.Sent.Any(s => s.Command.StartsWith("ai ")),
            "a takeover on the client's first sample must stop the host damage command");
    }

    static void AnotherRunsLog()
    {
        var none = new Step { On = "host", Kind = StepKinds.Check, Condition = new NotCondition(new LogCondition { Pattern = new Regex("Exception"), Since = ConditionScope.Launch }) };
        var result = RunWindow(1, 1, 30, ["host"], steps: [none], bepInExLog: Fixture("startup.LogOutput.log")).Results.Last();
        ExpectText(result.Outcome.ToString(), "Inconclusive");
        ExpectContains(result.Detail, "harness: ");
        ExpectContains(result.Detail, "LogOutput.log could not be read");

        var dead = new FieldCondition { Path = "own.alive", Op = Comparator.Eq, Value = false };
        var both = none with { Condition = new AllCondition([none.Condition!, dead]) };
        var missed = RunWindow(1, 1, 30, ["host"], steps: [both], bepInExLog: Fixture("startup.LogOutput.log")).Results.Last();
        Expect(missed.Outcome == Outcome.Fail, "a part that is false whatever the log says still fails the check: " + missed.Detail);
    }

    static void ClientLogAfterHostCommand()
    {
        var flies = new FieldCondition { Path = "own.alive", Op = Comparator.Eq, Value = true };
        var click = new Step { On = "host", Kind = CommandNames.Act, Args = ["map=open"] };
        var hostFlies = new Step { On = "host", Kind = StepKinds.Require, HoldS = 15, Condition = flies };
        Step[] Steps(params Step[] host) =>
        [
            new Step { On = "client", Kind = StepKinds.Require, Condition = flies },
            .. host,
            new Step { On = "client", Kind = StepKinds.Require, DeadlineS = 3, Condition = new LogCondition { Pattern = new Regex("snapshot applied") } },
        ];

        var after = RunWindow(1, 1, 30, ["host", "client"], clientLog: LoadTrace("group_client_log/trace.jsonl"), steps: Steps(click, hostFlies));
        Expect(after.Results.Last().Outcome == Outcome.Pass, after.Results.Last().Detail);
        ExpectText(after.Results.Last().Detail, "log [Info NO Map Overhaul] Network 16.087s: peer 1: snapshot applied; seq=2; shapes=1; receivedTotal=1. at t=11.82");

        var before = RunWindow(1, 1, 30, ["host", "client"], clientLog: LoadTrace("group_client_log/trace.jsonl"), steps: Steps(hostFlies, click));
        Expect(before.Results.Last().Outcome == Outcome.Inconclusive, before.Results.Last().Detail);
        ExpectText(before.Results.Last().Detail, "setup: require not met: no log line /snapshot applied/ since t=17 at t=20");

        var clientFlies = new Step { On = "client", Kind = StepKinds.Require, Condition = flies };
        var used = RunWindow(1, 1, 30, ["host", "client"], clientLog: LoadTrace("group_client_log/trace.jsonl"), steps: Steps(click, clientFlies, hostFlies, click));
        Expect(used.Results.Last().Outcome == Outcome.Inconclusive, "a client step uses up the window a host command opened: " + used.Results.Last().Detail);

        var clientClick = new Step { On = "client", Kind = CommandNames.Act, Args = ["map=open"] };
        var ownCommand = RunWindow(1, 1, 30, ["host", "client"], clientLog: LoadTrace("group_client_log/trace.jsonl"), steps: Steps(click, hostFlies, clientClick));
        Expect(ownCommand.Results.Last().Outcome == Outcome.Inconclusive && ownCommand.Results.Last().Detail.StartsWith("setup: require not met: no log line /snapshot applied/ since t="), "a client command opens its own window, not the host's: " + ownCommand.Results.Last().Detail);

        var shortHold = new Step { On = "host", Kind = StepKinds.Require, HoldS = 9, Condition = flies };
        var damage = new Step { On = "client2", Kind = CommandNames.Act, Args = ["damage=engine_L", "amount=0.2"] };
        var waited = RunWindow(1, 1, 30, ["host", "client", "client2"], clientLog: LoadTrace("group_client_log/trace.jsonl"), steps: Steps(shortHold, damage));
        Expect(waited.Results.Last().Outcome == Outcome.Inconclusive && waited.Results.Last().Detail.StartsWith("setup: require not met: no log line /snapshot applied/ since t="), "a line logged while client damage waits for its sample is before the command: " + waited.Results.Last().Detail);
    }

    static (List<StepResult> Results, List<(string Peer, string Command, double WallS)> Sent, TestClock Clock) RunWindow(
        int hz, double sampleEveryS, double holdS, string[] names, string? bare = null, double? takeoverS = null, bool delayedClient = false, double? dropPingS = null,
        double scale = 1, bool truth = false, double? resumeAtS = null, double? handBackS = null, IReadOnlyList<Step>? steps = null, string? bareLog = null,
        IReadOnlyList<TraceRecord>? clientLog = null, string bepInExLog = "")
    {
        var clock = new TestClock();
        var sent = new List<(string Peer, string Command, double WallS)>();
        using var process = Process.GetCurrentProcess();
        var peers = names.Select(name => new RunPeer(new PeerSpec(name, name == names[0] ? GroupRules.Host : GroupRules.Client,
            name == bare ? GroupRules.Bare : "clean", Array.Empty<PluginEntry>(), Array.Empty<ConfigSetting>()),
            Path.GetDirectoryName(Program.Fixture(delayedClient && name == names[1] ? "long_run_delayed/trace.jsonl" : "long_run/trace.jsonl"))!) { BepInExLog = bepInExLog }).ToList();
        var scenario = new Scenario
        {
            MissionName = "long_run", TimeoutS = holdS + (delayedClient ? 300 : 10), SampleHz = hz,
            Steps = steps ?? new[] { new Step { Kind = StepKinds.Check, On = bare ?? names[0], Label = "long window", HoldS = holdS,
                Condition = new FieldCondition { Path = truth ? "truth.units.own.alive" : bare is null ? "own.alive" : GroupRules.PeerAlive, Op = Comparator.Eq, Value = true } } },
        };
        var results = new List<StepResult>();
        double nextSample = sampleEveryS;
        bool tookOver = false;
        bool resumed = false;
        void Tick()
        {
            if (delayedClient && clock.Seconds >= 250 && peers[1].Trace.Header is null)
            {
                ((List<TraceRecord>)peers[1].Trace.Records).AddRange(LoadTrace("long_run/trace.jsonl"));
            }

            while (clock.Seconds + 1e-9 >= nextSample)
            {
                double sampleT = resumeAtS is { } sampleAt ? Math.Min(nextSample, sampleAt) * scale + Math.Max(0, nextSample - sampleAt) : nextSample * scale;
                foreach (var peer in peers.Where(p => p.Game is not null && (p.Bare || p.Trace.Header is not null)))
                {
                    if (!resumed && resumeAtS is { } resume && nextSample >= resume)
                    {
                        ((List<TraceRecord>)peer.Trace.Records).Add(Record(RecordKinds.Event, resume * scale,
                            (RecordFields.Name, EventNames.TimeScale), (RecordFields.From, scale), (RecordFields.To, 1.0), (RecordFields.By, EventNames.ByAgentic)));
                    }

                    if (clientLog is not null && peer == peers[1] && sampleT >= clientLog[0].T)
                    {
                        ((List<TraceRecord>)peer.Trace.Records).AddRange(clientLog);
                        clientLog = null;
                    }

                    if (bareLog is not null && peer.Bare)
                    {
                        ((List<TraceRecord>)peer.Trace.Records).Add(Record(RecordKinds.Log, Math.Round(sampleT, 3), (RecordFields.Text, bareLog)));
                        bareLog = null;
                    }

                    ((List<TraceRecord>)peer.Trace.Records).Add(Record(truth ? RecordKinds.Truth : RecordKinds.Sample, Math.Round(sampleT, 3),
                        ("own.alive", true), ("own.name", peer.Name + "_jet"), ("truth.units.own.alive", true), (GroupRules.PeerAlive, true), (GroupRules.Net + "." + GroupRules.Players, (double)names.Length)));
                }

                resumed |= resumeAtS is { } resumedAt && nextSample >= resumedAt;
                nextSample += sampleEveryS;
            }

            if (!tookOver && takeoverS is { } at && clock.Seconds >= at)
            {
                ((List<TraceRecord>)peers[0].Trace.Records).Add(Record(RecordKinds.Event, clock.Seconds,
                    (RecordFields.Name, EventNames.OwnerTakeover), handBackS is null ? (EventFields.Button, "hold") : (EventFields.TakeoverKey, "F6"), (EventFields.MissionTimeS, clock.Seconds - 5)));
                tookOver = true;
            }

            if (tookOver && handBackS is { } back && clock.Seconds >= back)
            {
                ((List<TraceRecord>)peers[0].Trace.Records).Add(Record(RecordKinds.Event, clock.Seconds,
                    (RecordFields.Name, EventNames.OwnerReturn), (EventFields.TakeoverKey, "F6"), (EventFields.MissionTimeS, clock.Seconds - 5)));
                handBackS = null;
            }
        }

        var interpreter = new Interpreter(scenario, peers, clock.GetUtcNow().UtcDateTime.AddSeconds(scenario.TimeoutS), Tick,
            results.Add, () => false, clock, clock.Advance);
        interpreter.Run(peer =>
        {
            if (delayedClient && peer == peers[1])
            {
                clock.Advance(230000);
            }

            peer.Game = process;
            peer.Channel = peer.Bare ? null : new TestChannel(clock, (command, time) => sent.Add((peer.Name, command, time)), process.Id, () => peer.Trace.Header is not null, dropPingS,
                (command, args) =>
                {
                    if (command is not (CommandNames.Ai or CommandNames.Act)) return null;
                    sent.Add((peer.Name, $"{command} {string.Join(" ", args)}", clock.Seconds));
                    return JsonSerializer.SerializeToElement(new { ok = true });
                });
            peer.Trace.ReadNew();
            if (scale != 1)
            {
                ((List<TraceRecord>)peer.Trace.Records).Add(Record(RecordKinds.Event, 0,
                    (RecordFields.Name, EventNames.TimeScale), (RecordFields.From, 1.0), (RecordFields.To, scale), (RecordFields.By, EventNames.ByAgentic)));
            }
        });
        Expect(interpreter.Ready, string.Join("; ", results.Select(r => r.Detail)));
        return (results, sent, clock);
    }

    sealed class TestClock : TimeProvider
    {
        long ticks;
        public double Seconds => ticks / (double)TimeSpan.TicksPerSecond;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(ticks);
        public void Advance(int milliseconds) => ticks += milliseconds * TimeSpan.TicksPerMillisecond;
    }

    sealed class TestChannel(TestClock clock, Action<string, double> sent, int pid, Func<bool> listening, double? dropPingS = null,
        Func<string, IReadOnlyList<string>, JsonElement?>? handle = null) : Channel(0)
    {
        public override JsonElement Send(string command, IReadOnlyList<string> args, int timeoutMs = 15000)
        {
            if (handle?.Invoke(command, args) is { } handled)
            {
                return handled;
            }

            Expect(args.Count == 0, "ready and ping take no arguments");
            if (!listening())
            {
                throw new IOException("the command listener is not up before the trace header");
            }

            if (command == CommandNames.Ping && clock.Seconds == dropPingS)
            {
                throw new IOException("no answer within the ping's timeout");
            }

            sent(command, clock.Seconds);
            return JsonSerializer.SerializeToElement(new
            {
                ok = true, ready = true, pid, mission = "_agentic long_run", aircraft = "Multirole1", disabled = Array.Empty<string>(),
                bound = Array.Empty<string>(), plugins = Array.Empty<string>(), discovered = Array.Empty<string>(), dependency_errors = Array.Empty<string>(), mods = Array.Empty<string>(),
            });
        }
    }

    static void CommandWindows()
    {
        Step Kind(string kind) => new() { Kind = kind };
        int? window = null;
        var opened = new List<int?>();
        foreach (var (step, from) in new[] { (Kind(CommandNames.Config), 10), (Kind(CommandNames.Spawn), 12), (Kind(CommandNames.Restart), 15), (Kind(CommandNames.Spawn), 30),
            (Kind(StepKinds.Check), 31), (Kind(CommandNames.Mark), 40) })
        {
            window = Interpreter.CommandWindow(step, window, from);
            opened.Add(window);
        }

        ExpectText(string.Join(" ", opened.Select(w => w?.ToString() ?? "-")), "10 10 15 15 - 40");
    }

    const string Fixture = "com.baanish.nuclearoption.agenticfixture";

    static readonly string[] Modes = { "None", "Enabled", "Alpha", "Canvas", "OffScreen", "CrossFade" };

    /// <summary>
    /// The fixture mod's settings as Act.Config answers for them: Hide, an enum the game holds as <paramref name="hide"/>, and
    /// Label, a string it holds as SEEDED. Every call that carries a value must be a dry run, since the gate may only ask.
    /// </summary>
    static Func<IReadOnlyList<string>, JsonElement> Game(string hide) => args =>
    {
        var a = args.ToDictionary(x => x[..x.IndexOf('=')], x => x[(x.IndexOf('=') + 1)..]);
        Expect(!a.ContainsKey(CommandArgs.Value) || a.ContainsKey(CommandArgs.DryRun), "the gate sent a set: " + string.Join(" ", args));
        string key = a[CommandArgs.Section] + "/" + a[CommandArgs.Key];
        string? value = a.GetValueOrDefault(CommandArgs.Value);
        string? held = key == "Fixture/Hide" ? value is null ? hide : Modes.FirstOrDefault(m => m.Equals(value, StringComparison.OrdinalIgnoreCase))
            : key == "Fixture/Label" ? value ?? "SEEDED" : null;
        string reply = a[CommandArgs.Guid] != Fixture ? Refusal($"guid={a[CommandArgs.Guid]} is not a loaded plugin (loaded: {Fixture})")
            : key is not ("Fixture/Hide" or "Fixture/Label") ? Refusal($"{Fixture} has no setting section={a[CommandArgs.Section]} key={a[CommandArgs.Key]} (settings: Fixture/Hide, Fixture/Label)")
            : held is null ? Refusal($"value={value} is not a HideMode: Requested value '{value}' was not found.")
            : JsonSerializer.Serialize(new Dictionary<string, object> { [ReplyFields.Ok] = true, [ReplyFields.Value] = held, [ReplyFields.Type] = "HideMode" });
        return JsonDocument.Parse(reply).RootElement.Clone();
    };

    static string Refusal(string why) => JsonSerializer.Serialize(new Dictionary<string, object> { [ReplyFields.Ok] = false, [ReplyFields.Refused] = why });

    /// <summary>A mirror scenario, so lint leaves every GUID to the gate, with these seeds over Fixture and this config step's Hide value.</summary>
    static Scenario WithConfig(string seeds, string stepHide = "Alpha") => ScenarioFile.Parse(
        $"{{ \"mission\": \"airborne\", \"config\": {{ {seeds} }}, \"steps\": [ {{ \"config\": {{ \"guid\": \"{Fixture}\", \"section\": \"Fixture\", \"key\": \"Hide\", \"value\": \"{stepHide}\" }} }},"
        + " { \"check\": { \"path\": \"own.alt_msl_m\", \"gt\": 100 } } ] }", Templates, "config", Templates);

    static void UntestedExpectedError()
    {
        var scenario = ScenarioFileTests.Parse("{ \"check\": { \"path\": \"own.alive\", \"eq\": true } }") with
        {
            ExpectedErrors = new[] { new ExpectedError("My Mod", "boom", 1), new ExpectedError("Other Mod", "bang", 1) },
        };
        var loaded = new[] { ("My Mod", "com.example.mymod", new[] { "MyMod." }), ("Other Mod", "com.example.othermod", new[] { "OtherMod." }) };
        Expect(Interpreter.UntestedExpectedError(scenario, new[] { "My Mod", "Other Mod" }, loaded) is null, "both sources are under test");
        ExpectText(Interpreter.UntestedExpectedError(scenario, new[] { "My Mod" }, loaded) ?? "",
            "setup: expected_errors source \"Other Mod\" is no plugin under test (a plugin's name, as in its BepInPlugin attribute; under test: My Mod)");
        ExpectText(Interpreter.UntestedExpectedError(scenario, Array.Empty<string>(), loaded) ?? "",
            "setup: expected_errors source \"My Mod\" is no plugin under test (a plugin's name, as in its BepInPlugin attribute; under test: none)");
        ExpectText(Interpreter.UntestedExpectedError(scenario, new[] { "My Mod", "Other Mod" }, loaded.Append(("My Mod", "com.fork.mymod", new[] { "MyModFork." }))) ?? "",
            "setup: expected_errors source \"My Mod\" is the name of more than one loaded plugin (com.example.mymod, com.fork.mymod), and its lines carry only the name, so they can't be counted for either");
    }

    static void UnknownLogSource()
    {
        static string Log(string source) => $"{{ \"log\": \"^ready$\", \"source\": \"{source}\" }}";
        static string LogValue(string source, string tail = "\"gt\": 0") => $"{{ \"log_value\": {{ \"match\": \"^n=(\\\\d+)$\", \"source\": \"{source}\", {tail} }} }}";
        static string? Problem(string steps, string top = ScenarioFileTests.Top) =>
            Interpreter.UnknownLogSource(ScenarioFileTests.Parse(steps + ", { \"check\": { \"path\": \"own.alive\", \"eq\": true } }", top), new[] { "F-204 Icarus II", "BepInEx" });

        foreach (string known in new[] { "F-204 Icarus II", "BepInEx", "Unity Log", Protocol.PluginName })
        {
            Expect(Problem($"{{ \"check\": {Log(known)} }}, {{ \"check\": {LogValue(known)} }}") is null, $"{known}: a loaded plugin, a source the trace logged from, Unity Log and the framework pass");
        }

        Expect(Problem("{ \"check\": { \"log\": \"^ready$\" } }") is null, "a log condition with no source names nothing to refuse");

        string refusal(string source) => $"setup: log source \"{source}\" is none the game logs from (a plugin's name, as in its BepInPlugin attribute, or \"Unity Log\"; "
            + "known: BepInEx, F-204 Icarus II, NO Agentic Framework, Unity Log)";
        string bad = "F-240 Icarus II";
        ExpectText(Problem($"{{ \"check\": {{ \"not\": {Log(bad)} }} }}") ?? "", refusal(bad));
        ExpectText(Problem($"{{ \"check\": {{ \"all\": [ {Log("BepInEx")}, {LogValue(bad)} ] }} }}") ?? "", refusal(bad));
        ExpectText(Problem($"{{ \"log\": \"^ready$\", \"source\": \"{bad}\", \"timeout\": 5 }}") ?? "", refusal(bad));
        ExpectText(Problem($"{{ \"mark\": {{ \"label\": \"ab\" }} }}, {{ \"record\": {LogValue(bad, "\"since\": \"ab\"")} }}", ScenarioFileTests.Top + " \"measure\": true,") ?? "", refusal(bad));
    }

    static void ConfigGate()
    {
        string seeded = $"\"{Fixture}\": {{ \"Fixture\": {{ \"Hide\": \"alpha\", \"Label\": \"SEEDED\" }} }}";
        Expect(Interpreter.ConfigProblem(WithConfig(seeded), Game(hide: "Alpha")) is null, "a seed BepInEx read case-blind, and a step whose value converts");

        ExpectText(Interpreter.ConfigProblem(WithConfig($"\"{Fixture}\": {{ \"Fixture\": {{ \"hide\": \"Alpha\" }} }}"), Game("None")) ?? "",
            $"setup: config.{Fixture}.Fixture.hide: {Fixture} has no setting section=Fixture key=hide (settings: Fixture/Hide, Fixture/Label)");
        ExpectText(Interpreter.ConfigProblem(WithConfig("\"com.example.mymod\": { \"General\": { \"Enabled\": true } }"), Game("None")) ?? "",
            $"setup: config.com.example.mymod.General.Enabled: guid=com.example.mymod is not a loaded plugin (loaded: {Fixture})");
        ExpectText(Interpreter.ConfigProblem(WithConfig($"\"{Fixture}\": {{ \"Fixture\": {{ \"Hide\": \"Alpah\" }} }}"), Game("None")) ?? "",
            $"setup: config.{Fixture}.Fixture.Hide: value=Alpah is not a HideMode: Requested value 'Alpah' was not found.");
        ExpectText(Interpreter.ConfigProblem(WithConfig(seeded), Game(hide: "None")) ?? "",
            $"setup: config.{Fixture}.Fixture.Hide is \"None\" in game, not the seeded \"Alpha\": the mod clamped or changed it");
        ExpectText(Interpreter.ConfigProblem(WithConfig(seeded, stepHide: "Fade"), Game(hide: "Alpha")) ?? "",
            $"setup: the config step guid={Fixture} section=Fixture key=Hide value=Fade: value=Fade is not a HideMode: Requested value 'Fade' was not found.");
        var slices = ScenarioFile.Parse($"{{ \"mission\": \"airborne\", \"steps\": [ {{ \"slices\": {{ \"guid\": \"{Fixture}\", \"section\": \"Fixture\", \"key\": \"Hide\", \"on\": \"Alpha\","
            + " \"off\": \"Fade\", \"count\": 4, \"slice_s\": 1, \"settle_s\": 0 } }, { \"check\": { \"path\": \"own.alt_msl_m\", \"gt\": 100 } } ] }", Templates, "slices", Templates);
        ExpectText(Interpreter.ConfigProblem(slices, Game(hide: "None")) ?? "", "setup: the slices step Hide on=Alpha off=Fade: value=Fade is not a HideMode: Requested value 'Fade' was not found.");
    }
}
