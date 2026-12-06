using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework;

/// <summary>
/// The opt-in seam (decision 6): every loaded plugin whose class declares a public <c>AgenticState()</c> with no parameters is
/// called on each sample, and what it returns goes under <c>mods.&lt;guid&gt;</c> as Newtonsoft serializes it. A null leaves the
/// mod out of that sample; a throw or a value that won't serialize does too, logged once per mod as a Warning naming it.
/// In the trace a mod's block is written only when it changes: a sample whose block serializes the same as the one last
/// written for that mod names the mod under <c>mods_unchanged</c> instead, since a mod's state is often the same all run.
/// </summary>
internal static class ModState
{
    static readonly HashSet<string> warned = new();
    static List<(string Guid, object Instance, MethodInfo Method)>? mods;

    /// <summary>Found once: commands and samples come only after the chainloader has made every plugin. The ready reply lists their GUIDs.</summary>
    public static List<(string Guid, object Instance, MethodInfo Method)> Mods => mods ??= Chainloader.PluginInfos.Values
        .Select(p => (Guid: p.Metadata.GUID, Instance: (object)p.Instance,
            Method: p.Instance?.GetType().GetMethod(SampleFields.AgenticState, BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static, null, Type.EmptyTypes, null)))
        .Where(m => m.Method != null).Select(m => (m.Guid, m.Instance, m.Method!)).ToList();

    /// <summary>
    /// Writes the mods group, every block in full when <paramref name="written"/> is null. Given the blocks last written to the
    /// trace by GUID, it writes only the ones that differ, records them there, and lists the rest under <c>mods_unchanged</c>.
    /// </summary>
    public static void Write(JsonTextWriter w, Dictionary<string, string>? written)
    {
        if (Mods.Count == 0)
        {
            return;
        }

        w.WritePropertyName(SampleFields.Mods);
        w.WriteStartObject();
        var unchanged = new List<string>();
        foreach (var (guid, instance, method) in Mods)
        {
            try
            {
                // Serialized before any of it is written, so a value that fails halfway leaves the sample whole.
                if (method.Invoke(instance, null) is { } state && JToken.FromObject(state).ToString(Formatting.None) is var block)
                {
                    if (written != null && written.TryGetValue(guid, out var last) && last == block)
                    {
                        unchanged.Add(guid);
                        continue;
                    }

                    w.WritePropertyName(guid);
                    w.WriteRawValue(block);
                    if (written != null)
                    {
                        written[guid] = block;
                    }
                }
            }
            catch (Exception e)
            {
                if (warned.Add(guid))
                {
                    Plugin.Log.LogWarning($"{guid}'s {SampleFields.AgenticState}() failed, so samples leave it out while it does: {(e as TargetInvocationException)?.InnerException ?? e}");
                }
            }
        }

        w.WriteEndObject();
        if (unchanged.Count > 0)
        {
            w.WritePropertyName(SampleFields.ModsUnchanged);
            w.WriteStartArray();
            foreach (var guid in unchanged)
            {
                w.WriteValue(guid);
            }

            w.WriteEndArray();
        }
    }
}
