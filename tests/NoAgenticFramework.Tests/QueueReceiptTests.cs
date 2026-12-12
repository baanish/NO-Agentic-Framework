using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

internal static class QueueReceiptTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("receipt logs both streams and restores them on error", Logging),
        ("receipt is a queue option only", Flags),
        ("receipt keeps counts, first failed reading and paths under the limit", Failure),
        ("receipt distinguishes refusals, stops and missing evidence", Stopped)
    };

    static void Logging()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        var stdout = Console.Out;
        var stderr = Console.Error;
        try
        {
            try
            {
                RunQueue.LogOutput(folder, () =>
                {
                    Console.WriteLine("progress");
                    Console.Error.WriteLine("diagnostic");
                    throw new InvalidDataException();
                });
            }
            catch (InvalidDataException) { }
            Expect(Console.Out == stdout && Console.Error == stderr, "streams still redirected");
            Expect(File.ReadAllLines(Path.Combine(folder, "output.log")).SequenceEqual(["progress", "diagnostic"]), "missing output");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    static void Flags()
    {
        Expect(CliArguments.Validate(["queue", "checks.queue", "--receipt", "--digest"]) is null, "queue refused receipt");
        Expect(CliArguments.Validate(["run", "check", "--receipt"]) is not null, "run accepted receipt");
        Expect(RunQueue.Lines("check --receipt").Single().Error is not null, "line accepted receipt");
    }

    static void Failure()
    {
        string folder = Fixture("queue/failure");
        string large = new('x', 5000);
        var steps = new[] { new StepResult(StepKinds.Check, large, Outcome.Fail, 1, "count 7 (expected 3)") };
        var (runs, _) = RunQueue.Drive([], () => large + "\nlater", () => false, () => false,
            _ => (folder, Verdict.Decide(steps, 1, [])), _ => { });
        string receipt = RunQueue.Receipt("checks", runs, large);
        Expect(receipt.Length <= 2000, "receipt too long");
        ExpectContains(receipt, "2 FAIL");
        ExpectContains(receipt, "line 1");
        ExpectContains(receipt, "count 7 (expected 3)");
        Expect(!receipt.Contains("later"), "extra failure printed");
        ExpectContains(receipt, "2 complete");
        ExpectContains(receipt, Path.Combine("checks", "summary.md"));
        ExpectContains(receipt, Path.Combine(folder, "verdict.json"));
        ExpectContains(File.ReadAllText(Path.Combine(folder, "verdict.json")), "count 9");
        string crash = RunQueue.Receipt("checks", [runs[0] with { Reason = "game crashed: " + large }], large);
        Expect(crash.Length <= 2000 && !crash.Contains("count 7"), "crash blamed on an earlier check");
        ExpectContains(crash, "game crashed");
    }

    static void Stopped()
    {
        QueueRun refused = new(1, "bad", 1, "", "INCONCLUSIVE", "invalid flag", default, 0);
        var passed = refused with { Line = 2, Folder = Fixture("queue/missing"), Verdict = "PASS" };
        var incomplete = refused with { Line = 3, Folder = Fixture("queue/incomplete") };
        var legacy = passed with { Line = 4, Folder = Fixture("queue/legacy"), Verdict = "MEASURED" };
        string receipt = RunQueue.Receipt("checks", [refused, passed, incomplete, legacy], "Stopped before line 5");
        ExpectContains(receipt, "1 PASS");
        ExpectContains(receipt, "1 refused");
        ExpectContains(receipt, "invalid flag");
        ExpectContains(receipt, "Restore: 0 complete, 1 incomplete, 2 unknown");
        ExpectContains(receipt, "Stopped before line 5");
    }
}
