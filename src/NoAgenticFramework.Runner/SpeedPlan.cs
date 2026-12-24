using System.Globalization;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>A speed from <c>--speed</c> or <c>--realtime</c>, with the flag as the story names it.</summary>
public sealed record SpeedFlag(double Value, string Name);

/// <summary>What a run's speed ended up as and why, for the story header and verdict.json.</summary>
public sealed record SpeedChoice(double Speed, string Why);

/// <summary>One time_scale write by the runner, as the trace holds it.</summary>
public sealed record SpeedSwitch(double T, double From, double To);

/// <summary>The speed a run asked for, every switch the runner made and the speed it really played at, as verdict.json keeps them.</summary>
public sealed record SpeedReport(double Requested, string Why, int SampleHz, IReadOnlyList<SpeedSwitch> Switches, PlayedSpeed? Played = null);

/// <summary>
/// The speed a run really played at (<see cref="SpeedPlan.Played"/>): sim seconds per wall second over the
/// <paramref name="RunningS"/> wall seconds the mission ran, the mean time scale asked for over the same seconds, and a note
/// when it fell short, else empty. The note never changes a verdict.
/// </summary>
public sealed record PlayedSpeed(double Realised, double Asked, double RunningS, string Note);

/// <summary>
/// The sim speed a run plays at (decision 10): which speed, the 1x stretches the injected switches leave around the steps that
/// measure or photograph real time, and the sample rate that keeps sim-time resolution as written. Pure functions over the
/// scenario's steps; <see cref="Interpreter"/> sends the switches through the <c>time</c> command.
/// </summary>
public static class SpeedPlan
{
    /// <summary>The speed of a run that names none and has no reason to stay at 1x.</summary>
    public const double DefaultSpeed = 4;

    /// <summary>A speed: a number above 0 up to the time command's top (<see cref="CommandArgs.TimeScaleRange"/>), since 0 pauses.</summary>
    public static bool TryParse(string? text, out double speed)
    {
        bool ok = CommandArgs.TryTimeScale(text, out float scale) && scale > 0;
        speed = ok ? double.Parse(text!, CultureInfo.InvariantCulture) : 0;
        return ok;
    }

    /// <summary>
    /// <c>--speed &lt;n&gt;</c> or <c>--realtime</c> (<c>--speed 1</c>): the flag, null for neither, and the error to print
    /// when they are misused.
    /// </summary>
    public static (SpeedFlag? Flag, string? Error) ParseFlag(string[] args)
    {
        int at = CliArguments.IndexOf(args, "speed");
        bool realtime = CliArguments.Has(args, "realtime");
        if (at < 0 && !realtime)
        {
            return (null, null);
        }

        if (args is not ["run" or "batch" or "queue", ..])
        {
            return (null, "--speed and --realtime apply to run, batch and queue only");
        }

        if (at >= 0 && realtime)
        {
            return (null, "--realtime is --speed 1; give one of them");
        }

        if (realtime)
        {
            return (new SpeedFlag(1, "--realtime"), null);
        }

        return TryParse(CliArguments.Value(args, "speed"), out double speed) ? (new SpeedFlag(speed, "--speed " + Format.Number(speed)), null)
            : (null, $"--speed takes {CommandArgs.SpeedRange}");
    }

    static readonly string[] HeldActs = ActRules.Held.Append(CommandArgs.Hold).ToArray();

    /// <summary>
    /// Why a scenario defaults to 1x, or null when it defaults to <see cref="DefaultSpeed"/>: its subject is a reaction or a
    /// held input, and the game's AI, the held buttons and the runner's command timing each work in a window that does not
    /// shrink with sim speed. A group refuses <c>time</c>. A video records game time at the time scale, and the steps after
    /// it run during the recording, so the whole run holds 1x.
    /// </summary>
    public static string? RealtimeReason(Scenario scenario)
    {
        if (scenario.Peers.Count > 0)
        {
            return "a group refuses time";
        }

        foreach (var step in scenario.Steps)
        {
            if (step.Kind == CommandNames.Video)
            {
                return "a video records at the time scale";
            }

            if (step.Kind == CommandNames.Fly && step.Args.Contains($"{CommandArgs.Mode}={CommandArgs.ModeAi}"))
            {
                return "fly mode=ai";
            }

            if (step.Kind == CommandNames.Act && step.Args.Select(a => a.Split('=')[0]).FirstOrDefault(HeldActs.Contains) is { } held)
            {
                return "act " + held;
            }

            if (step.Kind == CommandNames.Ai)
            {
                return "ai " + step.Args.Select(a => a.Split('=')[0]).FirstOrDefault();
            }
        }

        return null;
    }

    /// <summary>
    /// The run's speed, first rule that applies: the scenario's own <c>time</c> steps (its author owns the timing, so nothing
    /// is injected), the command line, the scenario's <c>"speed"</c>, 1x for a <see cref="RealtimeReason"/>, else
    /// <see cref="DefaultSpeed"/>.
    /// </summary>
    public static SpeedChoice Choose(Scenario scenario, SpeedFlag? flag, bool joined = false)
    {
        // A joined client's game runs on the host's clock; its own time scale would only skew what it samples against the host.
        if (joined)
        {
            return new SpeedChoice(1, "a --join client plays at 1x, the host's time");
        }

        if (scenario.Steps.Any(s => s.Kind == CommandNames.Time))
        {
            return new SpeedChoice(1, "the scenario's own time steps set it");
        }

        if (flag is not null)
        {
            return new SpeedChoice(flag.Value, flag.Name);
        }

        if (scenario.Speed is { } own)
        {
            return new SpeedChoice(own, "\"speed\" in the scenario");
        }

        return RealtimeReason(scenario) is { } reason ? new SpeedChoice(1, "1x by default: " + reason)
            : new SpeedChoice(DefaultSpeed, scenario.Steps.Any(s => s.Kind == StepKinds.Wait) && !StartsWithSettleGate(scenario.Steps) ? $"default, from mission ready: the first wait allows over {SettleGateMaxS} s" : "default");
    }

    /// <summary>
    /// The sample rate to launch with: the scenario's multiplied by the speed, so samples stay as far apart in sim time as it
    /// wrote, within the lint cap; the plugin then caps it at the physics rate (<see cref="Protocol.SampleHzFlag"/>).
    /// </summary>
    public static int SampleHz(int scenarioHz, double speed) =>
        (int)Math.Clamp(Math.Round(scenarioHz * speed, MidpointRounding.AwayFromZero), 1, Protocol.MaxSampleHz);

    /// <summary>
    /// The launch rate for <paramref name="scenario"/>. One that measures frame time (a perf bracket or slices) keeps the rate
    /// it wrote: the rate is fixed at launch, and a multiplied one would charge its 1x frame-time windows four times the
    /// sampling cost, against a baseline that paid the written rate.
    /// </summary>
    public static int SampleHz(Scenario scenario, double speed) =>
        scenario.Steps.Any(s => s.Kind is CommandNames.Perf or StepKinds.Slices) ? scenario.SampleHz : SampleHz(scenario.SampleHz, speed);

    /// <summary>
    /// The scale step <paramref name="index"/> runs at, or null when the runner injects none (1x, or the scenario's own
    /// <c>time</c> steps). The run starts at 1x and holds it through the first wait, the settle gate; a scenario with no wait,
    /// or whose first wait has a timeout over <see cref="SettleGateMaxS"/>, settles at mission ready. 1x also covers a perf
    /// bracket (an unlabeled <c>perf</c> through the labeled one that closes it), every screenshot and slices step, which
    /// measure or photograph real time, and every restart. Nothing is injected from a freeze through its unfreeze, which puts
    /// back the scale the freeze found.
    /// </summary>
    public static double? ScaleDuring(IReadOnlyList<Step> steps, int index, double speed)
    {
        if (speed == 1 || steps.Any(s => s.Kind == CommandNames.Time))
        {
            return null;
        }

        bool settled = !StartsWithSettleGate(steps), bracket = false, frozen = false;
        for (int i = 0; ; i++)
        {
            var step = steps[i];
            if (i == index)
            {
                return frozen ? null : settled && !bracket && !(step.Kind is CommandNames.Perf or CommandNames.Screenshot or CommandNames.Restart or StepKinds.Slices) ? speed : 1;
            }

            frozen = step.Kind == CommandNames.Freeze || frozen && step.Kind != CommandNames.Unfreeze;
            if (step.Kind == CommandNames.Perf)
            {
                bracket = !step.Args.Any(a => a.StartsWith(CommandArgs.Label + "=", StringComparison.Ordinal));
            }

            if (step.Kind == StepKinds.Wait)
            {
                settled = true;
            }
            else if (step.Kind == CommandNames.Restart)
            {
                settled = !StartsWithSettleGate(steps.Skip(i + 1));
            }
        }
    }

    /// <summary>The longest timeout, in sim seconds, a first wait can have and still be the settle gate. A longer one is for a flight leg or the test's own event.</summary>
    public const double SettleGateMaxS = 60;

    static bool StartsWithSettleGate(IEnumerable<Step> steps) => steps.FirstOrDefault(s => s.Kind == StepKinds.Wait) is { DeadlineS: <= SettleGateMaxS };

    /// <summary>Every time_scale write the runner made, in trace order.</summary>
    public static List<SpeedSwitch> Switches(IReadOnlyList<TraceRecord> trace) => trace
        .Where(r => r.Kind == RecordKinds.Event && r.Text(RecordFields.Name) == EventNames.TimeScale && r.Text(RecordFields.By) == EventNames.ByAgentic)
        .Select(r => new SpeedSwitch(r.T, Number(r, RecordFields.From), Number(r, RecordFields.To))).ToList();

    static double Number(TraceRecord r, string field) => r.Fields.GetValueOrDefault(field) is double value ? value : 0;

    /// <summary>The share of the asked speed, to two decimals, below which a run is called slow.</summary>
    public const double SlowBelow = 0.9;

    /// <summary>
    /// The speed the mission really played at, from the trace's own clocks, or null when no mission ran: from the first
    /// sample to the last record, and again from the first sample after each restart. Time at scale 0 (a pause, a freeze, an
    /// end screen) is left out, since nobody asked it to pass. The asked speed is the traced scale averaged over the same
    /// wall seconds.
    /// </summary>
    public static PlayedSpeed? Played(IReadOnlyList<TraceRecord> trace, bool headlessHelps)
    {
        double scale = 1, sim = 0, wall = 0, asked = 0;
        (double T, double Wall)? last = null;

        // Log records are left out: a collapsed run of repeats is written late with its first line's time.
        foreach (var r in trace.Where(r => r.Kind is RecordKinds.Sample or RecordKinds.Event))
        {
            if ((last is not null || r.Kind == RecordKinds.Sample) && r.Fields.GetValueOrDefault(RecordFields.WallTime) is double at)
            {
                if (last is { } from && scale > 0)
                {
                    sim += r.T - from.T;
                    wall += at - from.Wall;
                    asked += scale * (at - from.Wall);
                }

                last = (r.T, at);
            }

            string name = r.Kind == RecordKinds.Event ? r.Text(RecordFields.Name) : "";
            if (name == EventNames.TimeScale)
            {
                scale = Number(r, RecordFields.To);
            }
            else if (name == EventNames.MissionRestart)
            {
                last = null;
            }
        }

        if (wall <= 0)
        {
            return null;
        }

        string note = Math.Round(sim / asked, 2) >= SlowBelow ? ""
            : $"Slow: below {Format.Number(SlowBelow)}x of what was asked." + (headlessHelps ? " Try --headless: no step takes a picture or video." : "");
        return new PlayedSpeed(Math.Round(sim / wall, 3), Math.Round(asked / wall, 3), Math.Round(wall, 1), note);
    }

    /// <summary>
    /// Whether a slow run of <paramref name="scenario"/> could be repeated with <c>--headless</c>: <paramref name="command"/> takes
    /// the flag, no step takes a picture or video, and none measures frame time, which headless changes.
    /// </summary>
    public static bool HeadlessHelps(string command, Scenario scenario) =>
        CliArguments.Flags[command].Contains("headless") && ScenarioFile.HeadlessRefusal(scenario, headless: true) is null
        && !scenario.Steps.Any(s => s.Kind is CommandNames.Perf or StepKinds.Slices);

    public static SpeedReport Report(SpeedChoice choice, int sampleHz, IReadOnlyList<TraceRecord> trace, bool headlessHelps = false) =>
        new(choice.Speed, choice.Why, sampleHz, choice.Speed > 1 ? Switches(trace) : new(), Played(trace, headlessHelps));

    /// <summary>
    /// The line story.md's header carries, so a reader can tell a 4x run from a 1x one: the speed and why, for an accelerated
    /// run each switch with the wall-time rate it sampled at, and the speed it really played at.
    /// </summary>
    public static string Line(SpeedReport report)
    {
        string speed = $"{Format.Number(report.Requested)}x ({report.Why})";
        if (report.Requested <= 1)
        {
            return $"Speed: {speed}." + PlayedText(report);
        }

        string switches = report.Switches.Count > 0 ? string.Join("; ", report.Switches.Select(s => $"t={Format.Number(s.T)} {Format.Number(s.From)} to {Format.Number(s.To)}")) : "never switched";
        return $"Speed: {speed}, sampled at {report.SampleHz} Hz on wall time. Switches: {switches}." + PlayedText(report);
    }

    /// <summary>The digest's line, the story's without the switches; null for a run that recorded no played speed.</summary>
    public static string? DigestLine(SpeedReport? report) => report?.Played is null ? null
        : $"Speed: {Format.Number(report.Requested)}x ({report.Why})." + PlayedText(report);

    static string PlayedText(SpeedReport report) => report.Played is not { } played ? ""
        : $" Played at {Format.Number(played.Realised)}x of {Format.Number(played.Asked)}x asked, over {Format.Number(played.RunningS)} s of running mission."
            + (played.Note.Length > 0 ? " " + played.Note : "");
}
