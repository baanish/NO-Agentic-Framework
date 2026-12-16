using System.Text;
using System.Text.RegularExpressions;

namespace NoAgenticFramework.Runner;

/// <summary>
/// The installed game's version, read from its data files with no launch, and the game version labels a mod declares,
/// checked against it. The version is <c>Application.version</c>: the string the game writes to its log at start
/// ("Nuclear Option 0.34.6 Starting at") and filters Steam lobbies by (<c>MainMenu.Awake</c>, <c>SteamLobby</c>). A
/// running game can show another one, since Blueprinter rewrites <c>Application.version</c> in memory, so it is read from
/// the file, never from a log.
/// </summary>
public static partial class GameVersion
{
    /// <summary>
    /// Unity stores <c>Application.version</c> as <c>PlayerSettings.bundleVersion</c> in
    /// <c>NuclearOption_Data/globalgamemanagers</c>, the file's only text shaped like 0.x.y (its other version strings are
    /// Unity's 2022.3.62f2 and two platform bundle versions of 1.0). The main menu's "Early Access Version 0.x.y" is text in
    /// the first scene, <c>level0</c>, that no game code writes. The two have disagreed before (0.34.1 against the menu's
    /// 0.34.2), and a label must be the one version both show, so a disagreement is refused naming both rather than one
    /// picked. More than one version in either file, or none, is refused too: a game that reaches 1.0, or a file that gains
    /// a second version, needs these patterns looked at again.
    /// </summary>
    public static string Read(string gameDir)
    {
        string data = Path.Combine(gameDir, "NuclearOption_Data");
        string settings = One(Path.Combine(data, "globalgamemanagers"), InstalledVersionText(), gameDir);
        string menu = One(Path.Combine(data, "level0"), MenuVersionText(), gameDir);
        return settings == menu ? settings
            : throw new IOException($"the installed game disagrees with itself: Application.version is {settings} (globalgamemanagers) but the main menu shows {menu} (level0); "
                + "find which one players and the mod catalog compare before a release names either");
    }

    static string One(string file, Regex pattern, string gameDir)
    {
        if (!File.Exists(file)) throw new IOException($"no installed game at {gameDir} to read its version from: {file} not found");
        var found = pattern.Matches(File.ReadAllText(file, Encoding.Latin1)).Select(m => m.Groups["v"].Value).Distinct().ToList();
        return found is [var version] ? version
            : throw new IOException($"expected one game version in {file}, found {(found.Count == 0 ? "none" : string.Join(", ", found))}");
    }

    public sealed record Label(string File, int Line, string Declared);

    /// <summary>
    /// The game version labels in each file, or, for a folder, in its README and INSTALL files and its JSON files, below
    /// it and skipping build output, caches and hidden folders. A label is a <c>gameVersion</c> key (a modinfo field, a
    /// NOMNOM manifest entry, a PowerShell hashtable), "Nuclear Option 0.34.6" or "game version 0.34.6", always with
    /// three numbers: "expect Nuclear Option 0.35 to break it" names a future version, not the one a release declares,
    /// and a template's placeholder in place of a version is no label.
    /// </summary>
    public static List<Label> FindLabels(IEnumerable<string> paths)
    {
        var labels = new List<Label>();
        foreach (string path in paths)
        {
            var files = Directory.Exists(path) ? LabelFiles(path) : File.Exists(path) ? [path] : throw new IOException($"{Path.GetFullPath(path)} not found");
            foreach (string file in files)
            {
                string text = File.ReadAllText(file);
                labels.AddRange(LabelPattern().Matches(text).Select(m => new Label(file, text.AsSpan(0, m.Index).Count('\n') + 1, m.Groups["v"].Value)));
            }
        }
        return labels;
    }

    static readonly HashSet<string> SkippedFolders = new(["bin", "obj", "node_modules", "Library", "Temp", "Logs"], StringComparer.OrdinalIgnoreCase);

    /// <summary>A hidden folder, a symbolic link or junction (which can loop back or lead into another project) and a build or cache folder are not searched; another reparse point, a cloud placeholder, is.</summary>
    static bool Searched(string folder) => Path.GetFileName(folder) is var name && !name.StartsWith('.') && !SkippedFolders.Contains(name)
        && (File.GetAttributes(folder) & FileAttributes.Hidden) == 0 && new DirectoryInfo(folder).LinkTarget is null;

    static IEnumerable<string> LabelFiles(string folder) =>
        Directory.EnumerateFiles(folder).Where(f => Path.GetFileNameWithoutExtension(f).ToUpperInvariant() is "README" or "INSTALL"
                || Path.GetExtension(f).ToLowerInvariant() is ".json" or ".jsonc")
            .Order(StringComparer.Ordinal)
            .Concat(Directory.EnumerateDirectories(folder).Where(Searched)
                .Order(StringComparer.Ordinal).SelectMany(LabelFiles));

    /// <summary>Prints each label against the installed version; exit 0 when every one matches, 1 on a mismatch, 2 when none is found.</summary>
    public static int Check(string installed, IReadOnlyList<string> paths, TextWriter output)
    {
        var labels = FindLabels(paths);
        if (labels.Count == 0)
        {
            output.WriteLine($"no game version label in {string.Join(", ", paths)}: nothing was checked");
            return 2;
        }
        int wrong = 0;
        foreach (var label in labels)
        {
            bool match = label.Declared == installed;
            wrong += match ? 0 : 1;
            output.WriteLine($"{(match ? "ok      " : "MISMATCH")} {label.File}:{label.Line} declares {label.Declared}");
        }
        output.WriteLine(wrong == 0 ? $"game {installed}: all {labels.Count} labels match"
            : $"game {installed}: {wrong} of {labels.Count} labels declare another game version; set them to {installed} from no-agentic game-version, never by hand");
        return wrong == 0 ? 0 : 1;
    }

    [GeneratedRegex(@"(?<![\d.])(?<v>0\.\d+\.\d+)(?![\d.])")]
    private static partial Regex InstalledVersionText();

    [GeneratedRegex(@"Early Access Version (?<v>0\.\d+\.\d+)(?![\d.])")]
    private static partial Regex MenuVersionText();

    [GeneratedRegex(@"(?<!\w)gameVersion[""']?[ \t]*[:=](?:[ \t]*\r?\n)?[ \t]*[""'](?<v>\d+\.\d+\.\d+)[""']|Nuclear Option(?: Early Access)?(?:[ \t]+|[ \t]*\r?\n[ \t]*)`?v?(?<v>\d+\.\d+\.\d+)|game version[ \t:=*|]*(?:\r?\n[ \t]*)?`?v?(?<v>\d+\.\d+\.\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex LabelPattern();
}
