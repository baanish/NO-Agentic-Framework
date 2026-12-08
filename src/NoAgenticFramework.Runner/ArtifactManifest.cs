using System.Diagnostics;
using System.Security.Cryptography;

namespace NoAgenticFramework.Runner;

public sealed record ArtifactFile(string Path, string Sha256, string? Version, IReadOnlyList<PluginId> Plugins);
public sealed record ArtifactEntry(string Source, IReadOnlyList<ArtifactFile> Files);

/// <summary>
/// Identities of the placed files, captured before launch, never re-read from mutable build folders at report time.
/// <paramref name="RunnerCommit"/> is the commit <c>--version</c> prints, null for a runner built outside a git checkout and in a run folder from before it was recorded.
/// </summary>
public sealed record ArtifactManifest(ArtifactFile Runner, ArtifactFile Framework, IReadOnlyList<ArtifactEntry> Entries, IReadOnlyList<ArtifactEntry> Mirrored, string? RunnerCommit = null)
{
    public static ArtifactManifest Capture(ProfileContents profile, string plugins) => new(
        Identify(typeof(ArtifactManifest).Assembly.Location),
        Identify(System.IO.Path.Combine(plugins, "NoAgenticFramework", "NoAgenticFramework.dll")),
        profile.Entries.Select(e => new ArtifactEntry(e.Source, Files(e.Folder, e.IsContent))).ToList(),
        profile.Mirrored.Select(name => new ArtifactEntry(name, Files(System.IO.Path.Combine(plugins, name), false))).ToList(),
        RunnerDiagnostics.Commit);

    // A folder holds plugin DLLs and may hold content bundles beside them (a mixed package, a content-only mirrored addon).
    static List<ArtifactFile> Files(string path, bool content) => Directory.Exists(path)
        ? Directory.GetFiles(path, "*.dll", SearchOption.AllDirectories).Select(f => (f, Content: false))
            .Concat(Directory.GetFiles(path, "*.nobp", SearchOption.AllDirectories).Select(f => (f, Content: true)))
            .OrderBy(x => x.f, StringComparer.OrdinalIgnoreCase).Select(x => Identify(x.f, x.Content)).ToList()
        : [Identify(path, content)];

    public static ArtifactFile Identify(string path, bool content = false)
    {
        using var stream = File.OpenRead(path);
        string hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        var ids = content ? new List<PluginId>() : Profile.PluginIds(path);
        // Content has no standard version metadata. Keep it unknown rather than treating a filename as an authoritative version.
        string? version = content ? null : ids.Count > 0 ? string.Join(", ", ids.Select(p => p.Version).Distinct())
            : FileVersionInfo.GetVersionInfo(path).FileVersion;
        return new ArtifactFile(System.IO.Path.GetFullPath(path), hash, version, ids);
    }

    public IEnumerable<string> Lines()
    {
        string Identity(ArtifactFile f) => $"{System.IO.Path.GetFileName(f.Path)} version {f.Version ?? "unknown"} SHA-256 {f.Sha256}";
        yield return $"Runner: {Identity(Runner)}, commit {RunnerCommit ?? "unknown"}";
        yield return "Framework: " + Identity(Framework);
        foreach (var entry in Entries)
        {
            foreach (var file in entry.Files)
            {
                yield return $"Artifact under test: {entry.Source}: {Identity(file)}";
            }
        }

        yield return $"Mirrored stack: {Mirrored.Count} entries; folder names, versions and SHA-256 in run.json artifacts.";
    }
}
