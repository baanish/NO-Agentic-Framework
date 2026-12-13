using System;
using HarmonyLib;
using NoAgenticFramework.Shared;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// Fly (decision 1): holds the player aircraft at an altitude and heading through the game's own AutoAim, the controller
/// every AI pilot flies with. A prefix on <c>PilotPlayerState.FixedUpdateState</c> keeps the game's GLOC step, aims 5 km
/// ahead on the target heading at the target altitude, and skips the original; AutoAim runs <c>FilterInputs</c> itself. The
/// hold never leaves <c>PilotPlayerState</c>. A face hold flies a helicopter through <c>AutopilotHelo.BoresightAim</c> instead, the
/// call the game's helicopter combat AI points its nose at a target with (AIHeloCombatState.cs:573). <see cref="Handoff"/> hands the pilot to the game's own AI states for
/// <c>fly mode=ai|takeoff|land|taxi</c>, and <see cref="Release"/> gives it back.
/// </summary>
internal static class Fly
{
    const float AimAheadM = (float)FlightRules.HoldAimAheadM;

    internal static AccessTools.FieldRef<PilotPlayerState, GLOC>? gloc;
    static AccessTools.FieldRef<PilotPlayerState, float>? pilotStrength;
    internal static AccessTools.FieldRef<PilotPlayerState, float>? simulatedThrottle;
    static AccessTools.FieldRef<PilotBaseState, ControlInputs>? controlInputs;

    static Aircraft? target;
    static float altMslM, hdgDeg, throttle;
    static float rampFrom, rampStart, rampS;
    static float? pitchDeg;
    static float aimClimbDeg;
    static bool aiming;
    static Unit? faceUnit;
    static GlobalPosition faceAt;
    static GlobalPosition hoverPoint;
    static float collective;
    static Aircraft? assisted;
    static bool autoHover, flightAssist;

    public static bool Helicopter => target != null && target.autopilot is AutopilotHelo;
    public static float AltAglM { get; private set; }

    internal static void TakeControls(Aircraft ac)
    {
        try
        {
            autoHover = ac.IsAutoHoverEnabled();
            flightAssist = ac.flightAssist;
            assisted = ac;
            if (autoHover) ac.GetControlsFilter().SetAutoHover(false);
            if (flightAssist) ac.SetFlightAssist(false);
        }
        catch
        {
            LetGo();
            throw;
        }
    }

    internal static void RestoreControls()
    {
        var ac = assisted;
        assisted = null;
        if (ac == null) return;
        if (ac.flightAssist != flightAssist) ac.SetFlightAssist(flightAssist);
        if (ac.IsAutoHoverEnabled() != autoHover) ac.GetControlsFilter().SetAutoHover(autoHover);
    }

    public static void CheckPilot()
    {
        if (assisted is not null && (assisted == null || assisted.disabled || !GameManager.GetLocalAircraft(out var ac)
            || ac != assisted || ac.pilots.Length == 0 || ac.pilots[0] == null || ac.pilots[0].dead))
        {
            Release("lost the player helicopter");
        }
    }

    /// <summary>The first game member Fly needs that this build lacks, or empty. A missing member disables only <c>fly</c>.</summary>
    public static string Missing { get; private set; } = "";

    /// <summary>Flying a live aircraft: a crashed or abandoned one is the game's again, though the hold stays set until released.</summary>
    public static bool Engaged => target != null && !target.disabled;
    public static float AltMslM => altMslM;
    public static float HdgDeg => hdgDeg;
    public static bool HoldsAltitude => pitchDeg is null;

    /// <summary>A face hold: the nose on a unit or a ground point at a height above the ground, not an altitude and heading.</summary>
    public static bool Faces { get; private set; }

    /// <summary>Degrees between the nose and the line to what a face hold faces.</summary>
    public static float BoresightErrDeg(Aircraft ac) => Vector3.Angle(ac.transform.forward, FaceAim() - ac.GlobalPosition());

    public static void Patch(Harmony harmony)
    {
        var fixedUpdate = AccessTools.DeclaredMethod(typeof(PilotPlayerState), "FixedUpdateState");
        var throttleControls = AccessTools.DeclaredMethod(typeof(PilotPlayerState), "PlayerThrottleAxis1Controls");
        var controller = AccessTools.Inner(typeof(Autopilot), "ForwardFlightController");
        var applyInputs = controller == null ? null : AccessTools.DeclaredMethod(controller, "ApplyInputs", new[] { typeof(ControlInputs), typeof(float), typeof(Vector3) });
        Missing = fixedUpdate == null ? "PilotPlayerState.FixedUpdateState"
            : throttleControls == null ? "PilotPlayerState.PlayerThrottleAxis1Controls"
            : applyInputs == null ? "Autopilot.ForwardFlightController.ApplyInputs"
            : MissingField(typeof(PilotPlayerState), "gloc") ?? MissingField(typeof(PilotPlayerState), "pilotStrength")
            ?? MissingField(typeof(PilotPlayerState), "simulatedThrottle") ?? MissingField(typeof(PilotBaseState), "controlInputs") ?? "";
        if (Missing.Length > 0)
        {
            Plugin.Log.LogWarning($"fly is disabled: {Missing} is missing in this game build.");
            return;
        }

        Missing = Plugin.PatchSite(harmony, "fly", () =>
        {
            gloc = AccessTools.FieldRefAccess<PilotPlayerState, GLOC>("gloc");
            pilotStrength = AccessTools.FieldRefAccess<PilotPlayerState, float>("pilotStrength");
            simulatedThrottle = AccessTools.FieldRefAccess<PilotPlayerState, float>("simulatedThrottle");
            controlInputs = AccessTools.FieldRefAccess<PilotBaseState, ControlInputs>("controlInputs");
            harmony.Patch(fixedUpdate, prefix: new HarmonyMethod(typeof(Fly), nameof(FixedUpdatePrefix)));

            // Last, so it pins the throttle after every other mod's postfix; a physical axis resting past 0.5 would otherwise drag
            // simulatedThrottle at deltaTime per frame (PilotPlayerState.cs:249-253).
            harmony.Patch(throttleControls, postfix: new HarmonyMethod(typeof(Fly), nameof(ThrottlePostfix)) { priority = Priority.Last });

            // First, so own.ap's sample records the yaw error the controller is given.
            harmony.Patch(applyInputs, prefix: new HarmonyMethod(typeof(Fly), nameof(ApplyInputsPrefix)) { priority = Priority.First });
        }, fixedUpdate, throttleControls, applyInputs);
    }

    public static void Engage(Aircraft aircraft, float alt, float hdg, float thr, float? pitch = null, float throttleRampS = 0)
    {
        target = aircraft;
        hdgDeg = hdg;
        pitchDeg = pitch;
        Faces = false;
        if (Helicopter)
        {
            TakeControls(aircraft);
            hoverPoint = aircraft.GlobalPosition();
            AltAglM = alt;
            collective = aircraft.GetInputs().throttle;
            return;
        }

        altMslM = alt;
        throttle = thr;
        rampFrom = aircraft.GetInputs().throttle;
        rampStart = Time.time;
        rampS = throttleRampS;
        aimClimbDeg = FlightPathDeg(aircraft);
    }

    /// <summary>Holds a helicopter's nose on <paramref name="unit"/>, or on <paramref name="point"/> when it is null, at <paramref name="aglM"/> above the ground.</summary>
    public static void EngageFacing(Aircraft aircraft, Unit? unit, GlobalPosition point, float aglM)
    {
        Engage(aircraft, aglM, 0, 0);
        faceUnit = unit;
        faceAt = point;
        Faces = true;
    }

    /// <summary>The faced unit's position while it lives, else the last one read, so a destroyed target leaves the nose where it was.</summary>
    static GlobalPosition FaceAim()
    {
        if (faceUnit != null && !faceUnit.disabled)
        {
            faceAt = faceUnit.GlobalPosition();
        }

        return faceAt;
    }

    /// <summary>Lets go of the hold alone.</summary>
    public static void LetGo()
    {
        if (target is null) return;
        if (Helicopter && target.pilots.Length > 0 && target.pilots[0] != null)
            simulatedThrottle!(target.pilots[0].playerState) = StickFor(target, target.GetInputs().throttle);
        target = null;
        faceUnit = null;
        Faces = false;
        RestoreControls();
    }

    /// <summary>Lets go of the hold, and gives the pilot back from a game AI state flying it; <paramref name="why"/> goes in the log.</summary>
    public static void Release(string why)
    {
        LetGo();
        Handoff.GiveBack(why);
    }

    internal static string? MissingField(Type type, string name) => AccessTools.DeclaredField(type, name) == null ? type.Name + "." + name : null;

    static bool FixedUpdatePrefix(PilotPlayerState __instance, Pilot pilot)
    {
        if (!Engaged || pilot.aircraft != target)
        {
            return true;
        }

        try
        {
            pilotStrength!(__instance) = gloc!(__instance).SimulateGLOC(pilot.gForce);
            var ac = pilot.aircraft;
            if (Helicopter)
            {
                if (Faces)
                {
                    ac.autopilot.BoresightAim(FaceAim(), AltAglM);
                }
                else
                {
                    var direction = Quaternion.Euler(-pitchDeg.GetValueOrDefault(), hdgDeg, 0f) * Vector3.forward;
                    var here = ac.GlobalPosition();
                    if (pitchDeg.HasValue)
                    {
                        // Keep the direction independent of drift, with a short range for compound helicopters.
                        ac.autopilot.BoresightAim(here + direction * 10f, AltAglM);
                    }
                    else
                    {
                        // Hover adds altitudeHold to destination.y - current.y (Autopilot.cs:260-282).
                        if (ac.radarAlt >= 1f && !ac.IsAutoHoverEnabled() && ac.GetControlsFilter().HasAutoHover())
                            ac.GetControlsFilter().SetAutoHover(true);
                        hoverPoint.y = here.y - ac.radarAlt;
                        ac.autopilot.Hover(hoverPoint, AltAglM, direction);
                    }
                }

                collective = ac.GetInputs().throttle;
                return false;
            }

            var ahead = Quaternion.Euler(0f, hdgDeg, 0f) * Vector3.forward;
            var aim = ac.GlobalPosition() + ahead * AimAheadM;
            aimClimbDeg = (float)FlightRules.HoldAimClimbDeg(pitchDeg, altMslM - ac.GlobalPosition().y, aimClimbDeg, FlightPathDeg(ac), Time.fixedDeltaTime);
            aim.y += Mathf.Tan(aimClimbDeg * Mathf.Deg2Rad) * AimAheadM;
            aiming = true;
            ac.autopilot.AutoAim(aim, aimVelocity: true, ignoreCollisions: false, runwayAlign: false, 0.95f, 135f, followTerrain: false, 0f, Vector3.zero);
            return false;
        }
        catch (Exception e)
        {
            LetGo();
            Plugin.Log.LogError("Fly released after an error: " + e);
            return true;
        }
        finally
        {
            aiming = false;
        }
    }

    static float FlightPathDeg(Aircraft ac) => (float)ObservationRules.PitchDeg(ac.rb.velocity.normalized.y);

    /// <summary>
    /// AutoAim steers the ground track onto the heading with pitch and roll, but its yaw error turns the nose onto that same
    /// heading (AutopilotPlane.cs:82). In a crosswind both can't hold, so the jet flew wing low: rudder holding a sideslip and
    /// a steady bank against the drift. During the hold's AutoAim the yaw error is the sideslip against the air instead, so the
    /// nose crabs into the wind with the wings level; in calm air the two agree. Under negative g the roll error levels the
    /// wings (<see cref="FlightRules.HoldRollErrDeg"/>).
    /// </summary>
    static void ApplyInputsPrefix(ref Vector3 error)
    {
        if (!aiming)
        {
            return;
        }

        var cockpit = target!.cockpit.xform;
        error.y = TargetCalc.GetAngleOnAxis(cockpit.forward, target.rb.velocity - target.GetWindVelocity(), cockpit.up);
        var t = target.transform;
        error.z = (float)FlightRules.HoldRollErrDeg(error.z, ObservationRules.RollDeg(t.right.y, t.up.y), Vector3.Dot(target.accel + Vector3.up, t.up));
    }

    static void ThrottlePostfix(PilotPlayerState __instance)
    {
        if (!Engaged || target!.pilots.Length == 0 || target.pilots[0] == null || target.pilots[0].playerState != __instance)
        {
            return;
        }

        // A helicopter's collective is the autopilot's, set each physics step; the player's throttle read between steps would replace it.
        float held = Helicopter ? collective : (float)FlightRules.RampedThrottle(rampFrom, throttle, Time.time - rampStart, rampS);
        controlInputs!(__instance).throttle = held;
        simulatedThrottle!(__instance) = StickFor(target!, held);
    }

    /// <summary>
    /// The simulated stick that the player's own mapping turns back into <paramref name="throttle"/>, so letting go doesn't snap it:
    /// PilotPlayerState.cs:271-279 maps it through throttleUseNegative, then inverts it on a collective (takeoffDistance 0, :41)
    /// when invertCollective is set.
    /// </summary>
    internal static float StickFor(Aircraft ac, float throttle)
    {
        float axis = ac.GetAircraftParameters().takeoffDistance == 0f && PlayerSettings.invertCollective ? 1f - throttle : throttle;
        return PlayerSettings.throttleUseNegative ? 2f * axis - 1f : axis;
    }
}
