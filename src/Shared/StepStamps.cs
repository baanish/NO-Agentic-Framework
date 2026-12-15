using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NoAgenticFramework.Shared;

/// <summary>
/// <c>at_step</c> (<see cref="CommandArgs.AtStep"/>): a command stamped with a physics step runs on that step rather than on the
/// frame its message is read in, so two runs of one seed that send the same stamps get the same inputs on the same steps.
/// Steps count from MissionManager.StartMission (<see cref="SampleFields.MissionStep"/>); a restart starts the count again and
/// drops every stamp still pending.
/// </summary>
public static class StepStamps
{
    public const string ReplayFile = "replay.jsonl";
    public const string ReplayError = "replay_error";

    public static bool Recorded(string name, IReadOnlyList<string> args) => name switch
    {
        CommandNames.Config => args.Any(a => a.StartsWith(CommandArgs.Value + "=", System.StringComparison.Ordinal))
            && args.LastOrDefault(a => a.StartsWith(CommandArgs.DryRun + "=", System.StringComparison.Ordinal)) != CommandArgs.DryRun + "=true",
        CommandNames.Time => args.Any(a => a.StartsWith(CommandArgs.Scale + "=", System.StringComparison.Ordinal)
            && CommandArgs.TryTimeScale(a.Substring(CommandArgs.Scale.Length + 1), out float speed) && speed == 0),
        CommandNames.Mark or CommandNames.Fly or CommandNames.Act or CommandNames.Spawn or CommandNames.Freeze or CommandNames.Unfreeze
            or CommandNames.Input or CommandNames.Hangar or CommandNames.Restart or CommandNames.Respawn
            or CommandNames.Ai or CommandNames.Track or CommandNames.Handoff => true,
        _ => false,
    };

    /// <summary>Stamps pending at once; one more is refused, since a pilot that far ahead has lost track of the clock.</summary>
    public const int Limit = 64;

    public const string Next = "next";

    /// <summary>
    /// The act actions a stamp can time: each takes effect inside the command on its step. Fire, countermeasures, holds,
    /// clicks and damage act through held buttons, virtual input or another peer, which apply on a later frame, so a stamp
    /// could not hold them to its step.
    /// </summary>
    public static readonly IReadOnlyList<string> Acts = new[] { CommandArgs.Station, CommandArgs.Target, CommandArgs.Gear, CommandArgs.Eject };

    /// <summary>Why a <paramref name="kind"/> command with these argument names can't take a stamp, or null.</summary>
    public static string? Refusal(string kind, IEnumerable<string> argNames) =>
        kind == CommandNames.Act && argNames.FirstOrDefault(a => !Acts.Contains(a)) is { } action
            ? $"at_step is refused on act {action}: only act {string.Join(", ", Acts)} take effect on their step"
            : null;
    public const string Valid = "a whole number of physics steps since the mission started, or next";

    /// <summary>
    /// The step a stamp runs on, given the last step the mission completed: its own step, or for <see cref="Next"/> or a step
    /// already past (late), the next one. Null when the stamp is neither a whole number nor next.
    /// </summary>
    public static (long Step, bool Late)? Resolve(string text, long completed)
    {
        if (text == Next)
        {
            return (completed + 1, false);
        }

        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long step))
        {
            return null;
        }

        return step > completed ? (step, false) : (completed + 1, true);
    }
}
