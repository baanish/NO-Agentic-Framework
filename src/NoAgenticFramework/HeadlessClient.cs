using HarmonyLib;
using NuclearOption.BuildScripts;
using NuclearOption.NetworkTransforms;
using UnityEngine;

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
    }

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
