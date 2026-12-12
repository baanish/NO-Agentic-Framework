using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using NoAgenticFramework.Shared;
using NuclearOption.Networking;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>One spawn in the current mission. A late reply only touches its own request.</summary>
sealed class Respawn(Airbase at, AircraftDefinition definition, Player player, Aircraft? previous)
{
    readonly float deadline = Time.realtimeSinceStartup + Protocol.RespawnTimeoutS;
    readonly string airbase = at.SavedAirbase.UniqueName;
    readonly string type = definition.jsonKey;
    readonly FactionHQ hq = player.HQ;
    bool requested, accepted;
    string? failure;

    public static string? Start(Dictionary<string, string> args, out Respawn? pending)
    {
        pending = null;
        if (!args.TryGetValue(CommandArgs.Airbase, out var name) || string.IsNullOrWhiteSpace(name)
            || !args.TryGetValue(CommandArgs.Type, out var type) || string.IsNullOrWhiteSpace(type))
            return "respawn needs airbase=<name> type=<aircraft jsonKey>";
        if (!MissionHelper.CanRespawn) return "this mission does not allow respawn";
        if (!GameManager.GetLocalPlayer<Player>(out var player) || player.HQ == null) return "join a faction first";
        if (player.AircraftSpawnPending) return "an aircraft is already spawning";
        if (GameManager.GetLocalAircraft(out var old) && !old.disabled || player.Aircraft != null && !player.Aircraft.disabled)
            return "leave the current aircraft before respawning";

        var at = FactionRegistry.airbaseLookup.Values.FirstOrDefault(a => a != null
            && (a.SavedAirbase?.UniqueName == name || a.SavedAirbase?.DisplayName == name));
        if (at == null || at.CurrentHQ != player.HQ) return $"no friendly airbase named {name}";
        var definition = at.GetAvailableAircraft().FirstOrDefault(d => d != null && d.jsonKey == type);
        if (definition == null || definition.NotAllowed(MissionManager.AllowEventContent) || !at.CanSpawnAircraft(definition))
            return $"{name} cannot currently spawn {type}";
        if (!player.OwnsAirframe(definition, includeReserved: true))
        {
            if (!player.CanAffordAirframe(definition)) return $"cannot afford a {type}";
            player.CmdPurchaseAirframe(definition);
        }

        pending = new Respawn(at, definition, player, old != null ? old : player.Aircraft);
        return null;
    }

    async UniTaskVoid Request()
    {
        try
        {
            accepted = await AirbaseSpawn.RequestAt(at, definition);
            if (!accepted) failure = "the game refused the spawn request";
        }
        catch (Exception e)
        {
            failure = e.Message;
        }
    }

    public bool Tick(Observation observation, Trace trace)
    {
        bool Failed(string why)
        {
            trace.Event(EventNames.RespawnFailed, (CommandArgs.Airbase, airbase),
                (EventFields.Type, type), (ReplyFields.Refused, why));
            return true;
        }

        if (failure != null) return Failed(failure);
        if (Time.realtimeSinceStartup >= deadline)
            return Failed(requested ? "timed out waiting for the aircraft and HUD" : "airframe purchase timed out");
        if (player == null || hq == null || player.HQ != hq || at == null || at.CurrentHQ != hq)
            return Failed("player or airbase changed faction");

        // A purchase can take several frames. Never repeat either command.
        if (!requested)
        {
            if (player.AircraftSpawnPending || GameManager.GetLocalAircraft(out var current) && !current.disabled)
                return Failed("another spawn started");
            if (!player.OwnsAirframe(definition, includeReserved: true)) return false;
            if (!MissionHelper.CanRespawn || !at.CanSpawnAircraft(definition)) return Failed("spawn no longer available");
            requested = true;
            Request().Forget();
            return false;
        }

        var hud = SceneSingleton<CombatHUD>.i;
        if (!accepted || !GameManager.GetLocalAircraft(out var ac) || ac == previous || ac.disabled
            || ac != player.Aircraft || ac.definition != definition || ac.NetworkHQ != hq
            || !observation.IsBound(ac) || hud == null || hud.aircraft != ac) return false;

        trace.Event(EventNames.Respawned, (CommandArgs.Airbase, airbase),
            (EventFields.Type, type), (EventFields.Bound, string.Join(" ", observation.Bound)));
        return true;
    }
}
