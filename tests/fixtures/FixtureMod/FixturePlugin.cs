using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using Rewired;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NoAgenticFixture;

/// <summary>
/// The framework's fixture mod (build step 4): a HUD element cloned the way the owner's mods clone one, held in known states
/// by its config, so UI readback reads something whose truth is known. An arrow (a copy of CombatHUD's target arrow) is
/// pinned on the screen edge toward the nearest known missile's HUD marker, or points straight up above the screen centre
/// with none; a label (a copy of the target text) reads the Label setting. Both sit under a nested Canvas of their own.
/// Hide picks how both disappear: Enabled (Graphic.enabled false), Alpha (colour alpha 0), Canvas (their Canvas disabled),
/// OffScreen, or CrossFade (CrossFadeAlpha to 0, which fades the CanvasRenderer as Unity's Toggle hides its checkmark and
/// leaves the colour alpha at 1). Each change of state is logged as "Fixture state: ...". A held-input reader (build step 10)
/// reads the Throttle action through Rewired the way Throttle Detents does, in the mode its HeldReader setting picks. A
/// deliberate per-frame cost (build step 11) busy-waits BusyMs milliseconds every frame, each change logged with its size. Its
/// AgenticState() (build step 12) hands the framework the reader's hold time and the arrow's state line. Its Button setting
/// shows a button that logs each click, for act click, and each pointer enter, exit, down, up, drag and scroll on it, for the
/// input command; its Twin setting adds a second button of the same name that logs its own clicks, for a UI name's path
/// suffix. Its InputReader setting names a key whose down, hold and up it logs as UnityEngine.Input reads them, with every
/// mouse button, pointer move and scroll, a left shift read by name and typed text, for the input command. Its RepeatLine
/// setting logs the same warning every frame, for the trace's collapsing of repeated log lines. Its LateName setting makes
/// two graphics that take a watched name some seconds later, one by a rename and one by an Image added to its bare
/// CanvasRenderer, for UI readback of a name taken late. Its SuspendMouseMaps setting switches the player's Rewired Mouse
/// maps off as a mod that takes the wheel for its own UI does, for a scroll that honours it. In
/// a multiplayer game (M1) a host sends each new Send setting to every client as a network message of its own, through the
/// game's Mirage messaging, and a client with the mod logs the text it receives; a client without it has no handler for the
/// message. It ships only in the framework repo and loads only when a scenario lists it.
/// </summary>
[BepInPlugin(Guid, "NO Agentic Fixture", "0.1.0")]
public sealed class FixturePlugin : BaseUnityPlugin
{
    public const string Guid = "com.baanish.nuclearoption.agenticfixture";

    /// <summary>The fixture's own network message: text a host sends every client.</summary>
    public struct FixtureNetMessage
    {
        public string Text;
    }

    MessageHandler? clientHandler;

    public enum HideMode { None, Enabled, Alpha, Canvas, OffScreen, CrossFade }

    /// <summary>Held, the known-good reader: down on every frame the axis rests past half way. Taps, the known-bad one: down only on a frame where its value changed.</summary>
    public enum HeldMode { Held, Taps }

    static readonly AccessTools.FieldRef<CombatHUD, Image> TargetArrow = AccessTools.FieldRefAccess<CombatHUD, Image>("targetArrow");
    static readonly AccessTools.FieldRef<CombatHUD, TextMeshProUGUI> TargetText = AccessTools.FieldRefAccess<CombatHUD, TextMeshProUGUI>("targetText");
    static readonly Vector3 Away = new(-10000f, -10000f, 0f);
    const string NoMissile = "up, no missile";

    ConfigEntry<HideMode> hide = null!;
    ConfigEntry<string> label = null!;
    ConfigEntry<bool> splitLabel = null!;
    ConfigEntry<HeldMode> heldReader = null!;
    ConfigEntry<float> busyMs = null!;
    ConfigEntry<bool> button = null!;
    ConfigEntry<bool> inputField = null!;
    ConfigEntry<KeyCode> inputReader = null!;
    ConfigEntry<bool> repeatLine = null!;
    ConfigEntry<float> lateName = null!;
    GameObject? lateCanvas;
    float lateAt;
    int keyHeldFrames;
    int keyUpFrame = -1;
    Vector3 pointerAt;
    GameObject? buttonCanvas;
    GameObject? fieldCanvas;
    ConfigEntry<bool> twin = null!;
    GameObject? twinCanvas;
    ConfigEntry<bool> suspendMouseMaps = null!;
    readonly HashSet<ControllerMap> suspendedMaps = new();
    CombatHUD? hud;
    Canvas? canvas;
    Image? arrow;
    TextMeshProUGUI? text;
    readonly List<(Transform Line, float Height)> splitLines = new();
    string state = "";
    float heldS;

    void Awake()
    {
        hide = Config.Bind("Fixture", "Hide", HideMode.None, "How the arrow and label are hidden: None, Enabled, Alpha, Canvas, OffScreen or CrossFade");
        label = Config.Bind("Fixture", "Label", "AGENTIC FIXTURE", "The label's text");
        splitLabel = Config.Bind("Fixture", "SplitLabel", false, "Build a hint with two visible labels when the HUD is created");
        heldReader = Config.Bind("Fixture", "HeldReader", HeldMode.Held, "How the held-input reader reads the Throttle action: Held (known good) or Taps (known bad)");
        busyMs = Config.Bind("Fixture", "BusyMs", 0f, "Milliseconds the mod busy-waits every frame: a known per-frame cost for frame-time checks");
        button = Config.Bind("Fixture", "Button", false, "Show a button at the screen's centre that logs each click, for act click");
        inputField = Config.Bind("Fixture", "InputField", false, "Show a text field that logs each change");
        twin = Config.Bind("Fixture", "Twin", false, "With Button on, show a second button of the same name left of it, on a canvas of its own, that logs its clicks apart");
        repeatLine = Config.Bind("Fixture", "RepeatLine", false, "Log the same warning every frame, for the trace's collapsing of repeated log lines");
        lateName = Config.Bind("Fixture", "LateName", 0f, "Seconds after this is set above 0 at which the fixture renames a graphic it made then, AgenticFixturePending, to AgenticFixtureLate and adds an Image to AgenticFixtureLateGraphic, a bare CanvasRenderer it made then, for UI readback of a name taken late");
        suspendMouseMaps = Config.Bind("Fixture", "SuspendMouseMaps", false, "Switch off the player's Rewired Mouse maps that are on and keep them off, as a mod that takes the mouse wheel for its own UI does; off switches back on only the ones it switched off");
        suspendMouseMaps.SettingChanged += (_, _) =>
        {
            if (!suspendMouseMaps.Value)
            {
                ResumeMouseMaps();
            }
        };
        inputReader = Config.Bind("Fixture", "InputReader", KeyCode.None, "A key whose down, hold and up the fixture logs, with every mouse button, pointer move and scroll, as UnityEngine.Input reads them; None reads nothing");
        busyMs.SettingChanged += (_, _) => Logger.LogInfo($"Fixture busy wait {busyMs.Value.ToString(CultureInfo.InvariantCulture)} ms per frame");
        var errorLine = Config.Bind("Fixture", "ErrorLine", "", "Text the fixture logs once as an error each time it is set to a new value other than empty, a known error for a scenario's expected_errors");
        errorLine.SettingChanged += (_, _) =>
        {
            if (errorLine.Value.Length > 0)
            {
                Logger.LogError(errorLine.Value);
            }
        };
        var send = Config.Bind("Net", "Send", "", "Text a multiplayer host sends every client as the fixture's own network message, each time it changes");
        Writer<FixtureNetMessage>.Write = (w, m) => w.WriteString(m.Text);
        Reader<FixtureNetMessage>.Read = r => new FixtureNetMessage { Text = r.ReadString() };
        send.SettingChanged += (_, _) =>
        {
            var server = NetworkManagerNuclearOption.i.Server;
            server.SendToAll(new FixtureNetMessage { Text = send.Value }, authenticatedOnly: true, excludeLocalPlayer: true);
            Logger.LogInfo($"Fixture net message sent to {server.AuthenticatedPlayers.Count - 1} clients: {send.Value}");
        };
    }

    /// <summary>
    /// The input reader: what a mod's hotkey and pointer code read through UnityEngine.Input, logged as "Fixture input ..." with
    /// the frame, so a log shows each getter answering, from a mod's own call site.
    /// </summary>
    void ReadInput(KeyCode key)
    {
        int frame = Time.frameCount;
        if (Input.GetKeyDown(key))
        {
            Logger.LogInfo($"Fixture input {key} down at frame {frame}, anyKeyDown {Input.anyKeyDown}" + (keyUpFrame >= 0 ? $", {frame - keyUpFrame} frames after its last up" : ""));
        }

        if (Input.GetKey(key) && keyHeldFrames++ == 0)
        {
            Logger.LogInfo($"Fixture input {key} held at frame {frame}, anyKey {Input.anyKey}");
        }

        if (Input.GetKeyUp(key))
        {
            Logger.LogInfo($"Fixture input {key} up at frame {frame} after {keyHeldFrames} frames held");
            keyHeldFrames = 0;
            keyUpFrame = frame;
        }

        if (Input.GetKeyDown("left shift"))
        {
            Logger.LogInfo($"Fixture input left shift down by name at frame {frame}");
        }

        if (Input.inputString.Length > 0)
        {
            Logger.LogInfo($"Fixture input typed \"{Input.inputString}\" at frame {frame}");
        }

        for (int b = 0; b < 3; b++)
        {
            if (Input.GetMouseButtonDown(b))
            {
                Logger.LogInfo($"Fixture input mouse {b} down at frame {frame}, held {Input.GetMouseButton(b)}");
            }

            if (Input.GetMouseButtonUp(b))
            {
                Logger.LogInfo($"Fixture input mouse {b} up at frame {frame}");
            }
        }

        var at = Input.mousePosition;
        if (at != pointerAt)
        {
            Logger.LogInfo(FormattableString.Invariant($"Fixture input pointer {at.x:0},{at.y:0} at frame {frame}, Mouse X {Input.GetAxis("Mouse X"):0.###}, Mouse Y {Input.GetAxis("Mouse Y"):0.###}"));
            pointerAt = at;
        }

        if (Input.mouseScrollDelta.y != 0f)
        {
            Logger.LogInfo(FormattableString.Invariant($"Fixture input scroll {Input.mouseScrollDelta.y:0.###} at frame {frame}, Mouse ScrollWheel {Input.GetAxis("Mouse ScrollWheel"):0.###}"));
        }
    }

    /// <summary>
    /// The framework's AgenticState() seam (build step 12), read as mods.com.baanish.nuclearoption.agenticfixture.held_s and
    /// .state: the held-input reader's hold time so far, which nothing draws or configures, and the arrow's state line.
    /// </summary>
    public Dictionary<string, object> AgenticState() => new() { ["held_s"] = Math.Round(heldS, 3), ["state"] = state };

    /// <summary>
    /// The held-input reader, every frame after Rewired's update: in Taps a held axis reads as one tap and its hold time starts
    /// over on the next frame, the bug class Throttle Detents had (a held key seen as -1, 0, -1, 0 never reached its 200 ms
    /// hold). Logs the press with its sources (GetCurrentInputSources, which Detents reads to tell a key from an axis), "held
    /// 1 s" once a hold has lasted that long, and the release.
    /// </summary>
    void Update()
    {
        for (var busy = Stopwatch.StartNew(); busy.Elapsed.TotalMilliseconds < busyMs.Value;)
        {
        }

        // A client's message handler is new with each connection, so the fixture's handler goes on each new one.
        if (GameManager.gameState == GameState.Multiplayer && NetworkManagerNuclearOption.i.Client is { Active: true } client && client.MessageHandler != clientHandler)
        {
            clientHandler = client.MessageHandler;
            ((IMessageReceiver)clientHandler).RegisterHandler<FixtureNetMessage>((_, m) => Logger.LogInfo("Fixture net message received: " + m.Text), false);
        }

        if (inputReader.Value != KeyCode.None)
        {
            ReadInput(inputReader.Value);
        }

        if (repeatLine.Value)
        {
            Logger.LogWarning("Fixture repeated line");
        }

        if (!ReInput.isReady)
        {
            return;
        }

        var player = ReInput.players.GetPlayer(0);
        if (suspendMouseMaps.Value)
        {
            SuspendMouseMaps(player);
        }

        float raw = player.GetAxisRaw("Throttle");
        bool down = Mathf.Abs(raw) > 0.5f && (heldReader.Value == HeldMode.Held || raw != player.GetAxisRawPrev("Throttle"));
        if (down && heldS == 0f)
        {
            var sources = player.GetCurrentInputSources("Throttle").Select(s => $"{s.controllerType} {s.actionElementMap?.elementType}");
            Logger.LogInfo($"Fixture throttle pressed {(raw > 0f ? "+" : "-")}, from {string.Join(", ", sources)}");
        }
        else if (!down && heldS > 0f)
        {
            Logger.LogInfo($"Fixture throttle released after {heldS:0.00} s");
        }

        float before = heldS;
        heldS = down ? heldS + Time.deltaTime : 0f;
        if (before < 1f && heldS >= 1f)
        {
            Logger.LogInfo("Fixture throttle held 1 s");
        }
    }

    /// <summary>
    /// A mod's suspension of the mouse, as NO Map Overhaul does it: only the Mouse maps that are on go off, held off every frame
    /// against the chat box turning them back on, and only those come back. Each new count is logged.
    /// </summary>
    void SuspendMouseMaps(Rewired.Player player)
    {
        int before = suspendedMaps.Count;
        foreach (var map in player.controllers.maps.GetAllMaps(ControllerType.Mouse))
        {
            if (map.enabled)
            {
                map.enabled = false;
                suspendedMaps.Add(map);
            }
        }

        if (suspendedMaps.Count > before)
        {
            Logger.LogInfo($"Fixture mouse maps suspended: {suspendedMaps.Count}");
        }
    }

    void ResumeMouseMaps()
    {
        foreach (var map in suspendedMaps)
        {
            map.enabled = true;
        }

        Logger.LogInfo($"Fixture mouse maps resumed: {suspendedMaps.Count}");
        suspendedMaps.Clear();
    }

    void LateUpdate()
    {
        if (lateName.Value > 0f && lateCanvas == null)
        {
            lateCanvas = BuildLate();
            lateAt = Time.time + lateName.Value;
            Logger.LogInfo($"Fixture made AgenticFixturePending and AgenticFixtureLateGraphic, to take their names in {lateName.Value.ToString(CultureInfo.InvariantCulture)} s");
        }

        if (lateCanvas != null && lateAt > 0f && Time.time >= lateAt)
        {
            lateAt = 0f;
            lateCanvas.transform.Find("AgenticFixturePending").name = "AgenticFixtureLate";
            lateCanvas.transform.Find("AgenticFixtureLateGraphic").gameObject.AddComponent<Image>();
            Logger.LogInfo("Fixture renamed AgenticFixturePending to AgenticFixtureLate and added an Image to AgenticFixtureLateGraphic");
        }

        if (inputField.Value && fieldCanvas == null)
        {
            fieldCanvas = BuildField();
        }

        if (fieldCanvas != null)
        {
            fieldCanvas.SetActive(inputField.Value);
        }

        if (button.Value && buttonCanvas == null)
        {
            buttonCanvas = BuildButton("AgenticFixtureButtonCanvas", 0f, "Fixture button clicked");
            buttonCanvas.GetComponentInChildren<Button>().gameObject.AddComponent<PointerLog>().Log = Logger;
            Logger.LogInfo("Fixture built its button");
        }

        if (buttonCanvas != null)
        {
            buttonCanvas.SetActive(button.Value);
        }

        if (button.Value && twin.Value && twinCanvas == null)
        {
            twinCanvas = BuildButton("AgenticFixtureTwinCanvas", -240f, "Fixture twin button clicked");
            Logger.LogInfo("Fixture built its twin button");
        }

        if (twinCanvas != null)
        {
            twinCanvas.SetActive(button.Value && twin.Value);
        }

        var current = SceneSingleton<CombatHUD>.i;
        if (current == null)
        {
            return;
        }

        if (current != hud || arrow == null || text == null || canvas == null)
        {
            Build(current);
        }

        var (across, pointing) = Direction(current);
        float halfW = Screen.width * 0.5f, halfH = Screen.height * 0.5f;
        float toEdge = Mathf.Min(across.x == 0f ? float.MaxValue : halfW / Mathf.Abs(across.x), across.y == 0f ? float.MaxValue : halfH / Mathf.Abs(across.y));
        var at = pointing == NoMissile ? new Vector3(halfW, Screen.height * 0.8f, 0f) : new Vector3(halfW + across.x * toEdge, halfH + across.y * toEdge, 0f);
        var mode = hide.Value;
        arrow!.transform.position = mode == HideMode.OffScreen ? Away : at;
        arrow.transform.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(across.y, across.x) * Mathf.Rad2Deg - 90f);
        text!.transform.position = mode == HideMode.OffScreen ? Away : new Vector3(halfW, Screen.height * 0.7f, 0f);
        foreach (var (line, height) in splitLines)
        {
            line.position = new Vector3(halfW, Screen.height * height, 0f);
        }

        text.text = label.Value;
        arrow.enabled = text.enabled = mode != HideMode.Enabled;
        arrow.color = WithAlpha(arrow.color, mode == HideMode.Alpha ? 0f : 1f);
        text.color = WithAlpha(text.color, mode == HideMode.Alpha ? 0f : 1f);
        canvas!.enabled = mode != HideMode.Canvas;

        string now = $"hide={mode}, arrow points {pointing}";
        if (now != state)
        {
            // With no duration the fade lands within the call; repeated on every change of state, it holds across a rebuild.
            float faded = mode == HideMode.CrossFade ? 0f : 1f;
            arrow.CrossFadeAlpha(faded, 0f, true);
            text.CrossFadeAlpha(faded, 0f, true);
            state = now;
            Logger.LogInfo("Fixture state: " + now);
        }
    }

    /// <summary>
    /// A Unity UI Button named AgenticFixtureButton <paramref name="x"/> pixels right of the screen's centre, on an overlay Canvas
    /// of its own named <paramref name="canvasName"/> with a GraphicRaycaster, above the game's UI, which logs
    /// <paramref name="clicked"/> on each click. With Button on, one at the centre that also logs "Fixture pointer ..." on each
    /// pointer event the EventSystem sends it; with Twin on too, a second of the same name left of it, so only a path tells
    /// them apart.
    /// </summary>
    /// <summary>The LateName setting's canvas: a white square that takes its watched name later, and a bare CanvasRenderer beside it that takes an Image later.</summary>
    static GameObject BuildLate()
    {
        var holder = new GameObject("AgenticFixtureLateCanvas", typeof(RectTransform));
        DontDestroyOnLoad(holder);
        var own = holder.AddComponent<Canvas>();
        own.renderMode = RenderMode.ScreenSpaceOverlay;
        own.sortingOrder = 1000;
        foreach (var (name, x, part) in new[] { ("AgenticFixturePending", -60f, typeof(Image)), ("AgenticFixtureLateGraphic", 60f, typeof(CanvasRenderer)) })
        {
            var go = new GameObject(name, typeof(RectTransform), part);
            go.transform.SetParent(holder.transform, false);
            ((RectTransform)go.transform).sizeDelta = new Vector2(80f, 80f);
            ((RectTransform)go.transform).anchoredPosition = new Vector2(x, -200f);
        }

        return holder;
    }

    GameObject BuildField()
    {
        var holder = Overlay("AgenticFixtureFieldCanvas");
        holder.SetActive(false);
        var go = new GameObject("AgenticFixtureField", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(holder.transform, false);
        var rect = (RectTransform)go.transform;
        rect.sizeDelta = new Vector2(320f, 60f);
        var label = new GameObject("AgenticFixtureFieldText", typeof(RectTransform), typeof(TextMeshProUGUI));
        label.transform.SetParent(rect, false);
        ((RectTransform)label.transform).sizeDelta = new Vector2(300f, 50f);
        var field = go.AddComponent<TMP_InputField>();
        field.textViewport = rect;
        field.textComponent = label.GetComponent<TextMeshProUGUI>();
        field.textComponent.color = Color.black;
        field.textComponent.fontSize = 30f;
        field.onValueChanged.AddListener(value => Logger.LogInfo($"Fixture field changed to {value}"));
        return holder;
    }

    static GameObject Overlay(string canvasName)
    {
        var holder = new GameObject(canvasName, typeof(RectTransform));
        DontDestroyOnLoad(holder);
        var own = holder.AddComponent<Canvas>();
        own.renderMode = RenderMode.ScreenSpaceOverlay;
        own.sortingOrder = 1000;
        holder.AddComponent<GraphicRaycaster>();
        return holder;
    }

    GameObject BuildButton(string canvasName, float x, string clicked)
    {
        var holder = Overlay(canvasName);
        var go = new GameObject("AgenticFixtureButton", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(holder.transform, false);
        ((RectTransform)go.transform).sizeDelta = new Vector2(160f, 60f);
        ((RectTransform)go.transform).anchoredPosition = new Vector2(x, 0f);
        go.GetComponent<Button>().onClick.AddListener(() => Logger.LogInfo(clicked));
        return holder;
    }

    /// <summary>The copies go under a GameObject with its own Canvas beside the target arrow, so hiding by canvas hides only them.</summary>
    void Build(CombatHUD current)
    {
        hud = current;
        var source = TargetArrow(current);
        var holder = new GameObject("AgenticFixtureCanvas", typeof(RectTransform));
        holder.layer = source.gameObject.layer;
        holder.transform.SetParent(source.transform.parent, false);
        canvas = holder.AddComponent<Canvas>();

        arrow = Instantiate(source, holder.transform);
        arrow.name = "AgenticFixtureArrow";
        arrow.raycastTarget = false;

        // The target arrow's children include the target's name label, which would show in the copy.
        foreach (Transform child in arrow.transform)
        {
            Destroy(child.gameObject);
        }

        text = Instantiate(TargetText(current), holder.transform);
        text.name = "AgenticFixtureLabel";
        text.raycastTarget = false;
        splitLines.Clear();
        if (splitLabel.Value)
        {
            var hint = new GameObject("AgenticFixtureHint", typeof(RectTransform));
            hint.layer = holder.layer;
            hint.transform.SetParent(holder.transform, false);
            new GameObject(hint.name).transform.SetParent(transform, false);
            foreach (var (name, content, height, shown) in new[]
            {
                ("AgenticFixtureHintFirst", "FIRST PART", 0.60f, true),
                ("AgenticFixtureHintHidden", "HIDDEN", 0.60f, false),
                ("AgenticFixtureHintSecond", "SECOND PART", 0.55f, true),
            })
            {
                var line = Instantiate(text, hint.transform);
                line.name = name;
                line.text = content;
                line.color = WithAlpha(line.color, 1f);
                line.enabled = shown;
                splitLines.Add((line.transform, height));
            }
        }

        state = "";
        Logger.LogInfo("Fixture built its arrow and label on the HUD");
    }

    /// <summary>
    /// Toward the nearest known missile's HUD marker in camera space (x right, y up): the missile while the marker is live,
    /// the HQ's known position once it is outdated; straight down for one dead astern. With no such missile, straight up,
    /// and then the arrow sits above the screen centre instead of on the edge.
    /// </summary>
    static (Vector2 Across, string Pointing) Direction(CombatHUD current)
    {
        var aircraft = current.aircraft;
        var cameras = SceneSingleton<CameraStateManager>.i;
        if (aircraft == null || cameras == null || cameras.mainCamera == null || aircraft.GetMissileWarningSystem() is not { } warning)
        {
            return (Vector2.up, NoMissile);
        }

        float best = float.MaxValue;
        var result = (Vector2.up, NoMissile);
        foreach (var missile in warning.knownMissiles)
        {
            if (missile == null || missile.disabled || !current.TryGetMarker(missile, out var marker))
            {
                continue;
            }

            GlobalPosition shown = missile.GlobalPosition();
            if (marker.outdated && (aircraft.NetworkHQ == null || !aircraft.NetworkHQ.TryGetKnownPosition(missile, out shown)))
            {
                continue;
            }

            float range = FastMath.Distance(aircraft.GlobalPosition(), shown);
            if (range < best)
            {
                best = range;
                var local = cameras.mainCamera.transform.InverseTransformPoint(shown.ToLocalPosition());
                var across = new Vector2(local.x, local.y);
                result = (across.sqrMagnitude > 1e-6f ? across : Vector2.down, "at missile " + missile.persistentID.Id);
            }
        }

        return result;
    }

    static Color WithAlpha(Color color, float alpha)
    {
        color.a = alpha;
        return color;
    }

    sealed class PointerLog : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler
    {
        public BepInEx.Logging.ManualLogSource Log = null!;

        void Write(string what, PointerEventData e)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, e.position, null, out var local);
            Log.LogInfo(FormattableString.Invariant($"Fixture pointer {what} at {e.position.x:0},{e.position.y:0} frame {Time.frameCount} focused {Application.isFocused} local {local.x:0},{local.y:0}"));
        }

        public void OnPointerEnter(PointerEventData e) => Write("enter", e);

        public void OnPointerExit(PointerEventData e) => Write("exit", e);

        public void OnPointerDown(PointerEventData e) => Write("down " + e.button, e);

        public void OnPointerUp(PointerEventData e) => Write("up " + e.button, e);

        public void OnBeginDrag(PointerEventData e) => Write("drag begin", e);

        public void OnDrag(PointerEventData e) => Write("drag", e);

        public void OnEndDrag(PointerEventData e) => Write("drag end", e);

        public void OnScroll(PointerEventData e) => Write($"scroll {e.scrollDelta.y:0.##}", e);
    }
}
