using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NoAgenticFramework.Shared;

/// <summary>
/// The pure rules of <c>hangar</c>, which drives the game's aircraft selection menu through the calls its own buttons make
/// (AircraftSelectionMenu, AircraftInventoryMenu, LoadoutSelector), for a player who has no aircraft: a run that starts as an
/// observer, or one whose sortie ended. One action a step: <c>open=&lt;airbase&gt;</c> joins that airbase's faction when the
/// player has none and opens the menu there, <c>select=&lt;aircraft jsonKey&gt;</c> picks an aircraft as a click in the list does,
/// <c>buy=true</c> buys the selected airframe, <c>livery=&lt;name&gt;</c> picks a livery by the name the menu shows,
/// <c>weapon=&lt;mount jsonKey|none&gt; station=&lt;i&gt;</c> sets one hardpoint set's mount, <c>fuel=&lt;0..1&gt;</c> moves the fuel
/// slider, <c>fly=true</c> presses Fly, and <c>close=true</c> returns to the map. The plugin applies it in game and lint before launch.
/// </summary>
public static class HangarRules
{
    /// <summary>The actions, one of which a hangar step takes.</summary>
    public static readonly string[] Actions =
    {
        CommandArgs.Open, CommandArgs.Select, CommandArgs.Buy, CommandArgs.Livery, CommandArgs.Weapon, CommandArgs.Fuel, CommandArgs.FlyNow, CommandArgs.Close,
    };

    /// <summary>Every argument a hangar step may carry: the actions, and the station a weapon goes on.</summary>
    public static readonly string[] Args = Actions.Append(CommandArgs.Station).ToArray();

    /// <summary>Actions that take <c>true</c> and nothing else.</summary>
    static readonly string[] Presses = { CommandArgs.Buy, CommandArgs.FlyNow, CommandArgs.Close };

    /// <summary>An empty hardpoint set, as a <c>weapon</c>.</summary>
    public const string NoWeapon = "none";

    // The sample group: what the menu shows while it is open. Only open is written while it is closed.
    public const string Group = "hangar";
    public const string IsOpen = "open";
    public const string Airbase = "airbase";

    /// <summary>The selected aircraft's jsonKey, and the name and description the menu shows for it.</summary>
    public const string Selected = "selected", Shown = "name", Description = "description";

    /// <summary>Whether the player owns the selected airframe, and whether the Fly button can be pressed.</summary>
    public const string Owned = "owned", CanFly = "can_fly";

    /// <summary>Whether the menu holds a preview aircraft: false when the game's preview spawn threw or found no ground.</summary>
    public const string Preview = "preview";

    /// <summary>Why Fly is disabled, the menu's own warnings in its order, or <see cref="BlockedNone"/>.</summary>
    public const string Blocked = "blocked";
    public const string BlockedNone = "none", BlockedNoPreview = "no_preview", BlockedNotOwned = "not_owned", BlockedLoadoutCost = "loadout_cost", BlockedWarheads = "warheads";
    public static readonly string[] BlockedReasons = { BlockedNone, BlockedNoPreview, BlockedNotOwned, BlockedLoadoutCost, BlockedWarheads };

    /// <summary>The jsonKeys the menu offers at this airbase, the livery names it offers for the selected aircraft with the one chosen, and each hardpoint set's mount (<see cref="NoWeapon"/> for an empty one).</summary>
    public const string Aircraft = "aircraft", Livery = "livery", Liveries = "liveries", Weapons = "weapons";

    /// <summary>
    /// Whether the preview aircraft is still loading its livery. The game drops a livery change made meanwhile
    /// (LiveryBehaviour.SetKey), so <c>livery</c> is refused until it is false.
    /// </summary>
    public const string LiveryLoading = "livery_loading";

    public const string FuelFrac = "fuel_frac";

    /// <summary>What the player can spend, and what the selected airframe costs.</summary>
    public const string Allocation = "allocation", Cost = "cost";

    public static readonly string[] Bools = { P(IsOpen), P(Owned), P(CanFly), P(Preview), P(LiveryLoading) };

    /// <summary>A list of strings reads as one space-separated string, so a jsonKey or a mount is one word of it.</summary>
    public static readonly string[] Strings = { P(Airbase), P(Selected), P(Shown), P(Description), P(Blocked), P(Aircraft), P(Livery), P(Liveries), P(Weapons) };

    public static readonly string[] Numbers =
    {
        P(Aircraft, SampleFields.Count), P(Liveries, SampleFields.Count), P(Weapons, SampleFields.Count), P(FuelFrac), P(Allocation), P(Cost),
    };

    public static readonly string BlockedPath = P(Blocked), OpenPath = P(IsOpen), LiveryLoadingPath = P(LiveryLoading);

    /// <summary>Why <paramref name="args"/> are not one whole hangar action, or null when they are.</summary>
    public static string? ArgsError(IReadOnlyDictionary<string, string> args)
    {
        var actions = Actions.Where(args.ContainsKey).ToList();
        if (actions.Count != 1)
        {
            return $"hangar takes exactly one of {string.Join(", ", Actions)}{(actions.Count > 1 ? $", not {string.Join(" and ", actions)} together" : "")}";
        }

        string action = actions[0], value = args[action];
        bool hasStation = args.ContainsKey(CommandArgs.Station);
        if (hasStation != (action == CommandArgs.Weapon))
        {
            return action == CommandArgs.Weapon ? $"{CommandArgs.Weapon}={value} needs {CommandArgs.Station}=<i>, the hardpoint set's index (catalog kind={CommandArgs.KindHardpoints} lists them)"
                : $"{CommandArgs.Station}= goes with {CommandArgs.Weapon}= only";
        }

        if (hasStation && !(int.TryParse(args[CommandArgs.Station], NumberStyles.None, CultureInfo.InvariantCulture, out int station) && station >= 0))
        {
            return $"{CommandArgs.Station}={args[CommandArgs.Station]}: a hardpoint set's index, 0 or above";
        }

        if (Presses.Contains(action))
        {
            return value == "true" ? null : $"{action}={value}: use {action}=true";
        }

        if (action == CommandArgs.Fuel)
        {
            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double fuel) && fuel >= 0 && fuel <= 1 ? null
                : $"{CommandArgs.Fuel}={value}: the fuel slider's value, a number from 0 to 1";
        }

        return string.IsNullOrWhiteSpace(value) ? $"{action}= needs a value" : null;
    }

    /// <summary>The one action <paramref name="args"/> carry, once <see cref="ArgsError"/> passed them.</summary>
    public static string Action(IReadOnlyDictionary<string, string> args) => Actions.First(args.ContainsKey);

    static string P(params string[] parts) => Group + "." + string.Join(".", parts);
}
