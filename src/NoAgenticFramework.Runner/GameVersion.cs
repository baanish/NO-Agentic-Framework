using System.Text;
using System.Text.RegularExpressions;

namespace NoAgenticFramework.Runner;

/// <summary>
/// The installed game's version, read from its data files with no launch, and the game version labels a mod declares,
/// checked against it. The version is the one the main menu shows, which players and release notes name; it must share
/// its release with <c>Application.version</c>, the string the game writes to its log at start ("Nuclear Option 0.34.6
/// Starting at") and filters Steam lobbies by (<c>MainMenuResourceLoader</c>, <c>SteamLobby</c>). A running game can show
/// another one, since Blueprinter rewrites <c>Application.version</c> in memory, so both are read from the files, never
/// from a log.
/// </summary>
public static partial class GameVersion
{
    /// <summary>
    /// Unity stores <c>Application.version</c> as <c>PlayerSettings.bundleVersion</c> in
    /// <c>NuclearOption_Data/globalgamemanagers</c>, a whole string shaped like 0.x or 0.x.y behind its length (0.34.6, then
    /// 0.35 on Unity 6; the file's other version strings are Unity's own and two platform bundle versions of 1.0, and a 0.x
    /// inside other text is no version). The main menu's "Early Access Version 0.x" is text in a scene, <c>level0</c> up to
    /// 0.34.6 and <c>level1</c> from 0.35, that no game code writes, so every <c>level</c> file is searched. A hotfix can
    /// leave <c>Application.version</c> behind the menu in its patch level (0.34.1 against the menu's 0.34.2, 0.35 against
    /// 0.35.1), and then the menu's version is the label. Two that differ in more than the patch level are refused naming
    /// both rather than one picked. More than one version in either place, or none, is refused too: a game that reaches
    /// 1.0, or a file that gains a second version, needs these patterns looked at again.
    /// </summary>
    public static string Read(string gameDir)
    {
        string data = Path.Combine(gameDir, "NuclearOption_Data");
        string settingsFile = Path.Combine(data, "globalgamemanagers");
        var (settings, _) = One([settingsFile], settingsFile, InstalledVersionText(), gameDir);
        var scenes = Directory.Exists(data) ? Directory.EnumerateFiles(data, "level*").Where(f => SceneFile().IsMatch(Path.GetFileName(f))).Order(StringComparer.Ordinal).ToList() : [];
        var (menu, menuFile) = One(scenes, Path.Combine(data, "level*"), MenuVersionText(), gameDir);
        return Release(settings) == Release(menu) ? menu
            : throw new IOException($"the installed game disagrees with itself beyond a patch level: Application.version is {settings} (globalgamemanagers) but the main menu shows {menu} ({Path.GetFileName(menuFile)}); "
                + "find which one players and the mod catalog compare before a release names either");
    }

    static string Release(string version) => string.Join('.', version.Split('.').Take(2));

    static (string Version, string File) One(IReadOnlyList<string> files, string named, Regex pattern, string gameDir)
    {
        if (files.Count == 0 || !File.Exists(files[0])) throw new IOException($"no installed game at {gameDir} to read its version from: {named} not found");
        var found = files.SelectMany(file => pattern.Matches(File.ReadAllText(file, Encoding.Latin1))
                .Where(m => !m.Groups["len"].Success || m.Groups["len"].Value[0] == m.Groups["v"].Length)
                .Select(m => (Version: m.Groups["v"].Value, File: file)))
            .DistinctBy(f => f.Version).ToList();
        return found is [var version] ? version
            : throw new IOException($"expected one game version in {named}, found {(found.Count == 0 ? "none" : string.Join(", ", found.Select(f => f.Version)))}");
    }

    /// <summary>A label found in a file; <paramref name="Prose"/> when it is "Nuclear Option 0.x" text rather than a key or a "game version" field.</summary>
    public sealed record Label(string File, int Line, string Declared, bool Prose = false);

    /// <summary>
    /// The game version labels in each file, or, for a folder, in its README and INSTALL files and its JSON files, below
    /// it and skipping build output, caches and hidden folders. A label is a <c>gameVersion</c> key (a modinfo field, a
    /// NOMNOM manifest entry, a PowerShell hashtable), "Nuclear Option 0.35" or "game version 0.34.6", with two numbers or
    /// three, as the game names itself; a template's placeholder in place of a version is no label.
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
                labels.AddRange(LabelPattern().Matches(text).Select(m => new Label(file, text.AsSpan(0, m.Index).Count('\n') + 1, m.Groups["v"].Value, m.Groups["prose"].Success)));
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
        var labels = FindLabels(paths).Where(l => !(l.Prose && Newer(l.Declared, installed))).ToList();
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

    /// <summary>
    /// Prose naming a version after the installed one names a game still to come ("expect Nuclear Option 0.36 to break it"),
    /// not the one a release declares, so it is no label; a <c>gameVersion</c> key or a "game version" field naming one is a
    /// mismatch, and prose naming an older version is a stale label. 0.35 and 0.35.0 are the same version here.
    /// </summary>
    static bool Newer(string declared, string installed) =>
        Version.TryParse(Padded(declared), out var d) && Version.TryParse(Padded(installed), out var i) && d > i;

    static string Padded(string version) => version.Count(c => c == '.') == 1 ? version + ".0" : version;

    [GeneratedRegex(@"(?<len>[\x03-\x0f])\x00\x00\x00(?<v>0\.\d+(?:\.\d+)?)(?![\d.])")]
    private static partial Regex InstalledVersionText();

    [GeneratedRegex(@"Early Access Version (?<v>0\.\d+(?:\.\d+)?)(?![\d.])")]
    private static partial Regex MenuVersionText();

    [GeneratedRegex(@"^level\d+$")]
    private static partial Regex SceneFile();

    [GeneratedRegex(@"(?<!\w)gameVersion[""']?\s*[:=]\s*[""'](?<v>\d+\.\d+(?:\.\d+)?)[""']|(?<prose>Nuclear Option)(?: Early Access)?(?:[ \t]+|[ \t]*\r?\n[ \t]*)`?v?(?<v>\d+\.\d+(?:\.\d+)?)(?![\d.]*\d)|game version[:=*|#\s]*`?v?(?<v>\d+\.\d+(?:\.\d+)?)(?![\d.]*\d)", RegexOptions.IgnoreCase)]
    private static partial Regex LabelPattern();
}
