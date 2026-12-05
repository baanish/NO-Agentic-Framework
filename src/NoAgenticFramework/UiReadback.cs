using System;
using System.Collections.Generic;
using System.Linq;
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
/// hierarchy, with whether it can be seen (<see cref="Rules.UiVisible"/>), where, how it is turned, its alpha and its text.
/// While any name is watched, a sample finds the instances through the CanvasRenderers on active GameObjects (every Graphic
/// has one, a native type is found without scanning every script, and only an active one is ever listed), and reads each
/// instance's parent chain then, so an instance a mod has just made, moved or switched on is in it. Names are what cost: a
/// renderer's name is read when it first appears after the first sample, again over its first <see cref="RenameGraceS"/>
/// (a mod may rename a clone a frame after making it), and every sample while it carries a watched name (so one renamed
/// away drops out). When the renderers are the very ones of the sample before, nothing was made, destroyed, switched on or
/// off, so only those names are read. An object renamed to a watched name later than that is not seen until the next
/// <c>watch</c>, which reads every name again. The cost shows in the sample's sample_ms.
/// </summary>
internal sealed class UiReadback
{
    /// <summary>The ui command lists at most this many graphics, inside the command server's 131,027-byte response cap.</summary>
    const int MaxListed = 250;

    /// <summary>Seconds after a renderer first appears during which its name is read again every sample.</summary>
    const float RenameGraceS = 1f;

    readonly Dictionary<string, List<Graphic>> watched = new();
    readonly List<Canvas> canvases = new();
    readonly List<CanvasGroup> groups = new();
    readonly Vector3[] corners = new Vector3[4];
    readonly Vector2[] onScreen = new Vector2[4];

    /// <summary>Each CanvasRenderer's GameObject name as last read, by instance id, with the realtime it first appeared; swapped every full pass.</summary>
    Dictionary<int, (string Name, float Since)> rendererNames = new(), nextNames = new();

    /// <summary>The renderers the last full pass found, in the order the search gave them.</summary>
    CanvasRenderer[] scanned = new CanvasRenderer[0];

    /// <summary>The renderers still in their <see cref="RenameGraceS"/>, whose names every sample reads again.</summary>
    readonly List<(CanvasRenderer Renderer, int Id, float Since)> recent = new();

    /// <summary>A watch landed: the next sample reads every renderer's name.</summary>
    bool readAll = true;

    /// <summary>
    /// <c>watch</c>: adds names to the readback and answers each watched name with how many scene Graphics carry it, inactive
    /// ones included. A name none carries (a typo, a container with no Graphic of its own, a clone the mod hasn't made yet) is
    /// refused with the closest names that exist, and nothing is added.
    /// </summary>
    public Dictionary<string, object?> Watch(IReadOnlyList<string> names)
    {
        var all = UnityEngine.Object.FindObjectsOfType<Graphic>(includeInactive: true).Select(g => g.gameObject.name).ToList();
        var unmatched = names.Where(n => !all.Contains(n)).ToList();
        if (unmatched.Count > 0)
        {
            return Plugin.Refuse(string.Join("; ", unmatched.Select(n => $"no UI graphic is named {n} (closest: {string.Join(", ", Rules.ClosestNames(n, all))})"))
                + ". Watch the GameObject that holds the Image or text, once the mod has made it; call ui filter=<part of a name> lists them");
        }

        foreach (var name in names.Where(n => !watched.ContainsKey(n)))
        {
            watched[name] = new List<Graphic>();
        }

        // The watch saw every name as it is now, so the next sample reads every name again too.
        readAll = true;
        return Plugin.Ok((ReplyFields.Ui, watched.Keys.ToDictionary(n => n, n => all.Count(a => a == n))));
    }

    /// <summary>
    /// <c>ui</c>: every Graphic under an active canvas whose name holds <paramref name="filter"/>, with its path from the scene
    /// root and whether it can be seen now, by path; at most <see cref="MaxListed"/>, with how many more matched.
    /// </summary>
    public Dictionary<string, object?> List(string filter)
    {
        double screenW = Screen.width, screenH = Screen.height;
        var graphics = new List<(string Name, string Path, bool Visible)>();
        foreach (var g in UnityEngine.Object.FindObjectsOfType<Graphic>(includeInactive: true))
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
            for (int i = 0; i < recent.Count; i++)
            {
                var (renderer, id, since) = recent[i];
                string name = renderer.gameObject.name;
                rendererNames[id] = (name, since);
                if (watched.TryGetValue(name, out var list) && renderer.TryGetComponent<Graphic>(out var graphic) && !list.Contains(graphic))
                {
                    list.Add(graphic);
                }
            }

            return;
        }

        foreach (var list in watched.Values)
        {
            list.Clear();
        }

        // What the first sample finds was there at the watch, which read its names; only what appears after needs the grace.
        float firstSeen = rendererNames.Count == 0 ? now - RenameGraceS : now;
        nextNames.Clear();
        recent.Clear();
        foreach (var renderer in renderers)
        {
            int id = renderer.GetInstanceID();
            bool fresh = !rendererNames.TryGetValue(id, out var known);
            if (fresh || readAll || now - known.Since < RenameGraceS || watched.ContainsKey(known.Name))
            {
                known = (renderer.gameObject.name, fresh ? firstSeen : known.Since);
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
        if (g switch { TMP_Text t => t.text ?? "", Text t => t.text ?? "", _ => null } is { } text)
        {
            Observation.Field(w, F.Text, text);
        }

        w.WriteEndObject();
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
