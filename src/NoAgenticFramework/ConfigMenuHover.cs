using System;
using System.Reflection;
using HarmonyLib;
using NoAgenticFramework.Shared;
using UnityEngine;

namespace NoAgenticFramework;

internal static class ConfigMenuHover
{
    static PropertyInfo displayName = null!, hidden = null!, description = null!, visibleRect = null!;
    static string? target;
    static (int Frame, Vector2 ScreenPoint, string Text)? tooltip;

    public static void Release()
    {
        target = null;
        tooltip = null;
    }

    public static bool Set(Type manager, string? name)
    {
        if (name != null && displayName == null)
        {
            var label = AccessTools.Method(manager, "DrawSettingName");
            var draw = AccessTools.Method(manager, "DrawTooltip");
            if (label?.GetParameters() is not [{ ParameterType: var setting }] || draw == null
                || setting.GetProperty("DispName") is not { CanRead: true } property
                || setting.GetProperty("HideSettingName") is not { CanRead: true } hide
                || setting.GetProperty("Description") is not { CanRead: true } text
                || typeof(GUI).Assembly.GetType("UnityEngine.GUIClip")?.GetProperty("visibleRect", BindingFlags.NonPublic | BindingFlags.Static) is not { } clip)
            {
                return false;
            }

            var harmony = new Harmony(Protocol.PluginGuid);
            if (Plugin.PatchSite(harmony, "config_menu hover", () =>
            {
                harmony.Patch(label, postfix: new HarmonyMethod(typeof(ConfigMenuHover), nameof(AfterLabel)));
                harmony.Patch(draw, new HarmonyMethod(typeof(ConfigMenuHover), nameof(BeforeTooltip)), new HarmonyMethod(typeof(ConfigMenuHover), nameof(AfterTooltip)));
            }, label, draw) != "") return false;
            displayName = property;
            hidden = hide;
            description = text;
            visibleRect = clip;
        }

        Release();
        target = name;
        return true;
    }

    static void AfterLabel(object __0)
    {
        if (target == null || Event.current.type != EventType.Repaint || tooltip?.Frame == Time.frameCount
            || (displayName.GetValue(__0) as string)?.TrimStart('!') != target || hidden.GetValue(__0) is true) return;

        var label = GUILayoutUtility.GetLastRect();
        var clip = (Rect)visibleRect.GetValue(null);
        if (!label.Overlaps(clip)) return;

        var visible = Rect.MinMaxRect(Math.Max(label.xMin, clip.xMin), Math.Max(label.yMin, clip.yMin),
            Math.Min(label.xMax, clip.xMax), Math.Min(label.yMax, clip.yMax));
        tooltip = (Time.frameCount, GUIUtility.GUIToScreenPoint(visible.center), description.GetValue(__0) as string ?? "");
    }

    static void BeforeTooltip(out (Vector2 Pointer, string Text)? __state)
    {
        __state = null;
        if (target == null || Event.current.type != EventType.Repaint) return;

        __state = (Event.current.mousePosition, GUI.tooltip);
        if (tooltip is { } match && match.Frame == Time.frameCount)
        {
            Event.current.mousePosition = GUIUtility.ScreenToGUIPoint(match.ScreenPoint);
            GUI.tooltip = match.Text;
        }
        else GUI.tooltip = "";
        tooltip = null;
    }

    static void AfterTooltip((Vector2 Pointer, string Text)? __state)
    {
        if (__state is not { } saved) return;
        Event.current.mousePosition = saved.Pointer;
        GUI.tooltip = saved.Text;
    }
}
