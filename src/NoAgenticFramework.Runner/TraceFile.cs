using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// Reads trace.jsonl while the game writes it. Only complete lines are parsed, so a half-written last line waits for the
/// next read; a crashed game still leaves every line it finished. A finished run's trace may be trace.jsonl.gz instead
/// (<see cref="Compress"/>), read whole on the first call. A sample's <c>mods_unchanged</c> GUIDs read as the block
/// last written for each, so every sample has every mod's state as the plugin read it. A record's keyed lists stay packed
/// (<see cref="KeyedList"/>), since a battle's missiles in every sample would otherwise take gigabytes.
/// </summary>
public sealed class TraceFile(string path)
{
    /// <summary>What <see cref="Compress"/> appends to the trace's file name.</summary>
    public const string GzSuffix = ".gz";

    readonly List<TraceRecord> records = new();
    readonly Dictionary<string, ModBlock> modsWritten = new();
    readonly UnpackedLists unpacked = new();
    long offset;

    public IReadOnlyList<TraceRecord> Records => records;

    public TraceRecord? Header => records.FirstOrDefault(r => r.Kind == RecordKinds.Header);

    public double LatestT => records.Count > 0 ? records[^1].T : 0;

    /// <summary>Parses whatever complete lines were added since the last call.</summary>
    public void ReadNew()
    {
        if (File.Exists(path))
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > offset)
            {
                stream.Position = offset;
                ReadFrom(stream, stream.Length - offset);
            }
        }
        else if (offset == 0 && File.Exists(path + GzSuffix))
        {
            using var gzip = new GZipStream(File.OpenRead(path + GzSuffix), CompressionMode.Decompress);
            ReadFrom(gzip, long.MaxValue);
        }
    }

    /// <summary>At most <paramref name="left"/> bytes, a live file's length as the read began, so a game that writes on can't hold the runner here.</summary>
    void ReadFrom(Stream stream, long left)
    {
        var buffer = new byte[1 << 16];
        int held = 0;
        for (int n; (n = stream.Read(buffer, held, (int)Math.Min(buffer.Length - held, left))) > 0; left -= n)
        {
            int start = 0, end = held + n, from = held;
            for (int newline; (newline = Array.IndexOf(buffer, (byte)'\n', from, end - from)) >= 0; from = start)
            {
                var line = buffer.AsMemory(start, newline - start);
                offset += newline + 1 - start;
                start = newline + 1;
                if (!line.Span.Trim(" \t\r"u8).IsEmpty)
                {
                    records.Add(Parse(line, modsWritten, unpacked));
                }
            }

            held = end - start;
            Buffer.BlockCopy(buffer, start, buffer, 0, held);
            if (held == buffer.Length)
            {
                Array.Resize(ref buffer, buffer.Length * 2);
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
            using (var target = new GZipStream(File.Create(part), CompressionLevel.Fastest))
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
    public static TraceRecord Parse(string line) => Parse(Encoding.UTF8.GetBytes(line), new(), new());

    /// <summary>
    /// One record; <paramref name="modsWritten"/> holds each mod's block as the trace last wrote it, which this record's
    /// <c>mods</c> updates and its <c>mods_unchanged</c> reads.
    /// </summary>
    static TraceRecord Parse(ReadOnlyMemory<byte> line, Dictionary<string, ModBlock> modsWritten, UnpackedLists unpacked)
    {
        using var doc = JsonDocument.Parse(line);
        var fields = new Dictionary<string, object>();
        var lists = new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>>();
        var packed = new List<(string Path, JsonElement List)>();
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
                Flatten(new[] { p }, "", fields, lists, packed: packed);
            }
        }

        // The same paths come in every sample, so the records share one string for each.
        var shared = fields.ToDictionary(f => string.Intern(f.Key), f => f.Value);
        var keyed = packed.ConvertAll(l => new KeyedList(l.Path, l.List, unpacked));
        return new TraceRecord
        {
            Kind = root.TryGetProperty(RecordFields.Kind, out var k) ? k.GetString() ?? "" : "",
            T = root.TryGetProperty(RecordFields.SimTime, out var t) ? t.GetDouble() : 0,
            Fields = keyed.Count == 0 ? shared : new PackedPaths<object>(shared, keyed, list => list.Read().Fields, (list, path) => list.Field(path)),
            Lists = keyed.Count == 0 ? lists : new PackedPaths<IReadOnlyList<IReadOnlyDictionary<string, object>>>(lists, keyed, list => list.Read().Lists, (list, path) => list.Read().Lists.GetValueOrDefault(path)),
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
        List<string>? nonScalarPaths = null, List<(string Path, JsonElement List)>? packed = null)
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
                    Flatten(p.Value.EnumerateObject(), path + ".", into, lists, nonScalarPaths, packed);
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

                    if (packed is not null && objects.Count > 0 && SampleFields.KeyedLists.ContainsKey(path))
                    {
                        packed.Add((path, p.Value));
                    }
                    else
                    {
                        FlattenList(path, objects, into, lists);
                    }

                    if (path == TruthFields.AiList && Items(objects).Where(i => !Equals(i.GetValueOrDefault(SampleFields.Name), TruthFields.Own))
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

    /// <summary>A list's objects, and when it is a keyed one, each named item's fields under its key.</summary>
    static void FlattenList(string path, List<JsonElement> objects, Dictionary<string, object> into, Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>> lists)
    {
        lists[path] = Items(objects);
        foreach (var item in SampleFields.KeyedLists.TryGetValue(path, out var key) ? objects : new List<JsonElement>())
        {
            if (item.TryGetProperty(key!, out var name) && name.ValueKind == JsonValueKind.String && name.GetString() is { Length: > 0 } named)
            {
                Flatten(item, $"{path}.{named}.", into, lists);
            }
        }
    }

    static List<IReadOnlyDictionary<string, object>> Items(IEnumerable<JsonElement> objects) => objects.Select(item =>
    {
        var fields = new Dictionary<string, object>();
        Flatten(item, "", fields, new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>>());
        return (IReadOnlyDictionary<string, object>)fields;
    }).ToList();

    /// <summary>
    /// One of a record's <see cref="SampleFields.KeyedLists"/>, kept as its JSON, compressed when long, and flattened when a
    /// path in it is read: flattened, it takes about 16 times its JSON.
    /// </summary>
    sealed class KeyedList
    {
        const int CompressedFrom = 4096;
        readonly byte[] json;
        readonly int length;
        readonly UnpackedLists unpacked;
        Flattened? flattened;
        Dictionary<string, object?>? asked;

        public KeyedList(string path, JsonElement list, UnpackedLists unpacked)
        {
            this.unpacked = unpacked;
            Path = string.Intern(path);
            json = Encoding.UTF8.GetBytes(list.GetRawText());
            length = json.Length;
            if (length >= CompressedFrom)
            {
                var target = new byte[length];
                if (BrotliEncoder.TryCompress(json, target, out int written, quality: 1, window: 22))
                {
                    json = target[..written];
                }
            }
        }

        public string Path { get; }

        public bool Holds(string path) => path.StartsWith(Path, StringComparison.Ordinal) && (path.Length == Path.Length || path[Path.Length] == '.');

        /// <summary>
        /// The value at a path, or null, remembered either way: a <c>max</c> or <c>change</c> reads its path on every record of
        /// its window again at each new sample, and unpacking them all each time would fall behind the game.
        /// </summary>
        public object? Field(string path)
        {
            if (asked is null || !asked.TryGetValue(path, out var value))
            {
                (asked ??= new(1))[string.Intern(path)] = value = Read().Fields.GetValueOrDefault(path);
            }

            return value;
        }

        public Flattened Read()
        {
            if (flattened is not null)
            {
                return flattened;
            }

            var text = json;
            if (json.Length < length)
            {
                BrotliDecoder.TryDecompress(json, text = new byte[length], out _);
            }

            using var doc = JsonDocument.Parse(text);
            var objects = doc.RootElement.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object).ToList();
            var read = flattened = new Flattened(new(), new());
            FlattenList(Path, objects, read.Fields, read.Lists);
            unpacked.Add(this, length);
            return read;
        }

        public void Drop() => flattened = null;
    }

    /// <summary>
    /// The lists last flattened, kept up to 16 MB of JSON: a custom check may read the lists of its whole window at every
    /// sample, and a check that reads one list twice gets the same items.
    /// </summary>
    sealed class UnpackedLists
    {
        const long MostJson = 16_000_000;
        readonly Queue<(KeyedList List, int Length)> kept = new();
        long json;

        public void Add(KeyedList list, int length)
        {
            kept.Enqueue((list, length));
            for (json += length; json > MostJson && kept.Count > 1;)
            {
                var (oldest, freed) = kept.Dequeue();
                oldest.Drop();
                json -= freed;
            }
        }
    }

    sealed record Flattened(Dictionary<string, object> Fields, Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>> Lists);

    /// <summary>A record's paths: the ones <paramref name="kept"/> flat, and those of its keyed lists, unpacked when read.</summary>
    sealed class PackedPaths<T>(Dictionary<string, T> kept, List<KeyedList> packed, Func<KeyedList, Dictionary<string, T>> paths, Func<KeyedList, string, T?> find) : IReadOnlyDictionary<string, T>
    {
        IEnumerable<KeyValuePair<string, T>> All => kept.Concat(packed.SelectMany(paths));

        public bool TryGetValue(string path, [MaybeNullWhen(false)] out T value) =>
            kept.TryGetValue(path, out value) || packed.Find(l => l.Holds(path)) is { } list && (value = find(list, path)) is not null;

        public T this[string path] => TryGetValue(path, out var value) ? value : throw new KeyNotFoundException($"the record has no {path}");
        public bool ContainsKey(string path) => TryGetValue(path, out _);
        public int Count => All.Count();
        public IEnumerable<string> Keys => All.Select(p => p.Key);
        public IEnumerable<T> Values => All.Select(p => p.Value);
        public IEnumerator<KeyValuePair<string, T>> GetEnumerator() => All.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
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
