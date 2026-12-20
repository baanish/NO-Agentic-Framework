using HarmonyLib;
using NuclearOption.BuildScripts;
using NuclearOption.NetworkTransforms;
using NuclearOption.PhysicalHUD;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace NoAgenticFramework;

/// <summary>
/// A framework client the runner starts with <c>-batchmode -nographics</c> (a group peer's <c>"headless"</c>). The game takes a
/// headless process for its dedicated server and starts one unless a command-line start has claimed it, which
/// <c>-autoConnect</c> doesn't; and its transform batcher reads <c>Camera.main</c> every frame, which the waiting scene lacks.
/// Both fixes adapted from notestpilot (https://github.com/clankagent/notestpilot, MIT, Copyright (c) 2026 clankagent).
/// </summary>
static class HeadlessClient
{
    public static void Patch(Harmony harmony)
    {
        if (!Application.isBatchMode)
        {
            return;
        }

        CommandLineArgParser.IsAutoStart = true;
        var visualUpdate = AccessTools.DeclaredMethod(typeof(SendTransformBatcher), "VisualUpdate");
        Plugin.PatchSite(harmony, "running headless", () => harmony.Patch(visualUpdate, prefix: new HarmonyMethod(typeof(HeadlessClient), nameof(VisualUpdatePrefix))), visualUpdate);

        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
        {
            var markers = AccessTools.DeclaredMethod(typeof(PhysicalHUDMarkerManager), nameof(PhysicalHUDMarkerManager.Refresh));
            var shake = AccessTools.DeclaredMethod(typeof(CameraStateManager), nameof(CameraStateManager.ShakeCamera));
            Plugin.PatchSite(harmony, "skipping headless HUD drawing", () => harmony.Patch(markers, prefix: new HarmonyMethod(typeof(HeadlessClient), nameof(RefreshPrefix))), markers);
            Plugin.PatchSite(harmony, "skipping headless camera shake", () => harmony.Patch(shake, prefix: new HarmonyMethod(typeof(HeadlessClient), nameof(ShakeCameraPrefix))), shake);
        }
    }

    static bool RefreshPrefix(ref JobHandle ___jobHandle)
    {
        ___jobHandle.Complete();
        return false;
    }

    static bool ShakeCameraPrefix() => false;

    static void VisualUpdatePrefix()
    {
        if (Camera.main != null)
        {
            return;
        }

        // Scene-owned and rendering nothing: it goes with the scene that had no camera.
        var view = new GameObject("NO Agentic headless view") { tag = "MainCamera" };
        view.AddComponent<Camera>().cullingMask = 0;
    }
}
