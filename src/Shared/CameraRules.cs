using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NoAgenticFramework.Shared;

/// <summary>
/// The pure rule of <c>camera</c>'s arguments, which the plugin applies in game and lint before launch. A pitch stays inside
/// 90 degrees either way, since past it the game's level pivot turns the heading round, and a cockpit look inside the game's
/// own head limits.
/// </summary>
public static class CameraRules
{
    /// <summary>
    /// Cubic Hermite weights: ease toward the destination and carry the incoming velocity for CarryS seconds.
    /// The carry starts with slope one and lands at zero with zero slope, so neither end stops short.
    /// </summary>
    public static (float Ease, float CarryS) Blend(float elapsed, float duration)
    {
        if (duration <= 0 || elapsed >= duration)
        {
            return (1, 0);
        }

        float t = elapsed / duration;
        return (t * t * (3 - 2 * t), elapsed * (1 - t) * (1 - t));
    }

    /// <summary>Don't carry a camera through its subject, or push either endpoint farther away.</summary>
    public static float BlendRadius(float start, float end, float ease, float carry) =>
        Math.Max(Math.Min(0.1f, Math.Min(start, end)), start * (1 - ease) + end * ease + carry);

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

    /// <summary>A free camera that keeps a unit centred: look_at in place of hdg_deg and pitch_deg.</summary>
    public static readonly string[] FreeLookAt = { CommandArgs.X, CommandArgs.Z, CommandArgs.AltMslM, CommandArgs.LookAt };

    /// <summary>
    /// The arguments a mode may add to its own: blend_s and fov_deg for the modes that frame a shot from outside the aircraft. The
    /// cockpit is left out, since its interior draws through a second camera of its own, which a blend or a field of view on the
    /// main camera would split from the world.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> Optional = new Dictionary<string, string[]>
    {
        [CommandArgs.ModeOrbit] = new[] { CommandArgs.BlendS, CommandArgs.FovDeg },
        [CommandArgs.ModeAttached] = new[] { CommandArgs.BlendS, CommandArgs.FovDeg, CommandArgs.AimXM, CommandArgs.AimYM, CommandArgs.AimZM },
        [CommandArgs.ModeFree] = new[] { CommandArgs.BlendS, CommandArgs.FovDeg },
    };

    /// <summary>The field of view the game's own camera takes, in degrees (CameraFreeState and CameraControlledState clamp to it).</summary>
    public const double MinFovDeg = 1, MaxFovDeg = 120;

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

        if (mode == CommandArgs.ModeFree && args.ContainsKey(CommandArgs.LookAt))
        {
            shape = FreeLookAt;
        }

        var optional = Optional.TryGetValue(mode, out var extra) ? extra : new string[0];
        var given = shape.Concat(optional.Where(args.ContainsKey)).ToArray();
        if (args.Count - 1 != given.Length || !shape.All(args.ContainsKey))
        {
            return $"mode={mode} takes {(shape.Length > 0 ? string.Join(", ", shape) : "no other argument")}"
                + (mode == CommandArgs.ModeFree && shape != FreeLookAt ? $", or {CommandArgs.LookAt} in place of {CommandArgs.HdgDeg} and {CommandArgs.PitchDeg}" : "")
                + (optional.Length > 0 ? $", and optionally {string.Join(", ", optional)}" : "");
        }

        double Number(string key) => double.TryParse(args[key], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && !double.IsInfinity(v) ? v : double.NaN;
        return given.Where(k => k is not (CommandArgs.Target or CommandArgs.LookAt)).FirstOrDefault(k => double.IsNaN(Number(k))) is { } text ? $"{text}={args[text]} is not a number"
            : given.FirstOrDefault(k => k is CommandArgs.AimXM or CommandArgs.AimYM or CommandArgs.AimZM && !float.IsFinite((float)Number(k))) is { } axis ? $"{axis}={args[axis]} is outside the camera's numeric range"
            : given.Contains(CommandArgs.BlendS) && !(Number(CommandArgs.BlendS) > 0) ? $"{CommandArgs.BlendS}={args[CommandArgs.BlendS]}: the sim seconds the camera takes to move to this pose, above 0"
            : given.Contains(CommandArgs.FovDeg) && !(Number(CommandArgs.FovDeg) >= MinFovDeg && Number(CommandArgs.FovDeg) <= MaxFovDeg) ? $"{CommandArgs.FovDeg}={args[CommandArgs.FovDeg]}: the vertical field of view in degrees, {MinFovDeg} to {MaxFovDeg} as the game's camera takes it"
            : shape.Contains(CommandArgs.DistanceM) && !(Number(CommandArgs.DistanceM) > 0) ? $"{CommandArgs.DistanceM}={args[CommandArgs.DistanceM]}: the camera's distance from the unit in metres, above 0"
            : mode == CommandArgs.ModeCockpit && Math.Abs(Number(CommandArgs.HdgDeg)) > CockpitHdgDeg ? $"{CommandArgs.HdgDeg}={args[CommandArgs.HdgDeg]}: degrees right of the nose, negative left, inside -{CockpitHdgDeg} to {CockpitHdgDeg} as the game turns the pilot's head"
            : mode == CommandArgs.ModeCockpit && Math.Abs(Number(CommandArgs.PitchDeg)) > CockpitPitchDeg ? $"{CommandArgs.PitchDeg}={args[CommandArgs.PitchDeg]}: degrees up from the nose, negative looking down, inside -{CockpitPitchDeg} to {CockpitPitchDeg} as the game turns the pilot's head"
            : shape.Contains(CommandArgs.PitchDeg) && Math.Abs(Number(CommandArgs.PitchDeg)) >= 90 ? $"{CommandArgs.PitchDeg}={args[CommandArgs.PitchDeg]}: {(mode == CommandArgs.ModeOrbit ? "the camera's degrees above the unit" : mode == CommandArgs.ModeAttached ? "the camera's degrees above the unit's wing plane" : "degrees up, negative looking down")}, inside -90 to 90"
            : null;
    }
}
