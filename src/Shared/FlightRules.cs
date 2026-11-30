using System.Collections.Generic;
using System.Linq;

namespace NoAgenticFramework.Shared;

/// <summary>
/// The pure rule of <c>fly</c>'s arguments (decision 1): which ones each mode takes. Unit-tested outside Unity; the plugin
/// applies it in game and lint applies it before launch.
/// </summary>
public static class FlightRules
{
    /// <summary>Why <paramref name="args"/> fit none of <paramref name="mode"/>'s shapes in the switch below, or null when one fits.</summary>
    public static string? ArgsError(string? mode, IEnumerable<string> args)
    {
        string[] hold = { CommandArgs.AltMslM, CommandArgs.HdgDeg, CommandArgs.Throttle };
        string[][]? shapes = mode switch
        {
            CommandArgs.ModeHold => new[] { hold, new[] { CommandArgs.PitchDeg, CommandArgs.HdgDeg, CommandArgs.Throttle } },
            CommandArgs.ModeTakeoff => new[] { hold },
            CommandArgs.ModeAi => new[] { new string[0], new[] { CommandArgs.Target } },
            CommandArgs.ModeLand or CommandArgs.ModeTaxi or CommandArgs.ModeOff => new[] { new string[0] },
            _ => null,
        };
        if (shapes is null)
        {
            return $"mode={mode} is not a mode: use mode={string.Join("|", CommandArgs.FlyModes)}";
        }

        var given = args.Where(a => a != CommandArgs.Mode).ToList();
        if (shapes.Any(shape => shape.Length == given.Count && shape.All(given.Contains)))
        {
            return null;
        }

        var known = shapes.SelectMany(s => s).Distinct().ToList();
        var extra = given.Where(g => !known.Contains(g)).ToList();
        string takes = known.Count == 0 ? "no other argument" : shapes.Any(s => s.Length == 0) ? $"an optional {string.Join(", ", known)}" : string.Join(", ", known);
        return $"mode={mode} takes {takes}{(mode == CommandArgs.ModeHold ? " (alt_msl_m or pitch_deg, never both)" : "")}{(extra.Count > 0 ? $", not {string.Join(", ", extra)}" : "")}";
    }
}
