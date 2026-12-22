using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NoAgenticFramework.Shared;
using NuclearOption.Networking.Authentication;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// With <c>--seed</c> (<see cref="Protocol.SeedFlag"/>): makes two runs of one seed repeat each other, changing no game value.
/// The game has one random stream (UnityEngine.Random; it constructs no System.Random outside a debug test), drawn in an order
/// that follows frame timing, so four things are pinned:
/// <list type="bullet">
/// <item>The clock: every frame advances exactly one physics step (Time.captureDeltaTime = Time.fixedDeltaTime, the time
/// scale held at 1 while a mission runs), so the game's Update and FixedUpdate code interleave the same way however fast the PC
/// renders. Sim speed comes from the frame cap instead (<see cref="SetSpeed"/>), so a speed switch changes only how fast the same
/// frames pass, and a PC that can't render the cap plays slower, never differently. Vsync is held off, in memory only, since it
/// overrides the cap. Game time stands still while a mission loads (<see cref="Loading"/>).</item>
/// <item>The stream: seeded in a prefix on MissionManager.StartMission (MissionManager.cs:356), before AddStartingUnits spawns
/// the mission's units, again at every mission start.</item>
/// <item>What would draw from the stream on wall-clock schedules: the <see cref="Cosmetic"/> methods (sound, particles, clouds,
/// HUD jitter, loading screen), whose call counts follow the camera, audio and UI, draw from a stream of their own; and the slow
/// updates registered before the mission started, whose first call offsets were drawn while loading took a wall-clock number of
/// frames (SlowUpdateExtensions.Runner.AddCall), get a phase from the seed instead. Only their phase moves.</item>
/// <item>What answers differently in each run without drawing: the <see cref="Unrepeatable"/> methods' calls.</item>
/// </list>
/// Left out: anything that reads a wall clock. A command lands on whatever frame the runner's message is read in, and the
/// framework's samples read the player's side's tracks on wall-clock frames, which stores a live track's position as where it
/// freezes (TrackingInfo.GetPosition); both split two runs from that point.
/// </summary>
internal static class SeededRun
{
    /// <summary>
    /// Methods whose every direct UnityEngine.Random call is cosmetic: the game reads none of those draws back. A nested type
    /// is named Outer+Inner. A method a later build drops is reported in the seed event, and its draws stay on the game stream.
    /// </summary>
    static readonly string[] Cosmetic =
    {
        "CloudLayer:Update", "Lightning:OnEnable", "Lightning:GenerateStrike", "Lightning:Update",
        "Gun+Heat:GunFired", "Gun:ShotSound", "AeroPart:Part_OnTensorBreak", "AeroPart:ApplyDamage",
        "Aircraft:ThrowSparks", "HUDUnitMarker:JammingDistortion", "UnitMapIcon:JammingDistortion", "CombatHUD:UpdateMarkers",
        "CameraTVState:GetTVCamPoint", "ParticleEffectManager:EmitParticles",
        "TrailEmitter:FixedUpdate", "SmokeEmitter:Emit", "VaporEmitter:Emit", "IRFlare:Emit", "SpecialFlare:Emit",
        "DamageParticles:Awake", "ConstantSpeedProp:SetCockpitSounds", "ConstantSpeedProp:PropAnimate",
        "DuctedFan:SetCockpitSounds", "PropFan:SetCockpitSounds", "RotorShaft:SetCockpitSounds", "RotorShaft:Awake",
        "Turbojet:SetCockpitSounds", "JetNozzle+Afterburner:SetCockpitSounds",
        "Aircraft:SetCockpitSounds", "TurbineEngine:OnEnable", "LandingGear:FixedUpdate", "GroundVehicle:Update",
        "MissileLauncher:Fire", "MountedMissile:PlayLaunchSound", "MountedUnit:PlayLaunchSound",
        "ExplosionAudio:Start", "RandomSound:Play", "TurbineFireSound:Start", "LoadoutSelector:LoadDefaults", "HintsTipsDisplay:PickRandom",
        "HintsTipsDisplay:Shuffle", "LoadingScreen:ShowLoadingScreen",
    };

    /// <summary>
    /// Methods with a call that <see cref="Repeatable"/> takes over. The capture check of a building waits in wall time. A
    /// fire hurts what Physics.OverlapSphereNonAlloc finds in the order it happens to return. The Steam check waits in wall
    /// time too, and UniTask moves its last waiting task into the place of one that ends, so it reorders the fires that burn
    /// on the same step.
    /// </summary>
    static readonly string[] Unrepeatable =
    {
        "Building:CheckForCapture", "FuelTank:FuelTankFire", "NetworkAuthenticatorNuclearOption:OnStartServer",
    };

    static int? seed;
    static float frameSpeed = 1f;
    static readonly Dictionary<MethodBase, int> cosmeticSites = new();
    static readonly SortedSet<string> missing = new();
    static Trace? trace;

    internal static bool Active => seed is not null;

    /// <summary>The sim speed the time command sets and the trace's time_scale events report: the time scale, times the frame cap's speed while seeded.</summary>
    internal static float Speed => !Active ? Time.timeScale : Loading ? frameSpeed : Time.timeScale * frameSpeed;

    /// <summary>
    /// Sets sim speed through the game's TimeScaleManager, or while seeded, the frame cap that gives that speed at one physics
    /// step a frame with the time scale at 1 (0 still pauses through the scale).
    /// </summary>
    internal static void SetSpeed(float speed)
    {
        if (!Active)
        {
            TimeScaleManager.Scale = speed;
            return;
        }

        if (speed > 0f)
        {
            frameSpeed = speed;
        }

        TimeScaleManager.Scale = speed > 0f ? 1f : 0f;
        Tick();
    }

    /// <summary>Pauses for a person's handoff with the frame cap back at 1x, so the game's own resume plays at 1x.</summary>
    internal static void HandOff()
    {
        frameSpeed = 1f;
        SetSpeed(0f);
    }

    /// <summary>
    /// Why a seeded run can't play at <paramref name="speed"/>, or null: the cap paces one physics step a frame at a whole
    /// frame rate, so a speed is a whole number of frames a second, one at the least.
    /// </summary>
    internal static string? SpeedError(float speed)
    {
        float frames = speed / Time.fixedDeltaTime;
        return Active && speed > 0f && (frames < 0.999f || Mathf.Abs(frames - Mathf.Round(frames)) > 0.001f)
            ? FormattableString.Invariant($"scale={speed} is refused under --seed: it paces one physics step a frame at a whole frame rate, so a speed is a whole multiple of {Time.fixedDeltaTime:0.######} (one frame a second)")
            : null;
    }

    /// <summary>Reads the seed from the launch arguments and installs the pins; the game quits through <paramref name="quit"/> when it can't be pinned.</summary>
    internal static void Install(string[] args, Harmony harmony, Trace runTrace, Action<string> quit)
    {
        int at = Array.IndexOf(args, Protocol.SeedFlag);
        if (at < 0)
        {
            return;
        }

        if (at + 1 >= args.Length || !int.TryParse(args[at + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int value))
        {
            quit($"{Protocol.SeedFlag} needs a whole number");
            return;
        }

        var startMission = AccessTools.DeclaredMethod(typeof(MissionManager), nameof(MissionManager.StartMission));
        if (startMission is null || SlowUpdates() is null || Plugin.PatchSite(harmony, "pinning the seed",
                () => harmony.Patch(startMission, prefix: new HarmonyMethod(typeof(SeededRun), nameof(StartMissionPrefix))), startMission) != "")
        {
            quit("this game build cannot pin --seed");
            return;
        }

        foreach (string name in Cosmetic.Concat(Unrepeatable))
        {
            var (what, transpiler) = Cosmetic.Contains(name) ? ("moving its draws to the cosmetic stream", nameof(CosmeticTranspiler)) : ("making its calls repeatable", nameof(RepeatableTranspiler));
            string[] parts = name.Split(':');
            var type = AccessTools.TypeByName(parts[0]);
            var methods = type is null ? new List<MethodInfo>() : AccessTools.GetDeclaredMethods(type).Where(m => m.Name == parts[1] && m.GetMethodBody() != null).Select(Body).ToList();
            if (methods.Count == 0 || Plugin.PatchSite(harmony, name + ": " + what,
                    () => methods.ForEach(m => harmony.Patch(m, transpiler: new HarmonyMethod(typeof(SeededRun), transpiler))), methods.ToArray()) != "")
            {
                missing.Add(name);
            }
        }

        seed = value;
        trace = runTrace;
        CosmeticRandom.Reset(value);
        Tick();
        Plugin.Log.LogInfo(FormattableString.Invariant($"Seed {value}: one physics step of {Time.fixedDeltaTime} s a frame, {cosmeticSites.Values.Sum()} cosmetic call sites on their own stream"));
    }

    /// <summary>
    /// Holds one physics step a frame, the frame cap at the sim speed and vsync off, each frame: the engine clears
    /// captureDeltaTime as its first frame starts, after the plugin loads, and the game sets the cap and vsync again on a
    /// state change or a settings apply.
    /// </summary>
    internal static void Tick()
    {
        if (!Active)
        {
            return;
        }

        int cap = Mathf.RoundToInt(frameSpeed / Time.fixedDeltaTime);
        if (Application.targetFrameRate != cap)
        {
            Application.targetFrameRate = cap;
        }

        if (QualitySettings.vSyncCount != 0)
        {
            QualitySettings.vSyncCount = 0;
        }

        if (Time.captureDeltaTime != Time.fixedDeltaTime)
        {
            Time.captureDeltaTime = Time.fixedDeltaTime;
        }

        if (Loading && Time.timeScale != 0f && LevelStartsAtZero)
        {
            TimeScaleManager.Scale = 0f;
            UnityEngine.Random.InitState(seed!.Value);
        }
    }

    /// <summary>
    /// From the host's start to the mission's. Loading takes a wall-clock number of frames, and the game's timers compare
    /// Time.timeSinceLevelLoad, a float, with sums of it, so a mission that started at another level time would round some of
    /// them a step apart. With game time stopped every mission starts at level time 0, and with the stream seeded what the
    /// map's own units draw as they load (a radar's first sweep, a building's first capture check) is the same too.
    /// </summary>
    static bool Loading => GameManager.gameState == GameState.SinglePlayer && !MissionManager.IsRunning;

    /// <summary>
    /// Whether a level loaded at this game time reads timeSinceLevelLoad 0. Unity counts time in whole ticks but takes the load
    /// time through seconds and back, which loses a tick at about one step in four (at most five in a row), and that tick
    /// rounds the game's timers a step apart as another start time would.
    /// </summary>
    static bool LevelStartsAtZero
    {
        get
        {
            var now = Time.timeAsRational;
            double rate = now.Ticks.Numerator;
            return (long)(now.Count * (1 / rate) * rate) == now.Count;
        }
    }

    static void StartMissionPrefix()
    {
        TimeScaleManager.Scale = 1f;
        try
        {
            UnityEngine.Random.InitState(seed!.Value);
            CosmeticRandom.Reset(seed.Value);
            int phased = Rephase(seed.Value);
            trace!.Event(EventNames.Seed, (EventFields.Seed, seed.Value), (EventFields.CosmeticSites, cosmeticSites.Values.Sum()), (EventFields.SlowUpdates, phased),
                (EventFields.Missing, string.Join(",", missing)));
        }
        catch (Exception e)
        {
            Plugin.Log.LogError("The seed was not pinned at mission start: " + e);
        }
    }

    /// <summary>The game's slow update runner and its private arrays (SlowUpdateExtensions.cs), or null when this build lacks one.</summary>
    static (FieldInfo Runner, FieldInfo Count, FieldInfo Calls, FieldInfo Next, FieldInfo Interval)? SlowUpdates()
    {
        var runner = AccessTools.DeclaredField(typeof(SlowUpdateExtensions), "runner");
        var type = runner?.FieldType;
        var call = AccessTools.Inner(typeof(SlowUpdateExtensions), "Call");
        var count = type is null ? null : AccessTools.DeclaredField(type, "count");
        var calls = type is null ? null : AccessTools.DeclaredField(type, "calls");
        var next = type is null ? null : AccessTools.DeclaredField(type, "nextInvokeTime");
        var interval = call is null ? null : AccessTools.DeclaredField(call, "Interval");
        return runner is null || count is null || calls is null || next is null || interval is null ? null : (runner, count, calls, next, interval);
    }

    /// <summary>
    /// Gives each slow update registered before the mission its next call at a point in [0, interval) after now, drawn from
    /// System.Random(seed) in registration order, which the scene's load fixes. Returns how many it moved.
    /// </summary>
    static int Rephase(int value)
    {
        var (runnerField, countField, callsField, nextField, intervalField) = SlowUpdates()!.Value;
        object? runner = runnerField.GetValue(null);
        if (runner is null)
        {
            return 0;
        }

        int count = (int)countField.GetValue(runner);
        var calls = (Array)callsField.GetValue(runner);
        var next = (float[])nextField.GetValue(runner);
        float now = Time.timeSinceLevelLoad;
        var phase = new System.Random(value);
        for (int i = 0; i < count; i++)
        {
            next[i] = now + (float)phase.NextDouble() * (float)intervalField.GetValue(calls.GetValue(i));
        }

        return count;
    }

    /// <summary>The method that holds <paramref name="method"/>'s own code: an async method's is its state machine's MoveNext.</summary>
    static MethodInfo Body(MethodInfo method) =>
        method.GetCustomAttribute<AsyncStateMachineAttribute>() is { } async ? AccessTools.DeclaredMethod(async.StateMachineType, "MoveNext") : method;

    static IEnumerable<CodeInstruction> RepeatableTranspiler(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var ins in instructions)
        {
            if (ins.operand is MethodInfo m && typeof(Repeatable).GetMethod(m.Name, (m.IsStatic ? Type.EmptyTypes : new[] { m.DeclaringType }).Concat(m.GetParameters().Select(p => p.ParameterType)).ToArray()) is { } standIn)
            {
                ins.opcode = OpCodes.Call;
                ins.operand = standIn;
            }

            yield return ins;
        }
    }

    /// <summary>Counts its sites per method, since Harmony runs it again on the same method whenever another mod patches it.</summary>
    static IEnumerable<CodeInstruction> CosmeticTranspiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        int sites = 0;
        foreach (var ins in instructions)
        {
            if (ins.opcode == OpCodes.Call && ins.operand is MethodInfo m && m.DeclaringType == typeof(UnityEngine.Random))
            {
                if (CosmeticRandom.StandIn(m) is { } standIn)
                {
                    ins.operand = standIn;
                    sites++;
                }
                else
                {
                    missing.Add($"{original.DeclaringType?.Name}:{original.Name} Random.{m.Name}");
                }
            }

            yield return ins;
        }

        cosmeticSites[original] = sites;
    }
}

/// <summary>
/// Stand-ins for calls that answer differently in each run, by the names and parameters of the originals, an instance
/// method's object first.
/// </summary>
public static class Repeatable
{
    static readonly IComparer<Collider> ByPlace = Comparer<Collider>.Create((a, b) =>
    {
        Vector3 p = a.bounds.center, q = b.bounds.center;
        int order = p.x.CompareTo(q.x);
        order = order != 0 ? order : p.y.CompareTo(q.y);
        order = order != 0 ? order : p.z.CompareTo(q.z);
        return order != 0 ? order : string.CompareOrdinal(a.name, b.name);
    });

    /// <summary>Not started: it drops players who lost Steam, whom an offline run has none of, and it starts before the level's clock.</summary>
    public static UniTaskVoid CheckSteamSessionDisconnectsLoop(NetworkAuthenticatorNuclearOption _, CancellationToken cancellation) => default;

    public static UniTask Delay(int milliseconds, bool ignoreTimeScale, PlayerLoopTiming timing, CancellationToken cancellation, bool cancelImmediately) =>
        UniTask.Delay(milliseconds, false, timing, cancellation, cancelImmediately);

    public static int OverlapSphereNonAlloc(Vector3 position, float radius, Collider[] results)
    {
        int count = Physics.OverlapSphereNonAlloc(position, radius, results);
        Array.Sort(results, 0, count, ByPlace);
        return count;
    }
}

/// <summary>
/// Stand-ins for the UnityEngine.Random members the cosmetic methods call: each swaps its own stream in, draws, and puts the
/// game's stream back untouched. Names and signatures match UnityEngine.Random's, so the transpiler maps a call by them.
/// </summary>
public static class CosmeticRandom
{
    static UnityEngine.Random.State state;

    internal static void Reset(int seed)
    {
        var game = UnityEngine.Random.state;
        UnityEngine.Random.InitState(unchecked(seed * 7919 + 104729));
        state = UnityEngine.Random.state;
        UnityEngine.Random.state = game;
    }

    internal static MethodInfo? StandIn(MethodInfo original)
    {
        var m = AccessTools.DeclaredMethod(typeof(CosmeticRandom), original.Name, original.GetParameters().Select(p => p.ParameterType).ToArray());
        return m is not null && m.ReturnType == original.ReturnType && m.IsPublic ? m : null;
    }

    static UnityEngine.Random.State Enter()
    {
        var game = UnityEngine.Random.state;
        UnityEngine.Random.state = state;
        return game;
    }

    static T Leave<T>(UnityEngine.Random.State game, T value)
    {
        state = UnityEngine.Random.state;
        UnityEngine.Random.state = game;
        return value;
    }

    public static float get_value() => Leave(Enter(), UnityEngine.Random.value);
    public static Vector3 get_insideUnitSphere() => Leave(Enter(), UnityEngine.Random.insideUnitSphere);
    public static Vector2 get_insideUnitCircle() => Leave(Enter(), UnityEngine.Random.insideUnitCircle);
    public static float Range(float min, float max) => Leave(Enter(), UnityEngine.Random.Range(min, max));
    public static int Range(int min, int max) => Leave(Enter(), UnityEngine.Random.Range(min, max));
}
