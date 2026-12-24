using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace NoAgenticFramework.Runner;

internal static class RunnerDiagnostics
{
    static readonly string AssemblyPath = typeof(RunnerDiagnostics).Assembly.Location;
    static readonly string RunningHash = Hash(AssemblyPath);
    static readonly DateTime RunningWritten = File.GetLastWriteTimeUtc(AssemblyPath);
    /// <summary>The package version, then <c>+</c> and the commit when the SDK built it from a git checkout.</summary>
    static readonly string Informational = typeof(RunnerDiagnostics).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
    internal static string Version => Informational.Split('+')[0];
    internal static string? Commit => Informational.Split('+') is [_, var commit] ? commit : null;
    static readonly string FrameworkDll = Path.Combine(AppContext.BaseDirectory, "plugin", "NoAgenticFramework.dll");

    /// <summary>The bundled plugin's own <c>[BepInPlugin]</c> version, or null when the tool has no plugin beside it.</summary>
    internal static string? PluginVersion(string dll) => File.Exists(dll)
        ? Profile.PluginIds(dll).FirstOrDefault(p => p.Guid == NoAgenticFramework.Shared.Protocol.PluginGuid)?.Version : null;

    internal static string VersionLine(string version, string? plugin, string? commit) =>
        $"no-agentic {version}, plugin {plugin ?? "missing"}" + (commit is null ? "" : $", commit {commit}");

    internal static string VersionLine() => VersionLine(Version, PluginVersion(FrameworkDll), Commit);
    static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    internal static bool InstalledNewer(string hash, DateTime written, string runningHash, DateTime runningWritten) => hash != runningHash && written >= runningWritten;

    internal static JsonObject Identity()
    {
        var result = new JsonObject { ["version"] = Version, ["commit"] = Commit, ["path"] = AssemblyPath, ["sha256"] = RunningHash };
        try
        {
            var tools = new DirectoryInfo(Path.GetDirectoryName(AssemblyPath)!);
            while (tools is not null && !(tools.Name == "tools" && tools.Parent?.Name == ".cache")) tools = tools.Parent;
            string store = Path.Combine(tools?.FullName ?? Path.Combine(Directory.GetCurrentDirectory(), ".cache", "tools"), ".store");
            string? installed = Directory.Exists(store) ? Directory.EnumerateFiles(store, Path.GetFileName(AssemblyPath), SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() : null;
            result["installed_path"] = installed;
            result["installed_newer"] = installed is null ? null : InstalledNewer(Hash(installed), File.GetLastWriteTimeUtc(installed), RunningHash, RunningWritten);
            if (result["installed_newer"]?.GetValue<bool>() == true) result["notice"] = "The installed .cache/tools runner is newer. Reconnect the MCP server to use it.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { result["installed_error"] = e.Message; }
        return result;
    }

    internal static JsonObject Status(string? folder = null)
    {
        var marker = Session.ReadMarker();
        var last = marker is null ? Session.ReadLast() : null;
        var shared = SharedPc.Runs(marker);
        var mine = shared.FirstOrDefault(r => SameFolder(folder ?? Directory.GetCurrentDirectory(), folder is null ? r.Marker.StartedIn : r.Marker.Run));
        bool live = mine?.Live ?? (shared.Count > 0 ? shared.Any(r => r.Live) : marker is not null && marker.Pids.Concat(Session.BatchGames(marker.Run)).Any(Session.GameAlive));
        marker = mine?.Marker ?? marker;
        folder ??= marker?.Run ?? last?.Run;
        string runs = Path.Combine(Directory.GetCurrentDirectory(), ".agentic", "runs");
        folder ??= Directory.Exists(runs) ? Directory.EnumerateDirectories(runs).OrderDescending().FirstOrDefault() : null;
        JsonObject? record = null;
        if (folder is not null)
        {
            string path = Path.Combine(folder, Runs.Record);
            if (File.Exists(path)) record = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            else if (File.Exists(path = Path.Combine(folder, BatchRun.Summary)))
            {
                try
                {
                    using var summary = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    record = JsonNode.Parse(summary) as JsonObject;
                }
                catch (System.Text.Json.JsonException) { record = null; }
            }
        }
        var status = Describe(marker, live, folder, record, last);
        if (shared.Count > 0)
        {
            status["shared_runs"] = new JsonArray(shared.Select(r => (JsonNode)new JsonObject
            {
                ["live"] = r.Live, ["kind"] = r.Marker.Kind, ["pid"] = r.Marker.GamePid, ["run"] = r.Marker.Run, ["started_in"] = r.Marker.StartedIn,
            }).ToArray());
        }

        return status;
    }

    /// <summary>A run folder named relatively or in another case is the same folder on Windows.</summary>
    internal static bool SameFolder(string a, string? b) => b is not null && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// <paramref name="last"/> is the marker of the session that ended last, read only when no session is open: it names the
    /// command, command folder and runner of the selected run when it is that run's.
    /// </summary>
    internal static JsonObject Describe(SessionMarker? marker, bool live, string? folder, JsonObject? record, SessionMarker? last = null)
    {
        // The session marker describes the selected run only when it names that folder; another session is reported beside it.
        var own = marker is not null && SameFolder(marker.Run, folder) ? marker : null;
        var owner = own ?? (last is not null && SameFolder(last.Run, folder) ? last : null);
        bool ownLive = own is not null && live;
        var restore = record?["restore"] as JsonObject;
        bool? complete = restore is null ? null : own is null && restore["skipped"] is null
            && restore["completed"]?.GetValue<bool>() != false
            && restore["prefs_differ"] is JsonArray { Count: 0 } && restore["missions_match"]?.GetValue<bool>() == true;
        var result = new JsonObject
        {
            ["live"] = ownLive, ["pid"] = own is null ? record?["pid"]?.DeepClone() : JsonValue.Create(own.GamePid), ["run"] = folder, ["kind"] = own?.Kind ?? record?["launch_kind"]?.GetValue<string>(),
            ["command"] = owner?.Command, ["command_folder"] = owner?.CommandFolder, ["session_runner"] = owner?.Runner,
            ["tier"] = record?["tier"]?.DeepClone(), ["input"] = record?["input"]?.DeepClone(),
            ["launch_args"] = record?["args"]?.DeepClone(), ["launched_by"] = record?["launched_by"]?.DeepClone(), ["game_args"] = record?["game_args"]?.DeepClone(),
            ["games"] = record?["games"]?.DeepClone(), ["share"] = record?["share"]?.DeepClone(),
            ["restore_pending"] = own is not null && !live,
            ["restore_completed"] = complete, ["restore"] = restore?.DeepClone(), ["runner"] = Identity(),
        };
        if (marker is not null && own is null)
        {
            result["other_session"] = new JsonObject
            {
                ["live"] = live, ["pid"] = marker.GamePid, ["run"] = marker.Run, ["kind"] = marker.Kind,
                ["command"] = marker.Command, ["command_folder"] = marker.CommandFolder, ["session_runner"] = marker.Runner,
            };
        }

        return result;
    }

    /// <summary>
    /// Doctor's build id line. A game copy outside a Steam library has no manifest, and runs there record the build hash alone,
    /// so a missing manifest is no launch blocker, nor is a missing or empty hash file beside it. A manifest that is there but
    /// can't be read or yields no build id still blocks: the read tells a missing file from a denied one, which File.Exists can't.
    /// </summary>
    internal static string BuildIdProbe(string install)
    {
        string hashFile = Path.Combine(install, "build-hash.txt");
        try { using var _ = File.OpenRead(Game.ManifestPath(install)); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            bool hashed = File.Exists(hashFile) && File.ReadAllText(hashFile).Trim().Length > 0;
            return $"{Game.Build(install)}: no Steam manifest, as for a game folder outside a Steam library; runs record "
                + (hashed ? "the build hash only" : "neither build id nor build hash");
        }
        string build = Game.Build(install);
        if (build.StartsWith("unknown", StringComparison.Ordinal)) throw new IOException($"build id unavailable: {build}");
        return $"{build}; hash file {hashFile}";
    }

    /// <summary>
    /// Asks Windows for the right to add a folder to <paramref name="folder"/> without adding one. A launch creates a missing
    /// folder with the ones above it, so then the nearest folder that exists must give the right. The trailing separator refuses
    /// a file of that name, and Directory.Exists tells a link whose target is gone, which a launch can't create, from a missing folder.
    /// </summary>
    internal static string AddFolderProbe(string folder)
    {
        for (string at = folder; ; at = Path.GetDirectoryName(at)!)
        {
            using var handle = CreateFile(at + Path.DirectorySeparatorChar, FileAddSubdirectory, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, FileFlagBackupSemantics, IntPtr.Zero);
            int error = Marshal.GetLastWin32Error();
            if (!handle.IsInvalid) return at == folder ? "a folder can be added" : $"missing, and a launch can create it in {at}";
            if (error is not (ErrorFileNotFound or ErrorPathNotFound) || Directory.Exists(at) || Path.GetDirectoryName(at) is null)
                throw new IOException($"can't add a folder to {at}: {new Win32Exception(error).Message}");
        }
    }

    const uint FileAddSubdirectory = 0x4, FileFlagBackupSemantics = 0x02000000;
    const int ErrorFileNotFound = 2, ErrorPathNotFound = 3;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFileW", SetLastError = true)]
    static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);

    internal static int Doctor(string? gameDir)
    {
        int blocked = 0;
        void Check(string path, Func<string> probe)
        {
            try { Console.WriteLine($"ok: {path}: {probe()}"); }
            catch (Exception e) { blocked++; Console.WriteLine($"blocked: {path}: {e.GetType().Name}: {e.Message}"); }
        }
        Check(Session.LockPath, () => { using var held = Session.OpenLock(); return "lock taken and released"; });
        Check($@"HKCU\{Game.PrefsKey}", () =>
        {
            int values = Game.ReadPlayerPrefs().Count;
            using var key = Registry.CurrentUser.OpenSubKey(Game.PrefsKey, writable: true) ?? throw new HarnessException("the key does not open for writing");
            return $"{values} values read, and the key opens for writing";
        });
        string? install = null;
        Check(gameDir ?? Environment.GetEnvironmentVariable("NUCLEAR_OPTION_DIR") ?? @"HKCU\Software\Valve\Steam (Steam library lookup)", () =>
        {
            install = Game.FindGameDir(gameDir);
            _ = Directory.EnumerateFileSystemEntries(install).ToList();
            return install;
        });
        Check(install is null ? "BepInEx/core/BepInEx.dll (game lookup blocked)" : Path.Combine(install, "BepInEx", "core", "BepInEx.dll"), () =>
        {
            if (install is null) throw new IOException("game folder not found");
            string path = Path.Combine(install, "BepInEx", "core", "BepInEx.dll");
            var version = AssemblyName.GetAssemblyName(path).Version;
            if (version is null || version < new Version(5, 4, 22) || version.Major != 5) throw new IOException($"BepInEx {version}; requires 5.4.22 or later in version 5");
            _ = File.ReadAllBytes(Path.Combine(install, "BepInEx", "core", "BepInEx.Preloader.dll"));
            string config = Path.Combine(install, "doorstop_config.ini");
            if (!File.ReadAllText(config).Contains("target_assembly", StringComparison.Ordinal)) throw new IOException($"{config}: Doorstop 4 target_assembly missing");
            return version.ToString();
        });
        Check(Game.MissionsDir, () => AddFolderProbe(Game.MissionsDir));
        Check("Windows session", () =>
        {
            using var self = Process.GetCurrentProcess();
            return Game.DesktopSessionProblem(self.SessionId) is { } problem ? throw new IOException(problem) : $"session {self.SessionId}";
        });
        Check("process: NuclearOption.exe", () =>
        {
            var games = Process.GetProcessesByName("NuclearOption");
            try { return games.Length == 0 ? "not running" : throw new IOException($"already running (pid {string.Join(", ", games.Select(p => p.Id))}); one game at a time"); }
            finally { Array.ForEach(games, p => p.Dispose()); }
        });
        // Only the live tier refuses an install BepInEx never ran (Profile.cs); clean and mirror run without its config folder.
        Check(install is null ? "BepInEx/config (game lookup blocked)" : Path.Combine(install, "BepInEx", "config"), () =>
            install is null ? throw new IOException("game folder not found")
                : Directory.Exists(Path.Combine(install, "BepInEx", "config")) ? "present"
                : "missing, so BepInEx has never run here: clean and mirror still work; live needs the game started once with BepInEx");
        Check("process: steam.exe", () =>
        {
            var steam = Process.GetProcessesByName("steam");
            try { return steam.Length > 0 ? string.Join(", ", steam.Select(p => $"pid {p.Id} ({p.MainModule?.FileName})")) : throw new IOException("Steam is not running"); }
            finally { Array.ForEach(steam, p => p.Dispose()); }
        });
        Check(install is null ? "appmanifest_2168680.acf (game lookup blocked)" : Game.ManifestPath(install), () =>
            install is null ? throw new IOException("game folder not found") : BuildIdProbe(install));
        return blocked == 0 ? 0 : 2;
    }
}
