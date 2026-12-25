using System;
using System.Collections.Generic;
using HarmonyLib;
using NoAgenticFramework.Shared;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// Fly (decision 1): holds the player aircraft at an altitude and heading through the game's own AutoAim, the controller
/// every AI pilot flies with. A prefix on <c>PilotPlayerState.FixedUpdateState</c> keeps the game's GLOC step and skips the
/// original; AutoAim runs <c>FilterInputs</c> itself, and the hold never leaves <c>PilotPlayerState</c>. A face hold flies a
/// helicopter through <c>AutopilotHelo.BoresightAim</c> instead, as the game's helicopter combat AI does.
/// <see cref="Handoff"/> hands the pilot to the game's own AI states.
/// </summary>
internal static class Fly
{
    const float AimAheadM = (float)FlightRules.HoldAimAheadM;

    internal static AccessTools.FieldRef<PilotPlayerState, GLOC>? gloc;
    static AccessTools.FieldRef<PilotPlayerState, float>? pilotStrength;
    internal static AccessTools.FieldRef<PilotPlayerState, float>? simulatedThrottle;
    static AccessTools.FieldRef<PilotBaseState, ControlInputs>? controlInputs;

    static Aircraft? target;
    static FlightPath? path;
    static int pointsReached;
    static float speedOffS;
    static Trace? trace;
    static Unit? gunTarget;
    static WeaponStation? gunStation;
    static Vector3 gunTargetVelPrev;
    static float gunIntegral;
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
        var held = path != null ? target : assisted;
        if (held is not null && (held == null || held.disabled || !GameManager.GetLocalAircraft(out var ac)
            || ac != held || ac.pilots.Length == 0 || ac.pilots[0] == null || ac.pilots[0].dead))
        {
            Release("lost the player aircraft");
        }
    }

    /// <summary>The first game member Fly needs that this build lacks, or empty. A missing member disables only <c>fly</c>.</summary>
    public static string Missing { get; private set; } = "";

    /// <summary>Flying a live aircraft: a crashed or abandoned one is the game's again, though the hold stays set until released.</summary>
    public static bool Engaged => target != null && !target.disabled;
    public static string Mode => Handoff.Mode ?? (!Engaged ? CommandArgs.ModeOff : path == null ? CommandArgs.ModeHold : path.Gun ? CommandArgs.ModeGun : CommandArgs.ModePath);

    /// <summary>The height held is above the ground, not above sea level.</summary>
    public static bool HoldsAgl => Helicopter || path is { Points: null };
    public static bool Turning => path?.Turn is -1 or 1;
    public static float AltMslM => altMslM;
    public static float HdgDeg
    {
        get
        {
            if (path == null || !path.Point) return hdgDeg;
            var here = target!.GlobalPosition();
            return (float)ObservationRules.CompassDeg(path.X - here.x, path.Z - here.z);
        }
    }
    public static bool HoldsAltitude => pitchDeg is null;

    /// <summary>A gun aim's degrees from the gun line to the lead point at its last physics step; NaN before its first.</summary>
    public static float AimErrDeg { get; private set; }

    /// <summary>A face hold: the nose on a unit or a ground point at a height above the ground, not an altitude and heading.</summary>
    public static bool Faces { get; private set; }

    /// <summary>Degrees between the nose and the line to what a face hold faces.</summary>
    public static float BoresightErrDeg(Aircraft ac) => Vector3.Angle(ac.transform.forward, FaceAim() - ac.GlobalPosition());

    public static void Patch(Harmony harmony, Trace runTrace)
    {
        trace = runTrace;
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
            // simulatedThrottle at deltaTime per frame (PilotPlayerState.cs).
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

    public static void EngagePath(Aircraft aircraft, FlightPath command)
    {
        Engage(aircraft, 0, command.Heading, command.Points == null ? command.Throttle : aircraft.GetInputs().throttle);
        AltAglM = command.AglM;
        path = command;
        pointsReached = 0;
        speedOffS = 0;
        if (command.Points is { } points) HeadFor(aircraft, points[0]);
    }

    /// <summary>Points <paramref name="station"/>, a fixed forward gun, at its lead on <paramref name="unit"/>; firing stays with <c>act fire=</c>.</summary>
    public static void EngageGun(Aircraft aircraft, FlightPath command, Unit unit, WeaponStation station)
    {
        EngagePath(aircraft, command);
        gunTarget = unit;
        gunStation = station;
        gunTargetVelPrev = unit.rb != null ? unit.rb.linearVelocity : Vector3.zero;
        gunIntegral = 0;
        AimErrDeg = float.NaN;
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
        path = null;
        gunTarget = null;
        gunStation = null;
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
            if (path is { Points: null })
            {
                if (path.Gun && (gunTarget == null || gunTarget.disabled || ac.weaponManager.currentWeaponStation != gunStation))
                {
                    Release(gunTarget == null || gunTarget.disabled ? "fly mode=gun lost its target" : "fly mode=gun's gun station was deselected");
                    return true;
                }
                if (path.Gun) FollowGun(ac, path, pilotStrength!(__instance));
                else FollowPath(ac, path, pilotStrength!(__instance));
                simulatedThrottle!(__instance) = StickFor(ac, path.Throttle);
                return false;
            }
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
                        // Hover adds altitudeHold to destination.y - current.y (Autopilot.cs).
                        if (ac.radarAlt >= 1f && !ac.IsAutoHoverEnabled() && ac.GetControlsFilter().HasAutoHover())
                            ac.GetControlsFilter().SetAutoHover(true);
                        hoverPoint.y = here.y - ac.radarAlt;
                        ac.autopilot.Hover(hoverPoint, AltAglM, direction);
                    }
                }

                collective = ac.GetInputs().throttle;
                return false;
            }

            if (path?.Points is { } points) FollowPoints(ac, points);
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

    /// <summary>
    /// Sets the hold's heading, altitude and throttle for the next point, and reports each one reached. Past the last, the
    /// heading and altitude stay and the throttle still holds its speed.
    /// </summary>
    static void FollowPoints(Aircraft ac, List<(double X, double Z, double AltM, double SpeedMps)> points)
    {
        var here = ac.GlobalPosition();
        var point = points[Math.Min(pointsReached, points.Count - 1)];
        if (pointsReached < points.Count)
        {
            float speedErr = ac.speed - (float)point.SpeedMps;
            if (Math.Abs(speedErr) > AiRules.SpeedBandMps) speedOffS += Time.fixedDeltaTime;
            if (AiRules.Reached(point.X - here.x, point.Z - here.z))
            {
                pointsReached++;
                trace!.Event(EventNames.FlyPoint, (EventFields.Point, pointsReached), (EventFields.SpeedMps, Math.Round(ac.speed, 1)), (EventFields.SpeedErrMps, Math.Round(speedErr, 1)),
                    (EventFields.SpeedOffS, Math.Round(speedOffS, 1)), (EventFields.AltErrM, Math.Round(here.y - point.AltM, 1)));
                speedOffS = 0;
                point = points[Math.Min(pointsReached, points.Count - 1)];
            }

            // Not past the last point: flown over, its bearing turns to the exact reciprocal, which AutoAim can answer with a pull over the top.
            HeadFor(ac, point);
        }

        throttle = AiRules.SpeedThrottle(ac.speed, (float)point.SpeedMps);
    }

    static void HeadFor(Aircraft ac, (double X, double Z, double AltM, double SpeedMps) point)
    {
        var here = ac.GlobalPosition();
        hdgDeg = (float)ObservationRules.CompassDeg(point.X - here.x, point.Z - here.z);
        altMslM = (float)point.AltM;
    }

    static void FollowPath(Aircraft ac, FlightPath command, float strength)
    {
        var t = ac.transform;
        var v = ac.rb.linearVelocity;
        float heading = (float)ObservationRules.CompassDeg(t.forward.x, t.forward.z);
        float floorG = FloorG(ac, command, out float clearance);
        float vertical = command.VerticalG(clearance, v.y, floorG);
        float cosPitch = Mathf.Sqrt(Mathf.Max(0, 1 - t.forward.y * t.forward.y));
        var (bank, load) = command.Demand(Mathf.DeltaAngle(heading, HdgDeg), t.up.y, vertical, cosPitch);
        Steer(ac, bank, load, 0, command.Throttle, strength);
    }

    /// <summary>The stick toward <paramref name="bank"/> and normal <paramref name="load"/>, through the game's input filter; none while the pilot blacks out.</summary>
    static void Steer(Aircraft ac, float bank, float load, float yaw, float throttle, float strength)
    {
        var t = ac.transform;
        float roll = (float)ObservationRules.RollDeg(t.right.y, t.up.y);
        float rollRate = -Vector3.Dot(ac.rb.angularVelocity, t.forward) * Mathf.Rad2Deg;
        float measured = Vector3.Dot(ac.accel + Vector3.up, t.up);
        var inputs = ac.GetInputs();
        inputs.pitch = strength < 0.2f || (t.up.y <= 0 && load == 0) ? 0
            : Mathf.Clamp((t.up.y - load + 0.4f * (measured - load)) / 9, -1, 1);
        inputs.roll = strength < 0.2f ? 0 : Mathf.Clamp((bank - roll - 0.15f * rollRate) / 40, -1, 1);
        inputs.yaw = strength < 0.2f ? 0 : yaw;
        inputs.throttle = throttle;
        ac.FilterInputs();
    }

    /// <summary>
    /// The vertical load that keeps the projected flight above <see cref="FlightPath.FloorM"/>: every half second out to
    /// four along the current turn, the static ground or sea level below. Above 1 only for a projected floor crossing, or
    /// <see cref="FlightPath.MaxG"/> below the floor. <paramref name="clearance"/> is the height over the ground at two seconds.
    /// </summary>
    static float FloorG(Aircraft ac, FlightPath command, out float clearance)
    {
        var t = ac.transform;
        var v = ac.rb.linearVelocity;
        var horizontal = new Vector3(v.x, 0, v.z);
        float turnRate = 9.81f * (v.z * ac.accel.x - v.x * ac.accel.z) / Mathf.Max(horizontal.sqrMagnitude, 2500);
        clearance = ac.radarAlt;
        float floorG = ac.radarAlt < command.FloorM ? command.MaxG : -0.5f;
        for (int i = 1; i <= 8; i++)
        {
            float seconds = i * 0.5f;
            float halfAngle = turnRate * seconds / 2;
            float chord = Mathf.Abs(halfAngle) < 0.001f ? seconds : seconds * Mathf.Sin(halfAngle) / halfAngle;
            var ahead = t.position + Quaternion.AngleAxis(halfAngle * Mathf.Rad2Deg, Vector3.up) * horizontal * chord;
            ahead.y = Datum.LocalSeaY + 10000;
            float ground = Physics.Raycast(ahead, Vector3.down, out var hit, 10000, PhysicsLayers.StaticsMask) ? hit.point.y : Datum.LocalSeaY;
            float height = t.position.y - ac.definition.spawnOffset.y - ground;
            if (i == 4) clearance = height;
            float gap = command.FloorM - height - v.y * seconds;
            floorG = Mathf.Max(floorG, 1 + 2 * gap / (9.81f * seconds * seconds));
        }
        return floorG;
    }

    /// <summary>The station's mean gun direction, and in <paramref name="muzzle"/> its mean gun position.</summary>
    static Vector3 GunLine(WeaponStation station, out Vector3 muzzle)
    {
        Vector3 axis = Vector3.zero;
        muzzle = Vector3.zero;
        foreach (var weapon in station.Weapons)
        {
            axis += weapon.transform.forward;
            muzzle += weapon.transform.position;
        }
        muzzle /= Mathf.Max(1, station.Weapons.Count);
        return axis.normalized;
    }

    /// <summary>
    /// Turns the gun line onto the game AI's own gun lead (AIPilotCombatModes): the lead time from the game's bullet drag
    /// model (TargetCalc.TargetLeadTime), then the target's velocity and acceleration over it, raised by the bullet's drop. A
    /// projected floor crossing takes priority with the path's wings level pull.
    /// </summary>
    static void FollowGun(Aircraft ac, FlightPath command, float strength)
    {
        var t = ac.transform;
        var station = gunStation!;
        var unit = gunTarget!;
        var info = station.WeaponInfo;
        var axis = GunLine(station, out var muzzle);
        var velocity = unit.rb != null ? unit.rb.linearVelocity : Vector3.zero;
        var accel = (velocity - gunTargetVelPrev) / Time.fixedDeltaTime;
        gunTargetVelPrev = velocity;
        float lead = TargetCalc.TargetLeadTime(unit, ac.gameObject, ac.rb, info.muzzleVelocity, info.dragCoef, 2);
        var aim = unit.transform.position + velocity * lead + 0.5f * lead * lead * (accel + Vector3.up * 9.81f);
        var line = (aim - muzzle).normalized;
        AimErrDeg = Vector3.Angle(axis, line);

        var gun = t.InverseTransformDirection(axis);
        var to = Quaternion.FromToRotation(gun, Vector3.forward) * t.InverseTransformDirection(line);
        float rollTo = Mathf.Atan2(to.x, to.y) * Mathf.Rad2Deg;
        float floorG = FloorG(ac, command, out _);
        float bank, load;
        if (floorG > 1)
        {
            float cosPitch = Mathf.Sqrt(Mathf.Max(0, 1 - t.forward.y * t.forward.y));
            (bank, load) = command.Demand(0, t.up.y, floorG, cosPitch);
            gunIntegral = 0;
        }
        else
        {
            (bank, float elev) = command.GunSteer((float)ObservationRules.RollDeg(t.right.y, t.up.y), AimErrDeg, rollTo);
            gunIntegral = FlightPath.GunIntegral(gunIntegral, AimErrDeg, elev, Time.fixedDeltaTime);
            load = command.GunLoad(t.up.y, ac.rb.linearVelocity.magnitude, elev, gunIntegral);
        }
        float side = AimErrDeg * Mathf.Sin(rollTo * Mathf.Deg2Rad);
        Steer(ac, bank, load, AimErrDeg > 5 ? 0 : Mathf.Clamp(side * Mathf.Deg2Rad * 2, -0.2f, 0.2f), command.Throttle, strength);
    }

    static float FlightPathDeg(Aircraft ac) => (float)ObservationRules.PitchDeg(ac.rb.linearVelocity.normalized.y);

    /// <summary>
    /// AutoAim steers the ground track onto the heading with pitch and roll, but its yaw error turns the nose onto that same
    /// heading (AutopilotPlane.cs), so in a crosswind the jet would fly wing low against the drift. During the hold's
    /// AutoAim the yaw error is the sideslip against the air instead, so the nose crabs into the wind with the wings level.
    /// Under negative g the roll error levels the wings (<see cref="FlightRules.HoldRollErrDeg"/>).
    /// </summary>
    static void ApplyInputsPrefix(ref Vector3 error)
    {
        if (!aiming)
        {
            return;
        }

        var cockpit = target!.cockpit.xform;
        error.y = TargetCalc.GetAngleOnAxis(cockpit.forward, target.rb.linearVelocity - target.GetWindVelocity(), cockpit.up);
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
    /// The simulated stick that the player's own mapping turns back into <paramref name="throttle"/>, so letting go doesn't
    /// snap it: PilotPlayerState.cs maps it through throttleUseNegative, then inverts it on a collective
    /// (takeoffDistance 0) when invertCollective is set.
    /// </summary>
    internal static float StickFor(Aircraft ac, float throttle)
    {
        float axis = ac.GetAircraftParameters().takeoffDistance == 0f && PlayerSettings.invertCollective ? 1f - throttle : throttle;
        return PlayerSettings.throttleUseNegative ? 2f * axis - 1f : axis;
    }
}
