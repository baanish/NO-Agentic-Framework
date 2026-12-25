using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace NoAgenticFramework.Shared;

/// <summary>A verdict or a step's result; <see cref="Measured"/> is a measurement scenario's verdict and a record step's result.</summary>
public enum Outcome { Pass, Fail, Inconclusive, Measured }

/// <summary>Step kinds: the commands in <see cref="CommandNames.StepArgs"/>, watch kinds, slices, and the runner's own gate and built-in results.</summary>
public static class StepKinds
{
    public const string Gate = "gate";
    public const string Builtin = "builtin";
    public const string Wait = "wait";
    public const string Sleep = "sleep";
    public const string Log = "log";
    public const string Require = "require";
    public const string Check = "check";

    /// <summary>Reads a value into the run's records, never judging it (<see cref="RecordCondition"/>).</summary>
    public const string Record = "record";

    /// <summary>Interleaved on and off slices of a mod's setting, each slice's frames summarised as a frames event (decision 4).</summary>
    public const string Slices = "slices";

    /// <summary>The runner's result for one of the scenario's expected errors (<see cref="Verdict.ExpectedErrors"/>).</summary>
    public const string Expected = "expected";

    public static bool IsCommand(string kind) => CommandNames.StepArgs.ContainsKey(kind);

    public static bool IsScenarioStep(string kind) => kind is not (Gate or Builtin or Expected);
}

/// <summary>
/// A scenario's <c>"expected_errors"</c> entry: the Error or Fatal lines of the plugin under test whose log source is
/// <see cref="Source"/> (its Unity exceptions included, credited by stack frame as the log check credits them) that contain
/// <see cref="Contains"/>. Require at least <see cref="Min"/> of them, or allow one followed by <see cref="RetractedBy"/>.
/// </summary>
public sealed record ExpectedError(string Source, string Contains, int Min, string? RetractedBy = null)
{
    public bool Matches(string text) => text.Contains(Contains, StringComparison.Ordinal);

    public string Label => $"error from {Source} containing \"{Contains}\"";
}

/// <summary>Error and Fatal lines from a source nobody judged, collapsed: <see cref="Count"/> repeats of the same first line.</summary>
public sealed record NoiseLine(string Level, string Source, string Text, int Count);

/// <summary>
/// One step's result. <see cref="Detail"/> holds the values that decided it; for INCONCLUSIVE it starts with
/// <c>setup:</c> (fix the scenario) or <c>harness:</c> (report the framework or game).
/// </summary>
public sealed record StepResult(string Kind, string Label, Outcome Outcome, double? T, string Detail, string State = "")
{
    public bool Contaminated { get; init; }
}

/// <summary>
/// What a record step read, as verdict.json lists it under <c>records</c>: its label, what it read (a path, or an event's name
/// and field), when (the sample read, or the matched event), and the value, a number, string or true/false, or null when the
/// path or event was absent.
/// </summary>
public sealed record RecordedValue(string Label, string Of, double T, object? Value)
{
    public IReadOnlyList<MeasurementTouch> Touches { get; init; } = Array.Empty<MeasurementTouch>();
    public bool Contaminated => Touches.Count > 0;
}

public sealed record Verdict(Outcome Outcome, string Reason)
{
    public bool GameCrashed { get; init; }
    internal int FailureDetailOffset { get; init; }

    public int ExitCode => Outcome switch { Outcome.Pass or Outcome.Measured => 0, Outcome.Fail => 1, _ => 2 };

    public static string Word(Outcome o) => o switch { Outcome.Pass => "PASS", Outcome.Fail => "FAIL", Outcome.Measured => "MEASURED", _ => "INCONCLUSIVE" };

    /// <summary>
    /// Decision 4's fail-closed rules, in order: the owner's takeover, which taints the run from its first press so that nothing
    /// before or after it (a failure, the log checks) decides it; a game crash; anything outside the scenario touching the run or
    /// the framework reporting its own error, then another unexpected exit, any failure, any step that couldn't decide, then a run that stopped early
    /// or checked nothing. Only what is left is PASS, or for a <paramref name="measure"/> scenario MEASURED, its reason listing
    /// what each record step read, and only when one was read: a measurement whose requires and waits held, whose checks (if
    /// any) passed, and which ran every step.
    /// </summary>
    public static Verdict Decide(IReadOnlyList<StepResult> results, int scenarioSteps, IReadOnlyList<string> outsideTouches, bool measure = false, Verdict? gameExit = null)
    {
        if (results.FirstOrDefault(r => r.Outcome == Outcome.Inconclusive && r.Detail.StartsWith(OwnerPrefix, StringComparison.Ordinal)) is { } owner)
        {
            return new Verdict(Outcome.Inconclusive, owner.Detail);
        }

        if (gameExit?.GameCrashed == true)
        {
            return gameExit;
        }

        if (outsideTouches.Count > 0)
        {
            return new Verdict(Outcome.Inconclusive, "harness: " + outsideTouches[0]);
        }

        // A framework error (FrameworkErrors, the only builtin harness: result) outranks a failure, since a broken framework can
        // fake a failure or a stall. A log check's setup: INCONCLUSIVE over a shared log name does not: it only says some lines
        // went uncredited.
        if (results.FirstOrDefault(r => r.Kind == StepKinds.Builtin && r.Outcome == Outcome.Inconclusive && r.Detail.StartsWith("harness:", StringComparison.Ordinal)) is { } framework)
        {
            return new Verdict(Outcome.Inconclusive, framework.Detail);
        }

        if (gameExit is not null)
        {
            return gameExit;
        }

        if (results.FirstOrDefault(r => r.Outcome == Outcome.Fail) is { } fail)
        {
            string prefix = $"{fail.Kind} {fail.Label}: ";
            return new Verdict(Outcome.Fail, prefix + fail.Detail) { FailureDetailOffset = prefix.Length };
        }

        // An expected error a run never reached is unjudged, so the run's own stop says why it can't decide (ExpectedErrors).
        if (results.FirstOrDefault(r => r.Outcome == Outcome.Inconclusive && r.Kind != StepKinds.Expected) is { } stop)
        {
            return new Verdict(Outcome.Inconclusive, stop.Detail);
        }

        int ran = results.Count(r => StepKinds.IsScenarioStep(r.Kind));
        if (ran < scenarioSteps)
        {
            return new Verdict(Outcome.Inconclusive, $"harness: only {ran} of {scenarioSteps} steps ran");
        }

        var records = results.Where(r => r.Kind == StepKinds.Record).ToList();
        if (measure)
        {
            var slices = results.Where(r => r.Kind == StepKinds.Slices).ToList();
            if (slices.Count > 0 && slices.All(r => r.Contaminated))
            {
                return new Verdict(Outcome.Inconclusive, "setup: every slice is contaminated by physical input or a focus change");
            }

            if (records.Count > 0 && records.All(r => r.Contaminated))
            {
                return new Verdict(Outcome.Inconclusive, "setup: every measurement record is contaminated by physical input or a focus change");
            }

            return records.Count == 0 ? new Verdict(Outcome.Inconclusive, "setup: no record step was evaluated")
                : new Verdict(Outcome.Measured, $"{records.Count} record{(records.Count == 1 ? "" : "s")}: {string.Join("; ", records.Select(r => $"{r.Label}: {r.Detail}"))}");
        }

        if (!results.Any(r => r.Kind == StepKinds.Check))
        {
            return new Verdict(Outcome.Inconclusive, "setup: no check step was evaluated");
        }

        return new Verdict(Outcome.Pass, $"{ran} steps passed");
    }

    /// <summary>The label of the gate result a restore that did not go through, or did not check out, reports (RunEnding.Restore).</summary>
    public const string RestoreLabel = "restore";

    /// <summary>
    /// A restore that did not complete, told as the first note, before the reason: a failure still decides the verdict, since it
    /// is the mod's evidence and no later harness stop outranks it, but the player's game is left to put back. Null when the
    /// restore went through, or when it is the verdict's own reason.
    /// </summary>
    public static string? RestoreProblem(IReadOnlyList<StepResult> results, Verdict verdict) =>
        results.FirstOrDefault(r => r.Kind == StepKinds.Gate && r.Label == RestoreLabel && r.Outcome == Outcome.Inconclusive) is { } restore
        && restore.Detail != verdict.Reason ? restore.Detail : null;

    /// <summary>How an INCONCLUSIVE reason caused by the owner's takeover starts.</summary>
    public const string OwnerPrefix = "owner:";

    /// <summary>
    /// Why a run stopped at the owner's takeover (<see cref="EventNames.OwnerTakeover"/>), from its first press on: neither the
    /// mod's fault nor the framework's, and no evidence either way, so the run can't PASS or FAIL and is run again for a verdict.
    /// <paramref name="missionTimeS"/> is null in a trace that predates it.
    /// </summary>
    public static string OwnerTookOver(double t, string takeoverKey, string button, double? missionTimeS) =>
        $"{OwnerPrefix} taken over by the player at {(missionTimeS is { } m ? $"mission time {Format.Number(m)} s (t={Format.Number(t)})" : $"t={Format.Number(t)}")}"
        + $" with {(takeoverKey.Length > 0 ? takeoverKey : button + " on the panel")}, so the steps from there did not run and the run can't PASS or FAIL;"
        + " story.md tells what the player did; run the scenario again for a verdict";

    /// <summary>
    /// The player's aircraft destroyed, or its pilot ejected, before the step that decided the verdict (the first FAIL, else
    /// the first INCONCLUSIVE, as <see cref="Decide"/> picks them) was decided, with no restart in between: the first thing to
    /// know about that step, since a shot-down player fails or refuses whatever comes after. Told first by the verdict output,
    /// the digest and the story header, as before the step began (where the result before it was decided) or during its
    /// window, since a loss during a step may be what the step was about. Null when the deciding step is no scenario step (a
    /// builtin log check) or no loss comes before its decision, so a loss after a real failure never explains it away.
    /// </summary>
    public static string? PlayerLoss(IReadOnlyList<StepResult> results, IReadOnlyList<TraceRecord> trace)
    {
        var list = results.ToList();
        int at = list.FindIndex(r => r.Outcome == Outcome.Fail);
        at = at >= 0 ? at : list.FindIndex(r => r.Outcome == Outcome.Inconclusive);
        var step = at >= 0 ? list[at] : null;
        if (step is null || !StepKinds.IsScenarioStep(step.Kind) || step.T is null)
        {
            return null;
        }

        if (Loss(trace.TakeWhile(r => r.T <= step.T)) is not { } loss)
        {
            return null;
        }

        double began = list.Take(at).LastOrDefault(r => r.T is not null)?.T ?? 0;
        return loss.T <= began
            ? $"{loss.Text}, before the step that began at t={Format.Number(began)} and did not pass"
            : $"{loss.Text}, during the step from t={Format.Number(began)} to t={Format.Number(step.T.Value)} that did not pass";
    }

    public static string? InterruptedCheck(Condition condition, string label, IEnumerable<TraceRecord> window)
    {
        if (condition.Paths.Contains(SampleFields.OwnAlive) || condition.Events.Any(e => e is EventNames.Destroyed or EventNames.Eject))
        {
            return null;
        }

        return Loss(window) is { } loss ? $"setup: {loss.Text} during check {label}" : null;
    }

    static (double T, string Text)? Loss(IEnumerable<TraceRecord> records)
    {
        TraceRecord? loss = null;
        foreach (var r in records.Where(r => r.Kind == RecordKinds.Event))
        {
            string name = r.Text(RecordFields.Name);
            loss = name is EventNames.MissionReady or EventNames.Respawned ? null : name is EventNames.Destroyed or EventNames.Eject ? loss ?? r : loss;
        }

        if (loss is null)
        {
            return null;
        }

        string what = loss.Text(RecordFields.Name) == EventNames.Destroyed ? "player aircraft destroyed" : "player ejected";
        return (loss.T, $"{what} at t={Format.Number(loss.T)}");
    }

    static readonly Regex RecordStart = new(@"^\[(Fatal|Error|Warning|Message|Info|Debug)\s*:\s*([^\]]*?)\] ?(.*)$");

    /// <summary>
    /// BepInEx's LogOutput.log as (level, source, text) records; a record's continuation lines (a stack trace) stay in its text.
    /// It is complete for every source from the first line, unlike the trace, which starts at the framework's Awake.
    /// <paramref name="recordStart"/> replaces the pattern of a record's first line: level, source, text.
    /// </summary>
    public static List<(string Level, string Source, string Text)> ParseBepInExLog(string log, Regex? recordStart = null)
    {
        var records = new List<(string Level, string Source, string Text)>();
        foreach (var line in log.Split('\n'))
        {
            var m = (recordStart ?? RecordStart).Match(line.TrimEnd('\r'));
            if (m.Success)
            {
                records.Add((m.Groups[1].Value, m.Groups[2].Value.Trim(), m.Groups[3].Value));
            }
            else if (records.Count > 0)
            {
                var last = records[^1];
                records[^1] = (last.Level, last.Source, last.Text + "\n" + line.TrimEnd('\r'));
            }
        }

        return records;
    }

    /// <summary>
    /// The GUIDs of the loaded plugins whose log source is <paramref name="name"/>. BepInEx names a plugin's log source after
    /// its name, not its GUID, so a line under a name more than one of them has carries nothing that says whose it is.
    /// </summary>
    public static List<string> Namesakes(IEnumerable<(string Source, string Guid, string[] FramePrefixes)> loaded, string name) =>
        loaded.Where(p => p.Source.Trim() == name.Trim()).Select(p => p.Guid).Distinct().Order(StringComparer.Ordinal).ToList();

    /// <summary>
    /// The built-in log check for one plugin under test: no Error or Fatal line from its log source, and no Unity exception
    /// with a stack frame in its assembly, which <paramref name="framePrefixes"/> stand for. When <paramref name="namesakes"/>
    /// holds more than one GUID the source's lines are credited to none of them: the check reads INCONCLUSIVE `setup:`,
    /// naming them, when such a line is all it found, and is labelled with its <paramref name="guid"/> to tell it apart.
    /// </summary>
    public static StepResult LogCheck(IReadOnlyList<(string Level, string Source, string Text)> log, string source, IReadOnlyList<string> framePrefixes,
        IReadOnlyList<ExpectedError>? expected = null, string guid = "", IReadOnlyList<string>? namesakes = null)
    {
        bool shared = namesakes is { Count: > 1 };
        var errors = log.Where(r => IsErrorFrom(r, source, framePrefixes, shared)).ToList();
        var bad = errors.Where(r => expected?.Any(e => e.Source == source && e.Matches(r.Text)) != true).ToList();
        string label = $"no errors from {source}{(shared ? $" ({guid})" : "")}", besides = bad.Count < errors.Count ? $" besides {errors.Count - bad.Count} expected" : "";
        var uncredited = shared ? log.Where(r => r.Level is "Error" or "Fatal" && r.Source == source && !(r.Source == "Unity Log" && HasFrameIn(r.Text, framePrefixes))).ToList() : new();
        return bad.Count > 0
            ? new StepResult(StepKinds.Builtin, label, Outcome.Fail, null,
                $"{bad.Count} error line{(bad.Count == 1 ? "" : "s")}{besides}, first: [{bad[0].Level} {bad[0].Source}] {FirstLine(bad[0].Text)}")
            : uncredited.Count > 0
            ? new StepResult(StepKinds.Builtin, label, Outcome.Inconclusive, null,
                $"setup: {uncredited.Count} error line{(uncredited.Count == 1 ? "" : "s")} under \"{source}\", the name of loaded plugins {string.Join(", ", namesakes!)}, "
                + $"so none is credited to {guid}; first: [{uncredited[0].Level} {uncredited[0].Source}] {FirstLine(uncredited[0].Text)}")
            : new StepResult(StepKinds.Builtin, label, Outcome.Pass, null, "0 lines" + besides);
    }

    /// <summary>
    /// A retractable error passes only as an ordered pair or when both lines are absent. A required error passes at its min
    /// lines, else FAIL, since a fault-injection run whose fault never logged proved nothing about the mod's handling of it. A
    /// miss is judged only when <paramref name="judged"/> (<see cref="JudgesExpectedErrors"/>); in a run that stopped or stalled
    /// before its end it reads INCONCLUSIVE, which never decides the verdict, as the step that stopped the run does. A line under
    /// a name more than one of <paramref name="namesakes"/> has is never counted, as <see cref="LogCheck"/> credits none.
    /// </summary>
    public static IEnumerable<StepResult> ExpectedErrors(IReadOnlyList<(string Level, string Source, string Text)> log, string source,
        IReadOnlyList<string> framePrefixes, IReadOnlyList<ExpectedError> expected, bool judged, IReadOnlyList<string>? namesakes = null) =>
        expected.Where(e => e.Source == source).Select(e =>
        {
            bool shared = namesakes is { Count: > 1 };
            int n = 0, retractions = 0;
            bool inOrder = false;
            foreach (var r in log)
            {
                if (IsErrorFrom(r, source, framePrefixes, shared) && e.Matches(r.Text))
                {
                    n++;
                }
                else if (e.RetractedBy is { } marker && !shared && r.Source == source && r.Level is not ("Error" or "Fatal")
                    && r.Text.Contains(marker, StringComparison.Ordinal))
                {
                    retractions++;
                    inOrder = n == 1;
                }
            }

            bool valid, missing;
            string seen;
            if (e.RetractedBy is not null)
            {
                valid = (n == 0 && retractions == 0) || (n == 1 && retractions == 1 && inOrder);
                missing = n == 1 && retractions == 0;
                seen = $"errors: {n}, retractions containing \"{e.RetractedBy}\": {retractions}; expected neither or one error then one retraction";
            }
            else
            {
                valid = n >= e.Min;
                missing = !valid;
                seen = $"{n} line{(n == 1 ? "" : "s")}, at least {e.Min} expected";
            }

            return valid ? new StepResult(StepKinds.Expected, e.Label, Outcome.Pass, null, seen)
                : judged || !missing ? new StepResult(StepKinds.Expected, e.Label, Outcome.Fail, null, seen)
                : new StepResult(StepKinds.Expected, e.Label, Outcome.Inconclusive, null, "not judged, as the run stopped, stalled or logged a framework error: " + seen);
        });

    /// <summary>
    /// Whether a missed expected error counts against the run: only when every scenario step ran and nothing was left
    /// undecided, a gate included, so the steps that provoke the fault all happened. A run stopped by a refused ready gate, a
    /// failed require, a stalled wait or a harness error is decided by that stop instead, never by a fault it never reached;
    /// a launch has no steps, so its gate is all that can stop it.
    /// </summary>
    public static bool JudgesExpectedErrors(IReadOnlyList<StepResult> results, int scenarioSteps) =>
        results.Count(r => StepKinds.IsScenarioStep(r.Kind)) >= scenarioSteps && !results.Any(r => r.Outcome == Outcome.Inconclusive);

    static bool IsErrorFrom((string Level, string Source, string Text) r, string source, IReadOnlyList<string> framePrefixes, bool shared) =>
        r.Level is "Error" or "Fatal" && ((!shared && r.Source == source) || (r.Source == "Unity Log" && HasFrameIn(r.Text, framePrefixes)));

    /// <summary>
    /// The same check on the framework itself. Its errors (Fly dropping out, a broken trace, a throw in its Update) mean
    /// the run can't be judged, so they make it INCONCLUSIVE rather than FAIL.
    /// </summary>
    public static StepResult? FrameworkErrors(IReadOnlyList<(string Level, string Source, string Text)> log, string[]? frames = null)
    {
        var check = LogCheck(log, Protocol.PluginName, frames ?? FrameworkPrefixes);
        return check.Outcome == Outcome.Pass ? null
            : check with { Label = "no errors from the framework", Outcome = Outcome.Inconclusive, Detail = "harness: the framework logged " + check.Detail };
    }

    public static readonly string[] FrameworkPrefixes = { Protocol.PluginNamespace + "." };

    /// <summary>
    /// Whether a log record with this source and text is the plugin's: logged under its log source, or a Unity exception with
    /// a stack frame in its assembly. The log check, the noise list and the story all ask this, so they agree on whose line it is.
    /// </summary>
    public static bool IsFrom(string recordSource, string text, string source, IReadOnlyList<string> framePrefixes) =>
        recordSource == source || (recordSource == "Unity Log" && HasFrameIn(text, framePrefixes));

    /// <summary>
    /// Every Error and Fatal line that neither the framework nor a plugin under test wrote: other mirrored mods and the game
    /// itself. Listed in the verdict and story, never judged (decision 9). A Unity exception is listed under the loaded
    /// plugin whose frame comes first in its stack, so NoWingmen's quit error reads as NoWingmen's. Repeats of one line
    /// collapse into a count.
    /// </summary>
    public static List<NoiseLine> Noise(IReadOnlyList<(string Level, string Source, string Text)> log,
        IReadOnlyList<(string Source, string[] FramePrefixes)> underTest, IReadOnlyList<(string Source, string[] FramePrefixes)> loaded, string[]? frameworkFrames = null)
    {
        var judged = underTest.Append<(string Source, string[] FramePrefixes)>((Protocol.PluginName, frameworkFrames ?? FrameworkPrefixes)).ToList();
        return log.Where(r => r.Level is "Error" or "Fatal" && !judged.Any(j => IsFrom(r.Source, r.Text, j.Source, j.FramePrefixes)))
            .GroupBy(r => (r.Level, Source: r.Source == "Unity Log"
                ? Frames(r.Text).Select(f => loaded.FirstOrDefault(p => OwnsFrame(f, p.FramePrefixes)).Source).FirstOrDefault(s => s is not null) ?? r.Source
                : r.Source, Text: Headline(r.Text)))
            .Select(g => new NoiseLine(g.Key.Level, g.Key.Source, g.Key.Text, g.Count()))
            .ToList();
    }

    /// <summary>
    /// What touched the run from outside the scenario (decision 7): a time-scale write by the game between
    /// <paramref name="from"/> and <paramref name="to"/> (a pause menu, a dialogue box). The scenario's own <c>time</c> steps are
    /// tagged <c>agentic</c>, and a restart's own writes fall between its accepted command and the <c>mission_ready</c> after
    /// it; neither counts, nor does the end screen's pause, the game's first write of 0 after a <c>mission_end</c> and before
    /// the next <c>mission_ready</c>. A key or mouse press (<c>human_input</c>) is not one: the input lock keeps it off the aircraft, so
    /// the story tells it and the verdict never reads it.
    /// </summary>
    public static List<string> OutsideTouches(IReadOnlyList<TraceRecord> trace, double from, double to)
    {
        var touches = new List<string>();
        bool restarting = false, endScreen = false;
        foreach (var r in trace)
        {
            string name = r.Text(RecordFields.Name);
            if (r.Kind == RecordKinds.Command && name == CommandNames.Restart)
            {
                restarting |= r.Fields.TryGetValue(RecordFields.Reply + "." + ReplyFields.Ok, out var ok) && ok is true;
            }

            if (r.Kind != RecordKinds.Event || r.T > to)
            {
                continue;
            }

            if (name == EventNames.MissionReady)
            {
                restarting = endScreen = false;
            }
            else if (name == EventNames.MissionEnd)
            {
                endScreen = true;
            }
            else if (name == EventNames.TimeScale && r.Text(RecordFields.By) == EventNames.ByGame && !restarting)
            {
                if (endScreen && r.Fields.GetValueOrDefault(RecordFields.To) is 0.0)
                {
                    endScreen = false;
                }
                else if (r.T >= from)
                {
                    touches.Add($"the game changed the time scale from {r.Text(RecordFields.From)} to {r.Text(RecordFields.To)} at t={Format.Number(r.T)} (a pause menu?)");
                }
            }
        }

        return touches;
    }

    static bool HasFrameIn(string text, IReadOnlyList<string> prefixes) => Frames(text).Any(frame => OwnsFrame(frame, prefixes));

    /// <summary>Older run.json files stored namespace and global type prefixes ending in "." or "+".</summary>
    static bool OwnsFrame((string Type, string Method) frame, IReadOnlyList<string> prefixes) =>
        prefixes.Any(p => p == frame.Type || p == frame.Method ||
            ((p.EndsWith('.') || p.EndsWith('+')) && frame.Method.StartsWith(p, StringComparison.Ordinal)));

    static IEnumerable<(string Type, string Method)> Frames(string text)
    {
        var lines = text.Split('\n');
        int header = Array.FindIndex(lines, line => line.Trim() == "Stack trace:");
        int message = Array.FindIndex(lines, line => !string.IsNullOrWhiteSpace(line));
        bool exception = message >= 0 && Regex.IsMatch(lines[message], @"^\s*[\w.+]*Exception(?:\s*:|\s*$)");
        for (int line = 0; line < lines.Length; line++)
        {
            var frame = lines[line].TrimStart();
            if (frame.StartsWith("at ", StringComparison.Ordinal)) frame = frame[3..];
            else if (line <= message || ((header < 0 || line < header) && !exception && !frame.Contains(" (at "))) continue;
            int args = frame.IndexOf('(');
            if (args < 0) continue;
            var method = frame[..args].TrimEnd();
            int colon = method.LastIndexOf(':');
            if (colon >= 0 && (colon == method.Length - 1 || method[(colon + 1)..].Any(char.IsWhiteSpace))) continue;
            method = method.Replace(':', '.');
            for (int i = method.IndexOf('['); i >= 0; i = method.IndexOf('[', i))
            {
                if (i + 1 < method.Length && method[i + 1] is ']' or ',') { i++; continue; }
                int depth = 1, end = i + 1;
                while (end < method.Length && depth > 0)
                {
                    if (method[end] == '[') depth++;
                    if (method[end] == ']') depth--;
                    end++;
                }
                method = method.Remove(i, end - i);
            }
            int dot = method.LastIndexOf('.');
            if (dot > 0) yield return (method[..dot].TrimEnd('.'), method + "()");
        }
    }

    public static string FirstLine(string text) => text.Split('\n')[0].TrimEnd('\r');

    /// <summary>The first line with any text, for a record whose message starts with a blank line (the game logs some that way).</summary>
    public static string Headline(string text) => text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "(no message)";
}
