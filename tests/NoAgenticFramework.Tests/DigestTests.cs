using System.Text.Json;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The digest of a recorded run and of a summary as a run writes it, and the verdict block every run prints.</summary>
internal static class DigestTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("a recorded failing run's digest tells each step that did not pass as story.md does, the noise as one count, and the folder", FailingRun),
        ("a summary a run writes reads back whole: verdict line, notes, steps never run; the verdict block lists the files instead of the steps", RoundTrip),
        ("the digest stops at its line cap and points at verdict.json for the rest", Capped),
    };

    /// <summary>A verdict.json as a run wrote it before the verdict line and notes existed; no-agentic digest exits with its exit code.</summary>
    static void FailingRun()
    {
        string folder = Fixture(Path.Combine("runs", "20261002-023700-demo_full_engagement"));
        var run = Digest.Read(folder)!;
        Expect(run.ExitCode == 1, "the run's own exit code, read back from its file");
        ExpectText(string.Join("\n", Digest.Lines(run, folder)), string.Join("\n",
            "FAIL 20261002-023700-demo_full_engagement",
            "  check the game warns of S1's radar missile: no event warning_on type=SAM_Radar1 since t=25.91 at t=88.35",
            "t=88.35 FAIL check   the game warns of S1's radar missile: no event warning_on type=SAM_Radar1 since t=25.91 at t=88.35",
            "              state: fly.mode off",
            "t=88.45 INCONCLUSIVE act     eject=true: setup: act refused: no player aircraft: wait for ready, or restart after an eject or a crash",
            "  other-mod noise, not judged: 7 error lines from NOTT, Unity Log, NOBlackBox, NoWingmen",
            folder));
    }

    static readonly RunSummary Failed = new()
    {
        Verdict = "FAIL", Reason = "check arrow: off by 40 at t=9", ExitCode = 1,
        Headline = "FAIL arrow  31.2 s  clean  focused 0 s  game build 24724372 (cb745d6c44f1)  NO Missile Indicators",
        Notes = new[] { "player aircraft destroyed at t=8.5, during the step from t=1.3 to t=9 that did not pass" },
        Steps = new[]
        {
            new StepResult(StepKinds.Gate, "ready", Outcome.Pass, 1.3, "_agentic airborne, Fighter1"),
            new StepResult(StepKinds.Check, "arrow", Outcome.Fail, 9, "off by 40 at t=9", "ui.Arrow.count 1"),
            new StepResult(StepKinds.Builtin, "no errors from NO Missile Indicators", Outcome.Pass, null, "0 lines"),
        },
        NotRun = new[] { "check   gone after the hit" },
        Noise = new[] { new NoiseLine("Error", "NoWingmen", "NullReferenceException", 2) },
        Speed = new SpeedReport(1, "--realtime", 10, new List<SpeedSwitch>(), new PlayedSpeed(0.612, 1, 31, "Slow: below 0.9x of what was asked.")),
    };

    static void RoundTrip()
    {
        string folder = Directory.CreateTempSubdirectory("no-agentic-digest-").FullName;
        try
        {
            Expect(Digest.Read(folder) is null, "a folder with no verdict.json has no digest");
            File.WriteAllText(Path.Combine(folder, Runs.Verdict), JsonSerializer.Serialize(Failed, Runs.Json));
            var read = Digest.Read(folder)!;
            ExpectText(string.Join("\n", Digest.Lines(read, folder)), string.Join("\n",
                Failed.Headline,
                "  player aircraft destroyed at t=8.5, during the step from t=1.3 to t=9 that did not pass",
                "  check arrow: off by 40 at t=9",
                "  Speed: 1x (--realtime). Played at 0.61x of 1x asked, over 31 s of running mission. Slow: below 0.9x of what was asked.",
                "t=9     FAIL check   arrow: off by 40 at t=9",
                "              state: ui.Arrow.count 1",
                "end     NOT RUN check   gone after the hit",
                "  other-mod noise, not judged: 2 error lines from NoWingmen",
                folder));
            ExpectText(string.Join("\n", Digest.VerdictBlock(read, folder, new[] { "story.md", "verdict.json" })), string.Join("\n",
                Failed.Headline,
                "  player aircraft destroyed at t=8.5, during the step from t=1.3 to t=9 that did not pass",
                "  check arrow: off by 40 at t=9",
                "  Speed: 1x (--realtime). Played at 0.61x of 1x asked, over 31 s of running mission. Slow: below 0.9x of what was asked.",
                "  other-mod noise, not judged: 2 error lines from NoWingmen",
                $"{folder}  story.md verdict.json"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    static void Capped()
    {
        var many = Failed with { Steps = Enumerable.Range(0, 40).Select(i => new StepResult(StepKinds.Check, $"c{i}", Outcome.Fail, i, "no")).ToList() };
        var lines = Digest.Lines(many, "F");
        Expect(lines.Count(l => l.Contains(" FAIL check", StringComparison.Ordinal)) == Digest.MaxStepLines, "capped at the line limit");
        ExpectContains(string.Join("\n", lines), $"\n... 11 more lines: every step is in {Runs.Verdict}\n");
    }
}
