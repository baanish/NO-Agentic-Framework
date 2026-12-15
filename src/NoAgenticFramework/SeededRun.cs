using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using NoAgenticFramework.Shared;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// With <c>--seed</c> (<see cref="Protocol.SeedFlag"/>): makes two runs of one seed repeat each other, changing no game value.
/// The game has one random stream (UnityEngine.Random; it constructs no System.Random outside a debug test), drawn in an order
/// that follows frame timing, so three things are pinned:
/// <list type="bullet">
/// <item>The clock: from launch every frame advances exactly one physics step (Time.captureDeltaTime = Time.fixedDeltaTime, the
/// time scale held at 1), so the game's Update and FixedUpdate code interleave the same way however fast the PC renders. Sim
/// speed comes from the frame cap instead (<see cref="SetSpeed"/>), so a speed switch changes only how fast the same frames
/// pass, and a PC that can't render the cap plays slower, never differently. Vsync is held off, in memory only, since it
/// overrides the cap.</item>
/// <item>The stream: seeded in a prefix on MissionManager.StartMission (MissionManager.cs:356), before AddStartingUnits spawns
/// the mission's units, again at every mission start.</item>
/// <item>What would draw from the stream on wall-clock schedules: the <see cref="Cosmetic"/> methods (sound, particles, clouds,
/// HUD jitter, loading screen), whose call counts follow the camera, audio and UI, draw from a stream of their own; and the slow
/// updates registered before the mission started, whose first call offsets were drawn while loading took a wall-clock number of
/// frames (SlowUpdateExtensions.Runner.AddCall), get a phase from the seed instead. Only their phase moves.</item>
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
        "Gun:Awake", "Gun+Heat:GunFired", "Gun:ShotSound", "AeroPart:Part_OnTensorBreak", "AeroPart:ApplyDamage",
        "Aircraft:ThrowSparks", "HUDUnitMarker:JammingDistortion", "UnitMapIcon:JammingDistortion", "CombatHUD:UpdateMarkers",
        "CameraTVState:GetTVCamPoint", "ParticleEffectManager:EmitParticles", "ParticleEffectManager+PrefabEffect:Play",
        "TrailEmitter:FixedUpdate", "SmokeEmitter:Emit", "VaporEmitter:Emit", "IRFlare:Emit", "SpecialFlare:Emit",
        "DamageParticles:Awake", "ConstantSpeedProp:SetInteriorSounds", "ConstantSpeedProp:PropAnimate",
        "DuctedFan:SetInteriorSounds", "PropFan:SetInteriorSounds", "RotorShaft:SetInteriorSounds", "RotorShaft:Awake",
        "JetNozzle:Awake", "TurbineEngine:OnEnable", "LandingGear:FixedUpdate", "GroundVehicle:Update",
        "MissileLauncher:Fire", "MountedMissile:PlayLaunchSound", "MountedCargo:PlayLaunchSound", "ExplosionAudio:Start",
        "RandomSound:Start", "TurbineFireSound:Start", "LoadoutSelector:LoadDefaults", "HintsTipsDisplay:PickRandom",
        "HintsTipsDisplay:Shuffle", "LoadingScreen:ShowLoadingScreen",
    };

    static int? seed;
    static float frameSpeed = 1f;
    static readonly Dictionary<MethodBase, int> cosmeticSites = new();
    static readonly SortedSet<string> missing = new();
    static Trace? trace;

    internal static bool Active => seed is not null;

    /// <summary>The sim speed the time command sets and the trace's time_scale events report: the time scale, times the frame cap's speed while seeded.</summary>
    internal static float Speed => Time.timeScale * (Active ? frameSpeed : 1f);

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

        var transpiler = new HarmonyMethod(typeof(SeededRun), nameof(CosmeticTranspiler));
        foreach (string name in Cosmetic)
        {
            string[] parts = name.Split(':');
            var type = AccessTools.TypeByName(parts[0]);
            var methods = type is null ? new List<MethodInfo>() : AccessTools.GetDeclaredMethods(type).Where(m => m.Name == parts[1] && m.GetMethodBody() != null).ToList();
            if (methods.Count == 0 || Plugin.PatchSite(harmony, "moving " + name + "'s draws to the cosmetic stream",
                    () => methods.ForEach(m => harmony.Patch(m, transpiler: transpiler)), methods.ToArray()) != "")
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
    }

    static void StartMissionPrefix()
    {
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
    public static Vector3 get_onUnitSphere() => Leave(Enter(), UnityEngine.Random.onUnitSphere);
    public static Quaternion get_rotation() => Leave(Enter(), UnityEngine.Random.rotation);
    public static float Range(float min, float max) => Leave(Enter(), UnityEngine.Random.Range(min, max));
    public static int Range(int min, int max) => Leave(Enter(), UnityEngine.Random.Range(min, max));
}
