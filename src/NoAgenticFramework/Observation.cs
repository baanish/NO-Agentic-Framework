using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Newtonsoft.Json;
using NoAgenticFramework.Shared;
using NuclearOption.Networking;
using UnityEngine;
using Contact = (Unit Unit, GlobalPosition Pos, float RangeM, bool Live);
using E = NoAgenticFramework.Shared.EventFields;
using F = NoAgenticFramework.Shared.SampleFields;
using Rules = NoAgenticFramework.Shared.ObservationRules;

namespace NoAgenticFramework;

/// <summary>
/// Observation, player tier (decision 5): writes each sample's own aircraft, contacts and threats, and raises the observation
/// events from subscriptions on the player's aircraft, rebound whenever that aircraft changes (a new mission, a restart, a
/// respawn). Sampling reads only what the game already keeps: the subscriptions and the part list are taken in
/// <see cref="Update"/>, never while a sample is written, and the scratch lists are reused.
/// </summary>
internal sealed class Observation
{
    /// <summary>The live instance, for the static patches on Missile.</summary>
    static Observation? current;

    static bool detonatePatched, finishPatched, killPatched;

    /// <summary>Missile.PenetrateObject is patched; without it missile_end leaves struck out, so no filter on it can match.</summary>
    static bool penetratePatched;

    /// <summary>The missile inside Missile.TakeDamage, so a detonation there reads as shot down.</summary>
    static Missile? damaging;

    // Private in the game (Airbrake.cs:19,44, ControlSurface.cs:42,68,70); null when this game build lacks one, which leaves own.airbrake out.
    static AccessTools.FieldRef<Airbrake, float>? airbrakeOpen;
    static AccessTools.FieldRef<Airbrake, UnitPart>? airbrakePart;
    static AccessTools.FieldRef<ControlSurface, float>? maxSplit, splitAmount;
    static AccessTools.FieldRef<ControlSurface, Aircraft>? surfaceAircraft;

    // Private in the game (JetNozzle.cs:234,239, its nested Afterburner class at :7, whose afterburnerAmount is public at :48); null when
    // this game build lacks one, which leaves own.afterburner out.
    static AccessTools.FieldRef<JetNozzle, Aircraft>? nozzleAircraft;
    static FieldInfo? nozzleStages, stageAmount;

    // Protected in the game (UnitPart.cs:120, its nested AttachInfo's Broken at :19, set on the part torn off alone, UnitPart.Break); null
    // when this game build lacks one, which leaves part_detached out.
    static FieldInfo? partAttach, attachBroken;

    static readonly Dictionary<LandingGear.GearState, string> GearWords = Enum.GetValues(typeof(LandingGear.GearState)).Cast<LandingGear.GearState>()
        .ToDictionary(s => s, s => Rules.GearWord(s.ToString()));

    /// <summary>Cached, not a lambda at the call: List.Sort(Comparison) allocates a comparer on every call.</summary>
    static readonly Comparer<Contact> ByRange = Comparer<Contact>.Create((a, b) => a.RangeM.CompareTo(b.RangeM));

    readonly Trace trace;
    readonly UiReadback ui;
    readonly Stopwatch clock = new();
    readonly List<UnitPart> parts = new();
    readonly HashSet<UnitPart> detached = new();
    readonly List<LandingGear> gears = new();
    readonly List<Airbrake> airbrakes = new();
    readonly List<ControlSurface> splits = new();
    readonly List<JetNozzle> afterburnerNozzles = new();
    readonly Dictionary<Unit, (float At, float Until, bool Detected, bool IsTarget)> pings = new();
    readonly List<Unit> expired = new();
    readonly List<Contact> contacts = new();

    /// <summary>Missiles that get a missile_end: spawned, launched by the player, or warned about.</summary>
    readonly HashSet<Missile> watched = new();

    /// <summary>The names spawns gave their missiles, kept past missile_end for the warning_off that follows it.</summary>
    readonly Dictionary<Missile, string> names = new();

    /// <summary>The unit each watched missile last struck, for missile_end's struck; dropped at its missile_end.</summary>
    readonly Dictionary<Missile, Unit> struck = new();

    /// <summary>The player's launches in this mission, each with its launch number and launch speed and Mach, for <see cref="SampleFields.OwnMissiles"/>.</summary>
    readonly List<(Missile Missile, string Key, double LaunchSpeed, double LaunchMach)> ownMissiles = new();

    /// <summary>The mission <see cref="ownLaunches"/> counts in: a reload from the game's own menu bypasses <see cref="Forget"/>, but makes a new MissionManager.</summary>
    MissionManager? launchMission;

    int ownLaunches;

    /// <summary>The names kill gave units killed in this mission, for a later kill credited to one whose GameObject is gone since.</summary>
    readonly Dictionary<PersistentID, string> killedNames = new();

    /// <summary>The mission a restart is leaving, whose kills in the frames before its reload stay out of the new mission's trace.</summary>
    MissionManager? leftMission;

    Aircraft? bound;
    MissileWarning? warning;
    float damage;
    int damagedParts;

    /// <summary>The player's aircraft as it was disabled; destroyed is written on the next Update, after the killing hit's damage.</summary>
    Unit? pendingDestroyed;

    /// <summary>The pilot ejected from the bound aircraft, whose disable that follows is the eject's, not a destruction.</summary>
    bool ejected;

    public Observation(Trace trace, UiReadback ui)
    {
        this.trace = trace;
        this.ui = ui;
        current = this;
    }

    /// <summary>
    /// The events bound to the current player aircraft, then mission_end once its patch holds, and kill once its patch holds in
    /// the game that hosts the mission, the only one that reports kills, for <c>ready</c>.
    /// </summary>
    public IEnumerable<string> Bound => (bound is null ? Enumerable.Empty<string>()
        : EventNames.Subscribed.Where(n => (n != EventNames.MissileEnd || detonatePatched) && (n is not (EventNames.Damage or EventNames.PartDetached) || parts.Count > 0)
            && (n != EventNames.PartDetached || attachBroken != null)))
        .Concat(finishPatched ? new[] { EventNames.MissionEnd } : Enumerable.Empty<string>())
        .Concat(killPatched && NetworkManagerNuclearOption.i != null && NetworkManagerNuclearOption.i.Server.Active ? new[] { EventNames.Kill } : Enumerable.Empty<string>());

    /// <summary>The subscriptions are on this aircraft, its parts included; <c>ready</c> waits for it.</summary>
    public bool IsBound(Aircraft aircraft) => bound == aircraft && parts.Count > 0;

    /// <summary>
    /// For a restart: the missiles watched and named in the mission going away, which a reload destroys without the disable
    /// their missile_end waits for, and the old aircraft's subscriptions and queued damage, which the next Update would
    /// otherwise write inside the new mission's event window. Spawn names may be used again in the new mission; the new
    /// mission's first Update binds its aircraft.
    /// </summary>
    public void Forget()
    {
        foreach (var missile in watched.Where(m => m != null))
        {
            missile.onDisableUnit -= MissileDisabled;
        }

        watched.Clear();
        names.Clear();
        struck.Clear();
        killedNames.Clear();
        leftMission = NetworkSceneSingleton<MissionManager>.i;
        Unbind();
        damage = 0;
        damagedParts = 0;
        pendingDestroyed = null;
    }

    /// <summary>
    /// Patches Missile.Detonate for missile_end's reason; without it missile_end stays unbound and ready says so. Also
    /// Missile.TakeDamage, so a missile set off by damage reads as shot down; without it, such a missile reads by Detonate's
    /// arguments as before.
    /// </summary>
    public static void Patch(Harmony harmony)
    {
        var missing = Fly.MissingField(typeof(Airbrake), "openAmount") ?? Fly.MissingField(typeof(Airbrake), "part") ?? Fly.MissingField(typeof(ControlSurface), "maxSplit")
            ?? Fly.MissingField(typeof(ControlSurface), "splitAmount") ?? Fly.MissingField(typeof(ControlSurface), "aircraft");
        if (missing != null)
        {
            Plugin.Log.LogWarning($"own.airbrake is left out of the sample: {missing} is missing in this game build.");
        }
        else
        {
            try
            {
                airbrakePart = AccessTools.FieldRefAccess<Airbrake, UnitPart>("part");
                maxSplit = AccessTools.FieldRefAccess<ControlSurface, float>("maxSplit");
                splitAmount = AccessTools.FieldRefAccess<ControlSurface, float>("splitAmount");
                surfaceAircraft = AccessTools.FieldRefAccess<ControlSurface, Aircraft>("aircraft");
                airbrakeOpen = AccessTools.FieldRefAccess<Airbrake, float>("openAmount");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"own.airbrake is left out of the sample: {e.Message}");
            }
        }

        var stages = AccessTools.DeclaredField(typeof(JetNozzle), "afterburners");
        var amount = stages?.FieldType.GetElementType() is { } stage ? AccessTools.DeclaredField(stage, "afterburnerAmount") : null;
        var missingNozzle = Fly.MissingField(typeof(JetNozzle), "aircraft") ?? (amount?.FieldType == typeof(float) ? null : "JetNozzle.afterburners or its afterburnerAmount");
        if (missingNozzle != null)
        {
            Plugin.Log.LogWarning($"own.afterburner is left out of the sample: {missingNozzle} is missing in this game build.");
        }
        else
        {
            try
            {
                nozzleAircraft = AccessTools.FieldRefAccess<JetNozzle, Aircraft>("aircraft");
                nozzleStages = stages;
                stageAmount = amount;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"own.afterburner is left out of the sample: {e.Message}");
            }
        }

        var attach = AccessTools.DeclaredField(typeof(UnitPart), "attachInfo");
        var broken = attach == null ? null : AccessTools.DeclaredField(attach.FieldType, "Broken");
        if (broken?.FieldType != typeof(bool))
        {
            Plugin.Log.LogWarning("part_detached is unbound: UnitPart.attachInfo or its Broken is missing in this game build.");
        }
        else
        {
            partAttach = attach;
            attachBroken = broken;
        }

        if (Truth.UniqueNames == null)
        {
            Plugin.Log.LogWarning("truth.units is empty: UnitRegistry.uniqueNameLookup is missing in this game build.");
        }

        var takeDamage = AccessTools.DeclaredMethod(typeof(Missile), nameof(Missile.TakeDamage),
            new[] { typeof(float), typeof(float), typeof(float), typeof(float), typeof(float), typeof(PersistentID) });
        if (takeDamage == null)
        {
            Plugin.Log.LogWarning("missile_end can't tell a missile shot down: Missile.TakeDamage is missing in this game build.");
        }
        else
        {
            Plugin.PatchSite(harmony, "telling a missile shot down", () => harmony.Patch(takeDamage, prefix: new HarmonyMethod(typeof(Observation), nameof(TakeDamagePrefix)),
                finalizer: new HarmonyMethod(typeof(Observation), nameof(TakeDamageFinalizer))), takeDamage);
        }

        var penetrate = AccessTools.DeclaredMethod(typeof(Missile), "PenetrateObject", new[] { typeof(IDamageable), typeof(Vector3), typeof(Vector3) });
        if (penetrate == null)
        {
            Plugin.Log.LogWarning("missile_end can't name the unit struck: Missile.PenetrateObject is missing in this game build.");
        }
        else
        {
            penetratePatched = Plugin.PatchSite(harmony, "naming the unit a missile struck", () => harmony.Patch(penetrate, prefix: new HarmonyMethod(typeof(Observation), nameof(PenetratePrefix))), penetrate).Length == 0;
        }

        var finish = AccessTools.DeclaredMethod(typeof(GameManager), nameof(GameManager.FinishGame), new[] { typeof(GameResolution) });
        if (finish == null)
        {
            Plugin.Log.LogWarning("mission_end is unbound: GameManager.FinishGame(GameResolution) is missing in this game build.");
        }
        else
        {
            finishPatched = Plugin.PatchSite(harmony, "mission_end", () => harmony.Patch(finish, prefix: new HarmonyMethod(typeof(Observation), nameof(FinishGamePrefix))), finish).Length == 0;
        }

        var killMessage = AccessTools.DeclaredMethod(typeof(MessageManager), nameof(MessageManager.RpcKillMessage), new[] { typeof(PersistentID), typeof(PersistentID), typeof(KillType), typeof(KillCause) });
        if (killMessage == null)
        {
            Plugin.Log.LogWarning("kill is unbound: MessageManager.RpcKillMessage(PersistentID, PersistentID, KillType, KillCause) is missing in this game build.");
        }
        else
        {
            killPatched = Plugin.PatchSite(harmony, "kill", () => harmony.Patch(killMessage, prefix: new HarmonyMethod(typeof(Observation), nameof(KillMessagePrefix))), killMessage).Length == 0;
        }

        var detonate = AccessTools.DeclaredMethod(typeof(Missile), nameof(Missile.Detonate), new[] { typeof(Vector3), typeof(bool), typeof(bool) });
        if (detonate == null)
        {
            Plugin.Log.LogWarning("missile_end is unbound: Missile.Detonate(Vector3, bool, bool) is missing in this game build.");
            return;
        }

        detonatePatched = Plugin.PatchSite(harmony, "missile_end", () => harmony.Patch(detonate, prefix: new HarmonyMethod(typeof(Observation), nameof(DetonatePrefix))), detonate).Length == 0;
    }

    /// <summary>
    /// Once per frame, and before ready answers: tells the damage the last frames took, then a destroyed that came with it,
    /// then binds a new player aircraft. The damage goes first so its hp_frac still reads the aircraft it hit.
    /// </summary>
    public void Update()
    {
        FlushDamage();
        if (pendingDestroyed is not null)
        {
            trace.Event(EventNames.Destroyed, (E.HpFrac, HpFrac(pendingDestroyed)));
            pendingDestroyed = null;
        }

        GameManager.GetLocalAircraft(out var ac);
        if (ac != bound)
        {
            Unbind();
            Bind(ac);
        }
        else if (bound != null && parts.Count != bound.GetAllParts().Count)
        {
            // Parts register over the first frames after spawn, so the damage subscriptions and the afterburner's nozzles follow the list.
            UnbindParts();
            BindParts(bound);
        }
    }

    /// <summary>The player's missiles from their first physics step until they detonate or are destroyed, each with its launch number.</summary>
    public IEnumerable<(Missile Missile, string Key)> OwnMissilesInFlight() =>
        ownMissiles.Where(m => m.Missile != null && !m.Missile.disabled && m.Missile.timeSinceSpawn > 0f).Select(m => (m.Missile, m.Key));

    /// <summary>The name a spawn gave this missile, or null; the truth tier keys a missile by it.</summary>
    public string? SpawnName(Missile missile) => names.TryGetValue(missile, out var name) ? name : null;

    /// <summary>A missile gets a missile_end; one a spawn named also carries its name in the sample and its events.</summary>
    public void Watch(Missile missile, string name)
    {
        if (name.Length > 0)
        {
            names[missile] = name;
        }

        if (watched.Add(missile))
        {
            missile.onDisableUnit += MissileDisabled;
        }
    }

    void Bind(Aircraft? ac)
    {
        // The warning component is added at runtime (Aircraft.cs:1176); until it is there, the next frame tries again.
        var mws = ac != null ? ac.GetMissileWarningSystem() : null;
        if (ac == null || mws == null)
        {
            return;
        }

        bound = ac;
        FlightTelemetry.Own = ac;
        warning = mws;
        ejected = false;
        mws.onMissileWarning += WarningOn;
        mws.offMissileWarning += WarningOff;
        ac.onRegisterMissile += OwnLaunch;
        ac.onDisableUnit += OwnDisabled;
        ac.onEject += Eject;
        ac.OnTouchdown += Touchdown;
        ac.onSetGear += Gear;
        ac.onRadarWarning += Ping;
        pings.Clear();
        gears.AddRange(ac.GetComponentsInChildren<LandingGear>(includeInactive: true));
        gears.ForEach(g => g.onGearBreak += GearBroke);
        if (airbrakeOpen != null)
        {
            // A scene-wide search by owner, not the aircraft's hierarchy: a locally simulated aircraft's jointed parts are
            // unparented (Aircraft.SetComplexPhysics, AeroPart.cs:319-340), and its split surfaces with them.
            airbrakes.AddRange(UnityEngine.Object.FindObjectsByType<Airbrake>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID).Where(a => airbrakePart!(a) != null && airbrakePart!(a).parentUnit == ac));
            splits.AddRange(UnityEngine.Object.FindObjectsByType<ControlSurface>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID).Where(s => surfaceAircraft!(s) == ac && maxSplit!(s) > 0f));
            Plugin.Log.LogInfo($"own.airbrake reads {airbrakes.Count} Airbrake components and {splits.Count} split surfaces on {ac.definition.jsonKey}.");
        }

        BindParts(ac);
    }

    void BindParts(Aircraft ac)
    {
        if (nozzleAircraft != null)
        {
            int before = afterburnerNozzles.Count;
            afterburnerNozzles.Clear();
            afterburnerNozzles.AddRange(UnityEngine.Object.FindObjectsByType<JetNozzle>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID)
                .Where(n => nozzleAircraft(n) == ac && nozzleStages!.GetValue(n) is Array { Length: > 0 }));
            if (afterburnerNozzles.Count != before)
            {
                Plugin.Log.LogInfo($"own.afterburner reads {afterburnerNozzles.Count} jet nozzles with an afterburner on {ac.definition.jsonKey}.");
            }
        }

        parts.Clear();
        detached.Clear();
        parts.AddRange(ac.GetAllParts());
        parts.ForEach(p => p.onApplyDamage += PartDamage);
        parts.ForEach(p => p.OnDetach += PartLost);
    }

    void UnbindParts()
    {
        parts.ForEach(p => p.onApplyDamage -= PartDamage);
        parts.ForEach(p => p.OnDetach -= PartLost);
    }

    void Unbind()
    {
        if (warning != null)
        {
            warning.onMissileWarning -= WarningOn;
            warning.offMissileWarning -= WarningOff;
        }

        if (bound is not null)
        {
            bound.onRegisterMissile -= OwnLaunch;
            bound.onDisableUnit -= OwnDisabled;
            bound.onEject -= Eject;
            bound.OnTouchdown -= Touchdown;
            bound.onSetGear -= Gear;
            bound.onRadarWarning -= Ping;
        }

        UnbindParts();
        parts.Clear();
        gears.ForEach(g => g.onGearBreak -= GearBroke);
        gears.Clear();
        airbrakes.Clear();
        splits.Clear();
        afterburnerNozzles.Clear();
        bound = null;
        FlightTelemetry.Own = null;
        warning = null;
    }

    /// <summary>
    /// A sample's groups: own, contacts, threats, the UI readback, fly, the mods' own state, focused, and what writing them cost.
    /// <paramref name="modsWritten"/> is the trace's record of the mod blocks it holds, null for a sample written whole.
    /// </summary>
    public void WriteSample(JsonTextWriter w, Dictionary<string, string>? modsWritten)
    {
        clock.Restart();
        GameManager.GetLocalAircraft(out var ac);
        double heading = ac != null ? Rules.CompassDeg(ac.transform.forward.x, ac.transform.forward.z) : 0;
        if (ac != null)
        {
            WriteOwn(w, ac, heading);
            if (ac.NetworkHQ != null)
            {
                WriteContacts(w, ac, ac.NetworkHQ, heading);
            }
        }

        WriteThreats(w, ac, heading);
        ui.Write(w);
        w.WritePropertyName(F.Fly);
        w.WriteStartObject();
        Field(w, F.Mode, Fly.Mode);
        if (Fly.Engaged && Fly.Faces && ac != null)
        {
            Field(w, F.BoresightErrDeg, Round(Fly.BoresightErrDeg(ac)));
        }
        else if (Fly.Engaged && Fly.Mode == CommandArgs.ModeGun)
        {
            if (!float.IsNaN(Fly.AimErrDeg)) Field(w, F.BoresightErrDeg, Round(Fly.AimErrDeg));
        }
        else if (Fly.Engaged && ac != null)
        {
            if (Fly.Helicopter || Fly.Mode == CommandArgs.ModePath) Field(w, F.AltErrM, Round(FlightRules.HeightError(ac.radarAlt, Fly.AltAglM)));
            else if (Fly.HoldsAltitude) Field(w, F.AltErrM, Round(ac.GlobalPosition().y - Fly.AltMslM));
            if (!Fly.Turning) Field(w, F.HdgErrDeg, Round(Mathf.DeltaAngle(Fly.HdgDeg, (float)heading)));
        }

        w.WriteEndObject();
        if (MissionTimeS() is { } missionTime)
        {
            w.WritePropertyName(F.Mission);
            w.WriteStartObject();
            Field(w, F.TimeS, missionTime);
            if (StepQueue.Step is { } step)
            {
                Field(w, F.Step, step);
            }

            w.WriteEndObject();
        }

        ScreenshotCamera.WriteAttached(w);
        ModState.Write(w, modsWritten);
        Field(w, F.Focused, HoldsForeground());
        Field(w, F.MapOpen, DynamicMap.mapMaximized);
        var map = SceneSingleton<DynamicMap>.i;
        if (map != null)
        {
            Field(w, F.MapZoom, Math.Round(map.GetZoomLevel(), 4));
        }

        WriteHud(w);
        Field(w, F.SampleMs, Math.Round(clock.Elapsed.TotalMilliseconds, 3));
    }

    static readonly AccessTools.FieldRef<FlightHud, Canvas> flightHudCanvas = AccessTools.FieldRefAccess<FlightHud, Canvas>("canvas");

    static void WriteHud(JsonTextWriter w)
    {
        w.WritePropertyName(F.Hud);
        w.WriteStartObject();
        if (SceneSingleton<NuclearOption.PhysicalHUD.HUDModeManager>.i is { } modes)
        {
            Field(w, F.Mode, modes.IsPhysical3D ? F.Hud3d : F.Hud2d);
        }

        var hud = SceneSingleton<FlightHud>.i;
        Field(w, F.Shown, hud != null && flightHudCanvas(hud) is { } canvas && canvas.gameObject.activeInHierarchy);
        w.WriteEndObject();
    }

    /// <summary>
    /// The mission's clock (<see cref="SampleFields.MissionTimeS"/>), null before the mission's manager exists or, on a
    /// joining client, before the manager is spawned: MissionTime reads Mirage's NetworkTime, which is Identity.World's.
    /// </summary>
    internal static double? MissionTimeS()
    {
        var manager = NetworkSceneSingleton<MissionManager>.i;
        return manager != null && manager.Identity.World != null ? Round(manager.MissionTime) : null;
    }

    void WriteOwn(JsonTextWriter w, Aircraft ac, double heading)
    {
        var t = ac.transform;
        var rb = ac.CockpitRB();
        Vector3 v = rb != null ? rb.linearVelocity : Vector3.zero;
        var pos = ac.GlobalPosition();
        w.WritePropertyName(F.Own);
        w.WriteStartObject();
        Field(w, F.Id, ac.persistentID.Id);
        Field(w, F.Name, ac.UniqueName);
        Field(w, F.Type, ac.definition.jsonKey);
        Field(w, F.Alive, !ac.disabled);
        Vector(w, F.Pos, pos.x, pos.y, pos.z, 2);
        Field(w, F.AltMslM, Round(pos.y));
        Field(w, F.AltAglM, Round(ac.radarAlt));
        Field(w, F.TasMps, Round((v - ac.GetWindVelocity()).magnitude));
        Field(w, F.GsMps, Round(new Vector2(v.x, v.z).magnitude));
        Field(w, F.Mach, Math.Round(ac.speed / LevelInfo.GetSpeedOfSound(pos.y), 3));
        Field(w, F.HdgDeg, heading);
        Field(w, F.TrackDeg, Rules.CompassDeg(v.x, v.z));
        Field(w, F.PitchDeg, Math.Round(Rules.PitchDeg(t.forward.y), 2));
        Field(w, F.RollDeg, Math.Round(Rules.RollDeg(t.right.y, t.up.y), 2));
        Field(w, F.VsMps, Round(v.y));
        Vector(w, F.VelMps, v.x, v.y, v.z, 2);
        Field(w, F.GKin, Round(ac.gForce));
        Field(w, F.FuelFrac, Math.Round(ac.GetFuelLevel(), 4));
        Field(w, F.Gear, GearWords[ac.gearState]);
        if (ac == bound && airbrakes.Count + splits.Count > 0)
        {
            float open = 0f;
            foreach (var airbrake in airbrakes)
            {
                open = airbrake != null ? Mathf.Max(open, airbrakeOpen!(airbrake)) : open;
            }

            foreach (var split in splits)
            {
                open = split != null ? Mathf.Max(open, splitAmount!(split) / maxSplit!(split)) : open;
            }

            Field(w, F.Airbrake, Math.Round(open, 3));
        }

        if (ac == bound && afterburnerNozzles.Count > 0)
        {
            float lit = 0f;
            foreach (var nozzle in afterburnerNozzles)
            {
                if (nozzle != null)
                {
                    foreach (var stage in (Array)nozzleStages!.GetValue(nozzle))
                    {
                        lit = Mathf.Max(lit, (float)stageAmount!.GetValue(stage));
                    }
                }
            }

            Field(w, F.Afterburner, Math.Round(lit, 3));
        }

        var inputs = ac.GetInputs();
        w.WritePropertyName(F.Inputs);
        w.WriteStartObject();
        Field(w, F.Pitch, Math.Round(inputs.pitch, 3));
        Field(w, F.Roll, Math.Round(inputs.roll, 3));
        Field(w, F.Yaw, Math.Round(inputs.yaw, 3));
        Field(w, F.Throttle, Math.Round(inputs.throttle, 3));
        Field(w, F.Brake, Math.Round(inputs.brake, 3));
        w.WriteEndObject();

        var weapons = ac.weaponManager;
        var station = weapons != null ? weapons.currentWeaponStation : null;
        if (station != null && station.WeaponInfo != null)
        {
            w.WritePropertyName(F.Station);
            w.WriteStartObject();
            Field(w, F.Name, station.WeaponInfo.weaponName);
            Field(w, F.Ammo, station.Ammo);
            Field(w, F.Ready, station.Ready());
            Field(w, F.Safety, station.SafetyIsOn(ac));
            w.WriteEndObject();
        }

        w.WritePropertyName(F.Stations);
        w.WriteStartArray();
        for (int i = 0; i < ac.weaponStations.Count; i++)
        {
            var each = ac.weaponStations[i];
            w.WriteStartObject();
            Field(w, F.Name, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Field(w, F.Weapon, each.WeaponInfo != null ? each.WeaponInfo.weaponName : "");
            Field(w, F.Ammo, each.Ammo);
            Field(w, F.Ready, each.WeaponInfo != null && each.Ready());
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WritePropertyName(F.Target);
        w.WriteStartArray();
        var targets = weapons != null ? weapons.GetTargetList() : null;
        if (targets != null)
        {
            foreach (var target in targets)
            {
                w.WriteValue(target != null ? target.UniqueName : "");
            }
        }

        w.WriteEndArray();
        if (ac.GetAllParts().Count > 0)
        {
            Field(w, F.HpFrac, HpFrac(ac));
        }

        WriteOwnMissiles(w);
        FlightTelemetry.Write(w, ac, rb, v);
        w.WriteEndObject();
    }

    /// <summary>
    /// Each of the player's missiles from its first physics step, which sets Missile.speed from the launch velocity (Missile.cs:841,
    /// 1558-1559): the launch event comes before it (Missile.cs:798), while speed is still 0. Mach is the speed over
    /// LevelInfo.GetSpeedOfSound, as the missile's own supersonic drag reads it (Missile.cs:1256). A detonated missile is disabled
    /// at once and destroyed 2 s later (Missile.cs:1458-1467), so it leaves the list at the disable, with its missile_end.
    /// </summary>
    void WriteOwnMissiles(JsonTextWriter w)
    {
        ownMissiles.RemoveAll(m => m.Missile == null || m.Missile.disabled);
        w.WritePropertyName(F.Missiles);
        w.WriteStartArray();
        foreach (var (missile, key, launchSpeed, launchMach) in ownMissiles)
        {
            if (missile.timeSinceSpawn <= 0f)
            {
                continue;
            }

            float alt = missile.GlobalPosition().y;
            w.WriteStartObject();
            Field(w, F.Name, key);
            Field(w, F.Id, missile.persistentID.Id);
            Field(w, F.Type, missile.definition.jsonKey);
            Field(w, F.SpeedMps, Round(missile.speed));
            Field(w, F.Mach, Math.Round(missile.speed / LevelInfo.GetSpeedOfSound(alt), 3));
            Field(w, F.AltMslM, Round(alt));
            Field(w, F.LaunchSpeedMps, launchSpeed);
            Field(w, F.LaunchMach, launchMach);
            w.WriteEndObject();
        }

        w.WriteEndArray();
    }

    /// <summary>
    /// What the player's HQ knows, by the HUD's rules (CombatHUD.SetAircraft makes a marker for each): every tracked unit at
    /// <c>TryGetKnownPosition</c>, live while spotted in the last 4 s and frozen after, its own units, live, and every unit
    /// with no HQ, live. Its own buildings and buildings with no HQ it never tracked are left out: an airbase alone brings
    /// dozens (hangars, shelters, helipads), which would crowd every aircraft out of the nearest <see cref="Protocol.MaxContacts"/>.
    /// A unit <see cref="Tracking"/> holds is written past that cap.
    /// </summary>
    void WriteContacts(JsonTextWriter w, Aircraft ac, FactionHQ hq, double heading)
    {
        contacts.Clear();
        var own = ac.GlobalPosition();
        foreach (var entry in hq.trackingDatabase)
        {
            if (entry.Value.TryGetUnit(out var unit) && (unit.NetworkHQ != null || unit is Building))
            {
                Consider(unit, ac, hq, own, untracked: false);
            }
        }

        for (int i = 0; i < hq.factionUnits.Count; i++)
        {
            if (!hq.trackingDatabase.ContainsKey(hq.factionUnits[i]) && UnitRegistry.TryGetUnit(hq.factionUnits[i], out var unit) && unit is not Building)
            {
                Consider(unit, ac, hq, own, untracked: false);
            }
        }

        // A unit with no HQ gets its marker as it registers (UnitRegistry.cs:136-139), whether or not anyone spotted it.
        foreach (var unit in UnitRegistry.allUnits)
        {
            if (unit.NetworkHQ == null && unit is not Building)
            {
                Consider(unit, ac, hq, own, untracked: true);
            }
        }

        contacts.Sort(ByRange);
        w.WritePropertyName(F.Contacts);
        w.WriteStartArray();
        for (int i = 0; i < contacts.Count; i++)
        {
            var c = contacts[i];
            if (i >= Protocol.MaxContacts && !Tracking.Holds(c.Unit))
            {
                continue;
            }

            var to = c.Pos - own;
            w.WriteStartObject();
            Field(w, F.Id, c.Unit.persistentID.Id);
            Field(w, F.Name, c.Unit.UniqueName ?? "");
            Field(w, F.Type, c.Unit.definition.jsonKey);
            Field(w, F.Side, c.Unit.NetworkHQ == hq ? F.Friendly : c.Unit.NetworkHQ == null ? F.Neutral : F.Hostile);
            Field(w, F.Live, c.Live);
            Vector(w, F.Pos, c.Pos.x, c.Pos.y, c.Pos.z, 1);
            Field(w, F.RangeM, Round(c.RangeM));
            Field(w, F.BearingDeg, Rules.RelativeDeg(Rules.CompassDeg(to.x, to.z), heading));
            w.WriteEndObject();
        }

        w.WriteEndArray();
    }

    /// <summary>
    /// A contact at the position its HUD marker shows: the HQ's known one, or when <paramref name="untracked"/> (a unit with no
    /// HQ, which the caller has picked out) the unit itself, live: its marker took no track as the unit registered, so it never
    /// grows outdated, whether or not the HQ spots the unit later (HUDUnitMarker.cs:64, 218-222, 292-296).
    /// </summary>
    void Consider(Unit unit, Aircraft ac, FactionHQ hq, GlobalPosition own, bool untracked)
    {
        var pos = untracked ? unit.GlobalPosition() : default;
        if (unit == ac || unit.disabled || unit is Scenery || (!untracked && !hq.TryGetKnownPosition(unit, out pos)))
        {
            return;
        }

        contacts.Add((unit, pos, FastMath.Distance(own, pos), untracked || hq.IsTargetBeingTracked(unit)));
    }

    /// <summary>
    /// Known missiles (MissileWarning.knownMissiles) and RWR emitters as the map's ping lines show them (RadarMapVis,
    /// DynamicMap.cs:13-56): each for its ping's life (<see cref="Rules.RwrLifeS"/>), dropped once the emitter or the player's
    /// aircraft is disabled.
    /// </summary>
    void WriteThreats(JsonTextWriter w, Aircraft? ac, double heading)
    {
        w.WritePropertyName(F.Threats);
        w.WriteStartObject();
        w.WritePropertyName(F.Missiles);
        w.WriteStartArray();
        var mws = ac != null ? ac.GetMissileWarningSystem() : null;
        if (ac != null && mws != null)
        {
            foreach (var missile in mws.knownMissiles)
            {
                if (missile != null && !missile.disabled)
                {
                    WriteMissile(w, ac, missile, heading);
                }
            }
        }

        w.WriteEndArray();
        w.WritePropertyName(F.Rwr);
        w.WriteStartArray();
        float now = Time.timeSinceLevelLoad;
        expired.Clear();
        foreach (var ping in pings)
        {
            var emitter = ping.Key;
            if (emitter == null || emitter.disabled || now > ping.Value.Until || ac == null || ac.disabled)
            {
                expired.Add(emitter!);
                continue;
            }

            // The map's ping line draws from the emitter's live position (DynamicMap.cs:47, RadarMapVis.Refresh).
            var to = emitter.GlobalPosition() - ac.GlobalPosition();
            w.WriteStartObject();

            // Only for an emitter the HQ knows: for any other the TacScreen shows a direction alone (TacScreen.cs:164-198).
            if (ac.NetworkHQ != null && ac.NetworkHQ.TryGetKnownPosition(emitter, out _))
            {
                Field(w, F.Id, emitter.persistentID.Id);
                Field(w, F.Type, emitter.definition.jsonKey);
            }

            Field(w, F.BearingDeg, Rules.RelativeDeg(Rules.CompassDeg(to.x, to.z), heading));
            Field(w, F.Detected, ping.Value.Detected);
            Field(w, F.IsTarget, ping.Value.IsTarget);
            Field(w, F.AgeS, Round(now - ping.Value.At));
            w.WriteEndObject();
        }

        expired.ForEach(e => pings.Remove(e));
        w.WriteEndArray();
        w.WriteEndObject();
    }

    /// <summary>
    /// One known missile. Range and bearing from its true position, as the HUD's threat list reads the range (ThreatItem.cs:78);
    /// <c>cam</c> toward where its HUD marker shows it: the missile while the marker is live, the HQ's known position once the
    /// marker is outdated (HUDUnitMarker.UpdatePosition), by the rule of the HUD in use (<see cref="Rules.MissileMarker"/>).
    /// </summary>
    void WriteMissile(JsonTextWriter w, Aircraft ac, Missile missile, double heading)
    {
        var at = missile.GlobalPosition();
        var to = at - ac.GlobalPosition();
        w.WriteStartObject();
        Field(w, F.Id, missile.persistentID.Id);
        if (names.TryGetValue(missile, out var name))
        {
            Field(w, F.Name, name);
        }

        Field(w, F.Type, missile.definition.jsonKey);
        Field(w, F.RangeM, Round(to.magnitude));
        Field(w, F.BearingDeg, Rules.RelativeDeg(Rules.CompassDeg(to.x, to.z), heading));
        string marker = F.MarkerNone;
        GlobalPosition? shown = null;
        var hud = SceneSingleton<CombatHUD>.i;
        if (hud != null && hud.TryGetMarker(missile, out var hudMarker))
        {
            bool hud3d = SceneSingleton<NuclearOption.PhysicalHUD.HUDModeManager>.i is { } modes && modes.IsPhysical3D;
            bool observed = ac.NetworkHQ == null || ac.NetworkHQ.GetTrackingData(missile.persistentID) is not { } track || track.Observed();
            marker = Rules.MissileMarker(hud3d, hudMarker.outdated, observed);
            if (marker == F.MarkerLive)
            {
                shown = at;
            }
            else if (ac.NetworkHQ != null && ac.NetworkHQ.TryGetKnownPosition(missile, out var known))
            {
                shown = known;
            }
        }

        Field(w, F.Marker, marker);
        var cameras = SceneSingleton<CameraStateManager>.i;
        if (shown is { } position && cameras != null && cameras.mainCamera != null)
        {
            var camera = cameras.mainCamera.transform;
            var direction = camera.InverseTransformDirection(position.ToLocalPosition() - camera.position).normalized;
            Vector(w, F.Cam, direction.x, direction.y, direction.z, 3);
        }

        w.WriteEndObject();
    }

    void WarningOn(MissileWarning.OnMissileWarning e) => Warned(EventNames.WarningOn, e.missile);

    void WarningOff(MissileWarning.OffMissileWarning e) => Warned(EventNames.WarningOff, e.missile);

    void Warned(string name, Missile missile)
    {
        if (missile == null || bound == null)
        {
            return;
        }

        // Only warning_on watches: warning_off follows the missile's end, and watching it again would hold it forever.
        if (name == EventNames.WarningOff)
        {
            MissileEvent(name, missile);
            return;
        }

        Watch(missile, "");
        var to = missile.GlobalPosition() - bound.GlobalPosition();
        double heading = Rules.CompassDeg(bound.transform.forward.x, bound.transform.forward.z);
        MissileEvent(name, missile, (E.RangeM, Round(to.magnitude)), (E.BearingDeg, Rules.RelativeDeg(Rules.CompassDeg(to.x, to.z), heading)));
    }

    void OwnLaunch(Missile missile)
    {
        Watch(missile, "");
        var mission = NetworkSceneSingleton<MissionManager>.i;
        if (mission != launchMission)
        {
            launchMission = mission;
            ownLaunches = 0;
        }

        // The launch event comes before StartMissile sets the rigidbody to startingVelocity (Missile.cs:798, 841), which the
        // spawn gave it with startPosition (Spawner.cs:577-579); the first physics step reads that velocity as its speed.
        float speed = missile.startingVelocity.magnitude, alt = missile.GlobalPosition().y;
        ownMissiles.Add((missile, (++ownLaunches).ToString(System.Globalization.CultureInfo.InvariantCulture), Round(speed),
            Math.Round(speed / LevelInfo.GetSpeedOfSound(alt), 3)));
        string target = UnitRegistry.TryGetUnit(missile.targetID, out var unit) && unit != null ? unit.UniqueName ?? "" : "";
        trace.Event(EventNames.OwnLaunch, (E.MissileId, missile.persistentID.Id), (E.Type, missile.definition.jsonKey), (E.Target, target));
    }

    /// <summary>
    /// Returning the aircraft to its side's inventory (an eject stopped at an airbase, Aircraft.ReturnToInventory) disables it
    /// too, which is no loss but the sortie's end, told as returned; and so does the ejection sequence once the pilot is out
    /// (Aircraft.cs:264-276), whose loss the eject event already tells. ReturnToInventory sets Returned just before it disables
    /// the aircraft and ReportKilled changes the state after the disable, so the state is read now. The game disables the
    /// aircraft before the killing hit's damage applies (UnitPart.cs:317-325), so destroyed waits for <see cref="Update"/>.
    /// </summary>
    void OwnDisabled(Unit unit)
    {
        // A landed eject only opens the canopy and never raises onEject (Aircraft.cs:2775-2782); the pilot is out by the
        // disable (Aircraft.cs:2137), so the eject is told here.
        if (!ejected && unit is Aircraft ac && ac.pilots.Any(p => p.ejected))
        {
            Eject();
        }

        if (unit.unitState == Unit.UnitState.Returned)
        {
            trace.Event(EventNames.Returned);
        }
        else if (!ejected)
        {
            pendingDestroyed = unit;
        }
    }

    void MissileDisabled(Unit unit) => End(unit as Missile, null);

    /// <summary>
    /// Aircraft.onEject, raised as the canopy goes in the air (Aircraft.cs:2791), before the sequence disables the aircraft; a
    /// landed eject is told at that disable instead (<see cref="OwnDisabled"/>).
    /// </summary>
    void Eject()
    {
        ejected = true;
        trace.Event(EventNames.Eject);
    }

    void Gear(Aircraft.OnSetGear g) => trace.Event(EventNames.Gear, (E.State, GearWords[g.gearState]));

    /// <summary>Keeps the latest ping, held until the later of its own life's end and an earlier ping's, as the map line is.</summary>
    void Ping(Aircraft.OnRadarWarning r)
    {
        if (r.emitter == null)
        {
            return;
        }

        float now = Time.timeSinceLevelLoad, until = now + Rules.RwrLifeS(r.detected, r.isTarget);
        pings[r.emitter] = (now, pings.TryGetValue(r.emitter, out var was) ? Math.Max(was.Until, until) : until, r.detected, r.isTarget);
    }

    /// <summary>
    /// The wreck's fire and break-up after destroyed tell nothing; the killing hit still counts, since the disable that queues
    /// destroyed comes before its damage applies (UnitPart.cs:317-325).
    /// </summary>
    bool Wrecked => bound != null && bound.disabled && pendingDestroyed is null;

    void PartDamage(UnitPart.OnApplyDamage d)
    {
        if (Wrecked)
        {
            return;
        }

        damage += d.pierceDamage + d.blastDamage + d.fireDamage + d.impactDamage;
        damagedParts++;
    }

    /// <summary>
    /// A part leaving the aircraft, torn off or with the part it hangs from (UnitPart.Break, UnitPart_OnParentDetach), and a
    /// landing gear breaking (LandingGear.BreakWheel) apply no damage, so each counts as a part with no amount: in run
    /// 20261003-183742-sortie the taxi broke the nose gear in the dirt by Sandrift's service point, then a part came off,
    /// and no damage event was written. A part counts once: in simple physics a part that went with its parent then breaks
    /// too (AeroPart.UnitPart_OnParentDetach), raising OnDetach again.
    /// </summary>
    void PartLost(UnitPart part)
    {
        if (!detached.Add(part))
        {
            return;
        }

        if (!Wrecked)
        {
            damagedParts++;
        }

        PartDetached(part);
    }

    /// <summary>
    /// The part torn off at its joint (UnitPart.Break marks it Broken before its first OnDetach, UnitPart.cs:406-415), not the
    /// parts that go with it, whose first OnDetach comes from their parent's. Told after destroyed too, unlike damage: the
    /// order a break-up took is the point.
    /// </summary>
    void PartDetached(UnitPart part)
    {
        if (part != null && attachBroken != null && (bool)attachBroken.GetValue(partAttach!.GetValue(part)))
        {
            trace.Event(EventNames.PartDetached, (E.Part, part.name));
        }
    }

    void GearBroke(LandingGear _)
    {
        if (!Wrecked)
        {
            damagedParts++;
        }
    }

    /// <summary>Only a live aircraft reaching the ground: the game raises OnTouchdown for a disabled wreck too, landing and lifting off.</summary>
    void Touchdown()
    {
        if (bound == null || bound.disabled)
        {
            return;
        }

        var rb = bound.CockpitRB();
        Vector3 v = rb != null ? rb.linearVelocity : Vector3.zero;
        trace.Event(EventNames.Touchdown, (E.VsMps, Round(v.y)), (E.GsMps, Round(new Vector2(v.x, v.z).magnitude)));
    }

    void FlushDamage()
    {
        if (damagedParts == 0)
        {
            return;
        }

        trace.Event(EventNames.Damage, (E.Amount, Round(damage)), (E.Parts, damagedParts), (E.HpFrac, bound != null ? HpFrac(bound) : 0));
        damage = 0;
        damagedParts = 0;
    }

    static double HpFrac(Unit unit)
    {
        double health = 0;
        var all = unit.GetAllParts();
        foreach (var part in all)
        {
            health += Rules.PartHealth(part.hitPoints, part.IsDetached());
        }

        return all.Count > 0 ? Math.Round(health / all.Count, 3) : 0;
    }

    /// <summary>Remembers the missile taking damage, and the one before it, which a nested call restores.</summary>
    static void TakeDamagePrefix(Missile __instance, out Missile? __state)
    {
        __state = damaging;
        damaging = __instance;
    }

    /// <summary>
    /// A finalizer, so the missile before it is restored even when TakeDamage throws, and void: HarmonyX rethrows past a void
    /// finalizer, while one that returns the exception makes it throw it anew, which drops every frame below TakeDamage and
    /// with them the frames the log check credits an error to.
    /// </summary>
    static void TakeDamageFinalizer(Missile? __state) => damaging = __state;

    /// <summary>
    /// Every impact on a damageable collider goes through Missile.PenetrateObject before the impact fuse detonates, at once or
    /// after its delay (Missile.cs:1361, 1386, 1426), so the part it hit names the unit; a map building has none (MapBuilding.GetUnit).
    /// </summary>
    static void PenetratePrefix(Missile __instance, IDamageable damageable)
    {
        if (current != null && current.watched.Contains(__instance) && damageable?.GetUnit() is { } unit && unit != null)
        {
            current.struck[__instance] = unit;
        }
    }

    /// <summary>
    /// Runs as Missile.Detonate starts, before the missile disables, with the arguments that say what it hit. The game passes
    /// hitTerrain false for the sea: below its surface (Missile.cs:1319) and within 0.2 m of a hit below it (Missile.cs:1381).
    /// </summary>
    /// <summary>
    /// mission_end as the game decides the mission (GameManager.cs:181): once, since the game ignores a second FinishGame until
    /// the next mission resets it. Its log line is at Info, which never reaches the trace.
    /// </summary>
    static void FinishGamePrefix(GameResolution resolution)
    {
        if (GameManager.gameResolution == GameResolution.Ongoing && resolution != GameResolution.Ongoing)
        {
            current?.trace.Event(EventNames.MissionEnd, (EventFields.Resolution, resolution == GameResolution.Victory ? EventFields.Victory : EventFields.Defeat),
                (EventFields.MissionTimeS, MissionTimeS() ?? 0));
        }
    }

    /// <summary>
    /// kill from the game's kill report: Unit.ReportKilled (Unit.cs:1535) credits the unit with the most damage and sends
    /// RpcKillMessage for every unit killed (Unit.cs:1602), on the host only. The kill feed names both units the same way
    /// (MessageManager.cs:331), through the registry, which keeps a killer already gone.
    /// </summary>
    static void KillMessagePrefix(PersistentID killerID, PersistentID killedID)
    {
        if (current != null && NetworkSceneSingleton<MissionManager>.i != current.leftMission && UnitRegistry.TryGetPersistentUnit(killedID, out var killed))
        {
            string name = current.KillName(killedID, killed);
            current.killedNames[killedID] = name;
            current.trace.Event(EventNames.Kill, (CommandArgs.Unit, name), (E.Type, killed.definition.jsonKey),
                (RecordFields.By, UnitRegistry.TryGetPersistentUnit(killerID, out var killer) ? current.KillName(killerID, killer) : ""));
        }
    }

    /// <summary>A unit as missile_end's struck names it, or once its GameObject is gone, as its own kill named it, else its kill feed name and type.</summary>
    string KillName(PersistentID id, PersistentUnit unit) => unit.unit != null ? GameAi.ShownName(unit.unit)
        : killedNames.TryGetValue(id, out var name) ? name : $"{unit.unitName} ({unit.definition.jsonKey})";

    static void DetonatePrefix(Missile __instance, bool hitArmor, bool hitTerrain)
    {
        if (!__instance.disabled)
        {
            bool sea = __instance.transform.position.y <= Datum.LocalSeaY + 1f;
            current?.End(__instance, (hitArmor, hitTerrain || sea, ReferenceEquals(__instance, damaging)));
        }
    }

    /// <summary>missile_end for a watched missile, once: from the Detonate patch, or from its disable when it never detonated.</summary>
    void End(Missile? missile, (bool HitArmor, bool HitTerrain, bool ShotDown)? detonated)
    {
        if (missile is null || !watched.Remove(missile))
        {
            return;
        }

        double? range = UnitRegistry.TryGetUnit(missile.targetID, out var target) && target != null
            ? FastMath.Distance(missile.GlobalPosition(), target.GlobalPosition()) : null;
        string reason = Rules.MissileReason(detonated, range);
        var fields = new List<(string Field, object Value)> { (E.Result, Rules.MissileResult(range, reason)), (E.Reason, reason), (E.FlightS, Round(missile.timeSinceSpawn)) };
        if (penetratePatched)
        {
            fields.Add((E.Struck, struck.Remove(missile, out var unit) && unit != null ? GameAi.ShownName(unit) : ""));
        }

        MissileEvent(EventNames.MissileEnd, missile, fields.ToArray());
        missile.onDisableUnit -= MissileDisabled;
    }

    void MissileEvent(string name, Missile missile, params (string Field, object Value)[] more)
    {
        var fields = new List<(string Field, object Value)>();
        if (names.TryGetValue(missile, out var spawned))
        {
            fields.Add((E.Missile, spawned));
        }

        fields.Add((E.MissileId, missile.persistentID.Id));
        fields.Add((E.Type, missile.definition.jsonKey));
        fields.AddRange(more);
        trace.Event(name, fields.ToArray());
    }

    internal static void Field(JsonTextWriter w, string name, double value)
    {
        w.WritePropertyName(name);
        w.WriteValue(value);
    }

    internal static void Field(JsonTextWriter w, string name, bool value)
    {
        w.WritePropertyName(name);
        w.WriteValue(value);
    }

    internal static void Field(JsonTextWriter w, string name, string value)
    {
        w.WritePropertyName(name);
        w.WriteValue(value);
    }

    internal static void Field(JsonTextWriter w, string name, long value)
    {
        w.WritePropertyName(name);
        w.WriteValue(value);
    }

    internal static void Vector(JsonTextWriter w, string name, float x, float y, float z, int decimals)
    {
        w.WritePropertyName(name);
        w.WriteStartObject();
        Field(w, F.X, Math.Round(x, decimals));
        Field(w, F.Y, Math.Round(y, decimals));
        Field(w, F.Z, Math.Round(z, decimals));
        w.WriteEndObject();
    }

    static double Round(double v) => Math.Round(v, 2);

    static readonly uint OwnPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

    /// <summary>
    /// Whether the game holds the Windows foreground, where a person's keys and clicks go. Not Application.isFocused: when
    /// Windows refuses the foreground to a game launched from a background shell, it activates the window inside the game's
    /// own thread instead, and isFocused reads true for a whole run no input could reach.
    /// </summary>
    static bool HoldsForeground()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        return pid == OwnPid;
    }

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
}
