using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json;
using NoAgenticFramework.Shared;
using NuclearOption.UI;
using UnityEngine;
using A = NoAgenticFramework.Shared.CommandArgs;
using Rules = NoAgenticFramework.Shared.ObservationRules;

namespace NoAgenticFramework;

/// <summary>
/// <c>camera</c>, through the game's own camera states (CameraStateManager), never a camera moved behind their back. An orbit
/// follows the unit as a click on its map icon does (UnitMapIcon.cs:259), then takes the Camera Control panel's controlled
/// camera with its pivot level (CameraControlledState.cs:175-180) and the camera distance_m behind the pivot, looking along
/// it, so the camera sits hdg_deg clockwise from the unit's nose and pitch_deg above it, eased there by View Smoothing. attached
/// takes the same controlled camera with the pivot on the unit's own up (EnterState's VectorUp.Unit), so the pivot is the
/// unit's frame, and <see cref="AttachedCamera"/> sets the pose in that frame every frame after the game's camera has eased it,
/// with no smoothing: an orbit holds a level world heading, so following a manoeuvre means re-issuing it, and each re-issue
/// re-enters the state and swings back through the smoothing. free is SetCameraPosition, and game what a spawn sets
/// (Aircraft.SetupLocalPlayerAndUI). cockpit is game with the pilot's head turned: <see cref="AttachedCamera"/> holds the
/// cockpit state's own look angles, panView and tiltView, that the mouse and the Pan and Tilt View axes move.
/// </summary>
internal static class ScreenshotCamera
{
    /// <summary>The unit an attached camera holds on, with its pivot angles and distance; null when no attached camera holds.</summary>
    static Unit? attached;

    static Vector3 attachedPivot;
    static float attachedDistanceM;

    public static bool Attached => attached != null;

    /// <summary>The aircraft a cockpit look holds in, with the game's pan and tilt (tilt positive looks down); null when none holds.</summary>
    static Unit? cockpit;

    static float cockpitPanDeg, cockpitTiltDeg;

    /// <summary>The game member the cockpit look needs that this build lacks, or empty; a missing one refuses mode=cockpit only.</summary>
    public static readonly string CockpitMissing = Fly.MissingField(typeof(CameraCockpitState), "panView") ?? Fly.MissingField(typeof(CameraCockpitState), "tiltView") ?? "";

    static readonly AccessTools.FieldRef<CameraCockpitState, float>? panView = CockpitMissing.Length == 0 ? AccessTools.FieldRefAccess<CameraCockpitState, float>("panView") : null;
    static readonly AccessTools.FieldRef<CameraCockpitState, float>? tiltView = CockpitMissing.Length == 0 ? AccessTools.FieldRefAccess<CameraCockpitState, float>("tiltView") : null;

    /// <summary>The game member the observer's spectate needs that this build lacks, or empty; a missing one leaves the faction screen over the frame.</summary>
    static readonly string SpectateMissing = Fly.MissingField(typeof(LeaderboardMenu), "currentMode") ?? "";

    static readonly AccessTools.FieldRef<LeaderboardMenu, MenuMode>? menuMode = SpectateMissing.Length == 0 ? AccessTools.FieldRefAccess<LeaderboardMenu, MenuMode>("currentMode") : null;

    public static Dictionary<string, object?> Command(Dictionary<string, string> args)
    {
        if (CameraRules.ArgsError(args) is { } wrong)
        {
            return Plugin.Refuse("camera " + wrong);
        }

        Spectate();

        attached = null;
        cockpit = null;
        if (args[A.Mode] == A.ModeCockpit && CockpitMissing.Length > 0)
        {
            return Plugin.Refuse($"camera mode=cockpit is disabled: {CockpitMissing} is missing in this game build");
        }

        if (args[A.Mode] == A.ModeCockpit && PlayerSettings.useTrackIR && PlayerSettings.headTrackerType != 0)
        {
            return Plugin.Refuse("camera mode=cockpit: the game's head tracker turns the cockpit view (its head tracking setting is on)");
        }

        // mode=map opens the game's full map, the player's own M-key view; any other mode closes it first.
        var map = SceneSingleton<DynamicMap>.i;
        if (args[A.Mode] == A.ModeMap)
        {
            if (map == null)
            {
                return Plugin.Refuse("the game's map isn't loaded: wait for ready");
            }

            map.Maximize();
            return Plugin.Ok();
        }

        if (map != null && DynamicMap.mapMaximized)
        {
            map.Minimize();
        }

        var cam = SceneSingleton<CameraStateManager>.i;
        float N(string key) => float.Parse(args[key], CultureInfo.InvariantCulture);
        if (args[A.Mode] == A.ModeFree)
        {
            cam.SetCameraPosition(new GlobalPosition(N(A.X), N(A.AltMslM), N(A.Z)), Quaternion.Euler(-N(A.PitchDeg), N(A.HdgDeg), 0f));
            cam.cameraVelocity = Vector3.zero; // a cockpit leaves its aircraft's velocity here, which the free camera would coast on
            return Plugin.Ok();
        }

        string name = args.TryGetValue(A.Target, out var target) ? target : A.Own;
        var pick = CameraRules.TypeAtFaction(name);
        Unit? unit = name == A.Own ? (GameManager.GetLocalAircraft(out var own) ? own : null)
            : pick is { } p ? UnitRegistry.allUnits.Where(u => u != null && !u.disabled && u.definition.jsonKey == p.Type && u.NetworkHQ != null && u.NetworkHQ.faction.factionName == p.Faction)
                .OrderBy(u => u.persistentID.Id).FirstOrDefault()
            : GameAi.LiveUnit(name);
        if (unit == null || unit.disabled)
        {
            return Plugin.Refuse(name == A.Own ? "no player aircraft: after an eject or a crash the game's camera follows the pilot or the wreck"
                : pick is { } none ? $"target={name}: {none.Faction} has no live {none.Type} (truth.factions.{none.Faction}.alive lists what it has)"
                : $"target={name} is not a live unit's UniqueName (own is the player)");
        }

        // The game drops a follow of an enemy its side has no accurate track on within a second (CameraStateManager.FollowCheck).
        if (!GameManager.IsLocalAircraft(unit) && GameManager.GetLocalHQ(out var hq) && unit.NetworkHQ != null && unit.NetworkHQ != hq && !hq.IsTargetPositionAccurate(unit, 100f))
        {
            return Plugin.Refuse($"the player's side has no accurate track on {name}, and the game's camera follows an enemy only with one: wait for contacts.{name}.live");
        }

        bool inCockpit = args[A.Mode] is A.ModeGame or A.ModeCockpit;
        cam.SetFollowingUnit(unit);
        cam.SwitchState(inCockpit ? cam.cockpitState : cam.controlledState);
        if (args[A.Mode] == A.ModeCockpit)
        {
            (cockpit, cockpitPanDeg, cockpitTiltDeg) = (unit, N(A.HdgDeg), -N(A.PitchDeg));
            HoldCockpit();
        }
        else if (!inCockpit)
        {
            if (args[A.Mode] == A.ModeOrbit)
            {
                cam.controlledState.SwitchPivotUp();
            }

            // The pivot looks from the camera back at the unit: Unity's yaw turns clockwise and a positive x rotation pitches
            // down, so turned hdg_deg + 180 from the nose and dipped pitch_deg, it puts the camera behind it hdg_deg round and
            // pitch_deg up.
            var pivot = new Vector3(N(A.PitchDeg), N(A.HdgDeg) + 180f, 0f);
            cam.controlledState.SetCustomPivot(Vector3.zero, pivot);
            cam.controlledState.SetCustomTransform(new Vector3(0f, 0f, -N(A.DistanceM)), Vector3.zero);
            if (args[A.Mode] == A.ModeAttached)
            {
                (attached, attachedPivot, attachedDistanceM) = (unit, pivot, N(A.DistanceM));
                Hold();
            }
        }

        return Plugin.Ok();
    }

    /// <summary>The owner took over: an attached camera or a cockpit look stops holding its pose, so the owner's own view moves.</summary>
    public static void LetGo() => (attached, cockpit) = (null, null);

    /// <summary>
    /// A player with no faction (an observer) sits on the game's faction screen, LeaderboardMenu in its Join mode, which covers
    /// the frame: the camera closes it as its Spectate button does (LeaderboardMenu.OnSpectateClicked, whose SetFaction(null)
    /// the player already has), keeping the run's time scale, which the menu's Close resets to 1.
    /// </summary>
    static void Spectate()
    {
        if (JoinMenu() is not { } menu)
        {
            return;
        }

        float scale = TimeScaleManager.Scale;
        menu.Close();
        TimeScaleManager.Scale = scale;
    }

    /// <summary>The game's faction screen while it is up: LeaderboardMenu in its Join mode. Null otherwise, and in a build without its mode field.</summary>
    internal static LeaderboardMenu? JoinMenu()
    {
        var menu = UnityEngine.Object.FindObjectOfType<LeaderboardMenu>();
        return menu != null && menuMode != null && menuMode(menu) == MenuMode.Join ? menu : null;
    }

    /// <summary>
    /// The attached camera's pose in its unit's frame, set over whatever the game's controlled camera eased to this frame. It
    /// lets go once the game's camera leaves that state or that unit (a lost track, a destroyed unit, the Switch View key).
    /// </summary>
    static void Hold()
    {
        var cam = SceneSingleton<CameraStateManager>.i;
        if (attached == null || cam == null || cam.currentState != cam.controlledState || cam.followingUnit != attached || cam.cameraPivot.parent != attached.transform)
        {
            attached = null;
            return;
        }

        cam.cameraPivot.localPosition = Vector3.zero;
        cam.cameraPivot.localEulerAngles = attachedPivot;
        cam.transform.localPosition = new Vector3(0f, 0f, -attachedDistanceM);
        cam.transform.localRotation = Quaternion.identity;
    }

    /// <summary>
    /// The cockpit look, set in the game's cockpit state before its LateUpdate turns the head (CameraCockpitState.UpdateState):
    /// panView and tiltView are where the game eases the head to, and the camera's local rotation, where it eases from, starts
    /// there too, so the head lands on them this frame with no smoothing. It lets go once the game's camera leaves the cockpit
    /// or that aircraft.
    /// </summary>
    static void HoldCockpit()
    {
        var cam = SceneSingleton<CameraStateManager>.i;
        if (cockpit == null || cam == null || cam.currentState != cam.cockpitState || cam.followingUnit != cockpit)
        {
            cockpit = null;
            return;
        }

        panView!(cam.cockpitState) = cockpitPanDeg;
        tiltView!(cam.cockpitState) = cockpitTiltDeg;
        cam.transform.localRotation = Quaternion.Euler(cockpitTiltDeg, cockpitPanDeg, 0f);
    }

    /// <summary>
    /// Runs <see cref="HoldCockpit"/> in Update, before the game's CameraStateManager LateUpdate turns the cockpit camera, and
    /// <see cref="Hold"/> in LateUpdate after it (DefaultExecutionOrder 2), whose LateUpdate eases the controlled camera, so the
    /// frame renders the attached pose.
    /// </summary>
    [DefaultExecutionOrder(100)]
    internal sealed class AttachedCamera : MonoBehaviour
    {
        void Update() => HoldCockpit();

        void LateUpdate() => Hold();
    }

    /// <summary>A sample's camera block, written only while an attached camera holds (<see cref="SampleFields.Camera"/>).</summary>
    public static void WriteAttached(JsonTextWriter w)
    {
        if (attached != null)
        {
            Write(w);
        }
    }

    /// <summary>
    /// A screenshot sidecar's camera block: the pose the camera holds in that frame in the camera command's terms, an orbit on a
    /// unit in the game's controlled camera, an attached camera where it sits in its unit's own frame, a cockpit look where the
    /// head looks in the aircraft's frame, otherwise the global pose
    /// of its free camera (free) or of any other state (game).
    /// </summary>
    public static void Write(JsonTextWriter w)
    {
        var cam = SceneSingleton<CameraStateManager>.i;
        var t = cam.transform;
        Unit? unit = cam.currentState == cam.controlledState ? cam.followingUnit : null;
        w.WritePropertyName(CommandNames.Camera);
        w.WriteStartObject();
        if (attached != null && unit == attached)
        {
            // From the two transforms, not the pivot's angles: the unit's frame holds the nose on +z and the wing plane level.
            var at = unit.transform.InverseTransformDirection(t.position - unit.transform.position);
            Observation.Field(w, A.Mode, A.ModeAttached);
            Observation.Field(w, A.Target, GameManager.IsLocalAircraft(unit) ? A.Own : unit.UniqueName);
            Observation.Field(w, A.DistanceM, Math.Round(at.magnitude, 2));
            Observation.Field(w, A.HdgDeg, Math.Round(Rules.CompassDeg(at.x, at.z), 2));
            Observation.Field(w, A.PitchDeg, Math.Round(Rules.PitchDeg(at.y / at.magnitude), 2));
            w.WriteEndObject();
            return;
        }

        if (cockpit != null && cam.currentState == cam.cockpitState && cam.followingUnit == cockpit)
        {
            // Where the head looks in the aircraft's frame, from the camera's forward: nose on +z, wing plane level.
            var head = cockpit.transform.InverseTransformDirection(t.forward);
            double hdg = Rules.CompassDeg(head.x, head.z);
            Observation.Field(w, A.Mode, A.ModeCockpit);
            Observation.Field(w, A.HdgDeg, Math.Round(hdg > 180 ? hdg - 360 : hdg, 2));
            Observation.Field(w, A.PitchDeg, Math.Round(Rules.PitchDeg(head.y), 2));
            w.WriteEndObject();
            return;
        }

        Observation.Field(w, A.Mode, unit != null ? A.ModeOrbit : cam.currentState == cam.freeState ? A.ModeFree : A.ModeGame);
        if (unit != null)
        {
            Observation.Field(w, A.Target, GameManager.IsLocalAircraft(unit) ? A.Own : unit.UniqueName);
            Observation.Field(w, A.DistanceM, Math.Round(Vector3.Distance(t.position, unit.transform.position), 2));
        }
        else
        {
            var at = t.GlobalPosition();
            Observation.Field(w, A.X, Math.Round(at.x, 2));
            Observation.Field(w, A.Z, Math.Round(at.z, 2));
            Observation.Field(w, A.AltMslM, Math.Round(at.y, 2));
        }

        // Where the camera looks, from north and the horizon; in an orbit where it sits, opposite its look, from the unit's nose
        // as the game's pivot adds the nose's angles to the step's (CameraControlledState.cs:177).
        Vector3 look = t.forward, nose = unit != null ? unit.transform.forward : Vector3.forward;
        float s = unit != null ? -1f : 1f;
        Observation.Field(w, A.HdgDeg, Rules.RelativeDeg(Rules.CompassDeg(s * look.x, s * look.z), Rules.CompassDeg(nose.x, nose.z)));
        Observation.Field(w, A.PitchDeg, Math.Round(s * (Rules.PitchDeg(look.y) - Rules.PitchDeg(nose.y)), 2));
        w.WriteEndObject();
    }
}
