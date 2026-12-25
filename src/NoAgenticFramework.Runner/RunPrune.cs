using System.Security.Cryptography;
using System.Text.Json;

namespace NoAgenticFramework.Runner;

/// <summary>What <c>no-agentic prune</c> removes from each selected run folder.</summary>
public enum PruneScope
{
    /// <summary>The game profile copies and raw video frames: <c>profile/</c> and <c>videos/*.rgb</c>, in the run and in each <c>peers/&lt;name&gt;/</c>.</summary>
    Bulk,

    /// <summary>Bulk, and the pictures: <c>videos/*.mp4</c> and <c>shots/*.png</c>.</summary>
    Media,

    /// <summary>The whole run folder.</summary>
    All,
}

/// <summary>
/// One run folder as prune sees it: its age from run.json's last write, its size, its verdict (or <see cref="RunPrune.NoVerdict"/>),
/// the paths prune would delete and the bytes they hold. <see cref="Kept"/> says why prune leaves it whole.
/// </summary>
public sealed record PruneRun(string Folder, double AgeDays, long Bytes, string Verdict, IReadOnlyList<string> Targets, long FreeBytes, string? Kept);

/// <summary>
/// <c>no-agentic prune</c>: old run folders' bulk. A run folder is a folder holding run.json; prune looks for them under its root,
/// through folders that are not run folders (a batch's), and never through a junction or symbolic link. Everything else under
/// the root stays, as do a run's run.json, verdict.json, story.md, logs and trace. The session's run, live or waiting for its
/// restore, stays whole.
/// </summary>
public static class RunPrune
{
    public const double DefaultOlderThanDays = 7;
    public const string NoVerdict = "no verdict";
    public const string SessionKept = "the session's run";

    static IEnumerable<string> Recordings(string run) =>
        Files(run, "tacview", "Tacview-*").Where(f => f.EndsWith(".zip.acmi", StringComparison.Ordinal)
            || f.EndsWith(".tmp.acmi", StringComparison.Ordinal) || f.EndsWith(".zip.acmi.part", StringComparison.Ordinal));

    static string RecordingHash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    internal static void NoteTacview(string run, Dictionary<string, object?> record)
    {
        if (record.GetValueOrDefault("tacview") is not (true or JsonElement { ValueKind: JsonValueKind.True })) return;
        try
        {
            record["tacview"] = Recordings(run).ToDictionary(f => Path.GetFileName(f), RecordingHash);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    internal static void ExpireTacview(string root, DateTime nowUtc)
    {
        try
        {
            for (var dir = new DirectoryInfo(root); dir is not null; dir = dir.Parent)
            {
                if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
            }
            foreach (var run in Directory.EnumerateDirectories(root, "*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                try
                {
                    string path = Path.Combine(run, Runs.Record);
                    if (!Directory.Exists(Path.Combine(run, "tacview")) || !File.Exists(path) || IsLink(path)) continue;
                    using var record = JsonDocument.Parse(File.ReadAllText(path));
                    if (record.RootElement.ValueKind != JsonValueKind.Object || !record.RootElement.TryGetProperty("framework", out _)
                        || !record.RootElement.TryGetProperty("tacview", out var hashes) || hashes.ValueKind != JsonValueKind.Object) continue;
                    foreach (var file in Recordings(run))
                    {
                        if (hashes.TryGetProperty(Path.GetFileName(file), out var hash) && hash.ValueKind == JsonValueKind.String)
                            DeleteExpired(file, nowUtc.AddDays(-2), hash.GetString()!);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void DeleteExpired(string file, DateTime cutoff, string hash)
    {
        try
        {
            if (File.GetLastWriteTimeUtc(file) < cutoff && RecordingHash(file) == hash) File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static readonly EnumerationOptions NoLinks = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };

    /// <summary>Every run folder under <paramref name="root"/> whose run.json is at least <paramref name="olderThanDays"/> old.</summary>
    public static List<PruneRun> Plan(string root, double olderThanDays, PruneScope scope, DateTime nowUtc, string? sessionRun, IEnumerable<string>? sharedRuns = null)
    {
        var plan = new List<PruneRun>();
        var sessions = (sharedRuns ?? []).Append(sessionRun).OfType<string>().Select(RealPath).ToList();
        foreach (string folder in RunFolders(root).Order(StringComparer.Ordinal))
        {
            double age = (nowUtc - File.GetLastWriteTimeUtc(Path.Combine(folder, Runs.Record))).TotalDays;
            if (age < olderThanDays)
            {
                continue;
            }

            string? kept = sessions.Any(session => Inside(RealPath(folder), session) || Inside(session, RealPath(folder))) ? SessionKept : null;
            var targets = kept is null ? Targets(folder, scope) : new List<string>();
            plan.Add(new PruneRun(folder, age, Size(folder), ReadVerdict(folder), targets, targets.Sum(Size), kept));
        }

        return plan;
    }

    /// <summary>Folders under <paramref name="root"/> holding run.json, without descending into one or through a link.</summary>
    public static IEnumerable<string> RunFolders(string root)
    {
        root = RealPath(root);
        if (File.Exists(Path.Combine(root, Runs.Record)))
        {
            yield return root;
            yield break;
        }

        var pending = new Stack<string>([root]);
        while (pending.TryPop(out var dir))
        {
            foreach (var child in new DirectoryInfo(dir).EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }))
            {
                if (File.Exists(Path.Combine(child.FullName, Runs.Record)))
                {
                    yield return child.FullName;
                }
                else
                {
                    pending.Push(child.FullName);
                }
            }
        }
    }

    /// <summary>The paths <paramref name="scope"/> removes from one run folder, none of them a link.</summary>
    static List<string> Targets(string folder, PruneScope scope)
    {
        if (scope == PruneScope.All)
        {
            return [folder];
        }

        var areas = new List<string> { folder };
        string peers = Path.Combine(folder, "peers");
        if (Directory.Exists(peers) && !IsLink(peers))
        {
            areas.AddRange(Directory.EnumerateDirectories(peers).Where(p => !IsLink(p)).Order(StringComparer.Ordinal));
        }

        var targets = new List<string>();
        foreach (string area in areas)
        {
            string profile = Path.Combine(area, "profile");
            bool logCollected = File.Exists(Path.Combine(area, Runs.LogOutput)) || !File.Exists(Profile.LogOutput(area));
            if (Directory.Exists(profile) && !IsLink(profile) && logCollected)
            {
                targets.Add(profile);
            }

            targets.AddRange(Files(area, "videos", "*.rgb"));
            if (scope == PruneScope.Media)
            {
                targets.AddRange(Files(area, "videos", "*.mp4"));
                targets.AddRange(Files(area, "shots", "*.png"));
            }
        }

        return targets;
    }

    static IEnumerable<string> Files(string area, string sub, string pattern)
    {
        string dir = Path.Combine(area, sub);
        return Directory.Exists(dir) && !IsLink(dir)
            ? Directory.EnumerateFiles(dir, pattern, new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint }).Order(StringComparer.Ordinal)
            : [];
    }

    static bool IsLink(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    /// <summary>The full path with every junction or symbolic link along it resolved, so an alias of a folder compares equal to it.</summary>
    public static string RealPath(string path)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (Path.GetDirectoryName(full) is not { } parent)
        {
            return full;
        }

        string here = Path.Combine(RealPath(parent), Path.GetFileName(full));
        return new DirectoryInfo(here).LinkTarget is not null && new DirectoryInfo(here).ResolveLinkTarget(returnFinalTarget: true) is { } target ? RealPath(target.FullName) : here;
    }

    static bool Inside(string path, string folder)
    {
        string a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;
        string b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A file's length, or a folder's files' total, never counting through a link.</summary>
    static long Size(string path) => File.Exists(path) ? new FileInfo(path).Length
        : new DirectoryInfo(path).EnumerateFiles("*", NoLinks).Sum(f => f.Length);

    static string ReadVerdict(string folder)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, Runs.Verdict)));
            return json.RootElement.TryGetProperty("verdict", out var verdict) && verdict.GetString() is { Length: > 0 } word ? word : NoVerdict;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return NoVerdict;
        }
    }

    /// <summary>
    /// Deletes every target of every run not kept. Directory.Delete removes a link it meets inside a folder and never what the
    /// link points at. Returns the bytes freed and one line per path it could not delete.
    /// </summary>
    public static (long Freed, List<string> Errors) Apply(IEnumerable<PruneRun> plan)
    {
        long freed = 0;
        var errors = new List<string>();
        foreach (var run in plan.Where(r => r.Kept is null))
        {
            foreach (string target in run.Targets)
            {
                try
                {
                    long bytes = Size(target);
                    if (File.Exists(target))
                    {
                        File.Delete(target);
                    }
                    else
                    {
                        Directory.Delete(target, recursive: true);
                    }

                    freed += bytes;
                }
                catch (DirectoryNotFoundException)
                {
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    errors.Add($"{target}: {e.Message}");
                }
            }
        }

        return (freed, errors);
    }

    /// <summary>The plan as prune prints it: one line per run folder with something to free or kept whole, then the total.</summary>
    public static List<string> Lines(string root, int runFolders, double olderThanDays, PruneScope scope, IReadOnlyList<PruneRun> plan)
    {
        var lines = new List<string>
        {
            $"{root}: {runFolders} run folders, {plan.Count} at least {olderThanDays:0.##} days old; removing {Removes(scope)}",
        };
        foreach (var run in plan.Where(r => r.Kept is not null || r.Targets.Count > 0))
        {
            string what = run.Kept is null ? $"frees {Bytes(run.FreeBytes)}" : $"kept: {run.Kept}";
            lines.Add($"  {run.AgeDays,6:0.0} d  {Bytes(run.Bytes),9}  {run.Verdict,-12}  {what,-16}  {Path.GetRelativePath(RealPath(root), run.Folder)}");
        }

        lines.Add($"{plan.Count(r => r.Kept is null && r.Targets.Count > 0)} run folders, {Bytes(plan.Where(r => r.Kept is null).Sum(r => r.FreeBytes))} to free");
        return lines;
    }

    public static string Removes(PruneScope scope) => scope switch
    {
        PruneScope.All => "whole run folders",
        PruneScope.Media => "profile copies, raw .rgb frames, .mp4 videos and screenshots",
        _ => "profile copies and raw .rgb frames",
    };

    public static string Bytes(long bytes) => bytes >= 1_000_000_000 ? $"{bytes / 1e9:0.0} GB" : bytes >= 1_000_000 ? $"{bytes / 1e6:0.0} MB" : bytes >= 1_000 ? $"{bytes / 1e3:0} KB" : $"{bytes} B";
}
