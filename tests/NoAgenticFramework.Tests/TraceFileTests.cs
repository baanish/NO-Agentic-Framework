using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

internal static class TraceFileTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("a finished run's trace.jsonl.gz reads as the plain trace it was compressed from, for a sweep's past run too", Compressed),
        ("a judged run's traces are compressed, and a run with a harness: reason keeps its plain trace", CompressTraces),
        ("trace prints the lines of a kind that contain the text, from a peer's compressed or plain trace", Search),
        ("trace leaves out a last record the game has not finished writing", Unfinished),
    };

    static string Shape(IReadOnlyList<TraceRecord> records) => string.Join(" ", records.Select(r => FormattableString.Invariant($"{r.Kind}@{r.T}")));

    static void Compressed()
    {
        string plain = Fixture(Path.Combine("sweep", "20261130-111701-baseline")), gz = Fixture(Path.Combine("sweep", "20261130-111701-baseline-gz"));
        Expect(!File.Exists(Path.Combine(gz, Protocol.TraceFileName)), "the fixture holds only the compressed trace");
        var records = LoadTrace(Path.Combine("sweep", "20261130-111701-baseline-gz", Protocol.TraceFileName));
        Expect(records.Count == 9, $"every line of the compressed trace, got {records.Count}");
        ExpectText(Shape(records), Shape(LoadTrace(Path.Combine("sweep", "20261130-111701-baseline", Protocol.TraceFileName))));
        string Windows(string folder) => string.Join(" ", Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, folder, new Verdict(Outcome.Measured, ""), Path.Combine(plain, "presentmon.csv"))
            .Windows.Select(w => FormattableString.Invariant($"{w.Label}:{w.Frames}@{w.StartRt}-{w.EndRt}")));
        ExpectText(Windows(gz), "w1:1429@16.297-36.431 w2:1187@39.982-60.097 w3:1172@63.465-83.614");
        Expect(RunEnding.Files(gz, verdict: false).Contains(Protocol.TraceFileName + TraceFile.GzSuffix), "story.md lists the compressed trace");
    }

    static void CompressTraces()
    {
        string folder = Directory.CreateTempSubdirectory("no-agentic-trace-").FullName;
        try
        {
            string trace = Path.Combine(folder, Protocol.TraceFileName);
            File.Copy(Fixture("smoke.trace.jsonl"), trace);
            var restoreFailed = new StepResult(StepKinds.Gate, Verdict.RestoreLabel, Outcome.Inconclusive, null, "harness: restore failed, the next no-agentic call retries it: denied");
            RunEnding.CompressTraces([folder], [restoreFailed], "check x: no");
            RunEnding.CompressTraces([folder], [], "harness: only 2 of 3 steps ran");
            Expect(File.Exists(trace) && !File.Exists(trace + TraceFile.GzSuffix), "a failed restore or a harness: verdict keeps the plain trace");

            RunEnding.CompressTraces([folder], [new StepResult(StepKinds.Check, "x", Outcome.Fail, null, "no")], "check x: no");
            Expect(!File.Exists(trace) && File.Exists(trace + TraceFile.GzSuffix) && Directory.GetFiles(folder).Length == 1, "a judged run leaves only trace.jsonl.gz");
            var compressed = new TraceFile(trace);
            compressed.ReadNew();
            ExpectText(Shape(compressed.Records), Shape(LoadTrace("smoke.trace.jsonl")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    static void Search()
    {
        string group = Fixture("group_gz");
        int Count(string? peer, string? grep, string? kind) => TraceFile.Search(group, peer, grep, kind).Lines!.Count();
        Expect(Count("client", null, null) == 17, "a peer's compressed trace, every line");
        Expect(Count("client", "hold", null) == 7, "lines holding the text");
        Expect(Count("client", null, RecordKinds.Command) == 3, "records of the kind");
        Expect(Count("client", "hold", RecordKinds.Command) == 1 && Count("client", "hold", RecordKinds.Sample) == 6, "both filters at once");
        ExpectText(TraceFile.Search(group, "host", "peer", null).Lines!.Single(), File.ReadAllLines(Fixture(Path.Combine("long_run", Protocol.TraceFileName)))[1]);
        ExpectContains(TraceFile.Search(group, null, null, null).Error!, "pass --peer with one of: client, host");
        ExpectContains(TraceFile.Search(group, "nobody", null, null).Error!, "nobody has no trace.jsonl or trace.jsonl.gz");
        ExpectContains(TraceFile.Search(group, "client", null, "sample").Error!, "unknown record kind 'sample'; valid kinds: h, s, e, c, l, truth");
    }

    static void Unfinished()
    {
        var lines = TraceFile.Search(Fixture("trace_unfinished"), null, null, null).Lines!.ToList();
        Expect(lines.Count == 3 && lines.All(l => l.EndsWith('}')), $"the three whole lines and not the fragment, got {lines.Count}");
    }
}
