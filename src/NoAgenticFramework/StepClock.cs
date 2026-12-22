using System;
using HarmonyLib;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// The mission's physics step clock (<see cref="Shared.SampleFields.MissionStep"/>). It counts from the fixed time of the last
/// physics step before MissionManager.StartMission, so every callback of one step reads the same count whatever the script order.
/// </summary>
internal static class StepClock
{
    static double? start;

    /// <summary>Physics steps the running mission has completed; null before a mission starts.</summary>
    internal static long? Step => start is { } s ? (long)Math.Round((Time.fixedTimeAsDouble - s) / Time.fixedDeltaTime) : null;

    internal static void Patch(Harmony harmony)
    {
        var startMission = AccessTools.DeclaredMethod(typeof(MissionManager), nameof(MissionManager.StartMission));
        Plugin.PatchSite(harmony, "the mission step clock (MissionManager.StartMission)", () => harmony.Patch(startMission, prefix: new HarmonyMethod(typeof(StepClock), nameof(StartMissionPrefix))), startMission);
    }

    static void StartMissionPrefix() => start = Time.fixedTimeAsDouble;
}
