using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NoAgenticFramework.Shared;

/// <summary>
/// The pure rule of <c>camera</c>'s arguments: a mode with every one of its arguments and no other, each number finite, an
/// orbit's or an attached camera's distance above 0 and a pitch inside 90 degrees either way (past it the game's level pivot
/// turns the heading round), a cockpit look inside the game's own head limits. The plugin applies it in game and lint before launch.
/// </summary>
public static class CameraRules
{
    /// <summary>Each camera mode and the arguments it takes, all of them; lint --list prints it.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Shapes = new Dictionary<string, string[]>
    {
        [CommandArgs.ModeOrbit] = new[] { CommandArgs.Target, CommandArgs.DistanceM, CommandArgs.HdgDeg, CommandArgs.PitchDeg },
        [CommandArgs.ModeAttached] = new[] { CommandArgs.Target, CommandArgs.DistanceM, CommandArgs.HdgDeg, CommandArgs.PitchDeg },
        [CommandArgs.ModeFree] = new[] { CommandArgs.X, CommandArgs.Z, CommandArgs.AltMslM, CommandArgs.HdgDeg, CommandArgs.PitchDeg },
        [CommandArgs.ModeGame] = new string[0],
        [CommandArgs.ModeCockpit] = new[] { CommandArgs.HdgDeg, CommandArgs.PitchDeg },
        [CommandArgs.ModeMap] = new string[0],
    };

    /// <summary>How far the game turns the pilot's head in the cockpit, either way (CameraCockpitState.UpdateState clamps panView and tiltView).</summary>
    public const double CockpitHdgDeg = 165, CockpitPitchDeg = 65;

    /// <summary>
    /// A target written <c>&lt;type&gt;@&lt;faction&gt;</c> (<c>FleetCarrier1@Primeva</c>), split into the unit type's jsonKey and the
    /// faction's name: the camera takes that faction's live unit of that type with the lowest id, for a mission whose UniqueNames
    /// lint can't read (a built-in one). Null for a UniqueName or own.
    /// </summary>
    public static (string Type, string Faction)? TypeAtFaction(string target)
    {
        int at = target.IndexOf('@');
        return at > 0 && at < target.Length - 1 ? (target.Substring(0, at), target.Substring(at + 1)) : null;
    }

    /// <summary>Why <paramref name="args"/> are not one whole camera mode, or null when they are.</summary>
    public static string? ArgsError(IReadOnlyDictionary<string, string> args)
    {
        args.TryGetValue(CommandArgs.Mode, out var mode);
        if (mode is null || !Shapes.TryGetValue(mode, out var shape))
        {
            return $"mode={mode} is not a camera mode: use mode={string.Join("|", Shapes.Keys)}";
        }

        if (args.Count - 1 != shape.Length || !shape.All(args.ContainsKey))
        {
            return $"mode={mode} takes {(shape.Length > 0 ? string.Join(", ", shape) : "no other argument")}";
        }

        double Number(string key) => double.TryParse(args[key], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !double.IsInfinity(v) ? v : double.NaN;
        return shape.Where(k => k != CommandArgs.Target).FirstOrDefault(k => double.IsNaN(Number(k))) is { } text ? $"{text}={args[text]} is not a number"
            : shape.Contains(CommandArgs.DistanceM) && !(Number(CommandArgs.DistanceM) > 0) ? $"{CommandArgs.DistanceM}={args[CommandArgs.DistanceM]}: the camera's distance from the unit in metres, above 0"
            : mode == CommandArgs.ModeCockpit && Math.Abs(Number(CommandArgs.HdgDeg)) > CockpitHdgDeg ? $"{CommandArgs.HdgDeg}={args[CommandArgs.HdgDeg]}: degrees right of the nose, negative left, inside -{CockpitHdgDeg} to {CockpitHdgDeg} as the game turns the pilot's head"
            : mode == CommandArgs.ModeCockpit && Math.Abs(Number(CommandArgs.PitchDeg)) > CockpitPitchDeg ? $"{CommandArgs.PitchDeg}={args[CommandArgs.PitchDeg]}: degrees up from the nose, negative looking down, inside -{CockpitPitchDeg} to {CockpitPitchDeg} as the game turns the pilot's head"
            : shape.Contains(CommandArgs.PitchDeg) && Math.Abs(Number(CommandArgs.PitchDeg)) >= 90 ? $"{CommandArgs.PitchDeg}={args[CommandArgs.PitchDeg]}: {(mode == CommandArgs.ModeOrbit ? "the camera's degrees above the unit" : mode == CommandArgs.ModeAttached ? "the camera's degrees above the unit's wing plane" : "degrees up, negative looking down")}, inside -90 to 90"
            : null;
    }
}
