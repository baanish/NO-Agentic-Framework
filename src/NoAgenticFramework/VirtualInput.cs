using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NoAgenticFramework.Shared;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// A virtual keyboard and mouse under UnityEngine.Input, for what reads it: a mod's hotkey, or the EventSystem, whose
/// BaseInput reads the pointer and buttons. Prefixes on Input's getters answer with the framework's keys, pointer and scroll
/// while it drives one and pass through to Unity otherwise, so they work with the game unfocused, where Unity reads no device.
/// A change from the input command shows from the next frame on, so every reader in a frame sees the same state, and a down,
/// an up and a scroll last that one frame, as Unity's do.
/// </summary>
internal static class VirtualInput
{
    /// <summary>Unity's default Input Manager sensitivity for Mouse X, Mouse Y and Mouse ScrollWheel: axis units per pixel or notch.</summary>
    const float AxisPerUnit = 0.1f;

    /// <summary>Each key's (or mouse button's) last down and up frame; Up is int.MaxValue while it is held.</summary>
    static readonly Dictionary<KeyCode, (int Down, int Up)> Keys = new();

    static Vector3? pointer, pointerBefore;
    static Vector2 pointerMove;
    static int pointerFrame = int.MaxValue;
    static float scroll;
    static int scrollFrame = -1;

    public static string Missing = "";

    static int Frame => Time.frameCount;

    /// <summary>A virtual key went down this frame, which InputLock leaves out of human_input.</summary>
    public static bool AnyDown => Keys.Values.Any(k => k.Down == Frame);

    static bool Held(KeyCode key) => Keys.TryGetValue(key, out var k) && k.Down <= Frame && Frame < k.Up;

    /// <summary>A virtual key went down this frame, which the takeover key's check leaves to the owner's own press.</summary>
    public static bool Down(KeyCode key) => Keys.TryGetValue(key, out var k) && k.Down == Frame;

    static bool Up(KeyCode key) => Keys.TryGetValue(key, out var k) && k.Up == Frame;

    static bool Driven => pointer is not null && Frame >= pointerFrame;

    /// <summary>Lets go of every virtual key, the pointer and the scroll, for a person taking the game.</summary>
    public static void Release()
    {
        Keys.Clear();
        pointer = pointerBefore = null;
        pointerFrame = int.MaxValue;
        scrollFrame = -1;
    }

    public static void Patch(Harmony harmony)
    {
        var keyCode = new[] { typeof(KeyCode) };
        var button = new[] { typeof(int) };
        var axis = new[] { typeof(string) };
        var sites = new (MethodBase? Original, string Prefix)[]
        {
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetKey), keyCode), nameof(GetKeyPrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetKeyDown), keyCode), nameof(GetKeyDownPrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetKeyUp), keyCode), nameof(GetKeyUpPrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetMouseButton), button), nameof(GetMouseButtonPrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetMouseButtonDown), button), nameof(GetMouseButtonDownPrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetMouseButtonUp), button), nameof(GetMouseButtonUpPrefix)),
            (AccessTools.DeclaredPropertyGetter(typeof(Input), nameof(Input.anyKey)), nameof(AnyKeyPrefix)),
            (AccessTools.DeclaredPropertyGetter(typeof(Input), nameof(Input.anyKeyDown)), nameof(AnyKeyDownPrefix)),
            (AccessTools.DeclaredPropertyGetter(typeof(Input), nameof(Input.mousePosition)), nameof(MousePositionPrefix)),
            (AccessTools.DeclaredPropertyGetter(typeof(Input), nameof(Input.mouseScrollDelta)), nameof(MouseScrollDeltaPrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetAxis), axis), nameof(GetAxisPrefix)),
            (AccessTools.DeclaredMethod(typeof(Input), nameof(Input.GetAxisRaw), axis), nameof(GetAxisPrefix)),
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
    /// <c>input</c>, exactly one of: <c>key=&lt;KeyCode&gt; press=down|up</c> (a mouse button is Mouse0, Mouse1 and on),
    /// <c>pointer=&lt;x&gt;,&lt;y&gt;</c> in screen pixels from the bottom left, as Input.mousePosition reads, or <c>pointer=off</c>
    /// to give the pointer back, and <c>scroll=&lt;notches&gt;</c>, up positive.
    /// </summary>
    public static Dictionary<string, object?> Command(Dictionary<string, string> args)
    {
        if (Missing.Length > 0)
        {
            return Plugin.Refuse($"{CommandNames.Input} is disabled: {Missing}");
        }

        var given = new[] { CommandArgs.Key, CommandArgs.Pointer, CommandArgs.Scroll }.Where(args.ContainsKey).ToList();
        if (given.Count != 1 || args.ContainsKey(CommandArgs.Press) != given.Contains(CommandArgs.Key))
        {
            return Plugin.Refuse($"{CommandNames.Input} takes exactly one of key=<KeyCode> press=down|up, pointer=<x>,<y>|off, or scroll=<notches>");
        }

        int next = Frame + 1;
        if (args.TryGetValue(CommandArgs.Key, out var name))
        {
            if (!Enum.TryParse(name, true, out KeyCode key) || !Enum.IsDefined(typeof(KeyCode), key) || key == KeyCode.None)
            {
                return Plugin.Refuse($"key={name} is no Unity KeyCode");
            }

            bool held = Keys.TryGetValue(key, out var k) && k.Up == int.MaxValue;
            switch (args[CommandArgs.Press])
            {
                case CommandArgs.Down when held:
                    return Plugin.Refuse($"{key} is already down");
                case CommandArgs.Down:
                    Keys[key] = (next, int.MaxValue);
                    break;
                case CommandArgs.Up when !held:
                    return Plugin.Refuse($"{key} is not down");
                case CommandArgs.Up:
                    Keys[key] = (k.Down, Math.Max(next, k.Down + 1));
                    break;
                default:
                    return Plugin.Refuse($"press={args[CommandArgs.Press]}: down or up");
            }

            return Plugin.Ok((CommandArgs.Key, key.ToString()), (ReplyFields.Frame, Keys[key].Up == int.MaxValue ? Keys[key].Down : Keys[key].Up));
        }

        if (args.TryGetValue(CommandArgs.Pointer, out var at))
        {
            if (at == CommandArgs.ModeOff)
            {
                pointer = pointerBefore = null;
                pointerFrame = int.MaxValue;
                return Plugin.Ok();
            }

            var xy = at.Split(',');
            if (xy.Length != 2 || !float.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                || !float.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
            {
                return Plugin.Refuse($"pointer={at}: <x>,<y> in screen pixels, or off");
            }

            pointerBefore = Driven ? pointer : null;
            var to = new Vector3(x, y, 0f);
            pointerMove = pointerBefore is { } from ? (Vector2)(to - from) : Vector2.zero;
            pointer = to;
            pointerFrame = next;
            return Plugin.Ok((ReplyFields.Frame, next));
        }

        if (!float.TryParse(args[CommandArgs.Scroll], NumberStyles.Float, CultureInfo.InvariantCulture, out float notches) || notches == 0f)
        {
            return Plugin.Refuse($"scroll={args[CommandArgs.Scroll]}: a number of notches other than 0, up positive");
        }

        scroll = notches;
        scrollFrame = next;
        return Plugin.Ok((ReplyFields.Frame, next));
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

    static bool GetMouseButtonPrefix(int __0, ref bool __result) => Answer(Held(KeyCode.Mouse0 + __0), true, ref __result);

    static bool GetMouseButtonDownPrefix(int __0, ref bool __result) => Answer(Down(KeyCode.Mouse0 + __0), true, ref __result);

    static bool GetMouseButtonUpPrefix(int __0, ref bool __result) => Answer(Up(KeyCode.Mouse0 + __0), true, ref __result);

    static bool AnyKeyPrefix(ref bool __result) => Answer(Keys.Keys.Any(Held), true, ref __result);

    static bool AnyKeyDownPrefix(ref bool __result) => Answer(AnyDown, true, ref __result);

    static bool MousePositionPrefix(ref Vector3 __result) =>
        Answer(pointer is not null && (Driven || pointerBefore is not null), Driven ? pointer.GetValueOrDefault() : pointerBefore.GetValueOrDefault(), ref __result);

    static bool MouseScrollDeltaPrefix(ref Vector2 __result) => Answer(scrollFrame == Frame, new Vector2(0f, scroll), ref __result);

    static bool GetAxisPrefix(string __0, ref float __result) => __0 switch
    {
        "Mouse X" => Answer(Driven, pointerFrame == Frame ? pointerMove.x * AxisPerUnit : 0f, ref __result),
        "Mouse Y" => Answer(Driven, pointerFrame == Frame ? pointerMove.y * AxisPerUnit : 0f, ref __result),
        "Mouse ScrollWheel" => Answer(scrollFrame == Frame, scroll * AxisPerUnit, ref __result),
        _ => true,
    };
}
