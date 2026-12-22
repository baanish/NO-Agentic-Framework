using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// A finished run as verdict.json keeps it: the verdict and its reason, the verdict line the run printed, the notes a reader
/// needs before the reason (<see cref="Verdict.PlayerLoss"/>), every step result, what each record step read, the scenario
/// steps the run stopped before, other mods' noise, and the sim speed it asked for and played at with every switch (<see cref="SpeedReport"/>).
/// </summary>
public sealed record RunSummary
{
    public string Verdict { get; init; } = "";
    public string Reason { get; init; } = "";
    public int ExitCode { get; init; }
    public string Headline { get; init; } = "";
    public IReadOnlyList<string> Notes { get; init; } = new List<string>();
    public IReadOnlyList<StepResult> Steps { get; init; } = new List<StepResult>();
    public IReadOnlyList<RecordedValue> Records { get; init; } = new List<RecordedValue>();
    public IReadOnlyList<string> NotRun { get; init; } = new List<string>();
    public IReadOnlyList<NoiseLine> Noise { get; init; } = new List<NoiseLine>();
    public SpeedReport? Speed { get; init; }
    public IReadOnlyList<string> Artifacts { get; init; } = new List<string>();
}

/// <summary>
/// What a run prints at its end. Every run prints the verdict block: the verdict line, the notes, the reason, the speed, the noise as one
/// count line, and the run folder with its files. <c>--digest</c> and <c>no-agentic digest &lt;run folder&gt;</c> print the
/// digest instead, the cheap read for an agent: the same block with every step that did not pass told as story.md tells
/// it (the values that decided it, then the state), each step never run, and the folder alone. A few lines for a pass, about
/// 1 to 2k tokens for a failure.
/// </summary>
public static class Digest
{
    /// <summary>
    /// Lines of step results the digest tells before it points at verdict.json for the rest, so a run with many failures stays
    /// near 2k tokens; verdict.json keeps every step, where story.md's 400-line cap may have dropped some.
    /// </summary>
    public const int MaxStepLines = 30;

    public static List<string> VerdictBlock(RunSummary run, string folder, IEnumerable<string> files) =>
        Head(run).Concat(NoiseLine(run)).Append($"{folder}  {string.Join(" ", files)}").ToList();

    public static List<string> Lines(RunSummary run, string folder)
    {
        var told = run.Steps.Where(s => s.Outcome != Outcome.Pass || s.Contaminated || s.Detail.Contains("contaminated", StringComparison.Ordinal)).SelectMany(Story.ResultLines)
            .Concat(run.NotRun.Select(Story.NotRunLine)).ToList();
        var lines = Head(run).ToList();
        lines.AddRange(told.Take(MaxStepLines));
        if (told.Count > MaxStepLines)
        {
            lines.Add($"... {told.Count - MaxStepLines} more lines: every step is in {Runs.Verdict}");
        }

        return lines.Concat(NoiseLine(run)).Append(folder).ToList();
    }

    /// <summary>
    /// A run folder's summary from its verdict.json; null when it has none (a launch session's folder, or a run still going).
    /// A verdict.json written before 6b has no verdict line, notes or steps never run, and reads with those empty.
    /// </summary>
    public static RunSummary? Read(string folder)
    {
        string file = Path.Combine(folder, Runs.Verdict);
        if (!File.Exists(file))
        {
            return null;
        }

        var run = JsonSerializer.Deserialize<RunSummary>(File.ReadAllText(file), Runs.Json)!;
        return run.Headline.Length > 0 ? run : run with { Headline = $"{run.Verdict} {Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))}" };
    }

    static IEnumerable<string> Head(RunSummary run) => run.Notes.Prepend(run.Headline).Select((l, i) => i == 0 ? l : "  " + l).Append("  " + run.Reason)
        .Concat(SpeedPlan.DigestLine(run.Speed) is { } speed ? ["  " + speed] : Array.Empty<string>())
        .Concat(run.Artifacts.Select(l => "  " + l));

    static IEnumerable<string> NoiseLine(RunSummary run) => run.Noise.Count == 0 ? Array.Empty<string>()
        : new[] { $"  other-mod noise, not judged: {run.Noise.Sum(n => n.Count)} error lines from {string.Join(", ", run.Noise.Select(n => n.Source).Distinct())}" };
}
