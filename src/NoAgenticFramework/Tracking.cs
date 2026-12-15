using System.Collections.Generic;
using NoAgenticFramework.Shared;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// <c>track</c>: the player's side holds a live track on a named unit at any range, as if a friendly sensor watched it. Each
/// held unit is reported through FactionHQ.CmdUpdateTrackingInfo once a sim second, the call the player's own warning
/// receivers and laser designator make (MissileWarning.cs:86, LaserDesignator.cs:103), which updates the HQ's tracking
/// database as RevealUnitOutcome does for a mission's reveal (FactionHQ.cs:2032-2056). A track over 4 s old reads as
/// outdated (FactionHQ.IsTargetBeingTracked), so one report a second keeps it live. It skips TargetDetector's recon reward,
/// so it earns the player nothing.
/// </summary>
internal static class Tracking
{
    const float ReportEveryS = 1f;

    static readonly List<(Unit Unit, string Name)> held = new();
    static float reportedAt = float.NegativeInfinity;
    public static Trace? RestartTrace;

    public static void RestartPrefix()
    {
        if (RestartTrace is { } trace) Forget(trace);
    }

    /// <summary>Whether the player's side holds this unit through <c>track</c>, so its contact is written past the sample's cap.</summary>
    public static bool Holds(Unit unit)
    {
        foreach (var track in held)
            if (track.Unit == unit) return true;
        return false;
    }

    /// <summary><c>track unit=&lt;UniqueName&gt;</c> holds a track from now on; <c>track release=&lt;UniqueName&gt;</c> lets it go outdated.</summary>
    public static Dictionary<string, object?> Command(Dictionary<string, string> args)
    {
        if (CommandArgs.TrackArgsError(args) is { } wrong) return Plugin.Refuse("track " + wrong);
        if (args.TryGetValue(CommandArgs.Release, out var released))
        {
            return held.RemoveAll(t => t.Unit != null && t.Name == released) > 0 ? Plugin.Ok()
                : Plugin.Refuse($"release={released} is not a unit track holds");
        }

        string name = args[CommandArgs.Unit];
        var unit = GameAi.LiveUnit(name);
        if (unit == null) return Plugin.Refuse($"unit={name} is not a live unit's UniqueName; wait for it to spawn");
        if (!GameManager.GetLocalHQ(out var hq)) return Plugin.Refuse("the player has no side yet, so no side to give the track");
        if (unit is Scenery) return Plugin.Refuse($"unit={name} is scenery, which is never a contact");
        if (unit.NetworkHQ == hq || unit.NetworkHQ == null)
            return Plugin.Refuse($"unit={name} {(unit.NetworkHQ == null ? "has no faction" : "is on the player's side")}, so it is always a live contact");
        if (!Holds(unit)) held.Add((unit, name));
        hq.CmdUpdateTrackingInfo(unit.persistentID);
        return Plugin.Ok();
    }

    /// <summary>
    /// Once per frame: reports each held unit to the player's side once a sim second, dropping the destroyed. A level clock
    /// behind the last report means a mission loaded since, as the game's own restart does, so it reports at once.
    /// </summary>
    public static void Tick(Trace trace)
    {
        for (int i = held.Count - 1; i >= 0; i--)
        {
            var unit = held[i].Unit;
            if (unit == null) End(trace, i, "despawned");
            else if (unit.disabled) End(trace, i, unit.unitState == Unit.UnitState.Destroyed ? EventNames.Destroyed : "disabled");
        }
        float now = Time.timeSinceLevelLoad;
        if (held.Count == 0 || (now >= reportedAt && now - reportedAt < ReportEveryS) || !GameManager.GetLocalHQ(out var hq)) return;
        reportedAt = now;
        foreach (var track in held)
        {
            hq.CmdUpdateTrackingInfo(track.Unit.persistentID);
        }
    }

    static void End(Trace trace, int index, string reason)
    {
        trace.Event(EventNames.TrackEnd, (CommandArgs.Unit, held[index].Name), (EventFields.Reason, reason));
        held.RemoveAt(index);
    }

    /// <summary>For a restart: the held units are the old mission's.</summary>
    public static void Forget(Trace trace)
    {
        while (held.Count > 0) End(trace, held.Count - 1, CommandNames.Restart);
        trace.Event(EventNames.MissionRestart);
        reportedAt = float.NegativeInfinity;
    }
}
