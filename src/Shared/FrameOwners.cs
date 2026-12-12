using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace NoAgenticFramework.Shared;

internal static class FrameOwners
{
    /// <summary>Unity gives no assembly name. Count each runtime type once even if its DLL has several plugin GUIDs.</summary>
    internal static Dictionary<string, string[]> ByPlugin(Dictionary<string, Type[]> plugins)
    {
        var types = plugins.Values.SelectMany(types => types).Distinct()
            .Where(t => t.DeclaringType != null || !t.Name.Contains('<'))
            .Where(t => t.FullName is { } n && !n.StartsWith("System.", StringComparison.Ordinal) && !n.StartsWith("Microsoft.", StringComparison.Ordinal))
            .GroupBy(t => t.FullName!).Where(g => g.Count() == 1).Select(g => g.Single()).ToArray();
        var implementations = types.ToDictionary(t => t, t => Methods(t)
            .Where(m => m.IsVirtual && m.Name.Contains('.')).Select(m => t.FullName + "." + m.Name).ToArray());
        var aliases = implementations.Values.SelectMany(names => names).Select(n => n[..n.LastIndexOf('.')]).ToHashSet();
        var names = types.SelectMany(t => FrameNames(t).Distinct().Select(name => (Type: t, Name: name)))
            .GroupBy(f => f.Name).Where(g => g.Count() == 1)
            .ToLookup(g => g.Single().Type, g => g.Key);
        return plugins.ToDictionary(p => p.Key, p => p.Value.SelectMany(t => names[t]).ToArray());

        IEnumerable<string> FrameNames(Type type)
        {
            foreach (var method in implementations[type]) yield return method + "()";
            if (!aliases.Contains(type.FullName!)) yield return type.FullName!;
            else
                foreach (var method in Methods(type)) yield return type.FullName + "." + method.Name + "()";
        }
    }

    /// <summary>Mono includes the interface name before the method in an explicit implementation.</summary>
    static IEnumerable<MethodBase> Methods(Type type)
    {
        try
        {
            const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
            return type.GetMethods(flags).Concat<MethodBase>(type.GetConstructors(flags));
        }
        catch (Exception e) when (e is TypeLoadException or FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            return Array.Empty<MethodBase>();
        }
    }
}
