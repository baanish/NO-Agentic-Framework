using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json;
using NoAgenticFramework.Shared;
using NuclearOption.SavedMission;
using UnityEngine;
using E = NoAgenticFramework.Shared.EventFields;
using T = NoAgenticFramework.Shared.TruthFields;

namespace NoAgenticFramework;

/// <summary>
/// The game-AI layer (decision 1, depth 1): the game's own AI code used as a library, never as the player's pilot state.
/// <c>ai</c> scripts a game AI fighter, its target pinned through a prefix on AIPilotCombatModes.AssessHQTargets or a path
/// flown by <see cref="AgenticPathState"/>; <c>analyze</c> and <c>suggest</c> ask CombatAI about the player's own shots, from
/// what the player's HQ knows; the truth block tells what each AI aircraft is doing.
/// </summary>
internal static class GameAi
{
    /// <summary>The AI aircraft whose combat AI may pick only this target.</summary>
    static readonly Dictionary<Aircraft, Unit> pins = new();

    /// <summary>The game AI's launchers whose onRegisterMissile writes ai_launch, so each is subscribed once.</summary>
    static readonly HashSet<Unit> launchers = new();
    static readonly HashSet<Aircraft> holdFire = new();
    static readonly HashSet<Ship> airDefenceOff = new();
    static readonly Dictionary<Aircraft, HeldButtons> orders = new();

    static AccessTools.FieldRef<AIPilotCombatModes, Unit>? currentTarget;
    static MethodInfo? assess;
    static readonly MethodInfo? heloMissileAlert = AccessTools.DeclaredMethod(typeof(AIHeloCombatState), "AIHeloCombatState_OnMissileAlert");
    static readonly AiRules.Route<Pilot> route = new();
    public static string RouteMissing { get; private set; } = "AIPilotCombatModes.NoTarget";

    /// <summary>The first game member the pin needs that this build lacks, or empty. A missing member disables only <c>ai</c>.</summary>
    public static string Missing { get; private set; } = "";

    /// <summary>The game member <c>spawn air_defence=false</c> needs that this build lacks, or empty.</summary>
    public static string AirDefenceMissing { get; private set; } = "WeaponStation.Fire";

    public static void Patch(Harmony harmony)
    {
        assess = AccessTools.DeclaredMethod(typeof(AIPilotCombatModes), "AssessHQTargets");
        Missing = assess == null ? "AIPilotCombatModes.AssessHQTargets"
            : new[] { "currentTarget", "currentTargetTracking", "currentWeaponInfo", "targetSearchResults", "allowTargetAssessment" }
                .Where(f => AccessTools.DeclaredField(typeof(AIPilotCombatModes), f) == null).Select(f => "AIPilotCombatModes." + f).FirstOrDefault() ?? "";
        if (Missing.Length == 0)
        {
            Missing = Plugin.PatchSite(harmony, "ai", () =>
            {
                currentTarget = AccessTools.FieldRefAccess<AIPilotCombatModes, Unit>("currentTarget");
                harmony.Patch(assess, prefix: new HarmonyMethod(typeof(GameAi), nameof(AssessPrefix)));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Pilot), nameof(Pilot.Fire)), prefix: new HarmonyMethod(typeof(GameAi), nameof(FirePrefix)));
            }, assess);
        }
        else
        {
            Plugin.Log.LogWarning($"ai is disabled: {Missing} is missing in this game build.");
        }

        if (AccessTools.DeclaredMethod(typeof(WeaponStation), nameof(WeaponStation.Fire), new[] { typeof(Unit), typeof(Unit) }) is { } stationFire)
        {
            AirDefenceMissing = Plugin.PatchSite(harmony, "air_defence", () => harmony.Patch(stationFire, prefix: new HarmonyMethod(typeof(GameAi), nameof(StationFirePrefix))), stationFire);
        }

        var idle = AccessTools.DeclaredMethod(typeof(AIPilotCombatModes), "NoTarget", new[] { typeof(bool), typeof(bool) });
        if (Handoff.Missing.Length > 0) RouteMissing = Handoff.Missing;
        else if (idle != null)
        {
            RouteMissing = Plugin.PatchSite(harmony, "ai route", () => harmony.Patch(idle,
                prefix: new HarmonyMethod(typeof(GameAi), nameof(IdlePrefix)),
                postfix: new HarmonyMethod(typeof(GameAi), nameof(IdlePostfix)),
                finalizer: new HarmonyMethod(typeof(GameAi), nameof(IdleFinalizer))), idle);
        }

        if (AccessTools.DeclaredMethod(typeof(FactionHQ), nameof(FactionHQ.GetAircraftThreat)) is { } threat)
        {
            Plugin.PatchSite(harmony, "the game AI on a client", () => harmony.Patch(threat, prefix: new HarmonyMethod(typeof(GameAi), nameof(ThreatPrefix))), threat);
        }
    }

    /// <summary>
    /// The game runs its combat AI only on the server, and only the server's HQ builds a threat tracker (FactionHQ.ServerSetup),
    /// but a client's own aircraft under <c>fly mode=ai</c> runs it on that client, where CombatAI.ChooseHQTarget's far-target
    /// veto read the missing tracker and threw, losing that cycle's target choice. With no tracker the threat reads 0, as the
    /// tracker itself answers for a unit it doesn't know, so the veto never drops the target.
    /// </summary>
    static bool ThreatPrefix(ThreatTracker ___aircraftThreatTracker, ref float __result)
    {
        if (___aircraftThreatTracker != null)
        {
            return true;
        }

        __result = 0f;
        return false;
    }

    /// <summary>For a restart: the pins and the launchers are the old mission's units.</summary>
    public static void Forget()
    {
        route.Clear();
        pins.Clear();
        launchers.Clear();
        foreach (var held in orders.Values) held.Clear();
        orders.Clear();
        holdFire.Clear();
        airDefenceOff.Clear();
    }

    static bool CanGuide(Pilot pilot)
    {
        if (pilot == null || pilot.dead || pilot.ejected || pilot.playerControlled || pilot.currentState is not AIPilotCombatModes)
            return false;
        var ac = pilot.aircraft;
        if (ac == null || ac.disabled || ac.remoteSim || ac.Player != null || ac.SavedUnit is SavedAircraft { playerControlled: true }
            || ac.NetworkHQ == null || GameManager.GetLocalAircraft(out var own) && own == ac
            || ac.IsLanded() || ac.GetFuelLevel() <= 0.2f) return false;
        var parts = ac.GetAllParts();
        foreach (var part in parts)
            if (part == null || ObservationRules.PartHealth(part.hitPoints, part.IsDetached()) != 1) return false;
        return parts.Count > 0;
    }

    // Limit the landing veto to the synchronous idle decision. A low fuel return stays with the game.
    static void IdlePrefix(Pilot ___pilot, bool checkMode, object ___fuelChecker, out Pilot? __state)
    {
        __state = route.BeginIdle(___pilot, !checkMode || route.Owns(___pilot) && CanGuide(___pilot)
            && AgenticPathState.HasEnoughFuel(___fuelChecker));
    }

    internal static bool Guiding(Pilot pilot) => route.Guiding(pilot);

    static void IdlePostfix(Pilot ___pilot, bool enterMode, bool checkMode, ref GlobalPosition ___destination)
    {
        if (!(enterMode || checkMode) || !Guiding(___pilot) || ___pilot.GetCurrentState() != "No Target") return;
        var at = ___pilot.aircraft.GlobalPosition();
        var point = route.Next(at.x, at.z);
        ___destination = new GlobalPosition((float)point.X, (float)point.AltM, (float)point.Z);
    }

    static void IdleFinalizer(Pilot? __state) => route.EndIdle(__state);

    static bool FirePrefix(Pilot __instance) => !holdFire.Contains(__instance.aircraft);

    /// <summary>
    /// A ship's turrets and its fire control both shoot through WeaponStation.Fire (Turret.cs:853, FireControl.cs:130), its
    /// point defence guns and SAMs alike, so a ship spawned with <c>air_defence=false</c> skips each shot at an aircraft or a
    /// missile there. Its turrets still pick and track targets, and it still fires at ships and ground units.
    /// </summary>
    static bool StationFirePrefix(Unit owner, Unit target) => !(target is Aircraft or Missile && owner is Ship ship && airDefenceOff.Contains(ship));

    internal static void AirDefenceOff(Ship ship) => airDefenceOff.Add(ship);

    internal static void HoldFire(Aircraft aircraft, bool held)
    {
        if (held) holdFire.Add(aircraft);
        else holdFire.Remove(aircraft);
    }

    public static void Tick()
    {
        if (route.Owner is { } pilot && !CanGuide(pilot)) route.Clear();
        foreach (var pair in orders.ToArray())
        {
            pair.Value.Tick();
            if (pair.Key == null || pair.Key.disabled || !pair.Value.Active) orders.Remove(pair.Key!);
        }
    }

    /// <summary>
    /// <c>fly mode=ai</c>: the player's own new combat AI assesses its targets at once rather than at its first 5 s tick, held
    /// to <paramref name="target"/> through the same prefix as <c>ai pin</c> when there is one.
    /// </summary>
    internal static void Assess(Aircraft own, AIPilotCombatModes combat, Unit? target)
    {
        if (target != null)
        {
            pins[own] = target;
        }

        assess?.Invoke(combat, null);
    }

    internal static void Unpin(Aircraft aircraft) => pins.Remove(aircraft);

    /// <summary><c>ai</c>: exactly one of pin with target, path with points, or release (<see cref="CommandNames.Ai"/>).</summary>
    public static Dictionary<string, object?> Command(Dictionary<string, string> args)
    {
        if (args.ContainsKey(CommandArgs.Damage) && args.TryGetValue(CommandArgs.Unit, out var damaged))
        {
            var damageArgs = args.Where(a => a.Key != CommandArgs.Unit).ToDictionary(a => a.Key, a => a.Value);
            if (ActRules.DamageError(damageArgs) is { } badDamage) return Plugin.Refuse(badDamage);
            var matches = UnitRegistry.allUnits.FindAll(u => u.UniqueName == damaged && !u.disabled);
            if (matches.Count > 1) return Plugin.Refuse($"unit={damaged} names more than one live unit");
            return matches.FirstOrDefault() is Aircraft ac ? Act.Damage(ac, damageArgs[CommandArgs.Damage], damageArgs[CommandArgs.Amount])
                : Plugin.Refuse($"unit={damaged} is not a live aircraft: use its UniqueName");
        }

        if (Missing.Length > 0)
        {
            return Plugin.Refuse($"ai is disabled: {Missing} is missing in this game build");
        }

        if (AiRules.ArgsError(args) is { } wrong) return Plugin.Refuse("ai " + wrong);
        if (args.TryGetValue(CommandArgs.Unit, out var name)) return Order(name, args);
        return args.Count == 2 && args.TryGetValue(CommandArgs.Pin, out var pinned) && args.TryGetValue(CommandArgs.Target, out var target) ? Pin(pinned, target)
            : args.Count == 2 && args.TryGetValue(CommandArgs.Path, out var flown) && args.TryGetValue(CommandArgs.Points, out var points) ? Path(flown, points)
            : args.Count == 1 && args.TryGetValue(CommandArgs.Release, out var released) ? Release(released)
            : Plugin.Refuse("ai takes pin=<UniqueName> target=<UniqueName|own>, path=<UniqueName> points=x,z,alt_m;..., or release=<UniqueName>");
    }

    static Dictionary<string, object?> Order(string name, Dictionary<string, string> args)
    {
        bool routing = args.TryGetValue(CommandArgs.Route, out var enabled);
        if (AiAircraft(name, out var ac, fixedWing: routing) is { } refused) return refused;
        if (routing)
        {
            if (UnitRegistry.allUnits.Count(u => !u.disabled && u.UniqueName == name) != 1)
                return Plugin.Refuse($"unit={name} names more than one live unit");
            var pilot = ac.pilots[0];
            if (enabled == "false")
                return route.Stop(pilot) ? Plugin.Ok() : Plugin.Refuse($"{name} has no route");
            if (RouteMissing.Length > 0) return Plugin.Refuse($"ai route unavailable: {RouteMissing}");
            if (!CanGuide(pilot)) return Plugin.Refuse($"{name} needs an intact airborne aircraft on its combat AI with more than 20% fuel");
            return route.Start(pilot, args[CommandArgs.Points]) ? Plugin.Ok()
                : Plugin.Refuse("another aircraft has a route; clear it with route=false first");
        }
        if (args.TryGetValue(CommandArgs.HoldFire, out var value))
        {
            if (value == "true" && ac.weaponStations.Any(s => s.SalvoInProgress))
                return Plugin.Refuse($"{name} already has a salvo in progress; wait for its ordered or combat salvo to finish before setting hold_fire");
            HoldFire(ac, value == "true");
            return Plugin.Ok();
        }
        if (!orders.TryGetValue(ac, out var held)) orders[ac] = held = new HeldButtons(ac);
        if (!args.TryGetValue(CommandArgs.Fire, out var seconds))
        {
            var action = args.First(p => ActRules.Held.Contains(p.Key));
            return Act.Countermeasures(ac, action.Key, action.Value, held);
        }
        int index = int.Parse(args[CommandArgs.Station], System.Globalization.CultureInfo.InvariantCulture);
        if (index >= ac.weaponStations.Count) return Plugin.Refuse($"station={index} is not a station of {name} (stations: {Act.Stations(ac)})");
        var station = ac.weaponStations[index];
        if (Act.CannotFire(ac, station, name) is { } cannot) return Plugin.Refuse(cannot);
        var targets = new List<Unit>();
        foreach (string targetName in args[CommandArgs.Target].Split(','))
        {
            var target = targetName == CommandArgs.Own && GameManager.GetLocalAircraft(out var own) ? own : LiveUnit(targetName);
            if (target == null || target.disabled) return Plugin.Refuse($"target={targetName} is not live; wait for it to spawn");
            if (target.NetworkHQ == ac.NetworkHQ) return Plugin.Refuse($"target={targetName} is on {name}'s side; choose an opposing target");
            if (target.NetworkHQ != null && !ac.NetworkHQ.IsTargetPositionAccurate(target, 100f))
                return Plugin.Refuse($"{name}'s side has no accurate track on {targetName}; wait for its sensors to track the target");
            targets.Add(target);
        }
        ac.SetActiveStation((byte)index);
        ac.weaponManager.ClearTargetList();
        foreach (var target in targets.AsEnumerable().Reverse())
        {
            if (target.NetworkHQ == null) ac.NetworkHQ.CmdUpdateTrackingInfo(target.persistentID);
            ac.weaponManager.AddTargetList(target);
        }
        held.Fire(station, float.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture));
        return Plugin.Ok();
    }

    /// <summary>
    /// Holds an AI fighter's target: the prefix makes its combat AI weigh only that one from now on, and the assessment runs
    /// at once rather than at the AI's next 5 s tick.
    /// </summary>
    static Dictionary<string, object?> Pin(string name, string targetName)
    {
        if (AiAircraft(name, out var ac) is { } refused)
        {
            return refused;
        }

        if (TargetRefusal(ac, targetName, $"{name}'s own side", out var target) is { } refusedTarget)
        {
            return Plugin.Refuse(refusedTarget);
        }

        // Only the combat state assesses targets (AIPilotCombatModes.cs:180-184); taxi and takeoff hand over to it on their own
        // (AIPilotTaxiState.cs:151, AIPilotTakeoffState.cs:114-119). In any other state a pin would never be read.
        var pilot = ac.pilots[0];
        if (pilot.currentState is not (AIPilotCombatModes or AIPilotTaxiState or AIPilotTakeoffState))
        {
            return Plugin.Refuse($"{name} is {pilot.GetCurrentState()}, not under its combat AI, so a pin would never be read (an AI with no target for 15 s heads home to land);"
                + " ai path then ai release hands an airborne AI back to its combat AI");
        }

        pins[ac] = target!;
        if (pilot.currentState is AIPilotCombatModes combat)
        {
            assess!.Invoke(combat, null);
        }

        return Plugin.Ok();
    }

    /// <summary>
    /// Why <paramref name="targetName"/> can't be the one target <paramref name="shooter"/>'s combat AI is held to, or null with
    /// <paramref name="target"/> the unit: a live unit (own is the player) of another faction than the shooter's, which is on
    /// <paramref name="side"/>, that the shooter's side has an accurate track on. A pin holds only the AI's choice and never
    /// gives its side a track: a given track counts as accurate for 4 s (FactionHQ.cs:1507), so an AI inside its weapon's reach
    /// would fire at once on a track its sensors never made, and on the player's side it would put a unit no sensor found into
    /// the player tier's contacts, HUD markers and map. <c>ai pin</c> and <c>fly mode=ai target=</c> both ask here.
    /// </summary>
    internal static string? TargetRefusal(Aircraft shooter, string targetName, string side, out Unit? target)
    {
        target = targetName == CommandArgs.Own ? (GameManager.GetLocalAircraft(out var own) ? own : null) : LiveUnit(targetName);
        bool players = GameManager.IsLocalHQ(shooter.NetworkHQ);
        return target == null || target.disabled ? $"target={targetName} is not a live unit's UniqueName (own is the player)"
            : target.NetworkHQ == null || target.NetworkHQ == shooter.NetworkHQ
                ? $"target={targetName} is {(target.NetworkHQ == null ? "a unit with no faction" : $"on {side}")}; a game AI fights units of another faction"
            : !shooter.NetworkHQ.IsTargetPositionAccurate(target, 1000f)
                ? $"{(players ? "the player's side" : side)} has no accurate track on {targetName}: wait for "
                    + (players ? $"contacts.{targetName}.live" : targetName == CommandArgs.Own ? "truth.seen_by_enemy" : $"truth.units.{targetName}.seen_by_enemy")
            : null;
    }

    static Dictionary<string, object?> Path(string name, string text)
    {
        if (AiAircraft(name, out var ac, helicopter: true) is { } refused)
        {
            return refused;
        }

        if (ac.IsLanded() || ac.radarAlt < 10f)
        {
            return Plugin.Refuse($"{name} is on the ground; ai path flies an airborne aircraft");
        }

        if (AiRules.ParsePoints(text, out string why) is not { } points)
        {
            return Plugin.Refuse(why);
        }

        if (ac.autopilot is AutopilotHelo && points.Any(p => p.SpeedMps != null))
        {
            return Plugin.Refuse($"{name} is a helicopter, whose autopilot sets its own speed: give its points as x,z,alt_m");
        }

        route.Stop(ac.pilots[0]);
        ac.pilots[0].SwitchState(new AgenticPathState(points.Select(p => new GlobalPosition((float)p.X, (float)p.AltM, (float)p.Z)).ToList(),
            points.Select(p => p.SpeedMps).ToList()));
        return Plugin.Ok();
    }

    /// <summary>
    /// Lets go of a pin and a path. A path's aircraft gets a new AIPilotCombatModes: the old one's LeaveState dropped its
    /// missile-warning handler, which only its constructor adds (AIPilotCombatModes.cs:128, 255). Reused, it would still evade
    /// but skip the handler's 1 to 4 s reaction delay. A helicopter goes back to its own AIHeloCombatState, whose EnterState
    /// adds its missile-warning handler again while its LeaveState never drops it (AIHeloCombatState.cs:101, 652-657), so the
    /// handler is dropped here first and each path and release leaves the one copy.
    /// </summary>
    static Dictionary<string, object?> Release(string name)
    {
        if (AiAircraft(name, out var ac, helicopter: true) is { } refused)
        {
            return refused;
        }

        var released = new List<string>();
        if (pins.Remove(ac))
        {
            released.Add("pin");
        }

        var pilot = ac.pilots[0];
        if (route.Stop(pilot)) released.Add("route");
        if (pilot.currentState is AgenticPathState)
        {
            if (ac.autopilot is AutopilotHelo)
            {
                if (heloMissileAlert != null)
                {
                    ac.GetMissileWarningSystem().onMissileWarning -=
                        AccessTools.MethodDelegate<Action<MissileWarning.OnMissileWarning>>(heloMissileAlert, pilot.AIHeloCombatState);
                }

                pilot.SwitchState(pilot.AIHeloCombatState);
            }
            else
            {
                pilot.AICombatState = new AIPilotCombatModes(ac);
                pilot.SwitchState(pilot.AICombatState);
            }

            released.Add("path");
        }

        if (released.Count == 0)
        {
            return Plugin.Refuse($"{name} has no pin, path or route to release");
        }

        return Plugin.Ok((ReplyFields.Released, string.Join(" ", released)));
    }

    /// <summary>
    /// A refusal, or null with <paramref name="ac"/> a fixed-wing aircraft flown by the game's AI for a faction, in this process,
    /// or with <paramref name="helicopter"/> a helicopter too, one whose pilot has the helicopter combat state the game gives it
    /// (Pilot.cs:282-287).
    /// In a group only the peer that simulates an aircraft runs its pilot state (Pilot.cs:437-461): the host every AI aircraft,
    /// each player's own peer that player's jet (Aircraft.CheckIfLocalSim), so on any other peer a path or a pin never flies.
    /// </summary>
    static Dictionary<string, object?>? AiAircraft(string name, out Aircraft ac, bool fixedWing = true, bool helicopter = false)
    {
        ac = null!;
        var unit = LiveUnit(name);
        if (unit is not Aircraft aircraft)
        {
            return Plugin.Refuse(unit == null ? $"{name} is not a live unit's UniqueName" : $"{name} is a {unit.definition.jsonKey}, not an aircraft; ai scripts aircraft");
        }

        ac = aircraft;
        var pilot = ac.pilots.Length > 0 ? ac.pilots[0] : null;
        return GameManager.GetLocalAircraft(out var own) && own == ac ? Plugin.Refuse($"{name} is the player's aircraft; fly flies it")
            : ac.remoteSim ? Plugin.Refuse(ac.Player == null ? $"{name} is simulated by the host, not this peer; send ai to the host"
                : $"{name} is another peer's jet, simulated by that peer; fly mode=ai there flies it")
            : ac.NetworkHQ == null ? Plugin.Refuse($"{name} has no faction, so the game gives it no AI to script")
            : pilot == null || fixedWing && !(pilot.pilotType == Pilot.PilotType.Plane && ac.autopilot is AutopilotPlane
                || helicopter && ac.autopilot is AutopilotHelo && pilot.AIHeloCombatState != null)
                ? Plugin.Refuse($"{name} is a {ac.definition.jsonKey}; ai path scripts fixed-wing and helicopter AI, ai pin and route fixed-wing AI only")
            : null;
    }

    internal static Unit? LiveUnit(string name) => UnitRegistry.allUnits.Find(u => u.UniqueName == name && !u.disabled);

    /// <summary>
    /// For a pinned AI: the original's work (AIPilotCombatModes.cs:394-421) with the pinned unit as the only candidate, scored
    /// per station as CombatAI.ChooseHQTarget scores one (CombatAI.cs:270-300), and no bravery veto, since a pin commits.
    /// It works from its side's own track and never gives it one: with none, the AI holds without a target until its side
    /// tracks the pinned unit. Any other AI runs the original.
    /// </summary>
    static bool AssessPrefix(Aircraft ___aircraft, Pilot ___pilot, bool ___allowTargetAssessment, ref Unit ___currentTarget,
        ref TrackingInfo ___currentTargetTracking, ref WeaponInfo ___currentWeaponInfo, ref CombatAI.TargetSearchResults ___targetSearchResults)
    {
        if (___aircraft == null || !pins.TryGetValue(___aircraft, out var target))
        {
            return true;
        }

        var weapons = ___aircraft.weaponManager;
        if (!___allowTargetAssessment || (weapons.currentWeaponStation != null && weapons.currentWeaponStation.SalvoInProgress))
        {
            return false;
        }

        if (target == null || target.disabled)
        {
            // The pinned target is gone: the AI chooses for itself again.
            return true;
        }

        var tracking = ___aircraft.NetworkHQ.GetTrackingData(target.persistentID);
        if (tracking == null)
        {
            return false;
        }

        float range = FastMath.Distance(tracking.GetPosition(), ___aircraft.GlobalPosition());
        WeaponStation? best = null;
        float bestScore = 0f, opportunity = 0f;
        bool outOfAmmo = ___aircraft.weaponStations.Count == 0;
        foreach (var station in ___aircraft.weaponStations)
        {
            if (station.Ammo <= 0 || (station.WeaponInfo.energy && ___aircraft.GetPowerSupply().GetCharge() < 0.6f))
            {
                outOfAmmo = true;
                continue;
            }

            if (station.Cargo)
            {
                continue;
            }

            var judged = CombatAI.AnalyzeTarget(station, ___aircraft, tracking, out _, 0f, range, 100f);
            opportunity = Mathf.Max(opportunity, judged.opportunity);
            float score = judged.opportunity * (1f + judged.threat) / range * (range > station.WeaponInfo.targetRequirements.maxRange * 1.2f ? 0.5f : 1f);
            if (score > bestScore)
            {
                bestScore = score;
                best = station;
            }
        }

        ___targetSearchResults = new CombatAI.TargetSearchResults(target, best, opportunity, outOfAmmo, waitingForAlliedAttacks: false);
        ___currentWeaponInfo = best?.WeaponInfo!;
        if (best != null)
        {
            weapons.currentWeaponStation = best;
        }

        ___currentTargetTracking = tracking;
        if (___currentTarget != target)
        {
            ___currentTarget = target;
            weapons.ClearTargetList();
            weapons.AddTargetList(target);
            ___pilot.flightInfo.EnemyContact = true;
        }

        return false;
    }

    /// <summary>
    /// <c>analyze target=</c>: a shot from the player's selected station at that unit, judged by the game's CombatAI from the
    /// player's HQ's track (AnalyzeTarget's opportunity and threat, InterceptViability for a missile), with the range to the
    /// known position, the angle off the nose and the player's speed against the weapon's limits, and the verdict
    /// (<see cref="AiRules.Shot"/>). Refused, with act fire's words, for a station the game would not fire (a safety on, no
    /// ammo), and for a target the player's HQ has no accurate track on. A unit with no HQ has a HUD marker from its spawn and
    /// a track once the act fires at it, so it is judged from where it is.
    /// </summary>
    public static Dictionary<string, object?> Analyze(Dictionary<string, string> args)
    {
        if (!GameManager.GetLocalAircraft(out var own) || own.disabled)
        {
            return Plugin.Refuse("no player aircraft: wait for ready, or restart after an eject or a crash");
        }

        var station = own.weaponManager.currentWeaponStation;
        if (station == null || station.WeaponInfo == null)
        {
            return Plugin.Refuse($"no weapon station is selected: act station=<i> first (stations: {Act.Stations(own)})");
        }

        if (Act.CannotFire(own, station) is { } cannot)
        {
            return Plugin.Refuse(cannot);
        }

        args.TryGetValue(CommandArgs.Target, out var name);
        var target = name is null ? null : LiveUnit(name);
        if (target == null)
        {
            return Plugin.Refuse($"target={name} is not a live unit's UniqueName; contacts lists the units the player's HQ knows");
        }

        var hq = own.NetworkHQ;
        if (target.NetworkHQ == hq)
        {
            return Plugin.Refuse($"target={name} is on the player's own side");
        }

        // The AI's own targetAccurate test (AIPilotCombatModes.cs:502), false with no track too: it holds fire on a track frozen
        // away from the target, whose range and angle would be where the target was.
        if (target.NetworkHQ != null && !hq.IsTargetPositionAccurate(target, 100f))
        {
            return Plugin.Refuse($"the player's HQ has no accurate track on {name}: wait for contacts.{name}.live");
        }

        var tracking = hq.GetTrackingData(target.persistentID) ?? new TrackingInfo(target);
        var info = station.WeaponInfo;
        var limits = info.targetRequirements;
        var judged = CombatAI.AnalyzeTarget(station, own, tracking, out _);
        var known = tracking.GetPosition();

        // Rounded once, as the reply carries them, so shot_valid judging the reply agrees with the verdict here at every limit.
        double range = Math.Round(FastMath.Distance(known, own.GlobalPosition()), 1);
        double angle = Math.Round(Vector3.Angle(known - own.GlobalPosition(), own.transform.forward), 2);
        double speed = Math.Round(own.speed, 1);
        double opportunity = Math.Round(Math.Max(judged.opportunity, 0f), 4);
        double? intercept = info.missile && target.rb != null && info.GetMaxSpeed() > 0f
            ? Math.Round(CombatAI.InterceptViability(target, own, station, limits.maxRange, (float)range, target.speed), 3) : null;
        var (valid, why) = AiRules.Shot(opportunity, intercept, range, limits.minRange, limits.maxRange, angle, limits.minAlignment, speed, limits.minOwnerSpeed);

        return Plugin.Ok(
            (ReplyFields.Station, own.weaponStations.IndexOf(station)),
            (ReplyFields.Weapon, info.weaponName),
            (ReplyFields.Target, name),
            (ReplyFields.Opportunity, opportunity),
            (ReplyFields.Threat, Math.Round(judged.threat, 4)),
            (ReplyFields.Intercept, intercept),
            (ReplyFields.RangeM, range),
            (ReplyFields.MinRangeM, limits.minRange),
            (ReplyFields.MaxRangeM, limits.maxRange),
            (ReplyFields.AngleDeg, angle),
            (ReplyFields.MaxAngleDeg, limits.minAlignment),
            (ReplyFields.SpeedMps, speed),
            (ReplyFields.MinSpeedMps, limits.minOwnerSpeed),
            (ReplyFields.Valid, valid),
            (ReplyFields.Why, why));
    }

    /// <summary><c>suggest</c>: what CombatAI.ChooseHQTarget picks for the player, from its HQ's tracks and its own stations and bravery.</summary>
    public static Dictionary<string, object?> Suggest(Dictionary<string, string> args)
    {
        if (!GameManager.GetLocalAircraft(out var own) || own.disabled)
        {
            return Plugin.Refuse("no player aircraft: wait for ready, or restart after an eject or a crash");
        }

        var choice = CombatAI.ChooseHQTarget(own, own.bravery, own.weaponStations);
        return Plugin.Ok(
            (ReplyFields.Target, choice.target != null ? choice.target.UniqueName ?? "" : ""),
            (ReplyFields.Station, choice.chosenWeaponStation != null ? own.weaponStations.IndexOf(choice.chosenWeaponStation) : -1),
            (ReplyFields.Weapon, choice.chosenWeaponStation?.WeaponInfo != null ? choice.chosenWeaponStation.WeaponInfo.weaponName : ""),
            (ReplyFields.Opportunity, Math.Round(choice.opportunity, 4)),
            (ReplyFields.OutOfAmmo, choice.outOfAmmo));
    }

    /// <summary>
    /// The truth block's AI list (<see cref="TruthFields"/>): the player's own pilot, keyed <see cref="TruthFields.Own"/>, then
    /// every aircraft the game's AI flies, nearest the player first, at most <see cref="Protocol.MaxContacts"/>, each with its
    /// position and, while the player's aircraft is alive, its range from it, as truth.units writes them. A target is a
    /// combat AI's own (AIPilotCombatModes.currentTarget): the game never sets Pilot.GetPrimaryTarget, which reads null in this
    /// build. A weapon is the station selected, which a combat AI sets with every assessment (AIPilotCombatModes.cs:404).
    /// </summary>
    public static void WriteAi(JsonTextWriter w)
    {
        bool hasOwn = GameManager.GetLocalAircraft(out var own);
        GlobalPosition? at = hasOwn && !own.disabled ? own.GlobalPosition() : null;
        w.WritePropertyName(T.Ai);
        w.WriteStartArray();
        if (hasOwn && !own.disabled && own.pilots.Length > 0 && own.pilots[0].currentState != null)
        {
            WriteIntent(w, own, T.Own, at);
        }

        foreach (var ac in UnitRegistry.allAircraft
                     .Where(a => a != null && a != own && !a.disabled && a.pilots.Length > 0 && a.pilots[0].currentState is not (null or PilotPlayerState))
                     .OrderBy(a => hasOwn ? FastMath.Distance(own.GlobalPosition(), a.GlobalPosition()) : 0f)
                     .Take(Protocol.MaxContacts))
        {
            WriteIntent(w, ac, ac.UniqueName ?? "", at);
        }

        w.WriteEndArray();
    }

    /// <summary>One aircraft's pilot in the truth block: its state, its combat AI's target and its selected weapon, where it is and its range from <paramref name="at"/>.</summary>
    static void WriteIntent(JsonTextWriter w, Aircraft ac, string name, GlobalPosition? at)
    {
        var pilot = ac.pilots[0];
        var station = ac.weaponManager != null ? ac.weaponManager.currentWeaponStation : null;
        var aimed = pilot.currentState is AIPilotCombatModes combat && currentTarget != null ? currentTarget(combat) : null;

        // A combat state names its mode only on a change, so no name means its first mode, FlyingToTarget
        // (AIPilotCombatModes.cs:9, 1048-1092; AIHeloCombatState.cs:9, 436-463).
        string shown = pilot.GetCurrentState();
        w.WriteStartObject();
        Observation.Field(w, SampleFields.Id, ac.persistentID.Id);
        Observation.Field(w, SampleFields.Name, name);
        Observation.Field(w, SampleFields.Type, ac.definition.jsonKey);
        Observation.Field(w, T.State, !string.IsNullOrEmpty(shown) ? shown
            : pilot.currentState is AIPilotCombatModes or AIHeloCombatState ? T.FlyingToTarget : pilot.currentState.GetType().Name);
        Observation.Field(w, T.Target, aimed != null ? ShownName(aimed) : "");
        Observation.Field(w, T.Weapon, station != null && station.WeaponInfo != null ? station.WeaponInfo.weaponName : "");
        var pos = ac.GlobalPosition();
        Observation.Vector(w, SampleFields.Pos, pos.x, pos.y, pos.z, 1);
        if (at is { } from)
        {
            Observation.Field(w, SampleFields.RangeM, Math.Round(FastMath.Distance(from, pos), 1));
        }

        if (pilot.currentState is AgenticPathState path)
        {
            Observation.Field(w, T.PointsReached, path.Reached);
        }
        else if (route.Owns(pilot))
        {
            Observation.Field(w, T.PointsReached, route.Reached);
        }

        w.WriteEndObject();
    }

    /// <summary>
    /// ai_launch, written only while truth is recorded (the caller's rule): every unit the game's AI fights with (an aircraft,
    /// vehicle or ship of a faction, never the player's) is subscribed to onRegisterMissile, which the game raises for the
    /// launching owner (Unit.cs:490, Missile.cs:795-799), once it appears. Each launch is told with its range to the target.
    /// </summary>
    public static void WatchLaunches(Trace trace)
    {
        GameManager.GetLocalAircraft(out var own);
        foreach (var unit in UnitRegistry.allUnits)
        {
            if ((unit is Aircraft or GroundVehicle or Ship) && unit != own && !unit.disabled && unit.NetworkHQ != null && launchers.Add(unit))
            {
                unit.onRegisterMissile += missile => AiLaunch(trace, unit, missile);
            }
        }
    }

    static void AiLaunch(Trace trace, Unit shooter, Missile missile)
    {
        // The player's aircraft registers before the game calls it the player's, so it can be subscribed; own_launch tells its launches.
        if (missile == null || (GameManager.GetLocalAircraft(out var own) && own == shooter))
        {
            return;
        }

        var fields = new List<(string Field, object Value)> { (E.Shooter, shooter.UniqueName ?? ""), (E.Type, missile.definition.jsonKey) };
        if (UnitRegistry.TryGetUnit(missile.targetID, out var target) && target != null)
        {
            double range = FastMath.Distance(shooter.GlobalPosition(), target.GlobalPosition());
            fields.Add((E.Target, ShownName(target)));
            fields.Add((E.RangeM, Math.Round(range, 1)));
            fields.Add((E.RangeNm, Math.Round(range / AiRules.MetresPerNm, 2)));
        }

        trace.Event(EventNames.AiLaunch, fields.ToArray());
    }

    /// <summary>
    /// A unit as the truth tier names it: its UniqueName, or for a unit the map places (a control tower, a helipad), whose
    /// UniqueName is the game's internal key (Unit.BUILTIN_UNIT_PREFIX), its display name and type.
    /// </summary>
    internal static string ShownName(Unit unit) => !string.IsNullOrEmpty(unit.UniqueName) && !unit.UniqueName.StartsWith(Unit.BUILTIN_UNIT_PREFIX, StringComparison.Ordinal)
        ? unit.UniqueName : $"{(string.IsNullOrEmpty(unit.unitName) ? unit.definition.jsonKey : unit.unitName)} ({unit.definition.jsonKey})";
}

/// <summary>
/// A scripted path for a game AI aircraft (decision 1): AutoAim through the points in order, each reached within
/// <see cref="AiRules.PointReachedM"/> measured level, then round the last one, at each point's speed or cruise throttle, until
/// <c>ai release</c> hands the aircraft to a fresh combat AI. A helicopter flies the helicopter autopilot's AutoAim instead,
/// as its combat AI does (AIHeloCombatState.cs:577), at its own speed, each point reached within
/// <see cref="AiRules.HelicopterPointReachedM"/>, and hovers at the last one. The pilot's 1, 2, 5 and 10 s decision ticks keep running
/// meanwhile, since they belong to the Pilot and start once in SetStartingAiState (Pilot.cs:270-273); this state subscribes
/// only the 5 s ejection check, so the AI picks no target and fights nothing until the combat state it goes back to
/// subscribes again.
/// </summary>
internal sealed class AgenticPathState : PilotBaseState
{
    // FuelChecker is protected inside PilotBaseState. Use the stock check on the active state.
    internal static bool HasEnoughFuel(object checker) => checker is FuelChecker fuel && fuel.HasEnoughFuel();

    readonly List<GlobalPosition> points;
    readonly List<double?> speeds;
    bool helicopter;
    RotorShaft? rotor;

    public AgenticPathState(List<GlobalPosition> points, List<double?> speeds)
    {
        this.points = points;
        this.speeds = speeds;
        stateDisplayName = TruthFields.PathState;
    }

    /// <summary>How many of the points the aircraft has reached, in order.</summary>
    public int Reached { get; private set; }

    /// <summary>
    /// The state before it may leave the countermeasure trigger on (its evasion turns it on and LeaveState doesn't turn it
    /// off, AIPilotCombatModes.cs:1149-1152, 253-263), which would empty the dispensers, and a landing approach the gear down;
    /// both are put right as the combat state's own EnterState does the gear (AIPilotCombatModes.cs:160-163).
    /// </summary>
    public override void EnterState(Pilot pilot)
    {
        Initialize(pilot);
        this.pilot = pilot;
        helicopter = aircraft.autopilot is AutopilotHelo;
        rotor = aircraft.GetControlsFilter() is HeloControlsFilter filter ? filter.GetRotorShaft() : null;
        if (aircraft.countermeasureTrigger)
        {
            aircraft.Countermeasures(false, aircraft.countermeasureManager.activeIndex);
        }

        if (aircraft.gearState == LandingGear.GearState.LockedExtended)
        {
            aircraft.SetGear(false);
        }

        pilot.On5sCheck += EjectionCheck;
    }

    /// <summary>
    /// The combat AI's ejection rule on its 5 s tick (AIPilotCombatModes.cs:1230-1249, a helicopter's AIHeloCombatState.cs:627-646,
    /// where a slow rotor takes the place of flying backwards): a crippled path aircraft bails out and is killed when a real AI
    /// would, instead of staying live until it hits the ground.
    /// </summary>
    void EjectionCheck()
    {
        bool lost = helicopter ? rotor != null && rotor.GetRPM() < rotor.GetMaxRPM() * 0.3f
            : Vector3.Dot(aircraft.cockpit.xform.forward, aircraft.rb.linearVelocity) < 0f;
        if (aircraft.cockpit.xform.position.y < Datum.LocalSeaY || (aircraft.speed < 1f && aircraft.radarAlt < (helicopter ? 5f : 1f))
            || (aircraft.radarAlt > 40f && (lost || aircraft.partDamageTracker.GetDetachedRatio() > 0.12f)))
        {
            aircraft.StartEjectionSequence();
        }
    }

    public override void UpdateState(Pilot pilot)
    {
    }

    public override void FixedUpdateState(Pilot pilot)
    {
        var at = aircraft.GlobalPosition();
        if (Reached < points.Count && AiRules.Reached(points[Reached].x - at.x, points[Reached].z - at.z, helicopter))
        {
            Reached++;
        }

        if (helicopter)
        {
            // Followed terrain, the collective holds altitudeHold above the ground here and the nose aims that high above the
            // ground ahead (AutopilotHelo.cs:151, 160), so the point's height above the ground here holds its height above sea.
            var point = points[Math.Min(Reached, points.Count - 1)];
            aircraft.autopilot.AutoAim(point, point.y - (at.y - aircraft.radarAlt), Vector3.zero, Vector3.zero, followTerrain: true);
            return;
        }

        // The game's landing approach speed control (AIPilotLandingState), applied to this point's requested speed.
        controlInputs.throttle = speeds[Math.Min(Reached, points.Count - 1)] is { } speed
            // Full throttle, not cruise, is the ceiling: a climbing leg capped at cruise fell 17% short of its speed.
            ? Mathf.Clamp(0.5f - (aircraft.speed - (float)speed) * 0.1f, 0f, 1f)
            : aircraft.definition.aircraftParameters.cruiseThrottle;
        aircraft.autopilot.AutoAim(points[Math.Min(Reached, points.Count - 1)], aimVelocity: true, ignoreCollisions: false, runwayAlign: false, 0.5f, 180f,
            followTerrain: false, 0f, Vector3.zero);
    }

    /// <summary>The ejection sequence and the pilot's death switch to a null state through here too, so the handler never outlives the state.</summary>
    public override void LeaveState() => pilot.On5sCheck -= EjectionCheck;
}
