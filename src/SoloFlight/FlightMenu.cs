using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using NoAgenticFramework.Shared;
using NuclearOption.MissionEditorScripts;
using NuclearOption.Networking;
using UnityEngine;

namespace NoAgenticFramework;

[BepInPlugin(Id, "Solo Flight", Protocol.PluginVersion)]
[BepInDependency(Protocol.PluginGuid)]
[DefaultExecutionOrder(-100)]
public sealed class FlightMenu : BaseUnityPlugin
{
    const string Id = "com.baanish.nuclearoption.soloflight";
    const CursorFlags MenuCursor = (CursorFlags)(1 << 21);
    static readonly string[] Buttons = { "Brake", "Gear", "Eject", "Flight Assist", "Toggle Engine", "Axis Modifier",
        "Countermeasures", "Next Countermeasure", "Fire", "Next Weapon", "Previous Weapon", "Turret Control", "Radar", "Nav Lights", "Link Guns" };

    MethodInfo? missileAlert;
    ConfigEntry<KeyCode> key = null!;
    Rect window = new(20, 90, 300, 0);
    bool visible;
    string message = "";
    Pilot? pilot;
    Action? restore;
    float throttle, custom;

    void Awake()
    {
        if (Array.IndexOf(Environment.GetCommandLineArgs(), Protocol.LaunchFlag) >= 0 || Application.isBatchMode)
        {
            enabled = false;
            return;
        }
        StartMenu();
    }

    void StartMenu()
    {
        key = Config.Bind("Controls", "Menu key", KeyCode.F7, "Open or close the solo flight menu.");
        missileAlert = AccessTools.DeclaredMethod(typeof(AIPilotCombatModes), "AICombat_OnMissileAlert", new[] { typeof(MissileWarning.OnMissileWarning) });
        Handoff.Patch(new Harmony(Id), forSoloMenu: true);
    }

    static bool Available()
    {
        if (GameManager.gameState is not (GameState.SinglePlayer or GameState.Multiplayer)
            || !MissionManager.IsRunning || !NetworkManagerNuclearOption.IsLoaded) return false;
        var server = NetworkManagerNuclearOption.i.Server;
        return server.Active && SoloFlightRules.Alone(server.IsHost, server.AllPlayers.Count, UnitRegistry.playerLookup.Count);
    }

    void Update()
    {
        bool toggle = Input.GetKeyDown(key.Value);
        if (restore == null && !visible && !toggle) return;
        try
        {
            if (!Available())
            {
                Close();
                return;
            }
            if (toggle && !InputFieldChecker.InsideInputField && !CursorManager.GetFlag(CursorFlags.Chat | CursorFlags.GameMenu))
            {
                visible = !visible;
                CursorManager.SetFlag(MenuCursor, visible);
            }
            if (restore == null) return;
            if (pilot == null || pilot.dead || pilot.ejected || !GameManager.GetLocalAircraft(out var ac)
                || ac != pilot.aircraft || ac.disabled || PlayerInput())
            {
                Release();
                return;
            }
            Handoff.Tick();
            if (Handoff.Mode == null && !Handoff.Parked) Release();
        }
        catch (Exception error)
        {
            Logger.LogError(error);
            Close();
        }
    }

    bool PlayerInput()
    {
        var input = GameManager.playerInput;
        if (SoloFlightRules.Moved(input.GetAxisRaw("Pitch"), input.GetAxisRaw("Roll"), input.GetAxisRaw("Yaw"),
            input.GetAxisRaw("Throttle") - throttle, input.GetAxisRaw("Custom Axis 1") - custom)) return true;
        if (PlayerSettings.virtualJoystickEnabled && CameraStateManager.cameraMode == CameraMode.cockpit
            && !Cursor.visible && !input.GetButton("Free Look")
            && (Mathf.Abs(input.GetAxis("Pan View")) > 0.06f || Mathf.Abs(input.GetAxis("Tilt View")) > 0.06f)) return true;
        foreach (var button in Buttons)
            if (input.GetButton(button)) return true;
        return false;
    }

    void OnDisable() => Close();

    void Close()
    {
        if (visible) CursorManager.SetFlag(MenuCursor, false);
        visible = false;
        message = "";
        Release();
    }

    void Release()
    {
        if (restore == null) return;
        var reset = restore;
        restore = null;
        pilot = null;
        try { Handoff.GiveBack("manual control"); }
        finally { reset(); }
    }

    void OnGUI()
    {
        if (visible && Available())
            window = GUILayout.Window(GetInstanceID(), window, Draw, $"Solo Flight ({key.Value})", GUILayout.Width(300));
    }

    void Draw(int id)
    {
        GUILayout.Label(SoloFlightRules.Pilot(Handoff.Mode, Handoff.Parked));
        if (GUILayout.Button("Taxi to runway")) Select(CommandArgs.ModeTaxi);
        if (GUILayout.Button("Take off")) Select(CommandArgs.ModeTakeoff);
        if (GUILayout.Button("Land at nearest friendly base")) Select(CommandArgs.ModeLand);
        if (GUILayout.Button("Give me control back")) Select(CommandArgs.ModeOff);
        GUILayout.Label(message, new GUIStyle(GUI.skin.label) { wordWrap = true });
        GUI.DragWindow(new Rect(0, 0, window.width, 20));
    }

    void Select(string mode)
    {
        try
        {
            message = Choose(mode);
        }
        catch (Exception error)
        {
            Logger.LogError(error);
            Release();
            message = "Autopilot stopped. Check the game log.";
        }
    }

    string Choose(string mode)
    {
        if (mode == CommandArgs.ModeOff)
        {
            Release();
            return "";
        }
        if (!Available()) return "Fly alone to use autopilot.";
        if (Handoff.Missing.Length != 0 || missileAlert == null) return "This game version lacks a control the autopilot needs.";
        if (!GameManager.GetLocalAircraft(out var ac) || ac.disabled || ac.pilots.Length == 0
            || ac.pilots[0] == null || ac.pilots[0].dead || ac.pilots[0].ejected) return "Get into an aircraft first.";
        if (ac.autopilot is not AutopilotPlane || ac.autopilot is AutopilotTiltwing) return "Choose a fixed-wing aircraft.";
        var p = ac.pilots[0];
        if (restore != null && !Handoff.Parked) return "Take control back before choosing another action.";
        if (restore == null && p.currentState != p.playerState) return "Switch off the other pilot first.";
        if (mode == CommandArgs.ModeTaxi && p.flightInfo.HasTakenOff) return "Taxi to runway is only available before the first takeoff.";
        bool airborne = ac.radarAlt > ac.definition.spawnOffset.y + 1f;
        if (airborne != (mode == CommandArgs.ModeLand)) return airborne ? "You are already airborne." : "You are already on the ground.";
        Release();
        throttle = GameManager.playerInput.GetAxisRaw("Throttle");
        custom = GameManager.playerInput.GetAxisRaw("Custom Axis 1");
        var states = (p.AITaxiState, p.AITakeoffState, p.AILandingState, p.AICombatState);
        bool assist = ac.flightAssist;
        bool hover = ac.IsAutoHoverEnabled();
        float axis = ac.GetInputs().customAxis1;
        pilot = p;
        restore = () =>
        {
            if (p == null || ac == null || states == (p.AITaxiState, p.AITakeoffState, p.AILandingState, p.AICombatState)) return;
            var combat = p.AICombatState;
            var taxi = p.AITaxiState;
            var landing = p.AILandingState;
            (p.AITaxiState, p.AITakeoffState, p.AILandingState, p.AICombatState) = states;
            var inputs = ac.GetInputs();
            inputs.pitch = inputs.roll = inputs.yaw = inputs.brake = 0;
            inputs.customAxis1 = axis;
            if (states.AICombatState == null && combat != null && ac.GetMissileWarningSystem() != null)
                ac.GetMissileWarningSystem().onMissileWarning -= (Action<MissileWarning.OnMissileWarning>)
                    missileAlert.CreateDelegate(typeof(Action<MissileWarning.OnMissileWarning>), combat);
            if (ac.flightAssist != assist) ac.SetFlightAssist(assist);
            if (ac.IsAutoHoverEnabled() != hover) ac.GetControlsFilter().SetAutoHover(hover);
            if (mode == CommandArgs.ModeTaxi && taxi != null)
                Traverse.Create(taxi).Field("takeoffRunway").GetValue<Airbase.Runway>()?.DequeueTakeoff(ac);
            if (mode == CommandArgs.ModeLand && landing != null)
                Traverse.Create(landing).Field("runwayUsage").GetValue<Airbase.Runway.RunwayUsage>().Runway?.DeregisterLanding(ac);
        };
        var reply = Handoff.Take(ac, mode, null, default);
        if (!reply.ContainsKey(ReplyFields.Refused)) return "";
        Release();
        return mode switch
        {
            CommandArgs.ModeTaxi => "Move to a friendly airbase with a takeoff runway.",
            CommandArgs.ModeTakeoff => "Line up on a friendly runway first.",
            _ => "No friendly runway can take this aircraft.",
        };
    }
}
