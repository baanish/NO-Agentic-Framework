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
        ("a finished run's trace.jsonl.gz reads as the plain trace it was compressed from", Compressed),
        ("a judged run's traces are compressed, and a run with a harness: reason keeps its plain trace", CompressTraces),
        ("trace prints the lines of a kind that contain the text, from a peer's compressed or plain trace", Search),
        ("a trace with 100 missiles in every sample is kept in less memory than its own size, and every missile still reads", ManyMissiles),
        ("a trace read as the game writes it, in pieces that cut its lines, reads as the whole one", ReadInPieces),
        ("a line longer than several read buffers reads whole, and so does the record after it", LongLine),
        ("a contacts list in a mod's own list item keeps its paths by name", NestedKeyedList),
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
        string gz = Fixture("agentic_state_gz");
        Expect(!File.Exists(Path.Combine(gz, Protocol.TraceFileName)), "the fixture holds only the compressed trace");
        var records = LoadTrace(Path.Combine("agentic_state_gz", Protocol.TraceFileName));
        Expect(records.Count == 40, $"every line of the compressed trace, got {records.Count}");
        ExpectText(Shape(records), Shape(LoadTrace("agentic_state.unchanged.trace.jsonl")));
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

    /// <summary>
    /// many_missiles_gz is one recorded sample, cut to the first 100 of the player's bombs in flight, written 400 times 0.1 s
    /// apart: 6.7 MB, with bomb 1's speed set to climb from 200 to 450 m/s and back.
    /// </summary>
    static void ManyMissiles()
    {
        long before = GC.GetTotalMemory(forceFullCollection: true);
        var records = LoadTrace(Path.Combine("many_missiles_gz", Protocol.TraceFileName));
        long kept = GC.GetTotalMemory(forceFullCollection: true) - before;
        Expect(records.Count == 401, $"the header and 400 samples, got {records.Count}");
        Expect(kept < 6_670_462, $"the records take {kept / 1e6:0.0} MB for a 6.7 MB trace");

        var last = records[^1];
        Expect(last.Text("own.missiles.count") == "100" && last.Text("own.missiles.100.type") == "bomb_glide1", "the count, and a missile by its key");
        Expect(last.Lists["own.missiles"].Count == 100 && last.Lists["own.missiles"][99]["name"] is "100", "the missiles as a list");
        Expect(last.Fields.Count(f => f.Key.StartsWith("own.missiles.", StringComparison.Ordinal)) == 801, "every path of every missile, and the count");
        var first = last.Lists["own.missiles"][0];
        GC.Collect();
        Expect(ReferenceEquals(first, last.Lists["own.missiles"][0]), "a list read twice in a row gives the same items, which ui_on_edge compares");
        Expect(!last.Fields.ContainsKey("own.missiles.101.mach") && !last.Fields.ContainsKey("own.missilesx"), "no path the sample lacks");
        var (speed, from) = new MaxCondition { Path = "own.missiles.1.speed_mps" }.Value(last, new ConditionScope(records, 1));
        Expect(speed == 450, $"the highest speed over the whole window, got {speed}");
        ExpectContains(from, "the highest of 400 records");
    }

    static void ReadInPieces()
    {
        string folder = Directory.CreateTempSubdirectory("no-agentic-trace-").FullName;
        try
        {
            string whole = Fixture("agentic_state.unchanged.trace.jsonl"), path = Path.Combine(folder, Protocol.TraceFileName);
            var trace = new TraceFile(path);
            foreach (var piece in File.ReadAllBytes(whole).Chunk(1000))
            {
                using (var file = new FileStream(path, FileMode.Append))
                {
                    file.Write(piece);
                }

                trace.ReadNew();
            }

            ExpectText(string.Join("\n", trace.Records.Select(Canonical)), string.Join("\n", LoadTrace("agentic_state.unchanged.trace.jsonl").Select(Canonical)));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    static void LongLine()
    {
        string folder = Directory.CreateTempSubdirectory("no-agentic-trace-").FullName;
        try
        {
            string path = Path.Combine(folder, Protocol.TraceFileName);
            File.WriteAllLines(path, ["""{"k":"e","t":1}""", $$"""{"k":"l","t":2,"text":"{{new string('x', 300_000)}}"}""", """{"k":"e","t":3}"""]);
            var trace = new TraceFile(path);
            trace.ReadNew();
            ExpectText(Shape(trace.Records), "e@1 l@2 e@3");
            Expect(trace.Records[1].Text("text").Length == 300_000, "the whole text");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    static void NestedKeyedList()
    {
        var sample = TraceFile.Parse("""{"mods":{"example":{"pilots":[{"name":"p","contacts":[{"name":"T1","range_m":5}]}]}}}""");
        Expect(sample.Lists["mods.example.pilots"][0].GetValueOrDefault("contacts.T1.range_m") is 5.0, "the contact's range by its name");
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
