using System;
using System.Collections.Generic;
using System.Linq;

namespace NoAgenticFramework.Shared;

internal static class FrameOwners
{
    /// <summary>Unity gives no assembly name. A type declared by two loaded plugins identifies neither.</summary>
    internal static Dictionary<string, string[]> ByPlugin(Dictionary<string, Type[]> plugins)
    {
        var names = plugins.ToDictionary(p => p.Key, p => p.Value
            .Where(t => t.DeclaringType != null || !t.Name.Contains('<'))
            .Select(t => t.FullName).OfType<string>()
            .Where(n => !n.StartsWith("System.", StringComparison.Ordinal) && !n.StartsWith("Microsoft.", StringComparison.Ordinal))
            .ToArray());
        var unique = names.Values.SelectMany(n => n).GroupBy(n => n).Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet();
        return names.ToDictionary(p => p.Key, p => p.Value.Where(unique.Contains).ToArray());
    }
}
