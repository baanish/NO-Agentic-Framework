using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NoAgenticFramework.Shared;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// Holds the game's command-line start (<c>-autoHost</c>, <c>-autoConnect</c>) and a <c>--join</c> client's join
/// (<see cref="RemoteJoin"/>) until every jsonKey the runner names with <see cref="Protocol.AwaitKeysFileName"/> is in the
/// Encyclopedia's units or weapon mounts. The start waits only for the main menu (CommandLineArgParser.parseAutoHost awaits
/// MainMenu.WaitForLoaded), while a content addon such as Blueprinter registers its units from a coroutine it starts in
/// Encyclopedia.AfterLoad, after its bundle cache is built. In a fresh profile that can end after the mission has seated its
/// player, which then spawns no aircraft ("Unit Type ... not found in Encyclopedia"). A client that connects first registers
/// its spawnable prefabs without the late units (NetworkManagerNuclearOption.RegisterPrefabs) and reads each unit the host
/// sends by its index in the Encyclopedia's list (DefinitionWriters.ReadNetworkDefinition). After
/// <see cref="Protocol.AwaitKeysTimeoutS"/> the start or join goes on, and the log names the missing keys.
/// </summary>
static class ContentWait
{
    static string[] keys = Array.Empty<string>();
    static bool holding;

    public static void Patch(Harmony harmony, string runDir)
    {
        string file = Path.Combine(runDir, Protocol.AwaitKeysFileName);
        keys = File.Exists(file) ? File.ReadAllLines(file).Where(k => k.Length > 0).ToArray() : Array.Empty<string>();
        if (keys.Length == 0)
        {
            return;
        }

        var wait = AccessTools.DeclaredMethod(typeof(MainMenu), nameof(MainMenu.WaitForLoaded));
        Plugin.PatchSite(harmony, "holding the mission start for content addons", () => harmony.Patch(wait, postfix: new HarmonyMethod(typeof(ContentWait), nameof(WaitForLoadedPostfix))), wait);
    }

    static void WaitForLoadedPostfix(ref UniTask __result, CancellationToken cancellation) => __result = ThenKeys(__result, cancellation);

    /// <summary>The keys the start is held for right now, which ready reports, so a run that times out names them.</summary>
    public static List<string> Awaiting() => holding ? Missing() : new List<string>();

    static List<string> Missing() => keys.Where(k => Encyclopedia.Lookup?.ContainsKey(k) != true && Encyclopedia.WeaponLookup?.ContainsKey(k) != true).ToList();

    static async UniTask ThenKeys(UniTask loaded, CancellationToken cancellation)
    {
        await loaded;
        await Hold("mission start", cancellation);
    }

    /// <summary>Holds the <paramref name="what"/> until the Encyclopedia lists every awaited key, or for at most <see cref="Protocol.AwaitKeysTimeoutS"/>.</summary>
    public static async UniTask Hold(string what, CancellationToken cancellation)
    {
        if (Missing().Count == 0)
        {
            return;
        }

        float started = Time.realtimeSinceStartup;
        Plugin.Log.LogInfo($"Holding the {what} until the Encyclopedia lists {string.Join(", ", Missing())}");
        holding = true;
        try
        {
            await UniTask.WaitUntil(() => Missing().Count == 0 || Time.realtimeSinceStartup - started > Protocol.AwaitKeysTimeoutS, PlayerLoopTiming.Update, cancellation);
        }
        finally
        {
            holding = false;
        }

        if (Missing() is { Count: > 0 } missing)
        {
            Plugin.Log.LogWarning($"Releasing the {what} without {string.Join(", ", missing)}: not in the Encyclopedia after {Protocol.AwaitKeysTimeoutS} s");
            return;
        }

        Plugin.Log.LogInfo($"The Encyclopedia lists every awaited key after {Time.realtimeSinceStartup - started:0.0} s");
    }
}
