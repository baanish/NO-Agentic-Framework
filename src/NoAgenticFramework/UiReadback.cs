using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json;
using NoAgenticFramework.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using F = NoAgenticFramework.Shared.SampleFields;
using Measured = (bool Visible, bool Canvas, bool Culled, double Alpha, double X, double Y, double W, double H, double RotDeg);
using Rules = NoAgenticFramework.Shared.ObservationRules;

namespace NoAgenticFramework;

/// <summary>
/// UI readback (decision 6): for each watched GameObject name, every instance whose Graphic is enabled and active in the
/// hierarchy, with whether it can be seen (<see cref="Rules.UiVisible"/>). Instances are found through the CanvasRenderers on
/// active GameObjects: every Graphic has one, and a native type is found without scanning every script. Names are what cost,
/// so a renderer's name is read when it first appears, again over its first <see cref="RenameGraceS"/> (a mod may rename a
/// clone a frame after making it), every sample while it carries a watched name, and once every
/// <see cref="UiNameSweep.PeriodS"/> by a sweep that reads a slice of the renderers each sample. The cost shows in the
/// sample's sample_ms.
/// </summary>
internal sealed class UiReadback
{
    /// <summary>The ui command lists at most this many graphics, inside the command server's 131,027-byte response cap.</summary>
    const int MaxListed = 250;

    /// <summary>Seconds after a renderer first appears during which its name is read again every sample.</summary>
    const float RenameGraceS = 1f;

    /// <summary>TMP_Text's internal TextInputSources, by number: the text was last set by the number form of SetText, or by SetText(StringBuilder) or a char array.</summary>
    const int FromSetText = 1, FromSetTextArray = 2;

    static readonly AccessTools.FieldRef<TMP_Text, int> InputSource = AccessTools.FieldRefAccess<TMP_Text, int>("m_inputSource");
    static readonly AccessTools.FieldRef<TMP_Text, bool> StringDirty = AccessTools.FieldRefAccess<TMP_Text, bool>("m_IsTextBackingStringDirty");

    readonly Dictionary<string, List<Graphic>> watched = new();
    readonly HashSet<string> watchedContainers = new();
    readonly List<Graphic> descendants = new();
    readonly List<string> textParts = new();
    readonly List<Canvas> canvases = new();
    readonly List<CanvasGroup> groups = new();
    readonly Vector3[] corners = new Vector3[4];
    readonly Vector2[] onScreen = new Vector2[4];

    /// <summary>Each CanvasRenderer's GameObject name as last read, by instance id, with the realtime it first appeared and the realtime the name was read; swapped every full pass.</summary>
    Dictionary<int, (string Name, float Since, float ReadAt)> rendererNames = new(), nextNames = new();

    /// <summary>The renderers the last full pass found, in the order the search gave them.</summary>
    CanvasRenderer[] scanned = new CanvasRenderer[0];

    /// <summary>The renderers still in their <see cref="RenameGraceS"/>, whose names every sample reads again.</summary>
    readonly List<(CanvasRenderer Renderer, int Id, float Since)> recent = new();

    readonly UiNameSweep sweep = new();

    /// <summary>A watch landed: the next sample reads every renderer's name.</summary>
    bool readAll = true;

    /// <summary>
    /// <c>watch</c>: adds names to the readback and answers each watched name with how many scene Graphics carry it, inactive
    /// ones included. A name none carries is refused and nothing is added (<see cref="Rules.WatchRefusal"/>), unless
    /// <paramref name="absentOk"/>: then it is listed with no instances until a Graphic carrying it appears.
    /// </summary>
    public Dictionary<string, object?> Watch(IReadOnlyList<string> names, bool absentOk, bool container)
    {
        if (names.FirstOrDefault(n => container ? watched.ContainsKey(n) : watchedContainers.Contains(n)) is { } conflict)
        {
            return Plugin.Refuse($"\"{conflict}\" is already watched with {(container ? CommandArgs.Ui : CommandArgs.UiContainer)}");
        }

        var all = !container || watched.Count > 0
            ? UnityEngine.Object.FindObjectsByType<Graphic>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID).Select(g => g.gameObject.name).ToList()
            : new List<string>();
        var containerNames = container ? watchedContainers.Concat(names).ToHashSet() : watchedContainers;
        var containers = FindContainers(containerNames, FindObjectsInactive.Include).Select(t => t.name).ToList();
        if (container)
        {
            if (!absentOk && names.FirstOrDefault(n => !containers.Contains(n)) is { } missing)
            {
                return Plugin.Refuse($"no GameObject under a Canvas is named {missing}. Use a parent name from call ui's path, or set {CommandArgs.AbsentOk}=true if it may appear later");
            }

            watchedContainers.UnionWith(names);
        }
        else
        {
            if (Rules.WatchRefusal(names, all, absentOk) is { } refused)
            {
                return Plugin.Refuse(refused);
            }

            foreach (var name in names.Where(n => !watched.ContainsKey(n)))
            {
                watched[name] = new List<Graphic>();
            }

            readAll = true;
        }

        return Plugin.Ok((ReplyFields.Ui, watched.Keys.Concat(watchedContainers)
            .ToDictionary(n => n, n => (watchedContainers.Contains(n) ? containers : all).Count(a => a == n))));
    }

    /// <summary>
    /// <c>ui</c>: every Graphic under an active canvas whose name holds <paramref name="filter"/>, with its path from the scene
    /// root and whether it can be seen now, by path; at most <see cref="MaxListed"/>, with how many more matched.
    /// </summary>
    public Dictionary<string, object?> List(string filter)
    {
        double screenW = Screen.width, screenH = Screen.height;
        var graphics = new List<(string Name, string Path, bool Visible)>();
        foreach (var g in UnityEngine.Object.FindObjectsByType<Graphic>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID))
        {
            g.GetComponentsInParent(true, canvases);
            if (canvases.Count > 0 && canvases[canvases.Count - 1].isActiveAndEnabled)
            {
                graphics.Add((g.gameObject.name, PathOf(g.transform), Measure(g, screenW, screenH).Visible));
            }
        }

        var (listed, more) = Rules.UiListing(graphics, filter, MaxListed);
        return Plugin.Ok(
            (ReplyFields.Graphics, listed.Select(l => new Dictionary<string, object> { [ReplyFields.Name] = l.Name, [ReplyFields.Path] = l.Path, [F.Visible] = l.Visible }).ToList()),
            (ReplyFields.More, more));
    }

    /// <summary>The sample's <c>screen</c> and <c>ui</c> groups: per watched name, every listed instance.</summary>
    public void Write(JsonTextWriter w)
    {
        double screenW = Screen.width, screenH = Screen.height;
        w.WritePropertyName(F.Screen);
        w.WriteStartObject();
        Observation.Field(w, F.WPx, screenW);
        Observation.Field(w, F.HPx, screenH);
        w.WriteEndObject();
        if (watched.Count > 0)
        {
            Collect();
        }

        w.WritePropertyName(F.Ui);
        w.WriteStartObject();
        foreach (var named in watched)
        {
            w.WritePropertyName(named.Key);
            w.WriteStartArray();
            foreach (var g in named.Value)
            {
                if (g.enabled && g.gameObject.activeInHierarchy)
                {
                    WriteInstance(w, g, screenW, screenH);
                }
            }

            w.WriteEndArray();
        }

        if (watchedContainers.Count > 0)
        {
            var containers = FindContainers(watchedContainers, FindObjectsInactive.Exclude).ToLookup(t => t.name);
            foreach (var name in watchedContainers)
            {
                w.WritePropertyName(name);
                w.WriteStartArray();
                foreach (var container in containers[name])
                {
                    WriteContainer(w, container, screenW, screenH);
                }

                w.WriteEndArray();
            }
        }

        w.WriteEndObject();
    }

    static IEnumerable<Transform> FindContainers(HashSet<string> names, FindObjectsInactive inactive) =>
        names.Count == 0 ? Array.Empty<Transform>()
            : UnityEngine.Object.FindObjectsByType<Transform>(inactive, FindObjectsSortMode.None)
                .Where(t => names.Contains(t.name) && t.GetComponentInParent<Canvas>(true) != null);

    void WriteContainer(JsonTextWriter w, Transform container, double screenW, double screenH)
    {
        container.GetComponentsInChildren(false, descendants);
        textParts.Clear();
        foreach (var graphic in descendants)
        {
            if (graphic.transform != container && ReadText(graphic) is { Length: > 0 } text && Measure(graphic, screenW, screenH).Visible)
            {
                textParts.Add(text);
            }
        }

        string combined = Rules.JoinUiText(textParts);
        w.WriteStartObject();
        Observation.Field(w, F.Visible, combined.Length > 0);
        Observation.Field(w, F.Text, combined);
        w.WriteEndObject();
    }

    /// <summary>Fills each watched name's list with the Graphics on active GameObjects that carry it now (the class summary says how names are read).</summary>
    void Collect()
    {
        var renderers = UnityEngine.Object.FindObjectsByType<CanvasRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        float now = Time.realtimeSinceStartup;
        if (!readAll && SameAsScanned(renderers))
        {
            foreach (var named in watched)
            {
                named.Value.RemoveAll(g => g == null || g.gameObject.name != named.Key);
            }

            recent.RemoveAll(r => now - r.Since >= RenameGraceS);
            foreach (var (renderer, id, since) in recent)
            {
                ReadName(renderer, id, since, now);
            }

            var (start, count) = sweep.Next(scanned.Length, now);
            for (int k = 0; k < count; k++)
            {
                var renderer = scanned[(start + k) % scanned.Length];
                int id = renderer.GetInstanceID();
                ReadName(renderer, id, rendererNames[id].Since, now);
            }

            return;
        }

        foreach (var list in watched.Values)
        {
            list.Clear();
        }

        // What the first sample finds was there at the watch, which read its names; only what appears after needs the grace.
        float firstSeen = rendererNames.Count == 0 ? now - RenameGraceS : now;
        var slice = sweep.Next(renderers.Length, now);
        nextNames.Clear();
        recent.Clear();
        for (int i = 0; i < renderers.Length; i++)
        {
            var renderer = renderers[i];
            int id = renderer.GetInstanceID();
            bool fresh = !rendererNames.TryGetValue(id, out var known);

            // The sweep's slice is by position, which a changed list shifts, so a name read longer ago than its period is read too.
            if (fresh || readAll || now - known.Since < RenameGraceS || watched.ContainsKey(known.Name)
                || UiNameSweep.Covers(slice, i, renderers.Length) || now - known.ReadAt >= UiNameSweep.PeriodS)
            {
                known = (renderer.gameObject.name, fresh ? firstSeen : known.Since, now);
            }

            nextNames[id] = known;
            if (now - known.Since < RenameGraceS)
            {
                recent.Add((renderer, id, known.Since));
            }

            if (watched.TryGetValue(known.Name, out var list) && renderer.TryGetComponent<Graphic>(out var graphic))
            {
                list.Add(graphic);
            }
        }

        (rendererNames, nextNames) = (nextNames, rendererNames);
        scanned = renderers;
        readAll = false;
    }

    /// <summary>Reads one renderer's name again and lists its Graphic under that name if it is watched and not listed yet.</summary>
    void ReadName(CanvasRenderer renderer, int id, float since, float now)
    {
        string name = renderer.gameObject.name;
        rendererNames[id] = (name, since, now);
        if (watched.TryGetValue(name, out var list) && renderer.TryGetComponent<Graphic>(out var graphic) && !list.Contains(graphic))
        {
            list.Add(graphic);
        }
    }

    /// <summary>The very renderers of the last full pass, in the same order: nothing was made, destroyed, switched on or off since.</summary>
    bool SameAsScanned(CanvasRenderer[] renderers)
    {
        if (renderers.Length != scanned.Length)
        {
            return false;
        }

        for (int i = 0; i < renderers.Length; i++)
        {
            if (!ReferenceEquals(renderers[i], scanned[i]))
            {
                return false;
            }
        }

        return true;
    }

    void WriteInstance(JsonTextWriter w, Graphic g, double screenW, double screenH)
    {
        var m = Measure(g, screenW, screenH);
        w.WriteStartObject();
        Observation.Field(w, F.Visible, m.Visible);
        Observation.Field(w, F.XPx, m.X);
        Observation.Field(w, F.YPx, m.Y);
        Observation.Field(w, F.WPx, m.W);
        Observation.Field(w, F.HPx, m.H);
        Observation.Field(w, F.RotDeg, m.RotDeg);
        Observation.Field(w, F.Alpha, m.Alpha);
        Observation.Field(w, F.Canvas, m.Canvas);
        Observation.Field(w, F.Culled, m.Culled);
        if (ReadText(g) is { } text)
        {
            Observation.Field(w, F.Text, text);
        }

        w.WriteEndObject();
    }

    static string? ReadText(Graphic g) => g switch { TMP_Text t => ReadLabel(t), Text t => t.text ?? "", _ => null };

    /// <summary>
    /// A label's text as it was set, tags included. TMP_Text.text builds a string for text set without one only while its
    /// dirty flag is up, and lowers it: the next read answers the last string set, stale or empty. So the flag is put up for
    /// such text at each read, then back as found, since the setter reads it to skip a string the label already has.
    /// </summary>
    static string ReadLabel(TMP_Text label)
    {
        ref bool dirty = ref StringDirty(label);
        bool found = dirty;
        dirty = InputSource(label) is FromSetText or FromSetTextArray;
        string text = label.text ?? "";
        dirty = found;
        return text;
    }

    /// <summary>
    /// What decides whether a graphic can be seen, read live from its parent chain (canvases and CanvasGroups, nearest first)
    /// and its CanvasRenderer, and where its rect's corners land in screen pixels.
    /// </summary>
    Measured Measure(Graphic g, double screenW, double screenH)
    {
        g.GetComponentsInParent(true, canvases);
        g.GetComponentsInParent(true, groups);
        bool canvas = canvases.Count > 0 && canvases.TrueForAll(c => c.enabled);
        bool culled = g.canvasRenderer.cull;
        double alpha = g.color.a * g.canvasRenderer.GetAlpha();
        foreach (var group in groups)
        {
            if (group.enabled)
            {
                alpha *= group.alpha;
                if (group.ignoreParentGroups)
                {
                    break;
                }
            }
        }

        // Screen pixels from the root canvas's camera; an overlay canvas has none, and its world space is screen space.
        var root = canvases.Count > 0 ? canvases[0].rootCanvas : null;
        var camera = root != null && root.renderMode != RenderMode.ScreenSpaceOverlay ? root.worldCamera : null;
        g.rectTransform.GetWorldCorners(corners);
        float xMin = float.MaxValue, xMax = float.MinValue, yMin = float.MaxValue, yMax = float.MinValue;
        for (int i = 0; i < corners.Length; i++)
        {
            var p = onScreen[i] = RectTransformUtility.WorldToScreenPoint(camera, corners[i]);
            xMin = Math.Min(xMin, p.x);
            xMax = Math.Max(xMax, p.x);
            yMin = Math.Min(yMin, p.y);
            yMax = Math.Max(yMax, p.y);
        }

        // Rounded first, so the rule gives the same answer read back from the trace.
        double x = Math.Round((xMin + xMax) / 2, 1), y = Math.Round(screenH - (yMin + yMax) / 2, 1);
        double width = Math.Round(xMax - xMin, 1), height = Math.Round(yMax - yMin, 1);
        alpha = Math.Round(alpha, 3);

        // The drawn up axis, bottom-left corner to top-left on screen, so a rect mirrored by scale reads as it is drawn.
        var up = onScreen[1] - onScreen[0];
        return (g.enabled && g.gameObject.activeInHierarchy && Rules.UiVisible(canvas, culled, alpha, x, y, width, height, screenW, screenH),
            canvas, culled, alpha, x, y, width, height, Rules.ScreenDeg(up.x, up.y));
    }

    internal static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;
}
