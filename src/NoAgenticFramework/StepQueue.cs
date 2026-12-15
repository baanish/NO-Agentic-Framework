using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NoAgenticFramework.Shared;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// <c>at_step</c> (<see cref="StepStamps"/>): the mission's physics step clock, and the stamped commands waiting for their step.
/// The clock counts from the fixed time of the last physics step before MissionManager.StartMission (MissionManager.cs:356),
/// so every callback of one step reads the same count whatever the script order. A pending command runs in this component's
/// FixedUpdate on its step, which the execution order puts before the game's own physics code, so an input it sets is used on
/// that step. A mission start drops what is pending.
/// </summary>
[DefaultExecutionOrder(-10000)]
internal sealed class StepQueue : MonoBehaviour
{
    sealed class Pending(long step, long order, Action run, Action<string> drop)
    {
        public long Step { get; } = step;
        public long Order { get; } = order;
        public Action Run { get; } = run;
        public Action<string> Drop { get; } = drop;
    }

    static double? start;
    static long arrivals;
    static readonly List<Pending> pending = new();

    /// <summary>Physics steps the running mission has completed; null before a mission starts.</summary>
    internal static long? Step => start is { } s ? (long)Math.Round((Time.fixedTimeAsDouble - s) / Time.fixedDeltaTime) : null;

    internal static void Patch(Harmony harmony)
    {
        var startMission = AccessTools.DeclaredMethod(typeof(MissionManager), nameof(MissionManager.StartMission));
        if (startMission is null || Plugin.PatchSite(harmony, "the step clock", () => harmony.Patch(startMission, prefix: new HarmonyMethod(typeof(StepQueue), nameof(StartMissionPrefix))), startMission) != "")
        {
            Plugin.Log.LogWarning("at_step is refused: MissionManager.StartMission is missing in this game build.");
        }
    }

    static void StartMissionPrefix()
    {
        start = Time.fixedTimeAsDouble;
        DropAll("dropped: the mission started again before its step");
    }

    /// <summary>Drops every pending command unrun, each traced as refused with <paramref name="why"/>.</summary>
    internal static void DropAll(string why)
    {
        var dropped = pending.ToList();
        pending.Clear();
        dropped.ForEach(p => p.Drop(why));
    }

    /// <summary>
    /// Queues <paramref name="run"/> for the step <paramref name="stamp"/> names, or refuses it. <paramref name="drop"/> tells
    /// the trace when a mission start drops it unrun.
    /// </summary>
    internal static Dictionary<string, object?> Enqueue(string stamp, Action<long> run, Action<string> drop)
    {
        if (Step is not { } now)
        {
            return Plugin.Refuse("at_step needs a running mission: no mission has started");
        }

        if (StepStamps.Resolve(stamp, now) is not { } at)
        {
            return Plugin.Refuse($"at_step={stamp} is refused: use {StepStamps.Valid}");
        }

        if (pending.Count >= StepStamps.Limit)
        {
            return Plugin.Refuse($"{StepStamps.Limit} stamped commands are already pending; send the next once one has run");
        }

        pending.Add(new Pending(at.Step, arrivals++, () => run(at.Step), drop));
        return Plugin.Ok((ReplyFields.Queued, true), (CommandArgs.AtStep, at.Step), (ReplyFields.Late, at.Late));
    }

    void FixedUpdate()
    {
        if (Step is not { } now || pending.Count == 0)
        {
            return;
        }

        var due = pending.Where(p => p.Step <= now).OrderBy(p => p.Step).ThenBy(p => p.Order).ToList();
        pending.RemoveAll(due.Contains);
        foreach (var p in due)
        {
            try
            {
                p.Run();
            }
            catch (Exception e)
            {
                p.Drop($"failed on step {p.Step}: {e.Message}");
            }
        }
    }
}
