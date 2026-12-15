using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using BepInEx.Configuration;
using Newtonsoft.Json.Linq;
using NoAgenticFramework.Shared;
using NuclearOption.DedicatedServer.Commands;
using UnityEngine;
using A = NoAgenticFramework.Shared.CommandArgs;
using F = NoAgenticFramework.Shared.SampleFields;

namespace NoAgenticFramework;

/// <summary>
/// The owner's panel, in every run and session (decision 7), off until its key (the Keys.Panel setting, F8 by default; the
/// takeover key is the owner's whole takeover, Plugin's ToggleTakeover). Its view buttons move the camera alone, through the camera command, each told as an owner_view event; every
/// other button (flight, combat, spawns) is the owner taking the aircraft over, told as an owner_takeover event before its
/// command goes, after which a scripted run sends no more steps.
/// Every command a button sends is traced by: human. It draws with IMGUI, which reads Unity's own input, so it works with the
/// input lock holding the game's Keyboard, Mouse and Joystick maps off, and its clicks reach no flight control.
/// </summary>
internal sealed class Panel : MonoBehaviour
{
    // A separate bit leaves the game's menus' cursor flags alone when this panel closes.
    const CursorFlags PanelCursor = (CursorFlags)(1 << 20);

    /// <summary>Orbit distances: a fighter fills the view at 60 m, and 150 m clears a 68 m span with room around it.</summary>
    static readonly int[] DistancesM = { 60, 150, 400 };

    /// <summary>Orbits of the player's aircraft: heading clockwise from its nose, pitch above it (negative below).</summary>
    static readonly (string Name, int HdgDeg, int PitchDeg)[] Orbits = { ("behind", 180, 10), ("side", 90, 5), ("front quarter", 35, 10), ("below", 160, -35) };

    Trace trace = null!;
    System.Action onTakeover = null!;
    ConfigEntry<KeyCode> key = null!;
    Rect window = new(20, 20, 380, 0);
    bool visible;
    int spawnNumber, distanceM = 150;
    string? orbit;

    /// <summary>The airbase Land lands at by the name fly mode=land target= takes, or null for the nearest.</summary>
    string? landAt;
    string landLabel = "nearest";
    string lastReply = "No command yet";

    /// <summary>A button's command is running: the plugin traces it by: human.</summary>
    internal static bool Sending { get; private set; }

    /// <summary>In every run and session; a headless group client draws nothing.</summary>
    public static void Install(GameObject host, string[] args, Trace trace, ConfigEntry<KeyCode> key, System.Action onTakeover)
    {
        if (args.Contains(Protocol.LaunchFlag) && !Application.isBatchMode)
        {
            var panel = host.AddComponent<Panel>();
            panel.trace = trace;
            panel.key = key;
            panel.onTakeover = onTakeover;
        }
    }

    void Update()
    {
        if (Input.GetKeyDown(key.Value))
        {
            visible = !visible;
        }

        CursorManager.SetFlag(PanelCursor, visible && GameManager.gameState == GameState.SinglePlayer && MissionManager.IsRunning);
    }

    void OnDisable() => CursorManager.SetFlag(PanelCursor, false);

    void OnGUI()
    {
        if (visible && GameManager.gameState == GameState.SinglePlayer && MissionManager.IsRunning)
        {
            window = GUILayout.Window(GetInstanceID(), window, Draw, $"Agentic panel ({key.Value})", GUILayout.Width(380));
        }
    }

    void Draw(int id)
    {
        GUILayout.Label("View (the camera only; the run goes on)");
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Cockpit")) View("cockpit", null, "mode=game");
        foreach (var o in Orbits)
        {
            if (GUILayout.Button(o.Name)) Orbit(o.Name);
        }

        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUILayout.Label("Orbit distance");
        foreach (int d in DistancesM)
        {
            if (GUILayout.Toggle(distanceM == d, d + " m", GUI.skin.button) && distanceM != d)
            {
                distanceM = d;
                if (orbit is not null) Orbit(orbit);
            }
        }

        GUILayout.EndHorizontal();
        GUILayout.Label("Take over (a scripted run sends no more steps)");
        GUILayout.Label("Fly: " + (Handoff.Mode ?? (Fly.Engaged ? A.ModeHold : A.ModeOff)));
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Hold here")) TakeOver("Hold here", () => Flight(A.ModeHold));
        if (GUILayout.Button("Takeoff")) TakeOver("Takeoff", () => Flight(A.ModeTakeoff));
        bool helicopter = GameManager.GetLocalAircraft(out var aircraft) && aircraft != null && aircraft.autopilot is AutopilotHelo;
        if (GUILayout.Button("Land")) TakeOver("Land", () => Send(CommandNames.Fly, helicopter || landAt is null ? new[] { "mode=land" } : new[] { "mode=land", "target=" + landAt }));
        if (!helicopter && GUILayout.Button("at " + landLabel)) NextLandTarget();
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (!helicopter && GUILayout.Button("Taxi")) TakeOver("Taxi", () => Send(CommandNames.Fly, "mode=taxi"));
        if (!helicopter && GUILayout.Button("Combat: nearest hostile")) TakeOver("Combat: nearest hostile", Combat);
        if (GUILayout.Button("Off")) TakeOver("Off", () => Send(CommandNames.Fly, "mode=off"));
        GUILayout.EndHorizontal();
        if (GUILayout.Button("Spawn hostile aircraft 15 km ahead")) TakeOver("Spawn hostile aircraft", () => Spawn(A.KindAircraft, "Fighter1", 15000));
        if (GUILayout.Button("Spawn hostile vehicle 5 km ahead")) TakeOver("Spawn hostile vehicle", () => Spawn(A.KindVehicle, "Truck2-M", 5000)); // a munitions truck: no weapons, a target that never shoots back
        GUILayout.Label(lastReply, new GUIStyle(GUI.skin.label) { wordWrap = true });
        GUI.DragWindow(new Rect(0, 0, window.width, 20));
    }

    void Orbit(string name)
    {
        var o = Orbits.First(v => v.Name == name);
        View(name, name, "mode=orbit", "target=own", "distance_m=" + distanceM.ToString(CultureInfo.InvariantCulture),
            "hdg_deg=" + o.HdgDeg.ToString(CultureInfo.InvariantCulture), "pitch_deg=" + o.PitchDeg.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>A view through the camera command, told as owner_view once the camera took it; <paramref name="orbitName"/> is kept so a new distance re-sends it.</summary>
    void View(string name, string? orbitName, params string[] args)
    {
        if (Send(CommandNames.Camera, args)[ReplyFields.Ok]?.Value<bool>() == true)
        {
            orbit = orbitName;
            trace.Event(EventNames.OwnerView, (EventFields.View, orbitName is null ? name : $"{name} {distanceM} m"), (RecordFields.By, EventNames.ByHuman));
        }
    }

    /// <summary>Tells the takeover before its command goes, so the runner stops sending steps before the owner's command acts.</summary>
    void TakeOver(string button, System.Action act)
    {
        trace.Event(EventNames.OwnerTakeover, (EventFields.Button, button), (EventFields.MissionTimeS, Observation.MissionTimeS() ?? 0), (RecordFields.By, EventNames.ByHuman));
        StepQueue.DropAll("dropped: the owner took over");
        onTakeover();
        VirtualInput.Release();
        ConfigMenuHover.Release();
        act();
    }

    void Flight(string mode)
    {
        GameManager.GetLocalAircraft(out var ac);
        double altitude = ac != null ? ac.GlobalPosition().y : 0;
        double heading = ac != null ? ObservationRules.CompassDeg(ac.transform.forward.x, ac.transform.forward.z) : 0;
        if (ac != null && ac.autopilot is AutopilotHelo)
        {
            float height = mode == A.ModeTakeoff ? 150f : ac.radarAlt;
            Send(CommandNames.Fly, "mode=" + mode, "alt_agl_m=" + height.ToString(CultureInfo.InvariantCulture),
                "hdg_deg=" + heading.ToString(CultureInfo.InvariantCulture));
            return;
        }

        float throttle = mode == A.ModeTakeoff ? 1f : ac != null ? Mathf.Clamp01(ac.GetInputs().throttle) : 0;
        Send(CommandNames.Fly, "mode=" + mode,
            "alt_msl_m=" + (altitude + (mode == A.ModeTakeoff ? 500 : 0)).ToString(CultureInfo.InvariantCulture),
            "hdg_deg=" + heading.ToString(CultureInfo.InvariantCulture), "throttle=" + throttle.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Land's next airbase: the player's side's airbases and carriers, nearest first from where the aircraft is now, then the nearest again.</summary>
    void NextLandTarget()
    {
        var targets = GameManager.GetLocalAircraft(out var ac) && ac != null ? Handoff.LandTargets(ac) : new List<(string Name, string Label)>();
        int next = targets.FindIndex(t => t.Name == landAt) + 1;
        (landAt, landLabel) = next < targets.Count ? targets[next] : ((string?)null, "nearest");
    }

    void Combat()
    {
        var state = Send(CommandNames.State);
        if (state[ReplyFields.Ok]?.Value<bool>() != true)
        {
            return;
        }

        // state lists contacts by known range, nearest first, without using truth positions.
        var target = (state[F.Contacts] as JArray)?.FirstOrDefault(c => c[F.Side]?.Value<string>() == F.Hostile && c[F.Live]?.Value<bool>() == true);
        Send(CommandNames.Fly, "mode=ai", "target=" + (target?[F.Name]?.Value<string>() ?? ""));
    }

    void Spawn(string kind, string type, int ahead)
    {
        GameManager.GetLocalHQ(out var own);
        string faction = FactionRegistry.GetAllHQs().FirstOrDefault(h => own != null && h != own)?.faction.factionName ?? "";
        string name;
        do
        {
            name = "Panel" + (kind == A.KindAircraft ? "Aircraft" : "Vehicle") + ++spawnNumber;
        }
        while (UnitRegistry.customIDLookup.ContainsKey(name));

        var args = new[] { "kind=" + kind, "type=" + type, "faction=" + faction, "back_m=" + (-ahead).ToString(CultureInfo.InvariantCulture), "name=" + name };
        Send(CommandNames.Spawn, kind == A.KindAircraft ? args.Concat(new[] { "speed_mps=250" }).ToArray() : args);
    }

    JObject Send(string name, params string[] args)
    {
        var server = ServerRemoteCommands.GetOrCreate();
        Sending = true;
        try
        {
            var response = server.Commands[Protocol.CommandPrefix + name].Run(server, args);
            var reply = JObject.Parse(Encoding.UTF8.GetString(response.Body));
            lastReply = name + ": " + (reply[ReplyFields.Ok]?.Value<bool>() == true ? "ok" : reply[ReplyFields.Refused]?.Value<string>() ?? "no reply");
            return reply;
        }
        finally
        {
            Sending = false;
        }
    }
}
