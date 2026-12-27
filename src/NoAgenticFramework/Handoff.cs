using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NoAgenticFramework.Shared;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// Decision 1, depth 3: the game's own AI flies the player's jet. <c>fly mode=ai|takeoff|land|taxi</c> hands the player's
/// pilot to a fresh game AI state, and every way out gives it back to its own PilotPlayerState. A completed landing stays
/// parked and braked until released. The guards, each with why it is needed:
/// <list type="bullet">
/// <item>The pilot is swapped by setting Pilot.currentState, never through PilotPlayerState's LeaveState and EnterState.
/// LeaveState nulls CombatHUD.aircraft, which only the local aircraft's own start sets again, so every HUD mod under test
/// would go blank; EnterState adds another GLOC component each time. The GLOC reset LeaveState starts with still runs.</item>
/// <item>The pilot's 1, 2, 5 and 10 s decision ticks are started once: the game starts them only in SetStartingAiState, for
/// an AI pilot, and without them the state flies but never picks a target, evades or advances.</item>
/// <item>Each hand-off builds a new state: a reused AIPilotCombatModes lost its missile-warning handler in LeaveState, and
/// only its constructor adds it. The pilot's AICombatState and AILandingState are filled too, since landing switches to
/// combat and combat to landing without a null check.</item>
/// <item>A prefix on Aircraft.StartEjectionSequence refuses every ejection of the player's jet while an AI state flies it, a
/// mod's or a mission's included, since combat, takeoff, landing and taxi each eject or disembark on their own. act eject
/// gives the pilot back first.</item>
/// <item>A prefix on Pilot.SwitchState puts every switch an AI state makes on its own through <see cref="SwitchPrefix"/>, so
/// no switch to no state or to the parked state outlives the hand-off.</item>
/// </list>
/// </summary>
internal static class Handoff
{
    static readonly (float Interval, string Method)[] Ticks = { (10f, "SlowCheck_10s"), (5f, "SlowCheck_5s"), (2f, "SlowCheck_2s"), (1f, "SlowCheck_1s") };

    /// <summary>
    /// The taxi's speed cap: over 12.9 m/s (25 kt) a taxi is unsafe, and the jet gains about 0.3 m/s more before its brakes
    /// bite, so the cap sits under that.
    /// </summary>
    const float TaxiMps = 12f;

    /// <summary>
    /// The taxi's cap through a turn, reached at a turn of <see cref="SharpTurnDeg"/> or a yaw rate of
    /// <see cref="SharpYawDegS"/> and ramping back to <see cref="TaxiMps"/> from <see cref="StraightDeg"/> and
    /// <see cref="StraightYawDegS"/>: a loaded jet can break its nose gear in a sharp turn taken at 10 to 12 m/s.
    /// </summary>
    const float TurnMps = 5f, StraightDeg = 15f, SharpTurnDeg = 45f, StraightYawDegS = 2f, SharpYawDegS = 6f;

    /// <summary>The braking a turn ahead is planned with, under the 2.2 m/s^2 full brakes give.</summary>
    const float TaxiBrakeMps2 = 1.5f;

    /// <summary>The player's pilot while a game AI state flies it, or null.</summary>
    static Pilot? pilot;
    static Aircraft? helicopter;
    static AccessTools.FieldRef<AIHeloLandingState, bool>? touchedDown;
    static readonly Dictionary<Queue<Aircraft>, int> landingQueues = new();

    static string? VerticalLandingRefusal(Aircraft ac, FactionHQ hq, out Airbase? nearest)
    {
        nearest = null;
        if (AccessTools.DeclaredField(typeof(AIHeloLandingState), "touchedDown")?.FieldType != typeof(bool))
            return "helicopter landing needs AIHeloLandingState.touchedDown";
        touchedDown ??= AccessTools.FieldRefAccess<AIHeloLandingState, bool>("touchedDown");
        var query = new RunwayQuery { RunwayType = RunwayQueryType.Vertical, MinSize = ac.maxRadius };
        nearest = hq.GetNearestAirbase(ac.transform.position, query);
        return nearest != null && nearest.TryRequestVerticalLanding(ac, query, out var point) && point.IsAvailable()
            ? null : "no available vertical landing point at the nearest suitable friendly airbase";
    }

    /// <summary>A completed landing holds the game's brakes until an explicit control command releases it.</summary>
    static Pilot? parked;

    static string mode = "";

    /// <summary>The hold a takeoff ends in.</summary>
    static (float Alt, float Hdg, float Throttle) hold;

    /// <summary>The pilot whose decision ticks the framework started; each pilot gets them once.</summary>
    static Pilot? ticking;
    static bool soloMenu;
    static CancellationTokenSource? decisionTicks;

    /// <summary>The airbase <c>fly mode=land target=</c> named, for the landing it flies; null lands at the nearest, as the game picks.</summary>
    static Airbase? landAt;

    /// <summary>The landing state's own airbase search is running for the player's landing to <see cref="landAt"/>.</summary>
    static bool searchingLandAt;

    /// <summary>Each guard says so once per hand-off: the combat AI asks to go home every second it has no target.</summary>
    static bool ejectTold, stayTold;

    static AccessTools.FieldRef<MissileWarning, float>? lastDetectionCheck;
    static Action<MissileWarning>? warningPass;
    static AccessTools.FieldRef<Hangar, GameObject>? spawnedObject;
    static AccessTools.FieldRef<Hangar, float>? clearDistance;
    static Func<Hangar, float, UniTask>? doorSequence;
    static AccessTools.FieldRef<AIPilotTaxiState, PathfindingAgent>? taxiPath;
    static AccessTools.FieldRef<PathfindingAgent, List<GlobalPosition>>? pathWaypoints;
    static AccessTools.FieldRef<PathfindingAgent, List<RoadPathfinding.Node>>? pathNodes;

    /// <summary>The first game member the hand-off needs that this build lacks, or empty; a missing one refuses ai, takeoff, land and taxi only.</summary>
    public static string Missing { get; private set; } = "";

    /// <summary>ai, takeoff, land or taxi while a game AI state flies the player's pilot; null while its own state does.</summary>
    public static string? Mode => pilot != null ? mode : null;
    internal static bool Parked => parked != null;

    public static void Patch(Harmony harmony, bool forSoloMenu = false)
    {
        soloMenu = forSoloMenu;
        var switchState = AccessTools.DeclaredMethod(typeof(Pilot), nameof(Pilot.SwitchState));
        var eject = AccessTools.DeclaredMethod(typeof(Aircraft), nameof(Aircraft.StartEjectionSequence));
        var evade = AccessTools.DeclaredMethod(typeof(AIPilotCombatModes), "ChooseEvadeMode");
        var warningUpdate = AccessTools.DeclaredMethod(typeof(MissileWarning), "Update");
        var doors = AccessTools.DeclaredMethod(typeof(Hangar), "DoorSequenceNormal");
        var tilt = AccessTools.DeclaredMethod(typeof(AIPilotTaxiState), "EjectCheck");
        var taxiUpdate = AccessTools.DeclaredMethod(typeof(AIPilotTaxiState), nameof(AIPilotTaxiState.FixedUpdateState));
        var landSearch = AccessTools.DeclaredMethod(typeof(AIPilotLandingState), "LandingState_SearchAirbase");
        var nearestAirbase = AccessTools.DeclaredMethod(typeof(FactionHQ), nameof(FactionHQ.GetNearestAirbase), new[] { typeof(Vector3), typeof(RunwayQuery) });
        Missing = Fly.Missing.Length > 0 ? Fly.Missing
            : switchState == null ? "Pilot.SwitchState" : eject == null ? "Aircraft.StartEjectionSequence"
            : evade == null ? "AIPilotCombatModes.ChooseEvadeMode" : warningUpdate == null ? "MissileWarning.Update"
            : AccessTools.DeclaredField(typeof(MissileWarning), "lastDetectionCheck") == null ? "MissileWarning.lastDetectionCheck"
            : doors == null ? "Hangar.DoorSequenceNormal" : tilt == null ? "AIPilotTaxiState.EjectCheck"
            : taxiUpdate == null ? "AIPilotTaxiState.FixedUpdateState"
            : landSearch == null ? "AIPilotLandingState.LandingState_SearchAirbase"
            : nearestAirbase == null ? "FactionHQ.GetNearestAirbase(Vector3, RunwayQuery)"
            : Fly.MissingField(typeof(Hangar), "spawnedObject") ?? Fly.MissingField(typeof(Hangar), "clearDistance")
            ?? Fly.MissingField(typeof(AIPilotTaxiState), "pathfinder") ?? Fly.MissingField(typeof(PathfindingAgent), "waypoints")
            ?? Fly.MissingField(typeof(PathfindingAgent), "nodes")
            ?? Fly.MissingField(typeof(PilotPlayerState), "hasUsedThrottle") ?? Fly.MissingField(typeof(PilotPlayerState), "OnFirstThrottleUse")
            ?? (Ticks.Select(t => t.Method).FirstOrDefault(m => AccessTools.DeclaredMethod(typeof(Pilot), m) == null) is { } tick ? "Pilot." + tick : "");
        if (Missing.Length > 0)
        {
            Plugin.Log.LogWarning($"fly mode=ai|takeoff|land|taxi is disabled: {Missing} is missing in this game build.");
            return;
        }

        Missing = Plugin.PatchSite(harmony, "fly mode=ai|takeoff|land|taxi", () =>
        {
            if (soloMenu)
            {
                Fly.gloc = AccessTools.FieldRefAccess<PilotPlayerState, GLOC>("gloc");
                Fly.simulatedThrottle = AccessTools.FieldRefAccess<PilotPlayerState, float>("simulatedThrottle");
            }
            usedThrottle = AccessTools.FieldRefAccess<PilotPlayerState, bool>("hasUsedThrottle");
            firstThrottleUse = AccessTools.FieldRefAccess<PilotPlayerState, Action<bool>?>("OnFirstThrottleUse");
            lastDetectionCheck = AccessTools.FieldRefAccess<MissileWarning, float>("lastDetectionCheck");
            warningPass = AccessTools.MethodDelegate<Action<MissileWarning>>(warningUpdate);
            spawnedObject = AccessTools.FieldRefAccess<Hangar, GameObject>("spawnedObject");
            clearDistance = AccessTools.FieldRefAccess<Hangar, float>("clearDistance");
            doorSequence = AccessTools.MethodDelegate<Func<Hangar, float, UniTask>>(doors);
            taxiPath = AccessTools.FieldRefAccess<AIPilotTaxiState, PathfindingAgent>("pathfinder");
            pathWaypoints = AccessTools.FieldRefAccess<PathfindingAgent, List<GlobalPosition>>("waypoints");
            pathNodes = AccessTools.FieldRefAccess<PathfindingAgent, List<RoadPathfinding.Node>>("nodes");
            harmony.Patch(switchState, prefix: new HarmonyMethod(typeof(Handoff), nameof(SwitchPrefix)));
            harmony.Patch(eject, prefix: new HarmonyMethod(typeof(Handoff), nameof(EjectPrefix)));
            harmony.Patch(tilt, prefix: new HarmonyMethod(typeof(Handoff), nameof(TiltPrefix)));
            harmony.Patch(taxiUpdate, postfix: new HarmonyMethod(typeof(Handoff), nameof(TaxiCapPostfix)));
            if (soloMenu) return;
            harmony.Patch(evade, prefix: new HarmonyMethod(typeof(Handoff), nameof(EvadePrefix)));
            harmony.Patch(landSearch, prefix: new HarmonyMethod(typeof(Handoff), nameof(LandSearchPrefix)), finalizer: new HarmonyMethod(typeof(Handoff), nameof(LandSearchFinalizer)));
            harmony.Patch(nearestAirbase, postfix: new HarmonyMethod(typeof(Handoff), nameof(NearestAirbasePostfix)));
        }, switchState, eject, evade, tilt, taxiUpdate, landSearch, nearestAirbase);

        if (soloMenu) return;
        var usage = AccessTools.DeclaredMethod(typeof(Airbase), nameof(Airbase.RpcRegisterUsage));
        var usageLocal = typeof(Airbase).GetMethods(AccessTools.all).FirstOrDefault(m => m.Name.StartsWith("UserCode_RpcRegisterUsage", StringComparison.Ordinal));
        Plugin.PatchSite(harmony, "the game's taxi AI on a client (Airbase.RpcRegisterUsage or its UserCode method)", () =>
        {
            registerUsageLocally = AccessTools.MethodDelegate<Action<Airbase, Aircraft, bool, byte?>>(usageLocal);
            harmony.Patch(usage, prefix: new HarmonyMethod(typeof(Handoff), nameof(RegisterUsagePrefix)));
        }, usage, usageLocal);

        var taxiNetwork = AccessTools.DeclaredMethod(typeof(Airbase), nameof(Airbase.GetTaxiNetwork));
        Plugin.PatchSite(harmony, "the game's taxi AI on a client (Airbase.GetTaxiNetwork)", () =>
            harmony.Patch(taxiNetwork, postfix: new HarmonyMethod(typeof(Handoff), nameof(TaxiNetworkPostfix))), taxiNetwork);
    }

    static readonly HashSet<Airbase> taxiNetworksBuilt = new();

    /// <summary>
    /// Only the server builds an airbase's taxi graph (Airbase.OnStartServer's RegenerateNetwork); a client holds its roads
    /// with no nodes, and the taxi AI's pathfinding throws on them. A client builds each airbase's graph the first time its
    /// network is asked for.
    /// </summary>
    static void TaxiNetworkPostfix(Airbase __instance, RoadPathfinding.RoadNetwork __result)
    {
        if (__result != null && !__instance.IsServer && taxiNetworksBuilt.Add(__instance))
        {
            __result.RegenerateNetwork();
        }
    }

    static Action<Airbase, Aircraft, bool, byte?>? registerUsageLocally;

    /// <summary>
    /// The game runs its taxi AI only on the server, which tells every client an aircraft uses an airbase through a client
    /// RPC (AIPilotTaxiState.SearchForAirbase). On a client that RPC throws and the taxi never starts, so a client applies
    /// the registration to its own copy of the airbase and sends nothing.
    /// </summary>
    static bool RegisterUsagePrefix(Airbase __instance, Aircraft aircraft, bool isUsing, byte? landingRunway)
    {
        if (__instance.IsServer)
        {
            return true;
        }

        registerUsageLocally!(__instance, aircraft, isUsing, landingRunway);
        return false;
    }

    /// <summary>
    /// <c>fly mode=ai|takeoff|land|taxi</c> for the player's live aircraft: refused where the game's AI state couldn't fly
    /// it. <paramref name="targetName"/> is ai's target, or the airbase land lands at (<see cref="LandTargetRefusal"/>);
    /// <paramref name="after"/> the hold a takeoff ends in.
    /// </summary>
    public static Dictionary<string, object?> Take(Aircraft ac, string newMode, string? targetName, (float Alt, float Hdg, float Throttle) after)
    {
        var p = ac.pilots[0];
        var hq = ac.NetworkHQ;
        if (Missing.Length > 0)
        {
            return Plugin.Refuse($"fly mode={newMode} is disabled: {Missing} is missing in this game build");
        }

        if (hq == null)
        {
            return Plugin.Refuse($"this {ac.definition.jsonKey} has no faction, so the game has no AI to fly it");
        }

        bool helo = ac.autopilot is AutopilotHelo;
        // The game's own test for an aircraft in the air (Pilot.cs).
        bool airborne = ac.radarAlt > ac.definition.spawnOffset.y + 1f;
        if (newMode is CommandArgs.ModeTakeoff or CommandArgs.ModeTaxi ? airborne : !airborne)
        {
            return Plugin.Refuse(airborne ? $"already in the air: fly mode={newMode} starts on {(helo || newMode == CommandArgs.ModeTaxi ? "the ground" : "a runway")}"
                : $"on the ground: fly mode={newMode} flies an aircraft in the air; fly mode=takeoff first");
        }

        Airbase? verticalBase = null;
        string? nowhere = helo ? (newMode == CommandArgs.ModeLand ? VerticalLandingRefusal(ac, hq, out verticalBase) : null)
            : newMode == CommandArgs.ModeTakeoff ? TakeoffRefusal(ac, hq) : newMode == CommandArgs.ModeTaxi ? TaxiRefusal(ac, hq) : null;
        if (nowhere != null) return Plugin.Refuse(nowhere);

        Unit? target = null;
        Airbase? airbase = null;
        if (targetName != null && (newMode == CommandArgs.ModeLand ? LandTargetRefusal(ac, hq, targetName, out airbase)
                : GameAi.Missing.Length > 0 ? $"target= is disabled: {GameAi.Missing} is missing in this game build"
                : GameAi.TargetRefusal(ac, targetName, "the player's side", out target)) is { } refused)
        {
            return Plugin.Refuse(refused);
        }

        GiveBack($"fly mode={newMode}");
        StartTicks(p);
        PilotBaseState state;
        if (helo)
        {
            Fly.LetGo();
            if (newMode == CommandArgs.ModeTakeoff)
            {
                state = p.AIHeloTakeoffState = new AIHeloTakeoffState();
            }
            else
            {
                state = p.AIHeloLandingState = new AIHeloLandingState();
            }
        }
        else
        {
            state = newMode switch
            {
                CommandArgs.ModeAi => p.AICombatState = new AIPilotCombatModes(ac),
                CommandArgs.ModeTakeoff => p.AITakeoffState = new AIPilotTakeoffState(),
                CommandArgs.ModeTaxi => p.AITaxiState = new AIPilotTaxiState(),
                _ => p.AILandingState = new AIPilotLandingState(),
            };
            p.AICombatState ??= new AIPilotCombatModes(ac);
            p.AILandingState ??= new AIPilotLandingState();
        }

        pilot = p;
        mode = newMode;
        landAt = airbase;
        hold = after;
        ejectTold = stayTold = false;
        try
        {
            if (helo)
            {
                helicopter = ac;
                Fly.TakeControls(ac);
                if (verticalBase != null)
                {
                    foreach (var point in verticalBase.verticalLandingPoints)
                    {
                        var queue = point.GetLandingQueue();
                        landingQueues[queue] = queue.Count(entry => ReferenceEquals(entry, ac));
                    }
                }
            }

            Fly.gloc!(p.playerState).ResetGLOC();
            p.currentState = state;
            state.EnterState(p);
        }
        catch
        {
            GiveBack("state entry failed");
            throw;
        }

        // A landing that finds no runway it can use switches to no state inside EnterState (AIPilotLandingState.cs),
        // which gives the pilot back; a hold it had flown is still set.
        if (pilot == null)
        {
            return Plugin.Refuse(helo ? "the helicopter pilot could not enter the requested state"
                : "no airbase of the player's side has a runway this aircraft can land on");
        }

        if (!helo) Fly.LetGo();
        if (state is AIPilotCombatModes combat)
        {
            // The combat AI fills the target list without drawing a marker selected, so no selection the HUD drew stays.
            Hud(ac)?.DeselectAll();
            GameAi.Assess(ac, combat, target);
        }
        else if (state is AIPilotTaxiState)
        {
            OpenHangar(ac, hq);
        }

        if (!ac.Ignition)
        {
            StartEngines(ac, p.playerState);
        }

        Plugin.Log.LogInfo($"the game's {state.GetType().Name} flies the player's pilot (fly mode={newMode}{(targetName != null ? " target=" + targetName : "")})");
        return Plugin.Ok();
    }

    static AccessTools.FieldRef<PilotPlayerState, bool>? usedThrottle;
    static AccessTools.FieldRef<PilotPlayerState, Action<bool>?>? firstThrottleUse;

    /// <summary>
    /// A player's aircraft spawned on the ground starts with its engines off, and the game's boot sequence (BootHandler)
    /// starts them on the player's first throttle input, which a game AI state never makes. The engines start as the Toggle
    /// Engine key starts them: ignition on, and the first throttle use told to the boot sequence, which plays on.
    /// </summary>
    static void StartEngines(Aircraft ac, PilotPlayerState player)
    {
        ac.CmdToggleIgnition();
        if (!usedThrottle!(player))
        {
            usedThrottle(player) = true;
            firstThrottleUse!(player)?.Invoke(true);
        }

        Plugin.Log.LogInfo($"the {ac.definition.jsonKey}'s engines were off; ignition on for the game's AI, as the Toggle Engine key does");
    }

    /// <summary>The runway query the landing state searches with (AIPilotLandingState.cs).</summary>
    static RunwayQuery LandingQuery(Aircraft ac)
    {
        var p = ac.GetAircraftParameters();
        return new RunwayQuery
        {
            RunwayType = RunwayQueryType.Landing,
            MinSize = p.verticalLanding ? ac.definition.length : p.takeoffDistance,
            LandingSpeed = p.verticalLanding ? 0f : Mathf.Sqrt(ac.GetMass() / ac.definition.aircraftInfo.maxWeight) * p.landingSpeed,
            TailHook = ac.weaponManager.HasTailHook(),
        };
    }

    /// <summary>
    /// The name <c>fly mode=land target=</c> takes for an airbase: a carrier's ship's UniqueName, or the mission's UniqueName for
    /// any other. A ship's airbase is registered as "&lt;UNIT_AIRBASE&gt;++" and the ship's name (Airbase.SetupAttachedAirbase).
    /// </summary>
    static string LandName(Airbase a) => a.TryGetAttachedUnit(out var ship) ? ship.UniqueName ?? "" : a.SavedAirbase?.UniqueName ?? "";

    /// <summary>
    /// The airbases <c>fly mode=land target=</c> can land <paramref name="ac"/> at, nearest first: its side's, each with a runway
    /// the landing state's query takes, by the name it takes and the name the map shows.
    /// </summary>
    internal static List<(string Name, string Label)> LandTargets(Aircraft ac)
    {
        var query = LandingQuery(ac);
        return FactionRegistry.airbaseLookup.Values
            .Where(a => a != null && a.CurrentHQ == ac.NetworkHQ && LandName(a).Length > 0 && a.RequestLanding(ac, query) != null)
            .OrderBy(a => Vector3.Distance(a.transform.position, ac.transform.position))
            .Select(a => (LandName(a), a.SavedAirbase?.DisplayName is { Length: > 0 } shown ? shown : LandName(a))).ToList();
    }

    /// <summary>
    /// Why <c>fly mode=land target=</c><paramref name="name"/> can't land, or null with <paramref name="airbase"/> the airbase it
    /// names: by <see cref="LandName"/>, else by the map's name, held by the player's side, with a runway the landing state's own query
    /// takes (Airbase.RequestLanding, Airbase.cs). An arrestor deck takes any aircraft with a tail hook, and one without
    /// only where the deck is long enough to stop it (Runway.IsSuitable, Airbase.cs).
    /// </summary>
    static string? LandTargetRefusal(Aircraft ac, FactionHQ hq, string name, out Airbase? airbase)
    {
        var airbases = FactionRegistry.airbaseLookup.Values.Where(a => a != null).ToList();
        airbase = airbases.FirstOrDefault(a => LandName(a) == name) ?? airbases.FirstOrDefault(a => a.SavedAirbase?.DisplayName == name);
        var query = LandingQuery(ac);
        var hooked = query;
        hooked.TailHook = true;
        var any = hooked;
        any.MinSize = any.LandingSpeed = 0f;
        return airbase == null ? $"target={name} is not an airbase or carrier of this mission (the player's side's: {string.Join(", ", LandTargets(ac).Select(t => t.Name))})"
            : airbase.CurrentHQ != hq ? $"target={name} is {(airbase.CurrentHQ == null ? "held by no faction" : airbase.CurrentHQ.faction.factionName + "'s")}; the game's landing AI lands only at its own side's airbases"
            : airbase.RequestLanding(ac, query) != null ? null
            : !query.TailHook && airbase.RequestLanding(ac, hooked) != null ? $"target={name} lands on arrestor wires, and this {ac.definition.jsonKey} has no tail hook; without one its deck is too short to stop it"
            : airbase.RequestLanding(ac, any) == null ? $"target={name} has no level landing runway"
            : $"target={name}'s landing runways are shorter than the {Mathf.RoundToInt(query.MinSize)} m this {ac.definition.jsonKey} needs";
    }

    /// <summary>
    /// <c>fly mode=land target=</c> lands at <see cref="landAt"/>. The landing state searches for its side's nearest usable
    /// airbase in EnterState and again every 10 s, so an airbase set after EnterState would be replaced. Inside the search
    /// the nearest airbase is the named one while the player's side holds it, and none once it doesn't, which ends the
    /// landing.
    /// </summary>
    static void LandSearchPrefix(AIPilotLandingState __instance) => searchingLandAt = landAt is not null && pilot != null && __instance == pilot.AILandingState;

    static void LandSearchFinalizer() => searchingLandAt = false;

    static void NearestAirbasePostfix(FactionHQ __instance, ref Airbase? __result)
    {
        if (searchingLandAt)
        {
            __result = landAt != null && landAt.CurrentHQ == __instance ? landAt : null;
        }
    }

    /// <summary>Why a takeoff can't start: it runs from the nearest airbase of the aircraft's side, on one of its runways (AIPilotTakeoffState.cs).</summary>
    static string? TakeoffRefusal(Aircraft ac, FactionHQ hq)
    {
        var airbase = hq.GetNearestAirbase(ac.pilots[0].transform.position);
        if (airbase == null || airbase.CurrentHQ != hq)
        {
            return "the nearest airbase isn't the player's side's, and the game's takeoff gives up on one that isn't";
        }

        var runway = airbase.GetTakeoffRunway(ac, 0f);
        return runway is not { } usage ? "the nearest airbase of the player's side has no takeoff runway"
            : !usage.Runway.AircraftOnRunway(ac) ? "not on a runway: fly mode=takeoff starts from one (the runway_start template parks the player on one)"
            : null;
    }

    /// <summary>
    /// Why the game's taxi would go nowhere: it runs at an airbase of the aircraft's side in range, before a takeoff to the end of
    /// the takeoff runway nearest it, and after one from a landing runway by an exit ahead, then to parking (AIPilotTaxiState.cs).
    /// </summary>
    static string? TaxiRefusal(Aircraft ac, FactionHQ hq) =>
        !hq.AnyNearAirbase(ac.transform.position, out var airbase) ? "no airbase of the player's side is in range: fly mode=taxi runs at one"
        : !ac.pilots[0].flightInfo.HasTakenOff ? (airbase.GetTakeoffRunway(ac, 0f) == null ? "the airbase has no takeoff runway to taxi to" : null)
        : airbase.AircraftIsOnRunway(ac, landingRunwaysOnly: true, out var runway) && runway.TryGetExitTaxiPoint(ac.transform, 0f, out _) ? null
        : "after a landing the game's taxi to parking leaves the runway by an exit ahead, and there is none ahead of this aircraft";

    /// <summary>
    /// A taxi from a hangar's spawn point opens that hangar as the game does for an aircraft it spawns there
    /// (Hangar.TrySpawnAircraft), and brakes for its first 8 s, as after a spawn, while the doors open. The door sequence is
    /// the server's: a client's aircraft came from the airbase's own spawn, which opened them already.
    /// </summary>
    static void OpenHangar(Aircraft ac, FactionHQ hq)
    {
        var d = ac.definition;
        var hangar = hq.AnyNearAirbase(ac.transform.position, out var airbase) ? airbase.hangars.FirstOrDefault(h => h != null
            && Vector3.Distance(h.GetSpawnTransform().position, ac.transform.position) < d.spawnOffset.magnitude + 1f) : null;
        if (hangar == null || !hangar.IsServer)
        {
            return;
        }

        spawnedObject!(hangar) = ac.gameObject;
        doorSequence!(hangar, Mathf.Max(d.length, d.width, d.height, clearDistance!(hangar))).Forget();
        ac.pilots[0].flightInfo.spawnTime = Time.timeSinceLevelLoad;
    }

    /// <summary>
    /// The pilot back in its own state from a game AI state: Fly's or the player's throttle takes up where the AI left it,
    /// and the countermeasure trigger the AI's evasion holds is let go. A completed landing instead parks with zero throttle
    /// and full brakes, keeping idle thrust from rolling it away. PilotPlayerState itself was never left, so its HUD and GLOC
    /// stand.
    /// </summary>
    public static void GiveBack(string why, bool park = false)
    {
        var p = pilot ?? parked;
        pilot = parked = null;
        landAt = null;
        if (decisionTicks != null)
        {
            decisionTicks.Cancel();
            decisionTicks.Dispose();
            decisionTicks = null;
            ticking = null;
        }
        try
        {
            if (p == null || p.aircraft == null) return;
            GameAi.Unpin(p.aircraft);
            var state = park ? (PilotBaseState)p.parkedState : p.playerState;
            if (p.currentState != state)
            {
                p.currentState?.LeaveState();
                p.currentState = state;
            }

            if (park)
            {
                p.parkedState.EnterState(p);
                parked = p;
            }
        }
        finally
        {
            if (helicopter is { } helo)
            {
                helicopter = null;
                foreach (var pair in landingQueues) FlightRules.LeaveLandingQueue(pair.Key, helo, pair.Value);
                landingQueues.Clear();
                Fly.RestoreControls();
            }
        }

        var ac = p.aircraft;

        float throttle = ac.GetInputs().throttle;
        Fly.simulatedThrottle!(p.playerState) = Fly.StickFor(ac, throttle);
        if (ac.countermeasureTrigger)
        {
            ac.Countermeasures(false, ac.countermeasureManager.activeIndex);
        }

        // The AI's last pick can land after this frame's Tick, on its slow ticks.
        ShowStation(ac, select: true);
        if (mode == CommandArgs.ModeAi)
        {
            Hud(ac)?.DeselectAll();
        }

        Plugin.Log.LogInfo($"the player's pilot is {(park ? "parked with brakes held" : "back in its own state")}: {why}");
    }

    /// <summary>
    /// A held input hands a parked landing back to the player's state: flight axes, throttle, gear and weapon keys are read
    /// only by that state, so any hold releases the park rather than guess which actions the parked state ignores.
    /// </summary>
    public static void ReleaseParked()
    {
        if (parked != null)
        {
            GiveBack("held input");
        }
    }

    /// <summary>
    /// Every frame of an active mission: the HUD follows the station the AI picks, and the hand-off ends with the aircraft
    /// destroyed, a landing once the aircraft is stopped on the ground, and a taxi once it is stopped in the parked state.
    /// Aircraft.speed is measured against the rigidbody below the jet, so a jet stopped on a moving carrier's deck reads
    /// stopped.
    /// </summary>
    public static void Tick()
    {
        if (pilot == null)
        {
            return;
        }

        var ac = pilot.aircraft;
        if (ac.disabled)
        {
            GiveBack("the aircraft was destroyed");
        }
        else if (helicopter != null)
        {
            // The takeoff can reach the threshold before Pilot.SwitchState runs.
            if (mode == CommandArgs.ModeTakeoff && ac.radarAlt > 20f) FinishVerticalTakeoff(ac);
            else if (mode == CommandArgs.ModeLand && pilot.currentState is AIHeloLandingState landing && touchedDown!(landing) && ac.speed < 0.5f)
                GiveBack("the helicopter stopped", park: true);
        }
        else if (ac.radarAlt < 1f && ac.speed < 0.5f && (mode == CommandArgs.ModeLand || pilot.currentState == pilot.parkedState))
        {
            GiveBack(mode == CommandArgs.ModeLand ? "the landing stopped" : "the taxi stopped", park: mode == CommandArgs.ModeLand);
        }
        else
        {
            ShowStation(ac, select: false);
        }
    }

    /// <summary>The HUD while it shows this live aircraft; null otherwise, as WeaponManager.OrganizeWeaponStations guards its own HUD calls (PilotPlayerState.LeaveState nulls it, PilotPlayerState.cs).</summary>
    static CombatHUD? Hud(Aircraft ac)
    {
        var hud = SceneSingleton<CombatHUD>.i;
        return !ac.disabled && hud != null && hud.aircraft == ac ? hud : null;
    }

    /// <summary>
    /// The HUD's weapon display on the station the aircraft has selected. The AI selects by writing
    /// weaponManager.currentWeaponStation (AIPilotCombatModes.cs; <see cref="GameAi"/>'s pin), and only
    /// CombatHUD.ShowWeaponStation rebinds the HUD's weapon UI and status panel. <paramref name="select"/>
    /// also sets the stations' active flags as Next Weapon does, which hands a turret station to the player, so only at the give-back.
    /// </summary>
    static void ShowStation(Aircraft ac, bool select)
    {
        var station = ac.weaponManager.currentWeaponStation;
        if (Hud(ac) is not { } hud || station == null)
        {
            return;
        }

        if (select)
        {
            ac.SetActiveStation(station.Number);
        }

        if (hud.GetWeaponStation() != station)
        {
            hud.ShowWeaponStation(station);
        }
    }

    /// <summary>The pilot's 1, 2, 5 and 10 s ticks, as SetStartingAiState starts them for an AI pilot (Pilot.cs); they end with the pilot.</summary>
    static void StartTicks(Pilot p)
    {
        if (ticking == p)
        {
            return;
        }

        ticking = p;
        if (soloMenu) decisionTicks = CancellationTokenSource.CreateLinkedTokenSource(p.destroyCancellationToken);
        foreach (var (interval, method) in Ticks)
        {
            p.StartSlowUpdateDelayed(interval, AccessTools.MethodDelegate<Action>(AccessTools.DeclaredMethod(typeof(Pilot), method), p),
                decisionTicks?.Token ?? default);
        }
    }

    // AIHeloTakeoffState.cs hands off above 20 m. Avoid creating a combat state:
    // AIHeloCombatState.cs leaves its aircraft event subscription attached.
    static void FinishVerticalTakeoff(Aircraft ac)
    {
        GiveBack("the helicopter cleared 20 m");
        Fly.Engage(ac, hold.Alt, hold.Hdg, 0);
    }

    /// <summary>
    /// A switch an AI state makes on its own while it flies the player's jet. A dead pilot is given back, then dies as a
    /// player does. In ai the turn home to land is refused, since landing is <c>fly mode=land</c>'s; a takeoff's hand-over to
    /// combat becomes the hold; a landing's hand-over to taxi, and a taxi's to takeoff or parked, become the game's parked
    /// state, which brakes until <see cref="Tick"/> sees the aircraft stopped; a landing's switch to combat becomes a fresh
    /// approach. Anything else gives the pilot back and drops the switch.
    /// </summary>
    static bool SwitchPrefix(Pilot __instance, ref PilotBaseState? state)
    {
        if (pilot == null || __instance != pilot)
        {
            return soloMenu || state is not AIPilotLandingState || !GameAi.Guiding(__instance);
        }

        string from = __instance.GetCurrentState(), to = state?.GetType().Name ?? "no state";
        if (helicopter != null)
        {
            // The combat state slot can be null. Never construct it just to catch this switch.
            if (__instance.dead)
            {
                GiveBack("the pilot died");
                return state == null;
            }

            if (mode == CommandArgs.ModeTakeoff && helicopter.radarAlt > 20f)
                FinishVerticalTakeoff(helicopter);
            else if (mode == CommandArgs.ModeLand && __instance.currentState is AIHeloLandingState landing && touchedDown!(landing))
                GiveBack("the helicopter touched down", park: true);
            else
                GiveBack($"the helicopter pilot switched to {to}");
            return false;
        }

        switch ((mode, state))
        {
            case (_, null) when __instance.dead:
                GiveBack("the pilot died");
                return true;
            case (CommandArgs.ModeAi, AIPilotLandingState or AIPilotCombatModes):
                if (!stayTold)
                {
                    stayTold = true;
                    Plugin.Log.LogWarning($"fly mode={mode}: kept the game's AI ({from}) flying the player's jet when it switched to {to}");
                }

                return false;
            case (CommandArgs.ModeTakeoff, AIPilotCombatModes):
                var ac = __instance.aircraft;
                GiveBack($"the takeoff reached {ac.radarAlt:0} m above the ground");
                if (ac.gearState == LandingGear.GearState.LockedExtended)
                {
                    ac.SetGear(deployed: false);
                }

                if (!soloMenu) Fly.Engage(ac, hold.Alt, hold.Hdg, hold.Throttle);
                return false;
            case (CommandArgs.ModeLand, AIPilotTaxiState):
            case (CommandArgs.ModeTaxi, AIPilotTakeoffState or PilotParkedState):
                // The parked state sets throttle and brake only, leaving the stick where the landing's steering left it,
                // which can ground-loop a jet parked at 40 m/s; centred, it brakes straight.
                state = __instance.parkedState;
                var stick = __instance.aircraft.GetInputs();
                stick.pitch = stick.roll = stick.yaw = 0f;
                return true;
            case (CommandArgs.ModeLand, AIPilotCombatModes):
                state = __instance.AILandingState = new AIPilotLandingState();
                return true;
            default:
                GiveBack($"the game's AI ({from}) switched to {to}");
                return false;
        }
    }

    /// <summary>
    /// Refuses every ejection of the player's jet while a game AI state flies it; act eject gives the pilot back first. The
    /// Warning names the caller, so a mod's or a mission's swallowed eject shows as theirs.
    /// </summary>
    static bool EjectPrefix(Aircraft __instance)
    {
        var p = pilot;
        if (p == null || __instance != p.aircraft)
        {
            return true;
        }

        if (!ejectTold)
        {
            ejectTold = true;
            // The frame after the patched method's own (Harmony's replacement carries its name) is whoever called it.
            var frames = new StackTrace().GetFrames() ?? new StackFrame[0];
            int at = Array.FindIndex(frames, f => f.GetMethod()?.Name.Contains(nameof(Aircraft.StartEjectionSequence)) == true);
            var caller = frames.ElementAtOrDefault(at >= 0 ? at + 1 : 1)?.GetMethod();
            if (mode == CommandArgs.ModeTaxi && caller?.DeclaringType == typeof(AIPilotTaxiState))
            {
                // The taxi's own end: stopped at parking (or stuck, or damaged), it disembarks the pilot (AIPilotTaxiState.cs).
                Plugin.Log.LogInfo($"fly mode=taxi: the game's taxi ({p.GetCurrentState()}) stopped and would disembark the pilot; the jet parks with the pilot in it");
                return false;
            }

            Plugin.Log.LogWarning($"fly mode={mode}: refused an ejection of the player's jet while the game's AI ({p.GetCurrentState()}) flies it,"
                + $" called from {(caller == null ? "an unknown method" : caller.DeclaringType?.Name + "." + caller.Name)}");
        }

        return false;
    }

    /// <summary>
    /// Skips the taxi's 5 s tilt check for the player's jet: it disembarks the pilot once the cockpit's right axis is 0.05
    /// off level, about 2.9 degrees of roll, and a jet can lean more than that on its gear in a turn. Damage and a stuck jet
    /// still stop the taxi.
    /// </summary>
    static bool TiltPrefix(AIPilotTaxiState __instance) => pilot == null || pilot.currentState != __instance;

    /// <summary>
    /// Holds the game's taxi of the player's jet to <see cref="TaxiMps"/>, lower in turns (<see cref="TaxiTurnMps"/>). Its
    /// speed target is a local of FixedUpdateState, up to 30 m/s on a long straight; after the state sets the inputs, the
    /// throttle and brake are those its own law gives the capped target, and only ever lower the throttle or raise the brake,
    /// so its slower targets and stops stand.
    /// </summary>
    static void TaxiCapPostfix(AIPilotTaxiState __instance)
    {
        if (pilot == null || pilot.currentState != __instance || pilot.aircraft.rb == null)
        {
            return;
        }

        var ac = pilot.aircraft;
        var cap = TaxiTurnMps(__instance, ac);
        var inputs = ac.GetInputs();
        inputs.throttle = Mathf.Min(inputs.throttle, Mathf.Clamp(0.5f + (cap - ac.speed) * 0.3f, 0.01f, 0.5f));
        if (ac.speed > cap)
        {
            inputs.brake = Mathf.Max(inputs.brake, 1f);
        }
    }

    /// <summary>
    /// The taxi's cap for the turn the jet is in or nears, <see cref="TurnMps"/> to <see cref="TaxiMps"/>. Ahead: the taxi
    /// AI's path, walked in legs of at least 10 m, each leg's angle off the jet's heading giving the speed the jet must be
    /// down to 20 m before it starts, the most the AI's steer point leads a waypoint by. In it: the jet's yaw rate, since the
    /// legs ahead line up with the heading before the turn ends. The path is read, never stepped: GetSteerpoint drops
    /// waypoints as it goes. At an airbase with no taxi network there is no path, and only the yaw rate slows it.
    /// </summary>
    static float TaxiTurnMps(AIPilotTaxiState taxi, Aircraft ac)
    {
        var yawDegS = Mathf.Abs(ac.rb.angularVelocity.y) * Mathf.Rad2Deg;
        var cap = Mathf.Lerp(TaxiMps, TurnMps, Mathf.InverseLerp(StraightYawDegS, SharpYawDegS, yawDegS));
        var forward = Vector3.ProjectOnPlane(ac.transform.forward, Vector3.up);
        var from = ac.GlobalPosition();
        var along = 0f;
        var path = taxiPath!(taxi);
        foreach (var point in pathWaypoints!(path).Concat(pathNodes!(path).Select(n => n.position)))
        {
            var leg = Vector3.ProjectOnPlane(point - from, Vector3.up);
            if (leg.magnitude < 10f)
            {
                continue;
            }

            var legMps = Mathf.Lerp(TaxiMps, TurnMps, Mathf.InverseLerp(StraightDeg, SharpTurnDeg, Vector3.Angle(forward, leg)));
            cap = Mathf.Min(cap, Mathf.Sqrt(legMps * legMps + 2f * TaxiBrakeMps2 * Mathf.Max(along - 20f, 0f)));
            along += leg.magnitude;
            from = point;
            if (TurnMps * TurnMps + 2f * TaxiBrakeMps2 * (along - 20f) >= cap * cap)
            {
                // No turn farther on could lower the cap.
                break;
            }
        }

        return cap;
    }

    /// <summary>
    /// The combat AI keeps the player's own MissileWarning.knownMissiles as its alert list, and its 1 s ChooseEvadeMode drops
    /// a missile no longer aimed at the jet without a word, while MissileWarning raises offMissileWarning only from its own
    /// pass: a missile ending between the two would never get its warning_off. So MissileWarning's pass runs first, and only
    /// when it holds a missile the AI would drop, which keeps warning_on on the game's own rhythm.
    /// </summary>
    static void EvadePrefix(AIPilotCombatModes __instance)
    {
        var p = pilot;
        if (p == null || p.currentState != __instance)
        {
            return;
        }

        var ac = p.aircraft;
        var warning = ac.GetMissileWarningSystem();
        if (warning != null && warning.knownMissiles.Exists(m => m == null || m.targetID != ac.persistentID))
        {
            lastDetectionCheck!(warning) = -1f;
            warningPass!(warning);
        }
    }
}
