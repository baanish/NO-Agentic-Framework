using System.Text;
using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// Reads trace.jsonl while the game writes it. Only complete lines are parsed, so a half-written last line waits for the
/// next read; a crashed game still leaves every line it finished. A sample's <c>mods_unchanged</c> GUIDs read as the block
/// last written for each, so every sample has every mod's state as the plugin read it.
/// </summary>
public sealed class TraceFile(string path)
{
    readonly List<TraceRecord> records = new();
    readonly Dictionary<string, ModBlock> modsWritten = new();
    long offset;

    public IReadOnlyList<TraceRecord> Records => records;

    public TraceRecord? Header => records.FirstOrDefault(r => r.Kind == RecordKinds.Header);

    public double LatestT => records.Count > 0 ? records[^1].T : 0;

    /// <summary>Parses whatever complete lines were added since the last call.</summary>
    public void ReadNew()
    {
        if (!File.Exists(path))
        {
            return;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length <= offset)
        {
            return;
        }

        stream.Position = offset;
        var bytes = new byte[stream.Length - offset];
        stream.ReadExactly(bytes);
        int end = Array.LastIndexOf(bytes, (byte)'\n');
        if (end < 0)
        {
            return;
        }

        offset += end + 1;
        foreach (var line in Encoding.UTF8.GetString(bytes, 0, end).Split('\n'))
        {
            if (line.Trim().Length > 0)
            {
                records.Add(Parse(line, modsWritten));
            }
        }
    }

    /// <summary>One record read alone, with no earlier mod blocks to carry forward.</summary>
    public static TraceRecord Parse(string line) => Parse(line, new());

    /// <summary>
    /// One record; <paramref name="modsWritten"/> holds each mod's block as the trace last wrote it, which this record's
    /// <c>mods</c> updates and its <c>mods_unchanged</c> reads.
    /// </summary>
    static TraceRecord Parse(string line, Dictionary<string, ModBlock> modsWritten)
    {
        using var doc = JsonDocument.Parse(line);
        var fields = new Dictionary<string, object>();
        var lists = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>>();
        var root = doc.RootElement;
        foreach (var p in root.EnumerateObject())
        {
            if (p.Name == SampleFields.Mods && p.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var mod in p.Value.EnumerateObject())
                {
                    var block = modsWritten[mod.Name] = new ModBlock(new(), new());
                    Flatten(new[] { mod }, SampleFields.Mods + ".", block.Fields, block.Lists);
                    block.CopyTo(fields, lists);
                }
            }
            else if (p.Name == SampleFields.ModsUnchanged && p.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var guid in p.Value.EnumerateArray())
                {
                    if (guid.GetString() is { } g && modsWritten.TryGetValue(g, out var block))
                    {
                        block.CopyTo(fields, lists);
                    }
                }
            }
            else
            {
                Flatten(new[] { p }, "", fields, lists);
            }
        }

        return new TraceRecord
        {
            Kind = root.TryGetProperty(RecordFields.Kind, out var k) ? k.GetString() ?? "" : "",
            T = root.TryGetProperty(RecordFields.SimTime, out var t) ? t.GetDouble() : 0,
            Fields = fields,
            Lists = lists,
        };
    }

    /// <summary>
    /// A JSON number, string or true/false as double, string or bool; null for anything else. Scenario bounds and filters
    /// are compared with trace values by object Equals, so the scenario side and the trace side both use this one mapping.
    /// </summary>
    public static object? Scalar(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Number => v.GetDouble(),
        JsonValueKind.String => v.GetString()!,
        JsonValueKind.True or JsonValueKind.False => v.GetBoolean(),
        _ => null,
    };

    /// <summary>
    /// A record's fields as the paths <see cref="SampleFields"/> describes: dotted, a list as its count, and a keyed list's items
    /// with a non-empty key under that key, and the AI list's <see cref="TruthFields.NearestRangeM"/>. Every list's objects also go
    /// into <paramref name="lists"/> for named checks.
    /// </summary>
    static void Flatten(JsonElement e, string prefix, Dictionary<string, object> into, Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>> lists) =>
        Flatten(e.EnumerateObject(), prefix, into, lists);

    static void Flatten(IEnumerable<JsonProperty> properties, string prefix, Dictionary<string, object> into, Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>> lists)
    {
        foreach (var p in properties)
        {
            string path = prefix + p.Name;
            switch (p.Value.ValueKind)
            {
                case JsonValueKind.Object:
                    Flatten(p.Value, path + ".", into, lists);
                    break;
                case JsonValueKind.Array:
                    var items = p.Value.EnumerateArray().ToList();
                    var objects = items.Where(i => i.ValueKind == JsonValueKind.Object).ToList();
                    bool ui = prefix == SampleFields.Ui + ".";
                    into[path + "." + SampleFields.Count] = (double)(ui ? objects.Count(i => i.TryGetProperty(SampleFields.Visible, out var v) && v.ValueKind == JsonValueKind.True) : items.Count);
                    if (ui)
                    {
                        into[path + "." + SampleFields.EnabledCount] = (double)items.Count;
                    }

                    if (items.All(i => i.ValueKind == JsonValueKind.String))
                    {
                        into[path] = string.Join(" ", items.Select(i => i.GetString()));
                    }

                    lists[path] = objects.Select(item =>
                    {
                        var fields = new Dictionary<string, object>();
                        Flatten(item, "", fields, new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>>());
                        return (IReadOnlyDictionary<string, object>)fields;
                    }).ToList();

                    foreach (var item in SampleFields.KeyedLists.TryGetValue(path, out var key) ? objects : new List<JsonElement>())
                    {
                        if (item.TryGetProperty(key!, out var name) && name.ValueKind == JsonValueKind.String && name.GetString() is { Length: > 0 } named)
                        {
                            Flatten(item, $"{path}.{named}.", into, lists);
                        }
                    }

                    if (path == TruthFields.AiList && lists[path].Where(i => !Equals(i.GetValueOrDefault(SampleFields.Name), TruthFields.Own))
                            .Select(i => i.GetValueOrDefault(SampleFields.RangeM)).OfType<double>().ToList() is { Count: > 0 } ranges)
                    {
                        into[path + "." + TruthFields.NearestRangeM] = ranges.Min();
                    }

                    break;
                default:
                    if (Scalar(p.Value) is { } v)
                    {
                        into[path] = v;
                    }

                    break;
            }
        }
    }

    /// <summary>One mod's state block as flattened paths under <c>mods.&lt;guid&gt;</c>, and its lists.</summary>
    sealed record ModBlock(Dictionary<string, object> Fields, Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>> Lists)
    {
        public void CopyTo(Dictionary<string, object> fields, Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>> lists)
        {
            foreach (var (path, value) in Fields)
            {
                fields[path] = value;
            }

            foreach (var (path, list) in Lists)
            {
                lists[path] = list;
            }
        }
    }
}
