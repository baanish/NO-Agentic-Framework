// BlueprinterBatch: Blueprinter Editor's Project Setup and Mod Builder, callable from Unity batch mode.
// Verified against Blueprinter Editor 0.1.3 (com.nikkorap.blueprinter, commit e441cd7) on Unity 2022.3.62f2.
// Compiles against Blueprinter Editor 0.2.0 (commit 3dd5628) and Unity 6000.3.28f1; not yet run there.
//
// Copy this file into Assets/Editor/ of a Blueprinter project. Run one method per Unity run, setup stages in this order:
//   ImportGameAssemblies  -bpGameExe <path to NuclearOption.exe> -bpGameVersion <the version `no-agentic game-version` prints>
//   ImportGameAssets      -bpGameAssets <AssetRipper export>/ExportedProject/Assets
//   ImportTmpEssentials
//   RefreshOpReferences
//   BuildDoNotShip
//   BuildExampleMod       -bpOut <folder for the .nobp>
//   BuildMod              -bpMod <folder name under Assets/Blueprinter/Mods> -bpOut <folder for the .nobp>
//                         [-bpDisplayName <text>] [-bpVersion <1.2.3 or 1.2.3.4>]  (defaults: the mod's modinfo.json)
//   Verify                reports which stages are done and names the next one; changes nothing
//
//   Unity -batchmode -quit -projectPath <project> -executeMethod BlueprinterBatchTool.BlueprinterBatch.<Method> <args> -logFile <log>
//
// ImportGameAssemblies must end its run: Unity compiles the game assemblies at the start of the next run, and every
// later method needs them loaded. No method reloads the script domain mid-run.
//
// Progress lines start with [bp]. A failed precondition or step throws with what to fix, so the run exits non-zero.
// Rerunning a method is safe: ImportGameAssemblies, ImportTmpEssentials and the example import skip work already done,
// the others redo theirs.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Blueprinter;
using UnityEditor;
using UnityEngine;

namespace BlueprinterBatchTool
{
    public static class BlueprinterBatch
    {
        const string Tag = "[bp] ";
        const string ExampleZip = BlueprinterSettings.RootFolder + "/Example/myfirstmod.source.zip";
        const string TmpSettings = "Assets/TextMesh Pro/Resources/TMP Settings.asset";
        const string BundleCache = "BlueprinterCache/Assetbundles";
        const string BuiltPrefix = "[Blueprinter] Built '";

        public static void ImportGameAssemblies()
        {
            var exe = Arg("-bpGameExe", "<path to NuclearOption.exe>");
            var requested = Arg("-bpGameVersion", "<installed game version, e.g. 0.34.6>");
            if (!ModBuilder.ValidateVersion(requested, out var version) || version != requested)
                throw new ArgumentException($"-bpGameVersion '{requested}' is not a version like 0.34.6");
            if (!GameAssemblies.TryGetManagedFolder(exe, out var managed))
                throw new ArgumentException($"-bpGameExe '{exe}' is not NuclearOption.exe in a game folder with NuclearOption_Data/Managed/Assembly-CSharp.dll");

            if (AssembliesInstalledFrom(managed, version))
            {
                Log($"game assemblies {version} already imported from {managed}; next: ImportGameAssets");
                return;
            }

            Log($"importing game assemblies {version} from {managed}");
            Step("Import Game Assemblies", () => GameAssemblies.Import(managed, version));
            Require(GameAssemblies.IsInstalled && GameAssemblies.InstalledGameVersion == version,
                $"{GameAssemblies.GeneratedPackagePath} was not written; check the log above");
            Log("game assemblies imported; Unity compiles them on the next start. next: ImportGameAssets");
        }

        public static void ImportGameAssets()
        {
            var folder = Arg("-bpGameAssets", "<AssetRipper export>/ExportedProject/Assets");
            RequireAssemblies();
            if (!AssetRipperImporter.IsAssetsFolder(folder))
                throw new ArgumentException($"-bpGameAssets '{folder}' is not an AssetRipper ExportedProject/Assets folder");

            Log($"importing game assets from {folder} (slow: thousands of assets)");
            Step("Import Game Assets", () => AssetRipperImporter.Import(folder));
            var count = BlueprinterAssets.GetGameAssetPaths().Length;
            Require(count > 0, $"no placeholders in {BlueprinterSettings.GameAssetRootFolder} after the import; check the log above");
            Log($"{count} game asset placeholders in {BlueprinterSettings.GameAssetRootFolder}; next: ImportTmpEssentials");
        }

        public static void ImportTmpEssentials()
        {
            if (File.Exists(TmpSettings))
            {
                Log("TMP Essentials already imported; next: RefreshOpReferences");
                return;
            }

            var tmp = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(TMPro.TMP_Settings).Assembly);
            Require(tmp != null, "the TextMeshPro package is not installed; it ships in the Blueprinter project template");
            var package = Path.Combine(tmp.resolvedPath, "Package Resources", "TMP Essential Resources.unitypackage");
            Require(File.Exists(package), $"{package} is missing; reinstall com.unity.textmeshpro");

            Log($"importing {package} (not Examples & Extras)");
            Step("Import TMP Essentials", () =>
            {
                ExtractUnityPackage(package);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            });
            Require(AssetDatabase.LoadAssetAtPath<TMPro.TMP_Settings>(TmpSettings) != null, $"{TmpSettings} did not import");
            Log("TMP Essentials imported; next: RefreshOpReferences");
        }

        public static void RefreshOpReferences()
        {
            RequireAssemblies();
            RequireGameAssets();
            Log("refreshing op references");
            Step("Refresh Op References", OpReferenceIndex.Refresh);
            var index = OpReferenceIndex.Load();
            Require(index != null && index.Aircraft.Count > 0, "the op reference index lists no aircraft; check the game asset import");
            Log($"op references: {index.Aircraft.Count} aircraft, {index.Weapons.Count} weapons, {index.HangarUnits.Count} hangar units; next: BuildDoNotShip");
        }

        public static void BuildDoNotShip()
        {
            RequireAssemblies();
            RequireGameAssets();
            Log($"building the {BlueprinterSettings.GameAssetBundleName} bundle (slow)");
            Step("Build _donotship", ModBuilder.BuildGameAssets);
            Require(File.Exists(DoNotShipBundle), $"{DoNotShipBundle} was not written; check the log above");
            Log($"built {DoNotShipBundle} ({new FileInfo(DoNotShipBundle).Length} bytes); setup complete. next: BuildExampleMod");
        }

        public static void BuildExampleMod()
        {
            var output = OutputFolder();
            RequireAssemblies();
            RequireGameAssets();
            var mod = ExampleModName();
            if (AssetDatabase.IsValidFolder(BlueprinterAssets.GetModFolderPath(mod)))
            {
                Log($"example mod '{mod}' already imported");
            }
            else
            {
                Log($"importing the example mod '{mod}' from {ExampleZip}");
                SourceImportSession session = null;
                Step("Import Source ZIP", () => session = SourceImporter.CreateSession(ExampleZip));
                Require(session != null, $"Blueprinter could not read {ExampleZip}; check the log above");
                var unresolved = session.Mappings.Where(m => m.Replacement == null).Select(m => m.DisplayName).ToList();
                Require(unresolved.Count == 0,
                    $"the example references {unresolved.Count} game assets or scripts this project lacks ({string.Join(", ", unresolved.Take(5))}); " +
                    "import game assets from an export of the installed game version");
                Step("Import Source ZIP", () => SourceImporter.ApplyImport(session));
                Log($"imported example mod '{mod}' with {session.Mappings.Count} references resolved");
            }
            Build(mod, output, null, null);
        }

        public static void BuildMod()
        {
            var mod = Arg("-bpMod", "<folder name under " + BlueprinterSettings.ModRootFolder + ">");
            var output = OutputFolder();
            RequireAssemblies();
            RequireGameAssets();
            Build(mod, output, Arg("-bpDisplayName", null), Arg("-bpVersion", null));
        }

        public static void Verify()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ModBuilder).Assembly);
            var source = string.IsNullOrEmpty(package?.git?.hash) ? Path.GetFileName(package?.resolvedPath) : "commit " + package.git.hash;
            Log($"Blueprinter Editor {package?.version ?? "?"} ({source})");

            var installed = GameAssemblies.IsInstalled;
            var loaded = GameAssemblyLoaded();
            var placeholders = BlueprinterAssets.GetGameAssetPaths().Length;
            var tmp = File.Exists(TmpSettings);
            var index = OpReferenceIndex.Load();
            var aircraft = index == null ? 0 : index.Aircraft.Count;
            var bundle = File.Exists(DoNotShipBundle);
            var stages = new (string method, bool done, string detail)[]
            {
                ("ImportGameAssemblies", installed && loaded,
                    !installed ? "not imported" : loaded ? "game " + GameAssemblies.InstalledGameVersion : "imported but not compiled in; see the log for compile errors"),
                ("ImportGameAssets", placeholders > 0, placeholders + " placeholders"),
                ("ImportTmpEssentials", tmp, tmp ? TmpSettings : "missing"),
                ("RefreshOpReferences", aircraft > 0, index == null ? "no index" : aircraft + " aircraft indexed"),
                ("BuildDoNotShip", bundle, bundle ? DoNotShipBundle : "not built"),
            };

            foreach (var stage in stages)
                Log($"{(stage.done ? "done" : "TODO")} {stage.method}: {stage.detail}");

            var mods = BlueprinterAssets.GetModNames();
            Log($"mods: {(mods.Length == 0 ? "none" : string.Join(", ", mods))}");
            var next = stages.FirstOrDefault(stage => !stage.done).method;
            Log(next == null ? "setup complete; next: BuildExampleMod or BuildMod" : "next: " + next);
        }

        static void Build(string mod, string output, string displayName, string version)
        {
            var folder = BlueprinterAssets.GetModFolderPath(mod);
            if (!AssetDatabase.IsValidFolder(folder))
            {
                var mods = BlueprinterAssets.GetModNames();
                throw new ArgumentException($"no mod folder {folder}; mods in this project: {(mods.Length == 0 ? "none" : string.Join(", ", mods))}");
            }

            var info = ModInfo.Load(mod);
            displayName = string.IsNullOrWhiteSpace(displayName) ? info.displayName : displayName;
            var requested = version ?? info.version;
            if (!ModBuilder.ValidateVersion(requested, out version, true) || version != requested)
                throw new ArgumentException($"mod version '{requested}' is not like 1.2.3 or 1.2.3.4 (pass -bpVersion or fix {folder}/{BlueprinterSettings.ModInfoFileName})");

            // Unity skips rebuilding an unchanged bundle and the copy keeps its old timestamp, so the cached bundle goes first.
            var cached = Path.Combine(BundleCache, mod.ToLowerInvariant());
            File.Delete(cached);
            File.Delete(cached + ".manifest");

            Log($"building '{mod}' as '{displayName}' {version} into {output}");
            var started = DateTime.UtcNow.AddSeconds(-2);
            string built = null;
            Application.LogCallback watch = (message, stack, type) =>
            {
                if (type == LogType.Log && message.StartsWith(BuiltPrefix, StringComparison.Ordinal))
                    built = message.Substring(BuiltPrefix.Length).TrimEnd('\'');
            };
            Application.logMessageReceived += watch;
            try
            {
                Step("Build Mod", () => ModBuilder.Build(mod, displayName, version, output));
            }
            finally
            {
                Application.logMessageReceived -= watch;
            }

            Require(built != null, "Blueprinter built no .nobp; check the log above");
            var file = new FileInfo(built);
            Require(file.Exists && file.Length > 0 && file.LastWriteTimeUtc >= started, $"{built} is missing, empty or older than this build");
            Log($"built {file.FullName} ({file.Length} bytes)");
        }

        // Blueprinter's steps log an error and return instead of throwing; this turns those errors, and any exception, into
        // a throw. Other errors are reported, not fatal: a first _donotship build logs Unity shader compiler errors for URP
        // variants over the d3d11 sampler limit and still builds the bundle, so each caller checks the step's output instead.
        static void Step(string name, Action step)
        {
            var errors = new List<string>();
            var others = new List<string>();
            Application.LogCallback capture = (message, stack, type) =>
            {
                if (type == LogType.Exception || ((type == LogType.Error || type == LogType.Assert) && message.Contains("[Blueprinter]")))
                    errors.Add(message);
                else if (type == LogType.Error || type == LogType.Assert)
                    others.Add(message.Split('\n')[0]);
            };
            Application.logMessageReceived += capture;
            try
            {
                step();
            }
            finally
            {
                Application.logMessageReceived -= capture;
            }

            if (errors.Count > 0)
                throw new InvalidOperationException($"{name} failed with {errors.Count} error(s); first: {errors[0]}");
            if (others.Count > 0)
                Log($"{name} logged {others.Count} errors outside Blueprinter, not counted as failure: {string.Join(" | ", others.Distinct().Take(3))}");
        }

        // AssetDatabase.ImportPackage only queues the import, and a batch run quits before the queue runs, so the package
        // (a gzip tar of <guid>/pathname, <guid>/asset and <guid>/asset.meta entries) is unpacked here instead.
        static void ExtractUnityPackage(string package)
        {
            var entries = new Dictionary<string, Dictionary<string, byte[]>>();
            using (var tar = new GZipStream(File.OpenRead(package), CompressionMode.Decompress))
            {
                var header = new byte[512];
                while (ReadBlock(tar, header) && header[0] != 0)
                {
                    var name = Encoding.ASCII.GetString(header, 0, 100).TrimEnd('\0');
                    var size = Convert.ToInt64(Encoding.ASCII.GetString(header, 124, 12).Trim('\0', ' '), 8);
                    var data = new byte[size];
                    ReadBlock(tar, data);
                    ReadBlock(tar, new byte[(512 - size % 512) % 512]);

                    var parts = name.StartsWith("./", StringComparison.Ordinal) ? name.Substring(2).Split('/') : name.Split('/');
                    var isFile = header[156] == '0' || header[156] == 0;
                    if (!isFile || parts.Length != 2)
                        continue;
                    if (!entries.TryGetValue(parts[0], out var entry))
                        entries[parts[0]] = entry = new Dictionary<string, byte[]>();
                    entry[parts[1]] = data;
                }
            }

            foreach (var entry in entries.Values)
            {
                if (!entry.TryGetValue("pathname", out var pathname))
                    continue;
                var path = Encoding.UTF8.GetString(pathname).Split('\n')[0].Trim();
                Require(path.StartsWith("Assets/", StringComparison.Ordinal) && !path.Contains(".."), $"{package} holds a path outside Assets: {path}");
                if (entry.TryGetValue("asset", out var asset))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, asset);
                }
                else
                {
                    Directory.CreateDirectory(path);
                }
                if (entry.TryGetValue("asset.meta", out var meta))
                    File.WriteAllBytes(path + ".meta", meta);
            }
        }

        static bool ReadBlock(Stream stream, byte[] buffer)
        {
            var read = 0;
            while (read < buffer.Length)
            {
                var got = stream.Read(buffer, read, buffer.Length - read);
                if (got == 0)
                    return false;
                read += got;
            }
            return true;
        }

        static bool AssembliesInstalledFrom(string managed, string version)
        {
            if (!GameAssemblies.IsInstalled || GameAssemblies.InstalledGameVersion != version)
                return false;
            var installed = BlueprinterAssets.ToAbsolutePath(GameAssemblies.GeneratedPackagePath + "/Assembly-CSharp.dll");
            return FileHash(installed) == FileHash(Path.Combine(managed, "Assembly-CSharp.dll"));
        }

        static string FileHash(string path)
        {
            using (var md5 = MD5.Create())
            using (var stream = File.OpenRead(path))
                return Convert.ToBase64String(md5.ComputeHash(stream));
        }

        static bool GameAssemblyLoaded()
        {
            return AppDomain.CurrentDomain.GetAssemblies().Any(assembly => assembly.GetName().Name == "Assembly-CSharp");
        }

        static void RequireAssemblies()
        {
            Require(GameAssemblies.IsInstalled, "game assemblies are not imported; run ImportGameAssemblies first");
            Require(GameAssemblyLoaded(), $"{GameAssemblies.GeneratedPackagePath} is present but Assembly-CSharp did not load; look for compile errors in the log");
            InitializeGameUniTask();
        }

        // The game ships a player build of UniTask without its editor bootstrap, and game OnValidate code run by asset
        // import and bundle builds schedules UniTask work, which throws until UniTask's runtime initializer has run.
        static void InitializeGameUniTask()
        {
            var helper = Type.GetType("Cysharp.Threading.Tasks.PlayerLoopHelper, UniTask");
            Require(helper != null, $"the game's UniTask.dll is not loaded from {GameAssemblies.GeneratedPackagePath}; rerun ImportGameAssemblies");
            NonPublicStatic(helper, "Init").Invoke(null, null);
        }

        static MethodInfo NonPublicStatic(Type type, string name)
        {
            var method = type.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (method == null)
                throw new MissingMethodException($"the game's UniTask changed: {type.FullName}.{name}() not found");
            return method;
        }

        static void RequireGameAssets()
        {
            Require(BlueprinterAssets.GetGameAssetPaths().Length > 0, $"{BlueprinterSettings.GameAssetRootFolder} holds no game assets; run ImportGameAssets first");
        }

        static string DoNotShipBundle => Path.Combine(BundleCache, BlueprinterSettings.GameAssetBundleName).Replace('\\', '/');

        static string ExampleModName()
        {
            Require(File.Exists(ExampleZip), $"{ExampleZip} is missing; it ships with the Blueprinter project template");
            using (var zip = ZipFile.OpenRead(ExampleZip))
            {
                var entry = zip.GetEntry(SourceArchive.ManifestFileName);
                Require(entry != null, $"{ExampleZip} has no {SourceArchive.ManifestFileName}");
                using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
                    return JsonUtility.FromJson<SourceManifest>(reader.ReadToEnd()).modName;
            }
        }

        static string OutputFolder()
        {
            var output = Path.GetFullPath(Arg("-bpOut", "<folder for the .nobp>"));
            foreach (var protectedFolder in new[] { BlueprinterSettings.ModRootFolder, BlueprinterSettings.GameAssetRootFolder })
            {
                if (BlueprinterAssets.IsPathUnder(output, BlueprinterAssets.ToAbsolutePath(protectedFolder)))
                    throw new ArgumentException($"-bpOut '{output}' is inside {protectedFolder}; pick a folder outside it");
            }
            return output;
        }

        // A missing required argument throws; pass hint null for an optional one.
        static string Arg(string name, string hint)
        {
            var args = Environment.GetCommandLineArgs();
            var at = Array.IndexOf(args, name);
            if (at >= 0 && at + 1 < args.Length && !args[at + 1].StartsWith("-", StringComparison.Ordinal))
                return args[at + 1];
            if (hint != null)
                throw new ArgumentException($"pass {name} {hint}");
            return null;
        }

        static void Require(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static void Log(string message)
        {
            Debug.Log(Tag + message);
        }
    }
}
