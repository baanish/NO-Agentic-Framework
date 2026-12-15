using System.Text.Json;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>How the runner reads trace.jsonl.</summary>
internal static class TraceFileTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("missing distinguishes omitted mod keys from arrays, objects and nulls", MissingModKeys),
        ("a sample's mods_unchanged reads as the block last written for each mod, so a deduplicated trace reads as the full one, compressed too", UnchangedModsCarryForward),
        ("a finished run's trace.jsonl.gz reads as the plain trace it was compressed from, for a sweep's past run too", Compressed),
        ("a judged run's traces are compressed, and a run with a harness: reason keeps its plain trace", CompressTraces),
        ("trace prints the lines of a kind that contain the text, from a peer's compressed or plain trace", Search),
        ("trace leaves out a last record the game has not finished writing", Unfinished),
    };

    static void MissingModKeys()
    {
        var sample = TraceFile.Parse("""{"mods":{"example":{"targets":[{"id":1}],"state":{"value":null},"empty":{}},"example.feature":{}}}""");
        bool Missing(string key) => new MissingCondition("mods.example." + key).Read(sample, new ConditionScope([], 0)).Ok;
        foreach (string key in new[] { "targets", "state", "state.value", "empty" })
        {
            Expect(!Missing(key), $"{key} is present");
        }

        Expect(Missing("state.other"), "an omitted child is missing");
        Expect(Missing("feature"), "another plugin's GUID is not a key in example");
    }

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

    /// <summary>
    /// agentic_state.full.trace.jsonl is a recorded run of the fixture mod with its block in every sample;
    /// agentic_state.unchanged.trace.jsonl is the same lines with each block that matches the one last written moved to mods_unchanged,
    /// and agentic_state_gz holds them as a finished run's trace.jsonl.gz.
    /// </summary>
    static void UnchangedModsCarryForward()
    {
        var unchangedLines = File.ReadLines(Fixture("agentic_state.unchanged.trace.jsonl")).Count(l => l.Contains("\"" + SampleFields.ModsUnchanged + "\""));
        var modsLines = File.ReadLines(Fixture("agentic_state.unchanged.trace.jsonl")).Count(l => l.Contains("\"" + SampleFields.Mods + "\":{\""));
        Expect(unchangedLines > 1 && modsLines > 1, $"the deduplicated fixture leaves some blocks out and writes others: {unchangedLines} unchanged, {modsLines} written");
        var full = LoadTrace("agentic_state.full.trace.jsonl");
        Expect(full.Count(r => r.Fields.ContainsKey("mods.com.baanish.nuclearoption.agenticfixture.held_s")) > 10, "the full trace's samples carry the mod's hold time");
        foreach (var name in new[] { "agentic_state.unchanged.trace.jsonl", Path.Combine("agentic_state_gz", Protocol.TraceFileName) })
        {
            var deduplicated = LoadTrace(name);
            Expect(full.Count == deduplicated.Count, $"{full.Count} records read from the full trace, {deduplicated.Count} from {name}");
            for (int i = 0; i < full.Count; i++)
            {
                string expected = Canonical(full[i]), actual = Canonical(deduplicated[i]);
                Expect(expected == actual, $"record {i} at t={full[i].T} reads differently from {name}:\nfull: {expected}\ndeduplicated: {actual}");
            }
        }
    }

    static string Canonical(TraceRecord r) => JsonSerializer.Serialize(new
    {
        r.Kind,
        r.T,
        Fields = new SortedDictionary<string, object>(r.Fields.ToDictionary(f => f.Key, f => f.Value)),
        Lists = new SortedDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>>(r.Lists.ToDictionary(l => l.Key, l => l.Value)),
    });
}
