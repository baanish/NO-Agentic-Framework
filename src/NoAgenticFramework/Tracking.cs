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

    static readonly HashSet<Unit> held = new();
    static float reportedAt = float.NegativeInfinity;

    /// <summary>Whether the player's side holds this unit through <c>track</c>, so its contact is written past the sample's cap.</summary>
    public static bool Holds(Unit unit) => held.Contains(unit);

    /// <summary><c>track unit=&lt;UniqueName&gt;</c> holds a track from now on; <c>track release=&lt;UniqueName&gt;</c> lets it go outdated.</summary>
    public static Dictionary<string, object?> Command(Dictionary<string, string> args)
    {
        if (CommandArgs.TrackArgsError(args) is { } wrong) return Plugin.Refuse("track " + wrong);
        if (args.TryGetValue(CommandArgs.Release, out var released))
        {
            return held.RemoveWhere(u => u != null && u.UniqueName == released) > 0 ? Plugin.Ok()
                : Plugin.Refuse($"release={released} is not a unit track holds");
        }

        string name = args[CommandArgs.Unit];
        var unit = GameAi.LiveUnit(name);
        if (unit == null) return Plugin.Refuse($"unit={name} is not a live unit's UniqueName; wait for it to spawn");
        if (!GameManager.GetLocalHQ(out var hq)) return Plugin.Refuse("the player has no side yet, so no side to give the track");
        if (unit is Scenery) return Plugin.Refuse($"unit={name} is scenery, which is never a contact");
        if (unit.NetworkHQ == hq || unit.NetworkHQ == null)
            return Plugin.Refuse($"unit={name} {(unit.NetworkHQ == null ? "has no faction" : "is on the player's side")}, so it is always a live contact");
        held.Add(unit);
        hq.CmdUpdateTrackingInfo(unit.persistentID);
        return Plugin.Ok();
    }

    /// <summary>
    /// Once per frame: reports each held unit to the player's side once a sim second, dropping the destroyed. A level clock
    /// behind the last report means a mission loaded since, as the game's own restart does, so it reports at once.
    /// </summary>
    public static void Tick()
    {
        held.RemoveWhere(u => u == null || u.disabled);
        float now = Time.timeSinceLevelLoad;
        if (held.Count == 0 || (now >= reportedAt && now - reportedAt < ReportEveryS) || !GameManager.GetLocalHQ(out var hq)) return;
        reportedAt = now;
        foreach (var unit in held)
        {
            hq.CmdUpdateTrackingInfo(unit.persistentID);
        }
    }

    /// <summary>For a restart: the held units are the old mission's.</summary>
    public static void Forget()
    {
        held.Clear();
        reportedAt = float.NegativeInfinity;
    }
}
