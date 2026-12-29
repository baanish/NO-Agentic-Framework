using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json;
using NoAgenticFramework.Shared;
using UnityEngine;
using F = NoAgenticFramework.Shared.SampleFields;
using T = NoAgenticFramework.Shared.TruthFields;

namespace NoAgenticFramework;

/// <summary>Writes the truth block (<see cref="TruthFields"/>) into truth records and the <c>state tier=truth</c> reply, never into a sample.</summary>
internal static class Truth
{
    // Private in the game (UnitRegistry.cs); null when this game build lacks it, which leaves truth.units empty.
    internal static readonly Dictionary<string, Unit>? UniqueNames = (Dictionary<string, Unit>?)AccessTools.DeclaredField(typeof(UnitRegistry), "uniqueNameLookup")?.GetValue(null);

    public static void Write(JsonTextWriter w, Observation observation)
    {
        var own = GameManager.GetLocalAircraft(out var local) && !local.disabled ? local : null;
        GameManager.GetLocalHQ(out var hq);
        w.WritePropertyName(T.Truth);
        w.WriteStartObject();
        GameAi.WriteAi(w);
        WriteUnits(w, own, hq);
        WriteMissiles(w, own, observation);
        WriteOwnMissiles(w, observation);
        WriteFactions(w);
        if (own != null)
        {
            SeenByEnemy(w, own, hq);
        }

        w.WriteEndObject();
    }

    /// <summary>Whether a side hostile to the player tracks <paramref name="unit"/>, and how old the freshest such track is (<see cref="EnemyTrackAge"/>).</summary>
    static void SeenByEnemy(JsonTextWriter w, Unit unit, FactionHQ? hq)
    {
        var age = EnemyTrackAge(unit, hq);
        Observation.Field(w, T.SeenByEnemy, age is not null);
        if (age is { } seen)
        {
            Observation.Field(w, T.SeenByEnemyAgeS, Math.Round(seen, 2));
        }
    }

    /// <summary>
    /// Every unit the mission places or a spawn names, from the game's own name registry, nearest the player first and
    /// destroyed ones last, at most <see cref="Protocol.MaxContacts"/>. The map's own units carry the game's internal key and
    /// are left out, as is the local player's own aircraft; another player's is listed under its playerControlled slot's
    /// UniqueName. The registry keeps a unit once it is disabled, and a destroyed one as a Unity null, so either reads alive
    /// false; a destroyed one carries its name and alive alone.
    /// </summary>
    static void WriteUnits(JsonTextWriter w, Aircraft? own, FactionHQ? hq)
    {
        var at = own != null ? own.GlobalPosition() : default;
        w.WritePropertyName(T.Units);
        w.WriteStartArray();
        foreach (var entry in (UniqueNames ?? new Dictionary<string, Unit>())
                     .Where(e => !e.Key.StartsWith(Unit.BUILTIN_UNIT_PREFIX, StringComparison.Ordinal) && e.Value is not (Missile or Scenery)
                         && !(e.Value is Aircraft { Player: { } player } && GameManager.IsLocalPlayer(player)))
                     .OrderBy(e => e.Value == null ? float.MaxValue : own != null ? FastMath.Distance(at, e.Value.GlobalPosition()) : 0f)
                     .Take(Protocol.MaxContacts))
        {
            var unit = entry.Value;
            w.WriteStartObject();
            Observation.Field(w, F.Name, entry.Key);
            Observation.Field(w, F.Alive, unit != null && !unit.disabled);
            if (unit == null)
            {
                w.WriteEndObject();
                continue;
            }

            var pos = unit.GlobalPosition();
            Observation.Field(w, F.Id, unit.persistentID.Id);
            Observation.Field(w, F.Type, unit.definition.jsonKey);
            Observation.Field(w, F.Side, unit.NetworkHQ == null ? F.Neutral : hq != null && unit.NetworkHQ == hq ? F.Friendly : F.Hostile);
            Observation.Vector(w, F.Pos, pos.x, pos.y, pos.z, 1);
            var forward = unit.transform.forward;
            Observation.WriteAttitude(w, unit.transform, ObservationRules.CompassDeg(forward.x, forward.z));
            if (unit is Aircraft or GroundVehicle or Ship && unit.rb != null)
            {
                var v = unit.rb.linearVelocity;
                Observation.Vector(w, F.VelMps, v.x, v.y, v.z, 2);
            }

            if (own != null)
            {
                Observation.Field(w, F.RangeM, Math.Round(FastMath.Distance(at, pos), 1));
            }

            // Where the player tier shows it (Observation.WriteContacts): a friendly unit or one with no HQ where it is, any other
            // where the player's side last knew it.
            if (unit.NetworkHQ == null || unit.NetworkHQ == hq)
            {
                Observation.Field(w, T.TrackErrorM, 0.0);
            }
            else if (hq != null && hq.TryGetKnownPosition(unit, out var known))
            {
                Observation.Field(w, T.TrackErrorM, Math.Round(FastMath.Distance(known, pos), 1));
            }

            if (unit is GroundVehicle vehicle)
            {
                Observation.Field(w, T.HoldPosition, vehicle.GetHoldPosition());
                Observation.Field(w, T.HoldOrderedByPlayer, vehicle.GetHoldOrderedByPlayer());
                Observation.Field(w, T.Stationary, vehicle.NetworknetworkStationary);
            }
            else if (unit is Ship ship && ship.IsServer)
            {
                Observation.Field(w, T.HoldPosition, ship.holdPosition);
                if (ship.unitAI is ShipAI ai && ai != null)
                    Observation.Field(w, T.ShipAiState, ai.state.ToString());
            }

            if (unit.IsServer && unit.LocalSim && unit.weaponStations.Count > 0)
            {
                w.WritePropertyName(F.Stations);
                w.WriteStartObject();
                for (int i = 0; i < unit.weaponStations.Count; i++)
                {
                    var station = unit.weaponStations[i];
                    w.WritePropertyName(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    w.WriteStartObject();
                    Observation.Field(w, T.Loaded, station.GetAmmoLoaded());
                    Observation.Field(w, T.Total, station.GetAmmoTotal());
                    w.WriteEndObject();
                }
                w.WriteEndObject();
            }

            if (unit.TryGetComponent<Rearmer>(out var store))
            {
                Observation.Field(w, T.SupplyKg, Math.Round(store.Capacity, 1));
            }

            SeenByEnemy(w, unit, hq);
            w.WriteEndObject();
        }

        w.WriteEndArray();
    }

    /// <summary>The <c>missiles</c> list of <see cref="TruthFields"/>, nearest the player first, at most <see cref="Protocol.MaxContacts"/>; the target is Missile.targetID.</summary>
    static void WriteMissiles(JsonTextWriter w, Aircraft? own, Observation observation)
    {
        var at = own != null ? own.GlobalPosition() : default;
        w.WritePropertyName(T.Missiles);
        w.WriteStartArray();
        foreach (var missile in UnitRegistry.allUnits.OfType<Missile>().Where(m => m != null && !m.disabled)
                     .OrderBy(m => own != null ? FastMath.Distance(at, m.GlobalPosition()) : 0f)
                     .Take(Protocol.MaxContacts))
        {
            var seeker = missile.GetComponent<MissileSeeker>();
            bool aimed = UnitRegistry.TryGetUnit(missile.targetID, out var target) && target != null;
            w.WriteStartObject();
            Observation.Field(w, F.Id, missile.persistentID.Id);
            if (observation.SpawnName(missile) is { } name)
            {
                Observation.Field(w, F.Name, name);
            }

            Observation.Field(w, F.Type, missile.definition.jsonKey);
            Observation.Field(w, T.Owner, missile.owner != null ? GameAi.ShownName(missile.owner) : "");
            Observation.Field(w, T.Target, aimed ? GameAi.ShownName(target!) : "");
            Observation.Field(w, T.Seeker, seeker != null ? seeker.GetSeekerType() : "");
            Observation.Field(w, T.SeekerMode, missile.seekerMode switch
            {
                Missile.SeekerMode.activeLock => T.ActiveLock,
                Missile.SeekerMode.activeSearch => T.ActiveSearch,
                _ => T.Passive,
            });
            if (aimed)
            {
                Observation.Field(w, F.RangeM, Math.Round(FastMath.Distance(missile.GlobalPosition(), target!.GlobalPosition()), 1));
            }

            w.WriteEndObject();
        }

        w.WriteEndArray();
    }

    /// <summary>
    /// The <see cref="TruthFields.OwnMissileList"/>: each own missile in flight where it is, and against Missile.targetID, the
    /// target the game steers it at now, its range and closing speed from both rigidbodies' velocities, as the missile's own
    /// collision check reads the target's. A target with no rigidbody, a building, counts as standing still.
    /// </summary>
    static void WriteOwnMissiles(JsonTextWriter w, Observation observation)
    {
        w.WritePropertyName(T.OwnMissiles);
        w.WriteStartArray();
        foreach (var (missile, key) in observation.OwnMissilesInFlight())
        {
            var pos = missile.GlobalPosition();
            w.WriteStartObject();
            Observation.Field(w, F.Name, key);
            Observation.Field(w, F.Id, missile.persistentID.Id);
            Observation.Vector(w, F.Pos, pos.x, pos.y, pos.z, 1);
            var target = UnitRegistry.TryGetUnit(missile.targetID, out var unit) && unit != null ? unit : null;
            Observation.Field(w, T.Target, target != null ? GameAi.ShownName(target) : "");
            if (target != null)
            {
                var to = target.GlobalPosition() - pos;
                var rel = missile.rb.linearVelocity - (target.rb != null ? target.rb.linearVelocity : Vector3.zero);
                Observation.Field(w, F.RangeM, Math.Round(to.magnitude, 1));
                Observation.Field(w, T.ClosingMps, Math.Round(ObservationRules.ClosingMps((to.x, to.y, to.z), (rel.x, rel.y, rel.z)), 1));
            }

            w.WriteEndObject();
        }

        w.WriteEndArray();
    }

    /// <summary>
    /// The <c>factions</c> block of <see cref="TruthFields"/>: per faction HQ, its aircraft and vehicle stocks and its live units (every
    /// unit of UnitRegistry.allUnits on that HQ, missiles and scenery left out) by type, each in key order.
    /// </summary>
    static void WriteFactions(JsonTextWriter w)
    {
        w.WritePropertyName(T.Factions);
        w.WriteStartObject();
        foreach (var hq in FactionRegistry.GetAllHQs().Where(h => h != null && h.faction != null).OrderBy(h => h.faction.factionName, StringComparer.Ordinal))
        {
            w.WritePropertyName(hq.faction.factionName);
            w.WriteStartObject();
            w.WritePropertyName(T.Supply);
            w.WriteStartObject();
            foreach (var supply in hq.AircraftSupply.OrderBy(s => s.Key.jsonKey, StringComparer.Ordinal))
            {
                Observation.Field(w, supply.Key.jsonKey, (long)supply.Value.Count);
            }

            w.WriteEndObject();
            w.WritePropertyName(T.VehicleSupply);
            w.WriteStartObject();
            foreach (var supply in hq.VehicleSupply.OrderBy(s => s.Key.jsonKey, StringComparer.Ordinal))
            {
                Observation.Field(w, supply.Key.jsonKey, (long)supply.Value.Count);
            }

            w.WriteEndObject();
            w.WritePropertyName(F.Alive);
            w.WriteStartObject();
            foreach (var type in UnitRegistry.allUnits.Where(u => u != null && !u.disabled && u.NetworkHQ == hq && u is not (Missile or Scenery))
                         .GroupBy(u => u.definition.jsonKey).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                Observation.Field(w, type.Key, (long)type.Count());
            }

            w.WriteEndObject();
            w.WriteEndObject();
        }

        w.WriteEndObject();
    }

    /// <summary>
    /// The freshest track any side hostile to the player holds on <paramref name="unit"/> (any HQ but the player's
    /// <paramref name="hq"/> and the unit's own): seconds since it was last spotted, or null with none (FactionHQ.trackingDatabase,
    /// TrackingInfo.lastSpottedTime on Time.timeSinceLevelLoad).
    /// </summary>
    static float? EnemyTrackAge(Unit unit, FactionHQ? hq)
    {
        float? age = null;
        foreach (var enemy in FactionRegistry.GetAllHQs())
        {
            if (enemy != null && enemy != hq && enemy != unit.NetworkHQ && enemy.trackingDatabase.TryGetValue(unit.persistentID, out var track))
            {
                age = Math.Min(age ?? float.MaxValue, Time.timeSinceLevelLoad - track.lastSpottedTime);
            }
        }

        return age;
    }
}
