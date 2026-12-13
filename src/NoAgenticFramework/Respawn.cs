using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using NoAgenticFramework.Shared;
using NuclearOption.Networking;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>One menu spawn request. Acceptance can precede both the aircraft and the HUD.</summary>
sealed class Respawn(Airbase at, AircraftDefinition definition, Player player, Aircraft? previous, Trace trace, Action clear)
{
    readonly FactionHQ faction = player.HQ;
    readonly string airbase = at.SavedAirbase.UniqueName;
    readonly string type = definition.jsonKey;
    readonly float deadline = Time.realtimeSinceStartup + Protocol.RespawnTimeoutS;
    bool sent, accepted;
    string? failure;

    public static Respawn? Start(Dictionary<string, string> args, Trace trace, Action clear, out string error)
    {
        error = "respawn needs airbase=<name> aircraft=<jsonKey>";
        if (!args.TryGetValue(CommandArgs.Airbase, out var name) || string.IsNullOrWhiteSpace(name)
            || !args.TryGetValue(CommandArgs.Aircraft, out var key) || string.IsNullOrWhiteSpace(key)) return null;

        error = "this mission does not allow respawning";
        if (!MissionHelper.CanRespawn || GameManager.gameResolution == GameResolution.Defeat) return null;
        error = "join a faction before respawning";
        if (!GameManager.GetLocalPlayer<Player>(out var player) || player.HQ == null) return null;
        error = "respawn requires single player or the host";
        if (!player.IsServer) return null;
        error = "close the aircraft menu before respawning";
        if (HangarMenu.IsOpen) return null;
        error = "an aircraft spawn is pending";
        if (player.AircraftSpawnPending) return null;
        error = "leave the current aircraft before respawning";
        var old = player.Aircraft;
        if (old != null && !old.disabled) return null;

        if (!FactionRegistry.airbaseLookup.TryGetValue(name, out var at))
        {
            var matches = FactionRegistry.airbaseLookup.Values.Where(a => a != null && a.SavedAirbase?.DisplayName == name).ToArray();
            error = $"more than one airbase is named {name}; use its UniqueName";
            if (matches.Length > 1) return null;
            at = matches.FirstOrDefault();
        }
        error = $"{name} is not an airbase of the player's faction";
        if (at == null || at.CurrentHQ != player.HQ) return null;
        error = $"{key} is not available at {name}";
        var definition = at.GetAvailableAircraft().FirstOrDefault(d => d != null && d.jsonKey == key);
        if (definition == null || definition.NotAllowed(MissionManager.AllowEventContent) || !at.CanSpawnAircraft(definition)) return null;
        error = $"the player owns no {key}; return a parked aircraft first";
        if (!player.OwnsAirframe(definition, includeReserved: true)) return null;
        return new Respawn(at, definition, player, old, trace, clear);
    }

    async UniTaskVoid Send()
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

    public void Tick(Observation observation, bool interrupted)
    {
        if (interrupted) Fail("control changed or session ending");
        else if (player == null || !player.IsServer || faction == null || player.HQ != faction) Fail("player left the host or the original faction");
        else if (failure != null) Fail(failure);
        else if (Time.realtimeSinceStartup >= deadline) Fail("timed out waiting for the new aircraft and HUD");
        else if (!sent)
        {
            if (previous != null && previous.unitState == Unit.UnitState.Returned) return;
            if (HangarMenu.IsOpen || player.AircraftSpawnPending || (player.Aircraft != null && player.Aircraft != previous))
                Fail("the aircraft menu opened or another spawn started");
            else if (at == null || at.CurrentHQ != faction || !MissionHelper.CanRespawn || !at.CanSpawnAircraft(definition))
                Fail("the requested spawn is no longer available");
            else
            {
                sent = true;
                Send().Forget();
            }
        }
        else if (accepted && GameManager.GetLocalAircraft(out var ac) && ac != previous && !ac.disabled
            && player.Aircraft == ac && ac.definition == definition && ac.NetworkHQ == faction
            && observation.IsBound(ac) && SceneSingleton<CombatHUD>.i != null && SceneSingleton<CombatHUD>.i.aircraft == ac)
        {
            clear();
            trace.Event(EventNames.Respawned, (CommandArgs.Airbase, airbase), (EventFields.Type, type),
                (EventFields.Bound, string.Join(" ", observation.Bound)));
        }
    }

    public void Fail(string reason)
    {
        clear();
        trace.Event(EventNames.RespawnFailed, (CommandArgs.Airbase, airbase), (EventFields.Type, type), (ReplyFields.Refused, reason));
    }
}
