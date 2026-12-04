using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;
using static NoAgenticFramework.Tests.ScenarioFileTests;

namespace NoAgenticFramework.Tests;

/// <summary>The pure rule of hangar, how lint reads a hangar step and an observer who flies from the menu, and the hangar group of the sample catalog.</summary>
internal static class HangarTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("hangar's arguments: exactly one action, station with weapon only and always, a non-negative integer station, buy, fly and close take true, fuel from 0 to 1, no empty value", Args),
        ("lint refuses a hangar step's bad arguments and a repeated field at its own step", LintArgs),
        ("an observer may step on the player's aircraft only after a hangar fly step that follows an open, and still never restarts", ObserverFliesFromMenu),
        ("an observer's menu actions but open need an earlier open, since the last close or fly", ObserverOpensMenuFirst),
        ("an observer's mission carries no playerControlled aircraft, hosting over Steam too, while a single-player run still needs exactly one", ObserverMission),
        ("every hangar path is in the catalog, blocked takes only its reasons, and can_fly and livery_loading only true or false", Catalog),
    };

    static string? Error(params (string Key, string Value)[] args) => HangarRules.ArgsError(args.ToDictionary(a => a.Key, a => a.Value));

    static void Args()
    {
        foreach (var (args, action) in new[]
        {
            (new[] { ("open", "Sandrift Airbase") }, "open"), (new[] { ("select", "Multirole1") }, "select"), (new[] { ("buy", "true") }, "buy"),
            (new[] { ("livery", "PALA Navy") }, "livery"), (new[] { ("weapon", "none"), ("station", "0") }, "weapon"), (new[] { ("weapon", "AAM2_triple_internal"), ("station", "3") }, "weapon"),
            (new[] { ("fuel", "0") }, "fuel"), (new[] { ("fuel", "0.5") }, "fuel"), (new[] { ("fuel", "1") }, "fuel"), (new[] { ("fly", "true") }, "fly"), (new[] { ("close", "true") }, "close"),
        })
        {
            string shape = string.Join(" ", args.Select(a => $"{a.Item1}={a.Item2}"));
            Expect(Error(args) is null, $"{shape} is a whole hangar action, got '{Error(args)}'");
            ExpectText(HangarRules.Action(args.ToDictionary(a => a.Item1, a => a.Item2)), action);
        }

        ExpectText(Error()!, "hangar takes exactly one of open, select, buy, livery, weapon, fuel, fly, close");
        ExpectText(Error(("station", "1"))!, "hangar takes exactly one of open, select, buy, livery, weapon, fuel, fly, close");
        ExpectText(Error(("buy", "true"), ("fly", "true"))!, "hangar takes exactly one of open, select, buy, livery, weapon, fuel, fly, close, not buy and fly together");
        ExpectText(Error(("weapon", "AAM2_triple_internal"))!, "weapon=AAM2_triple_internal needs station=<i>, the hardpoint set's index (catalog kind=hardpoints lists them)");
        ExpectText(Error(("fuel", "0.5"), ("station", "1"))!, "station= goes with weapon= only");
        foreach (var station in new[] { "-1", "1.5", "two", "" })
        {
            ExpectText(Error(("weapon", "none"), ("station", station))!, $"station={station}: a hardpoint set's index, 0 or above");
        }

        ExpectText(Error(("buy", "yes"))!, "buy=yes: use buy=true");
        ExpectText(Error(("fly", "false"))!, "fly=false: use fly=true");
        ExpectText(Error(("close", "1"))!, "close=1: use close=true");
        foreach (var fuel in new[] { "1.5", "-0.1", "full", "NaN", "" })
        {
            ExpectText(Error(("fuel", fuel))!, $"fuel={fuel}: the fuel slider's value, a number from 0 to 1");
        }

        ExpectText(Error(("select", ""))!, "select= needs a value");
        ExpectText(Error(("open", "  "))!, "open= needs a value");
        ExpectText(Error(("weapon", ""), ("station", "0"))!, "weapon= needs a value");
    }

    /// <summary>The game's menu_start: the player on the faction screen with no aircraft, observed.</summary>
    const string MenuStart = "\"mission\": \"menu_start\", \"observe\": true, \"mods\": \"clean\",";

    const string Fly = "{ \"hangar\": { \"fly\": true } }";

    /// <summary>The menu opened, then Fly pressed: an observer's way into an aircraft.</summary>
    const string OpenFly = "{ \"hangar\": { \"open\": \"Sandrift Airbase\" } }, " + Fly;

    static void LintArgs()
    {
        ExpectText(Errors("{ \"hangar\": { \"buy\": \"yes\" } }, " + Check).Single(), "steps[0].hangar: buy=yes: use buy=true");
        ExpectText(Errors(Check + ", { \"hangar\": { \"weapon\": \"none\", \"fuel\": 0.5 } }").Single(),
            "steps[1].hangar: hangar takes exactly one of open, select, buy, livery, weapon, fuel, fly, close, not weapon and fuel together");
        ExpectText(string.Join(" | ", Errors("{ \"hangar\": { \"open\": \"Sandrift Airbase\" } }, { \"hangar\": { \"fly\": true, \"fly\": false } }, { \"wait\": { \"path\": \"own.alive\", \"eq\": true }, \"timeout\": 30 }, " + ObserverCheck, MenuStart)),
            "steps[1].hangar: duplicate field \"fly\"");
        var s = Parse("{ \"hangar\": { \"open\": \"Sandrift Airbase\" } }, { \"hangar\": { \"weapon\": \"none\", \"station\": 2 } }, { \"hangar\": { \"fuel\": 0.25 } }, " + Fly + ", " + ObserverCheck, MenuStart);
        ExpectText(string.Join(" | ", s.Steps.Take(4).Select(step => string.Join(" ", step.Args.Prepend(step.Kind)))), "hangar open=Sandrift Airbase | hangar weapon=none station=2 | hangar fuel=0.25 | hangar fly=true");
    }

    static void ObserverFliesFromMenu()
    {
        const string Select = "{ \"hangar\": { \"open\": \"Sandrift Airbase\" } }, { \"hangar\": { \"select\": \"Multirole1\" } }";
        foreach (var (step, refused) in new[]
        {
            ("{ \"fly\": { \"mode\": \"off\" } }", "fly mode=off needs the player's aircraft"),
            ("{ \"wait\": { \"path\": \"own.alive\", \"eq\": true }, \"timeout\": 30 }", "own.alive reads the player's aircraft"),
            ("{ \"mass\": {} }", "mass needs the player's aircraft"),
            ("{ \"wait\": { \"event\": \"mass\" }, \"timeout\": 30 }", "mass is an event on the player's aircraft"),
        })
        {
            ExpectText(Errors(step + ", " + ObserverCheck, MenuStart).Single(), $"steps[0]: {refused}, and an observer has none");
            ExpectText(Errors(Select + ", " + step + ", " + ObserverCheck, MenuStart).Single(), $"steps[2]: {refused}, and an observer has none");
            Parse(OpenFly + ", " + step + ", " + ObserverCheck, MenuStart);
        }

        Parse(OpenFly + ", { \"camera\": { \"mode\": \"cockpit\", \"hdg_deg\": 0, \"pitch_deg\": 0 } }, { \"check\": { \"path\": \"own.type\", \"eq\": \"Multirole1\" } }", MenuStart);
        ExpectText(Errors("{ \"restart\": {} }, " + ObserverCheck, MenuStart).Single(), "steps[0]: restart needs the player's aircraft, and an observer has none");
        ExpectText(Errors(OpenFly + ", { \"restart\": {} }, " + ObserverCheck, MenuStart).Single(),
            "steps[2]: restart reloads the mission to the faction screen, where an observer has no aircraft for mission_ready to wait on");
    }

    static void ObserverOpensMenuFirst()
    {
        const string Open = "{ \"hangar\": { \"open\": \"Sandrift Airbase\" } }", Close = "{ \"hangar\": { \"close\": true } }";
        string Refused(string action) => $"hangar {action} acts on the aircraft menu, which no earlier hangar open has opened since the last close or fly; open it first with \"open\": \"<airbase>\"";
        foreach (var (step, action) in new[]
        {
            (Fly, "fly"), ("{ \"hangar\": { \"select\": \"Multirole1\" } }", "select"), ("{ \"hangar\": { \"buy\": true } }", "buy"),
            ("{ \"hangar\": { \"livery\": \"PALA Navy\" } }", "livery"), ("{ \"hangar\": { \"station\": 0, \"weapon\": \"none\" } }", "weapon"), ("{ \"hangar\": { \"fuel\": 0.5 } }", "fuel"),
            (Close, "close"),
        })
        {
            ExpectText(Errors(step + ", " + ObserverCheck, MenuStart).Single(), "steps[0]: " + Refused(action));
            ExpectText(Errors(Open + ", " + Close + ", " + step + ", " + ObserverCheck, MenuStart).Single(), "steps[2]: " + Refused(action));
            // A Fly the game accepts leaves no menu, and the plugin refuses menu actions for a player with an aircraft.
            ExpectText(Errors(OpenFly + ", " + step + ", " + ObserverCheck, MenuStart).Single(), "steps[2]: " + Refused(action));
            Parse(Open + ", " + step + ", " + ObserverCheck, MenuStart);
        }

        // A Fly with no open is refused in game, so it gives the observer no aircraft for the steps after it.
        ExpectText(string.Join(" | ", Errors(Fly + ", { \"wait\": { \"path\": \"own.alive\", \"eq\": true }, \"timeout\": 30 }, " + ObserverCheck, MenuStart)),
            "steps[0]: " + Refused("fly") + " | steps[1]: own.alive reads the player's aircraft, and an observer has none");
        Parse(Open + ", " + Close + ", " + Open + ", " + Fly + ", { \"wait\": { \"path\": \"own.alive\", \"eq\": true }, \"timeout\": 30 }, " + ObserverCheck, MenuStart);
    }

    /// <summary>Modelled on the five mission rules: menu_start carries no playerControlled aircraft, airborne one, bad.mission.json two.</summary>
    static void ObserverMission()
    {
        string none = File.ReadAllText(Path.Combine(Templates, "menu_start.mission.json")), one = File.ReadAllText(Path.Combine(Templates, "airborne.mission.json"));
        string two = File.ReadAllText(Fixture("bad.mission.json"));
        Expect(MissionLint.Errors(none, observe: true).Count == 0 && MissionLint.Errors(none, steamHost: true, observe: true).Count == 0,
            "an observer's mission carries no playerControlled aircraft, hosting over Steam too");
        ExpectText(MissionLint.Errors(none).Single(), "0 aircraft have \"playerControlled\": true; a single-player run needs exactly one");
        Expect(MissionLint.Errors(one).Count == 0, "one playerControlled aircraft passes for a run");
        const string Seated = "aircraft have \"playerControlled\": true; an observer's mission has none, since the game seats the first player in one (a Steam host too), "
            + "where hangar open and every aircraft step are refused; leave them out, as menu_start does: players who join an observing host come in through the aircraft menu";
        ExpectText(MissionLint.Errors(one, observe: true).Single(), "1 " + Seated);
        ExpectText(MissionLint.Errors(one, steamHost: true, observe: true).Single(), "1 " + Seated);
        ExpectText(MissionLint.Errors(two, steamHost: true, observe: true).Single(e => e.Contains("playerControlled")), "2 " + Seated);
        // A joining observer is not the first player: it watches once the players before it hold every slot, so none is counted.
        Expect(!MissionLint.Errors(one, steamHost: true, observe: true, joined: true).Any(e => e.Contains("playerControlled"))
            && !MissionLint.Errors(none, steamHost: true, observe: true, joined: true).Any(e => e.Contains("playerControlled")), "a joined observer's slots");
        ExpectText(Errors(Check, "\"mission\": \"menu_start\", \"mods\": \"clean\",").Single(), "mission menu_start: 0 aircraft have \"playerControlled\": true; a single-player run needs exactly one");
    }

    static void Catalog()
    {
        string prefix = HangarRules.Group + ".";
        ExpectText(string.Join(", ", SampleFields.All.Where(p => p.StartsWith(prefix, StringComparison.Ordinal)).Order()),
            "hangar.airbase, hangar.aircraft, hangar.aircraft.count, hangar.allocation, hangar.blocked, hangar.can_fly, hangar.cost, hangar.description, hangar.fuel_frac, "
            + "hangar.liveries, hangar.liveries.count, hangar.livery, hangar.livery_loading, hangar.name, hangar.open, hangar.owned, hangar.preview, hangar.selected, hangar.weapons, hangar.weapons.count");
        ExpectText(Errors("{ \"check\": { \"path\": \"hangar.blocked\", \"eq\": \"no_money\" } }", MenuStart)[0],
            "steps[0].check.eq: hangar.blocked is one of none, no_preview, not_owned, loadout_cost, warheads, never \"no_money\"");
        foreach (var reason in HangarRules.BlockedReasons)
        {
            Parse($"{{ \"check\": {{ \"path\": \"hangar.blocked\", \"eq\": \"{reason}\" }} }}", MenuStart);
        }

        ExpectContains(Errors("{ \"check\": { \"path\": \"hangar.can_fly\", \"eq\": 1 } }", MenuStart)[0], "steps[0].check: hangar.can_fly is true or false, so it takes \"eq\": true or false");
        ExpectContains(Errors("{ \"check\": { \"path\": \"hangar.can_fly\", \"eq\": \"yes\" } }", MenuStart)[0], "hangar.can_fly is true or false");
        Parse("{ \"check\": { \"path\": \"hangar.can_fly\", \"eq\": false } }", MenuStart);
        ExpectContains(Errors("{ \"check\": { \"path\": \"hangar.livery_loading\", \"eq\": 0 } }", MenuStart)[0], "steps[0].check: hangar.livery_loading is true or false");
        Parse("{ \"check\": { \"path\": \"hangar.livery_loading\", \"eq\": false } }", MenuStart);
    }
}
