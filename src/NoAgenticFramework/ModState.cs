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

    public static void Write(JsonTextWriter w)
    {
        if (Mods.Count == 0)
        {
            return;
        }

        w.WritePropertyName(SampleFields.Mods);
        w.WriteStartObject();
        foreach (var (guid, instance, method) in Mods)
        {
            try
            {
                // Serialized before any of it is written, so a value that fails halfway leaves the sample whole.
                if (method.Invoke(instance, null) is { } state && JToken.FromObject(state) is var token)
                {
                    w.WritePropertyName(guid);
                    token.WriteTo(w);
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
    }
}
