using System;
using System.Collections.Generic;
using HarmonyLib;
using Newtonsoft.Json;
using NoAgenticFramework.Shared;
using UnityEngine;
using F = NoAgenticFramework.Shared.SampleFields;
using Rules = NoAgenticFramework.Shared.ObservationRules;
using static NoAgenticFramework.Observation;

namespace NoAgenticFramework;

/// <summary>
/// The flight part of a sample's <c>own</c> (decision 5): body rates, air angles, equivalent airspeed and load factor read at
/// sample time, and what the physics step did between samples, caught by patches on the player's aircraft alone: the control
/// chain around Aircraft.FilterInputs, the fly-by-wire's pitch rate target, and the fixed-wing autopilot's aim and errors. A
/// caught step older than <see cref="FreshS"/> sim seconds is left out, so a stage that stopped running never reads as current.
/// A patch site a game update breaks disables only its own group.
/// </summary>
internal static class FlightTelemetry
{
    const float FreshS = 0.25f;

    /// <summary>The aircraft the patches watch: the bound player aircraft, set by <see cref="Observation"/>.</summary>
    internal static Aircraft? Own;

    static readonly ControlInputs ctlIn = new(), ctlOut = new();
    static float ctlAt = float.NegativeInfinity, fbwAt = float.NegativeInfinity, apAt = float.NegativeInfinity, apErrAt = float.NegativeInfinity;
    static float targetPitchAngVel, limitFactor;
    static Vector3 apError, steer;
    static GlobalPosition aim;
    static AccessTools.FieldRef<AIPilotLandingState, Airbase.Runway.RunwayUsage>? landingRunway;
    static AccessTools.FieldRef<AIPilotShortLandingState, Airbase.Runway.RunwayUsage>? shortLandingRunway;

    static readonly List<IEngine> engines = new();

    public static void Patch(Harmony harmony)
    {
        var filter = AccessTools.DeclaredMethod(typeof(Aircraft), nameof(Aircraft.FilterInputs));
        if (filter != null)
        {
            Plugin.PatchSite(harmony, "own.ctl", () => harmony.Patch(filter, prefix: new HarmonyMethod(typeof(FlightTelemetry), nameof(FilterPrefix)),
                postfix: new HarmonyMethod(typeof(FlightTelemetry), nameof(FilterPostfix))), filter);
        }

        var fbw = AccessTools.DeclaredMethod(typeof(ControlsFilter.FlyByWire), nameof(ControlsFilter.FlyByWire.Filter));
        if (fbw != null)
        {
            Plugin.PatchSite(harmony, "own.fbw", () => harmony.Patch(fbw, postfix: new HarmonyMethod(typeof(FlightTelemetry), nameof(FlyByWirePostfix))), fbw);
        }

        // The protected ForwardFlightController's three-argument ApplyInputs: AutopilotPlane.AutoAim is its only caller (AutopilotPlane.cs:121).
        var controller = AccessTools.Inner(typeof(Autopilot), "ForwardFlightController");
        var apply = controller == null ? null : AccessTools.DeclaredMethod(controller, "ApplyInputs", new[] { typeof(ControlInputs), typeof(float), typeof(Vector3) });
        var autoAim = AccessTools.DeclaredMethod(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim),
            new[] { typeof(GlobalPosition), typeof(bool), typeof(bool), typeof(bool), typeof(float), typeof(float), typeof(bool), typeof(float), typeof(Vector3) });
        if (apply != null && autoAim != null)
        {
            Plugin.PatchSite(harmony, "own.ap", () =>
            {
                harmony.Patch(apply, prefix: new HarmonyMethod(typeof(FlightTelemetry), nameof(ApplyInputsPrefix)));
                harmony.Patch(autoAim, postfix: new HarmonyMethod(typeof(FlightTelemetry), nameof(AutoAimPostfix)));
            }, apply, autoAim);
        }

        try
        {
            landingRunway = AccessTools.FieldRefAccess<AIPilotLandingState, Airbase.Runway.RunwayUsage>("runwayUsage");
            shortLandingRunway = AccessTools.FieldRefAccess<AIPilotShortLandingState, Airbase.Runway.RunwayUsage>("runwayUsage");
        }
        catch (Exception e)
        {
            landingRunway = null;
            shortLandingRunway = null;
            Plugin.Log.LogWarning($"own.land is left out of the sample: a runwayUsage field it reads is missing or changed in this game build: {e.Message}");
        }

        foreach (var (missing, group) in new[] { (filter, "own.ctl"), (fbw, "own.fbw"), (apply, "own.ap"), (autoAim, "own.ap") })
        {
            if (missing == null)
            {
                Plugin.Log.LogWarning($"{group} is left out of the sample: a member it reads is missing in this game build.");
            }
        }
    }

    /// <summary>The flight fields, written inside <c>own</c> after its existing ones.</summary>
    public static void Write(JsonTextWriter w, Aircraft ac, Rigidbody? rb, Vector3 v)
    {
        var t = ac.transform;
        Field(w, F.LoadG, Math.Round(Vector3.Dot(ac.accel + Vector3.up, t.up), 2));
        if (rb != null)
        {
            var w0 = rb.transform.InverseTransformDirection(rb.angularVelocity);
            var (pitch, roll, yaw) = Rules.BodyRatesDps(w0.x, w0.y, w0.z);
            Field(w, F.PitchRateDps, Math.Round(pitch, 2));
            Field(w, F.RollRateDps, Math.Round(roll, 2));
            Field(w, F.YawRateDps, Math.Round(yaw, 2));
        }

        var air = v - ac.GetWindVelocity();
        var local = t.InverseTransformDirection(air);
        var (aoa, sideslip) = Rules.AirAnglesDeg(local.x, local.y, local.z);
        Field(w, F.AoaDeg, Math.Round(aoa, 2));
        Field(w, F.SideslipDeg, Math.Round(sideslip, 2));
        Field(w, F.EasMps, Math.Round(Rules.EasMps(air.magnitude, ac.airDensity), 2));
        var pilot = ac.pilots.Length > 0 && ac.pilots[0] != null ? ac.pilots[0].currentState : null;
        Field(w, F.Pilot, pilot is PilotPlayerState && Fly.Mode is CommandArgs.ModePath or CommandArgs.ModeGun
            ? Fly.Mode : Rules.PilotWord(pilot?.GetType().Name, Fly.Engaged));

        float now = Time.time;
        if (now - ctlAt < FreshS)
        {
            w.WritePropertyName(F.Ctl);
            w.WriteStartObject();
            Axes(w, F.In, ctlIn);
            Axes(w, F.Out, ctlOut);
            w.WriteEndObject();
        }

        if (now - fbwAt < FreshS)
        {
            w.WritePropertyName(F.Fbw);
            w.WriteStartObject();
            Field(w, F.TargetPitchRateDps, Math.Round(Rules.BodyRatesDps(targetPitchAngVel, 0, 0).PitchDps, 2));
            Field(w, F.LimitFactor, Math.Round(limitFactor, 3));
            w.WriteEndObject();
        }

        if (now - apAt < FreshS)
        {
            w.WritePropertyName(F.Ap);
            w.WriteStartObject();
            Field(w, F.AimAltMslM, Math.Round(aim.y, 1));
            Field(w, F.AimRangeM, Math.Round(FastMath.Distance(aim, ac.GlobalPosition()), 1));
            Field(w, F.SteerClimbDeg, Math.Round(Rules.PitchDeg(steer.normalized.y), 2));
            if (now - apErrAt < FreshS)
            {
                // AutoAim's pitch error is positive with the target below the flight path (an angle about the right axis, which
                // turns the nose down); yaw and roll already read as target minus current in the sample's signs.
                Field(w, F.PitchErrDeg, Math.Round(-apError.x, 2));
                Field(w, F.YawErrDeg, Math.Round(apError.y, 2));
                Field(w, F.RollErrDeg, Math.Round(apError.z, 2));
            }

            w.WriteEndObject();
        }

        Airbase.Runway.RunwayUsage? picked = pilot switch
        {
            AIPilotLandingState landing when landingRunway != null => landingRunway(landing),
            AIPilotShortLandingState shortLanding when shortLandingRunway != null => shortLandingRunway(shortLanding),
            _ => null,
        };
        if (picked is { Runway: not null } usage)
        {
            Vector3 fromTouchdown = ac.GlobalPosition() - usage.GetTouchdownPoint();
            var direction = usage.GetDirection();
            var (lateral, toTouchdown) = Rules.RunwayOffsetsM(fromTouchdown.x, fromTouchdown.z, direction.x, direction.z);
            w.WritePropertyName(F.Land);
            w.WriteStartObject();
            Field(w, F.LateralM, Math.Round(lateral, 1));
            Field(w, F.GlideslopeM, Math.Round(usage.GetGlideslopeError(ac, 0f), 1));
            Field(w, F.ToTouchdownM, Math.Round(toTouchdown, 1));
            w.WriteEndObject();
        }

        WriteEngines(w, ac);
    }

    /// <summary>engineStates holds the jets and turboshafts, engines the fans, props and rotors; a constant-speed prop is in both, listed once.</summary>
    static void WriteEngines(JsonTextWriter w, Aircraft ac)
    {
        engines.Clear();
        foreach (var list in new[] { ac.engineStates, ac.engines })
        {
            foreach (var engine in list)
            {
                if (engine as UnityEngine.Object != null && !engines.Contains(engine) && engines.Count < Protocol.MaxEngines)
                {
                    engines.Add(engine);
                }
            }
        }

        w.WritePropertyName(F.Engines);
        w.WriteStartArray();
        for (int i = 0; i < engines.Count; i++)
        {
            var engine = engines[i];
            w.WriteStartObject();
            Field(w, F.Name, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Field(w, F.Type, engine.GetType().Name);
            Field(w, F.Part, engine.transform.name);
            Field(w, F.ThrustN, Math.Round(engine.GetThrust(), 0));
            Field(w, F.MaxThrustN, Math.Round(engine.GetMaxThrust(), 0));
            Field(w, F.RpmFrac, Math.Round(engine.GetRPMRatio(), 3));

            // The throttle the engine reads: the aircraft's for a jet or a prop (Turbojet.cs:264, Turbofan.cs:376, PropFan.cs:275,
            // ConstantSpeedProp.cs:705), a turboshaft's own, which its transmission sets (Transmission.cs:55). A ducted fan or a
            // rotor takes power from a turboshaft instead, so it has none.
            float? throttle = engine switch
            {
                TurbineEngine turbine => turbine.throttle,
                Turbojet or Turbofan or PropFan or ConstantSpeedProp => ac.GetInputs().throttle,
                _ => null,
            };
            if (throttle is { } value)
            {
                Field(w, F.Throttle, Math.Round(value, 3));
            }

            w.WriteEndObject();
        }

        w.WriteEndArray();
    }

    static void Axes(JsonTextWriter w, string name, ControlInputs inputs)
    {
        w.WritePropertyName(name);
        w.WriteStartObject();
        Field(w, F.Pitch, Math.Round(inputs.pitch, 3));
        Field(w, F.Roll, Math.Round(inputs.roll, 3));
        Field(w, F.Yaw, Math.Round(inputs.yaw, 3));
        w.WriteEndObject();
    }

    static void Copy(ControlInputs from, ControlInputs to)
    {
        to.pitch = from.pitch;
        to.roll = from.roll;
        to.yaw = from.yaw;
    }

    static void FilterPrefix(Aircraft __instance)
    {
        if (__instance == Own)
        {
            Copy(__instance.GetInputs(), ctlIn);
        }
    }

    static void FilterPostfix(Aircraft __instance)
    {
        if (__instance == Own)
        {
            Copy(__instance.GetInputs(), ctlOut);
            ctlAt = Time.time;
        }
    }

    static void FlyByWirePostfix(Aircraft aircraft, float ___targetPitchAngVel, float ___limitFactorSmoothed)
    {
        if (aircraft == Own)
        {
            targetPitchAngVel = ___targetPitchAngVel;
            limitFactor = ___limitFactorSmoothed;
            fbwAt = Time.time;
        }
    }

    static void ApplyInputsPrefix(ControlInputs inputs, Vector3 error)
    {
        if (Own != null && inputs == Own.GetInputs())
        {
            apError = error;
            apErrAt = Time.time;
        }
    }

    static void AutoAimPostfix(AutopilotPlane __instance, GlobalPosition ___destination, Vector3 ___waypointDelta)
    {
        if (__instance.aircraft == Own)
        {
            aim = ___destination;
            steer = ___waypointDelta;
            apAt = Time.time;
        }
    }
}
