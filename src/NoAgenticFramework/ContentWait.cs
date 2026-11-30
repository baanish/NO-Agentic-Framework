using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NoAgenticFramework.Shared;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// Holds the game's command-line start (<c>-autoHost</c>, <c>-autoConnect</c>) until every jsonKey the runner names with
/// <see cref="Protocol.AwaitKeysFlag"/> is in the Encyclopedia's units or weapon mounts. The start waits only for the main menu
/// (CommandLineArgParser.parseAutoHost awaits MainMenu.WaitForLoaded), while a content addon such as Blueprinter registers
/// its units from a coroutine it starts in Encyclopedia.AfterLoad, after its bundle cache is built. In a fresh profile that
/// can end after the mission has seated its player, which then spawns no aircraft ("Unit Type ... not found in
/// Encyclopedia"). After <see cref="Protocol.AwaitKeysTimeoutS"/> the start goes on, and the log names the missing keys.
/// </summary>
static class ContentWait
{
    static string[] keys = Array.Empty<string>();

    public static void Patch(Harmony harmony, string[] args)
    {
        int at = Array.IndexOf(args, Protocol.AwaitKeysFlag);
        if (at < 0 || at + 1 >= args.Length)
        {
            return;
        }

        keys = args[at + 1].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        var wait = AccessTools.DeclaredMethod(typeof(MainMenu), nameof(MainMenu.WaitForLoaded));
        Plugin.PatchSite(harmony, "holding the mission start for content addons", () => harmony.Patch(wait, postfix: new HarmonyMethod(typeof(ContentWait), nameof(WaitForLoadedPostfix))), wait);
    }

    static void WaitForLoadedPostfix(ref UniTask __result, CancellationToken cancellation) => __result = ThenKeys(__result, cancellation);

    static List<string> Missing() => keys.Where(k => Encyclopedia.Lookup?.ContainsKey(k) != true && Encyclopedia.WeaponLookup?.ContainsKey(k) != true).ToList();

    static async UniTask ThenKeys(UniTask loaded, CancellationToken cancellation)
    {
        await loaded;
        if (Missing().Count == 0)
        {
            return;
        }

        float started = Time.realtimeSinceStartup;
        Plugin.Log.LogInfo($"Holding the mission start until the Encyclopedia lists {string.Join(", ", Missing())}");
        await UniTask.WaitUntil(() => Missing().Count == 0 || Time.realtimeSinceStartup - started > Protocol.AwaitKeysTimeoutS, PlayerLoopTiming.Update, cancellation);
        if (Missing() is { Count: > 0 } missing)
        {
            Plugin.Log.LogWarning($"Starting the mission without {string.Join(", ", missing)}: not in the Encyclopedia after {Protocol.AwaitKeysTimeoutS} s");
            return;
        }

        Plugin.Log.LogInfo($"The Encyclopedia lists every awaited key after {Time.realtimeSinceStartup - started:0.0} s");
    }
}
