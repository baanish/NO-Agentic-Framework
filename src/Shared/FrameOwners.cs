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
        var names = plugins.Values.SelectMany(types => types).Distinct()
            .Where(t => t.DeclaringType != null || !t.Name.Contains('<'))
            .Where(t => t.FullName is { } n && !n.StartsWith("System.", StringComparison.Ordinal) && !n.StartsWith("Microsoft.", StringComparison.Ordinal))
            .GroupBy(t => t.FullName!).Where(g => g.Count() == 1).Select(g => g.Single())
            .SelectMany(t => FrameNames(t).Distinct().Select(name => (Type: t, Name: name)))
            .GroupBy(f => f.Name).Where(g => g.Count() == 1)
            .ToLookup(g => g.Single().Type, g => g.Key);
        return plugins.ToDictionary(p => p.Key, p => p.Value.SelectMany(t => names[t]).ToArray());
    }

    /// <summary>Mono includes the interface name before the method in an explicit implementation.</summary>
    static IEnumerable<string> FrameNames(Type type)
    {
        yield return type.FullName!;
        MethodInfo[] methods;
        try
        {
            methods = type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.NonPublic | BindingFlags.Instance);
        }
        catch (Exception e) when (e is TypeLoadException or FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            yield break;
        }
        foreach (var method in methods)
        {
            int dot = method.Name.LastIndexOf('.');
            if (method.IsVirtual && dot > 0) yield return type.FullName + "." + method.Name[..dot];
        }
    }
}
