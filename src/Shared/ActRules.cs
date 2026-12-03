using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NoAgenticFramework.Shared;

/// <summary>
/// The pure rule of <c>act</c>'s arguments (decision 7): one action, or <c>hold=&lt;action&gt; dir=+|- seconds=&lt;s&gt;</c>, a
/// held input on the framework's Rewired controller. Unit-tested outside Unity; the plugin applies it in game and lint
/// applies it before launch.
/// </summary>
public static class ActRules
{
    public static string? PoseError(IReadOnlyDictionary<string, string> args)
    {
        foreach (var key in new[] { CommandArgs.PitchDeg, CommandArgs.HdgDeg })
        {
            if (args.TryGetValue(key, out var value) && (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
                || float.IsNaN(n) || float.IsInfinity(n) || (key == CommandArgs.PitchDeg && (n < -89 || n > 89))))
                return $"{key}={value}: use finite degrees, pitch_deg from -89 to 89";
        }
        return null;
    }
    /// <summary>
    /// The game actions the controller carries, each as a button per direction: Throttle, which Throttle Detents reads. Pitch,
    /// Roll, Yaw, Custom Axis 1 and the game's buttons (Brake, Axis Modifier) would go the same way when a check needs them.
    /// </summary>
    public static readonly string[] HeldActions = { "Throttle" };

    static readonly string[] Hold = { CommandArgs.Hold, CommandArgs.Dir, CommandArgs.Seconds };

    /// <summary>The actions whose value is how many sim seconds the button is held.</summary>
    public static readonly string[] Held = { CommandArgs.Fire, CommandArgs.Flares, CommandArgs.Chaff, CommandArgs.Jammer };

    /// <summary>Why <paramref name="args"/> are neither one action nor a whole hold, or null when they are one.</summary>
    public static string? ArgsError(IReadOnlyDictionary<string, string> args)
    {
        if (args.ContainsKey(CommandArgs.Damage) || args.ContainsKey(CommandArgs.Amount))
        {
            return DamageError(args);
        }

        if (!args.TryGetValue(CommandArgs.Hold, out var action))
        {
            var (key, value) = args.FirstOrDefault();
            return args.Count != 1 || Hold.Contains(key)
                ? $"takes exactly one action (valid: {string.Join(", ", CommandNames.StepArgs[CommandNames.Act].Except(Hold))}), or hold with dir and seconds"
                : Held.Contains(key) ? SecondsError(key, value)
                : key == CommandArgs.Click && string.IsNullOrWhiteSpace(value) ? "click=<name>: name a UI graphic's GameObject (call ui lists them)"
                : key == CommandArgs.Map && value is not (CommandArgs.Open or CommandArgs.Close) ? $"map={value}: open or close the full map (map=open, map=close)" : null;
        }

        args.TryGetValue(CommandArgs.Dir, out var dir);
        args.TryGetValue(CommandArgs.Seconds, out var seconds);
        return args.Keys.Except(Hold).FirstOrDefault() is { } other ? $"hold takes dir and seconds, not {other}"
            : !HeldActions.Contains(action) ? $"hold={action} is not an action the input controller carries (valid: {string.Join(", ", HeldActions)})"
            : dir is not (CommandArgs.Plus or CommandArgs.Minus) ? $"dir={dir}: hold the action's positive (dir=+) or negative (dir=-) direction"
            : SecondsError(CommandArgs.Seconds, seconds);
    }

    public static string? DamageError(IReadOnlyDictionary<string, string> args) =>
        args.Count != 2 || !args.TryGetValue(CommandArgs.Damage, out var part) || string.IsNullOrWhiteSpace(part)
            || !args.TryGetValue(CommandArgs.Amount, out var amount)
            || !float.TryParse(amount, NumberStyles.Float, CultureInfo.InvariantCulture, out float n) || float.IsNaN(n) || n < 0 || n > 1
            ? "damage takes damage=<part name or all> amount=<0..1>, the fraction of 100 hit points to remove" : null;

    static string? SecondsError(string name, string? value) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float s) && s > 0 && s <= CommandArgs.MaxHoldS ? null
            : $"{name}={value}: hold it for a number of sim seconds above 0, at most {CommandArgs.MaxHoldS}";
}
