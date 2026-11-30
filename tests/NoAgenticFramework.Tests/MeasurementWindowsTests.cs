using System.Text.Json;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

// tests/Verify-MeasurementMutations.ps1 reruns these assertions with their guarded production rules broken.
internal static class MeasurementWindowsTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("measurement touches use trace positions even when sim time is paused", Touches),
        ("frame windows exclude input before their perf reset and retain press and focus times", Frames),
        ("measurement comparisons drop contaminated slices while checks retain the same values", Comparison),
        ("every contaminated slice makes a measurement inconclusive but cannot override a failed check", VerdictPolicy),
        ("contaminated perf results and records survive JSON and appear in digest and story", Output),
    };

    static TraceRecord Event(string name, double t) => Record(RecordKinds.Event, t, (RecordFields.Name, name));
    static TraceRecord Perf(double t) => Record(RecordKinds.Command, t, (RecordFields.Name, CommandNames.Perf));
    static TraceRecord Slice(double t, string side, double value) => Record(RecordKinds.Event, t,
        (RecordFields.Name, EventNames.Frames), (RecordFields.Label, side), (EventFields.MeanMs, value));

    static void Touches()
    {
        var trace = new[] { Event(EventNames.HumanInput, 1), Event(EventNames.FocusChanged, 1), Event(EventNames.HumanInput, 1) };
        var touches = MeasurementWindows.Touches(trace, 1, 2);
        Expect(touches.Count == 1 && touches[0] == new MeasurementTouch(EventNames.FocusChanged, 1), "only the event inside the positional window counts");
    }

    static void Frames()
    {
        var frames = Slice(4, "on", 9);
        var trace = new[] { Event(EventNames.HumanInput, 0), Perf(1), Event(EventNames.HumanInput, 2), Event(EventNames.FocusChanged, 3), frames,
            Perf(4), Event(EventNames.HumanInput, 5) };
        var measured = MeasurementWindows.Frames(trace, frames);
        Expect(measured.Contaminated && measured.Touches.Select(t => t.T).SequenceEqual(new[] { 2.0, 3.0 }), "perf reset and frames bound the affected times");
    }

    static void Comparison()
    {
        var trace = new[] { Perf(0), Event(EventNames.HumanInput, 1), Slice(2, "on", 100), Perf(2), Slice(3, "off", 3), Perf(3), Slice(4, "on", 5) };
        var value = new OnMinusOffCondition { Field = EventFields.MeanMs, Bound = new FieldCondition { Op = Comparator.Gt, Value = 10.0 } };
        var sample = Record(RecordKinds.Sample, 5);
        var clean = value.Value(sample, new ConditionScope(trace, 0) { ExcludeContaminated = true });
        Expect(clean.Value == 2 && clean.From.Contains("dropped 1 contaminated slices")
            && value.Read(sample, new ConditionScope(trace, 0)).Ok, "record drops the 100 ms slice, check still reads it");
    }

    static void VerdictPolicy()
    {
        var dirty = new StepResult(StepKinds.Slices, "cost", Outcome.Pass, 3, "slices") { Contaminated = true };
        var record = new StepResult(StepKinds.Record, "cost", Outcome.Measured, 4, "none") { Contaminated = true };
        var failed = new StepResult(StepKinds.Check, "health", Outcome.Fail, 5, "dead");
        Expect(Verdict.Decide(new[] { dirty, record }, 2, Array.Empty<string>(), true).Reason.StartsWith("setup: every slice is contaminated")
            && Verdict.Decide(new[] { record }, 1, Array.Empty<string>(), true).Outcome == Outcome.Inconclusive
            && Verdict.Decide(new[] { dirty, record, failed }, 3, Array.Empty<string>(), true).Outcome == Outcome.Fail,
            "measurement setup cannot hide check failure");
    }

    static void Output()
    {
        var touches = new[] { new MeasurementTouch(EventNames.HumanInput, 2) };
        var step = new StepResult(CommandNames.Perf, "cost", Outcome.Pass, 3, "sent" + MeasurementWindows.Detail(touches)) { Contaminated = true };
        var run = new RunSummary { Headline = "MEASURED cost", Steps = new[] { step }, Records = new[] { new RecordedValue("cost", "frames", 3, 4.0) { Touches = touches } } };
        var json = JsonSerializer.Serialize(run, Runs.Json);
        var read = JsonSerializer.Deserialize<RunSummary>(json, Runs.Json)!;
        string digest = string.Join("\n", Digest.Lines(read, "run"));
        string story = Story.Build(new StoryRun(), new Verdict(Outcome.Measured, "cost"), read.Steps, Array.Empty<TraceRecord>());
        Expect(read.Records[0].Contaminated && json.Contains("\"contaminated\": true") && digest.Contains("contaminated: human_input at t=2")
            && story.Contains("contaminated: human_input at t=2"), "JSON, digest and story must retain the marker and press time");
    }
}
