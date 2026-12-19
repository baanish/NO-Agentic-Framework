using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// Runs a scenario against the live game: waits for the trace header, applies the ready gate, sends command steps, and
/// decides each wait and check on sim time from the trace (decision 4). Every way a window can fail to decide (the game
/// exits, sim time stops, the run times out, samples go missing) ends INCONCLUSIVE, never FAIL or PASS. A group's peers each
/// pass their gate in turn as they launch, the host first, and each step runs against its own peer. At a <paramref name="speed"/>
/// above 1 it switches the game's time scale between steps as <see cref="SpeedPlan.ScaleDuring"/> says, through the <c>time</c> command.
/// </summary>
public sealed class Interpreter(Scenario scenario, IReadOnlyList<RunPeer> peers, DateTime deadline, Action tick, Action<StepResult> report, Func<bool> cancelled,
    TimeProvider? timeProvider = null, Action<int>? sleep = null, double speed = 1, bool stage = false, double? readyTimeoutS = null,
    Func<StepResult?>? operatorStop = null, Action<string>? onHudUnits = null)
{
    const double StallS = 5, HeaderTimeoutS = 60, ScreenshotTimeoutS = 10, RestartTimeoutS = 60;

    void CheckStop()
    {
        if (operatorStop?.Invoke() is not null) throw new OperationCanceledException();
    }

    /// <summary>
    /// How long an observer's <c>hangar fly=true</c> waits for ready to report the aircraft before its events are checked. An
    /// accepted spawn has its aircraft within a second (0.35 s in examples/hangar/take_an_aircraft), and a spawn the server
    /// refuses never does: at the bound the run ends INCONCLUSIVE when a later step names a subscribed event, and otherwise
    /// goes on to the scenario's own wait on own.alive, which reports that refusal.
    /// </summary>
    const double FlyReadyTimeoutS = 10;

    /// <summary>120 s from launch, or a run --join's whole timeout, since its client waits at the menu for a host to come up.</summary>
    readonly double ReadyTimeoutS = readyTimeoutS ?? 120;
    const int PollMs = 50;

    readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    long keepAliveAt = (timeProvider ?? TimeProvider.System).GetTimestamp();
    DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>The peer the gate or step being run is against: a single-player run's one, a group's host unless a step's "on" names another.</summary>
    RunPeer current = peers[0];

    /// <summary>
    /// Each peer's trace position when the first command on another peer since its own last step was sent: its next step's events
    /// and log lines start there unless that step is a command, which opens its own window, so a line a client logs in reply to
    /// the host's click before the client's step begins still counts, and one logged before the click does not. Unlike a command
    /// window on one peer, the other peer's watch steps between keep it open.
    /// </summary>
    readonly Dictionary<RunPeer, int> othersCommandFrom = new();

    Channel channel => current.Channel!;

    TraceFile trace => current.Trace;

    Process game => current.Game!;

    /// <summary>What each record step read, in order, for verdict.json.</summary>
    public List<RecordedValue> Records { get; } = new();

    /// <summary>The ready gate passed: the mission runs with the player aircraft in it.</summary>
    public bool Ready { get; private set; }

    /// <summary>The step loop reached its end and pending videos were processed; the caller must also check every result.</summary>
    public bool Completed { get; private set; }

    /// <summary>Sim time from the first step's start to the last step's end, the span outside touches are judged over.</summary>
    public double? FirstStepT { get; private set; }

    public double? LastStepT { get; private set; }

    /// <summary>The owner's first takeover in the host's window (the takeover key, or a button on the panel) and its position in the host's trace, once seen.</summary>
    TraceRecord? takeover;
    int takeoverAt, takeoverScan;

    /// <summary>The owner has taken the run over, so the runner leaves the game window's focus alone.</summary>
    public bool TakenOver => takeover is not null;

    /// <summary>
    /// Runs the steps in order until one ends INCONCLUSIVE. Each step reads only records written after it began, located by
    /// position in the trace, since a pause gives every record the same t, or after a watch step on the same peer, those its
    /// <see cref="Handoff"/> leaves; after command steps an event or log condition matches from where <see cref="CommandWindow"/>
    /// opens, since a command's records can land before the next step begins.
    /// </summary>
    public void Run(Action<RunPeer> launch)
    {
        try
        {
            foreach (var peer in peers)
            {
                current = peer;
                launch(peer);
                if (!(peer.Bare ? AwaitJoin() : AwaitHeader() && ReadyGate(peer.Entries) && ConfigGate() && WatchUi()))
                {
                    AwaitOwner();
                    return;
                }

                peer.ReadyT = trace.LatestT;
            }

            Ready = true;
            tick();
            replayFrom = trace.Records.Count;
            foreach (var step in scenario.Steps.Where(s => s.Replayed))
            {
                CheckStop();
                var queued = Command(step, queueOnly: true);
                if (queued.Outcome != Outcome.Pass)
                {
                    Gate(Outcome.Inconclusive, queued.Detail);
                    AwaitOwner();
                    return;
                }
            }
            int? commandFrom = null;
            Handoff? handoff = null;
            int watchedThrough = 0;
            for (int index = 0; index < scenario.Steps.Count; index++)
            {
                CheckStop();
                var step = scenario.Steps[index];

                // A command's records can land on another peer too, so a step on a peer opens its events and log lines where the first
                // command on another peer since its own last step began (othersCommandFrom). A bare peer runs no command
                // and marks nothing, so its log conditions read its whole player.log.
                var peer = peers.First(p => p.Name == step.On);
                int? othersFrom = othersCommandFrom.Remove(peer, out int opened) ? opened : null;
                commandFrom = peer.Bare ? 0 : peer == current ? commandFrom : step.IsCommand ? null : othersFrom;
                current = peer;
                trace.ReadNew();
                var refused = SwitchSpeed(index);
                CheckStop();
                if (refused is not null)
                {
                    Report(refused);
                    AwaitOwner();
                    return;
                }

                FirstStepT ??= peers[0].Trace.LatestT;
                bool clientDamage = current.Spec.Role == GroupRules.Client && step.Kind == CommandNames.Act
                    && step.Args.Any(a => a.StartsWith(CommandArgs.Damage + "=", StringComparison.Ordinal));
                if (clientDamage && AwaitSample(trace.Records.Count) is { } missing)
                {
                    Report(new StepResult(step.Kind, step.Label, Outcome.Inconclusive, trace.LatestT, missing));
                    AwaitOwner();
                    return;
                }

                bool watch = !step.IsCommand && step.Kind != StepKinds.Slices;
                var carried = watch && handoff?.Peer == current ? handoff : null;
                int from = carried?.Samples ?? trace.Records.Count;
                if (Takeover() is { } owner)
                {
                    Report(new StepResult(StepKinds.Gate, "owner", Outcome.Inconclusive, owner.T, Interrupted()!));
                    AwaitOwner();
                    return;
                }

                if (step.IsCommand)
                {
                    foreach (var other in peers.Where(p => p != peer && !p.Bare && !othersCommandFrom.ContainsKey(p)))
                    {
                        other.Trace.ReadNew();
                        othersCommandFrom[other] = other.Trace.Records.Count;
                    }
                }

                StepResult result;
                (result, handoff) = !watch ? (step.IsCommand ? Command(step, clientDamage) : Slices(step, from), null) : Watch(step, from, commandFrom ?? carried?.Events ?? from);
                Report(result);
                CheckStop();
                if (result.Outcome == Outcome.Pass && step.Kind is CommandNames.Freeze or CommandNames.Unfreeze)
                {
                    frozen = step.Kind == CommandNames.Freeze;
                }
                if (result.Outcome == Outcome.Pass && step.IsLockstep)
                {
                    lockstep = step.HoldsClock;
                }

                LastStepT = peers[0].Trace.LatestT;
                if (result.Outcome == Outcome.Inconclusive || stage && result.Outcome != Outcome.Pass)
                {
                    AwaitOwner();
                    return;
                }

                if (scenario.Observe && step.Kind == CommandNames.Hangar && step.Args.Contains($"{CommandArgs.FlyNow}=true") && FlownUnbound(index) is { } unbound)
                {
                    Report(new StepResult(StepKinds.Gate, "ready after fly", Outcome.Inconclusive, trace.LatestT, unbound));
                    AwaitOwner();
                    return;
                }

                if (watch && handoff is not null) watchedThrough = handoff.Samples;
                if (step.Replayed)
                {
                    int start = replayFrom - 1;
                    var frame = trace.Records[start].Text(RecordFields.Frame);
                    while (start > 0 && trace.Records[start - 1].Text(RecordFields.Frame) == frame) start--;
                    commandFrom = Math.Min(commandFrom ?? from, start);
                    handoff = new Handoff(current, Math.Max(watchedThrough, replayFrom), commandFrom.Value);
                }
                commandFrom = CommandWindow(step, commandFrom, from);
                if (!FinishVideos(wait: false))
                {
                    AwaitOwner();
                    return;
                }
            }

            bool finished = FinishVideos(wait: true);
            CheckStop();
            Completed = finished;
        }
        catch (OperationCanceledException) when (operatorStop?.Invoke() is { } stop)
        {
            frozen = false;
            Report(stop);
        }
        catch (Exception e)
        {
            Report(new StepResult(StepKinds.Gate, "interpreter", Outcome.Inconclusive, trace.LatestT, e is ScenarioCheckException ? "setup: " + e.Message : "harness: the interpreter threw " + e));
        }
        finally
        {
            Thaw();
        }
    }

    /// <summary>A freeze step passed and no unfreeze has yet: sim time stands still, so waits and checks count wall time (<see cref="Clock"/>).</summary>
    bool frozen, lockstep;
    bool WallClock => frozen || lockstep;

    /// <summary>
    /// Ends a freeze the steps left standing, after a step that failed inside it, so the game a launch session keeps runs on
    /// at the scale the freeze found. A takeover already put the scale to 1x, and a cancelled run's game is going.
    /// </summary>
    void Thaw()
    {
        if (!frozen || cancelled() || Takeover() is not null || game.HasExited)
        {
            return;
        }

        frozen = false;
        var sent = Command(new Step { Kind = CommandNames.Unfreeze, Label = "end the freeze" });
        if (sent.Outcome != Outcome.Pass)
        {
            Report(sent with { Kind = StepKinds.Gate, Detail = $"harness: the freeze the steps left could not be ended ({sent.Detail})" });
        }
    }

    /// <summary>A record's time on the clock waits and checks run on: sim time, or while frozen the wall time it was written at.</summary>
    double Clock(TraceRecord record) => WallClock && record.Fields.GetValueOrDefault(RecordFields.WallTime) is double wall ? wall : record.T;

    double LatestClock => trace.Records.Count > 0 ? Clock(trace.Records[^1]) : 0;

    /// <summary>
    /// Before step <paramref name="index"/>, sends <c>time scale=</c> when the plan wants another scale than the trace's latest
    /// time_scale event (the game's own writes count: a restart may drop it), but leaves an end screen's pause standing, so a
    /// step that needs no sim time still runs and one that does stalls on the end. Not a scenario step, so it reports nothing
    /// unless it fails: the INCONCLUSIVE gate result then.
    /// </summary>
    StepResult? SwitchSpeed(int index)
    {
        if (SpeedPlan.ScaleDuring(scenario.Steps, index, speed) is not { } want)
        {
            return null;
        }

        var latest = trace.Records.LastOrDefault(r => r.Kind == RecordKinds.Event && r.Text(RecordFields.Name) == EventNames.TimeScale);
        double now = latest?.Fields.GetValueOrDefault(RecordFields.To) is double to ? to : 1;
        if (Math.Abs(now - want) < 1e-6)
        {
            return null;
        }

        if (EndScreen() is not null)
        {
            return null;
        }

        var sent = Command(new Step { Kind = CommandNames.Time, Label = "speed", Args = new[] { $"{CommandArgs.Scale}={want.ToString(CultureInfo.InvariantCulture)}" } });
        return sent.Outcome == Outcome.Pass ? null
            : sent with { Kind = StepKinds.Gate, Detail = $"harness: the {Format.Number(speed)}x run speed could not be set ({sent.Detail}); run with --realtime" };
    }

    /// <summary>The story tells a group from its host's trace, so a result on another peer is told at the host's time it came.</summary>
    void Report(StepResult result)
    {
        peers[0].Trace.ReadNew();
        report(current == peers[0] || result.T is null ? result : result with { T = peers[0].Trace.LatestT });
    }

    /// <summary>A bare client is in once the host's net.players counts every peer launched so far.</summary>
    bool AwaitJoin()
    {
        int players = peers.TakeWhile(p => p != current).Count() + 1;
        var until = Now.AddSeconds(ReadyTimeoutS);
        while (!(peers[0].Trace.Records.LastOrDefault(r => r.Kind == RecordKinds.Sample)?.Fields.GetValueOrDefault(GroupRules.Net + "." + GroupRules.Players) is double n && n >= players))
        {
            string? why = Interrupted() ?? (game.HasExited ? $"harness: {current.Name} exited (code {game.ExitCode}) before it joined"
                : Now > until ? $"harness: {current.Name} had not joined the host {ReadyTimeoutS} s after launch (see its player.log)" : null);
            if (why is not null)
            {
                return Gate(Outcome.Inconclusive, why);
            }

            Pause(500);
            peers[0].Trace.ReadNew();
        }

        return Gate(Outcome.Pass, $"{current.Name} joined: the host counts {players} players");
    }

    /// <summary>
    /// Where the event window of the steps after <paramref name="step"/> opens, given it began at trace position
    /// <paramref name="from"/>: consecutive command steps share the window from the first of them, so a second spawn can't
    /// hide the first one's warning; a restart opens a fresh window at its own command, since the old mission's records are
    /// not the new one's; any other step closes it (null, each step's own start).
    /// </summary>
    internal static int? CommandWindow(Step step, int? commandFrom, int from) =>
        step.Kind == CommandNames.Restart ? from : step.IsCommand ? commandFrom ?? from : null;

    /// <summary>
    /// A game-side time-scale write while the steps ran: something outside the scenario touched the
    /// run. A group's other framework peers count from their ready gate on, their clocks not being the host's.
    /// </summary>
    public List<string> OutsideTouches() => FirstStepT is { } first
        ? peers.Where(p => !p.Bare).SelectMany(p => Verdict.OutsideTouches(p.Trace.Records, p == peers[0] ? first : p.ReadyT, p == peers[0] ? LastStepT ?? double.MaxValue : double.MaxValue)).ToList()
        : new();

    bool AwaitHeader()
    {
        var until = Now.AddSeconds(HeaderTimeoutS);
        while (trace.Header is null)
        {
            string? why = Interrupted() ?? (Now > until ? $"harness: no trace header {HeaderTimeoutS} s after launch" : null);
            if (why is not null)
            {
                Report(new StepResult(StepKinds.Gate, "trace header", Outcome.Inconclusive, null, why + "; the framework never started (see LogOutput.log)"));
                return false;
            }

            Pause();
        }

        return true;
    }

    /// <summary>
    /// Before the first step: ready:true, the mission the scenario named (a typo silently loads Free Flight), every command
    /// the steps use enabled, and every plugins entry loaded from its copy in the profile.
    /// </summary>
    bool ReadyGate(IReadOnlyList<PluginEntry> entries)
    {
        var until = Now.AddSeconds(ReadyTimeoutS);
        JsonElement reply = default;
        string last = "no reply";
        bool noAircraft = false;
        double? clockBefore = null;
        var awaiting = new List<string>();
        while (true)
        {
            try
            {
                // The command server starts listening after the plugin's Awake, so early refusals are expected.
                reply = channel.Send(CommandNames.Ready, Array.Empty<string>());
                awaiting = reply.TryGetProperty(ReplyFields.Awaiting, out var held) ? held.EnumerateArray().Select(k => k.GetString()!).ToList() : new List<string>();
                double? clock = MissionClock(reply);
                if (scenario.Observe ? ObserverReady(reply.GetProperty(ReplyFields.Gate).GetString() ?? "", clockBefore, clock) : reply.GetProperty(ReplyFields.Ready).GetBoolean())
                {
                    break;
                }

                string gate = reply.GetProperty(ReplyFields.Gate).GetString() ?? "";
                clockBefore = gate == GateStates.Active ? clock : null;
                last = scenario.Observe && gate == GateStates.Active ? $"{gate}: the mission's clock stands at {Format.Number(clock ?? 0)} s"
                    : $"{gate}: {reply.GetProperty(ReplyFields.Reason)}";
                noAircraft = !scenario.Observe && gate == GateStates.Active;
            }
            catch (IOException e)
            {
                last = e.Message;
                noAircraft = false;
                awaiting.Clear();
            }

            // An active gate that isn't ready is a running mission with no player aircraft, so the scenario's mission is at fault.
            string? interrupted = Interrupted();
            string? why = interrupted ?? (Now <= until ? null
                : noAircraft ? $"setup: the mission ran without a player aircraft for {ReadyTimeoutS} s; give exactly one aircraft \"playerControlled\": true"
                : $"harness: not ready {ReadyTimeoutS} s after launch ({last})");
            // A start or join the plugin still held when time ran out names the keys it waited for, which the gate's own content check
            // would have reported had the hold not used up the time.
            if (why is not null && awaiting.Count > 0 && (interrupted is null || interrupted == TimedOut))
            {
                why += $"; the game was still waiting for {string.Join(", ", awaiting)}, which it never listed (see LogOutput.log)";
            }

            if (why is not null)
            {
                return Gate(Outcome.Inconclusive, why);
            }

            Pause(500);
        }

        // A command port bind that fails only logs a warning in the game, so another peer could be answering on this one.
        if (current.Name.Length > 0 && reply.GetProperty(ReplyFields.Pid).ToString() != game.Id.ToString())
        {
            return Gate(Outcome.Inconclusive, $"harness: {current.Name}'s command port {channel.Port} was answered by pid {reply.GetProperty(ReplyFields.Pid)}, not {game.Id}");
        }

        if (current == peers[0] && reply.TryGetProperty(ReplyFields.Units, out var units)) onHudUnits?.Invoke(units.GetString()!);

        // Judged at ready, not before: a content addon (Blueprinter) registers its aircraft after the game's own catalog loads.
        if (scenario.Aircraft is { } requested && reply.TryGetProperty(ReplyFields.AircraftKeys, out var aircraftKeys))
        {
            var keys = aircraftKeys.EnumerateArray().Select(k => k.GetString()!).ToList();
            if (!keys.Contains(requested))
                return Gate(Outcome.Inconclusive, $"setup: aircraft={requested} is absent from the game catalog; use a catalog jsonKey (near matches: {string.Join(", ", ObservationRules.ClosestNames(requested, keys))})");
        }

        if (scenario.Aircraft is { } aircraft && reply.GetProperty(ReplyFields.Aircraft).GetString() != aircraft)
            return Gate(Outcome.Inconclusive, $"setup: own.type must be {aircraft}, but ready reports {reply.GetProperty(ReplyFields.Aircraft)}; check the mission player slot");

        string mission = reply.GetProperty(ReplyFields.Mission).GetString() ?? "";
        if (MissionProblem(scenario, mission, reply.TryGetProperty(ReplyFields.MissionGroup, out var group) ? group.GetString() : null) is { } wrong)
        {
            return Gate(Outcome.Inconclusive, wrong);
        }

        if (scenario.MissionFile.Length > 0)
        {
            var counts = new Dictionary<string, int>();
            int Count(string type)
            {
                if (!counts.TryGetValue(type, out int count))
                {
                    var catalog = channel.Send(CommandNames.Catalog, new[] { $"{CommandArgs.Kind}={CommandArgs.KindHardpoints}", $"{CommandArgs.Type}={type}" });
                    if (!catalog.GetProperty(ReplyFields.Ok).GetBoolean())
                    {
                        throw new IOException($"hardpoint count for {type}: {catalog.GetProperty(ReplyFields.Refused)}");
                    }

                    counts[type] = count = catalog.GetProperty(ReplyFields.Sets).GetArrayLength();
                }

                return count;
            }

            try
            {
                if (MissionLint.LoadoutErrors(SavedMission.WithAircraft(File.ReadAllText(scenario.MissionFile), scenario.Aircraft, scenario.Livery), Count).FirstOrDefault() is { } loadoutError)
                {
                    return Gate(Outcome.Inconclusive, "setup: " + loadoutError);
                }
            }
            catch (IOException e)
            {
                return Gate(Outcome.Inconclusive, "setup: could not validate saved loadout: " + e.Message);
            }
        }

        foreach (var off in reply.GetProperty(ReplyFields.Disabled).EnumerateArray())
        {
            string command = off.GetProperty(ReplyFields.Command).GetString()!;
            var parts = command.Split(' ');
            if (scenario.Steps.Any(s => s.Kind == parts[0] && parts.Skip(1).All(p => s.Args.Any(a => a.StartsWith(p, StringComparison.Ordinal)))))
            {
                return Gate(Outcome.Inconclusive, $"harness: {command} is disabled: {off.GetProperty(ReplyFields.Member)} is missing in this game build");
            }
        }

        // An observer has no aircraft yet, so only the mission's own events are bound at ready: its steps' other events are checked once a
        // hangar fly gives it one (FlownUnbound). Each peer's ready gate checks its own steps, since only the host reports kills.
        if (Unbound(reply, scenario.Steps.Where(s => s.On == current.Name), scenario.Observe) is { } unbound)
        {
            return Gate(Outcome.Inconclusive, unbound);
        }

        var loaded = reply.GetProperty(ReplyFields.Plugins).EnumerateArray().ToList();
        var owners = loaded.Count == 0 ? new() :
            JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(Path.Combine(current.Dir, Protocol.FrameOwnersFileName)))!;
        (string Source, string Guid, string[] FramePrefixes) Identity(JsonElement plugin)
        {
            string guid = plugin.GetProperty(ReplyFields.Guid).GetString()!;
            return (plugin.GetProperty(ReplyFields.Name).GetString()!, guid, owners[guid]);
        }

        current.Loaded.AddRange(loaded.Select(Identity));
        var loadedIds = loaded.Select(p => (Guid: p.GetProperty(ReplyFields.Guid).GetString()!, Version: p.GetProperty(ReplyFields.Version).GetString()!,
            Path: p.GetProperty(ReplyFields.Path).GetString()!)).ToList();
        var discovery = reply.GetProperty(ReplyFields.Discovered).EnumerateArray();
        if (discovery.Any(d => !d.TryGetProperty(ReplyFields.Guid, out _) || !d.TryGetProperty(ReplyFields.Version, out _) || !d.TryGetProperty(ReplyFields.ProcessFiltered, out _)))
        {
            return Gate(Outcome.Inconclusive, "harness: ready lacks plugin discovery details; check for an older framework copy under BepInEx/plugins");
        }

        var discovered = discovery.ToLookup(d => d.GetProperty(ReplyFields.Guid).GetString()!);
        var selected = discovered.Where(g => !loadedIds.Any(l => l.Guid == g.Key))
            .SelectMany(g => g.Where(d => !d.GetProperty(ReplyFields.ProcessFiltered).GetBoolean())
                .OrderByDescending(d => Version.Parse(d.GetProperty(ReplyFields.Version).GetString()!)).Take(1))
            .ToDictionary(d => d.GetProperty(ReplyFields.Guid).GetString()!, d => d.GetProperty(ReplyFields.Plugin).GetString()!);
        var dependencyErrors = reply.GetProperty(ReplyFields.DependencyErrors).EnumerateArray().Select(e => e.GetString()!).ToList();
        var missingPlugins = new List<(string Guid, string Plugin, string Source)>();
        var broken = new List<string>();
        var setup = new List<string>();
        foreach (var entry in entries.Where(e => !e.IsContent))
        {
            bool InEntry(JsonElement p) => Path.GetFullPath(p.GetProperty(ReplyFields.Path).GetString()!)
                .StartsWith(entry.Folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            var mine = loaded.Where(InEntry).ToList();
            if (mine.Count == 0 && entry.Plugins.Count == 0)
            {
                broken.Add(entry.Source);
            }

            var loadedHere = mine.Select(p => p.GetProperty(ReplyFields.Guid).GetString()!);
            foreach (string guid in entry.Plugins.Select(p => p.Guid).Except(loadedHere))
            {
                if (entry.ShadowedBy(loadedIds.Where(l => l.Guid == guid)) is { } shadowed)
                {
                    setup.Add(shadowed);
                    continue;
                }

                var candidates = discovered[guid].Where(InEntry).ToList();
                if (candidates.Count < entry.Plugins.Count(p => p.Guid == guid))
                {
                    broken.Add($"{entry.Source} ({guid})");
                    continue;
                }

                if (candidates.All(d => d.GetProperty(ReplyFields.ProcessFiltered).GetBoolean()))
                {
                    setup.Add($"{entry.Source} ({guid}): BepInEx process filters exclude this game");
                    continue;
                }

                missingPlugins.Add((guid, selected[guid], entry.Source));
            }

            foreach (var p in mine)
            {
                current.UnderTest.Add(Identity(p));
                current.PluginLines.Add($"{Identity(p).Source} {p.GetProperty(ReplyFields.Version)} ({p.GetProperty(ReplyFields.Guid)}), from {entry.Source}");
            }
        }

        foreach (var namesakes in missingPlugins.GroupBy(p => p.Plugin))
        {
            string sources = string.Join(", ", namesakes.Select(p => $"{p.Source} ({p.Guid})"));
            var reasons = dependencyErrors.Where(e => e.StartsWith($"Could not load [{namesakes.Key}] because it has missing dependencies", StringComparison.Ordinal)
                || e.StartsWith($"Skipping [{namesakes.Key}] because it has a dependency that was not loaded", StringComparison.Ordinal)).ToList();
            if (reasons.Count < namesakes.Select(p => p.Guid).Distinct().Count())
            {
                broken.Add(reasons.Count == 0 ? sources : $"at least one plugin named {namesakes.Key} among {sources}");
            }
            else if (reasons.Count < selected.Values.Count(p => p == namesakes.Key))
            {
                setup.Add($"{sources}: a dependency error for {namesakes.Key} could belong to another plugin");
            }
            else
            {
                setup.Add($"{sources}: BepInEx reports a missing dependency: {string.Join("; ", reasons)}");
            }
        }

        // A broken build is evidence against the mod even when another entry only lacks a dependency.
        if (broken.Count > 0)
        {
            return Gate(Outcome.Fail, $"{string.Join(", ", broken)} did not load: BepInEx rejected it or it threw on start (see LogOutput.log)");
        }

        if (setup.Count > 0)
        {
            return Gate(Outcome.Inconclusive, "setup: " + string.Join("; ", setup));
        }

        // A content addon has no plugin of its own (decision 9): its host must have loaded and catalog must list every jsonKey
        // it names. The host is under test too, since the addon's errors land in the host's log.
        var registered = new List<string>();
        foreach (var addon in entries.Where(e => e.IsContent))
        {
            if (loaded.FirstOrDefault(p => p.GetProperty(ReplyFields.Guid).GetString() == addon.Host) is not { ValueKind: JsonValueKind.Object } host)
            {
                return Gate(Outcome.Inconclusive, $"setup: {addon.Source} needs its host {addon.Host}, which did not load; list the host as a plugins entry");
            }

            if (current.UnderTest.All(u => u.Guid != addon.Host))
            {
                current.UnderTest.Add(Identity(host));
                current.PluginLines.Add($"{Identity(host).Source} {host.GetProperty(ReplyFields.Version)} ({addon.Host}), the host of {addon.Source}");
            }

            var keys = CommandArgs.KeyCatalogKinds.SelectMany(kind => channel.Send(CommandNames.Catalog, new[] { $"{CommandArgs.Kind}={kind}" })
                .GetProperty(ReplyFields.Keys).EnumerateArray().Select(k => k.GetString())).ToHashSet();
            if (addon.Keys!.Where(k => !keys.Contains(k)).ToList() is { Count: > 0 } missing)
            {
                return Gate(Outcome.Fail, $"{addon.Source}: catalog lists no {string.Join(", ", missing)}, though its host {addon.Host} loaded (see LogOutput.log)");
            }

            registered.Add($"; {Path.GetFileName(addon.Source)} registered {string.Join(", ", addon.Keys!)}");
        }

        if (UnstatedMod(scenario, reply.GetProperty(SampleFields.Mods).EnumerateArray().Select(g => g.GetString()!).ToList(), current.Name) is { } unstated)
        {
            return Gate(Outcome.Inconclusive, unstated);
        }

        trace.ReadNew();
        if (UnknownLogSource(scenario, loaded.Select(p => Identity(p).Source).Concat(trace.Records.Where(r => r.Kind == RecordKinds.Log).Select(r => r.Text(RecordFields.Source))), current.Name) is { } unknown)
        {
            return Gate(Outcome.Inconclusive, unknown);
        }

        if (UntestedExpectedError(scenario, current.UnderTest.Select(u => u.Source), current.Loaded) is { } untested)
        {
            return Gate(Outcome.Inconclusive, untested);
        }

        string plugins = current.UnderTest.Count > 0 ? "; loaded " + string.Join(", ", current.UnderTest.Select(u => u.Source)) : "";
        string seat = scenario.Observe ? $"observing at mission time {Format.Number(MissionClock(reply) ?? 0)} s" : reply.GetProperty(ReplyFields.Aircraft).ToString();
        return Gate(Outcome.Pass, $"{mission}, {seat}{plugins}{string.Concat(registered)}");
    }

    /// <summary>
    /// The subscribed events, mission_end and kill <paramref name="steps"/> wait on or check that a ready reply does not list as bound, as a harness
    /// reason, or null: an unbound subscription is silence, which a wait or check would read as the event never happening.
    /// <paramref name="observing"/> checks mission_end and kill alone, the events bound before an aircraft is.
    /// </summary>
    static string? Unbound(JsonElement reply, IEnumerable<Step> steps, bool observing = false)
    {
        var bound = reply.GetProperty(ReplyFields.Bound).EnumerateArray().Select(e => e.GetString()!).ToList();
        var named = new[] { EventNames.MissionEnd, EventNames.Kill }.Where(e => steps.Any(s => s.Condition?.Events.Contains(e) == true));
        var unbound = (observing ? new List<string>() : SubscribedEvents(steps)).Concat(named).Where(e => !bound.Contains(e)).ToList();
        return unbound.Count > 0 ? $"harness: the steps wait on {string.Join(", ", unbound)}, which the plugin couldn't bind (bound: {string.Join(", ", bound)}; see LogOutput.log)" : null;
    }

    /// <summary>The subscribed events <paramref name="steps"/> wait on or check, each once.</summary>
    static List<string> SubscribedEvents(IEnumerable<Step> steps) =>
        steps.Where(s => s.Condition is not null).SelectMany(s => s.Condition!.Events).Where(EventNames.Subscribed.Contains).Distinct().ToList();

    /// <summary>
    /// After an observer's accepted <c>hangar fly=true</c> at step <paramref name="index"/>: asks ready until it reports the
    /// aircraft, whose events bind as it spawns, then checks the later steps' events as the ready gate does (<see cref="Unbound"/>).
    /// An aircraft not ready within <see cref="FlyReadyTimeoutS"/> leaves those events unchecked, which a harness reason says
    /// if the later steps name any; with none, it is left to the scenario's own wait on own.alive, so null. Each ask's own
    /// timeout is the time left, so the wait stays near the bound.
    /// </summary>
    string? FlownUnbound(int index)
    {
        var until = Now.AddSeconds(FlyReadyTimeoutS);
        while (Interrupted() is null && Now <= until)
        {
            try
            {
                var reply = channel.Send(CommandNames.Ready, Array.Empty<string>(), timeoutMs: Math.Max(1, (int)(until - Now).TotalMilliseconds));
                if (reply.GetProperty(ReplyFields.Ready).GetBoolean())
                {
                    return Interrupted() ?? Unbound(reply, scenario.Steps.Skip(index + 1));
                }
            }
            catch (IOException)
            {
                // The next ask, or the scenario's own wait, finds out.
            }

            Pause(500);
        }

        var events = SubscribedEvents(scenario.Steps.Skip(index + 1));
        // An interruption ends the run here, so one during the wait after a scenario's last step is not lost.
        return Interrupted() ?? (events.Count > 0
            ? $"harness: no aircraft appeared within {Format.Number(FlyReadyTimeoutS)} s of Fly, so the later steps' events ({string.Join(", ", events)}) could not be checked as bound"
            : null);
    }

    /// <summary>A ready reply's mission clock (<see cref="ReplyFields.MissionTimeS"/>), null before a mission loads.</summary>
    static double? MissionClock(JsonElement reply) =>
        reply.TryGetProperty(ReplyFields.MissionTimeS, out var t) && t.ValueKind == JsonValueKind.Number ? t.GetDouble() : null;

    /// <summary>
    /// An observer's ready (<see cref="Scenario.Observe"/>): the gate active and the mission's clock past where the previous
    /// active reply had it (<paramref name="before"/>, null until one), so the mission runs unpaused, with no aircraft needed.
    /// </summary>
    internal static bool ObserverReady(string gate, double? before, double? now) => gate == GateStates.Active && before is { } b && now > b;

    /// <summary>
    /// Why the mission the game loaded is not the scenario's, as a setup reason, or null: a built-in mission by its own name from
    /// the game's own group (<see cref="ReplyFields.BuiltInGroup"/>; a player mission of that name loads first), any other as the
    /// temporary user mission the run installed. A name the game can't find loads its default mission instead. A joined client
    /// (<see cref="Scenario.Joined"/>) loads the host's mission, for which the plugin reports no group, so it matches by name alone,
    /// and a mission file by its bare name too, since a host that is no framework run (a person's game, a dedicated server)
    /// plays it under that name.
    /// </summary>
    internal static string? MissionProblem(Scenario scenario, string mission, string? group)
    {
        string expected = scenario.BuiltIn ? scenario.MissionName : Path.GetFileName(Game.MissionFolder(scenario.MissionName));
        return mission != expected && !(scenario.Joined && mission == scenario.MissionName)
            ? $"setup: the game loaded mission \"{mission}\", not \"{expected}\"; " + (scenario.BuiltIn
                ? $"{ScenarioFile.BuiltIn}{expected} names none of the game's own missions, which take their exact names from the game's mission menu"
                : "open the mission in the editor to see why it failed to load")
            : scenario.BuiltIn && !scenario.Joined && group != ReplyFields.BuiltInGroup
            ? $"setup: the game loaded \"{mission}\" from its {group ?? "unknown"} missions, not its own; a mission of the player's with that name loads first, so rename it"
            : null;
    }

    /// <summary>The first mods path in <paramref name="peer"/>'s steps that no plugin in <paramref name="stated"/> writes, as a setup reason, since it would read as missing and FAIL; else null.</summary>
    internal static string? UnstatedMod(Scenario scenario, IReadOnlyList<string> stated, string peer = "") =>
        scenario.Steps.Where(s => s.On == peer && s.Condition is not null).SelectMany(s => s.Condition!.Paths)
            .FirstOrDefault(p => p.StartsWith(SampleFields.Mods + ".", StringComparison.Ordinal) && !stated.Any(g => p.StartsWith($"{SampleFields.Mods}.{g}.", StringComparison.Ordinal))) is { } path
            ? $"setup: {path} reads no plugin with a public {SampleFields.AgenticState}() (plugins with one: {(stated.Count > 0 ? string.Join(", ", stated) : "none")})" : null;

    /// <summary>
    /// The first log source in <paramref name="peer"/>'s steps that is no loaded plugin's name, no source the trace has logged
    /// from, and neither the framework's nor the game's "Unity Log", as a setup reason, since a log check on it can never see a
    /// line and a <c>not</c> around it always passes; else null. A mod's own log source that has not logged by the ready gate is
    /// refused too.
    /// </summary>
    internal static string? UnknownLogSource(Scenario scenario, IEnumerable<string> seen, string peer = "")
    {
        var known = seen.Append("Unity Log").Append(Protocol.PluginName).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        return scenario.Steps.Where(s => s.On == peer && s.Condition is not null).SelectMany(s => s.Condition!.Sources)
            .FirstOrDefault(s => !known.Contains(s)) is { } source
            ? $"setup: log source \"{source}\" is none the game logs from (a plugin's name, as in its BepInPlugin attribute, or \"Unity Log\"; known: {string.Join(", ", known)})" : null;
    }

    /// <summary>
    /// The first expected error whose source is no plugin under test, or the name of more than one loaded plugin, as a setup
    /// reason, or null: no log check reads an untested source, and a shared name's lines can't be credited to either plugin
    /// (<see cref="Verdict.Namesakes"/>), so in both its lines could neither be excused nor counted.
    /// </summary>
    internal static string? UntestedExpectedError(Scenario scenario, IEnumerable<string> underTest, IEnumerable<(string Source, string Guid, string[] FramePrefixes)> loaded)
    {
        var tested = underTest.Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        if (scenario.ExpectedErrors.FirstOrDefault(e => !tested.Contains(e.Source)) is { } untested)
        {
            return $"setup: expected_errors source \"{untested.Source}\" is no plugin under test (a plugin's name, as in its BepInPlugin attribute; under test: {(tested.Count > 0 ? string.Join(", ", tested) : "none")})";
        }

        return scenario.ExpectedErrors.Select(e => (e.Source, Guids: Verdict.Namesakes(loaded, e.Source))).FirstOrDefault(s => s.Guids.Count > 1) is { Source: not null } shared
            ? $"setup: expected_errors source \"{shared.Source}\" is the name of more than one loaded plugin ({string.Join(", ", shared.Guids)}), and its lines carry only the name, so they can't be counted for either"
            : null;
    }

    bool Gate(Outcome outcome, string detail)
    {
        // The commands that decided it are in the trace by now, and the story places the result after them.
        CheckStop();
        trace.ReadNew();
        Report(new StepResult(StepKinds.Gate, current.Name.Length > 0 ? "ready " + current.Name : "ready", outcome, trace.LatestT, detail));
        return outcome == Outcome.Pass;
    }

    /// <summary>The seeds and config steps checked against what the game's plugins bind (<see cref="ConfigProblem"/>) before the first step.</summary>
    bool ConfigGate()
    {
        try
        {
            return ConfigProblem(scenario, args =>
            {
                CheckStop();
                return channel.Send(CommandNames.Config, args);
            }, current.Name) is not { } why || Gate(Outcome.Inconclusive, why);
        }
        catch (IOException e)
        {
            return Gate(Outcome.Inconclusive, $"harness: {CommandNames.Config}: {e.Message}");
        }
    }

    /// <summary>
    /// Every seeded setting and every config step against what the game's plugins bind, through config's dry run, which
    /// converts a value as a set would and sets nothing: each must name a loaded plugin's setting and convert to its type, and
    /// each seed must be what the setting holds (BepInEx reads a seed as its plugin binds it, and a mod may clamp or change it
    /// after). The first problem as a setup reason, or null. A setting a mod binds only after the ready gate is refused here.
    /// In a group, <paramref name="peer"/>'s own seeds and steps.
    /// </summary>
    internal static string? ConfigProblem(Scenario scenario, Func<IReadOnlyList<string>, JsonElement> config, string peer = "")
    {
        static string? Refused(JsonElement reply) => reply.GetProperty(ReplyFields.Ok).GetBoolean() ? null : reply.GetProperty(ReplyFields.Refused).GetString();

        var steps = scenario.Steps.Where(s => s.On == peer).ToList();
        foreach (var seed in scenario.Peers.FirstOrDefault(p => p.Name == peer)?.Config ?? scenario.Config)
        {
            string at = $"{CommandNames.Config}.{seed.Guid}.{seed.Section}.{seed.Key}";
            string[] setting = { $"{CommandArgs.Guid}={seed.Guid}", $"{CommandArgs.Section}={seed.Section}", $"{CommandArgs.Key}={seed.Key}" };
            var dry = config([.. setting, $"{CommandArgs.Value}={seed.Value}", $"{CommandArgs.DryRun}=true"]);
            if (Refused(dry) is { } why)
            {
                return $"setup: {at}: {why}";
            }

            string seeded = dry.GetProperty(ReplyFields.Value).GetString()!, held = config(setting).GetProperty(ReplyFields.Value).GetString()!;
            if (held != seeded)
            {
                return $"setup: {at} is \"{held}\" in game, not the seeded \"{seeded}\": the mod clamped or changed it";
            }
        }

        // A slices step sets its setting to both its values, as two config steps would.
        var sets = steps.Where(s => s.Kind == CommandNames.Config).Select(s => (Step: s, Args: s.Args.ToList()))
            .Concat(steps.Where(s => s.Slices is not null).SelectMany(s => new[] { s.Slices!.On, s.Slices.Off }.Select(v => (Step: s, Args: s.Args.Append($"{CommandArgs.Value}={v}").ToList()))));
        foreach (var (step, args) in sets)
        {
            if (Refused(config([.. args, $"{CommandArgs.DryRun}=true"])) is { } why)
            {
                return $"setup: the {step.Kind} step {step.Label}: {why}";
            }
        }

        return null;
    }

    /// <summary>
    /// The scenario's UI names go to <c>watch</c> before the first step, so every sample from then on lists them. A name no
    /// Graphic carries at the first sample after it is refused, with the closest names that exist, and the gate ends
    /// INCONCLUSIVE setup.
    /// </summary>
    bool WatchUi()
    {
        if (scenario.Ui.Count == 0)
        {
            return true;
        }

        var result = Command(new Step { Kind = CommandNames.Watch, Label = "ui", Args = new[] { $"{CommandArgs.Ui}={string.Join(",", scenario.Ui)}" } });
        return result.Outcome == Outcome.Pass || Gate(Outcome.Inconclusive, result.Detail);
    }

    int replayFrom;

    StepResult Command(Step step, bool clientDamage = false, bool queueOnly = false)
    {
        if (Takeover() is not null)
        {
            return new StepResult(step.Kind, step.Label, Outcome.Inconclusive, trace.LatestT, Interrupted()!);
        }

        int from = trace.Records.Count;
        try
        {
            if (step.Replayed && !queueOnly)
            {
                var error = AwaitStamped(step, replayFrom);
                return new StepResult(step.Kind, step.Label, error is null ? Outcome.Pass : Outcome.Inconclusive, trace.LatestT, error ?? "replayed");
            }
            JsonElement reply;
            if (clientDamage)
            {
                var sample = trace.Records.Last(r => r.Kind == RecordKinds.Sample);
                string unit = sample.Text(SampleFields.OwnName);
                if (string.IsNullOrWhiteSpace(unit) || sample.Fields.GetValueOrDefault(SampleFields.OwnAlive) is not true)
                    return new StepResult(step.Kind, step.Label, Outcome.Inconclusive, trace.LatestT, $"setup: {current.Name} has no live named aircraft to damage");

                reply = peers[0].Channel!.Send(CommandNames.Ai, [.. step.Args, $"{CommandArgs.Unit}={unit}"]);
            }
            else
            {
                reply = channel.Send(step.Kind, step.Args);
            }
            trace.ReadNew();
            if (step.IsLockstep && Interrupted() is { } interruption)
            {
                return new StepResult(step.Kind, step.Label, Outcome.Inconclusive, trace.LatestT, interruption);
            }

            // The plugin refuses a name no Graphic carries yet, and a clone a mod makes in the frame the runner reacted in can
            // land just after the watch did; a name is judged at the first sample after the watch.
            if (step.Kind == CommandNames.Watch && !reply.GetProperty(ReplyFields.Ok).GetBoolean())
            {
                if (AwaitSample(trace.Records.Count) is { } why)
                {
                    return new StepResult(step.Kind, step.Label, Outcome.Inconclusive, trace.LatestT, why);
                }

                reply = channel.Send(step.Kind, step.Args);
                trace.ReadNew();
            }

            if (!reply.GetProperty(ReplyFields.Ok).GetBoolean())
            {
                return new StepResult(step.Kind, step.Label, Outcome.Inconclusive, trace.LatestT, $"setup: {step.Kind} refused: {reply.GetProperty(ReplyFields.Refused)}");
            }

            if (reply.TryGetProperty(ReplyFields.Late, out var late) && late.GetBoolean())
            {
                return new StepResult(step.Kind, step.Label, Outcome.Inconclusive, trace.LatestT,
                    $"setup: {step.Kind} reached the game after its step had passed, so it runs late on step {reply.GetProperty(CommandArgs.AtStep)}; stamp a later step");
            }

            if (!queueOnly && reply.TryGetProperty(ReplyFields.Queued, out _) && AwaitStamped(step, from) is { } unrun)
            {
                return new StepResult(step.Kind, step.Label, Outcome.Inconclusive, trace.LatestT, unrun);
            }

            if (step.Kind == CommandNames.Perf && step.Args.Any(a => a.StartsWith(CommandArgs.Label + "=", StringComparison.Ordinal))
                && FramePacingProblem(trace.Records.Skip(from)) is { } pacing)
            {
                return new StepResult(step.Kind, step.Label, Outcome.Inconclusive, trace.LatestT, pacing);
            }

            if (step.Kind == CommandNames.Perf)
            {
                var frames = trace.Records.Skip(from).FirstOrDefault(r => r.Kind == RecordKinds.Event && r.Text(RecordFields.Name) == EventNames.Frames);
                if (frames is not null)
                {
                    var measured = MeasurementWindows.Frames(trace.Records, frames);
                    Records.Add(measured);
                    return new StepResult(step.Kind, step.Label, Outcome.Pass, frames.T, "sent" + MeasurementWindows.Detail(measured.Touches))
                        { Contaminated = measured.Contaminated };
                }
            }

            return step.Kind switch
            {
                CommandNames.Screenshot => AwaitEvent(step, EventNames.Screenshot, reply.GetProperty(ReplyFields.File).GetString()!, from, ScreenshotTimeoutS),
                CommandNames.Respawn => AwaitEvent(step, EventNames.Respawned, null, from, Protocol.RespawnTimeoutS + 5),
                CommandNames.Restart => AwaitEvent(step, EventNames.MissionReady, null, from, RestartTimeoutS),
                CommandNames.Video => StartVideo(step, reply, from),
                CommandNames.Input when step.Args.Any(a => a.StartsWith(CommandArgs.Drag + "=", StringComparison.Ordinal) || a == $"{CommandArgs.Press}={CommandArgs.Tap}")
                    => AwaitInputUp(step, from),
                _ => new StepResult(step.Kind, step.Label, Outcome.Pass, trace.LatestT, "sent"),
            };
        }
        catch (IOException e)
        {
            return new StepResult(step.Kind, step.Label, Outcome.Inconclusive, trace.LatestT, $"harness: {step.Kind}: {e.Message}");
        }
    }

    /// <summary>
    /// A command that answers accepted finishes through a trace event (decision 3): a screenshot's file is written at the end
    /// of that frame (the event names the <paramref name="file"/>), and a restart's new mission runs once mission_ready says
    /// so. Frames keep rendering while sim time is paused or a mission loads, so the wait is on wall time.
    /// </summary>
    StepResult AwaitEvent(Step step, string name, string? file, int from, double timeoutS)
    {
        var until = Now.AddSeconds(timeoutS);
        while (true)
        {
            var done = trace.Records.Skip(from).FirstOrDefault(r => r.Kind == RecordKinds.Event
                && (r.Text(RecordFields.Name) == name || name == EventNames.Respawned && r.Text(RecordFields.Name) == EventNames.RespawnFailed)
                && (file is null || r.Text(EventFields.File) == file));
            if (done is not null)
            {
                if (done.Text(RecordFields.Name) == EventNames.RespawnFailed)
                    return new StepResult(step.Kind, step.Label, Outcome.Inconclusive, done.T, Interrupted() ?? $"setup: respawn failed: {done.Text(ReplyFields.Refused)}");
                if (name == EventNames.Respawned)
                    return new StepResult(step.Kind, step.Label, Outcome.Pass, done.T, $"respawned: {done.Text(EventFields.Type)} at {done.Text(CommandArgs.Airbase)}");
                return new StepResult(step.Kind, step.Label, Outcome.Pass, done.T, file ?? $"{name}: {done.Text(EventFields.Mission)}, {done.Text(EventFields.Type)}");
            }

            string? why = Interrupted() ?? (Now > until ? $"harness: no {name} event{(file is null ? "" : " for " + file)} within {Format.Number(timeoutS)} s (see LogOutput.log)" : null);
            if (why is not null)
            {
                return new StepResult(step.Kind, step.Label, Outcome.Inconclusive, trace.LatestT, why);
            }

            Pause();
        }
    }

    /// <summary>
    /// A tap or a drag ends on its input_up event, the frame after its keys or button went up, so the next step's input never
    /// lands mid-press. A seconds= one runs on sim time, so the wait stalls as sim time does.
    /// </summary>
    StepResult AwaitInputUp(Step step, int from)
    {
        double lastT = LatestClock;
        var lastAdvance = Now;
        while (true)
        {
            if (trace.Records.Skip(from).FirstOrDefault(r => r.Kind == RecordKinds.Event && r.Text(RecordFields.Name) == EventNames.InputUp) is { } up)
            {
                return new StepResult(step.Kind, step.Label, Outcome.Pass, up.T, $"{EventNames.InputUp}: {up.Text(EventFields.Key)}");
            }

            if (Halted(ref lastT, ref lastAdvance) is { } why)
            {
                return new StepResult(step.Kind, step.Label, Outcome.Inconclusive, trace.LatestT, why);
            }

            Pause();
        }
    }

    /// <summary>A video step's recording, from its accepted reply until the runner has encoded it; <paramref name="Until"/> is its <see cref="VideoWallS"/> from that reply.</summary>
    sealed record PendingVideo(Step Step, RunPeer Peer, string File, int Frames, int From, DateTime Until);

    readonly List<PendingVideo> videos = new();

    /// <summary>A video step passes once the recording starts; the steps after it run while it records, and <see cref="FinishVideos"/> encodes it.</summary>
    StepResult StartVideo(Step step, JsonElement reply, int from)
    {
        string file = reply.GetProperty(ReplyFields.File).GetString()!;
        int frames = reply.GetProperty(EventFields.Frames).GetInt32();
        videos.Add(new PendingVideo(step, current, file, frames, from, Now.AddSeconds(VideoWallS(frames))));
        return new StepResult(step.Kind, step.Label, Outcome.Pass, trace.LatestT, $"recording {file}: {frames} frames");
    }

    /// <summary>
    /// Encodes every completed recording. Encoding happens in the runner, so its result does not count as a second scenario
    /// step. With <paramref name="wait"/>, waits on wall time for recordings still in progress (<see cref="VideoWallS"/>).
    /// </summary>
    bool FinishVideos(bool wait)
    {
        bool ok = true;
        foreach (var video in videos.ToList())
        {
            video.Peer.Trace.ReadNew();
            var until = Now.AddSeconds(VideoWallS(video.Frames));
            string label = $"encode video {video.Step.Label}".TrimEnd();
            TraceRecord? done;
            while ((done = VideoEvent(video)) is null && wait)
            {
                if ((Interrupted() ?? (Now > until ? $"harness: no video event for {video.File} within {Format.Number(VideoWallS(video.Frames))} s (see LogOutput.log)" : null)) is { } why)
                {
                    videos.Remove(video);
                    Report(new StepResult(StepKinds.Gate, label, Outcome.Inconclusive, trace.LatestT, why));
                    ok = false;
                    break;
                }

                Pause(500);
                video.Peer.Trace.ReadNew();
            }

            if (done is not null)
            {
                videos.Remove(video);
                var result = EncodeVideo(video, done);
                Report(result with { Kind = StepKinds.Gate, Label = label });
                ok &= result.Outcome == Outcome.Pass;
            }
        }

        return ok;
    }

    static TraceRecord? VideoEvent(PendingVideo video) => video.Peer.Trace.Records.Skip(video.From)
        .FirstOrDefault(r => r.Kind == RecordKinds.Event && r.Text(RecordFields.Name) == EventNames.Video && r.Text(EventFields.File) == video.File);

    /// <summary>Wall seconds a recording may take: a minute, plus half a second a frame, which a 4K frame rendered and saved stays well under.</summary>
    internal static double VideoWallS(int frames) => 60 + frames * 0.5;

    /// <summary>
    /// The runner's half of a video: ffmpeg encodes the raw frames into the MP4 (<see cref="VideoRules.EncodeArgs"/>), ffprobe
    /// counts its frames, and the raw file is deleted only once the plugin wrote every frame and the MP4 holds them all
    /// (<see cref="VideoRules.CountProblem"/>); otherwise it stays, named in the reason. The game keeps being pinged meanwhile.
    /// </summary>
    StepResult EncodeVideo(PendingVideo video, TraceRecord done)
    {
        string raw = Path.Combine(video.Peer.Dir, video.File), mp4 = Path.ChangeExtension(raw, VideoRules.Mp4Extension);
        string relative = Path.ChangeExtension(video.File, VideoRules.Mp4Extension);
        int written = (int)Number(done, EventFields.Frames), width = (int)Number(done, EventFields.WPx), height = (int)Number(done, EventFields.HPx), fps = (int)Number(done, EventFields.Fps);
        string Kept(string why) => $"harness: {why}; the raw frames stay at {video.File}";
        StepResult Stop(string why) => new(video.Step.Kind, video.Step.Label, Outcome.Inconclusive, done.T, Kept(why));
        if (done.Text(EventFields.Stopped) is { Length: > 0 } stopped)
        {
            return Stop($"the recording stopped after {written} of {video.Frames} frames: {stopped}");
        }

        var clock = Stopwatch.StartNew();
        var (encodeExit, encodeErrors, encodeStopped) = RunTool("ffmpeg", VideoRules.EncodeArgs(raw, mp4, width, height, fps, VideoRules.Crf(video.Step.Args.Select(a => a.Split('=', 2)).ToDictionary(a => a[0], a => a[1])) ?? VideoRules.DefaultCrf));
        if (encodeStopped is not null)
        {
            return Stop(encodeStopped);
        }

        if (encodeExit != 0)
        {
            return Stop(encodeExit is null ? "ffmpeg is not on the PATH" : $"ffmpeg exited {encodeExit}: {encodeErrors.Trim()}");
        }

        var (_, counted, countStopped) = RunTool("ffprobe", VideoRules.CountArgs(mp4));
        if (countStopped is not null)
        {
            return Stop(countStopped);
        }

        int? encoded = int.TryParse(counted.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : null;
        long rawBytes = File.Exists(raw) ? new FileInfo(raw).Length : 0;
        if (VideoRules.CountProblem(video.Frames, written, rawBytes, width, height, encoded) is { } wrong)
        {
            return Stop(wrong);
        }

        File.Delete(raw);
        return new StepResult(video.Step.Kind, video.Step.Label, Outcome.Pass, done.T,
            $"{relative}: {written} frames of {width}x{height} at {fps} fps, recorded in {Format.Number(Number(done, EventFields.WallS))} s wall,"
            + $" encoded in {Format.Number(Math.Round(clock.Elapsed.TotalSeconds, 1))} s, {Format.Number(Math.Round(new FileInfo(mp4).Length / 1e6, 1))} MB");
    }

    static double Number(TraceRecord record, string field) => record.Fields.GetValueOrDefault(field) is double d ? d : 0;

    /// <summary>
    /// Runs ffmpeg or ffprobe to the end, pausing between polls so the game is pinged and the trace read; its exit code (null
    /// when it isn't on the PATH) and what it printed: stderr for a failure, stdout otherwise. A cancel or the scenario's
    /// deadline kills it, since an encoder that hangs would otherwise hold the run past both, and <c>Stopped</c> says which.
    /// </summary>
    (int? Exit, string Output, string? Stopped) RunTool(string tool, IEnumerable<string> args)
    {
        var start = new ProcessStartInfo(tool) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        Process process;
        try
        {
            process = Process.Start(start)!;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return (null, "", null);
        }

        using (process)
        {
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            while (!process.HasExited)
            {
                if (operatorStop?.Invoke() is not null || cancelled() || Now > deadline)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit();
                    CheckStop();
                    string why = cancelled() ? "cancelled" : "the scenario's timeout ran out";
                    return (null, "", $"{tool} was stopped: {why}");
                }

                Pause(500);
            }

            process.WaitForExit();
            return (process.ExitCode, process.ExitCode == 0 ? stdout.Result : stderr.Result, null);
        }
    }

    /// <summary>Waits for a sample at or after position <paramref name="from"/> in the trace; the reason instead when none comes.</summary>
    /// <summary>
    /// A stamped command (<see cref="StepStamps"/>) the plugin queued: waits for its trace record on its step, so the step's
    /// outcome and every later step follow what ran there. Why it can't pass, or null once it ran.
    /// </summary>
    string? AwaitStamped(Step step, int from)
    {
        double lastT = LatestClock;
        var lastAdvance = Now;
        int seen = from;
        while (true)
        {
            trace.ReadNew();
            for (; seen < trace.Records.Count; seen++)
            {
                var ran = trace.Records[seen];
                if (ran.Kind != RecordKinds.Command || ran.Text(RecordFields.Name) != step.Kind
                    || (!ran.Fields.ContainsKey(RecordFields.Reply + "." + ReplyFields.RanAtStep) && ran.Fields.GetValueOrDefault(RecordFields.Reply + "." + ReplyFields.Ok) is not false))
                    continue;
                if (step.Replayed) replayFrom = seen + 1;
                return ran.Fields.GetValueOrDefault(RecordFields.Reply + "." + ReplyFields.Ok) is true ? null
                    : $"setup: {step.Kind} refused on its step: {ran.Text(RecordFields.Reply + "." + ReplyFields.Refused)}";
            }

            if (Halted(ref lastT, ref lastAdvance) is { } why)
            {
                return why;
            }

            Pause();
        }
    }

    string? AwaitSample(int from)
    {
        var lastAdvance = Now;
        while (!trace.Records.Skip(from).Any(r => r.Kind == RecordKinds.Sample))
        {
            if (Recording)
                lastAdvance = Now;
            if ((Interrupted() ?? ((Now - lastAdvance).TotalSeconds > StallS ? $"harness: no sample for {StallS} s (see LogOutput.log)" : null)) is { } why)
            {
                return why;
            }

            Pause();
        }

        return Interrupted();
    }

    /// <summary>
    /// Where a watch step leaves the trace for the next watch step on <paramref name="Peer"/>: its samples from the one after
    /// the sample that decided, so the rest of the batch read with it is judged by the next step and not skipped; its events
    /// from the first record past the decisive sample's frame, since an event condition reads every event up to that frame.
    /// </summary>
    sealed record Handoff(RunPeer Peer, int Samples, int Events);

    /// <summary>
    /// Decides a wait, log, require or check on sim time. Met is PASS; a window with a hole is INCONCLUSIVE harness; not met
    /// is FAIL for a check and INCONCLUSIVE setup for the rest, which stops the run. A record reads once and is MEASURED, its
    /// value kept for verdict.json. A condition on truth paths is read on the truth records, any other on the samples
    /// (decision 5; lint keeps a condition to one tier).
    /// </summary>
    (StepResult, Handoff) Watch(Step step, int cursor, int eventsFrom)
    {
        int first = cursor;
        var condition = step.Condition!;
        string kind = condition.Paths.Any(TruthFields.IsTruthPath) ? RecordKinds.Truth : RecordKinds.Sample;
        var scope = new ConditionScope(trace.Records, eventsFrom) { ExcludeContaminated = step.Kind == StepKinds.Record };
        double start = cursor > 0 ? Clock(trace.Records[cursor - 1]) : 0;
        var window = new Window(start, step.DeadlineS, step.HoldS, Protocol.MaxGapPeriods / (double)Math.Min(SpeedPlan.SampleHz(scenario, speed), Protocol.TraceHz));
        var records = trace.Records;
        var scale = records.Take(cursor).LastOrDefault(r => r.Kind == RecordKinds.Event && r.Text(RecordFields.Name) == EventNames.TimeScale);
        window.TimeScale(start, WallClock ? 1 : scale?.Fields.GetValueOrDefault(RecordFields.To) is double to ? to : 1);
        double lastT = start;
        var lastAdvance = Now;
        while (true)
        {
            // Nothing after the owner's takeover decides a step: from there the owner flies, not the scenario.
            int end = Takeover() is not null && current == peers[0] ? Math.Min(records.Count, takeoverAt) : records.Count;
            for (; cursor < end; cursor++)
            {
                var sample = records[cursor];
                if (!WallClock && sample.Kind == RecordKinds.Event && sample.Text(RecordFields.Name) == EventNames.TimeScale && sample.Fields.GetValueOrDefault(RecordFields.To) is double changed)
                {
                    window.TimeScale(sample.T, changed);
                }

                if (sample.Kind == kind && window.Feed(Clock(sample), condition.Read(sample, scope)) is var state and not WindowState.Pending)
                {
                    int events = cursor + 1;
                    while (events < end && records[events].AtOrBefore(sample))
                    {
                        events++;
                    }

                    var next = new Handoff(current, cursor + 1, events);
                    if (state == WindowState.Met && condition is RecordCondition record)
                    {
                        // With no mark a touch counts from the step's first sample, though a handoff starts its events later.
                        string? mark = record.Named?.Since ?? record.Event?.Since;
                        int from = mark is null ? Math.Min(eventsFrom, first) : scope.Since(mark, sample) ?? eventsFrom;
                        var touches = MeasurementWindows.Touches(records, from, cursor + 1);
                        if (record.Event?.Latest(sample, scope)?.Latest is { } hit && hit.Text(RecordFields.Name) == EventNames.Frames)
                        {
                            touches = MeasurementWindows.Frames(records, hit).Touches.ToList();
                        }
                        // A comparison describes its retained slices, so a discarded slice does not taint the result.
                        bool comparison = record.Named is OnMinusOffCondition;
                        var measured = new RecordedValue(step.Label, record.Of, record.Event?.Latest(sample, scope)?.Latest.T ?? sample.T, record.Value(sample, scope))
                            { Touches = comparison && record.Value(sample, scope) is not null ? Array.Empty<MeasurementTouch>() : touches };
                        Records.Add(measured);
                        var result = Decided(step, window, state, sample, DecidedAt(window, sample));
                        return (result with
                        {
                            Detail = result.Detail + (comparison ? "" : MeasurementWindows.Detail(touches)),
                            Contaminated = measured.Contaminated || (comparison && measured.Value is null && touches.Count > 0),
                        }, next);
                    }

                    var decision = Decided(step, window, state, sample, DecidedAt(window, sample));
                    if (decision.Outcome == Outcome.Fail && !scenario.Measure)
                    {
                        var during = records.Skip(first).Take(cursor - first);
                        if (first > 0)
                        {
                            during = during.SkipWhile(r => r.AtOrBefore(records[first - 1]));
                        }
                        if (window.MissedDeadline is { } deadline)
                        {
                            during = during.Where(r => Clock(r) <= deadline + 1e-6);
                        }
                        if (Verdict.InterruptedCheck(condition, step.Label, during) is { } reason)
                        {
                            decision = decision with { Outcome = Outcome.Inconclusive, Detail = reason };
                        }
                    }
                    return (decision, next);
                }
            }

            if (Halted(ref lastT, ref lastAdvance) is { } why)
            {
                return (new StepResult(step.Kind, step.Label, Outcome.Inconclusive, WallClock ? trace.LatestT : lastT, why), new Handoff(current, cursor, cursor));
            }

            Pause();
        }
    }

    /// <summary>The sim time a step is told at: the window's, or while frozen the sample's, since the window ran on wall time.</summary>
    double DecidedAt(Window window, TraceRecord sample) => WallClock ? sample.T : window.DecidedAt;

    bool Recording => videos.Any(v => v.Peer == current && Now < v.Until && VideoEvent(v) is null);

    /// <summary>
    /// Why the steps can't go on (<see cref="Interrupted"/>), or that sim time has stood still for <see cref="StallS"/> since it
    /// last advanced past <paramref name="lastT"/>. A recording in progress on this peer holds its game's frame whenever the
    /// disk falls behind its raw frames, for seconds at a time on a slow or nearly full disk, so until its video event or
    /// <see cref="VideoWallS"/> sim time standing still is not a stall, and the <see cref="StallS"/> count starts after it.
    /// </summary>
    string? Halted(ref double lastT, ref DateTime lastAdvance)
    {
        if (LatestClock > lastT || Recording)
        {
            lastT = LatestClock;
            lastAdvance = Now;
        }

        return Interrupted() ?? ((Now - lastAdvance).TotalSeconds <= StallS ? null
            : WallClock ? $"harness: no trace record for {StallS} s while frozen (hung)"
            : EndScreen() is { } end ? $"setup: the mission ended ({end.Text(EventFields.Resolution)} at mission time {end.Text(EventFields.MissionTimeS)} s) and its end screen stopped sim time at t={Format.Number(lastT)}; end the steps with a wait on mission_end"
            : $"harness: sim time stopped at t={Format.Number(lastT)} for {StallS} s (paused or hung)");
    }

    /// <summary>
    /// The mission_end whose end screen holds the game paused now, or null: the latest time-scale write is the game's own to 0,
    /// and the latest of mission_end and mission_ready before it is a mission_end, so of the mission running now.
    /// </summary>
    TraceRecord? EndScreen()
    {
        var events = trace.Records.Where(r => r.Kind == RecordKinds.Event).ToList();
        int pause = events.FindLastIndex(r => r.Text(RecordFields.Name) == EventNames.TimeScale);
        if (pause < 0 || events[pause].Text(RecordFields.By) != EventNames.ByGame || events[pause].Fields.GetValueOrDefault(RecordFields.To) is not 0.0)
        {
            return null;
        }

        var last = events.Take(pause).LastOrDefault(r => r.Text(RecordFields.Name) is EventNames.MissionEnd or EventNames.MissionReady);
        return last?.Text(RecordFields.Name) == EventNames.MissionEnd ? last : null;
    }

    /// <summary>
    /// A slices step (decision 4): the setting at on and off in turn, on, off, off, on repeated, each flip set as a config step
    /// sets it and its settle seconds discarded, each slice bracketed by two perf commands so the sampler writes its frames as a
    /// frames event labelled with its side; only keepalive pings run inside a slice. The setting is then left at off. The window
    /// state goes with the figures, since a restored window adds the frame's rendering to them.
    /// </summary>
    StepResult Slices(Step step, int from)
    {
        var plan = step.Slices!;

        // Each returns the step's INCONCLUSIVE result when the command is refused or the sim seconds can't pass, else null.
        StepResult? Send(string kind, params string[] args) => Command(new Step { Kind = kind, Label = step.Label, Args = args }) is { Outcome: not Outcome.Pass } r ? r with { Kind = step.Kind } : null;
        StepResult? Wait(double seconds)
        {
            double until = trace.LatestT + seconds, lastT = trace.LatestT;
            for (var lastAdvance = Now; trace.LatestT < until; Pause())
            {
                if (Halted(ref lastT, ref lastAdvance) is { } why)
                {
                    return new StepResult(step.Kind, step.Label, Outcome.Inconclusive, lastT, why);
                }
            }

            return null;
        }

        string[] Set(string side) => [.. step.Args, $"{CommandArgs.Value}={(side == NamedChecks.On ? plan.On : plan.Off)}"];
        int minimized = 0;
        for (int i = 0; i < plan.Count; i++)
        {
            string side = NamedChecks.SliceSide(i);
            bool flip = i == 0 || side != NamedChecks.SliceSide(i - 1);
            var failed = (flip ? Send(CommandNames.Config, Set(side)) ?? Wait(plan.SettleS) : null)
                ?? Send(CommandNames.Perf)
                ?? Wait(plan.SliceS)
                ?? Send(CommandNames.Perf, $"{CommandArgs.Label}={side}");
            if (failed is not null)
            {
                return Send(CommandNames.Config, Set(NamedChecks.Off)) ?? failed;
            }

            minimized += Game.IsMinimized(game) ? 1 : 0;
        }

        // A cap or vsync pads every frame to its period on both sides, so a cost under its headroom would read as none.
        var slices = trace.Records.Skip(from).Where(r => r.Kind == RecordKinds.Event && r.Text(RecordFields.Name) == EventNames.Frames).ToList();
        var contaminated = slices.Select(s => MeasurementWindows.Frames(trace.Records, s)).Where(s => s.Contaminated).ToList();
        string contamination = string.Concat(contaminated.Select(s => $"; slice {s.Label} ending t={Format.Number(s.T)}" + MeasurementWindows.Detail(s.Touches)));
        string window = minimized == plan.Count ? "minimized" : minimized == 0 ? "restored" : $"minimized in {minimized} of {plan.Count} slices";
        return Send(CommandNames.Config, Set(NamedChecks.Off)) ?? (FramePacingProblem(slices) is { } pacing
            ? new StepResult(step.Kind, step.Label, Outcome.Inconclusive, trace.LatestT, pacing)
            : new StepResult(step.Kind, step.Label, Outcome.Pass, trace.LatestT, $"{plan.Count} slices of {Format.Number(plan.SliceS)} s, {Format.Number(plan.SettleS)} s settled"
                + $" after each flip, then left off; window {window}, vsync 0, fps cap {slices.FirstOrDefault()?.Text(EventFields.FpsCap) ?? "-1"}" + contamination)
                { Contaminated = slices.Count > 0 && contaminated.Count == slices.Count });
    }

    /// <summary>
    /// The frame-rate target an uncapped launch passes as <c>-limitframerate</c>: one no PC reaches. The game's parser
    /// takes "-1" for another flag and drops the override, keeping the menu's 60 fps cap.
    /// </summary>
    public const int UncappedFrameRate = 1000;

    static string? FramePacingProblem(IEnumerable<TraceRecord> records)
    {
        var capped = records.FirstOrDefault(s => s.Kind == RecordKinds.Event && s.Text(RecordFields.Name) == EventNames.Frames
            && (s.Text(EventFields.Vsync) != "0" || (s.Text(EventFields.FpsCap) != "-1"
                && !(int.TryParse(s.Text(EventFields.FpsCap), NumberStyles.Number, CultureInfo.InvariantCulture, out var cap) && cap >= UncappedFrameRate))));
        return capped is null ? null : $"setup: frames were paced (vsync {capped.Text(EventFields.Vsync)}, fps cap "
            + $"{capped.Text(EventFields.FpsCap)}), which hides a cost under the cap; set VSync off and the FPS limit to Unlimited in the game's graphics settings";
    }

    static StepResult Decided(Step step, Window window, WindowState state, TraceRecord sample, double at)
    {
        string detail = window.Decisive.Detail;
        string held = step.HoldS > 0 ? $", held {Format.Number(window.HeldFor)} s over {window.Samples} samples" : "";
        var (outcome, text) = state switch
        {
            WindowState.Met when step.Kind == StepKinds.Record => (Outcome.Measured, detail),
            WindowState.Met when step.Kind == StepKinds.Sleep => (Outcome.Pass, $"waited {Format.Number(window.HeldFor)} sim seconds"),
            WindowState.Met => (Outcome.Pass, (step.HoldS > 0 ? "worst " : "") + detail + held),
            WindowState.Gap => (Outcome.Inconclusive, "harness: " + detail),
            _ when step.Kind == StepKinds.Check => (Outcome.Fail, $"{detail} at t={Format.Number(at)}"),
            _ when step.Kind == StepKinds.Require => (Outcome.Inconclusive, $"setup: require not met: {detail} at t={Format.Number(at)}"),
            _ => (Outcome.Inconclusive, $"setup: not met within {Format.Number(step.DeadlineS)} s: {detail}"),
        };
        return new StepResult(step.Kind, step.Label, outcome, at, text, Story.StateLine(sample, step.Condition!.Paths));
    }

    string? Interrupted()
    {
        CheckStop();
        if (cancelled())
        {
            return "harness: cancelled";
        }

        if (Takeover() is { } owner)
        {
            return Verdict.OwnerTookOver(owner.T, owner.Text(EventFields.TakeoverKey), owner.Text(EventFields.Button), owner.Fields.GetValueOrDefault(EventFields.MissionTimeS) as double?);
        }

        if (peers.FirstOrDefault(p => !p.Bare && p.Game is { HasExited: true }) is { } exited)
        {
            return $"harness: the game{(exited.Name.Length > 0 ? " of " + exited.Name : "")} exited (code {exited.Game!.ExitCode}) at t={Format.Number(trace.LatestT)}";
        }

        return Now > deadline ? TimedOut : null;
    }

    string TimedOut => $"harness: the run hit its {Format.Number(scenario.TimeoutS)} s timeout";

    /// <summary>The owner's takeover (<see cref="EventNames.OwnerTakeover"/>) in the host's trace, scanned once per record; null until one comes.</summary>
    TraceRecord? Takeover()
    {
        var records = peers[0].Trace.Records;
        for (; takeover is null && takeoverScan < records.Count; takeoverScan++)
        {
            if (records[takeoverScan].Kind == RecordKinds.Event && records[takeoverScan].Text(RecordFields.Name) == EventNames.OwnerTakeover)
            {
                takeover = records[takeoverScan];
                takeoverAt = takeoverScan;
            }
        }

        return takeover;
    }

    /// <summary>
    /// After the owner took over, the runner sends nothing and keeps reading the trace until the game ends, the run is
    /// cancelled, the scenario's time runs out or the owner hands back with the takeover key (<see cref="EventNames.OwnerReturn"/>), so the
    /// trace and the story hold what the owner did. The run is tainted either way, so nothing is left to run after a hand-back.
    /// </summary>
    void AwaitOwner()
    {
        var records = peers[0].Trace.Records;
        int scan = takeoverAt;
        while (takeover is not null && !cancelled() && Now <= deadline && !peers.Any(p => !p.Bare && p.Game is { HasExited: true }))
        {
            CheckStop();
            for (; scan < records.Count; scan++)
            {
                if (records[scan].Kind == RecordKinds.Event && records[scan].Text(RecordFields.Name) == EventNames.OwnerReturn)
                {
                    return;
                }
            }

            Pause(500);
        }
    }

    void Pause(int ms = PollMs)
    {
        (sleep ?? Thread.Sleep)(ms);
        tick();
        trace.ReadNew();
        if (current != peers[0])
        {
            peers[0].Trace.ReadNew();
        }

        // Keep every launched framework peer alive even when the current step watches another peer or a bare client.
        // Use wall time: the watchdog runs while sim time is paused too. The owner takes over without runner commands.
        if (Takeover() is null && !cancelled() && Now <= deadline && clock.GetElapsedTime(keepAliveAt).TotalSeconds >= Protocol.KeepAliveS)
        {
            // A missed ping is not a result: the next one lands well inside IdleQuitS, and the stall and exit checks own a hung game.
            foreach (var peer in peers.Where(p => !p.Bare && p.Game is { HasExited: false } && p.Channel is not null && p.Trace.Header is not null))
            {
                try
                {
                    peer.Channel!.Send(CommandNames.Ping, Array.Empty<string>());
                }
                catch (IOException)
                {
                }
            }

            keepAliveAt = clock.GetTimestamp();
        }
    }
}
