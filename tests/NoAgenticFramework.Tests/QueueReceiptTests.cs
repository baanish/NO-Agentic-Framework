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
        ("receipt keeps the failed part of a long composite and a peer label", Composite),
        ("receipt uses relative paths for a long working directory", LongPaths),
        ("receipt keeps the missing value that decides a nested condition", Nested),
        ("receipt keeps a long peer label's reading after the verdict is pruned", Pruned),
        ("receipt explains a long nonnumeric mod value alongside a failed altitude check", Unreadable),
        ("receipt keeps the failed reading between a long label and trailing readings after pruning", LongCheck),
        ("receipt locates a refused attempt with an oversized path in queue state", RefusedPath),
        ("receipt distinguishes refusals, stops and missing evidence", Stopped),
        ("receipt keeps recovery evidence when a retry cannot prepare", Retry),
        ("receipt cannot verify a missing live config snapshot", MissingSnapshot)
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
        var steps = new[] { new StepResult(StepKinds.Check, "limit", Outcome.Fail, 1, "count 7 (expected 3)") };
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

    static void LongPaths()
    {
        string suffix = Path.Combine(new string('x', 190), new string('y', 160), "checks.queue");
        string folder = Path.Combine(Directory.GetCurrentDirectory(), suffix);
        string receipt = RunQueue.Receipt(folder, [], null);
        ExpectContains(receipt, Path.Combine(suffix, "summary.md"));
        string old = Path.Combine(Path.GetPathRoot(folder)!, string.Join(Path.DirectorySeparatorChar, Enumerable.Repeat(new string('z', 200), 11)));
        QueueRun prior = new(1, "old", 1, old, "FAIL", "check limit: count 9", default, 1);
        string moved = RunQueue.Receipt(folder, [prior], null);
        ExpectContains(moved, Path.Combine(suffix, "summary.md"));
        ExpectContains(moved, "verdict.json");
    }

    static void Pruned()
    {
        QueueRun prior = new(1, "peer", 1, Fixture("queue/missing"), "FAIL", "check peer: " + new string('x', 600) + ": count 9 (expected 4)", default, 1);
        ExpectContains(RunQueue.Receipt("checks", [prior], null), "count 9 (expected 4)");
    }

    static string ModFailure(string label, string bound, string fixture)
    {
        string value = new('x', 600);
        var step = ScenarioFileTests.Parse($$$"""
            {"check":{"all":[{"path":"own.alt_msl_m","gt":4000},{"path":"mods.com.example.mymod.held_s",{{{bound}}}}]},"label":"{{{label}}}"}
            """, "\"mission\":\"airborne\",").Steps.Single();
        var sample = TraceFile.Parse($$$$"""
            {"kind":"sample","t":1,"own":{"alt_msl_m":3000},"mods":{"com.example.mymod":{"held_s":"{{{{value}}}}"}}}
            """);
        var reading = step.Condition!.Read(sample, NoTrace);
        Expect(!reading.Ok, "check unexpectedly passed");
        StepResult result = new(step.Kind, step.Label, Outcome.Fail, 1, reading.Detail + " at t=1");
        var (runs, _) = RunQueue.Drive([], () => "check", () => false, () => false,
            _ => (Fixture(fixture), Verdict.Decide([result], 1, [])), _ => { });
        return RunQueue.Receipt("checks", RunQueue.ParseState(RunQueue.StateJson("check.queue", runs), "check.queue"), null);
    }

    static void Unreadable()
    {
        string receipt = ModFailure("altitude", "\"gt\":1", "queue/unreadable");
        ExpectContains(receipt, "is not a number");
        ExpectContains(receipt, "own.alt_msl_m 3,000");
    }

    static void LongCheck()
    {
        string receipt = ModFailure("peer: " + new string('y', 600), $"\"eq\":\"{new string('x', 600)}\"", "queue/missing");
        ExpectContains(receipt, "own.alt_msl_m 3,000");
    }

    static void RefusedPath()
    {
        string folder = Path.Combine(new string('x', 220), new string('y', 220), ".agentic", "runs", "refused");
        QueueRun refused = new(1, "bad", 1, "", "INCONCLUSIVE", "launch refused", default, 0) { RefusedFolder = folder };
        Expect(!RunQueue.Summary("checks", [refused], null).Contains(folder), "summary already lists the refused folder");
        ExpectContains(RunQueue.Receipt("checks", [refused], null), "verdict.json: see line 1 in queue.json");
    }

    static void Nested()
    {
        var wrong = new FieldCondition { Path = "name", Op = Comparator.Eq, Value = "ok" };
        var missing = new FieldCondition { Path = "height", Op = Comparator.Eq, Value = 3d };
        var nested = new NotCondition(new AllCondition([wrong, new AnyCondition([wrong, missing])]));
        var reading = nested.Read(Record("sample", 1, ("name", new string('x', 600))), NoTrace);
        Expect(!reading.Ok && double.IsNegativeInfinity(reading.Margin), "missing value did not decide the condition");
        QueueRun prior = new(1, "nested", 1, Fixture("queue/missing"), "FAIL", "check nested: " + reading.Detail, default, 1);
        ExpectContains(RunQueue.Receipt("checks", [prior], null), "height missing");
    }

    static void Composite()
    {
        string folder = Fixture("queue/failure");
        var step = System.Text.Json.JsonSerializer.Deserialize<RunSummary>(File.ReadAllText(Path.Combine(folder, "verdict.json")), Runs.Json)!.Steps.Last();
        var reason = Verdict.Decide([step], 1, []).Reason;
        QueueRun first = new(1, "group", 1, folder, "FAIL", reason, default, 1);
        ExpectContains(RunQueue.Receipt("checks", [first], null), "count 9");
        string large = new('x', 600);
        var all = new AllCondition([new FieldCondition { Path = "name", Op = Comparator.Eq, Value = large },
            new FieldCondition { Path = "count", Op = Comparator.Eq, Value = 3d }]);
        var reading = all.Read(Record("sample", 1, ("name", large), ("count", 7d)), NoTrace);
        var composite = step with { Label = "both", Detail = reading.Detail };
        ExpectContains(RunQueue.Receipt("checks", [first with { Reason = Verdict.Decide([composite], 1, []).Reason }], null), "count 7");
    }

    static void Stopped()
    {
        QueueRun refused = new(1, "bad", 1, "", "INCONCLUSIVE", "invalid flag", default, 0);
        var passed = refused with { Line = 2, Folder = Fixture("queue/missing"), Verdict = "PASS" };
        List<QueueRun> saved = [];
        RunQueue.Drive([refused], () => "attempt\nbad", () => saved.Count > 0, () => false,
            _ => ("", new Verdict(Outcome.Inconclusive, "launch refused")), rows => saved = rows,
            prepared: () => Fixture("queue/incomplete"));
        var legacy = passed with { Line = 4, Folder = Fixture("queue/legacy"), Verdict = "MEASURED" };
        string receipt = RunQueue.Receipt("checks", [.. saved, passed, legacy], "Stopped before line 5");
        ExpectContains(receipt, "1 PASS");
        ExpectContains(receipt, "2 refused");
        ExpectContains(receipt, "launch refused");
        ExpectContains(receipt, "Restore: 0 complete, 1 incomplete, 2 unknown");
        ExpectContains(receipt, "Stopped before line 5");
    }

    static void MissingSnapshot()
    {
        QueueRun live = new(1, "live", 1, Fixture("queue/live"), "PASS", "ok", default, 1);
        ExpectContains(RunQueue.Receipt("checks", [live], null), "Restore: 0 complete, 0 incomplete, 1 unknown");
    }

    static void Retry()
    {
        QueueRun old = new(1, "attempt", 1, "", "INCONCLUSIVE", "launch refused", default, 0)
            { RefusedFolder = Fixture("queue/incomplete") };
        var (runs, _) = RunQueue.Drive([old], () => "attempt", () => false, () => false,
            _ => ("", new Verdict(Outcome.Inconclusive, "recovery failed")), _ => { });
        ExpectContains(RunQueue.Receipt("checks", runs, null), "1 incomplete");
        var saved = new List<QueueRun>();
        RunQueue.Drive([old], () => "attempt", () => false, () => false,
            _ => ("", new Verdict(Outcome.Inconclusive, "recovery failed")), rows => saved = rows, rerun: true);
        ExpectContains(RunQueue.Receipt("checks", saved, null), "1 incomplete");
        var launched = old with { Folder = old.RefusedFolder!, RefusedFolder = null };
        var (failed, _) = RunQueue.Drive([old, launched], () => "new", () => false, () => false,
            _ => ("runs/new", new Verdict(Outcome.Fail, "failed")), rows => saved = rows, stopOnFailure: true, rerun: true);
        Expect(RunQueue.ExitCode(failed, false) == 1, "a removed refusal cannot change the new failure's exit code");
        string queue = "new";
        var (appended, _) = RunQueue.Drive([old], () => queue, () => false, () => false,
            _ => { queue += "\nattempt"; return ("runs/new", new Verdict(Outcome.Fail, "failed")); }, _ => { }, stopOnFailure: true, rerun: true);
        Expect(RunQueue.ExitCode(appended, false) == 2, "a refusal added back during a failed run counts at the stop");
        int reads = 0;
        var (_, unreadable) = RunQueue.Drive([old], () => ++reads == 1 ? "new" : throw new IOException(), () => false, () => false,
            _ => ("runs/new", new Verdict(Outcome.Fail, "failed")), _ => { }, stopOnFailure: true, rerun: true);
        ExpectContains(unreadable ?? "", "could not reread the queue");
        Expect(RunQueue.IncompleteRestores([], ["unavailable"]).SequenceEqual(["unavailable"]), "an unreadable restore stays tracked");
        RunQueue.Drive([launched], () => "new", () => false, () => false,
            _ => throw new Exception("busy"), rows => saved = rows, () => "busy", rerun: true);
        var state = RunQueue.StateJson("check.queue", saved, RunQueue.IncompleteRestores([launched], []));
        var resumed = RunQueue.ParseState(state, "check.queue", out var incomplete);
        ExpectContains(RunQueue.Receipt("checks", resumed, "busy", incomplete: incomplete), "1 incomplete");
        var previous = new[] { old with { Text = "pending" }, old with { Text = "removed" } };
        var pending = RunQueue.Receipt("checks", [.. runs, .. previous], "PC busy", previous, () => "attempt\npending");
        ExpectContains(pending, "2 refused");
        string removed = RunQueue.Receipt("checks", [old], "PC busy", [old], () => "other");
        ExpectContains(removed, "0 refused");
        ExpectContains(removed, "1 incomplete");
        string during = RunQueue.Receipt("checks", [old], null, [], () => "other");
        ExpectContains(during, "1 refused");
        ExpectContains(during, "launch refused");
        var prior = new[] { old, old with { Text = "removed" } };
        var (stopped, _) = RunQueue.Drive(prior, () => "attempt", () => false, () => false,
            _ => ("", new Verdict(Outcome.Inconclusive, "retry refused")), _ => { }, stopOnFailure: true);
        ExpectContains(RunQueue.Receipt("checks", stopped, null, prior, () => "attempt"), "1 refused");
        ExpectContains(RunQueue.Receipt("checks", stopped, null, prior, () => throw new IOException(), "attempt"), "1 refused");
    }
}
