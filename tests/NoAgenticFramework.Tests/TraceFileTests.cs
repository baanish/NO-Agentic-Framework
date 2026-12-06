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
        ("a sample's mods_unchanged reads as the block last written for each mod, so a deduplicated trace reads as the full one", UnchangedModsCarryForward),
    };

    /// <summary>
    /// agentic_state.full.trace.jsonl is a recorded run of the fixture mod with its block in every sample;
    /// agentic_state.unchanged.trace.jsonl is the same lines with each block that matches the one last written moved to mods_unchanged.
    /// </summary>
    static void UnchangedModsCarryForward()
    {
        var full = LoadTrace("agentic_state.full.trace.jsonl");
        var deduplicated = LoadTrace("agentic_state.unchanged.trace.jsonl");
        var unchangedLines = File.ReadLines(Fixture("agentic_state.unchanged.trace.jsonl")).Count(l => l.Contains("\"" + SampleFields.ModsUnchanged + "\""));
        var modsLines = File.ReadLines(Fixture("agentic_state.unchanged.trace.jsonl")).Count(l => l.Contains("\"" + SampleFields.Mods + "\":{\""));
        Expect(unchangedLines > 1 && modsLines > 1, $"the deduplicated fixture leaves some blocks out and writes others: {unchangedLines} unchanged, {modsLines} written");
        Expect(full.Count == deduplicated.Count, $"{full.Count} records read from the full trace, {deduplicated.Count} from the deduplicated one");
        for (int i = 0; i < full.Count; i++)
        {
            string expected = Canonical(full[i]), actual = Canonical(deduplicated[i]);
            Expect(expected == actual, $"record {i} at t={full[i].T} reads differently:\nfull: {expected}\ndeduplicated: {actual}");
        }

        Expect(full.Count(r => r.Fields.ContainsKey("mods.com.baanish.nuclearoption.agenticfixture.held_s")) > 10, "the full trace's samples carry the mod's hold time");
    }

    static string Canonical(TraceRecord r) => JsonSerializer.Serialize(new
    {
        r.Kind,
        r.T,
        Fields = new SortedDictionary<string, object>(r.Fields.ToDictionary(f => f.Key, f => f.Value)),
        Lists = new SortedDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>>(r.Lists.ToDictionary(l => l.Key, l => l.Value)),
    });
}
