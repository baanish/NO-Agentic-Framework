using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NoAgenticFramework.Shared;

/// <summary>
/// The pure rule of <c>act</c>'s arguments (decision 7), which the plugin applies in game and lint before launch: one action,
/// or a held input on the framework's Rewired controller.
/// </summary>
public static class ActRules
{
    public const int SeaSearchLimitM = 25000;

    public static (float X, float Z)? NearestSea(System.Func<float, float, bool> isSea)
    {
        if (isSea(0, 0)) return (0, 0);
        for (int radius = 250; radius <= SeaSearchLimitM; radius += 250)
        {
            for (int i = 0; i < 64; i++)
            {
                double angle = i * (2 * System.Math.PI / 64);
                float x = (float)(radius * System.Math.Cos(angle)), z = (float)(radius * System.Math.Sin(angle));
                if (isSea(x, z)) return (x, z);
            }
        }
        return null;
    }

    public static string? ShipSpawnError(float offsetM, float speedMps, float spinRadS) =>
        !(offsetM <= 0.1f) ? $"the ship spawned {offsetM} m from the chosen sea point"
        : speedMps != 0 || spinRadS != 0 ? $"the ship spawned moving at {speedMps} m/s and turning at {spinRadS} rad/s"
        : null;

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

    /// <summary>Why a <c>spawn</c> of <paramref name="kind"/> can't take its offsets, speed, target, guide or store, or null when it can.</summary>
    public static string? SpawnArgsError(string kind, IReadOnlyDictionary<string, string> args)
    {
        bool flies = kind is CommandArgs.KindMissile or CommandArgs.KindAircraft;
        if (!flies && (args.ContainsKey(CommandArgs.DownM) || args.ContainsKey(CommandArgs.SpeedMps)))
            return $"a {kind} sits on the {(kind == CommandArgs.KindShip ? "sea" : "ground")} at rest: leave out {CommandArgs.DownM} and {CommandArgs.SpeedMps}";

        bool Finite(string key) => !args.TryGetValue(key, out var value)
            || (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && !float.IsNaN(n) && !float.IsInfinity(n));
        if ((flies && !args.ContainsKey(CommandArgs.SpeedMps))
            || !new[] { CommandArgs.BackM, CommandArgs.LeftM, CommandArgs.DownM, CommandArgs.SpeedMps }.All(Finite))
            return flies ? $"{CommandArgs.SpeedMps} is a required number, and {CommandArgs.BackM}, {CommandArgs.LeftM} and {CommandArgs.DownM} are numbers (0 when left out)"
                : $"{CommandArgs.BackM} and {CommandArgs.LeftM} are numbers (0 when left out)";

        if (args.TryGetValue(CommandArgs.SupplyKg, out var supply) && (flies || !Finite(CommandArgs.SupplyKg) || float.Parse(supply, NumberStyles.Float, CultureInfo.InvariantCulture) < 0))
            return $"{CommandArgs.SupplyKg} is the kg left in a supply vehicle's or ship's ammunition store, 0 or more; leave it out for other kinds";

        return kind == CommandArgs.KindMissile ? null
            : args.ContainsKey(CommandArgs.Target) ? $"{CommandArgs.Target} aims a kind=missile; leave it out for other kinds"
            : args.ContainsKey(CommandArgs.Guide) ? $"{CommandArgs.Guide} names the radar unit that launches a kind=missile; leave it out for other kinds"
            : null;
    }

    /// <summary>
    /// The game's own Rewired actions, less the <see cref="NeverHeld"/> ones. A mod can add more, so lint only warns
    /// about a hold of a name outside this list; in game the controller carries every action in Rewired's own list, a mod's
    /// included, and refuses a name that isn't there.
    /// </summary>
    public static readonly string[] GameActions =
    {
        "Axis Modifier", "Brake", "Cancel", "Cancel Chat", "Center", "Change Spectate Faction", "Countermeasures", "Custom Axis 1",
        "Cycle Look At", "DeleteUnit", "Eject", "Fire", "Flight Assist", "FocusUnit", "FOV", "Free Look", "Gear", "GraphDebug", "Jump Map",
        "Link Guns", "Map", "MissionDebug", "Move Lateral", "Move Longitudinal", "Move Map Horizontal",
        "Move Map Vertical", "Move Vertical", "Nav Lights", "Next Countermeasure", "Next Weapon", "Night Vis", "Open Chat", "Pan View", "Pause", "PerfDebug", "Pitch", "Previous Weapon", "Radar", "Radial Menu",
        "Radial Menu Horizontal", "Radial Menu Vertical", "Roll", "RotateUnitMode", "Select", "SelectUnitMode", "Slow Motion",
        "Spectate Next Aircraft", "Spectate Previous Aircraft", "Submit Chat", "Switch View", "Throttle", "Tilt View", "Toggle Engine",
        "ToggleHoldSelectedUnits", "ToggleLeftPanel", "TranslateUnitMode", "Turret Control", "Weapon Wheel", "Yaw", "Zoom View",
    };

    /// <summary>The game's actions a hold refuses, with why: each reaches past the test, to other players or to files outside the run folder.</summary>
    static readonly Dictionary<string, string> NeverHeld = new()
    {
        ["VoteKickYes"] = "it votes on kicking a player",
        ["VoteKickNo"] = "it votes on kicking a player",
        ["TacviewToggleRecording"] = "it records to a file outside the run folder",
    };

    /// <summary>The actions the controller also carries as an axis, held at a value from -1 to 1 with <c>value=</c>.</summary>
    public static readonly string[] AxisActions = { "Pan View", "Tilt View", "Zoom View", "Pitch", "Roll", "Yaw", "Throttle" };

    /// <summary>The zoom levels the game's own wheel stops at on the full map (DynamicMap.MapControls).</summary>
    public const float MinMapZoom = 1, MaxMapZoom = 40;

    static readonly string[] MapView = { CommandArgs.Zoom, CommandArgs.Center };

    static readonly string[] Hold = { CommandArgs.Hold, CommandArgs.Dir, CommandArgs.Value, CommandArgs.Seconds };

    /// <summary>The actions whose value is how many sim seconds the button is held.</summary>
    public static readonly string[] Held = { CommandArgs.Fire, CommandArgs.Flares, CommandArgs.Chaff, CommandArgs.Jammer };

    /// <summary>Why <paramref name="args"/> are neither one action nor a whole hold, or null when they are one.</summary>
    public static string? ArgsError(IReadOnlyDictionary<string, string> args)
    {
        if (args.ContainsKey(CommandArgs.Damage) || args.ContainsKey(CommandArgs.Amount))
        {
            return DamageError(args);
        }

        if (args.TryGetValue(CommandArgs.Map, out var map))
        {
            return MapError(map, args);
        }

        if (!args.TryGetValue(CommandArgs.Hold, out var action))
        {
            var (key, value) = args.FirstOrDefault();
            return args.Count != 1 || Hold.Contains(key) || MapView.Contains(key)
                ? $"takes exactly one action (valid: {string.Join(", ", CommandNames.StepArgs[CommandNames.Act].Except(Hold).Except(MapView))}), or hold with dir or value, and seconds"
                : key == CommandArgs.Service && value != "true" ? "use service=true"
                : Held.Contains(key) ? SecondsError(key, value)
                : key == CommandArgs.Click && string.IsNullOrWhiteSpace(value) ? "click=<name>: name a UI graphic's GameObject (call ui lists them)"
                : key == CommandArgs.Click && InputRules.NthError(value) is { } uncounted ? $"click={uncounted}" : null;
        }

        args.TryGetValue(CommandArgs.Dir, out var dir);
        args.TryGetValue(CommandArgs.Seconds, out var seconds);
        if (args.Keys.Except(Hold).FirstOrDefault() is { } other) return $"hold takes dir or value, and seconds, not {other}";
        if (string.IsNullOrWhiteSpace(action)) return "hold=<action>: name an action (lint --list prints the game's own)";
        if (NeverHeld.TryGetValue(action, out var never)) return $"hold={action} is never pressed: {never}";
        if (args.TryGetValue(CommandArgs.Value, out var axisValue))
        {
            return dir != null ? "hold takes dir (a button) or value (an axis), not both"
                : !AxisActions.Contains(action) ? $"hold={action} value= holds an axis, which the controller carries for {string.Join(", ", AxisActions)}: hold {action} with dir=+|-"
                : !float.TryParse(axisValue, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || !(v >= -1 && v <= 1) ? $"value={axisValue}: hold the axis at a number from -1 to 1"
                : SecondsError(CommandArgs.Seconds, seconds);
        }

        return dir is not (CommandArgs.Plus or CommandArgs.Minus) ? $"dir={dir}: hold the action's positive (dir=+) or negative (dir=-) direction, or an axis at value=<-1..1>"
            : SecondsError(CommandArgs.Seconds, seconds);
    }

    static string? MapError(string map, IReadOnlyDictionary<string, string> args)
    {
        if (map is not (CommandArgs.Open or CommandArgs.Close)) return $"map={map}: open or close the full map (map=open, map=close)";
        if (args.Keys.FirstOrDefault(k => k != CommandArgs.Map && !(map == CommandArgs.Open && MapView.Contains(k))) is { } other)
            return $"map={map} takes {(map == CommandArgs.Open ? "only zoom and center" : "no other argument")}, not {other}";
        if (args.TryGetValue(CommandArgs.Zoom, out var zoom)
            && !(float.TryParse(zoom, NumberStyles.Float, CultureInfo.InvariantCulture, out float level) && level >= MinMapZoom && level <= MaxMapZoom))
            return $"zoom={zoom}: the full map's zoom level, a number from {MinMapZoom} to {MaxMapZoom} as the game's own wheel stops there";
        return args.TryGetValue(CommandArgs.Center, out var center) && string.IsNullOrWhiteSpace(InputRules.MapIconUnit(center))
            ? $"center={center}: name a unit, center=unit:<UniqueName> or center=unit:own" : null;
    }

    public static string? DamageError(IReadOnlyDictionary<string, string> args) =>
        args.Count != 2 || !args.TryGetValue(CommandArgs.Damage, out var part) || string.IsNullOrWhiteSpace(part)
            || !args.TryGetValue(CommandArgs.Amount, out var amount)
            || !float.TryParse(amount, NumberStyles.Float, CultureInfo.InvariantCulture, out float n) || float.IsNaN(n) || n < 0 || n > 1
            ? "damage takes damage=<part name or all> amount=<0..1>, the fraction of 100 hit points to remove" : null;

    /// <summary>The refusal of <c>act fire</c> on a guided missile with an empty target list, which the game would launch unguided.</summary>
    public static string NoTargetError(string weapon) =>
        $"{weapon} is guided and the target list is empty, so the game would launch it unguided: act target=<UniqueName> first. "
        + "For a target to shoot at, spawn one ahead with spawn kind=aircraft|vehicle|ship type=<jsonKey> faction=<an opposing faction> back_m=-3000 name=T1 "
        + "(a negative back_m is ahead; an aircraft also needs speed_mps=<m/s>), wait for contacts.T1.live, then act target=T1, as examples/actions/fire_at_target.scenario.jsonc does";

    static string? SecondsError(string name, string? value) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float s) && s > 0 && s <= CommandArgs.MaxHoldS ? null
            : $"{name}={value}: hold it for a number of sim seconds above 0, at most {CommandArgs.MaxHoldS}";
}
