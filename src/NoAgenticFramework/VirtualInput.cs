using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NoAgenticFramework.Shared;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace NoAgenticFramework;

/// <summary>
/// A virtual keyboard and mouse under UnityEngine.Input, for what reads it, such as a mod's hotkey. Prefixes on Input's getters
/// answer with the framework's keys, pointer and scroll while it drives one and pass through to Unity otherwise, so they work
/// with the game unfocused, where Unity reads no device. A change from the input command shows from the next frame on, so every
/// reader in a frame sees the same state, and a down, an up, a scroll and typed text last that one frame, as Unity's do. The game's UI reads
/// the Input System instead, so while the pointer is driven a virtual Input System mouse carries it to the game's own
/// InputSystemUIInputModule, which sends hover, press, drag and scroll as for a person.
/// </summary>
internal static class VirtualInput
{
    /// <summary>Unity's default Input Manager sensitivity for Mouse X, Mouse Y and Mouse ScrollWheel: axis units per pixel or notch.</summary>
    const float AxisPerUnit = 0.1f;

    /// <summary>Each key's (or mouse button's) last down and up frame; Up is int.MaxValue while it is held.</summary>
    static readonly Dictionary<KeyCode, (int Down, int Up)> Keys = new();

    static Vector3? pointer, pointerBefore;
    static Vector2 pointerMove;
    static (int Frame, Vector2 Move) moveBefore;
    static int pointerFrame = int.MaxValue;
    static int pointerOffFrame = int.MaxValue;
    static float scroll;
    static int scrollFrame = -1;
    static string typed = "";
    static int typedFrame = -1;

    /// <summary>Taps timed in seconds, let go once the game's clock reaches At.</summary>
    static readonly List<(KeyCode[] Codes, float At)> releases = new();

    static (Vector3 From, Vector3 To, KeyCode Button, int Start, float StartTime, int Frames, float Seconds)? dragging;

    /// <summary>Each tap's or drag's keys or button, told in an input_up event once every one has gone up.</summary>
    static readonly List<KeyCode[]> letGo = new();

    /// <summary>A taps= step's keys and the down and up frames of its taps still to set, each set the frame before it goes down.</summary>
    static readonly List<(KeyCode[] Codes, Queue<(int Down, int Up)> Planned)> repeats = new();

    public static string Missing = "";

    static int Frame => Time.frameCount;

    /// <summary>A virtual key went down this frame, which InputLock leaves out of human_input.</summary>
    public static bool AnyDown => Keys.Values.Any(k => k.Down == Frame);

    public static bool Held(KeyCode key) => Keys.TryGetValue(key, out var k) && k.Down <= Frame && Frame < k.Up;

    /// <summary>A virtual key went down this frame, which the takeover key's check leaves to the owner's own press.</summary>
    public static bool Down(KeyCode key) => Keys.TryGetValue(key, out var k) && k.Down == Frame;

    public static bool Up(KeyCode key) => Keys.TryGetValue(key, out var k) && k.Up == Frame;

    static bool Driven => pointer is not null && Frame >= pointerFrame;

    /// <summary>Where the virtual pointer is this frame, or null while the framework drives none.</summary>
    public static Vector3? Pointer => Frame >= pointerOffFrame ? null : Driven ? pointer : pointerBefore;

    /// <summary>
    /// How far the virtual pointer moved this frame, kept when a drag schedules its next step mid-frame, so a mod reading the mouse
    /// axes after the plugin's Update sees the same movement as one reading before it.
    /// </summary>
    static Vector2 Moved => pointerFrame == Frame ? pointerMove : moveBefore.Frame == Frame ? moveBefore.Move : Vector2.zero;

    public static Vector2? Scroll => scrollFrame == Frame ? new Vector2(0f, scroll) : null;

    /// <summary>Lets go of every virtual key, the pointer and the scroll, for a person taking the game.</summary>
    public static void Release()
    {
        Keys.Clear();
        releases.Clear();
        letGo.Clear();
        repeats.Clear();
        ReleasePointer();
        scrollFrame = typedFrame = -1;
    }

    /// <summary>Gives the pointer back: removes the virtual mouse, so it is never the game's mouse after, and restores the cursor lock.</summary>
    static void ReleasePointer()
    {
        pointer = pointerBefore = null;
        pointerFrame = pointerOffFrame = int.MaxValue;
        dragging = null;
        if (mouse is null)
        {
            return;
        }

        InputSystem.RemoveDevice(mouse);
        mouse = null;
        foreach (var real in realMice.Where(m => m.added))
        {
            InputSystem.EnableDevice(real);
        }

        realMice.Clear();
        Cursor.lockState = lockBefore;
    }

    public static void Patch(Harmony harmony)
    {
        var keyCode = new[] { typeof(KeyCode) };
        var button = new[] { typeof(int) };
        var name = new[] { typeof(string) };
        var sites = new (MethodBase? Original, string Prefix)[]
        {
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetKey), keyCode), nameof(GetKeyPrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetKeyDown), keyCode), nameof(GetKeyDownPrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetKeyUp), keyCode), nameof(GetKeyUpPrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetKey), name), nameof(GetKeyNamePrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetKeyDown), name), nameof(GetKeyDownNamePrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetKeyUp), name), nameof(GetKeyUpNamePrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetMouseButton), button), nameof(GetMouseButtonPrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetMouseButtonDown), button), nameof(GetMouseButtonDownPrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetMouseButtonUp), button), nameof(GetMouseButtonUpPrefix)),
            (AccessTools.DeclaredPropertyGetter(typeof(Input), nameof(Input.anyKey)), nameof(AnyKeyPrefix)),
            (AccessTools.DeclaredPropertyGetter(typeof(Input), nameof(Input.anyKeyDown)), nameof(AnyKeyDownPrefix)),
            (AccessTools.DeclaredPropertyGetter(typeof(Input), nameof(Input.mousePosition)), nameof(MousePositionPrefix)),
            (AccessTools.DeclaredPropertyGetter(typeof(Input), nameof(Input.mouseScrollDelta)), nameof(MouseScrollDeltaPrefix)),
            (AccessTools.DeclaredPropertyGetter(typeof(Input), nameof(Input.inputString)), nameof(InputStringPrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetAxis), name), nameof(GetAxisPrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetAxisRaw), name), nameof(GetAxisPrefix)),
            (AccessTools.DeclaredMethod(typeof(EventSystem), "Update"), nameof(EventSystemUpdatePrefix)),
        };
        var originals = sites.Select(s => s.Original).ToArray();
        Missing = Plugin.PatchSite(harmony, CommandNames.Input, () =>
        {
            foreach (var (original, prefix) in sites)
            {
                harmony.Patch(original ?? throw new MissingMethodException(nameof(Input), prefix), prefix: new HarmonyMethod(typeof(VirtualInput), prefix));
            }
        }, originals);
    }

    /// <summary>
    /// <c>input</c>, one action a step (<see cref="InputRules"/>): a key combo or mouse button pressed down, up or tapped, a
    /// pointer move or <c>pointer=off</c> to give the pointer back, a drag with a button held from one place to another, a scroll
    /// in notches, up positive, or text typed through Input.inputString or into the selected field. A place in pixels is from the bottom left, as
    /// Input.mousePosition reads; a place by name is the centre of that UI graphic, as act click aims. A pointer move or
    /// pointer=off waits for a mouse button already due to go up, and is refused while a seconds= tap holds one, since a button
    /// let go after the pointer left its place, or after the virtual mouse is gone, releases somewhere else and the UI sends no click.
    /// </summary>
    public static Dictionary<string, object?> Command(Dictionary<string, string> args)
    {
        if (Missing.Length > 0)
        {
            return Plugin.Refuse($"{CommandNames.Input} is disabled: {Missing}");
        }

        if (InputRules.ArgsError(args) is { } wrong)
        {
            return Plugin.Refuse(wrong);
        }

        int next = Frame + 1;
        if (args.TryGetValue(CommandArgs.Text, out var text))
        {
            if (args.TryGetValue(CommandArgs.Field, out var field))
            {
                return TypeIntoField(field, text);
            }

            typed = text;
            typedFrame = next;
            return Plugin.Ok((ReplyFields.Frame, next));
        }

        if (args.TryGetValue(CommandArgs.Scroll, out var notches))
        {
            float value = float.Parse(notches, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (scrollFrame >= Frame)
            {
                return Plugin.Refuse("the last scroll has not been read yet; wait for it, as a check with a within does");
            }

            bool zoomView = false;
            if (InputController.Missing.Length == 0 && InputController.Scroll(value, out zoomView) is { } why)
            {
                return Plugin.Refuse(why);
            }

            scroll = value;
            scrollFrame = next;
            return Plugin.Ok((ReplyFields.Frame, next), (ReplyFields.ZoomView, zoomView));
        }

        if (args.TryGetValue(CommandArgs.Pointer, out var at))
        {
            if (at == CommandArgs.ModeOff && dragging is { } d)
            {
                Keys[d.Button] = (Keys[d.Button].Down, Math.Max(next, Keys[d.Button].Down + 1));
                ReleasePointer();
                return Plugin.Ok();
            }

            var to = Vector3.zero;
            if (at != CommandArgs.ModeOff && Place(args, CommandArgs.Pointer, CommandArgs.Anchor, out to) is { } unplaced)
            {
                return Plugin.Refuse(unplaced);
            }

            if (releases.SelectMany(r => r.Codes).Where(k => IsMouseButton(k) && UpFrame(k) == int.MaxValue).Select(k => (KeyCode?)k).FirstOrDefault() is { } held)
            {
                return Plugin.Refuse($"pointer={at}: {held} is still down from a seconds= tap and would let go somewhere else; wait for the tap to end, or tap with frames=, which pointer= waits out");
            }

            if (repeats.SelectMany(r => r.Codes).Where(IsMouseButton).Select(k => (KeyCode?)k).FirstOrDefault() is { } tapping)
            {
                return Plugin.Refuse($"pointer={at}: {tapping} has taps still to come and would press somewhere else; wait for its input_up");
            }

            int moveFrame = InputRules.PointerFrame(Frame, Keys.Where(k => IsMouseButton(k.Key)).Select(k => k.Value.Up));
            if (at == CommandArgs.ModeOff)
            {
                pointerOffFrame = moveFrame;
            }
            else
            {
                Move(to, moveFrame);
            }

            return Plugin.Ok((ReplyFields.Frame, moveFrame));
        }

        var (frames, seconds) = (args.TryGetValue(CommandArgs.Frames, out var f) ? int.Parse(f, CultureInfo.InvariantCulture) : 0,
            args.TryGetValue(CommandArgs.Seconds, out var s) ? float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture) : 0f);
        if (args.ContainsKey(CommandArgs.Drag))
        {
            var button = KeyCode.Mouse0 + Array.IndexOf(InputRules.Buttons, args.TryGetValue(CommandArgs.Button, out var b) ? b : InputRules.Buttons[0]);
            if (Place(args, CommandArgs.From, CommandArgs.FromAnchor, out var from) is { } noStart)
            {
                return Plugin.Refuse(noStart);
            }

            if (Place(args, CommandArgs.Drag, CommandArgs.Anchor, out var end) is { } noEnd)
            {
                return Plugin.Refuse(noEnd);
            }

            if (dragging is not null)
            {
                return Plugin.Refuse("a drag is still running");
            }

            if (repeats.SelectMany(r => r.Codes).Where(IsMouseButton).Select(k => (KeyCode?)k).FirstOrDefault() is { } tapping)
            {
                return Plugin.Refuse($"drag={args[CommandArgs.Drag]}: {tapping} has taps still to come and would press somewhere else; wait for its input_up");
            }

            if (UpFrame(button) > Frame)
            {
                return Plugin.Refuse($"{button} is already down");
            }

            Move(from, next);
            Keys[button] = (next, int.MaxValue);
            dragging = (from, end, button, next, Time.time, frames, seconds);
            letGo.Add(new[] { button });
            return Plugin.Ok((ReplyFields.Frame, next));
        }

        var keys = new List<KeyCode>();
        foreach (string name in args.TryGetValue(CommandArgs.Key, out var combo) ? InputRules.KeyNames(combo) : new[] { "Mouse" + Array.IndexOf(InputRules.Buttons, args[CommandArgs.Button]) })
        {
            if (!Enum.TryParse(name, true, out KeyCode key) || !Enum.IsDefined(typeof(KeyCode), key) || key == KeyCode.None)
            {
                return Plugin.Refuse($"key={name} is no Unity KeyCode");
            }

            keys.Add(key);
        }

        if (keys.Where(k => repeats.Any(r => r.Codes.Contains(k))).Select(k => (KeyCode?)k).FirstOrDefault() is { } repeating)
        {
            return Plugin.Refuse($"{repeating} has taps still to come; wait for its input_up");
        }

        bool up = args[CommandArgs.Press] == CommandArgs.Up;
        if (keys.Where(k => up ? UpFrame(k) != int.MaxValue : UpFrame(k) > Frame).Select(k => (KeyCode?)k).FirstOrDefault() is { } stuck)
        {
            return Plugin.Refuse(up ? $"{stuck} is not down" : $"{stuck} is already down");
        }

        var taps = new Queue<(int Down, int Up)>(args.TryGetValue(CommandArgs.Taps, out var n)
            ? InputRules.TapFrames(next, frames, int.Parse(n, CultureInfo.InvariantCulture), int.Parse(args[CommandArgs.Gap], CultureInfo.InvariantCulture))
            : new[] { (next, frames > 0 ? next + frames : int.MaxValue) });
        var first = taps.Dequeue();
        foreach (var key in keys)
        {
            Keys[key] = up ? (Keys[key].Down, Math.Max(next, Keys[key].Down + 1)) : first;
        }

        if (seconds > 0f)
        {
            releases.Add((keys.ToArray(), Time.time + seconds));
        }

        if (taps.Count > 0)
        {
            repeats.Add((keys.ToArray(), taps));
        }
        else if (args[CommandArgs.Press] == CommandArgs.Tap)
        {
            letGo.Add(keys.ToArray());
        }

        return Plugin.Ok((CommandArgs.Key, string.Join("+", keys)), (ReplyFields.Frame, up ? Keys[keys[0]].Up : next));
    }

    static Dictionary<string, object?> TypeIntoField(string name, string text)
    {
        var events = EventSystem.current;
        var selected = events == null ? null : events.currentSelectedGameObject;
        if (selected == null || selected.name != name)
        {
            return Plugin.Refuse($"field={name}: select this input field first with act click");
        }

        var tmp = selected.GetComponent<TMPro.TMP_InputField>();
        var legacy = selected.GetComponent<UnityEngine.UI.InputField>();
        var key = new Event { type = EventType.KeyDown };
        foreach (char c in text)
        {
            if (events == null || selected == null || events.currentSelectedGameObject != selected)
            {
                return Plugin.Refuse($"field={name}: lost selection while typing");
            }

            key.character = c;
            if (tmp != null && tmp.isFocused && tmp.isActiveAndEnabled && tmp.IsInteractable() && !tmp.readOnly)
            {
                tmp.ProcessEvent(key);
                tmp.ForceLabelUpdate();
            }
            else if (legacy != null && legacy.isFocused && legacy.isActiveAndEnabled && legacy.IsInteractable() && !legacy.readOnly)
            {
                legacy.ProcessEvent(key);
                legacy.ForceLabelUpdate();
            }
            else
            {
                return Plugin.Refuse($"field={name}: expected a focused, editable TMP_InputField or InputField");
            }
        }

        return Plugin.Ok((ReplyFields.Frame, Frame));
    }

    /// <summary>The frame a key or mouse button last went or goes up: int.MaxValue while it is held, -1 for one never pressed.</summary>
    static int UpFrame(KeyCode key) => Keys.TryGetValue(key, out var k) ? k.Up : -1;

    static bool IsMouseButton(KeyCode key) => key is >= KeyCode.Mouse0 and <= KeyCode.Mouse6;

    /// <summary>
    /// A place as screen pixels, a unit's icon on the open full map, or a point on the active UI graphic it names. A unit's
    /// icon is where its image is now, since the full map's canvas draws in screen pixels.
    /// </summary>
    static string? Place(Dictionary<string, string> args, string arg, string anchorArg, out Vector3 to)
    {
        string at = args[arg];
        to = default;
        if (InputRules.Pixels(at) is { } xy)
        {
            to = new Vector3(xy.X, xy.Y, 0f);
            return null;
        }

        if (InputRules.MapIconUnit(at) is { } name)
        {
            var unit = name == CommandArgs.Own ? (GameManager.GetLocalAircraft(out var own) ? own : null) : GameAi.LiveUnit(name);
            if (unit == null || unit.disabled)
            {
                return $"{arg}={at}: {name} is not a live unit's UniqueName (own is the player)";
            }

            if (!DynamicMap.mapMaximized)
            {
                return $"{arg}={at}: the full map is closed (act map=open opens it)";
            }

            if (!DynamicMap.TryGetMapIcon(unit, out var icon) || !icon.isActiveAndEnabled || icon.iconImage == null || !icon.iconImage.enabled)
            {
                return $"{arg}={at}: {name} has no icon on the player's map";
            }

            var root = icon.iconImage.canvas.rootCanvas;
            to = RectTransformUtility.WorldToScreenPoint(root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera, icon.iconImage.transform.position);
            if (to.x < 0 || to.y < 0 || to.x > Screen.width || to.y > Screen.height)
            {
                return $"{arg}={at}: {name}'s icon is off the screen at {to.x:0},{to.y:0}";
            }

            return null;
        }

        var anchor = args.TryGetValue(anchorArg, out var value) ? InputRules.AnchorFractions(value) : null;
        if (Act.Aim(arg, at, out var aimed, out _, anchor) is { } refused)
        {
            return refused;
        }

        to = aimed.position;
        return null;
    }

    /// <summary>Puts the virtual pointer at <paramref name="to"/> from <paramref name="frame"/> on, where it was until then.</summary>
    static void Move(Vector3 to, int frame)
    {
        moveBefore = (pointerFrame, pointerMove);
        pointerBefore = Pointer;
        pointerMove = pointerBefore is { } from ? (Vector2)(to - from) : Vector2.zero;
        pointer = to;
        pointerFrame = frame;
        pointerOffFrame = int.MaxValue;
    }

    /// <summary>
    /// Each frame, from the plugin's Update: gives the pointer back once a pointer=off's frame comes, lets go of a tap timed in
    /// seconds once its sim time is up, moves a drag on toward its end, letting go of its button the frame after the pointer reaches it,
    /// sets a taps= step's next tap the frame before it goes down, and writes input_up for a tap or a drag the frame after its last
    /// key or button went up (a taps= step's last tap's), so its step ends with the release frame whole behind it.
    /// </summary>
    public static void Tick(Trace trace)
    {
        foreach (var (codes, rest) in repeats.Where(r => r.Planned.Peek().Down <= Frame + 1).ToList())
        {
            var tap = rest.Dequeue();
            foreach (var key in codes)
            {
                Keys[key] = tap;
            }

            if (rest.Count == 0)
            {
                repeats.RemoveAll(r => r.Codes == codes);
                letGo.Add(codes);
            }
        }

        foreach (var codes in letGo.Where(c => c.All(k => UpFrame(k) < Frame)).ToList())
        {
            trace.Event(EventNames.InputUp, (EventFields.Key, string.Join("+", codes)));
            letGo.Remove(codes);
        }

        int next = Frame + 1;
        if (Frame >= pointerOffFrame)
        {
            ReleasePointer();
        }

        foreach (var release in releases.Where(r => Time.time >= r.At).ToList())
        {
            foreach (var key in release.Codes.Where(k => UpFrame(k) == int.MaxValue))
            {
                Keys[key] = (Keys[key].Down, Math.Max(next, Keys[key].Down + 1));
            }

            releases.Remove(release);
        }

        if (dragging is not { } d)
        {
            return;
        }

        float done = d.Frames > 0 ? (float)(next - d.Start) / d.Frames : (Time.time - d.StartTime) / d.Seconds;
        Move(Vector3.Lerp(d.From, d.To, done), next);
        if (done >= 1f)
        {
            Keys[d.Button] = (Keys[d.Button].Down, next + 1);
            dragging = null;
        }
    }

    static bool Answer<T>(bool virtualState, T value, ref T __result)
    {
        if (!virtualState)
        {
            return true;
        }

        __result = value;
        return false;
    }

    static bool GetKeyPrefix(KeyCode __0, ref bool __result) => Answer(Held(__0), true, ref __result);

    static bool GetKeyDownPrefix(KeyCode __0, ref bool __result) => Answer(Down(__0), true, ref __result);

    static bool GetKeyUpPrefix(KeyCode __0, ref bool __result) => Answer(Up(__0), true, ref __result);

    /// <summary>The key a by-name read such as Input.GetKey("left shift") names, while the framework holds any key.</summary>
    static KeyCode? Named(string name) => Keys.Count > 0 && Enum.TryParse(InputRules.KeyCodeName(name), true, out KeyCode key) ? key : null;

    static bool GetKeyNamePrefix(string __0, ref bool __result) => Answer(Named(__0) is { } key && Held(key), true, ref __result);

    static bool GetKeyDownNamePrefix(string __0, ref bool __result) => Answer(Named(__0) is { } key && Down(key), true, ref __result);

    static bool GetKeyUpNamePrefix(string __0, ref bool __result) => Answer(Named(__0) is { } key && Up(key), true, ref __result);

    static bool InputStringPrefix(ref string __result) => Answer(typedFrame == Frame, typed, ref __result);

    static bool GetMouseButtonPrefix(int __0, ref bool __result) => Answer(Held(KeyCode.Mouse0 + __0), true, ref __result);

    static bool GetMouseButtonDownPrefix(int __0, ref bool __result) => Answer(Down(KeyCode.Mouse0 + __0), true, ref __result);

    static bool GetMouseButtonUpPrefix(int __0, ref bool __result) => Answer(Up(KeyCode.Mouse0 + __0), true, ref __result);

    static bool AnyKeyPrefix(ref bool __result) => Answer(Keys.Keys.Any(Held), true, ref __result);

    static bool AnyKeyDownPrefix(ref bool __result) => Answer(AnyDown, true, ref __result);

    static bool MousePositionPrefix(ref Vector3 __result) => Answer(Pointer is not null, Pointer.GetValueOrDefault(), ref __result);

    static bool MouseScrollDeltaPrefix(ref Vector2 __result) => Answer(Scroll is not null, Scroll.GetValueOrDefault(), ref __result);

    static bool GetAxisPrefix(string __0, ref float __result) => __0 switch
    {
        "Mouse X" => Answer(Pointer is not null, Moved.x * AxisPerUnit, ref __result),
        "Mouse Y" => Answer(Pointer is not null, Moved.y * AxisPerUnit, ref __result),
        "Mouse ScrollWheel" => Answer(scrollFrame == Frame, scroll * AxisPerUnit, ref __result),
        _ => true,
    };

    /// <summary>
    /// What one notch of a real wheel adds to the Input System mouse's scroll on Windows: 1 when the game's input settings
    /// normalise the wheel (UniformAcrossAllPlatforms, the default of Input System 1.20 on Unity 6), or the platform's own
    /// WHEEL_DELTA of 120 when they keep its range, as Input System 1.14 on Unity 2022.3 did; the UI module's
    /// scrollDeltaPerTick is tuned to whichever the game ships.
    /// </summary>
    static float WheelDeltaPerNotch => InputSystem.settings.scrollDeltaBehavior == InputSettings.ScrollDeltaBehavior.UniformAcrossAllPlatforms ? 1f : 120f;

    static Mouse? mouse;
    static readonly List<Mouse> realMice = new();
    static CursorLockMode lockBefore;
    static bool focusForced;
    static int mouseFrame = -1;

    /// <summary>
    /// Before each EventSystem's update: while the pointer is driven, a virtual Input System mouse holds the pointer, buttons and
    /// scroll, written to its state directly since the game's event queue drops events while unfocused, the EventSystem counts as
    /// focused, and the cursor is unlocked, since the UI module puts a locked cursor's pointer off screen and starts no drag.
    /// The real mice are disabled meanwhile, since the UI module shares one pointer among every mouse, so the slightest move of
    /// the PC's own mouse would take the pointer to the real cursor, unfocused, until the virtual pointer next moves.
    /// Once the pointer is let go, the focus is the game window's again and the real mice are enabled.
    /// </summary>
    static void EventSystemUpdatePrefix(ref bool ___m_HasFocus)
    {
        if (Frame >= pointerOffFrame)
        {
            ReleasePointer();
        }

        if (Pointer is not { } at)
        {
            if (focusForced)
            {
                ___m_HasFocus = Application.isFocused;
                focusForced = false;
            }

            return;
        }

        ___m_HasFocus = focusForced = true;
        if (mouse is null)
        {
            lockBefore = Cursor.lockState;
        }

        Cursor.lockState = CursorLockMode.None;
        if (mouseFrame == Frame)
        {
            return;
        }

        mouseFrame = Frame;
        mouse ??= InputSystem.AddDevice<Mouse>("AgenticMouse");
        if (!mouse.enabled)
        {
            InputSystem.EnableDevice(mouse);
        }

        foreach (var real in InputSystem.devices.OfType<Mouse>().Where(m => m != mouse && m.enabled).ToList())
        {
            InputSystem.DisableDevice(real);
            realMice.Add(real);
        }

        var state = new MouseState { position = at, scroll = (Scroll ?? Vector2.zero) * WheelDeltaPerNotch };
        foreach (var (key, button) in new[] { (KeyCode.Mouse0, MouseButton.Left), (KeyCode.Mouse1, MouseButton.Right), (KeyCode.Mouse2, MouseButton.Middle) })
        {
            if (Held(key))
            {
                state = state.WithButton(button);
            }
        }

        InputState.Change(mouse, state);
    }
}
