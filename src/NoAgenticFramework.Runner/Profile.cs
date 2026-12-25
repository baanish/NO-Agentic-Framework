using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// A plugins entry (decision 9): a build folder, <c>installed:&lt;id&gt;</c>, or a content addon with no plugin of its own,
/// which its <see cref="Host"/> loads and which registers <see cref="Keys"/>. <see cref="Source"/> names it in messages and
/// the story. Once placed for the run, <see cref="Folder"/> is where it loads from and <see cref="Plugins"/> what its DLLs
/// declare.
/// </summary>
public sealed record PluginEntry(string Source, string Location, bool Installed = false, string Host = "", IReadOnlyList<string>? Keys = null)
{
    public string Folder { get; init; } = "";
    public IReadOnlyList<PluginId> Plugins { get; init; } = new List<PluginId>();

    [JsonIgnore]
    public bool IsContent => Keys is not null;

    /// <summary>
    /// The setup reason when a plugin loaded elsewhere shares a GUID with this entry, else null.
    /// </summary>
    public string? ShadowedBy(IEnumerable<(string Guid, string Version, string Path)> loaded) => loaded
        .Join(Plugins, l => l.Guid, p => p.Guid, (l, p) => $"{Source} is shadowed by {l.Path}, which loaded instead with the same GUID {p.Guid} ({l.Version}; the build has {p.Version})")
        .FirstOrDefault();
}

/// <summary>A plugin a DLL declares with <c>[BepInPlugin]</c>.</summary>
public sealed record PluginId(string Guid, string Version);

/// <summary>
/// An installed plugins folder, or a copy of the framework in one, the mirror left out: the entry that replaces it, and the
/// GUID they share with each side's version; for a content addon, no GUID and each side's file.
/// </summary>
public sealed record PluginSwap(string By, string Guid, string InstalledVersion, string BuildVersion);

/// <summary>What <see cref="Profile.Build"/> put in the profile, or <see cref="LiveInstall.Prepare"/> wrote into the install, for run.json.</summary>
public sealed record ProfileContents(
    List<PluginEntry> Entries,
    List<string> Mirrored,
    SortedDictionary<string, PluginSwap> Replaced,
    SortedDictionary<string, string> Outputs,
    List<string> Written);

/// <summary>
/// The throwaway BepInEx profile Doorstop roots BepInEx in (decision 9), so the install's plugins, config and logs are
/// never touched. <c>clean</c>: BepInEx core from the install, the framework, and the plugins under test. <c>mirror</c>:
/// also every enabled plugin and every config file from the install, with each build swapped in for its installed copy.
/// <c>live</c> builds no profile (<see cref="LiveInstall"/>).
/// </summary>
public static class Profile
{
    public const string Clean = "clean", Mirror = "mirror", Live = "live";

    // Without HideManagerGameObject the game destroys BepInEx's manager object during boot, and plugins never run a frame.
    // Unity's log goes into LogOutput.log too, so the built-in log check sees exceptions from every plugin's start. The ready
    // reply's discovered list reads the chainloader's type cache, which BepInEx skips with caching off; without it a missing
    // dependency would read as a broken build.
    static readonly (string Section, string Key, string Value)[] FrameworkSettings =
    {
        ("Caching", "EnableAssemblyCache", "true"),
        ("Chainloader", "HideManagerGameObject", "true"),
        ("Logging", "UnityLogListening", "true"),
        ("Logging.Console", "Enabled", "false"),
        ("Logging.Disk", "Enabled", "true"),
        ("Logging.Disk", "WriteUnityLog", "true"),
        ("Logging.Disk", "LogLevels", "Fatal, Error, Warning, Message, Info"),
    };

    /// <summary>
    /// Mods known to write outside BepInEx, and the config key that says where. Each is pointed into the run folder in every
    /// tier, a config file written if the profile has none, so a mod under test with its default path is covered too.
    /// </summary>
    static readonly (string Mod, string ConfigFile, string Section, string Key)[] KnownOutputs =
    {
        ("NOBlackBox", "xyz.KopterBuzz.NOBlackBox.cfg", "General Settings", "OutputPath"),
    };

    public static string BepInExDir(string runDir) => Path.Combine(runDir, "profile", "BepInEx");

    public static string LogOutput(string runDir) => Path.Combine(BepInExDir(runDir), "LogOutput.log");

    /// <summary>Builds the profile for <paramref name="tier"/>, with the scenario's <paramref name="settings"/> written over the configs it holds.</summary>
    public static ProfileContents Build(string runDir, string gameDir, string frameworkDll, IReadOnlyList<PluginEntry> entries, string tier,
        IReadOnlyList<ConfigSetting> settings)
    {
        if (ContentErrors(entries).FirstOrDefault() is { } duplicate)
        {
            throw new HarnessException(duplicate);
        }

        string bep = BepInExDir(runDir), plugins = Path.Combine(bep, "plugins"), config = Path.Combine(bep, "config");
        string installed = Path.Combine(gameDir, "BepInEx");
        CopyTree(Path.Combine(installed, "core"), Path.Combine(bep, "core"));
        Directory.CreateDirectory(config);
        Directory.CreateDirectory(plugins);

        // A build replaces each installed folder holding a plugin with the same GUID as one of its own, sidecar files and all;
        // so does the framework, should a copy of it be installed. A library DLL (Newtonsoft.Json.dll) declares no plugin, so
        // it never swaps a folder. An installed: entry copies its own folder below. disabledPlugins is never mirrored: those
        // were disabled on purpose, and load only when an entry names one. A content entry's addon, installed and enabled,
        // would load twice, and Blueprinter skips a duplicate bundle on a version tie and keeps the newer otherwise, so the
        // installed folder holding it is left out as a build's is. A mod's folder that carries a copy of the framework keeps the
        // mod and loses only the copy: the player can't rebuild that mod, and without it the run would not test their stack.
        var declared = entries.ToDictionary(e => e, e => e.IsContent ? new List<PluginId>() : Declared(e.Location));
        var mirrored = new List<string>();
        var replaced = new SortedDictionary<string, PluginSwap>(StringComparer.OrdinalIgnoreCase);
        if (tier == Mirror)
        {
            // BepInEx makes plugins/ and config/ on its first run, so an install it never ran mirrors an empty stack.
            var builds = declared.SelectMany(d => d.Value.Select(id => (Id: id, By: d.Key.Source)))
                .Append((Id: new PluginId(Protocol.PluginGuid, Protocol.PluginVersion), By: "the framework"))
                .ToList();
            string installedPlugins = Path.Combine(installed, "plugins"), installedConfig = Path.Combine(installed, "config");
            foreach (var item in (Directory.Exists(installedPlugins) ? Directory.GetFileSystemEntries(installedPlugins) : []).Order(StringComparer.OrdinalIgnoreCase)
                .Where(item => !entries.Any(e => e.Installed && e.Location.Equals(item, StringComparison.OrdinalIgnoreCase))))
            {
                var dlls = Directory.Exists(item) ? Directory.GetFiles(item, "*.dll", SearchOption.AllDirectories) : new[] { item };
                var copies = Directory.Exists(item) ? FrameworkCopies(item) : [];
                bool bundled = copies.Length > 0 && dlls.Except(copies).SelectMany(PluginIds).Any();
                var swap = dlls.Except(bundled ? copies : []).SelectMany(PluginIds).Join(builds, i => i.Guid, b => b.Id.Guid, (i, b) => new PluginSwap(b.By, i.Guid, i.Version, b.Id.Version)).FirstOrDefault()
                    ?? entries.Where(e => e.IsContent).SelectMany(e => (Directory.Exists(item) ? Directory.GetFiles(item, "*", SearchOption.AllDirectories) : new[] { item })
                        .Where(f => AddonName(f).Equals(AddonName(e.Location), StringComparison.OrdinalIgnoreCase))
                        .Select(f => new PluginSwap(e.Source, "", Path.GetFileName(f), Path.GetFileName(e.Location)))).FirstOrDefault();
                string name = Path.GetFileName(item);
                if (swap is not null)
                {
                    replaced[name] = swap;
                }
                else
                {
                    Copy(item, Path.Combine(plugins, name));
                    mirrored.Add(name);
                    foreach (string copy in bundled ? copies : [])
                    {
                        string file = Path.GetRelativePath(installedPlugins, copy);
                        File.SetAttributes(Path.Combine(plugins, file), FileAttributes.Normal);
                        File.Delete(Path.Combine(plugins, file));
                        replaced[file.Replace('\\', '/')] = new PluginSwap("the framework", Protocol.PluginGuid, PluginIds(copy).FirstOrDefault()?.Version ?? "unknown", Protocol.PluginVersion);
                    }
                }
            }

            if (Directory.Exists(installedConfig))
            {
                CopyTree(installedConfig, config);
            }
        }

        Copy(frameworkDll, Path.Combine(plugins, "NoAgenticFramework", Path.GetFileName(frameworkDll)));
        var placed = new List<PluginEntry>();
        foreach (var entry in entries)
        {
            // An installed folder keeps its name. A build is named after the DLL carrying [BepInPlugin], since a build folder
            // is usually bin/Release/netstandard2.1 and may ship libraries that sort first; after the first DLL when none
            // declares a plugin. A content file goes at the top of plugins, which Blueprinter scans whole.
            string name = entry.IsContent || entry.Installed ? Path.GetFileName(entry.Location)
                : Path.GetFileNameWithoutExtension(Directory.GetFiles(entry.Location, "*.dll").Order(StringComparer.OrdinalIgnoreCase).OrderBy(dll => PluginIds(dll).Count == 0).First());
            string target = Path.Combine(plugins, name);
            if (Directory.Exists(target) || File.Exists(target))
            {
                throw new HarnessException(mirrored.Contains(name, StringComparer.OrdinalIgnoreCase)
                    ? $"the install's plugins/{name} holds no plugin with a GUID from {entry.Source}, so the entry can't replace it and can't share its name"
                    : $"two plugins entries both copy to plugins/{name}");
            }

            Copy(entry.Location, target);
            placed.Add(entry with { Folder = target, Plugins = declared[entry] });
        }

        return new ProfileContents(placed, mirrored, replaced, WriteConfig(config, runDir, settings), new());
    }

    /// <summary>A content file's name with the version after its last <c>_</c> left out: one addon at any version (baanish-armory.nobp).</summary>
    static string AddonName(string file)
    {
        string name = Path.GetFileNameWithoutExtension(file);
        return (name.Contains('_') ? name[..name.LastIndexOf('_')] : name) + Path.GetExtension(file);
    }

    public static List<string> ContentErrors(IEnumerable<PluginEntry> entries)
    {
        var seen = new Dictionary<string, (string Entry, string File)>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        var all = entries.ToList();
        var extensions = all.Where(e => e.IsContent).Select(e => Path.GetExtension(e.Location)).Append(".nobp").ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in all)
        {
            var files = entry.IsContent ? new[] { entry.Location }
                : Directory.GetFiles(entry.Location, "*", SearchOption.AllDirectories).Where(f => extensions.Contains(Path.GetExtension(f)));
            foreach (string file in files)
            {
                string key = AddonName(file);
                if (seen.TryGetValue(key, out var previous))
                {
                    errors.Add($"content bundle is reachable through both {previous.Entry} ({previous.File}) and {entry.Source} ({file}); list it once");
                }
                else
                {
                    seen[key] = (entry.Source, file);
                }
            }
        }

        return errors;
    }

    /// <summary>
    /// The copies of the framework's DLL in <paramref name="folder"/>, at any depth, which a build makes when its project
    /// references the framework without <c>Private="false"</c>. Beside the run's own framework one is a second assembly of the
    /// same name, and a mod's reference, lookup or patch can reach whichever of the two is idle.
    /// </summary>
    internal static string[] FrameworkCopies(string folder) => Directory.GetFiles(folder, "NoAgenticFramework.dll", SearchOption.AllDirectories);

    /// <summary>The plugins every DLL in <paramref name="folder"/> declares, at any depth, as BepInEx scans a plugins folder.</summary>
    public static List<PluginId> Declared(string folder) => Directory.GetFiles(folder, "*.dll", SearchOption.AllDirectories).SelectMany(PluginIds).ToList();

    /// <summary>
    /// The config the framework writes into <paramref name="config"/> in every tier: its own BepInEx.cfg keys, the scenario's
    /// seeds, and each known output path pointed into the run folder. Returns those output folders by mod.
    /// </summary>
    internal static SortedDictionary<string, string> WriteConfig(string config, string runDir, IReadOnlyList<ConfigSetting> settings)
    {
        void Set(string file, string section, string key, string value)
        {
            string path = Path.Combine(config, file);
            File.WriteAllText(path, Cfg.Set(File.Exists(path) ? File.ReadAllText(path) : "", section, key, value));
        }

        foreach (var (section, key, value) in FrameworkSettings)
        {
            Set("BepInEx.cfg", section, key, value);
        }

        // BepInEx reads the file as the plugin's ConfigFile is made, so a seeded key is the value its first Bind returns.
        foreach (var setting in settings)
        {
            Set(ConfigFile(setting.Guid), setting.Section, setting.Key, setting.Value);
        }

        var outputs = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (mod, file, section, key) in KnownOutputs)
        {
            outputs[mod] = Directory.CreateDirectory(Path.Combine(runDir, "outputs", mod)).FullName;
            Set(file, section, key, outputs[mod].Replace('\\', '/') + "/");
        }

        return outputs;
    }

    /// <summary>
    /// A plugin's config file, <c>&lt;guid&gt;.cfg</c> under config/. The GUID is joined to config/ as a path, and live deletes
    /// the files a run created there, so a GUID that isn't a plain file name (a separator, a character Windows refuses) would
    /// write, track or delete a file outside config/; it is refused.
    /// </summary>
    internal static string ConfigFile(string guid) => GuidError(guid) is { } why ? throw new HarnessException(why) : guid + ".cfg";

    internal static string? GuidError(string guid) =>
        guid.Trim().Length == 0 || guid.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || guid.IndexOfAny(new[] { '/', '\\' }) >= 0
            ? $"\"{guid}\" is not a plugin GUID: its config/<guid>.cfg would not be a file in config/" : null;

    /// <summary>
    /// The files under config/ a run writes, which live lists before it writes them into the install: those
    /// <see cref="WriteConfig"/> writes, and the config of each plugin <paramref name="guids"/> names (seeded or set by a
    /// config step, which BepInEx saves on every set).
    /// </summary>
    internal static IEnumerable<string> ConfigFiles(IEnumerable<string> guids) =>
        guids.Select(ConfigFile).Concat(KnownOutputs.Select(o => o.ConfigFile)).Prepend("BepInEx.cfg").Distinct();

    /// <summary>
    /// The <c>[BepInPlugin]</c> GUID and version of each plugin a DLL declares, read from its metadata without loading it,
    /// which is where BepInEx's own scan finds them. None for a library DLL or a file that isn't an assembly.
    /// </summary>
    public static List<PluginId> PluginIds(string dll)
    {
        var ids = new List<PluginId>();
        try
        {
            using var pe = new PEReader(File.OpenRead(dll));
            if (!pe.HasMetadata)
            {
                return ids;
            }

            var md = pe.GetMetadataReader();
            foreach (var attribute in md.CustomAttributes.Select(md.GetCustomAttribute))
            {
                if (attribute.Constructor.Kind == HandleKind.MemberReference
                    && md.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent is { Kind: HandleKind.TypeReference } parent
                    && md.GetTypeReference((TypeReferenceHandle)parent) is var type
                    && md.GetString(type.Namespace) == "BepInEx" && md.GetString(type.Name) == "BepInPlugin")
                {
                    // The value blob: a 2-byte prolog, then the constructor's GUID, Name and Version strings.
                    var value = md.GetBlobReader(attribute.Value);
                    value.ReadUInt16();
                    string guid = value.ReadSerializedString() ?? "";
                    value.ReadSerializedString();
                    ids.Add(new PluginId(guid, value.ReadSerializedString() ?? ""));
                }
            }
        }
        catch (BadImageFormatException)
        {
            // Not an assembly, such as an error page a failed download saved as a .dll.
        }

        return ids;
    }

    /// <summary>
    /// The install's top-level plugin folders an <c>installed:&lt;id&gt;</c> entry can name, BepInEx/plugins first, then
    /// disabledPlugins: each keyed by its NOMM meta.json <c>id</c> where it has one (the same on every PC), else by its name.
    /// </summary>
    public static List<(string Id, string Folder)> Installed(string gameDir) => new[] { "plugins", "disabledPlugins" }
        .Select(d => Path.Combine(gameDir, "BepInEx", d)).Where(Directory.Exists)
        .SelectMany(d => Directory.GetDirectories(d).Order(StringComparer.OrdinalIgnoreCase))
        .Select(folder => (MetaId(folder) ?? Path.GetFileName(folder), folder)).ToList();

    static string? MetaId(string folder)
    {
        try
        {
            using var meta = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "meta.json")));
            return meta.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    internal static void Copy(string from, string to)
    {
        if (Directory.Exists(from))
        {
            CopyTree(from, to);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(from, to);
    }

    static void CopyTree(string from, string to)
    {
        foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        }

        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
        }
    }
}

/// <summary>
/// The live tier (decision 9): the install runs as it is, with the framework added to its plugins for the run. Before the
/// install changes, <see cref="Prepare"/> copies its LogOutput.log, config/ and cache/ into &lt;run&gt;/snapshot/ and lists in
/// &lt;run&gt;/live.json each file it will create there; <see cref="Restore"/>, at the run's end or in the next command's
/// recovery, puts back every snapshotted file that differs, deletes the files the run created, and checks the result.
/// </summary>
public static class LiveInstall
{
    internal const string Created = "live.json";
    const string SnapshotFiles = "snapshot.json";
    static readonly string[] Snapshotted = { Runs.LogOutput, "config", "cache" };
    static readonly string FrameworkFolder = Path.Combine("plugins", "NoAgenticFramework"), Framework = Path.Combine(FrameworkFolder, "NoAgenticFramework.dll");

    internal static bool SnapshotComplete(string runDir) => LostFiles(runDir) is { Count: 0 };

    /// <summary>The snapshotted files no longer in the run's snapshot/; null when that folder, live.json or snapshot.json is gone or unreadable.</summary>
    static List<string>? LostFiles(string runDir)
    {
        if (!File.Exists(Path.Combine(runDir, Created)) || !Directory.Exists(Path.Combine(runDir, "snapshot"))) return null;
        try
        {
            return JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(runDir, SnapshotFiles)))
                ?.Where(file => !File.Exists(Path.Combine(runDir, "snapshot", file))).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// What in the install's BepInEx a finished restore could not put back or check because the snapshot isn't whole, for a
    /// person to look at; null when it is whole, or when the run wrote nothing into the install. With <paramref name="takeLog"/>
    /// false the install's LogOutput.log is a hand play's, so its lost snapshot doesn't matter. <paramref name="launched"/> says
    /// the run launched its game, so it did write into the install, whatever is left to show it.
    /// </summary>
    internal static string? Unrestored(string runDir, string gameDir, bool takeLog, bool launched)
    {
        if (LostFiles(runDir) is { } lost)
        {
            var named = lost.Where(f => takeLog || !f.Equals(Runs.LogOutput, StringComparison.OrdinalIgnoreCase)).Select(f => f.Replace('\\', '/')).ToList();
            return named.Count == 0 ? null : string.Join(", ", named);
        }

        bool wrote = launched || (Directory.Exists(runDir) ? File.Exists(Path.Combine(runDir, Created)) || File.Exists(Path.Combine(runDir, SnapshotFiles))
            : Directory.Exists(Path.Combine(gameDir, "BepInEx", FrameworkFolder)));
        return wrote ? "plugins/NoAgenticFramework, config, cache and LogOutput.log" : null;
    }

    /// <summary>
    /// Snapshots the install, lists what it creates, then adds the framework and writes the config every tier gets.
    /// <paramref name="setGuids"/> are the plugins the scenario's config or slices steps set, whose config is the run's when it is new.
    /// </summary>
    public static ProfileContents Prepare(string runDir, string gameDir, string frameworkDll, IReadOnlyList<PluginEntry> entries, IReadOnlyList<ConfigSetting> settings,
        IEnumerable<string> setGuids)
    {
        string bep = Path.Combine(gameDir, "BepInEx"), snapshot = Path.Combine(runDir, "snapshot");
        if (Directory.Exists(Path.Combine(bep, FrameworkFolder)))
        {
            throw new HarnessException($"{Path.Combine(bep, FrameworkFolder)} already exists and no session owns it; remove it by hand");
        }

        if (!Directory.Exists(Path.Combine(bep, "config")))
        {
            throw new HarnessException($"{Path.Combine(bep, "config")} does not exist, so BepInEx has never run in this install; start the game once with BepInEx by hand");
        }

        foreach (var item in Snapshotted.Where(i => File.Exists(Path.Combine(bep, i)) || Directory.Exists(Path.Combine(bep, i))))
        {
            Profile.Copy(Path.Combine(bep, item), Path.Combine(snapshot, item));
        }

        var originals = Directory.EnumerateFiles(snapshot, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(snapshot, f));
        File.WriteAllText(Path.Combine(runDir, SnapshotFiles), JsonSerializer.Serialize(originals));

        // Listed before anything is written, so a run that dies at any point after leaves its recovery the files to delete. The
        // framework's settings turn the disk log on, so the log is the run's to remove when the install had none, and its own Keys
        // settings write its config.
        var written = Profile.ConfigFiles(settings.Select(s => s.Guid).Concat(setGuids).Append(Protocol.PluginGuid)).Select(f => Path.Combine("config", f)).Prepend(Framework).Append(Runs.LogOutput).ToList();
        File.WriteAllText(Path.Combine(runDir, Created), JsonSerializer.Serialize(written.Where(f => !File.Exists(Path.Combine(bep, f)))));
        Profile.Copy(frameworkDll, Path.Combine(bep, Framework));
        var outputs = Profile.WriteConfig(Path.Combine(bep, "config"), runDir, settings);
        var placed = entries.Select(e => e with { Folder = e.Location, Plugins = e.IsContent ? new List<PluginId>() : Profile.Declared(e.Location) }).ToList();
        return new ProfileContents(placed, new(), new(), outputs, written.Select(f => "BepInEx/" + f.Replace('\\', '/')).ToList());
    }

    /// <summary>
    /// Before a <c>call config</c> sets a value in a live launch session: lists the plugin's config as the run's to delete when
    /// neither snapshot.json nor live.json lists it, since BepInEx saves the value into it. A copy missing from snapshot/ may be
    /// a lost one, so it never makes the player's config the run's; with snapshot.json gone nothing is listed.
    /// </summary>
    public static void Track(string runDir, string guid)
    {
        string file = Path.Combine("config", Profile.ConfigFile(guid)), list = Path.Combine(runDir, Created), originals = Path.Combine(runDir, SnapshotFiles);
        if (File.Exists(list) && File.Exists(originals)
            && !JsonSerializer.Deserialize<List<string>>(File.ReadAllText(originals))!.Contains(file, StringComparer.OrdinalIgnoreCase)
            && JsonSerializer.Deserialize<List<string>>(File.ReadAllText(list))! is var created && !created.Contains(file, StringComparer.OrdinalIgnoreCase))
        {
            File.WriteAllText(list, JsonSerializer.Serialize(created.Append(file)));
        }
    }

    /// <summary>
    /// Copies the run's LogOutput.log into the run folder, then puts the install back as the snapshot holds it, one line per
    /// file: each snapshotted file that differs restored, each file the run created deleted, and the framework's folder with
    /// them; a file BepInEx or a mod created under config/ or cache/ meanwhile (a first-run config) is named and left, since
    /// the framework did not create it. With <paramref name="takeLog"/> false the game was played by hand since, so the
    /// install's LogOutput.log is that play's and is left alone. Throws when anything still differs, so the session stays for
    /// the next command to retry. Does nothing for a run that never finished its snapshot, since nothing in the install was
    /// written before it, and names what to check by hand when live.json is gone with the framework still installed. When the
    /// snapshot folder is gone, it deletes the framework's own DLL and leaves every other file, since a config live.json lists
    /// may hold what the player set since.
    /// </summary>
    public static List<string> Restore(string runDir, string gameDir, bool takeLog = true)
    {
        string bep = Path.Combine(gameDir, "BepInEx"), snapshot = Path.Combine(runDir, "snapshot"), list = Path.Combine(runDir, Created);
        var lines = new List<string>();
        if (!File.Exists(list))
        {
            // Prepare writes live.json before it copies the framework, so the framework without it is a run whose record is lost,
            // or a copy Prepare refused to touch.
            return Directory.Exists(Path.Combine(bep, FrameworkFolder))
                ? new() { $"{Path.Combine(bep, FrameworkFolder)} is in the install with no {list} to restore it from; check it by hand, with "
                    + "BepInEx/config/BepInEx.cfg, the scenario's seeded configs and NOBlackBox's OutputPath" }
                : lines;
        }

        string log = Path.Combine(bep, Runs.LogOutput), runLog = Path.Combine(runDir, Runs.LogOutput);
        if (takeLog && File.Exists(log) && !File.Exists(runLog))
        {
            KeepSessionLog(log, runLog, Path.Combine(snapshot, Runs.LogOutput), Path.Combine(bep, "config", "BepInEx.cfg"));
        }

        bool Ours(string file) => takeLog || !file.Equals(Runs.LogOutput, StringComparison.OrdinalIgnoreCase);
        bool kept = Directory.Exists(snapshot);
        var snapped = (kept ? Directory.GetFiles(snapshot, "*", SearchOption.AllDirectories) : []).Select(f => Path.GetRelativePath(snapshot, f)).Where(Ours).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var created = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(list))!.Where(f => kept ? Ours(f) : f == Framework).ToList();
        bool Differs(string file) => !File.Exists(Path.Combine(bep, file)) || !File.ReadAllBytes(Path.Combine(snapshot, file)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(bep, file)));
        foreach (var file in snapped.Where(Differs))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(bep, file))!);
            File.Copy(Path.Combine(snapshot, file), Path.Combine(bep, file), overwrite: true);
            lines.Add("restored BepInEx/" + file.Replace('\\', '/'));
        }

        foreach (var file in created.Where(f => File.Exists(Path.Combine(bep, f))))
        {
            File.Delete(Path.Combine(bep, file));
            lines.Add("removed BepInEx/" + file.Replace('\\', '/'));
        }

        string framework = Path.Combine(bep, FrameworkFolder);
        if (Directory.Exists(framework) && !Directory.EnumerateFileSystemEntries(framework).Any())
        {
            Directory.Delete(framework);
        }

        var lost = (LostFiles(runDir) ?? []).Where(Ours).ToList();
        lines.AddRange(lost.Select(f => $"could not restore BepInEx/{f.Replace('\\', '/')} (gone from the snapshot)"));
        var known = snapped.Concat(created).Concat(lost).ToHashSet(StringComparer.OrdinalIgnoreCase);
        lines.AddRange(new[] { "config", "cache" }.Select(d => Path.Combine(bep, d)).Where(Directory.Exists)
            .SelectMany(d => Directory.GetFiles(d, "*", SearchOption.AllDirectories)).Select(f => Path.GetRelativePath(bep, f)).Where(f => kept && !known.Contains(f))
            .Order(StringComparer.OrdinalIgnoreCase).Select(f => $"left BepInEx/{f.Replace('\\', '/')} (created during the run)"));

        var left = snapped.Where(Differs).Concat(created.Where(f => File.Exists(Path.Combine(bep, f)))).Append(Directory.Exists(framework) ? framework : null).OfType<string>().ToList();
        return left.Count == 0 ? lines : throw new HarnessException($"the install still differs from {snapshot} after the restore: {string.Join(", ", left)}");
    }

    /// <summary>
    /// Copies this session's part of the install's LogOutput.log to <paramref name="runLog"/>. With BepInEx's AppendLog on in
    /// <paramref name="cfg"/>, the install's config as the session ran with it (read before the restore puts it back), the
    /// game writes after the log the install already had, which <paramref name="before"/> holds, so the earlier sessions'
    /// errors would be judged as the run's: a log that starts with those bytes is copied from after them. With AppendLog off,
    /// or a log that doesn't start with them, BepInEx started the log fresh, and it is copied whole. Streamed, so a log of
    /// any size can't stop the restore, and moved into place once whole, so a failed copy leaves the next recovery to retry it.
    /// </summary>
    static void KeepSessionLog(string log, string runLog, string before, string cfg)
    {
        bool appends = File.Exists(before) && File.Exists(cfg) && bool.TryParse(Cfg.Get(File.ReadAllText(cfg), "Logging.Disk", "AppendLog"), out bool on) && on;
        using var from = File.OpenRead(log);
        if (appends)
        {
            byte[] earlier = File.ReadAllBytes(before), head = new byte[earlier.Length];
            if (from.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length || !head.AsSpan().SequenceEqual(earlier))
            {
                from.Position = 0;
            }
        }

        using (var to = File.Create(runLog + ".part"))
        {
            from.CopyTo(to);
        }

        File.Move(runLog + ".part", runLog);
    }
}

/// <summary>
/// Sets <c>key = value</c> in a BepInEx .cfg the way BepInEx's <c>ConfigFile.Reload</c> reads it: lines split as
/// <c>File.ReadAllLines</c> splits them and trimmed, <c>#</c> lines skipped, a line that starts with <c>[</c> and ends with
/// <c>]</c> opens a section (a stray <c>[x</c> line doesn't), any other line with <c>=</c> is a key in the open section,
/// and the last line for a key wins. Every other line stays as it was.
/// </summary>
public static class Cfg
{
    /// <summary>Sets every line BepInEx reads as the key; else adds it under the section's header, or the section at the end.</summary>
    public static string Set(string text, string section, string key, string value)
    {
        var lines = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None).ToList();
        var read = Read(lines).ToList();
        var matches = Enumerable.Range(0, lines.Count).Where(i => read[i].Section == section && read[i].Key == key).ToList();
        matches.ForEach(i => lines[i] = $"{key} = {value}");
        int header = lines.FindIndex(l => l.Trim() == $"[{section}]");
        if (matches.Count == 0 && header < 0)
        {
            return (text.TrimEnd().Length > 0 ? text.TrimEnd() + "\n\n" : "") + $"[{section}]\n{key} = {value}\n";
        }

        if (matches.Count == 0)
        {
            lines.Insert(header + 1, $"{key} = {value}");
        }

        return string.Join("\n", lines);
    }

    /// <summary>The value BepInEx reads for the key, the last line's when several set it, or null when none does.</summary>
    public static string? Get(string text, string section, string key)
    {
        var lines = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        return lines.Zip(Read(lines)).Where(l => l.Second.Section == section && l.Second.Key == key).Select(l => l.First.Split('=', 2)[1].Trim()).LastOrDefault();
    }

    /// <summary>Each line's section and key as Reload reads them; the key is null for a comment, a section header or a line without <c>=</c>.</summary>
    static IEnumerable<(string Section, string? Key)> Read(IEnumerable<string> lines)
    {
        string section = "";
        foreach (var raw in lines)
        {
            string line = raw.Trim();
            int eq = line.IndexOf('=');
            bool header = line.StartsWith('[') && line.EndsWith(']');
            section = header ? line[1..^1] : section;
            yield return header || line.StartsWith('#') || eq < 0 ? (section, null) : (section, line[..eq].Trim());
        }
    }
}
