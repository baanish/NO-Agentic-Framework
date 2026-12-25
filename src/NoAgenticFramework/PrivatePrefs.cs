using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using HarmonyLib;
using NoAgenticFramework;
using NoAgenticFramework.Shared;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Doorstop
{
    /// <summary>
    /// What Doorstop starts in every test game, a bare peer included, before Unity opens PlayerPrefs: the game gets its private
    /// copy (<see cref="PrivatePrefs"/>), then BepInEx starts as it would by itself, except in a bare peer. A game that can't get
    /// its copy ends here, before it has a window or has written a value, and leaves the reason for the runner. So does one that
    /// Steam starts after its run has ended, when the framework is gone from its BepInEx.
    /// </summary>
    public static class Entrypoint
    {
        public static void Start()
        {
            string[] args = Environment.GetCommandLineArgs();
            string runDir = Path.GetDirectoryName(args[Array.IndexOf(args, "-logFile") + 1])!, state = Path.Combine(runDir, Protocol.PrivatePrefsState);
            int bepInEx = Array.IndexOf(args, Protocol.BepInExFlag);
            bool bare = bepInEx < 0;
            string preloader = bare ? "" : Path.Combine(args[bepInEx + 1], "core", "BepInEx.Preloader.dll");
            string plugin = bare ? "" : Path.Combine(args[bepInEx + 1], "plugins", "NoAgenticFramework", "NoAgenticFramework.dll");
            try
            {
                if (!bare && !File.Exists(plugin))
                {
                    throw new FileNotFoundException("the framework is gone from " + args[bepInEx + 1] + ", so this game's run has ended");
                }

                PrivatePrefs.Hold(Path.Combine(runDir, Protocol.PrivatePrefsFile), mute: bare && !args.Contains(Protocol.SoundFlag));
                File.WriteAllText(state, Protocol.PrivatePrefsReady);
            }
            catch (Exception e)
            {
                try
                {
                    File.WriteAllText(state, e.Message);
                }
                finally
                {
                    Process.GetCurrentProcess().Kill();
                }
            }

            if (bare)
            {
                PrivatePrefs.MarkWithoutPlugin();
                return;
            }

            // BepInEx takes its root folder from this variable, which names this DLL.
            Environment.SetEnvironmentVariable("DOORSTOP_INVOKE_DLL_PATH", preloader);
            Assembly.LoadFile(preloader).GetType("Doorstop.Entrypoint", throwOnError: true)!.GetMethod("Start")!.Invoke(null, null);
            SingleCopy.Keep(plugin);
        }
    }
}

namespace NoAgenticFramework
{
    /// <summary>
    /// Makes BepInEx run the copy of this DLL that Doorstop started. A second copy from the profile would leave this one idle,
    /// and a mod's lookup by name, compiled reference or Harmony patch would reach the idle one without an error.
    /// </summary>
    static class SingleCopy
    {
        static string plugin = "";

        /// <summary>Call it once BepInEx's preloader has started, which loads Harmony, and before its chainloader loads the plugins.</summary>
        internal static void Keep(string pluginPath)
        {
            plugin = Path.GetFullPath(pluginPath);
            new Harmony(Protocol.PluginGuid).Patch(AccessTools.Method(typeof(Assembly), nameof(Assembly.LoadFile), new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(SingleCopy), nameof(LoadFilePrefix)) { priority = Priority.First });
        }

        /// <summary>
        /// Mono returns the assembly it already has for a path it loaded before. Only the path is changed, since BepInEx's own
        /// prefix on LoadFile loads whatever path it is given, even when the original is skipped.
        /// </summary>
        static void LoadFilePrefix(ref string __0)
        {
            if (string.Equals(__0, plugin, StringComparison.OrdinalIgnoreCase))
            {
                __0 = typeof(SingleCopy).Assembly.Location;
            }
        }
    }

    /// <summary>
    /// The game's own copy of the player's PlayerPrefs, a registry file in the run folder, so nothing a test game reads, writes
    /// or deletes there ever reaches the player's key, whenever the player starts the game. Unity opens the key by name through
    /// two functions UnityPlayer.dll imports; both are pointed here, and only the game's own key path goes to the copy, so
    /// Steam, the graphics driver and every other library keep the real registry.
    /// </summary>
    static class PrivatePrefs
    {
        const string Company = @"Software\Shockfront", Key = Company + @"\NuclearOption";
        static readonly IntPtr CurrentUser = new IntPtr(unchecked((int)0x80000001));

        // Unity calls these for as long as the process lives, so the garbage collector must never take them.
        static readonly OpenKey Open = (key, path, options, access, opened) => RegOpenKeyEx(For(key, path), path, options, access, opened);
        static readonly CreateKey Create = (key, path, opened) => RegCreateKey(For(key, path), path, opened);

        static IntPtr copy;

        static IntPtr For(IntPtr key, IntPtr path) =>
            key == CurrentUser && Marshal.PtrToStringUni(path) is { } name && name.StartsWith(Company, StringComparison.OrdinalIgnoreCase) ? copy : key;

        /// <summary>Copies the player's values into <paramref name="file"/>, with the game's Tacview auto-start off, and points Unity at them; with <paramref name="mute"/> the copy's master volume is 0.</summary>
        internal static void Hold(string file, bool mute)
        {
            Check(RegLoadAppKey(file, out copy, AllAccess, 0, 0), "creating " + file);
            Check(RegCreateKeyEx(copy, Key, 0, null, 0, AllAccess, IntPtr.Zero, out var to, IntPtr.Zero), "creating the key in " + file);
            Check(RegOpenKeyEx(CurrentUser, Key, 0, Read, out var from), "opening the player's PlayerPrefs");
            var name = new StringBuilder(MaxNameChars);
            var data = new byte[1 << 20];
            for (int i = 0; ; i++)
            {
                int chars = name.Capacity, size = data.Length;
                int error = RegEnumValue(from, i, name, ref chars, IntPtr.Zero, out int type, data, ref size);
                if (error == NoMoreItems)
                {
                    break;
                }

                Check(error, "reading the player's PlayerPrefs");
                Check(RegSetValueEx(to, name.ToString(), 0, type, data, size), "copying " + name);
            }

            RegCloseKey(from);
            // With the player's auto-start on, the game would record every mission into their own Tacview folder. Its -RecordTacview argument still records.
            Check(RegSetValueEx(to, Protocol.PrefName("TacviewAutoStartRecording"), 0, Dword, new byte[sizeof(int)], sizeof(int)), "turning Tacview auto-start off in the copy");
            if (mute)
            {
                // As the audio menu's slider sets it (AudioMixerVolume.SetValue): Unity keeps a float as an 8-byte double under REG_DWORD.
                Check(RegSetValueEx(to, Protocol.PrefName("MasterVolume"), 0, Dword, new byte[sizeof(double)], sizeof(double)), "muting the copy");
            }

            RegCloseKey(to);
            var unity = GetModuleHandle("UnityPlayer.dll");
            Import(unity, "RegOpenKeyExW", Open);
            Import(unity, "RegCreateKeyW", Create);
        }

        /// <summary>
        /// Writes this process's PID through Unity's own PlayerPrefs, so the runner can check where the game's writes land: the PID
        /// must be in the private copy and never in the player's key.
        /// </summary>
        internal static void Mark() => PlayerPrefs.SetInt(Protocol.PrivatePrefsMark, Process.GetCurrentProcess().Id);

        /// <summary>
        /// <see cref="Mark"/> in a bare peer, which has no plugin to call it, once its first scene has loaded. No Unity type may be
        /// touched before the game's own code is loaded.
        /// </summary>
        internal static void MarkWithoutPlugin() => AppDomain.CurrentDomain.AssemblyLoad += (_, load) =>
        {
            if (load.LoadedAssembly.GetName().Name == "Assembly-CSharp")
            {
                FirstScene.Watch();
            }
        };

        static class FirstScene
        {
            internal static void Watch() => SceneManager.sceneLoaded += Loaded;

            static void Loaded(Scene scene, LoadSceneMode mode)
            {
                SceneManager.sceneLoaded -= Loaded;
                Mark();
            }
        }

        /// <summary>Points <paramref name="module"/>'s import of <paramref name="function"/> at <paramref name="replacement"/>, in its import address table.</summary>
        static void Import(IntPtr module, string function, Delegate replacement)
        {
            const int importDirectory = 0x90, descriptorSize = 20, firstThunk = 16;
            int header = Marshal.ReadInt32(module, 0x3C);
            for (var library = module + Marshal.ReadInt32(module, header + importDirectory); Marshal.ReadInt32(library) != 0; library += descriptorSize)
            {
                var names = module + Marshal.ReadInt32(library);
                for (int i = 0; Marshal.ReadInt64(names, i * IntPtr.Size) is var entry && entry != 0; i++)
                {
                    // A negative entry is an import by number; any other is the offset of a 2-byte hint and the name.
                    if (entry < 0 || Marshal.PtrToStringAnsi(module + (int)entry + 2) != function)
                    {
                        continue;
                    }

                    var slot = module + Marshal.ReadInt32(library, firstThunk) + i * IntPtr.Size;
                    if (!VirtualProtect(slot, (UIntPtr)(ulong)IntPtr.Size, ReadWrite, out int before))
                    {
                        throw new IOException($"redirecting {function} failed: Win32 error {Marshal.GetLastWin32Error()}");
                    }

                    Marshal.WriteIntPtr(slot, Marshal.GetFunctionPointerForDelegate(replacement));
                    VirtualProtect(slot, (UIntPtr)(ulong)IntPtr.Size, before, out _);
                    return;
                }
            }

            throw new IOException($"UnityPlayer.dll no longer imports {function}, so the game can't be given its own PlayerPrefs");
        }

        static void Check(int error, string doing)
        {
            if (error != 0)
            {
                throw new IOException($"{doing} failed: Win32 error {error}");
            }
        }

        const int AllAccess = 0xF003F, Read = 0x20019, Dword = 4, NoMoreItems = 259, MaxNameChars = 16384, ReadWrite = 4;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        delegate int OpenKey(IntPtr key, IntPtr path, int options, int access, IntPtr opened);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        delegate int CreateKey(IntPtr key, IntPtr path, IntPtr opened);

        [DllImport("advapi32.dll", EntryPoint = "RegOpenKeyExW")]
        static extern int RegOpenKeyEx(IntPtr key, IntPtr path, int options, int access, IntPtr opened);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegOpenKeyExW")]
        static extern int RegOpenKeyEx(IntPtr key, string path, int options, int access, out IntPtr opened);

        [DllImport("advapi32.dll", EntryPoint = "RegCreateKeyW")]
        static extern int RegCreateKey(IntPtr key, IntPtr path, IntPtr opened);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegCreateKeyExW")]
        static extern int RegCreateKeyEx(IntPtr key, string path, int reserved, string? type, int options, int access, IntPtr security, out IntPtr opened, IntPtr disposition);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegLoadAppKeyW")]
        static extern int RegLoadAppKey(string file, out IntPtr key, int access, int options, int reserved);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegEnumValueW")]
        static extern int RegEnumValue(IntPtr key, int index, StringBuilder name, ref int chars, IntPtr reserved, out int type, byte[] data, ref int size);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegSetValueExW")]
        static extern int RegSetValueEx(IntPtr key, string name, int reserved, int type, byte[] data, int size);

        [DllImport("advapi32.dll")]
        static extern int RegCloseKey(IntPtr key);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
        static extern IntPtr GetModuleHandle(string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool VirtualProtect(IntPtr address, UIntPtr size, int protection, out int before);
    }
}
