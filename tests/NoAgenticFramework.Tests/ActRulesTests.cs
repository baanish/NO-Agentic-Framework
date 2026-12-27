using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The pure rule of act: one action, or a whole hold on the input controller.</summary>
internal static class ActRulesTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("nearest sea keeps water, takes the first wet ring and stops at 25 km", NearestSea),
        ("a ship must spawn at rest within a tenth of a metre of the chosen sea point", ShipSpawn),
        ("act's arguments: one action, or hold with any action name and dir + or -, or an axis action and a value from -1 to 1, and seconds above 0 up to 30; fire and the countermeasures take the same seconds", Args),
        ("act fire's refusal of a guided missile with no target names the spawn, contact and target steps that give it one", NoTarget),
        ("spawn's arguments: an aircraft or missile needs speed_mps, offsets are finite numbers, a vehicle or ship takes no height or speed, only a missile a target or guide, and only a vehicle or ship a store", SpawnArgs),
        ("act targets preserve exact names and order, accept each all-kind, and refuse empty names, duplicates and unknown kinds", Targets),
    };

    static void NearestSea()
    {
        Expect(ActRules.NearestSea((x, z) => true) == (0, 0), "already at sea");
        Expect(ActRules.NearestSea((x, z) => z >= 500 || x >= 750) is { Z: 500 } point && Math.Abs(point.X) < 0.01, "north is closer than east");
        Expect(ActRules.NearestSea((x, z) => x >= 25000) == (25000, 0), "the last ring is included");
        Expect(ActRules.NearestSea((x, z) => x > 25000) is null, "no sea in range");
    }

    static void ShipSpawn()
    {
        Expect(ActRules.ShipSpawnError(0.1f, 0, 0) is null, "within the range reply's precision");
        foreach (float offset in new[] { 0.11f, 30000f, float.NaN, float.PositiveInfinity })
            Expect(ActRules.ShipSpawnError(offset, 0, 0) is not null, $"off station by {offset} m");
        Expect(ActRules.ShipSpawnError(0, 29, 0) is not null, "falling");
        Expect(ActRules.ShipSpawnError(0, 0, 1) is not null, "turning");
    }

    static string? Error(params (string Key, string Value)[] args) => ActRules.ArgsError(args.ToDictionary(a => a.Key, a => a.Value));

    static void NoTarget() =>
        ExpectText(ActRules.NoTargetError("AAM-29"),
            "AAM-29 is guided and the target list is empty, so the game would launch it unguided: act target=<UniqueName> first. "
            + "For a target to shoot at, spawn one ahead with spawn kind=aircraft|vehicle|ship type=<jsonKey> faction=<an opposing faction> back_m=-3000 name=T1 "
            + "(a negative back_m is ahead; an aircraft also needs speed_mps=<m/s>), wait for contacts.T1.live, then act target=T1, as examples/actions/fire_at_target.scenario.jsonc does");

    static void SpawnArgs()
    {
        static string? Spawn(string kind, params (string Key, string Value)[] args) => ActRules.SpawnArgsError(kind, args.ToDictionary(a => a.Key, a => a.Value));
        const string Flying = "speed_mps is a required number, and back_m, left_m and down_m are numbers (0 when left out)";
        const string Resting = "back_m and left_m are numbers (0 when left out)";

        foreach (var kind in new[] { "aircraft", "missile" })
        {
            Expect(Spawn(kind, ("speed_mps", "150"), ("back_m", "-2500"), ("left_m", "10.5"), ("down_m", "-300")) is null, $"{kind} at a speed and offsets");
            Expect(Spawn(kind, ("speed_mps", "0")) is null, $"{kind} at rest, offsets left out");
            ExpectText(Spawn(kind, ("back_m", "-2500")) ?? "", Flying);
            foreach (var bad in new[] { "fast", "", "true", "NaN", "1E+39" })
            {
                ExpectText(Spawn(kind, ("speed_mps", bad)) ?? "", Flying);
                foreach (var offset in new[] { "back_m", "left_m", "down_m" })
                    ExpectText(Spawn(kind, ("speed_mps", "150"), (offset, bad)) ?? "", Flying);
            }
        }

        foreach (var (kind, surface) in new[] { ("vehicle", "ground"), ("ship", "sea") })
        {
            Expect(Spawn(kind) is null && Spawn(kind, ("back_m", "-8000"), ("left_m", "50")) is null, $"{kind} with or without offsets");
            ExpectText(Spawn(kind, ("back_m", "far")) ?? "", Resting);
            ExpectText(Spawn(kind, ("left_m", "far")) ?? "", Resting);
            foreach (var key in new[] { "down_m", "speed_mps" })
                ExpectText(Spawn(kind, (key, "0")) ?? "", $"a {kind} sits on the {surface} at rest: leave out down_m and speed_mps");
        }

        Expect(Spawn("missile", ("speed_mps", "500"), ("target", "own"), ("guide", "R1")) is null, "a missile takes a target and a guide");
        ExpectText(Spawn("aircraft", ("speed_mps", "150"), ("target", "own")) ?? "", "target aims a kind=missile; leave it out for other kinds");
        ExpectText(Spawn("vehicle", ("guide", "R1")) ?? "", "guide names the radar unit that launches a kind=missile; leave it out for other kinds");

        const string Store = "supply_kg is the kg left in a supply vehicle's or ship's ammunition store, 0 or more; leave it out for other kinds";
        Expect(Spawn("vehicle", ("supply_kg", "10")) is null && Spawn("ship", ("supply_kg", "0")) is null, "a vehicle or ship takes a store");
        foreach (var bad in new[] { "low", "", "NaN", "-1", " -1" })
            ExpectText(Spawn("vehicle", ("supply_kg", bad)) ?? "", Store);
        foreach (var kind in new[] { "aircraft", "missile" })
            ExpectText(Spawn(kind, ("speed_mps", "150"), ("supply_kg", "10")) ?? "", Store);
    }

    static void Targets()
    {
        Expect(CommandArgs.ParseActTargets("Bandit 1.A", out var single, out var kind) is null && kind is null
            && single.SequenceEqual(new[] { "Bandit 1.A" }), "the single form retains the exact UniqueName");
        Expect(CommandArgs.ParseActTargets("T3,T1,T2", out var names, out kind) is null && kind is null
            && names.SequenceEqual(new[] { "T3", "T1", "T2" }), "named targets retain their supplied order");
        foreach (var expected in new[] { "missiles", "aircraft", "vehicles", "ships", "all" })
        {
            Expect(CommandArgs.ParseActTargets("all:" + expected, out names, out kind) is null && kind == expected && names.Length == 0,
                $"all:{expected} is a kind, not a unit name");
        }

        foreach (var empty in new[] { "", "T1,", ",T1", "T1,,T2", "T1, ,T2" })
        {
            ExpectText(CommandArgs.ParseActTargets(empty, out _, out _)!, $"target={empty}: needs a UniqueName or a comma-separated list of UniqueNames");
        }

        ExpectText(CommandArgs.ParseActTargets("T1,T1", out _, out _)!, "target=T1,T1: each UniqueName must appear once");
        ExpectText(CommandArgs.ParseActTargets("all:tanks", out _, out _)!, "target=all:tanks: use all:<kind> (valid: missiles, aircraft, vehicles, ships, all)");
    }

    static void Args()
    {
        Expect(Error(("click", "Option[2]")) is null && Error(("click", "Option[0]"))?.StartsWith("click=Option[0]: ") == true, "click takes a UI name counted from 1");
        Expect(Error(("service", "true")) is null, "service=true");
        ExpectText(Error(("service", "True"))!, "use service=true");
        Expect(Error(("service", "true"), ("rearm", "true")) != null, "service is a separate action");
        Expect(Error(("fire", "1")) is null && Error(("hold", "Throttle"), ("dir", "+"), ("seconds", "3")) is null && Error(("hold", "Throttle"), ("dir", "-"), ("seconds", "30")) is null,
            "one action, or a whole hold");
        Expect(Error(("hold", "Map"), ("dir", "+"), ("seconds", "0.2")) is null && Error(("hold", "Pitch"), ("dir", "-"), ("seconds", "1")) is null,
            "any game action holds as a button");
        Expect(Error(("hold", "Roll"), ("value", "-0.5"), ("seconds", "2")) is null && Error(("hold", "Zoom View"), ("value", "1"), ("seconds", "1")) is null,
            "an axis action holds at a value");
        Expect(Error(("hold", "Throttle"), ("value", "0.8"), ("seconds", "4.5")) is null && Error(("hold", "Throttle"), ("value", "-0.8"), ("seconds", "5.5")) is null,
            "Throttle holds as an axis at a value");
        foreach (var notOne in new[] { Error(("gear", "up"), ("fire", "1")), Error(("dir", "+")), Error() })
        {
            Expect(notOne!.StartsWith("takes exactly one action (valid: station, ") && notOne.EndsWith("), or hold with dir or value, and seconds") && !notOne.Contains("hold, dir"),
                $"two actions, a hold's argument alone, or none: {notOne}");
        }

        Expect(Error(("map", "open"), ("zoom", "1"), ("center", "unit:Truck 2")) is null && Error(("map", "open"), ("zoom", "40")) is null && Error(("map", "open"), ("center", "unit:own")) is null,
            "map=open takes a zoom at either limit, a unit to centre on, or both");
        foreach (var zoom in new[] { "0.99", "40.01", "NaN", "close" })
        {
            ExpectText(Error(("map", "open"), ("zoom", zoom))!, $"zoom={zoom}: the full map's zoom level, a number from 1 to 40 as the game's own wheel stops there");
        }
        foreach (var center in new[] { "Truck", "unit:", "100,100" })
        {
            ExpectText(Error(("map", "open"), ("center", center))!, $"center={center}: name a unit, center=unit:<UniqueName> or center=unit:own");
        }
        ExpectText(Error(("map", "close"), ("zoom", "4"))!, "map=close takes no other argument, not zoom");
        ExpectText(Error(("map", "open"), ("fire", "1"))!, "map=open takes only zoom and center, not fire");
        Expect(Error(("zoom", "4"))!.StartsWith("takes exactly one action (valid: station, "), "a zoom alone opens nothing");

        ExpectText(Error(("hold", "Throttle"), ("dir", "+"), ("seconds", "3"), ("fire", "1"))!, "hold takes dir or value, and seconds, not fire");
        Expect(Error(("hold", "Some Mod: Open Menu"), ("dir", "+"), ("seconds", "0.2")) is null, "a name outside the game's own is left to the game, which knows its mods' actions");
        ExpectText(Error(("hold", " "), ("dir", "+"), ("seconds", "3"))!, "hold=<action>: name an action (lint --list prints the game's own)");
        foreach (var never in new[] { "VoteKickYes", "VoteKickNo", "TacviewToggleRecording" })
        {
            Expect(Error(("hold", never), ("dir", "+"), ("seconds", "1"))?.StartsWith($"hold={never} is never pressed: ") == true, $"{never} reaches past the test, so a hold refuses it");
        }
        ExpectText(Error(("hold", "Throttle"), ("dir", "up"), ("seconds", "3"))!, "dir=up: hold the action's positive (dir=+) or negative (dir=-) direction, or an axis at value=<-1..1>");
        ExpectText(Error(("hold", "Throttle"), ("seconds", "3"))!, "dir=: hold the action's positive (dir=+) or negative (dir=-) direction, or an axis at value=<-1..1>");
        ExpectContains(Error(("hold", "Some Mod: Open Menu"), ("value", "1"), ("seconds", "3"))!, ": hold Some Mod: Open Menu with dir=+|-");
        var notAxis = Error(("hold", "Brake"), ("value", "1"), ("seconds", "3"))!;
        Expect(notAxis.StartsWith("hold=Brake value= holds an axis, which the controller carries for Pan View, ") && notAxis.EndsWith(": hold Brake with dir=+|-"),
            $"a button action held at a value names the axes: {notAxis}");
        ExpectText(Error(("hold", "Roll"), ("dir", "+"), ("value", "1"), ("seconds", "3"))!, "hold takes dir (a button) or value (an axis), not both");
        foreach (var value in new[] { "1.5", "-2", "left", "NaN" })
        {
            ExpectText(Error(("hold", "Roll"), ("value", value), ("seconds", "3"))!, $"value={value}: hold the axis at a number from -1 to 1");
        }
        Expect(ActRules.AxisActions.All(ActRules.GameActions.Contains), "every axis action is a game action");
        foreach (var seconds in new[] { "0", "30.5", "three" })
        {
            ExpectText(Error(("hold", "Throttle"), ("dir", "-"), ("seconds", seconds))!, $"seconds={seconds}: hold it for a number of sim seconds above 0, at most 30");
        }

        ExpectText(Error(("fire", "40"))!, "fire=40: hold it for a number of sim seconds above 0, at most 30");
        ExpectText(Error(("flares", "0"))!, "flares=0: hold it for a number of sim seconds above 0, at most 30");
        Expect(Error(("chaff", "30")) is null && Error(("jammer", "0.5")) is null && Error(("station", "40")) is null, "a countermeasure's seconds up to 30; a station's number is no duration");
    }
}
