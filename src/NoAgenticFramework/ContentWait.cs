using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NoAgenticFramework.Shared;
using NuclearOption.Networking;
using NuclearOption.SceneLoading;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// Holds the game's command-line start (<c>-autoHost</c>, <c>-autoConnect</c>) and a <c>--join</c> client's join
/// (<see cref="RemoteJoin"/>) until the main menu has finished starting up (<see cref="MenuStarted"/>) and every
/// jsonKey the runner names with <see cref="Protocol.AwaitKeysFileName"/> is in the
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
    static bool startupLoaded;

    public static void Patch(Harmony harmony, string runDir)
    {
        string file = Path.Combine(runDir, Protocol.AwaitKeysFileName);
        keys = File.Exists(file) ? File.ReadAllLines(file).Where(k => k.Length > 0).ToArray() : Array.Empty<string>();
        var wait = AccessTools.DeclaredMethod(typeof(MainMenu), nameof(MainMenu.WaitForLoaded));
        var load = AccessTools.DeclaredMethod(typeof(MainMenuResourceLoader), nameof(MainMenuResourceLoader.FinishLoad));
        Plugin.PatchSite(harmony, "holding the mission start for the main menu and content addons", () =>
        {
            harmony.Patch(load, postfix: new HarmonyMethod(typeof(ContentWait), nameof(FinishLoadPostfix)));
            harmony.Patch(wait, postfix: new HarmonyMethod(typeof(ContentWait), nameof(WaitForLoadedPostfix)));
        }, load, wait);
    }

    /// <summary>Last, so the task it awaits includes what a content addon host's own postfix adds to it.</summary>
    [HarmonyPriority(Priority.Last)]
    static void FinishLoadPostfix(ref UniTask __result) => __result = ThenStartupLoaded(__result);

    static async UniTask ThenStartupLoaded(UniTask load)
    {
        try
        {
            await load;
        }
        finally
        {
            startupLoaded = true;
        }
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

    /// <summary>Holds the <paramref name="what"/> until <see cref="StartRules.StartGoesOn"/>, for at most <see cref="Protocol.AwaitKeysTimeoutS"/>.</summary>
    public static async UniTask Hold(string what, CancellationToken cancellation)
    {
        if (GoesOn(0))
        {
            return;
        }

        float started = Time.realtimeSinceStartup;
        string held = Lacking();
        bool temporaryGame = false;
        Plugin.Log.LogInfo($"Holding the {what} for {held}");
        holding = true;
        try
        {
            await UniTask.WaitUntil(() =>
            {
                temporaryGame |= !startupLoaded && NetworkManagerNuclearOption.i.Server.Active;
                return GoesOn(Time.realtimeSinceStartup - started);
            }, PlayerLoopTiming.Update, cancellation);
        }
        finally
        {
            holding = false;
        }

        string meanwhile = temporaryGame ? "; a temporary game was up meanwhile" : "";
        if (!GoesOn(0))
        {
            Plugin.Log.LogWarning($"Releasing the {what} after {Protocol.AwaitKeysTimeoutS} s without {Lacking()}{meanwhile}");
            return;
        }

        Plugin.Log.LogInfo($"Releasing the {what} after {Time.realtimeSinceStartup - started:0.0} s, held for {held}{meanwhile}");
    }

    /// <summary>
    /// Whether the main menu's last startup step (MainMenu.StartAsync: GameManager.SetGameState(Menu), then SetupGame) has run.
    /// The game state starts Uninitialized, and only a temporary game hosted inside the startup load sets one before that step.
    /// </summary>
    static bool MenuStarted => GameManager.gameState != GameState.Uninitialized;

    static bool GoesOn(double heldS) => StartRules.StartGoesOn(MenuStarted, startupLoaded, Missing().Count, heldS);

    static string Lacking() => string.Join(" and ", new[]
    {
        MenuStarted && startupLoaded ? null : "the main menu's startup",
        Missing() is { Count: > 0 } missing ? string.Join(", ", missing) + " in the Encyclopedia" : null,
    }.Where(s => s is not null));
}
