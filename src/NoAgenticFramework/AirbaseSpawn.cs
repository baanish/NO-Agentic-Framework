using System;
using System.Linq;
using Cysharp.Threading.Tasks;
using NoAgenticFramework.Shared;
using NuclearOption.Networking;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// A group peer that joins at an airbase (<see cref="Protocol.SpawnAtFlag"/>), down the path the map and the aircraft menu take
/// for a player: Player.SetFaction, CmdPurchaseAirframe when the player owns none and can afford it, then
/// Spawner.RequestSpawnAtAirbase with the menu's first loadout (loadouts[1], LoadoutSelector.cs:118), full fuel and the first
/// livery. A refused spawn, such as every hangar busy, is asked again every 5 s; the ready gate's wait bounds it. With
/// <c>sortie</c> the peer flies one as soon as it is in, without waiting for the scenario's steps: fly mode=taxi to the runway,
/// mode=takeoff along it, then mode=ai, the game's combat AI.
/// </summary>
sealed class AirbaseSpawn
{
    readonly string faction, airbase, aircraft;
    readonly bool sortie;
    bool done, requesting;
    float nextTry;
    string told = "";
    string phase = CommandArgs.ModeOff;

    AirbaseSpawn(string faction, string airbase, string aircraft, bool sortie) =>
        (this.faction, this.airbase, this.aircraft, this.sortie) = (faction, airbase, aircraft, sortie);

    public static AirbaseSpawn? Load(string[] args)
    {
        int at = Array.IndexOf(args, Protocol.SpawnAtFlag);
        var parts = at >= 0 && at + 1 < args.Length ? args[at + 1].Split('|') : Array.Empty<string>();
        return parts.Length is 3 or 4 ? new AirbaseSpawn(parts[0], parts[1], parts[2], parts.Length == 4 && parts[3] == Protocol.SpawnAtSortie) : null;
    }

    public void Tick()
    {
        if (done)
        {
            if (sortie && Time.realtimeSinceStartup >= nextTry)
            {
                Sortie();
            }

            return;
        }

        if (requesting || Time.realtimeSinceStartup < nextTry || !MissionManager.IsRunning || !GameManager.GetLocalPlayer<Player>(out var player))
        {
            return;
        }

        if (GameManager.GetLocalAircraft(out _))
        {
            done = true;
            nextTry = Time.realtimeSinceStartup + 3f;
            return;
        }

        nextTry = Time.realtimeSinceStartup + 1f;
        var hq = FactionRegistry.HqFromName(faction);
        var definition = Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(aircraft, out var found) ? found as AircraftDefinition : null;
        var at = Find(airbase);
        if (hq == null || definition == null || at == null)
        {
            Tell($"spawn_at can't start: {(hq == null ? $"no faction {faction}" : definition == null ? $"no aircraft {aircraft}" : $"no airbase {airbase}")} in this mission");
            nextTry += 30f;
            return;
        }

        if (player.HQ != hq)
        {
            player.SetFaction(hq);
            return;
        }

        if (!player.OwnsAirframe(definition, includeReserved: true))
        {
            if (definition.value > player.Allocation)
            {
                Tell($"spawn_at: a {aircraft} costs {definition.value}, more than the player's {player.Allocation}");
                nextTry += 30f;
                return;
            }

            player.CmdPurchaseAirframe(definition);
            nextTry = Time.realtimeSinceStartup + 2f;
            return;
        }

        // The aircraft menu's own check before it asks (AircraftSelectionMenu.FlyAircraftAsync).
        if (!at.CanSpawnAircraft(definition))
        {
            Tell($"spawn_at: {airbase} has no free hangar that takes a {aircraft}; asking again every 5 s");
            nextTry = Time.realtimeSinceStartup + 5f;
            return;
        }

        requesting = true;
        Request(at, definition).Forget();
    }

    internal static Airbase? Find(string name) => FactionRegistry.airbaseLookup.Values.FirstOrDefault(a =>
        a != null && (a.SavedAirbase?.UniqueName == name || a.SavedAirbase?.DisplayName == name));

    internal static UniTask<bool> RequestAt(Airbase at, AircraftDefinition definition)
    {
        var loadouts = definition.aircraftParameters.loadouts;
        var loadout = loadouts.Count > 1 ? loadouts[1] : loadouts.Count > 0 ? loadouts[0] : new NuclearOption.SavedMission.Loadout();
        return NetworkSceneSingleton<Spawner>.i.RequestSpawnAtAirbase(at, definition, new LiveryKey(0), loadout, 1f);
    }

    async UniTaskVoid Request(Airbase at, AircraftDefinition definition)
    {
        try
        {
            if (await RequestAt(at, definition))
            {
                Plugin.Log.LogInfo($"spawn_at: asked for a {aircraft} at {airbase} for {faction}");
            }
            else
            {
                Tell($"spawn_at: {airbase} refused a {aircraft}; asking again every 5 s");
                nextTry = Time.realtimeSinceStartup + 5f;
            }
        }
        catch (Exception e)
        {
            Tell($"spawn_at: the spawn request failed: {e.Message}; asking again every 5 s");
            nextTry = Time.realtimeSinceStartup + 5f;
        }
        finally
        {
            requesting = false;
        }
    }

    /// <summary>
    /// The sortie's next phase once the last one is over: taxi from the hangar, takeoff along the runway the taxi ended on
    /// (holding its heading at 1,500 m), and the game's combat AI once the takeoff hands over to the hold. A refused phase is
    /// asked again every 5 s; a lost aircraft ends the sortie.
    /// </summary>
    void Sortie()
    {
        nextTry = Time.realtimeSinceStartup + 1f;
        if (!GameManager.GetLocalAircraft(out var ac) || ac.disabled)
        {
            return;
        }

        string? next = phase switch
        {
            CommandArgs.ModeOff => CommandArgs.ModeTaxi,
            CommandArgs.ModeTaxi when Handoff.Mode == null && ac.rb.velocity.magnitude < 0.5f => CommandArgs.ModeTakeoff,
            CommandArgs.ModeTakeoff when Handoff.Mode == null && Fly.Engaged => CommandArgs.ModeAi,
            _ => null,
        };
        if (next == null)
        {
            return;
        }

        var args = new System.Collections.Generic.Dictionary<string, string> { [CommandArgs.Mode] = next };
        if (next == CommandArgs.ModeTakeoff)
        {
            float heading = ac.transform.eulerAngles.y;
            args[CommandArgs.AltMslM] = "1500";
            args[CommandArgs.HdgDeg] = heading.ToString("F0", System.Globalization.CultureInfo.InvariantCulture);
            args[CommandArgs.Throttle] = "0.9";
        }

        var reply = Plugin.FlyCommand(args);
        if (reply.TryGetValue("ok", out var ok) && ok is true)
        {
            Plugin.Log.LogInfo($"sortie: fly mode={next}");
            phase = next == CommandArgs.ModeAi ? "done" : next;
        }
        else
        {
            Tell($"sortie: fly mode={next} refused: {(reply.TryGetValue("refused", out var why) ? why : "?")}; asking again every 5 s");
            nextTry = Time.realtimeSinceStartup + 5f;
        }
    }

    /// <summary>Logs a problem once, so a retry every few seconds doesn't flood the log.</summary>
    void Tell(string message)
    {
        if (message != told)
        {
            told = message;
            Plugin.Log.LogWarning(message);
        }
    }
}
