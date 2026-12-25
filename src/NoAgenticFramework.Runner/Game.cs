using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// Everything the runner does to the game and the PC outside the run folder: finding the install, preflight, the
/// temporary mission, launching and stopping the game by PID, and the whole-key PlayerPrefs snapshot and restore.
/// </summary>
public static partial class Game
{
    // The process, key and folder are fields so that the tests can put a stand-in in place of the player's.
    internal static string ProcessName = "NuclearOption";
    internal const string SteamAppId = "2168680";
    internal static string PrefsKey = @"Software\Shockfront\NuclearOption";
    internal static string SteamKey = @"HKEY_CURRENT_USER\Software\Valve\Steam";

    internal static string LocalLow = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "Shockfront", "NuclearOption");

    public static string MissionsDir => Path.Combine(LocalLow, "Missions");

    /// <summary>--game-dir, then NUCLEAR_OPTION_DIR, then every Steam library in libraryfolders.vdf.</summary>
    public static string FindGameDir(string? explicitDir)
    {
        string? given = explicitDir ?? Environment.GetEnvironmentVariable("NUCLEAR_OPTION_DIR");
        if (given is not null)
        {
            return IsGame(given) ? Path.GetFullPath(given) : throw new HarnessException($"{given} is not a Nuclear Option install (no NuclearOption.exe)");
        }

        var steam = SteamDir();
        var libraries = new List<string>();
        if (steam is not null)
        {
            libraries.Add(steam);
            string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
            {
                libraries.AddRange(VdfPath().Matches(File.ReadAllText(vdf)).Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
            }
        }

        return libraries.Select(l => Path.Combine(l, "steamapps", "common", "Nuclear Option")).FirstOrDefault(IsGame)
            ?? throw new HarnessException("Nuclear Option not found in any Steam library; pass --game-dir or set NUCLEAR_OPTION_DIR");
    }

    static bool IsGame(string dir) => File.Exists(Path.Combine(dir, "NuclearOption.exe"));

    static string? SteamDir() => !OperatingSystem.IsWindows() ? null : (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string)?.Replace('/', '\\');

    [GeneratedRegex("\"path\"\\s+\"((?:\\\\.|[^\"\\\\])+)\"")]
    private static partial Regex VdfPath();

    /// <summary>Steam build id and the game's build hash, read from files: a content host can rewrite Application.version.</summary>
    public static string Build(string gameDir)
    {
        string hash = File.Exists(Path.Combine(gameDir, "build-hash.txt")) ? File.ReadAllText(Path.Combine(gameDir, "build-hash.txt")).Trim() : "unknown";
        string manifest = ManifestPath(gameDir);
        var id = File.Exists(manifest) ? Regex.Match(File.ReadAllText(manifest), "\"buildid\"\\s+\"(\\d+)\"").Groups[1].Value : "";
        return $"{(id.Length > 0 ? id : "unknown")} ({hash})";
    }

    /// <summary>Steam's manifest for the game, two folders up in a Steam library; a copy of the game elsewhere has none.</summary>
    public static string ManifestPath(string gameDir) => Path.GetFullPath(Path.Combine(gameDir, "..", "..", $"appmanifest_{SteamAppId}.acf"));

    public static bool AnyGameRunning() => RunningGamePids().Count > 0;

    /// <summary>The PIDs of every NuclearOption process, whoever started it.</summary>
    public static IReadOnlyList<int> RunningGamePids() => ProcessPids(ProcessName);

    /// <summary>The PIDs of every process of this name (no <c>.exe</c>), whoever started it.</summary>
    public static IReadOnlyList<int> ProcessPids(string name)
    {
        var running = Process.GetProcessesByName(name);
        try
        {
            return running.Select(p => p.Id).ToList();
        }
        finally
        {
            Array.ForEach(running, p => p.Dispose());
        }
    }

    /// <summary>
    /// Refuses when a NuclearOption runs that this runner did not start (<paramref name="ours"/> are the PIDs it launched): a
    /// launch would share the Missions folder and the screen with the owner's own game. Checked before every
    /// launch, since a game can start between preflight and a group client's launch.
    /// </summary>
    public static void RefuseOwnerGame(IReadOnlyCollection<int> ours, Func<IReadOnlyList<int>>? running = null)
    {
        var others = (running ?? RunningGamePids)().Where(pid => !ours.Contains(pid)).ToList();
        if (others.Count > 0)
        {
            throw new HarnessException($"Nuclear Option is already running (pid {string.Join(", ", others)}) and this run did not start it: the owner's game or another run's; "
                + "wait for it to end or close it, then run again. Nothing was launched.");
        }
    }

    /// <summary>
    /// Why the game can't open its window from Windows session <paramref name="sessionId"/>, or null. Session 0 holds services
    /// and the shells an ssh server starts, and has no interactive desktop.
    /// </summary>
    internal static string? DesktopSessionProblem(int sessionId) => sessionId == 0
        ? "the runner is in Windows session 0, where services and ssh shells run. It has no desktop for the game's window, so the game would stall at startup with \"DX11 could not switch resolution\" in player.log. Run it from the signed-in user's desktop session: a terminal on the desktop, or a scheduled task that runs as that user with an interactive logon (docs/REFERENCE.md, \"How the game is started\", has the commands)"
        : null;

    /// <summary>
    /// Every precondition a person would otherwise find out about mid-run, checked before anything is written.
    /// <paramref name="siblings"/> are the games of the runs a shared one joins.
    /// </summary>
    public static void Preflight(string gameDir, bool live, bool steam, IReadOnlyCollection<int>? siblings = null)
    {
        using (var self = Process.GetCurrentProcess())
        {
            if (!steam && DesktopSessionProblem(self.SessionId) is { } problem)
            {
                throw new HarnessException(problem + ". Nothing was launched.");
            }
        }

        RefuseOwnerGame(siblings ?? []);

        // A mod's Build.ps1 -Install waits for the game to exit, then copies into BepInEx/plugins: in live it would copy
        // under the run, and between the run's exit and its restore.
        if (live)
        {
            string probe = "Get-CimInstance Win32_Process -Filter \"Name='pwsh.exe' or Name='powershell.exe'\""
                + $" | Where-Object {{ [regex]::IsMatch([string]$_.CommandLine, '{InstallWaiterPattern}', 'CultureInvariant') }} | Select-Object -ExpandProperty ProcessId";
            RefuseInstallWaiters(Tool("powershell.exe", ["-NoProfile", "-NonInteractive", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(probe))]).Out);
        }

        if (Process.GetProcessesByName("steam").Length == 0)
        {
            throw new HarnessException("Steam is not running; start it, the game needs it");
        }

        if (!File.Exists(Path.Combine(gameDir, "BepInEx", "core", "BepInEx.Preloader.dll")))
        {
            throw new HarnessException($"BepInEx 5 is not installed in {gameDir}");
        }

        // Every tier gives the game its private PlayerPrefs, and every tier but live roots BepInEx in the run's profile, with
        // Doorstop 4's command line (Program's Args). Doorstop 3, in BepInEx 5.4.21 and earlier, ignores those flags: the game
        // would write the player's PlayerPrefs, and boot the install's own BepInEx and mods. Its doorstop_config.ini names the
        // key targetAssembly where Doorstop 4's names target_assembly.
        string doorstopConfig = Path.Combine(gameDir, "doorstop_config.ini");
        if (!File.Exists(Path.Combine(gameDir, "winhttp.dll")))
        {
            throw new HarnessException($"winhttp.dll is missing from {gameDir}: it is Doorstop, which gives a test game its private PlayerPrefs and starts BepInEx; install BepInEx again");
        }

        if (!File.Exists(doorstopConfig) || !File.ReadAllText(doorstopConfig).Contains("target_assembly", StringComparison.Ordinal))
        {
            throw new HarnessException($"BepInEx 5.4.22 or later (Doorstop 4) is needed; {gameDir} runs an older Doorstop, which would ignore the run's private PlayerPrefs and its profile");
        }

        try
        {
            Directory.CreateDirectory(MissionsDir);
            string probe = Path.Combine(MissionsDir, $".no-agentic-preflight-{Guid.NewGuid():N}");
            new FileStream(probe, FileMode.CreateNew, FileAccess.Write).Dispose();
            File.Delete(probe);
            using var key = Registry.CurrentUser.OpenSubKey(PrefsKey, writable: true)
                ?? throw new HarnessException($"HKCU\\{PrefsKey} does not exist; start the game once by hand");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new HarnessException("the Missions folder or the PlayerPrefs key is not writable: " + e.Message);
        }
    }

    internal static void RefuseInstallWaiters(string output)
    {
        foreach (var line in output.Split('\n'))
            if (int.TryParse(line.Split(' ')[0], out var pid) && pid > 0)
                throw new HarnessException($"a Build.ps1 -Install waiter is pending (PowerShell pid {pid}); live runs once it has copied and exited");
    }

    /// <summary>A PowerShell command line that runs a mod's Build.ps1 with -Install, in any case.</summary>
    internal const string InstallWaiterPattern = @"(?is)^(?=.*Build\.ps1)(?=.*-Install)";

    public static string MissionFolder(string missionName) => Path.Combine(MissionsDir, "_agentic " + missionName);

    static string BatchOwner(string folder, string batchDir) => Path.Combine(folder, ".no-agentic-" + Path.GetFileName(batchDir));

    internal static string BatchStaging(string folder, string batchDir) =>
        Path.Combine(Path.GetDirectoryName(folder)!, "_agentic " + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.Combine(batchDir, Path.GetFileName(folder))))));

    internal static bool OwnsBatchMission(string folder, string batchDir, string? missionName = null)
    {
        string owner = BatchOwner(folder, batchDir);
        if (!File.Exists(owner))
        {
            return false;
        }

        string name = missionName ?? Path.GetFileName(folder);
        string[] hashes = File.ReadAllLines(owner);
        bool Unchanged(string path, int index) => !File.Exists(path)
            || (hashes.Length > index && hashes[index] == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
        if (!Unchanged(Path.Combine(folder, name + ".json"), 0) || !Unchanged(Path.Combine(folder, "meta.json"), 1))
        {
            throw new IOException($"the mission in {folder} is incomplete or edited; move the folder aside before retrying the restore");
        }

        return true;
    }

    /// <summary>Copies the mission in as <c>Missions/_agentic &lt;name&gt;/</c>, the user-mission route <c>-mission</c> loads.</summary>
    public static string InstallMission(string missionFile, string folder, string? aircraft = null, int? livery = null, MissionWind? wind = null, string? batchDir = null)
    {
        if (Directory.Exists(folder))
        {
            throw new HarnessException($"{folder} already exists and no session owns it; remove it by hand");
        }

        string name = Path.GetFileName(folder);
        string json = SavedMission.WithWind(SavedMission.WithAircraft(File.ReadAllText(missionFile), aircraft, livery), wind);
        string meta = JsonSerializer.Serialize(new { FileName = name });
        string target = batchDir is null ? folder : BatchStaging(folder, batchDir);
        if (batchDir is not null && Directory.Exists(target))
        {
            throw new HarnessException($"the temporary mission folder {target} already exists");
        }

        Directory.CreateDirectory(target);
        if (batchDir is not null)
        {
            static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            File.WriteAllLines(BatchOwner(target, batchDir), [Hash(json), Hash(meta)]);
        }

        File.WriteAllText(Path.Combine(target, name + ".json"), json);
        File.WriteAllText(Path.Combine(target, "meta.json"), meta);
        if (batchDir is not null)
        {
            MoveOnceClosed(target, folder);
        }

        return json;
    }

    /// <summary>
    /// Moves a folder just written, trying for up to 5 s: Windows refuses with access denied while another process, such as a
    /// virus scanner, still has one of its files open.
    /// </summary>
    internal static void MoveOnceClosed(string from, string to)
    {
        for (var wait = Stopwatch.StartNew(); ; Thread.Sleep(50))
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (IOException) when (wait.Elapsed.TotalSeconds < 5)
            {
            }
        }
    }

    /// <summary>
    /// <c>--save-mission</c>: writes <paramref name="json"/> as <c>Missions/&lt;title&gt;/</c> in <see cref="InstallMission"/>'s
    /// layout, so the game lists it under that name, for the player to keep: the one write outside a run folder the framework
    /// never removes. Refuses a title <see cref="SavedMission.TitleError"/> names, and a folder or file already there, so it
    /// never writes over a mission.
    /// </summary>
    public static string SaveMission(string json, string title)
    {
        if (SavedMission.TitleError(title) is { } refused)
        {
            throw new ArgumentException(refused);
        }

        string folder = Path.Combine(MissionsDir, title);
        if (Directory.Exists(folder) || File.Exists(folder))
        {
            throw new ArgumentException($"--save-mission \"{title}\": {folder} already exists, and the framework never writes over a mission; pick another title");
        }

        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, title + ".json"), json);
        File.WriteAllText(Path.Combine(folder, "meta.json"), JsonSerializer.Serialize(new { FileName = title }));
        return folder;
    }

    public static IReadOnlyList<string> MissionNames() =>
        Directory.Exists(MissionsDir) ? Directory.GetDirectories(MissionsDir).Select(Path.GetFileName).Order().ToList()! : new List<string>();

    /// <summary>Every value of the PlayerPrefs key as kind and text, for the restore check.</summary>
    public static SortedDictionary<string, string> ReadPrefs()
    {
        using var key = Registry.CurrentUser.OpenSubKey(PrefsKey);
        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in key?.GetValueNames() ?? Array.Empty<string>())
        {
            object? v = key!.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            string text = v switch
            {
                byte[] b => Convert.ToBase64String(b),
                string[] s => string.Join("\n", s),
                _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
            };
            values[name] = key.GetValueKind(name) + ":" + text;
        }

        return values;
    }

    public static void ExportPrefs(string regFile) => ExportKey(PrefsKey, regFile);

    /// <summary>One registry value as it is stored, its bytes in hex: Unity keeps a float as an 8-byte double under REG_DWORD, which RegistryKey can't write back.</summary>
    internal sealed record RegValue(uint Type, string Hex);

    /// <summary>Every value under <paramref name="subKey"/>, as it is stored.</summary>
    internal static Dictionary<string, RegValue> ReadKey(RegistryKey root, string subKey)
    {
        using var key = root.OpenSubKey(subKey) ?? throw new HarnessException($"{root.Name}\\{subKey} does not exist; start the game once by hand");
        var values = new Dictionary<string, RegValue>(StringComparer.Ordinal);
        foreach (var name in key.GetValueNames())
        {
            uint size = 0;
            int err = RegQueryValueEx(key.Handle, name, IntPtr.Zero, out uint type, null, ref size);
            var data = new byte[size];
            if (err != 0 || (err = RegQueryValueEx(key.Handle, name, IntPtr.Zero, out type, data, ref size)) != 0)
            {
                throw new HarnessException($"reading {name} under {key.Name} failed: Win32 error {err}");
            }

            values[name] = new(type, Convert.ToHexString(data, 0, (int)size).ToLowerInvariant());
        }

        return values;
    }

    internal static Dictionary<string, RegValue> ReadPlayerPrefs() => ReadKey(Registry.CurrentUser, PrefsKey);

    /// <summary>Every value in a test game's private PlayerPrefs (<see cref="Protocol.PrivatePrefsFile"/>), readable while the game holds them; none without the file.</summary>
    internal static Dictionary<string, RegValue> ReadPrivatePrefs(string file)
    {
        if (!File.Exists(file))
        {
            return new();
        }

        if (RegLoadAppKey(file, out var handle, KeyRead, 0, 0) is not 0 and var err)
        {
            throw new HarnessException($"opening {file} failed: Win32 error {err}");
        }

        using var root = RegistryKey.FromHandle(handle);
        return ReadKey(root, PrefsKey);
    }

    /// <summary>Writes one value into the player's PlayerPrefs, or deletes it when <paramref name="value"/> is null.</summary>
    internal static void WritePlayerPref(string name, RegValue? value)
    {
        using var key = Registry.CurrentUser.OpenSubKey(PrefsKey, writable: true) ?? throw new HarnessException($"HKCU\\{PrefsKey} does not exist; start the game once by hand");
        if (value is null)
        {
            key.DeleteValue(name, throwOnMissingValue: false);
        }
        else if (RegSetValueEx(key.Handle, name, 0, value.Type, Convert.FromHexString(value.Hex), value.Hex.Length / 2) is not 0 and var err)
        {
            throw new HarnessException($"writing {name} under HKCU\\{PrefsKey} failed: Win32 error {err}");
        }
    }

    const int KeyRead = 0x20019;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegSetValueExW")]
    static extern int RegSetValueEx(SafeRegistryHandle key, string name, int reserved, uint type, byte[] data, int size);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegLoadAppKeyW")]
    static extern int RegLoadAppKey(string file, out SafeRegistryHandle key, int access, int options, int reserved);

    /// <summary>
    /// Writes an HKCU key as a .reg file from each value's raw type and bytes. reg export stops without an error at the first
    /// value name past 255 characters, and Rewired's controller maps run past 270, so its PlayerPrefs snapshot left out every
    /// value after the first one, the window size among them. reg import takes those names and Unity's 8-byte REG_DWORDs.
    /// </summary>
    internal static void ExportKey(string subKey, string regFile)
    {
        var reg = new StringBuilder($"Windows Registry Editor Version 5.00\r\n\r\n[HKEY_CURRENT_USER\\{subKey}]\r\n");
        foreach (var (name, (type, hex)) in ReadKey(Registry.CurrentUser, subKey))
        {
            reg.Append(name.Length == 0 ? "@" : "\"" + name.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"").Append(type == 3 ? "=hex:" : $"=hex({type:x}):");
            for (int i = 0; i < hex.Length; i += 2)
            {
                reg.Append(i == 0 ? "" : i % 50 == 0 ? ",\\\r\n  " : ",").Append(hex, i, 2);
            }

            reg.Append("\r\n");
        }

        File.WriteAllText(regFile, reg.Append("\r\n").ToString(), Encoding.Unicode);
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegQueryValueExW")]
    static extern int RegQueryValueEx(SafeRegistryHandle key, string name, IntPtr reserved, out uint type, byte[]? data, ref uint size);

    /// <summary>
    /// Puts back what a run changed outside its folder, for the run itself and for the next call's recovery alike. PlayerPrefs,
    /// when <paramref name="prefs"/> and the run folder holds its snapshot: delete the values the run added, then import the
    /// whole-key export. Unity keeps 29 float prefs as 8-byte REG_DWORDs, which RegistryKey can't write. Then
    /// the mission folder. Returns one line per thing restored.
    /// </summary>
    public static List<string> RestoreRun(string runDir, string? missionFolder, bool prefs = true)
    {
        var restored = new List<string>();
        string regFile = Path.Combine(runDir, Runs.PrefsReg), namesFile = Path.Combine(runDir, Runs.PrefsJson);
        if (prefs && File.Exists(regFile) && File.Exists(namesFile))
        {
            var namesBefore = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(namesFile))!;
            using (var key = Registry.CurrentUser.OpenSubKey(PrefsKey, writable: true))
            {
                foreach (var name in key?.GetValueNames().Where(n => !namesBefore.ContainsKey(n)) ?? Enumerable.Empty<string>())
                {
                    key!.DeleteValue(name);
                }
            }

            Reg("import", regFile);
            restored.Add("restored PlayerPrefs from " + regFile);
        }

        if (missionFolder is not null && Directory.Exists(missionFolder))
        {
            Directory.Delete(missionFolder, recursive: true);
            restored.Add("removed " + missionFolder);
        }

        return restored;
    }

    internal static List<string> RestoreBatchMissions(string batchDir, string[] missions)
    {
        var removed = new List<string>();
        foreach (string folder in missions)
        {
            string staging = BatchStaging(folder, batchDir), name = Path.GetFileName(folder);
            bool published = OwnsBatchMission(folder, batchDir);
            if (!published && !OwnsBatchMission(staging, batchDir, name))
            {
                if (Directory.Exists(staging))
                {
                    throw new IOException($"the temporary mission folder {staging} has no ownership file; move it aside before retrying the restore");
                }

                continue;
            }

            string source = published ? folder : staging;
            string[] files = [BatchOwner(source, batchDir), Path.Combine(source, name + ".json"), Path.Combine(source, "meta.json")];
            if (File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint) ||
                Directory.EnumerateFileSystemEntries(source).Any(entry => !files.Contains(entry) || !File.Exists(entry) || File.GetAttributes(entry).HasFlag(FileAttributes.ReparsePoint)))
            {
                throw new IOException($"{source} contains files the batch did not create; move them before retrying the restore");
            }

            if (published)
            {
                Directory.Move(folder, staging);
            }

            removed.Add(source);
            File.Delete(Path.Combine(staging, name + ".json"));
            File.Delete(Path.Combine(staging, "meta.json"));
            File.Delete(BatchOwner(staging, batchDir));
            Directory.Delete(staging);
        }

        return removed;
    }

    static void Reg(params string[] args)
    {
        if (Tool("reg.exe", args) is (not 0, _, var err))
        {
            throw new HarnessException($"reg {args[0]} failed: {err.Trim()}");
        }
    }

    /// <summary>
    /// Runs a command-line tool to its end: exit code, stdout and stderr. Both pipes are drained, so neither can fill and stall
    /// it. Stdout is read as UTF-8, as git writes it, not in the console's code page, so a non-ASCII repo root reads intact on
    /// the repo line.
    /// </summary>
    internal static (int Exit, string Out, string Err) Tool(string exe, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, output, err.Result);
    }

    /// <summary>
    /// Starts the game; it takes the foreground about 3 s later whatever the launch flags, which <see cref="Minimize"/> or
    /// <see cref="HandBackFocus"/> undoes. ShellExecute, so the game inherits none of the runner's handles. With
    /// <paramref name="steam"/> (<c>--steam</c>) the process started here is Steam's, which hands the arguments to the
    /// running client and exits, and the game is the process <see cref="SteamGamePid"/> finds.
    /// </summary>
    public static Process Launch(string gameDir, IReadOnlyList<string> arguments, bool steam = false, Action? onLaunch = null)
    {
        if (!steam)
        {
            var process = Process.Start(StartInfo(gameDir, arguments, steamExe: null)) ?? throw new HarnessException("no game process started");
            onLaunch?.Invoke();
            return process;
        }

        string steamExe = Path.Combine(SteamDir() ?? throw new HarnessException(@"--steam: Steam's folder is not in HKCU\Software\Valve\Steam (SteamPath); run without --steam"), "steam.exe");
        using (Process.Start(StartInfo(gameDir, arguments, steamExe)))
        {
        }

        int pid = SteamGamePid(arguments, RunningGamePids, CommandLine, Thread.Sleep);
        onLaunch?.Invoke();
        var game = Process.GetProcessById(pid);

        // A Process opened by PID holds no handle, and without one ExitCode throws once the game has exited.
        _ = game.SafeHandle;
        return game;
    }

    /// <summary>
    /// The process <see cref="Launch"/> starts: the game, or steam.exe when <paramref name="steamExe"/> is set. Each argument
    /// goes into ArgumentList, which the runtime quotes by the Windows rules, so one holding a space or ending in a backslash
    /// stays one argument.
    /// </summary>
    internal static ProcessStartInfo StartInfo(string gameDir, IReadOnlyList<string> arguments, string? steamExe) => steamExe is null
        ? new ProcessStartInfo(Path.Combine(gameDir, "NuclearOption.exe"), arguments) { UseShellExecute = true, WorkingDirectory = gameDir }
        : new ProcessStartInfo(steamExe, SteamArguments(arguments)) { UseShellExecute = true };

    /// <summary>steam.exe's arguments for <c>--steam</c>: the game's arguments as they stand, after Steam's own launch flag.</summary>
    internal static List<string> SteamArguments(IEnumerable<string> gameArguments) => ["-applaunch", $"{SteamAppId}", .. gameArguments];

    /// <summary>How long Steam may take from <c>-applaunch</c> to the game's process; it took about 2 s with Steam already running.</summary>
    internal const int SteamStartWaitS = 60;

    const int SteamPollMs = 250;

    /// <summary>
    /// The PID of the NuclearOption process whose command line names the <c>-logFile</c> of <paramref name="arguments"/>, a path in
    /// this run's own folder, polled until <see cref="SteamStartWaitS"/> runs out; then a <c>harness:</c> error. The player can
    /// start the game while Steam starts this one, so any other game, or one whose command line can't be read, counts as the
    /// player's and is never touched.
    /// </summary>
    internal static int SteamGamePid(IReadOnlyList<string> arguments, Func<IReadOnlyList<int>> running, Func<int, string?> commandLine, Action<int> sleep)
    {
        string logFile = arguments.SkipWhile(a => a != "-logFile").ElementAt(1);
        for (int waitedMs = 0; ; waitedMs += SteamPollMs)
        {
            var games = running().Select(pid => (Pid: pid, Line: commandLine(pid))).ToList();
            if (games.FirstOrDefault(g => g.Line?.Contains(logFile, StringComparison.OrdinalIgnoreCase) == true).Pid is var pid and not 0)
            {
                return pid;
            }

            if (waitedMs >= SteamStartWaitS * 1000 && games.Count > 0)
            {
                throw new HarnessException($"--steam: this run's game did not appear within {SteamStartWaitS} s of steam.exe -applaunch {SteamAppId}. Another Nuclear Option runs and was left alone: "
                    + string.Join(", ", games.Select(g => $"PID {g.Pid}, {(g.Line is null ? "whose command line can't be read" : "which this run did not start")}"))
                    + ". Steam runs one copy at a time and refuses a second with a \"Game already running\" dialog: close that game and any Steam dialog, then run again");
            }

            if (waitedMs >= SteamStartWaitS * 1000)
            {
                throw new HarnessException($"--steam: no new NuclearOption process appeared within {SteamStartWaitS} s of steam.exe -applaunch {SteamAppId}. "
                    + "Look at Steam. A \"Game already running\" dialog means it still counts an earlier game as running: close the dialog, wait until the game's button in Steam's library reads Play instead of Stop, then run again; "
                    + "if it stays on Stop, restart Steam. Any other Steam window (an update, a cloud sync conflict) waits for a person's answer. Or run without --steam");
            }

            sleep(SteamPollMs);
        }
    }

    /// <summary>A process's command line, or null when Windows doesn't give it: the process has exited, or runs as another user.</summary>
    internal static string? CommandLine(int pid)
    {
        const int queryLimitedInformation = 0x1000, commandLineInformation = 60, size = 16 + ushort.MaxValue;
        using var process = OpenProcess(queryLimitedInformation, false, pid);
        var text = Marshal.AllocHGlobal(size);
        try
        {
            // A UNICODE_STRING: its length in bytes, then at offset 8 where its characters are.
            return NtQueryInformationProcess(process, commandLineInformation, text, size, out _) != 0 ? null
                : Marshal.PtrToStringUni(Marshal.ReadIntPtr(text, 8), (ushort)Marshal.ReadInt16(text) / 2);
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }
    }

    [DllImport("kernel32.dll")]
    static extern SafeProcessHandle OpenProcess(int access, bool inherit, int pid);

    [DllImport("ntdll.dll")]
    static extern int NtQueryInformationProcess(SafeProcessHandle process, int information, IntPtr result, int size, out int length);

    /// <summary>
    /// How long a run's end waits, once the game has exited, for Steam to stop naming it in HKCU\Software\Valve\Steam
    /// RunningAppID, which lags the exit by a few seconds: a caller that reads it before its next launch would see the game running.
    /// </summary>
    internal const int SteamClearWaitS = 10;

    internal static object? SteamRunningAppId() => !OperatingSystem.IsWindows() ? null : Registry.GetValue(SteamKey, "RunningAppID", null);

    /// <summary>Polls <paramref name="runningAppId"/> until it no longer names the game, for at most <see cref="SteamClearWaitS"/>; false when it still does.</summary>
    internal static bool WaitSteamCleared(Func<object?> runningAppId, Action<int> sleep)
    {
        for (int waitedMs = 0; runningAppId()?.ToString() == SteamAppId; waitedMs += SteamPollMs)
        {
            if (waitedMs >= SteamClearWaitS * 1000)
            {
                return false;
            }

            sleep(SteamPollMs);
        }

        return true;
    }

    /// <summary>
    /// The game arguments the runner sets itself (Program's Args and <see cref="GroupRun.NetArgs"/>), which a <c>--game-arg</c>
    /// may not repeat: the game applies every occurrence in order (CommandParser.Parse), so a later one would replace the
    /// mission, the network mode, the window, the frame cap or the log the run reads. Then the game's other ways online
    /// (<c>-joinLobby</c>, <c>-address</c>, <c>-DedicatedServer</c>, <c>-SteamServerInit</c>), which the offline guarantee
    /// keeps out, and the game's utilities that write missions outside the run folder. The framework's own flags all
    /// start with <c>-agentic</c> and Doorstop's with <c>--doorstop-</c>, so those go by prefix.
    /// </summary>
    internal static readonly string[] RunnerArgs =
    [
        "-ServerRemoteCommands", "-autoHost", "-autoConnect", "-mission", "-state", "-socket", "-port", "-closeafter", "-screen-fullscreen", "-limitframerate",
        "-batchmode", "-nographics", "-popupwindow", "-screen-width", "-screen-height", "-logFile", "-crash-report-folder",
        "-joinLobby", "-address", "-DedicatedServer", "-SteamServerInit",
        "-upgradeMission", "-createtestmission",
    ];

    static readonly string[] RunnerArgPrefixes = [Protocol.LaunchFlag, "--doorstop-"];

    /// <summary>
    /// For a <c>--join @&lt;file&gt;</c> run: deletes the <c>.menu</c> marker and, with <paramref name="target"/>, the file itself, so
    /// neither an earlier run's address nor its marker is taken as this run's. Called before launch with both and after the
    /// run with the marker alone, the address being the host side's to write. These are the join contract's files, named
    /// for that by whoever runs the pair; nothing else is deleted: a blank or directory path, or an existing file that is not
    /// a regular file of at most <see cref="JoinRules.MaxAddressFileBytes"/> bytes holding nothing or a target, or a marker that is
    /// not a small file holding one timestamp, is refused before anything is deleted (before launch as a harness error naming
    /// the file to fix or remove by hand, after the run by deleting nothing).
    /// </summary>
    internal static void ClearJoinFiles(string? join, bool target)
    {
        if (join is null || !join.StartsWith(JoinRules.FilePrefix, StringComparison.Ordinal))
        {
            return;
        }

        string file = join[JoinRules.FilePrefix.Length..];
        if ((JoinFileProblem(file) ?? MenuProblem(file + JoinRules.MenuSuffix)) is { } problem)
        {
            if (target)
            {
                throw new HarnessException($"--join {join}: {problem}; nothing was deleted, so fix or remove it by hand (or give another path)");
            }

            return;
        }

        if (target)
        {
            if (!Directory.Exists(Path.GetDirectoryName(file)))
            {
                throw new HarnessException($"--join {join}: the folder for the address file does not exist, so the game could never write its .menu marker there");
            }

            File.Delete(file + JoinRules.MenuSuffix);
            File.Delete(file);
            return;
        }

        try
        {
            File.Delete(file + JoinRules.MenuSuffix);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The run has ended either way; the next run's start deletes it again.
        }
    }

    /// <summary>Why <paramref name="file"/> can't be a join address file the runner may delete, or null.</summary>
    static string? JoinFileProblem(string file)
    {
        if (string.IsNullOrWhiteSpace(file) || file.EndsWith(Path.DirectorySeparatorChar) || file.EndsWith(Path.AltDirectorySeparatorChar) || Directory.Exists(file))
        {
            return "the address file's path is blank or a folder";
        }

        var info = new FileInfo(file);
        if (!info.Exists)
        {
            return null;
        }

        try
        {
            return info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Length > JoinRules.MaxAddressFileBytes || !JoinRules.IsAddressFileBody(File.ReadAllBytes(file))
                ? $"{file} exists and is not an address file (a regular file of at most {JoinRules.MaxAddressFileBytes} bytes holding nothing or a join target)"
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"{file} exists and can't be read to check it is an address file ({e.GetType().Name})";
        }
    }

    /// <summary>The longest <c>.menu</c> marker the runner deletes: the plugin writes one UTC timestamp in round-trip form.</summary>
    const int MaxMenuMarkerBytes = 64;

    /// <summary>Why <paramref name="marker"/> can't be a <c>.menu</c> marker the plugin wrote, which the runner may delete, or null.</summary>
    static string? MenuProblem(string marker)
    {
        if (Directory.Exists(marker))
        {
            return $"{marker} is a folder, not the game's .menu marker";
        }

        var info = new FileInfo(marker);
        if (!info.Exists)
        {
            return null;
        }

        try
        {
            return info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Length > MaxMenuMarkerBytes
                || !DateTime.TryParse(File.ReadAllText(marker).Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _)
                ? $"{marker} exists and is not the game's .menu marker (a small file holding one timestamp)"
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"{marker} exists and can't be read to check it is the game's .menu marker ({e.GetType().Name})";
        }
    }

    /// <summary>
    /// How a session outside a group goes online: offline single player by default; <c>--steam-mp</c> hosts the mission as a
    /// Steam game (no lobby is listed, so players join by the host's SteamID with the game's own -autoConnect &lt;SteamID64&gt;);
    /// <c>--join</c> loads no mission and hosts nothing, since the host sends its own once the plugin has joined it (RemoteJoin).
    /// </summary>
    internal static string[] SessionNetArgs(bool steamMp, string? join, string missionArg, bool hideJoinNotice = false) =>
        join is not null ? [Protocol.SteamMpFlag, Protocol.JoinFlag, join]
        : steamMp ? [Protocol.SteamMpFlag, "-autoHost", "-mission", missionArg, "-socket", "Steam"]
        : ["-autoHost", "-mission", missionArg, "-state", "SinglePlayer", "-socket", "Offline", .. (hideJoinNotice ? new[] { Protocol.HideJoinNoticeFlag } : Array.Empty<string>())];

    /// <summary>The flags that hold the game's throttle settings a scenario's <c>"throttle_settings"</c> names; none for one it leaves to the player.</summary>
    internal static string[] ThrottleArgs(bool? relative, bool? negative) =>
    [
        .. relative is { } r ? new[] { Protocol.ThrottleRelativeFlag, r ? "1" : "0" } : Array.Empty<string>(),
        .. negative is { } n ? new[] { Protocol.ThrottleNegativeFlag, n ? "1" : "0" } : Array.Empty<string>(),
    ];

    /// <summary>The <c>--join</c> target as run.json's saved launch arguments and <c>status</c> show it: its kind only, never the host's address or SteamID64 or the address file's path.</summary>
    internal static string? RecordedJoin(string? join) => join is null ? null : $"<{JoinRules.RecordKind(join)}>";

    internal static IReadOnlyList<string> LaunchArgs(IReadOnlyList<string> extra, bool noRawInput) =>
        noRawInput || extra.Any(a => a.Equals("-rawinput", StringComparison.OrdinalIgnoreCase) || a.Equals("-directinput", StringComparison.OrdinalIgnoreCase))
            ? extra : ["-rawinput", .. extra];

    /// <summary>Why a <c>--game-arg</c> is refused, or null: one the runner sets (<see cref="RunnerArgs"/>, in any case).</summary>
    internal static string? GameArgError(string arg) =>
        arg.Equals("-RecordTacview", StringComparison.OrdinalIgnoreCase)
            ? $"--game-arg {arg}: the runner owns this argument; use --tacview on run or launch to record in the run folder"
        : RunnerArgs.Contains(arg, StringComparer.OrdinalIgnoreCase) || RunnerArgPrefixes.Any(p => arg.StartsWith(p, StringComparison.OrdinalIgnoreCase))
            ? $"--game-arg {arg}: the runner owns this argument (it sets or keeps out {string.Join(" ", RunnerArgs)}, every -agentic flag and every --doorstop- flag); drop it"
        : null;

    /// <summary>The process holding the foreground window, or 0 when none does.</summary>
    public static int ForegroundPid()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        return (int)pid;
    }

    /// <summary>
    /// Minimizes the game's window: null when it has no window yet or is already minimized, else whether the request went
    /// through. SW_SHOWMINNOACTIVE, since SW_MINIMIZE activates the next window in Z order and so moves the person's focus
    /// whether or not the game had it.
    /// </summary>
    public static bool? Minimize(Process game)
    {
        var window = MainWindow(game);
        return window == IntPtr.Zero || IsIconic(window) ? null : ShowWindowAsync(window, SwShowMinNoActive);
    }

    public static bool IsMinimized(Process game) => IsIconic(MainWindow(game));

    /// <summary>
    /// With <c>--show</c>: gives focus back to the window that had it before launch: null when the game has no window yet or
    /// no window was in front, else whether that worked. The foreground lock refuses SetForegroundWindow from a background
    /// process while the user is active, so the call runs attached to the game window's input thread, which also takes the
    /// activation away from a game window Windows activated inside its own thread without the foreground.
    /// </summary>
    public static bool? HandBackFocus(Process game, IntPtr previous)
    {
        var window = MainWindow(game);
        return window == IntPtr.Zero || previous == IntPtr.Zero ? null : SetForeground(previous, window);
    }

    /// <summary>
    /// At a <c>launch --stage</c> hand-off: restores the game's window and brings it to the front for the person.
    /// Attached to the input thread of the window in front, for the foreground lock's sake, as <see cref="HandBackFocus"/> attaches to the game's.
    /// </summary>
    public static void BringToFront(Process game)
    {
        var window = MainWindow(game);
        if (window == IntPtr.Zero)
        {
            return;
        }

        if (IsIconic(window))
        {
            ShowWindowAsync(window, SwRestore);
        }

        SetForeground(window, GetForegroundWindow());
    }

    /// <summary>SetForegroundWindow on <paramref name="window"/>, run attached to the input thread of <paramref name="holder"/>, the window that holds the activation.</summary>
    static bool SetForeground(IntPtr window, IntPtr holder)
    {
        uint thread = GetWindowThreadProcessId(holder, out _), self = GetCurrentThreadId();
        bool attached = AttachThreadInput(self, thread, true);
        bool ok = SetForegroundWindow(window);
        if (attached)
        {
            AttachThreadInput(self, thread, false);
        }

        return ok;
    }

    /// <summary>
    /// Calls back with the foreground window's PID on every foreground change Windows reports (EVENT_SYSTEM_FOREGROUND, out of
    /// context), so a grab shorter than the runner's 50 ms poll still reaches run.json. The hook runs on its own thread, whose
    /// message loop Windows delivers the events through; Dispose ends that loop.
    /// </summary>
    internal sealed class ForegroundWatch : IDisposable
    {
        readonly Thread thread;
        uint threadId;
        bool disposed;

        public ForegroundWatch(Action<int> moved)
        {
            using var ready = new ManualResetEventSlim();
            thread = new Thread(() =>
            {
                WinEventProc proc = (_, _, window, _, _, _, _) =>
                {
                    GetWindowThreadProcessId(window, out uint pid);
                    moved((int)pid);
                };
                IntPtr hook = SetWinEventHook(EventSystemForeground, EventSystemForeground, IntPtr.Zero, proc, 0, 0, WinEventOutOfContext);
                PeekMessage(out _, IntPtr.Zero, 0, 0, PmNoRemove);
                threadId = GetCurrentThreadId();
                ready.Set();
                while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
                {
                    DispatchMessage(ref message);
                }

                UnhookWinEvent(hook);
                GC.KeepAlive(proc);
            }) { IsBackground = true, Name = "foreground watch" };
            thread.Start();
            ready.Wait();
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            PostThreadMessage(threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
            thread.Join();
        }

        delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr window, int objectId, int childId, uint eventThread, uint eventTime);

        [StructLayout(LayoutKind.Sequential)]
        struct Message
        {
            public IntPtr Window;
            public uint Id;
            public IntPtr WParam, LParam;
            public uint Time;
            public int X, Y;
        }

        const uint EventSystemForeground = 0x0003, WinEventOutOfContext = 0x0000, PmNoRemove = 0x0000, WmQuit = 0x0012;

        [DllImport("user32.dll")]
        static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc proc, uint processId, uint threadId, uint flags);

        [DllImport("user32.dll")]
        static extern bool UnhookWinEvent(IntPtr hook);

        [DllImport("user32.dll")]
        static extern bool PeekMessage(out Message message, IntPtr window, uint filterMin, uint filterMax, uint remove);

        [DllImport("user32.dll")]
        static extern int GetMessage(out Message message, IntPtr window, uint filterMin, uint filterMax);

        [DllImport("user32.dll")]
        static extern IntPtr DispatchMessage(ref Message message);

        [DllImport("user32.dll")]
        static extern bool PostThreadMessage(uint threadId, uint message, IntPtr wParam, IntPtr lParam);
    }

    internal static IntPtr MainWindow(Process game)
    {
        game.Refresh();
        return game.MainWindowHandle;
    }

    /// <summary>
    /// Keeps Windows from sleeping while this thread runs a run or a launch's boot (the display may still turn off); off
    /// clears the request, which Windows also drops when the runner exits. The game holds its own request for a launch
    /// session, which outlives the runner.
    /// </summary>
    public static void KeepAwake(bool on) => SetThreadExecutionState(on ? EsContinuous | EsSystemRequired : EsContinuous);

    /// <summary>
    /// Whether the Windows session the runner belongs to is locked (WTSSessionInfoEx). Runs go on while it is, and a
    /// screenshot taken then may be blank. Null when Windows can't say.
    /// </summary>
    public static bool? SessionLocked()
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, WtsCurrentSession, WtsSessionInfoEx, out var info, out _))
        {
            return null;
        }

        try
        {
            // WTSINFOEXW: Level, then the level-1 data, 8-byte aligned for the LARGE_INTEGER times it ends with: SessionId at 8,
            // SessionState at 12, SessionFlags at 16. The session id read back proves the layout before the flags are trusted.
            using var self = Process.GetCurrentProcess();
            return Marshal.ReadInt32(info, 0) == 1 && Marshal.ReadInt32(info, 8) == self.SessionId ? Marshal.ReadInt32(info, 16) == WtsSessionStateLock : null;
        }
        finally
        {
            WTSFreeMemory(info);
        }
    }

    const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001;
    const int WtsCurrentSession = -1, WtsSessionInfoEx = 25, WtsSessionStateLock = 0;

    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);

    [DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW")]
    static extern bool WTSQuerySessionInformation(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);

    [DllImport("wtsapi32.dll")]
    static extern void WTSFreeMemory(IntPtr memory);

    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr h);

    [DllImport("user32.dll")]
    static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

    const int SwShowMinNoActive = 7, SwRestore = 9;

    // Async: a synchronous ShowWindow on another process's window waits for its thread, which a hung game never frees.
    [DllImport("user32.dll")]
    static extern bool ShowWindowAsync(IntPtr h, int command);

    [DllImport("user32.dll")]
    static extern bool IsIconic(IntPtr h);

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();
}

/// <summary>File names inside a run folder, and how its JSON files are written.</summary>
public static class Runs
{
    public const string Story = "story.md";
    public const string Verdict = "verdict.json";
    public const string Record = "run.json";
    public const string PlayerLog = "player.log";
    public const string Crashes = "crashes";
    public const string LogOutput = "LogOutput.log";
    public const string PrefsReg = "prefs.reg";
    public const string PrefsJson = "prefs.json";
    public const string PrefsGame = "prefs.pid";

    /// <summary>The one-line JSON launch and call print, readable as it stands.</summary>
    internal static readonly JsonSerializerOptions OneLine = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>run.json, verdict.json and the PlayerPrefs snapshot: indented, snake_case names, enums as snake_case words.</summary>
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };
}
