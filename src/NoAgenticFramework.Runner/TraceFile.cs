using System.IO.Compression;
using System.Text;
using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// Reads trace.jsonl while the game writes it. Only complete lines are parsed, so a half-written last line waits for the
/// next read; a crashed game still leaves every line it finished. A finished run's trace may be trace.jsonl.gz instead
/// (<see cref="Compress"/>), read whole on the first call. A sample's <c>mods_unchanged</c> GUIDs read as the block
/// last written for each, so every sample has every mod's state as the plugin read it.
/// </summary>
public sealed class TraceFile(string path)
{
    /// <summary>What <see cref="Compress"/> appends to the trace's file name.</summary>
    public const string GzSuffix = ".gz";

    readonly List<TraceRecord> records = new();
    readonly Dictionary<string, ModBlock> modsWritten = new();
    long offset;

    public IReadOnlyList<TraceRecord> Records => records;

    public TraceRecord? Header => records.FirstOrDefault(r => r.Kind == RecordKinds.Header);

    public double LatestT => records.Count > 0 ? records[^1].T : 0;

    /// <summary>Parses whatever complete lines were added since the last call.</summary>
    public void ReadNew()
    {
        byte[] bytes;
        if (File.Exists(path))
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length <= offset)
            {
                return;
            }

            stream.Position = offset;
            bytes = new byte[stream.Length - offset];
            stream.ReadExactly(bytes);
        }
        else if (offset == 0 && File.Exists(path + GzSuffix))
        {
            using var gzip = new GZipStream(File.OpenRead(path + GzSuffix), CompressionMode.Decompress);
            using var whole = new MemoryStream();
            gzip.CopyTo(whole);
            bytes = whole.ToArray();
        }
        else
        {
            return;
        }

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

    /// <summary>
    /// Replaces a finished trace.jsonl with trace.jsonl.gz, about a tenth of its size. The archive is written beside it under
    /// a temporary name and the plain file deleted only once the archive is whole, so a failure leaves the plain trace as it was.
    /// </summary>
    public static void Compress(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        string gz = path + GzSuffix, part = gz + ".part";
        try
        {
            using (var source = File.OpenRead(path))
            using (var target = new GZipStream(File.Create(part), CompressionLevel.Optimal))
            {
                source.CopyTo(target);
            }

            File.Move(part, gz, overwrite: true);
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(part);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// The trace's whole lines, from trace.jsonl, which a live game may still be writing, or else trace.jsonl.gz; null when
    /// neither exists. A last line with no newline yet is a record the game has not finished, so it is left out. The plain
    /// file can be replaced by the archive between the check and the open, so its absence falls through to the archive.
    /// </summary>
    public static IEnumerable<string>? Lines(string path)
    {
        try
        {
            return ReadLines(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return File.Exists(path + GzSuffix) ? ReadLines(new GZipStream(File.OpenRead(path + GzSuffix), CompressionMode.Decompress)) : null;
        }
    }

    static IEnumerable<string> ReadLines(Stream stream)
    {
        using var reader = new StreamReader(stream);
        var line = new StringBuilder();
        var buffer = new char[1 << 16];
        for (int n; (n = reader.Read(buffer, 0, buffer.Length)) > 0;)
        {
            for (int start = 0; start < n;)
            {
                int end = Array.IndexOf(buffer, '\n', start, n - start);
                if (end < 0)
                {
                    line.Append(buffer, start, n - start);
                    break;
                }

                line.Append(buffer, start, end - start);
                yield return line.ToString().TrimEnd('\r');
                line.Clear();
                start = end + 1;
            }
        }
    }

    /// <summary>
    /// What <c>no-agentic trace</c> prints: the lines of the run's trace, or with <paramref name="peer"/> that group peer's, that
    /// contain <paramref name="grep"/> as written and are records of <paramref name="kind"/>. Null lines with the reason when
    /// the kind is unknown or the folder holds no trace.
    /// </summary>
    public static (IEnumerable<string>? Lines, string? Error) Search(string folder, string? peer, string? grep, string? kind)
    {
        string[] kinds = [RecordKinds.Header, RecordKinds.Sample, RecordKinds.Event, RecordKinds.Command, RecordKinds.Log, RecordKinds.Truth];
        if (kind is not null && !kinds.Contains(kind))
        {
            return (null, $"unknown record kind '{kind}'; valid kinds: {string.Join(", ", kinds)}");
        }

        string dir = peer is null ? folder : Path.Combine(folder, "peers", peer), peers = Path.Combine(folder, "peers");
        if (Lines(Path.Combine(dir, Protocol.TraceFileName)) is not { } lines)
        {
            return (null, $"{Path.GetFullPath(dir)} has no {Protocol.TraceFileName} or {Protocol.TraceFileName}{GzSuffix}"
                + (peer is null && Directory.Exists(peers) ? $"; a group keeps one per peer, so pass --peer with one of: {string.Join(", ", Directory.GetDirectories(peers).Select(Path.GetFileName).Order(StringComparer.Ordinal))}" : ""));
        }

        return (lines.Where(line => (grep is null || line.Contains(grep, StringComparison.Ordinal)) && (kind is null || KindOf(line) == kind)), null);
    }

    static string? KindOf(string line)
    {
        try
        {
            using var json = JsonDocument.Parse(line);
            return json.RootElement.TryGetProperty(RecordFields.Kind, out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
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
        List<string>? nonScalarModPaths = null;
        var root = doc.RootElement;
        foreach (var p in root.EnumerateObject())
        {
            if (p.Name == SampleFields.Mods && p.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var mod in p.Value.EnumerateObject())
                {
                    var block = modsWritten[mod.Name] = new ModBlock(new(), new());
                    Flatten(new[] { mod }, SampleFields.Mods + ".", block.Fields, block.Lists, block.NonScalarPaths);
                    block.CopyTo(fields, lists, nonScalarModPaths ??= new());
                }
            }
            else if (p.Name == SampleFields.ModsUnchanged && p.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var guid in p.Value.EnumerateArray())
                {
                    if (guid.GetString() is { } g && modsWritten.TryGetValue(g, out var block))
                    {
                        block.CopyTo(fields, lists, nonScalarModPaths ??= new());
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
            NonScalarModPaths = nonScalarModPaths is null ? Array.Empty<string>() : nonScalarModPaths,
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

    static void Flatten(IEnumerable<JsonProperty> properties, string prefix, Dictionary<string, object> into, Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>> lists,
        List<string>? nonScalarPaths = null)
    {
        foreach (var p in properties)
        {
            string path = prefix + p.Name;
            if (nonScalarPaths is not null && prefix != SampleFields.Mods + "."
                && p.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Null or JsonValueKind.Array)
            {
                nonScalarPaths.Add(path);
            }

            switch (p.Value.ValueKind)
            {
                case JsonValueKind.Object:
                    Flatten(p.Value.EnumerateObject(), path + ".", into, lists, nonScalarPaths);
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
        public List<string> NonScalarPaths { get; } = new();

        public void CopyTo(Dictionary<string, object> fields, Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>> lists, List<string> nonScalarPaths)
        {
            nonScalarPaths.AddRange(NonScalarPaths);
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
