using System.Text.RegularExpressions;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>Loading scenarios: the bundled ones, and every mistake refused with the valid set before any launch.</summary>
internal static class ScenarioFileTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("helicopter flight checks the mission player type and gives an aircraft override priority", HelicopterFlight),
        ("every bundled scenario and example lints clean under its file's name, and every selftest case has its scenario", BundledScenariosLint),
        ("the war template is stock, flies its header's aircraft, places 32 AI fighters and 150 ground units half a side, adds 12 aircraft a side before each later window, and gates each window on that crowd, the player near the ground lines and a launch, and records the nearest AI aircraft just before each window and just after it", WarTemplateIsAStockCrowd),
        ("an unknown condition field is refused with the valid fields", UnknownConditionField),
        ("an unknown path is refused with the valid paths", UnknownPath),
        ("near takes a tol, and tol without near is refused", TolWithoutNear),
        ("launch ignores the steps but lints the rest", LaunchIgnoresSteps),
        ("stage reads and validates launch steps without requiring a verdict check", StageReadsSteps),
        ("hide_join_notice is listed, defaults off and can only be enabled in offline single player", HideJoinNotice),
        ("expected_errors is listed with its fields, reads source, contains and min (1 by default), and refuses a bad entry, a repeat, no plugins entry, a group, the framework and Unity Log", ExpectedErrors),
        ("throttle_settings is listed, leaves both settings to the player by default and takes relative and negative as true or false, either or both", ThrottleSettings),
        ("own.afterburner is a number path a check can compare", AfterburnerPath),
        ("a run scenario needs a steps field", StepsRequired),
        ("the shared loader refuses a measurement without a record", MeasureWithoutRecord),
        ("the shared loader refuses a record-only scenario without measure", RecordWithoutMeasure),
        ("lint points to the last require when no assertion is a check", RequireWithoutCheck),
        ("saved loadouts validate their shape offline and their count against the game's hardpoint sets", SavedLoadoutCounts),
        ("mods defaults to mirror; a tier this build doesn't run is refused", Tiers),
        ("a hold of an action the game doesn't have lints with a warning that names the closest ones, since a mod may add it", HeldActionNames),
        ("--seed refuses a group, an online session, --uncapped, a frame-time step and a video step, and passes an offline scenario or no seed", SeedRefusal),
        ("a wait or log without a timeout is refused", WaitWithoutTimeout),
        ("sleep counts sim seconds from its first sample without a condition", Sleep),
        ("every error is reported, not only the first", AllErrors),
        ("a plugins entry listed twice is refused", PluginsEntryTwice),
        ("duplicate scenario fields cannot override the tier or reverse a check", DuplicateScenarioFields),
        ("an invalid Unicode field name reports its containing object", InvalidFieldName),
        ("a bound of the wrong type for its path is refused", BoundOfTheWrongType),
        ("a timeout shorter than the hold and for windows is refused", TimeoutTooShort),
        ("the timeout budget follows the speed plan and its 1x windows", PlannedHoldBudget),
        ("staging plays at 1x despite a faster scenario speed", StagedHoldBudget),
        ("automatic slow motion lengthens a hold", SlowHoldBudget),
        ("runs accept a five-hour timeout and refuse anything longer", TimeoutCap),
        ("conditions nest: all, any and not over fields, events and logs", ConditionsNest),
        ("an unknown event or event field is refused with the valid set", UnknownEvent),
        ("a missile path or filter names an earlier spawn, and a spawn name is one unique path segment", MissilePathsNeedASpawn),
        ("a string outside a path's or event field's fixed values is refused", ChoicesAreChecked),
        ("an event filter of the wrong type is refused", EventFilterOfTheWrongType),
        ("command size includes the JSON envelope and escaped arguments", CommandSize),
        ("lint counts the generated UI watch and config dry runs", GeneratedCommandSize),
        ("since must name an earlier mark step", SinceNeedsAnEarlierMark),
        ("a log regex that doesn't compile is refused", BadRegex),
        ("an unknown command argument is refused with that command's arguments", UnknownCommandArgument),
        ("lint forwards both drag anchors, rejects a bad anchor, and lists both arguments", InputAnchors),
        ("a catalog step takes a known kind, and a type with hardpoints only", CatalogArgs),
        ("every name lint lists as valid appears in lint --list", ListIsComplete),
        ("lint reports repeated pose arguments in both fly and spawn steps", RepeatedPoseArguments),
        ("lint --list includes the call-only handoff argument", HandoffArguments),
        ("the five mission rules, each with its own error", MissionRules),
        ("a MapKey path that names no map, such as a terrain's folder name, is a lint error naming every path the game loads; each map's own paths and an empty one pass", MapKeyPaths),
        ("a contact path names a unit the mission places, never the player's own aircraft or scenery", ContactsByName),
        ("ui paths and named checks name a watched UI name, and each named check's fields are checked", UiNamesAndNamedChecks),
        ("a container watch supplies combined text to ordinary visible checks", UiContainerWatch),
        ("config seeds and steps take their arguments; a seed is a string, a number or true/false", ConfigArguments),
        ("a config step needs a value, and in clean a config GUID must be a plugin the run loads", ConfigLint),
        ("config_menu takes show=true with optional search, hover and click, or show=false alone", ConfigMenuArgs),
        ("track takes exactly one of unit or release, each naming a mission unit or an earlier spawn, and lint refuses the rest at its step", TrackArgs),
        ("track_end and missile_end accept only their own reasons", TrackEnd),
        ("kill's by takes a unit's name, not one of the writers time_scale's by names", KillBy),
        ("a freeze pairs with an unfreeze after it, nests in none, and holds no time, restart or slices step; its holds count wall seconds in the budget", FreezePairs),
        ("a missing or wrong-shaped ui gets one error naming it; with_text \"\" is refused; a screenshot names one file, unique in any case", UiArgumentsAndShots),
        ("a unit spawn's name keys contacts and act targets until a restart; an act step does one thing", ActsAndUnitSpawns),
        ("service and respawn require the host in multiplayer and respawn preserves marks", ServiceAndRespawn),
        ("nearest_sea is a ship boolean and avoids the warning for a spawn at a parked player", ShipSpawn),
        ("air_defence is a ship boolean passed to the spawn, and lint refuses it on other kinds", ShipAirDefence),
        ("a missile spawn's guide names an earlier unit spawn and is passed on, and lint refuses it on other kinds or an unknown unit", MissileGuide),
        ("an aircraft spawn without speed_mps is a lint error", SpawnArgs),
        ("act rearm takes only true and only offline", Rearm),
        ("ai and analyze steps name units, shot_valid an earlier analysis, and a condition reads the player tier or the truth tier, never both", AiStepsAndTruthTier),
        ("a record step reads a path, or an event's field since a mark; a measurement needs a record and no check, any other scenario a check", RecordsAndMeasure),
        ("truth.units, truth.missiles and seen_by_enemy are truth paths, keyed by mission unit and missile spawn, typed, with fixed values", TruthPaths),
        ("a slices step names a setting, its on and off values and its timing, count a multiple of 4, and holds for the time it takes", Slices),
        ("a named value takes its fields and in a condition one comparator; a record of one, or on_minus_off or change anywhere, needs since; log_value needs a group; change reads a number path", NamedValues),
        ("sample_hz is a whole number from 1 to 100, and an engine path keys an engine by its index", SampleRateAndEngines),
        ("an own missile path keys a missile by its launch number from 1, and max reads its peak as a record", OwnMissiles),
        ("a station path keys a station by its index from 0", OwnStations),
        ("truth.own_missiles keys the player's missile by its launch number, an observer can't read it, and missile_end filters on the unit struck", OwnMissileTruth),
        ("a catalog path written with * for its key is refused in every step that reads a path, naming the key a run reads and the list's count, unless a step declared * as the key", KeyPlaceholderPaths),
        ("time accepts numeric scales from 0 to 4 and refuses missing, nonnumeric or out-of-range scales", TimeScaleRange),
        ("lockstep takes positive step counts or off, and a held scenario cannot wait for a stamped command", Lockstep),
        ("the minimum wall-time budget follows requested acceleration, resume and restart", AcceleratedTimeoutBudget),
        ("speed is a number above 0 up to 4; a group takes only 1, and a speed beside the scenario's own time steps is refused", SpeedField),
        ("builtin:<name> runs one of the game's own missions as an observer, which reads faction counts and refuses every step on the player's aircraft", BuiltInObserver),
    };

    static void HideJoinNotice()
    {
        const string optIn = " \"hide_join_notice\": true,";
        const string offlineOnly = "hide_join_notice: only offline single player can hide the join notice";
        ExpectContains(ScenarioFile.List(Templates), "hide_join_notice");
        Expect(!Parse(Check).HideJoinNotice, "the notice stays visible by default");
        Expect(!Parse(Check, Top + " \"hide_join_notice\": false,").HideJoinNotice, "false leaves the notice visible");
        Expect(Parse(Check, Top + optIn).HideJoinNotice, "true hides the notice");
        ExpectText(Errors(Check, Top + " \"hide_join_notice\": \"true\",")[0], "hide_join_notice: true or false");
        const string group = "\"mission\": \"group_airborne\", \"peers\": { \"host\": { \"role\": \"host\", \"mods\": \"clean\" }, \"client\": { \"role\": \"client\", \"mods\": \"none\" } },";
        ExpectText(Errors(Check, group + optIn)[0], offlineOnly);
        string scenario = $"{{ {Top} {optIn} \"steps\": [ {Check} ] }}";
        ExpectText(Refused(() => ScenarioFile.Parse(scenario, Templates, "test", Templates, steamHost: true))[0], offlineOnly);
        ExpectText(Refused(() => ScenarioFile.Parse(scenario, Templates, "test", Templates, joined: true))[0], offlineOnly);
    }

    static void HelicopterFlight()
    {
        string dir = Path.Combine(RepoRoot, "examples", "flight");
        const string mission = "\"mission\": \"face_target.mission.json\", \"mods\": \"clean\",";
        const string taxi = "{ \"fly\": { \"mode\": \"taxi\" } }, ";
        ExpectContains(Errors(taxi + Check, mission, dir)[0], "no taxi");
        Parse(taxi + Check, mission + "\"aircraft\": \"Fighter1\",", dir);
        const string hold = "{ \"fly\": { \"mode\": \"hold\", \"hdg_deg\": 30, \"alt_agl_m\": 150, \"pitch_deg\": 5 } }, ";
        Parse(hold + Check, mission, dir);
        Parse(hold + Check, Top + "\"aircraft\": \"ModHelo\",");
        ExpectContains(Errors(hold + Check, Top)[0], "requires a helicopter");
        const string helo = Top + "\"aircraft\": \"AttackHelo1\",";
        ExpectContains(Errors(taxi + Check, helo)[0], "no taxi");
        ExpectContains(Errors("{ \"fly\": { \"mode\": \"ai\" } }, " + Check, helo)[0], "callback");
        ExpectContains(Errors("{ \"fly\": { \"mode\": \"land\", \"target\": \"Base\" } }, " + Check, helo)[0], "vertical");
        Parse("{ \"fly\": { \"mode\": \"takeoff\", \"hdg_deg\": 30, \"alt_agl_m\": 150 } }, { \"fly\": { \"mode\": \"land\" } }, " + Check, helo);
        ExpectContains(Errors(taxi + Check, Top + "\"aircraft\": \"QuadVTOL1\",")[0], "tiltwing");
        const string select = """{ "hangar": { "open": "Base" } }, { "hangar": { "select": "AttackHelo1" } }, """;
        const string fly = """{ "hangar": { "fly": true } }, """;
        const string change = select + fly;
        Parse(change + hold + Check, Top);
        ExpectContains(Errors(change + taxi + Check, Top)[0], "no taxi");
        Parse(select + """{ "act": { "click": "Fighter" } }, """ + fly + taxi + Check, Top);
        Parse(select + """{ "input": { "button": "left", "press": "tap", "frames": 2 } }, """ + fly + taxi + Check, Top);
        Parse(select.Replace("AttackHelo1", "Fighter1") + """{ "act": { "click": "Fly" } }, """ + taxi + Check, helo);
        Parse("""{ "act": { "eject": true } }, { "act": { "click": "Fly" } }, """ + taxi + Check, helo);
        Parse(change.Replace("AttackHelo1", "Fighter1") + taxi + Check, helo);
        ExpectContains(Errors(change + """{ "restart": {} }, """ + hold + Check, Top)[0], "requires a helicopter");
        const string respawn = """{ "respawn": { "airbase": "Sandrift Airbase", "aircraft": "AttackHelo1" } }, """;
        Parse(respawn + hold + Check, Top);
        ExpectContains(Errors(respawn + taxi + Check, Top)[0], "no taxi");
        Parse(respawn.Replace("AttackHelo1", "Multirole1") + taxi + Check, helo);
        ExpectContains(Errors(respawn + """{ "restart": {} }, """ + hold + Check, Top)[0], "requires a helicopter");
        ExpectContains(Errors("""{ "fly": { "mode": "hold", "x": 0, "z": 0, "alt_agl_m": 100 } }, """ + Check, Top)[0], "requires a helicopter");
        ExpectContains(ScenarioFile.List(Templates), "mode=hold alt_agl_m= hdg_deg= [pitch_deg=]");
    }

    static void ExpectedErrors()
    {
        string folder = AppContext.BaseDirectory.Replace('\\', '/').TrimEnd('/');
        string top = $"{Top} \"plugins\": [\"{folder}\"],";
        string Field(string entries) => $"{top} \"expected_errors\": [ {entries} ],";
        ExpectContains(ScenarioFile.List(Templates), "Expected errors (\"expected_errors\": [ { fields } ], min defaults to 1; use retracted_by instead for one optional error followed by its retraction): source, contains, min, retracted_by");
        Expect(Parse(Check, top).ExpectedErrors.Count == 0, "no field expects no error");
        var expected = Parse(Check, Field("{ \"source\": \"My Mod\", \"contains\": \"boom\" }, { \"source\": \"My Mod\", \"contains\": \"bang\", \"min\": 3 }")).ExpectedErrors;
        Expect(expected.SequenceEqual(new[] { new ExpectedError("My Mod", "boom", 1), new ExpectedError("My Mod", "bang", 3) }), "two entries, min 1 by default: " + string.Join(", ", expected));
        var optional = Parse(Check, Field("""{ "source": "My Mod", "contains": "INERT", "retracted_by": "RETRACTED" }""")).ExpectedErrors.Single();
        Expect(optional == new ExpectedError("My Mod", "INERT", 0, "RETRACTED"), $"unexpected rule: {optional}");
        ExpectText(Errors(Check, Field("""{ "source": "My Mod", "contains": "boom", "retracted_by": " " }"""))[0],
            "expected_errors[0].retracted_by: nonblank text in a later line from the same plugin");
        ExpectText(Errors(Check, Field("""{ "source": "My Mod", "contains": "boom", "retracted_by": "fixed", "min": 1 }"""))[0],
            "expected_errors[0]: use min for a required error or retracted_by for an optional error, not both");
        ExpectText(Errors(Check, Field("{ \"source\": \"My Mod\", \"text\": \"boom\" }"))[0], "expected_errors[0]: unknown field \"text\" (valid: source, contains, min, retracted_by)");
        ExpectText(Errors(Check, Field("{ \"contains\": \"boom\" }"))[0], "expected_errors[0].source: the log source of a plugin under test, as in its BepInPlugin attribute");
        ExpectText(Errors(Check, Field("{ \"source\": \"My Mod\", \"contains\": \"\" }"))[0],
            "expected_errors[0].contains: the text the error line holds, matched case-sensitively anywhere in it, its stack trace included");
        ExpectText(Errors(Check, Field("{ \"source\": \"My Mod\", \"contains\": \"boom\", \"min\": 0 }"))[0], "expected_errors[0].min: a whole number of lines, 1 or more");
        ExpectText(Errors(Check, Field("{ \"source\": \"My Mod\", \"contains\": \"boom\", \"min\": 1.5 }"))[0], "expected_errors[0].min: a whole number of lines, 1 or more");
        ExpectText(Errors(Check, Field("{ \"source\": \"My Mod\", \"contains\": \"boom\" }, { \"source\": \"My Mod\", \"contains\": \"boom\", \"min\": 2 }"))[0],
            "expected_errors[1]: My Mod containing \"boom\" is already expected");
        ExpectText(Errors(Check, Field("\"boom\""))[0], "expected_errors[0]: needs an object (valid: source, contains, min, retracted_by)");
        ExpectText(Errors(Check, $"{top} \"expected_errors\": {{ }},")[0], "expected_errors: needs a list");
        ExpectText(Errors(Check, Field("{ \"source\": \"NO Agentic Framework\", \"contains\": \"boom\" }"))[0],
            "expected_errors[0].source: \"NO Agentic Framework\" is no plugin under test (the framework's own errors mean the run can't be judged, so none is expected)");
        ExpectText(Errors(Check, Field("{ \"source\": \"Unity Log\", \"contains\": \"boom\" }"))[0],
            "expected_errors[0].source: \"Unity Log\" is no plugin under test (a Unity exception counts as the plugin's whose stack frame it has, so name that plugin)");
        ExpectText(Errors(Check, Top + " \"expected_errors\": [ { \"source\": \"My Mod\", \"contains\": \"boom\" } ],")[0],
            "expected_errors: an expected error comes from a plugin under test, so list that plugin as a plugins entry");
        const string group = "\"mission\": \"group_airborne\", \"peers\": { \"host\": { \"role\": \"host\", \"mods\": \"clean\" }, \"client\": { \"role\": \"client\", \"mods\": \"none\" } },";
        ExpectText(Errors(Check, group + " \"expected_errors\": [ { \"source\": \"My Mod\", \"contains\": \"boom\" } ],")[0],
            "expected_errors: a group judges each peer's log on its own, so only a single-player run takes expected errors");
    }

    static void ThrottleSettings()
    {
        const string shape = "throttle_settings: { \"relative\": true or false, \"negative\": true or false }, either or both";
        ExpectContains(ScenarioFile.List(Templates), "throttle_settings");
        var player = Parse(Check);
        Expect(player.ThrottleRelative is null && player.ThrottleNegative is null, "without the field both settings stay the player's");
        var relative = Parse(Check, Top + " \"throttle_settings\": { \"relative\": true },");
        Expect(relative.ThrottleRelative == true && relative.ThrottleNegative is null, "relative alone leaves negative to the player");
        var both = Parse(Check, Top + " \"throttle_settings\": { \"relative\": false, \"negative\": false },");
        Expect(both.ThrottleRelative == false && both.ThrottleNegative == false, "false is a setting too, not the player's");
        foreach (var bad in new[] { "{}", "true", "{ \"relative\": \"true\" }", "{ \"negative\": 1 }" })
        {
            ExpectText(Errors(Check, Top + $" \"throttle_settings\": {bad},")[0], shape);
        }

        ExpectText(Errors(Check, Top + " \"throttle_settings\": { \"relative\": true, \"sensitivity\": 2 },")[0],
            "throttle_settings: unknown field \"sensitivity\" (valid: relative, negative)");
    }

    static void AfterburnerPath()
    {
        var s = Parse("{ \"check\": { \"path\": \"own.afterburner\", \"gt\": 0.01 } }");
        ExpectText(string.Join(", ", s.Steps[0].Condition!.Paths), "own.afterburner");
    }

    static void SpeedField()
    {
        Expect(Parse(Check).Speed is null, "no speed unless the scenario names one");
        foreach (var (text, expected) in new[] { ("0.5", 0.5), ("1", 1.0), ("2.75", 2.75), ("4", 4.0) })
        {
            Expect(Parse(Check, Top + $" \"speed\": {text},").Speed == expected, $"speed {text} is taken");
        }

        foreach (var bad in new[] { "0", "-1", "4.5", "\"4\"", "true", "null" })
        {
            ExpectText(Errors(Check, Top + $" \"speed\": {bad},")[0], "speed: " + CommandArgs.SpeedRange);
        }

        const string group = "\"mission\": \"group_airborne\", \"peers\": { \"host\": { \"role\": \"host\", \"mods\": \"clean\" }, \"client\": { \"role\": \"client\", \"mods\": \"none\" } },";
        ExpectText(Errors(Check, group + " \"speed\": 4,")[0], "speed: a group refuses time, so it plays at 1x");
        Expect(Parse(Check, group + " \"speed\": 1,").Speed == 1, "a group may say 1x");
        ExpectText(Errors("{ \"time\": { \"scale\": 2 } }, " + Check, Top + " \"speed\": 2,")[0],
            "speed: the scenario's own time steps set its timing, so drop the speed or the time steps");
    }

    static void AcceleratedTimeoutBudget()
    {
        const string flight = "{ \"time\": { \"scale\": 4 } }, { \"check\": { \"path\": \"own.alive\", \"eq\": true }, \"for\": 1800 }";
        Expect(Parse(flight, Top + " \"timeout\": 500,").TimeoutS == 500, "30 sim minutes at requested 4x fit a 500 wall-second timeout");
        ExpectText(Errors(flight, Top + " \"timeout\": 450,")[0], "timeout: 450 s can't fit the steps' 450 s of hold and for windows, plus boot; raise it");

        const string accelerated = "{ \"time\": { \"scale\": 4 } }, { \"check\": { \"path\": \"own.alive\", \"eq\": true }, \"for\": 100 }, ";
        foreach (string reset in new[] { "{ \"time\": { \"scale\": 1 } }", "{ \"restart\": {} }" })
        {
            var steps = accelerated + reset + ", { \"check\": { \"path\": \"own.alive\", \"eq\": true }, \"for\": 60 }";
            ExpectText(Errors(steps, Top + " \"timeout\": 85,")[0], "timeout: 85 s can't fit the steps' 85 s of hold and for windows, plus boot; raise it");
            Parse(steps, Top + " \"timeout\": 100,");
        }

        foreach (string scale in new[] { "0", "0.5" })
        {
            ExpectText(Errors("{ \"time\": { \"scale\": " + scale + " } }, { \"check\": { \"path\": \"own.alive\", \"eq\": true }, \"for\": 60 }", Top + " \"timeout\": 60,")[0],
                "timeout: 60 s can't fit the steps' 60 s of hold and for windows, plus boot; raise it");
        }
    }

    static void Lockstep()
    {
        const string advance = """{ "time": { "lockstep": 7 } }, """;
        const string resume = """{ "time": { "lockstep": "off" } }, """;
        const string stamp = """{ "mark": { "label": "next", "at_step": "next" } }, """;
        var scenario = Parse(advance + advance + resume + stamp + Check);
        ExpectText(scenario.Steps[0].Args.Single(), "lockstep=7");
        ExpectText(scenario.Steps[2].Args.Single(), "lockstep=off");
        foreach (var value in new[] { "0", "-1", "1.5", "\"2\"", "true", "2147483648", "2, \"scale\": 1" })
        {
            ExpectContains(Errors("{ \"time\": { \"lockstep\": " + value + " } }, " + Check)[0], "time.lockstep:");
        }
        ExpectContains(Errors(advance + stamp + Check)[0], "at_step");
        ExpectContains(Errors(advance + """{ "time": { "scale": 1 } }, """ + Check)[0], "lockstep=off");
        ExpectText(string.Join(" | ", Errors(advance + """{ "input": { "key": "Space", "press": "tap", "seconds": 0.5 } }, { "input": { "key": "Space", "press": "tap", "frames": 2 } }, """ + resume + Check)),
            "steps[1]: lockstep holds sim time, so an input timed in seconds would never let go; time it in frames or use time lockstep=off first");
        ExpectContains(ScenarioFile.List(Templates), "time lockstep:");
    }

    static void TimeScaleRange()
    {
        foreach (var (text, expected) in new[] { ("0", 0f), ("0.5", 0.5f), ("1", 1f), ("2.75", 2.75f), ("4", 4f), ("4e0", 4f) })
        {
            Expect(CommandArgs.TryTimeScale(text, out float scale) && scale == expected, "the time command accepts " + text);
        }

        foreach (var text in new[] { null, "", "-0.01", "4.00000001", "5", "NaN", "Infinity", "-Infinity", "true", "1,5" })
        {
            Expect(!CommandArgs.TryTimeScale(text, out _), "the time command refuses " + text);
        }

        foreach (var scale in new[] { "0", "0.5", "1", "1.234567", "2", "4" })
        {
            var scenario = Parse("{ \"time\": { \"scale\": " + scale + " } }, " + Check);
            ExpectText(scenario.Steps[0].Args.Single(), "scale=" + scale);
        }

        ExpectText(Errors("{ \"time\": {} }, " + Check)[0], "steps[0].time.scale: a number from 0 to 4 (0 pauses, 1 is normal)");
        foreach (var scale in new[] { "-0.01", "4.00000001", "5", "\"4\"", "true", "null", "[]", "{}" })
        {
            ExpectContains(Errors("{ \"time\": { \"scale\": " + scale + " } }, " + Check)[0], "steps[0].time.scale:");
        }

        ExpectContains(ScenarioFile.List(Templates), "time scale: a number from 0 to 4 (0 pauses, 1 is normal)");
    }

    static void SampleRateAndEngines()
    {
        Expect(Parse(Check).SampleHz == 10, "10 Hz by default");
        foreach (int hz in Enumerable.Range(1, 10).Append(50).Append(100))
        {
            Expect(Parse(Check, Top + $" \"sample_hz\": {hz},").SampleHz == hz, $"{hz} Hz when asked");
        }

        ExpectText(Errors(Check, Top + " \"sample_hz\": 0,")[0],
            "sample_hz: a whole number from 1 to 100 (the plugin caps it at the game's physics rate)");
        foreach (var bad in new[] { "-1", "101", "25.5", "\"1\"", "null" })
        {
            Expect(Errors(Check, Top + $" \"sample_hz\": {bad},")[0].StartsWith("sample_hz:", StringComparison.Ordinal), $"sample_hz {bad} is refused");
        }

        var s = Parse("{ \"check\": { \"all\": [ { \"path\": \"own.engines.0.thrust_n\", \"gt\": 0 }, { \"path\": \"own.engines.15.type\", \"eq\": \"Turbofan\" } ] } }");
        ExpectText(string.Join(", ", s.Steps[0].Condition!.Paths), "own.engines.0.thrust_n, own.engines.15.type");
        ExpectContains(Errors("{ \"check\": { \"path\": \"own.engines.fan_1.thrust_n\", \"gt\": 0 } }")[0], "an engine is keyed by its index, never \"fan_1\" (keys: 0, 1, 2");
        ExpectContains(Errors("{ \"check\": { \"path\": \"own.engines.16.thrust_n\", \"gt\": 0 } }")[0], "never \"16\"");
    }

    static void OwnStations()
    {
        var s = Parse("{ \"check\": { \"all\": [ { \"path\": \"own.stations.0.weapon\", \"eq\": \"27mm\" }, { \"path\": \"own.stations.12.ammo\", \"eq\": 6 },"
            + " { \"path\": \"own.stations.1.ready\", \"eq\": true }, { \"path\": \"own.stations.count\", \"eq\": 4 } ] } }");
        ExpectText(string.Join(", ", s.Steps[0].Condition!.Paths), "own.stations.0.weapon, own.stations.12.ammo, own.stations.1.ready, own.stations.count");
        foreach (var bad in new[] { "01", "-1", "gun" })
        {
            ExpectContains(Errors($"{{ \"check\": {{ \"path\": \"own.stations.{bad}.ammo\", \"gt\": 0 }} }}")[0],
                $"steps[0].check.path: a station is keyed by its index from 0, the number act station= takes, never \"{bad}\"");
        }
    }

    static void OwnMissiles()
    {
        var s = Parse("{ \"check\": { \"all\": [ { \"path\": \"own.missiles.1.mach\", \"gt\": 1 }, { \"path\": \"own.missiles.12.type\", \"eq\": \"AAM3\" },"
            + " { \"path\": \"own.missiles.count\", \"eq\": 1 } ] } }");
        ExpectText(string.Join(", ", s.Steps[0].Condition!.Paths), "own.missiles.1.mach, own.missiles.12.type, own.missiles.count");
        foreach (var bad in new[] { "0", "01", "-1", "m1" })
        {
            ExpectContains(Errors($"{{ \"check\": {{ \"path\": \"own.missiles.{bad}.speed_mps\", \"gt\": 0 }} }}")[0],
                $"steps[0].check.path: an own missile is keyed by its launch number, 1 for the player's first in the mission, never \"{bad}\"");
        }

        var record = Parse("{ \"mark\": { \"label\": \"fire\" } }, { \"record\": { \"max\": { \"path\": \"own.missiles.1.speed_mps\", \"since\": \"fire\" } } }", Top + " \"measure\": true,");
        Expect(record.Steps[1].Condition is RecordCondition { Named: MaxCondition { Path: "own.missiles.1.speed_mps", Since: "fire" } }, "max as a record, with its path and mark");
        ExpectContains(Errors("{ \"mark\": { \"label\": \"fire\" } }, { \"check\": { \"max\": { \"path\": \"own.missiles.1.type\", \"since\": \"fire\", \"gt\": 1 } } }")[0],
            "steps[1].check.max.path: own.missiles.1.type is not a number, so it has no max");
        ExpectContains(Errors("{ \"check\": { \"max\": { \"path\": \"own.missiles.1.mach\", \"gt\": 1 } } }")[0], "steps[0].check.max: needs \"since\", the mark it counts from");
    }

    static void OwnMissileTruth()
    {
        var s = Parse("{ \"check\": { \"all\": [ { \"path\": \"truth.own_missiles.1.range_m\", \"lt\": 500 }, { \"path\": \"truth.own_missiles.2.closing_mps\", \"gt\": 0 },"
            + " { \"path\": \"truth.own_missiles.1.target\", \"eq\": \"T1\" }, { \"path\": \"truth.own_missiles.1.pos.y\", \"gt\": 0 } ] } }");
        ExpectText(string.Join(", ", s.Steps[0].Condition!.Paths), "truth.own_missiles.1.range_m, truth.own_missiles.2.closing_mps, truth.own_missiles.1.target, truth.own_missiles.1.pos.y");
        ExpectContains(Errors("{ \"check\": { \"path\": \"truth.own_missiles.m1.range_m\", \"lt\": 500 } }")[0],
            "steps[0].check.path: an own missile is keyed by its launch number, 1 for the player's first in the mission, never \"m1\"");
        ExpectContains(Errors("{ \"check\": { \"path\": \"truth.own_missiles.1.range_m\", \"lt\": 500 } }", Observer)[0],
            "truth.own_missiles.1.range_m reads the player's aircraft, and an observer has none");
        Parse("{ \"check\": { \"event\": \"missile_end\", \"struck\": \"T1\" } }");
    }

    static void KeyPlaceholderPaths()
    {
        ExpectText(Errors("{ \"check\": { \"path\": \"own.missiles.*.mach\", \"gt\": 1 } }")[0],
            "steps[0].check.path: \"own.missiles.*.mach\" reads no item: * stands for a key in the catalog, and a run reads own.missiles.<launch number>.mach (or own.missiles.count for how many there are)");
        ExpectContains(Errors("{ \"require\": { \"path\": \"contacts.*.live\", \"eq\": true } }")[0], "a run reads contacts.<unit name>.live (or contacts.count for how many there are)");
        ExpectContains(Errors("{ \"wait\": { \"path\": \"threats.missiles.*.range_m\", \"lt\": 500 }, \"timeout\": 30 }")[0], "a run reads threats.missiles.<spawn name>.range_m (or threats.missiles.count");
        ExpectContains(Errors("{ \"record\": { \"path\": \"own.engines.*.thrust_n\" } }", Top + " \"measure\": true,")[0], "a run reads own.engines.<engine index>.thrust_n (or own.engines.count");
        ExpectContains(Errors("{ \"mark\": { \"label\": \"fire\" } }, { \"record\": { \"max\": { \"path\": \"own.missiles.*.speed_mps\", \"since\": \"fire\" } } }", Top + " \"measure\": true,")[0],
            "steps[1].record.max.path: \"own.missiles.*.speed_mps\" reads no item");
        ExpectText(Errors("{ \"check\": { \"path\": \"ui.*.count\", \"gt\": 0 } }")[0],
            "steps[0].check.path: \"ui.*.count\" reads no item: * stands for a key in the catalog, and a run reads ui.<watched name>.count");
        ExpectContains(Errors("{ \"check\": { \"path\": \"truth.factions.*.supply.*\", \"eq\": 8 } }", Observer)[0], "a run reads truth.factions.<faction>.supply.<unit type>");
        ExpectContains(Errors("{ \"check\": { \"path\": \"truth.factions.Primeva.alive.*\", \"eq\": 0 } }", Observer)[0], "a run reads truth.factions.Primeva.alive.<unit type>");
        ExpectContains(Errors("{ \"check\": { \"path\": \"truth.factions.*.supply.COIN\", \"eq\": 8 } }", Observer)[0], "a run reads truth.factions.<faction>.supply.COIN");
        var watched = Parse("{ \"watch\": { \"ui\": \"*\" } }, { \"check\": { \"path\": \"ui.*.count\", \"eq\": 0 } }");
        ExpectText(string.Join(", ", watched.Steps[1].Condition!.Paths), "ui.*.count");
    }

    const string Slicing = "{ \"slices\": { \"guid\": \"g\", \"section\": \"S\", \"key\": \"BusyMs\", \"on\": 2, \"off\": 0, \"count\": 8, \"slice_s\": 3, \"settle_s\": 1 } }, ";

    static void Slices()
    {
        const string Mirror = "\"mission\": \"airborne\",";
        var step = Parse(Slicing + Check, Mirror).Steps[0];
        ExpectText($"{step.Label} | {string.Join(" ", step.Args)} | {step.Slices}", "BusyMs on=2 off=0 | guid=g section=S key=BusyMs | SlicePlan { On = 2, Off = 0, Count = 8, SliceS = 3, SettleS = 1 }");
        Expect(step.HoldS == 8 * 3 + 5 * 1, $"eight 3 s slices and a 1 s settle after each of five flips, not {step.HoldS} s");
        ExpectContains(Errors(Slicing + Check, Mirror + " \"timeout\": 20,")[0], "timeout: 20 s can't fit the steps' 29 s");
        ExpectContains(Errors(Slicing.Replace("\"count\": 8", "\"count\": 6") + Check, Mirror)[0], "steps[0].slices.count: a multiple of 4, since the slices run on, off, off, on");
        ExpectContains(Errors("{ \"slices\": { \"key\": \"BusyMs\" } }, " + Check, Mirror)[0], "steps[0].slices: needs every one of guid, section, key, on, off, count, slice_s, settle_s");
        ExpectContains(Errors(Slicing + Check)[0], "steps[0].slices.guid: no plugin in this clean run has the GUID \"g\"");
        ExpectContains(Errors(Slicing.Replace("\"guid\": \"g\"", "\"guid\": \"../plugins/g\"") + Check, Mirror)[0], "steps[0].slices.guid: \"../plugins/g\" is not a plugin GUID");
    }

    static void NamedValues()
    {
        const string Measure = Top + " \"measure\": true,", Mark = "{ \"mark\": { \"label\": \"ab\" } }, ", LogValue = "\"log_value\": { \"match\": \"^busy ([0-9.]+) ms$\"";
        var s = Parse(Mark + "{ \"check\": { " + LogValue + ", \"source\": \"Fixture\", \"gt\": 1 } } }, { \"check\": { \"on_minus_off\": { \"field\": \"p95_ms\", \"since\": \"ab\", \"between\": [1, 3] } } },"
            + " { \"record\": { " + LogValue + ", \"since\": \"ab\" } } }, { \"record\": { \"on_minus_off\": { \"field\": \"mean_ms\", \"since\": \"ab\" } } }", Measure);
        Expect(s.Steps[1].Condition is LogValueCondition { Source: "Fixture", Since: null, Bound.Op: Comparator.Gt } && s.Steps[2].Condition is OnMinusOffCondition { Field: "p95_ms", Since: "ab", Bound.Op: Comparator.Between },
            "each named value with its fields and comparator");
        ExpectText(string.Join(" | ", s.Steps.Skip(3).Select(r => r.Label)), "log_value /^busy ([0-9.]+) ms$/ | on_minus_off mean_ms");

        ExpectContains(Errors("{ \"check\": { \"log_value\": { \"match\": \"busy [0-9.]+ ms\", \"gt\": 1 } } }")[0], "steps[0].check.log_value.match: needs a regex with a group, ( ), around the number");
        ExpectContains(Errors("{ \"check\": { " + LogValue + " } } }")[0], "steps[0].check.log_value: needs exactly one comparator");
        ExpectContains(Errors(Mark + "{ \"check\": { \"on_minus_off\": { \"field\": \"mean_ms\", \"since\": \"ab\", \"eq\": \"fast\" } } }")[0],
            "steps[1].check.on_minus_off: on_minus_off is a number, so its bound is a number");
        ExpectContains(Errors(Mark + "{ \"record\": { " + LogValue + ", \"since\": \"ab\", \"gt\": 1 } } }", Measure)[0], "steps[1].record.log_value: unknown field \"gt\" (valid: match, source, since)");
        ExpectContains(Errors("{ \"record\": { " + LogValue + " } } }", Measure)[0], "steps[0].record.log_value: needs \"since\", the mark it counts from");
        ExpectContains(Errors("{ \"check\": { \"on_minus_off\": { \"field\": \"mean_ms\", \"gt\": 1 } } }")[0], "steps[0].check.on_minus_off: needs \"since\", the mark it counts from");
        ExpectContains(Errors(Mark + "{ \"check\": { \"on_minus_off\": { \"field\": \"label\", \"since\": \"ab\", \"gt\": 1 } } }")[0],
            "steps[1].check.on_minus_off.field: \"label\" is not a frames figure (valid: mean_ms, p95_ms, p99_ms, gc_count, trace_ms, frames)");
        Expect(Parse(Mark + "{ \"check\": { \"change\": { \"path\": \"own.pos.z\", \"since\": \"ab\", \"near\": 0, \"tol\": 0.5 } } }").Steps[1].Condition is ChangeCondition { Path: "own.pos.z", Since: "ab", Bound.Op: Comparator.Near },
            "change with its path, mark and comparator");
        Expect(Parse(Mark + "{ \"record\": { \"change\": { \"path\": \"truth.ai.own.pos.z\", \"since\": \"ab\" } } }", Measure).ReadsTruth, "a change of a truth path reads the truth records");
        ExpectContains(Errors("{ \"check\": { \"change\": { \"path\": \"own.pos.z\", \"gt\": 1 } } }")[0], "steps[0].check.change: needs \"since\", the mark it counts from");
        ExpectContains(Errors(Mark + "{ \"check\": { \"change\": { \"path\": \"own.gear\", \"since\": \"ab\", \"gt\": 1 } } }")[0], "steps[1].check.change.path: own.gear is not a number, so it has no change");
        ExpectContains(Errors(Mark + "{ \"check\": { \"change\": { \"since\": \"ab\", \"gt\": 1 } } }")[0], "steps[1].check.change: needs \"path\", a number path");
    }

    static void RecordsAndMeasure()
    {
        const string Measure = Top + " \"measure\": true,";
        const string Mark = "{ \"mark\": { \"label\": \"shot\" } }, ";
        var s = Parse(Mark + "{ \"record\": { \"path\": \"own.hp_frac\" } }, { \"record\": { \"event\": \"damage\", \"field\": \"hp_frac\", \"since\": \"shot\" }, \"label\": \"damage taken\" }", Measure);
        Expect(s.Measure && !s.ReadsTruth, "a measurement of the player tier");
        ExpectText($"{s.Steps[1].Label} | {s.Steps[2].Label} | {((RecordCondition)s.Steps[2].Condition!).Of}", "own.hp_frac | damage taken | damage.hp_frac");
        Expect(s.Steps[1].DeadlineS == 0 && s.Steps[1].HoldS == 0, "a record reads once");
        Expect(Parse("{ \"record\": { \"path\": \"truth.seen_by_enemy\" } }", Measure).ReadsTruth, "a record of a truth path records truth");
        Expect(Parse("{ \"record\": { \"path\": \"own.hp_frac\" } }, " + Check).Steps.Count == 2, "a scenario that isn't a measurement may record too");

        ExpectContains(Errors(Mark + "{ \"record\": { \"event\": \"damage\", \"field\": \"hp_frac\" } }", Measure)[0], "steps[1].record: an event record needs \"since\", the mark it counts from");
        ExpectContains(Errors(Mark + "{ \"record\": { \"event\": \"damage\", \"field\": \"hp\", \"since\": \"shot\" } }", Measure)[0],
            "steps[1].record.field: \"hp\" is not a field of damage (fields: amount, parts, hp_frac)");
        ExpectContains(Errors("{ \"record\": { \"path\": \"own.hp_frac\", \"event\": \"damage\" } }", Measure)[0], "steps[0].record: needs { \"path\": \"<path>\" } or { \"event\"");
        ExpectContains(Errors("{ \"record\": { \"path\": \"own.hp\" } }", Measure)[0], "steps[0].record.path: unknown path \"own.hp\"");
        ExpectContains(Errors("{ \"record\": { \"path\": \"own.hp_frac\" }, \"within\": 3 }", Measure)[0], "steps[0]: unknown field \"within\" (valid: label, record)");
        ExpectContains(Errors(Check, Top + " \"measure\": \"yes\",")[0], "measure: true or false");
    }

    static void TruthPaths()
    {
        var s = Parse(SpawnM1 + "{ \"check\": { \"all\": [ { \"path\": \"truth.units.SAM1.pos.x\", \"gt\": 0 }, { \"path\": \"truth.units.Bandit1.track_error_m\", \"gt\": 1000 },"
            + " { \"path\": \"truth.units.SAM1.side\", \"eq\": \"hostile\" }, { \"path\": \"truth.units.Bandit1.seen_by_enemy\", \"eq\": false },"
            + " { \"path\": \"truth.missiles.m1.seeker_mode\", \"eq\": \"active_lock\" }, { \"path\": \"truth.missiles.m1.range_m\", \"lt\": 5000 },"
            + " { \"path\": \"truth.seen_by_enemy\", \"eq\": true }, { \"path\": \"truth.seen_by_enemy_age_s\", \"lt\": 4 } ] } }", Units, FixturesDir);
        Expect(s.ReadsTruth, "truth paths record truth");

        ExpectContains(Errors("{ \"check\": { \"path\": \"truth.units.SAM9.alive\", \"eq\": true } }", Units, FixturesDir)[0],
            "steps[0].check.path: no unit in the mission or an earlier spawn is named \"SAM9\" (units by name: Bandit1, Bandit 1.A, SAM1)");
        ExpectContains(Errors("{ \"check\": { \"path\": \"truth.units.SAM1.side\", \"eq\": \"enemy\" } }", Units, FixturesDir)[0], "truth.units.SAM1.side is one of friendly, hostile, neutral, never \"enemy\"");
        ExpectContains(Errors("{ \"check\": { \"path\": \"truth.units.SAM1.alive\", \"eq\": 1 } }", Units, FixturesDir)[0], "truth.units.SAM1.alive is true or false");
        ExpectContains(Errors("{ \"check\": { \"path\": \"truth.seen_by_enemy\", \"gt\": 0 } }", Units, FixturesDir)[0], "truth.seen_by_enemy is true or false");
        ExpectContains(Errors("{ \"check\": { \"path\": \"truth.missiles.m1.target\", \"eq\": \"own\" } }", Units, FixturesDir)[0],
            "no earlier missile spawn step is named \"m1\" (earlier spawns: none)");
        ExpectContains(Errors(SpawnM1 + "{ \"check\": { \"path\": \"truth.missiles.m1.seeker_mode\", \"eq\": \"locked\" } }", Units, FixturesDir)[0],
            "truth.missiles.m1.seeker_mode is one of active_lock, active_search, passive, never \"locked\"");
    }

    static void ServiceAndRespawn()
    {
        const string service = """{ "act": { "service": true } }, """;
        const string respawn = """{ "respawn": { "airbase": "Sandrift Airbase", "aircraft": "Multirole1" } }, """;
        var steps = Parse(service + """{ "mark": { "label": "start" } }, """ + respawn
            + """{ "check": { "event": "respawned", "type": "Multirole1", "since": "start" } }""").Steps;
        ExpectText(steps[0].Label, "service=true");
        ExpectText(steps[2].Label, "airbase=Sandrift Airbase aircraft=Multirole1");
        foreach (var value in new[] { "false", "\"true\"", "1" })
            ExpectContains(string.Join(" ", Errors(service.Replace("true", value) + Check)), "act.service: is true");
        ExpectContains(Errors(respawn.Replace("Sandrift Airbase", "missing") + Check)[0], "no airbase named missing");
        ExpectContains(Errors(respawn.Replace("Multirole1", " ") + Check)[0], "respawn.aircraft");
        ExpectContains(Errors("""{ "respawn": {} }, """ + Check)[0], "respawn.airbase");
        const string group = """ "mission": "group_airborne", "peers": { "host": { "role": "host" }, "client": { "role": "client" } },""";
        foreach (string command in new[] { service, respawn })
        {
            string actions = command + Check;
            Expect(Parse(actions, group).Steps[0].IsCommand, command);
            ExpectContains(Errors(actions.Insert(1, "\"on\": \"client\","), group)[0], "requires single player or the host");
            string scenario = $"{{ {Top} \"steps\": [ {actions} ] }}";
            ScenarioFile.Parse(scenario, Templates, "test", Templates, steamHost: true);
            ExpectContains(Refused(() => ScenarioFile.Parse(scenario, Templates, "test", Templates, joined: true))[0], "requires single player or the host");
            ExpectContains(Refused(() => ScenarioFile.Joined(Parse(actions)))[0], "requires single player or the host");
        }
    }

    static void Rearm()
    {
        const string steps = "{ \"act\": { \"rearm\": true } }, " + Check;
        ExpectText(Parse(steps).Steps[0].Label, "rearm=true");
        foreach (var value in new[] { "false", "\"true\"" })
            ExpectContains(Errors("{ \"act\": { \"rearm\": " + value + " } }, " + Check)[0], "steps[0].act.rearm: is true");
        const string offline = "steps[0].act.rearm: requires offline single player";
        const string group = "\"mission\": \"group_airborne\", \"peers\": { \"host\": { \"role\": \"host\" }, \"client\": { \"role\": \"client\" } },";
        ExpectText(Errors(steps, group)[0], offline);
        string scenario = $"{{ {Top} \"steps\": [ {steps} ] }}";
        foreach (bool joined in new[] { false, true })
            ExpectText(Refused(() => ScenarioFile.Parse(scenario, Templates, "test", Templates, steamHost: !joined, joined: joined))[0], offline);
    }

    static void HeldActionNames()
    {
        static string Hold(string action) => $$"""{ "act": { "hold": "{{action}}", "dir": "+", "seconds": 0.2 } }, """;
        var warnings = MissionLint.Warnings(Parse(Hold("Throttle") + Hold("Throtle") + Check)).ToList();
        Expect(warnings.Count == 1 && warnings[0].StartsWith("steps[1].act: \"Throtle\" is not one of the game's own actions (closest: Throttle, "),
            $"one warning, for the unknown name: {string.Join(" | ", warnings)}");
        Expect(!MissionLint.Warnings(Parse(Hold("Throttle") + Hold("Spectate Previous Aircraft") + Check)).Any(), "a stock action gives no warning");
    }

    static void ShipSpawn()
    {
        const string runway = "\"mission\": \"runway_start\",";
        const string ship = """{ "spawn": { "kind": "ship", "name": "S1", "type": "Corvette1" """;
        ExpectContains(MissionLint.ShipWarning(Parse(ship + "} }, " + Check, runway)) ?? "", "parked on land");
        const string alive = """{ "require": { "path": "own.alive", "eq": true } }, """;
        ExpectContains(MissionLint.ShipWarning(Parse(alive + ship + ", \"back_m\": -0 } }, " + Check, runway)) ?? "", "steps[1].spawn");
        const string setup = """{ "mark": { "label": "start" } }, { "record": { "path": "own.alive" } }, """;
        ExpectContains(MissionLint.ShipWarning(Parse(setup + ship + "} }, " + Check, runway)) ?? "", "steps[2].spawn");
        Expect(MissionLint.ShipWarning(Parse("{ \"sleep\": 5 }, " + ship + "} }, " + Check, runway)) is null, "player may have moved");
        Expect(MissionLint.ShipWarning(Parse(ship + ", \"nearest_sea\": true } }, " + Check, runway)) is null, "the game will find sea");
        Expect(MissionLint.ShipWarning(Parse(ship + ", \"left_m\": 500 } }, " + Check, runway)) is null, "unknown terrain");
        Expect(MissionLint.ShipWarning(Parse(ship + "} }, " + Check)) is null, "airborne start");
        ExpectContains(Errors(ship + ", \"nearest_sea\": \"true\" } }, " + Check)[0], "nearest_sea takes true or false");
        ExpectContains(Errors("""{ "spawn": { "kind": "vehicle", "nearest_sea": false } }, """ + Check)[0], "for kind=ship");
    }

    static void ShipAirDefence()
    {
        const string ship = """{ "spawn": { "kind": "ship", "name": "S1", "type": "Corvette1" """;
        Expect(Parse(ship + ", \"air_defence\": false } }, " + Check).Steps[0].Args.Contains("air_defence=false"), "the spawn carries air_defence=false");
        ExpectContains(Errors(ship + ", \"air_defence\": \"off\" } }, " + Check)[0], "air_defence takes true or false for kind=ship");
        ExpectContains(Errors("""{ "spawn": { "kind": "vehicle", "air_defence": false } }, """ + Check)[0], "air_defence takes true or false for kind=ship");
    }

    static void MissileGuide()
    {
        const string radar = """{ "spawn": { "kind": "vehicle", "type": "HLT-R", "faction": "Boscali", "back_m": -7000, "name": "R1" } }, """;
        const string missile = """{ "spawn": { "kind": "missile", "type": "SAM_Radar1", "faction": "Boscali", "back_m": -7000, "speed_mps": 500, "name": "m1" """;
        Expect(Parse(radar + missile + ", \"guide\": \"R1\" } }, " + Check).Steps[1].Args.Contains("guide=R1"), "the missile spawn carries guide=R1");
        ExpectContains(Errors(missile + ", \"guide\": \"R1\" } }, " + Check)[0], "no unit in the mission or an earlier spawn is named \"R1\"");
        ExpectContains(Errors(radar + """{ "spawn": { "kind": "vehicle", "type": "HLT-R", "name": "R2", "guide": "R1" } }, """ + Check)[0], "guide names the radar unit that launches a kind=missile");
    }

    static void SpawnArgs() =>
        ExpectContains(string.Join(" | ", Errors("""{ "spawn": { "kind": "aircraft", "type": "COIN", "faction": "Boscali", "back_m": -2500, "name": "T1" } }, """ + Check)),
            "steps[0].spawn: speed_mps is a required number");

    static void ActsAndUnitSpawns()
    {
        const string T1 = "{ \"spawn\": { \"kind\": \"aircraft\", \"type\": \"COIN\", \"back_m\": -3000, \"speed_mps\": 150, \"name\": \"T1\" } }, ";
        var s = Parse(T1 + "{ \"wait\": { \"path\": \"contacts.T1.live\", \"eq\": true }, \"timeout\": 20 }, { \"act\": { \"target\": \"T1\" } }, "
            + "{ \"act\": { \"station\": 0 } }, { \"act\": { \"fire\": 0.2 } }, { \"act\": { \"eject\": true } }, { \"restart\": {} }, " + T1 + Check);
        ExpectText(string.Join(" | ", s.Steps.Where(x => x.IsCommand).Select(x => x.Label)),
            "kind=aircraft type=COIN back_m=-3000 speed_mps=150 name=T1 | target=T1 | station=0 | fire=0.2 | eject=true |  | kind=aircraft type=COIN back_m=-3000 speed_mps=150 name=T1");

        ExpectContains(Errors("{ \"act\": { \"gear\": \"up\", \"fire\": 1 } }, " + Check)[0], "steps[0].act: takes exactly one action (valid: ");
        ExpectText(Parse("{ \"act\": { \"hold\": \"Throttle\", \"dir\": \"+\", \"seconds\": 3 } }, " + Check).Steps[0].Label, "hold=Throttle dir=+ seconds=3");
        ExpectContains(Errors("{ \"act\": { \"hold\": \"Throttle\", \"dir\": \"up\", \"seconds\": 3 } }, " + Check)[0], "steps[0].act: dir=up: ");
        Expect(Parse("{ \"act\": { \"chaff\": 1 } }, { \"act\": { \"jammer\": 1 } }, " + Check).Steps.Count == 3, "chaff and jammer are act steps");
        ExpectContains(Errors("{ \"act\": { \"eject\": false } }, " + Check)[0], "steps[0].act.eject: is true");
        ExpectContains(Errors(T1 + "{ \"act\": { \"target\": \"T2\" } }, " + Check)[0], "steps[1].act.target: no unit in the mission or an earlier spawn is named \"T2\" (units by name: T1)");
        ExpectContains(Errors(SpawnM1 + "{ \"check\": { \"path\": \"contacts.m1.live\", \"eq\": true } }")[0], "no unit in the mission or an earlier spawn is named \"m1\"");
        ExpectContains(Errors(T1 + "{ \"restart\": {} }, { \"check\": { \"path\": \"contacts.T1.live\", \"eq\": true } }")[0], "steps[2].check.path: no unit in the mission or an earlier spawn is named \"T1\"");
        ExpectContains(Errors(T1 + SpawnM1.Replace("\"m1\"", "\"T1\"") + Check)[0], "steps[1].spawn.name: an earlier spawn step is already named \"T1\"");
        ExpectContains(Errors("{ \"spawn\": { \"kind\": \"tank\", \"type\": \"x\" } }, " + Check)[0], "steps[0].spawn.kind: \"tank\" is not a kind (valid: missile, aircraft, vehicle, ship)");
        ExpectContains(Errors("{ \"restart\": { \"now\": true } }, " + Check)[0], "steps[0].restart: unknown field \"now\" (it takes none)");

        ExpectContains(Errors(T1.Replace("T1", "SAM1") + Check, Units, FixturesDir)[0], "steps[0].spawn.name: the mission already places a unit named \"SAM1\"");
        Expect(Parse("{ \"act\": { \"target\": \"SAM1\" } }, " + Check, Units, FixturesDir).Steps.Count == 2, "a mission unit is a target");
        ExpectText(Parse(T1 + "{ \"act\": { \"target\": \"SAM1,T1,Bandit1\" } }, " + Check, Units, FixturesDir).Steps[1].Args.Single(),
            "target=SAM1,T1,Bandit1");
        ExpectContains(Errors(T1 + "{ \"act\": { \"target\": \"T1,T2\" } }, " + Check)[0], "steps[1].act.target: no unit in the mission or an earlier spawn is named \"T2\"");
        Expect(Parse("{ \"act\": { \"target\": \"all:missiles\" } }, " + Check).Steps.Count == 2, "an all-kind needs no named unit in lint");
        ExpectContains(Errors("{ \"act\": { \"target\": \"all:tanks\" } }, " + Check)[0], "steps[0].act.target: target=all:tanks: use all:<kind>");
        ExpectContains(ScenarioFile.List(Templates), "target=<UniqueName>[,<UniqueName>...] in order, or target=all:<kind>");
    }

    const string Mirror = "\"mission\": \"airborne\", \"mods\": \"mirror\",";

    /// <summary>A clean run on Fixtures/units.mission.json: the player, Bandit1, "Bandit 1.A" (a name with a dot and a space), SAM1 and a tree.</summary>
    const string Units = "\"mission\": \"units.mission.json\", \"mods\": \"clean\",";

    static readonly string FixturesDir = Fixture("");

    /// <summary>The game-AI layer's steps and the truth tier, against a mission that places an AI fighter and a SAM.</summary>
    static void AiStepsAndTruthTier()
    {
        const string Route = """{ "ai": { "unit": "Bandit1", "route": true, "points": "1,2,3000" } }, """;
        Parse(Route + """{ "ai": { "unit": "Bandit1", "route": false } }, """ + Check, Units, FixturesDir);
        ExpectContains(Errors(Route.Replace("Bandit1", "SAM1") + Check, Units, FixturesDir)[0], "no AI aircraft");
        ExpectContains(ScenarioFile.List(FixturesDir), "route=true points=x,z,alt_m;...");
        Parse("{ \"ai\": { \"unit\": \"Bandit1\", \"hold_fire\": true } }, { \"ai\": { \"unit\": \"Bandit1\", \"fire\": 1, \"station\": 1, \"target\": \"own,SAM1\" } }, " + Check, Units, FixturesDir);
        ExpectContains(Errors("{ \"ai\": { \"unit\": \"Bandit1\", \"fire\": 1, \"station\": 1, \"target\": \"own,SAM9\" } }, " + Check, Units, FixturesDir)[0], "no unit in the mission or an earlier spawn is named \"SAM9\"");
        ExpectContains(Errors("{ \"ai\": { \"unit\": \"Bandit9\", \"flares\": 1 } }, " + Check, Units, FixturesDir)[0], "no unit in the mission or an earlier spawn is named \"Bandit9\"");
        ExpectContains(Errors("{ \"spawn\": { \"kind\": \"aircraft\", \"hold_fire\": \"yes\" } }, " + Check)[0], "hold_fire takes true or false");
        ExpectContains(Errors("{ \"spawn\": { \"kind\": \"vehicle\", \"hold_fire\": true } }, " + Check)[0], "hold_fire takes true or false");
        ExpectContains(Errors("{ \"spawn\": { \"kind\": \"aircraft\", \"livery\": 3 } }, " + Check)[0], "livery takes a livery name");
        ExpectContains(Errors("{ \"spawn\": { \"kind\": \"vehicle\", \"livery\": \"BDF Forest Green\" } }, " + Check)[0], "livery takes a livery name");
        const string Truth = "{ \"check\": { \"path\": \"truth.ai.Bandit1.state\", \"eq\": \"Using Missiles\" } }";
        var s = Parse("{ \"ai\": { \"pin\": \"Bandit1\", \"target\": \"own\" } }, { \"ai\": { \"path\": \"Bandit1\", \"points\": \"1000,2000,3000;4000,5000,3000\" } },"
            + " { \"ai\": { \"release\": \"Bandit1\" } }, { \"act\": { \"station\": 1 } }, { \"analyze\": { \"target\": \"Bandit1\" } }, { \"check\": { \"shot_valid\": \"Bandit1\" } },"
            + " { \"check\": { \"all\": [ { \"path\": \"truth.ai.Bandit1.points_reached\", \"eq\": 2 }, { \"event\": \"warning_on\" } ] } }, " + Truth, Units, FixturesDir);
        ExpectText(string.Join(" | ", s.Steps.Where(x => x.IsCommand).Select(x => x.Label)),
            "pin=Bandit1 target=own | path=Bandit1 points=1000,2000,3000;4000,5000,3000 | release=Bandit1 | station=1 | target=Bandit1");
        Expect(s.Steps[5].Condition is ShotValidCondition { Target: "Bandit1" } && s.ReadsTruth, "shot_valid over the analyzed target, and a truth path read");
        Expect(!Parse(Check, Units, FixturesDir).ReadsTruth, "no truth path, no truth records");

        ExpectContains(Errors("{ \"check\": { \"all\": [ { \"path\": \"truth.ai.Bandit1.state\", \"eq\": \"No Target\" }, { \"path\": \"own.alt_msl_m\", \"gt\": 100 } ] } }", Units, FixturesDir)[0],
            "steps[0].check: reads a player-tier path (own.alt_msl_m) and a truth path (truth.ai.Bandit1.state) together; a condition reads one tier, so split it into two steps");
        ExpectContains(Errors(Truth.Replace("Bandit1", "Bandit9"), Units, FixturesDir)[0],
            "steps[0].check.path: no AI aircraft in the mission or an earlier aircraft spawn is named \"Bandit9\" (aircraft by name: own, Bandit1, Bandit 1.A)");
        ExpectContains(Errors(Truth.Replace("Bandit1", "SAM1"), Units, FixturesDir)[0], "no AI aircraft in the mission or an earlier aircraft spawn is named \"SAM1\"");
        ExpectContains(Errors("{ \"spawn\": { \"kind\": \"vehicle\", \"type\": \"Truck2-T\", \"name\": \"V1\" } }, " + Truth.Replace("Bandit1", "V1"), Units, FixturesDir)[0],
            "(aircraft by name: own, Bandit1, Bandit 1.A)");
        Expect(Parse(Truth.Replace("Bandit1", TruthFields.Own), Units, FixturesDir).ReadsTruth, "truth.ai.own reads the player's own pilot");

        // fly: each mode's arguments, and ai's target a unit
        var fly = Parse("{ \"fly\": { \"mode\": \"takeoff\", \"alt_msl_m\": 1500, \"hdg_deg\": 90, \"throttle\": 1 } }, { \"fly\": { \"mode\": \"ai\", \"target\": \"Bandit1\" } },"
            + " { \"fly\": { \"mode\": \"ai\" } }, { \"fly\": { \"mode\": \"land\" } }, { \"fly\": { \"mode\": \"off\" } }, " + Check, Units, FixturesDir);
        ExpectText(string.Join(" | ", fly.Steps.Where(x => x.IsCommand).Select(x => x.Label)),
            "mode=takeoff alt_msl_m=1500 hdg_deg=90 throttle=1 | mode=ai target=Bandit1 | mode=ai | mode=land | mode=off");
        ExpectContains(Errors("{ \"fly\": { \"mode\": \"land\", \"throttle\": 1 } }, " + Check, Units, FixturesDir)[0], "steps[0].fly: mode=land takes an optional target, not throttle");
        ExpectContains(Errors("{ \"fly\": { \"mode\": \"ai\", \"target\": \"Bandit9\" } }, " + Check, Units, FixturesDir)[0], "steps[0].fly.target: no unit in the mission or an earlier spawn is named \"Bandit9\"");
        var face = Parse("{ \"spawn\": { \"kind\": \"vehicle\", \"type\": \"Truck2-T\", \"name\": \"V1\" } }, { \"fly\": { \"mode\": \"hold\", \"face\": \"V1\", \"alt_agl_m\": 150 } }, "
            + "{ \"fly\": { \"mode\": \"hold\", \"x\": 27877, \"z\": -19300, \"alt_agl_m\": 150 } }, " + Check, Units, FixturesDir);
        ExpectText(string.Join(" | ", face.Steps.Where(x => x.IsCommand && x.Label.StartsWith("mode=hold", StringComparison.Ordinal)).Select(x => x.Label)),
            "mode=hold face=V1 alt_agl_m=150 | mode=hold x=27877 z=-19300 alt_agl_m=150");
        ExpectContains(Errors("{ \"fly\": { \"mode\": \"hold\", \"face\": \"V9\", \"alt_agl_m\": 150 } }, " + Check, Units, FixturesDir)[0], "steps[0].fly.face: no unit in the mission or an earlier spawn is named \"V9\"");
        ExpectContains(Errors("{ \"fly\": { \"mode\": \"hold\", \"face\": \"Bandit1\", \"alt_agl_m\": 0 } }, " + Check, Units, FixturesDir)[0], "steps[0].fly: alt_agl_m=0:");
        var land = Parse("{ \"fly\": { \"mode\": \"land\", \"target\": \"Base1\" } }, { \"fly\": { \"mode\": \"land\", \"target\": \"First Base\" } }, "
            + "{ \"spawn\": { \"kind\": \"ship\", \"type\": \"Corvette1\", \"back_m\": -1000, \"name\": \"S1\" } }, { \"fly\": { \"mode\": \"land\", \"target\": \"S1\" } }, " + Check, Units, FixturesDir);
        ExpectText(string.Join(" | ", land.Steps.Where(x => x.IsCommand && x.Label.StartsWith("mode=land", StringComparison.Ordinal)).Select(x => x.Label)),
            "mode=land target=Base1 | mode=land target=First Base | mode=land target=S1");
        ExpectContains(Errors("{ \"spawn\": { \"kind\": \"vehicle\", \"type\": \"Truck2-T\", \"name\": \"V1\" } }, { \"fly\": { \"mode\": \"land\", \"target\": \"V1\" } }, " + Check, Units, FixturesDir)[0],
            "steps[1].fly.target: no airbase or ship in the mission or an earlier spawn is named \"V1\"");
        ExpectContains(Errors("{ \"fly\": { \"mode\": \"land\", \"target\": \"Bandit1\" } }, " + Check, Units, FixturesDir)[0],
            "steps[0].fly.target: no airbase or ship in the mission or an earlier spawn is named \"Bandit1\" (by name: Base1, First Base)");
        Expect(Parse("{ \"spawn\": { \"kind\": \"aircraft\", \"type\": \"COIN\", \"faction\": \"Boscali\", \"speed_mps\": 150, \"name\": \"T1\" } }, "
            + Truth.Replace("Bandit1", "T1"), Units, FixturesDir).ReadsTruth, "an aircraft spawn keys truth.ai");
        Expect(Parse("{ \"check\": { \"event\": \"ai_launch\", \"shooter\": \"Bandit1\" }, \"within\": 30 }", Units, FixturesDir).ReadsTruth,
            "waiting on ai_launch, a truth-tier event, records truth");
        ExpectContains(Errors("{ \"check\": { \"path\": \"truth.ai.Bandit1.alt_m\", \"gt\": 1 } }", Units, FixturesDir)[0], "unknown path \"truth.ai.Bandit1.alt_m\" (valid: truth.ai.count, truth.ai.*.id");
        ExpectContains(Errors("{ \"check\": { \"path\": \"truth.ai.Bandit1.state\", \"gt\": 1 } }", Units, FixturesDir)[0], "truth.ai.Bandit1.state is a string");
        Expect(Parse("{ \"check\": { \"all\": [ { \"path\": \"truth.ai.Bandit1.range_m\", \"lt\": 8000 }, { \"path\": \"truth.ai.Bandit1.pos.x\", \"gt\": 0 },"
            + " { \"path\": \"truth.ai.Bandit1.pos.y\", \"gt\": 500 }, { \"path\": \"truth.ai.Bandit1.pos.z\", \"lt\": 0 } ] } }", Units, FixturesDir).ReadsTruth,
            "an AI aircraft's range_m and pos are truth paths");
        ExpectContains(Errors("{ \"check\": { \"path\": \"truth.ai.Bandit1.range_m\", \"eq\": \"near\" } }", Units, FixturesDir)[0], "truth.ai.Bandit1.range_m is a number");

        ExpectContains(Errors("{ \"ai\": { \"pin\": \"Bandit1\" } }, " + Check, Units, FixturesDir)[0], "steps[0].ai: takes pin with target, path with points, or release alone");
        ExpectContains(Errors("{ \"ai\": { \"release\": \"Bandit1\", \"target\": \"own\" } }, " + Check, Units, FixturesDir)[0], "takes pin with target, path with points, or release alone");
        ExpectContains(Errors("{ \"ai\": { \"pin\": \"Bandit2\", \"target\": \"SAM9\" } }, " + Check, Units, FixturesDir)[0], "steps[0].ai.pin: no unit in the mission or an earlier spawn is named \"Bandit2\"");
        ExpectContains(Errors("{ \"ai\": { \"pin\": \"Bandit1\", \"target\": \"SAM9\" } }, " + Check, Units, FixturesDir)[0], "steps[0].ai.target: no unit in the mission or an earlier spawn is named \"SAM9\"");
        ExpectContains(Errors("{ \"ai\": { \"path\": \"Bandit1\", \"points\": \"1000,2000\" } }, " + Check, Units, FixturesDir)[0], "steps[0].ai.points: \"1000,2000\" is not a point");
        ExpectContains(Errors("{ \"analyze\": {} }, " + Check, Units, FixturesDir)[0], "steps[0].analyze: needs \"target\"");
        ExpectContains(Errors("{ \"check\": { \"shot_valid\": \"Bandit1\" } }", Units, FixturesDir)[0], "steps[0].check.shot_valid: no earlier analyze step names \"Bandit1\" (analyzed: none)");
        ExpectContains(Errors("{ \"analyze\": { \"target\": \"Bandit1\" } }, { \"restart\": {} }, { \"check\": { \"shot_valid\": \"Bandit1\" } }", Units, FixturesDir)[0],
            "steps[2].check.shot_valid: no earlier analyze step names \"Bandit1\"");
    }

    /// <summary>A clean run loads the framework and its plugins entries alone, so lint knows every GUID a config can name there.</summary>
    static void ConfigLint()
    {
        if (!FixtureModLintable)
        {
            throw new SkipException(FixtureModUnbuilt);
        }

        string fixture = Path.Combine(RepoRoot, "tests", "fixtures", "FixtureMod", "bin", "Release", "netstandard2.1").Replace('\\', '/');
        string clean = $"\"mission\": \"airborne\", \"mods\": \"clean\", \"plugins\": [\"{fixture}\"],";
        string step = "{ \"config\": { \"guid\": \"GUID\", \"section\": \"Fixture\", \"key\": \"Hide\", \"value\": \"Alpha\" } }, ";
        string seed = " \"config\": { \"GUID\": { \"Fixture\": { \"Label\": \"x\" } } },";
        const string Guid = "com.baanish.nuclearoption.agenticfixture";
        Expect(Parse(step.Replace("GUID", Guid) + Check, clean + seed.Replace("GUID", Guid)).Config.Count == 1, "the fixture's GUID in a clean run that lists it");
        var e = Errors(step.Replace("GUID", "com.example.typo") + Check, clean + seed.Replace("GUID", "com.example.mymod"));
        ExpectContains(e[0], $"config.com.example.mymod: no plugin in this clean run has the GUID \"com.example.mymod\" (plugins: {Guid}, com.baanish.nuclearoption.agenticframework)");
        ExpectContains(e[1], "steps[0].config.guid: no plugin in this clean run has the GUID \"com.example.typo\"");
        Expect(Parse(step.Replace("GUID", "com.example.mymod") + Check, Mirror + seed.Replace("GUID", "com.example.mymod")).Steps.Count == 2,
            "in mirror the install's plugins load too, so the ready gate asks the game instead");

        ExpectText(string.Join(" | ", Errors("{ \"config\": { \"guid\": \"g\", \"section\": \"S\", \"key\": \"K\" } }, " + Check, Mirror)),
            "steps[0].config: needs \"value\" (a config step sets a setting; read one with no-agentic call config)");
        ExpectContains(Errors("{ \"config\": { \"guid\": \"g\", \"section\": \"S\", \"key\": \"K\", \"value\": 1, \"dry_run\": true } }, " + Check, Mirror)[0],
            "unknown field \"dry_run\" (valid: guid, section, key, value)");
    }

    static void FreezePairs()
    {
        const string Freeze = "{ \"freeze\": {} }, ", Unfreeze = "{ \"unfreeze\": {} }, ";
        Expect(Parse(Freeze + "{ \"screenshot\": { \"name\": \"a\" } }, " + Unfreeze + Check).Steps.Count == 4, "a freeze and its unfreeze around a screenshot");
        ExpectText(string.Join(" | ", Errors(Freeze + Check)), "steps[0]: a freeze with no unfreeze after it; end the capture with { \"unfreeze\": {} }");
        ExpectText(string.Join(" | ", Errors(Unfreeze + Check)), "steps[0]: an unfreeze with no freeze before it");
        ExpectText(string.Join(" | ", Errors(Freeze + Freeze + Unfreeze + Check)), "steps[1]: a freeze inside the freeze at steps[0]; unfreeze first");
        ExpectText(string.Join(" | ", Errors(Freeze + "{ \"time\": { \"scale\": 1 } }, { \"restart\": {} }, " + Unfreeze + Check)),
            "steps[1]: time is refused while the freeze at steps[0] holds sim time; unfreeze before it | steps[2]: restart is refused while the freeze at steps[0] holds sim time; unfreeze before it");
        ExpectText(string.Join(" | ", Errors(Freeze + "{ \"input\": { \"drag\": \"200,200\", \"from\": \"100,100\", \"seconds\": 0.5 } }, { \"input\": { \"key\": \"Space\", \"press\": \"tap\", \"frames\": 2 } }, " + Unfreeze + Check)),
            "steps[1]: an input timed in seconds is refused while the freeze at steps[0] holds sim time, since it would never let go; time it in frames or unfreeze before it");
        const string Frozen = "{ \"time\": { \"scale\": 4 } }, " + Freeze + "{ \"check\": { \"path\": \"own.alive\", \"eq\": true }, \"for\": 100 }, " + Unfreeze + "{ \"check\": { \"path\": \"own.alive\", \"eq\": true }, \"for\": 400 }";
        ExpectText(Errors(Frozen, Top + " \"timeout\": 200,")[0], "timeout: 200 s can't fit the steps' 200 s of hold and for windows, plus boot; raise it");
        Parse(Frozen, Top + " \"timeout\": 201,");
    }

    static void ConfigMenuArgs()
    {
        string? Error(params (string Key, string Value)[] args) => CommandArgs.ConfigMenuArgsError(args.ToDictionary(a => a.Key, a => a.Value));
        Expect(Error(("show", "true")) is null && Error(("show", "true"), ("search", "com.example.mymod")) is null && Error(("show", "true"), ("search", "")) is null
            && Error(("show", "false")) is null, "show=true with or without a search, and show=false, are whole");
        ExpectText(Error()!, "needs show=true or show=false");
        ExpectText(Error(("search", "x"))!, "needs show=true or show=false");
        ExpectText(Error(("show", "yes"))!, "show=yes: use show=true to open Configuration Manager's window or show=false to close it");
        ExpectText(Error(("show", "false"), ("search", "x"))!, "search= goes with show=true only");

        Expect(Parse("{ \"config_menu\": { \"show\": true, \"search\": \"com.example.mymod\" } }, { \"config_menu\": { \"show\": false } }, " + Check).Steps.Count == 3,
            "lint takes an open with a search and a close");
        Expect(Parse("{ \"config_menu\": { \"show\": true, \"search\": \"com.example.mymod\", \"hover\": \"Show hints\" } }, " + Check).Steps.Count == 2,
            "lint takes a setting name with spaces alongside the search");
        ExpectText(string.Join(" | ", Errors("{ \"config_menu\": { \"show\": false, \"hover\": \"Hints\" } }, { \"config_menu\": { \"show\": true, \"hover\": \"  \" } }, " + Check)),
            "steps[0].config_menu: hover= goes with show=true only | steps[1].config_menu: hover= needs a setting name");
        Expect(Parse("{ \"config_menu\": { \"show\": true, \"search\": \"agenticfixture centre\", \"click\": \"Button\" } }, " + Check).Steps.Count == 2,
            "lint takes a setting to click alongside the search");
        ExpectText(string.Join(" | ", Errors("{ \"config_menu\": { \"show\": false, \"click\": \"Button\" } }, { \"config_menu\": { \"show\": true, \"click\": \"\" } }, " + Check)),
            "steps[0].config_menu: click= goes with show=true only | steps[1].config_menu: click= needs a setting name");
        ExpectText(string.Join(" | ", Errors("{ \"config_menu\": { \"show\": \"open\" } }, " + Check)),
            "steps[0].config_menu: show=open: use show=true to open Configuration Manager's window or show=false to close it");
    }

    static void TrackEnd()
    {
        foreach (string reason in new[] { "destroyed", "despawned", "disabled", "restart" })
            Parse($$"""{ "check": { "event": "track_end", "unit": "S1", "reason": "{{reason}}" } }""");
        ExpectContains(Errors("""{ "check": { "event": "track_end", "reason": "impact" } }""")[0], "never \"impact\"");
        ExpectContains(Errors("""{ "check": { "event": "missile_end", "reason": "restart" } }""")[0], "never \"restart\"");
    }

    static void KillBy()
    {
        Parse("""{ "check": { "event": "kill", "unit": "SAM1", "type": "Multirole1", "by": "Red 1" } }""");
        ExpectContains(Errors("""{ "check": { "event": "time_scale", "by": "Red 1" } }""")[0], "never \"Red 1\"");
    }

    static void TrackArgs()
    {
        const string Ship = "{ \"spawn\": { \"kind\": \"ship\", \"type\": \"SmallCarrier1\", \"faction\": \"Boscali\", \"back_m\": -55000, \"name\": \"S1\" } }, ";
        Expect(Parse(Ship + "{ \"track\": { \"unit\": \"S1\" } }, { \"track\": { \"release\": \"S1\" } }, " + Check).Steps.Count == 4,
            "lint takes a track of an earlier spawn and its release");
        ExpectText(string.Join(" | ", Errors(Ship + "{ \"track\": { \"unit\": \"S1\", \"release\": \"S1\" } }, { \"track\": { } }, { \"track\": { \"unit\": \"\" } }, " + Check)),
            "steps[1].track: takes exactly one of unit=<UniqueName> or release=<UniqueName> | steps[2].track: takes exactly one of unit=<UniqueName> or release=<UniqueName>"
            + " | steps[3].track: unit= needs a unit's UniqueName");
        ExpectText(string.Join(" | ", Errors("{ \"track\": { \"unit\": \"S1\" } }, " + Ship + Check)),
            "steps[0].track.unit: no unit in the mission or an earlier spawn is named \"S1\" (units by name: none)");
    }

    static void UiArgumentsAndShots()
    {
        string top = Top + " \"ui\": [\"Arrow\"],";
        ExpectText(string.Join(" | ", Errors(SpawnM1 + "{ \"check\": { \"ui_on_edge\": { \"missile\": \"m1\", \"edge\": \"bottom\" } } }", top)),
            "steps[1].check.ui_on_edge: needs \"ui\", a watched UI name");
        ExpectText(string.Join(" | ", Errors("{ \"check\": { \"visible\": [\"Arrow\"] } }", top)), "steps[0].check.visible: needs a string");
        ExpectText(string.Join(" | ", Errors("{ \"watch\": { \"ui\": [\"Arrow\"] } }, " + Check)), "steps[0].watch.ui: needs a string");
        ExpectContains(Errors("{ \"check\": { \"visible\": \"Arrow\", \"with_text\": \"\" } }", top)[0],
            "steps[0].check.with_text: true for any text, or the text itself (\"\" is no text; a blank label is { \"all\": [ { \"visible\": \"Arrow\" },");
        ExpectContains(Errors("{ \"screenshot\": { \"name\": \"arrow\" } }, { \"screenshot\": { \"name\": \"Arrow\" } }, " + Check)[0],
            "steps[1].screenshot.name: an earlier screenshot step is already named \"arrow\" (Windows file names ignore case)");
        ExpectContains(Errors("{ \"screenshot\": { \"name\": \"../a\" } }, " + Check)[0], "steps[0].screenshot: needs a \"name\" of letters, digits, _ and -");
        Expect(Parse("{ \"screenshot\": { \"name\": \"arrow-1\" } }, " + Check).Steps.Count == 2, "letters, digits and - name a screenshot");
        foreach (string hide in new[] { "true", "false" })
        {
            var shot = Parse("{ \"screenshot\": { \"name\": \"map\", \"hide_chat\": " + hide + " } }, " + Check).Steps[0];
            ExpectText(string.Join(" ", shot.Args), "name=map hide_chat=" + hide);
        }
        ExpectContains(Errors("{ \"screenshot\": { \"name\": \"map\", \"hide_chat\": \"true\" } }, " + Check)[0],
            "steps[0].screenshot.hide_chat: takes true or false");
    }

    static void ContactsByName()
    {
        const string absent = """{ "check": { "path": "contacts.SAM1.live", "missing": true } }""";
        ExpectText(Parse(absent, Units, FixturesDir).Steps[0].Condition!.Paths.Single(), "contacts.SAM1.live");
        ExpectContains(ScenarioFile.List(Templates), "\"missing\": true");
        ExpectContains(Errors(absent.Replace("SAM1", "Tree"), Units, FixturesDir)[0], "no unit in the mission or an earlier spawn is named \"Tree\"");
        ExpectContains(Errors(absent.Replace("true", "false"), Units, FixturesDir)[0], "missing: expected true");
        ExpectContains(Errors(absent.Replace("true", "true, \"eq\": false"), Units, FixturesDir)[0], "unknown field \"eq\"");

        var s = Parse("{ \"check\": { \"all\": [ { \"path\": \"contacts.SAM1.live\", \"eq\": true }, { \"path\": \"contacts.Bandit 1.A.range_m\", \"lt\": 9000 },"
            + " { \"path\": \"contacts.SAM1.side\", \"eq\": \"hostile\" }, { \"path\": \"contacts.SAM1.bearing_deg\", \"near\": 0, \"tol\": 20 } ] } }", Units, FixturesDir);
        ExpectText(string.Join(", ", s.Steps[0].Condition!.Paths), "contacts.SAM1.live, contacts.Bandit 1.A.range_m, contacts.SAM1.side, contacts.SAM1.bearing_deg");
        ExpectContains(Errors("{ \"check\": { \"path\": \"contacts.Agentic_Own.live\", \"eq\": true } }", Units, FixturesDir)[0],
            "steps[0].check.path: no unit in the mission or an earlier spawn is named \"Agentic_Own\" (units by name: Bandit1, Bandit 1.A, SAM1)");
        ExpectContains(Errors("{ \"check\": { \"path\": \"contacts.Tree.live\", \"eq\": true } }", Units, FixturesDir)[0], "no unit in the mission or an earlier spawn is named \"Tree\"");
        ExpectContains(Errors("{ \"check\": { \"path\": \"contacts.SAM1.side\", \"eq\": \"enemy\" } }", Units, FixturesDir)[0], "contacts.SAM1.side is one of friendly, hostile, neutral");
        ExpectContains(Errors("{ \"check\": { \"path\": \"contacts.SAM1.speed\", \"gt\": 1 } }", Units, FixturesDir)[0], "unknown path \"contacts.SAM1.speed\"");
    }

    static void UiContainerWatch()
    {
        var s = Parse("""
            { "watch": { "ui_container": "Hint, Later", "absent_ok": true } },
            { "check": { "visible": "Hint", "with_text_contains": "first second" } }
            """);
        ExpectText(string.Join(" ", s.Steps[0].Args), "ui_container=Hint, Later absent_ok=true");
        Expect(s.Steps[1].Condition is VisibleCondition { Ui: "Hint", WithTextContains: "first second" }, "container is watched for text checks");
        ExpectContains(Errors("""{ "watch": { "ui": "Label", "ui_container": "Hint" } }, """ + Check)[0],
            "takes ui or ui_container, not both");
        ExpectContains(Errors("""{ "watch": { "ui_container": "Hint" } }, """ + Check, Top + """ "ui": ["Hint"], """)[0],
            "\"Hint\" is already watched with ui");
    }

    static void UiNamesAndNamedChecks()
    {
        string top = Top + " \"ui\": [\"Arrow\"],";
        var s = Parse(SpawnM1 + "{ \"watch\": { \"ui\": \"Label, Other\" } }, { \"check\": { \"all\": [ { \"visible\": \"Label\", \"with_text\": \"SEEDED\" },"
            + " { \"ui_points_at\": { \"ui\": \"Arrow\", \"missile\": \"m1\", \"tol_deg\": 15 } }, { \"ui_on_edge\": { \"ui\": \"Arrow\", \"missile\": \"m1\", \"edge\": \"bottom\" } },"
            + " { \"not\": { \"visible\": \"Other\", \"with_text\": true } }, { \"path\": \"ui.Other.enabled_count\", \"eq\": 0 } ] } }", top);
        ExpectText($"{string.Join(" ", s.Ui)} | {string.Join(" ", s.Steps[1].Args)}", "Arrow | ui=Label, Other");
        Expect(s.Steps[2].Condition is AllCondition { Parts: [VisibleCondition { Ui: "Label", WithText: "SEEDED" }, PointsAtCondition { Missile: "m1", TolDeg: 15 },
            OnEdgeCondition { Edge: "bottom" }, NotCondition { Inner: VisibleCondition { WithText: "" } }, FieldCondition] }, "visible, ui_points_at, ui_on_edge, not visible with text, a ui path");
        ExpectText(string.Join(", ", s.Steps[2].Condition!.Paths.Take(2)), "ui.Label.count, ui.Label.enabled_count");

        ExpectContains(Errors("{ \"check\": { \"visible\": \"Nope\" } }", top)[0], "steps[0].check: \"Nope\" is not watched; list it in \"ui\" or an earlier watch step (watched: Arrow)");
        ExpectContains(Errors("{ \"check\": { \"path\": \"ui.Nope.count\", \"eq\": 0 } }", top)[0], "steps[0].check.path: \"Nope\" is not watched");
        ExpectContains(Errors("{ \"check\": { \"visible\": \"Late\" } }, { \"watch\": { \"ui\": \"Late\" } }", top)[0], "\"Late\" is not watched");
        ExpectContains(Errors(SpawnM1 + "{ \"check\": { \"ui_points_at\": { \"ui\": \"Arrow\", \"missile\": \"m1\" } } }", top)[0], "steps[1].check.ui_points_at: needs \"tol_deg\"");
        ExpectContains(Errors(SpawnM1 + "{ \"check\": { \"ui_on_edge\": { \"ui\": \"Arrow\", \"missile\": \"m1\", \"edge\": \"middle\" } } }", top)[0],
            "steps[1].check.ui_on_edge.edge: \"middle\" is not an edge (valid: top, bottom, left, right)");
        ExpectContains(Errors("{ \"check\": { \"ui_on_edge\": { \"ui\": \"Arrow\", \"edge\": \"top\" } } }", top)[0], "needs \"missile\"");
        ExpectContains(Errors(SpawnM1 + "{ \"check\": { \"ui_points_at\": { \"ui\": \"Arrow\", \"missile\": \"m9\", \"tol_deg\": 5 } } }", top)[0], "no earlier missile spawn step is named \"m9\"");
        ExpectContains(Errors("{ \"check\": { \"ui_points_at\": { \"ui\": \"Arrow\", \"tol\": 5 } } }", top)[0], "unknown field \"tol\" (valid: ui, missile, tol_deg)");
        ExpectContains(Errors("{ \"check\": { \"visible\": \"Arrow\", \"with_text\": 1 } }", top)[0], "with_text: true for any text, or the text itself");
        Expect(Parse("{ \"check\": { \"visible\": \"Arrow\", \"with_text_contains\": \"3 of\" } }", top).Steps[0].Condition
            is VisibleCondition { Ui: "Arrow", WithText: null, WithTextContains: "3 of" }, "with_text_contains parses");
        ExpectContains(Errors("{ \"check\": { \"visible\": \"Arrow\", \"with_text\": \"A\", \"with_text_contains\": \"A\" } }", top)[0],
            "steps[0].check: takes with_text or with_text_contains, not both");
        ExpectContains(Errors("{ \"check\": { \"visible\": \"Arrow\", \"with_text_contains\": \"\" } }", top)[0],
            "steps[0].check.with_text_contains: the part of the text to find, a string that is not empty");
        ExpectContains(Errors("{ \"check\": { \"visible\": \"Arrow\", \"with_text_contains\": true } }", top)[0], "with_text_contains: the part of the text to find");
        ExpectContains(Errors(Check, Top + " \"ui\": [\"Hud.Arrow\"],")[0], "ui[0]: \"Hud.Arrow\" is not a UI name this build can watch");
        ExpectContains(Errors("{ \"watch\": { \"ui\": \"A,,B\" } }, " + Check)[0], "steps[0].watch.ui: \"\" is not a UI name");
        ExpectContains(Errors("{ \"watch\": { \"ui\": \"Option[2]\", \"absent_ok\": true } }, " + Check)[0], "steps[0].watch.ui: \"Option[2]\" ends in a count, which picks one graphic only for an input place or act click");
        ExpectText(string.Join(" ", Parse("{ \"watch\": { \"ui\": \"Late\", \"absent_ok\": true } }, { \"check\": { \"not\": { \"visible\": \"Late\" } } }").Steps[0].Args), "ui=Late absent_ok=true");
        ExpectText(Errors("{ \"watch\": { \"ui\": \"Late\", \"absent_ok\": \"yes\" } }, " + Check)[0], "steps[0].watch.absent_ok: takes true or false");
    }

    static void ConfigArguments()
    {
        var s = Parse("{ \"config\": { \"guid\": \"com.example.mymod\", \"section\": \"General\", \"key\": \"Enabled\", \"value\": false } }, " + Check,
            Mirror + " \"config\": { \"com.example.mymod\": { \"General\": { \"Enabled\": true, \"Speed\": 0.5, \"Label\": \"x\" } } },");
        ExpectText(string.Join(" ", s.Steps[0].Args), "guid=com.example.mymod section=General key=Enabled value=false");
        ExpectText(string.Join(" | ", s.Config.Select(c => $"{c.Guid} [{c.Section}] {c.Key} = {c.Value}")),
            "com.example.mymod [General] Enabled = true | com.example.mymod [General] Speed = 0.5 | com.example.mymod [General] Label = x");
        ExpectContains(Errors(Check, Mirror + " \"config\": { \"com.example.mymod\": { \"General\": { \"Enabled\": [true] } } },")[0],
            "config.com.example.mymod.General.Enabled: a setting is a string, a number or true/false");
        ExpectContains(Errors(Check, Mirror + " \"config\": { \"com.example.mymod\": true },")[0], "config.com.example.mymod: needs an object");
        ExpectContains(Errors("{ \"config\": { \"guid\": \"g\", \"section\": \"S\" } }, " + Check)[0], "steps[0].config: needs \"key\"");
    }

    internal const string Top = "\"mission\": \"airborne\", \"mods\": \"clean\",";

    internal static Scenario Parse(string steps, string top = Top, string baseDir = "") =>
        ScenarioFile.Parse($"{{ {top} \"steps\": [ {steps} ] }}", baseDir.Length > 0 ? baseDir : Templates, "test", Templates);

    internal static IReadOnlyList<string> Errors(string steps, string top = Top, string baseDir = "") => Refused(() => Parse(steps, top, baseDir));

    internal static IReadOnlyList<string> Refused(Func<Scenario> parse)
    {
        try
        {
            parse();
        }
        catch (ScenarioException e)
        {
            return e.Errors;
        }

        throw new InvalidOperationException("expected the scenario to be refused");
    }

    internal const string Check = "{ \"check\": { \"path\": \"own.alt_msl_m\", \"gt\": 100 } }";

    /// <summary>An observer of the game's own Escalation, and a check it can run.</summary>
    internal const string Observer = "\"mission\": \"builtin:Escalation\", \"observe\": true, \"mods\": \"clean\",";

    internal const string ObserverCheck = "{ \"check\": { \"path\": \"mission.time_s\", \"gt\": 0 } }";

    static void BuiltInObserver()
    {
        var s = Parse("{ \"wait\": { \"path\": \"mission.time_s\", \"gt\": 5 }, \"timeout\": 30 }, { \"check\": { \"path\": \"truth.factions.Primeva.supply.COIN\", \"eq\": 8 } }, "
            + "{ \"check\": { \"path\": \"truth.factions.Boscali.alive.FleetCarrier1\", \"eq\": 0 } }, { \"camera\": { \"mode\": \"orbit\", \"target\": \"FleetCarrier1@Primeva\", "
            + "\"distance_m\": 400, \"hdg_deg\": 150, \"pitch_deg\": 15 } }, { \"time\": { \"scale\": 4 } }, { \"screenshot\": { \"name\": \"carrier\" } }", Observer);
        Expect(s.BuiltIn && s.Observe && s.MissionName == "Escalation" && s.MissionFile.Length == 0 && s.ReadsTruth, "builtin: names the game's own mission, observed, its faction counts read as truth");
        Expect(!Parse(Check).BuiltIn && !Parse(Check).Observe, "a template is no built-in mission, and a run flies unless it observes");

        ExpectText(Errors(ObserverCheck, "\"mission\": \"builtin:Escalation\", \"mods\": \"clean\",")[0],
            "mission: builtin:Escalation starts the player on the faction screen with no aircraft, so it runs with \"observe\": true");
        ExpectText(Errors(ObserverCheck, "\"mission\": \"builtin:\", \"observe\": true, \"mods\": \"clean\",")[0], "mission: builtin:<name> names one of the game's own missions, such as builtin:Escalation");
        ExpectText(Errors(ObserverCheck, Top + " \"observe\": \"yes\",")[0], "observe: true or false");
        ExpectText(string.Join(" | ", Errors(ObserverCheck, "\"mission\": \"builtin:Escalation\", \"observe\": true, \"peers\": { \"host\": { \"role\": \"host\", \"mods\": \"clean\" }, \"client\": { \"role\": \"client\", \"mods\": \"none\" } },")),
            "observe: a group's peers each fly a slot of their own, so only a single-player run observes | mission: a group hosts a mission file on loopback, so builtin:Escalation runs single player only");
        foreach (var path in new[] { "truth.factions.Primeva.supply", "truth.factions.Primeva.money.COIN", "truth.factions.Primeva" })
        {
            ExpectContains(Errors($"{{ \"check\": {{ \"path\": \"{path}\", \"gt\": 0 }} }}", Observer)[0], $"steps[0].check.path: unknown path \"{path}\"");
        }

        // Every step that needs the player's aircraft is refused before launch, on a mission whose units lint can read: the
        // watched.mission.json fixture is hostile_fighter with its player aircraft taken out, since an observer's mission has none.
        string dir = Path.GetDirectoryName(Fixture("watched.mission.json"))!;
        const string Watched = "\"mission\": \"watched.mission.json\", \"observe\": true, \"mods\": \"clean\",";
        Parse("{ \"ai\": { \"path\": \"Bandit1\", \"points\": \"0,0,3000\" } }, { \"check\": { \"path\": \"truth.units.Bandit1.alive\", \"eq\": true } }, " + ObserverCheck, Watched, dir);
        foreach (var (step, refused) in new[]
        {
            ("{ \"fly\": { \"mode\": \"off\" } }", "fly mode=off needs the player's aircraft"),
            ("{ \"act\": { \"gear\": \"up\" } }", "act gear=up needs the player's aircraft"),
            ("{ \"spawn\": { \"kind\": \"missile\", \"type\": \"AAM2\", \"faction\": \"Boscali\", \"back_m\": 3000, \"speed_mps\": 450, \"name\": \"m1\" } }", "spawn kind=missile type=AAM2 faction=Boscali back_m=3000 speed_mps=450 name=m1 needs the player's aircraft"),
            ("{ \"analyze\": { \"target\": \"Bandit1\" } }", "analyze target=Bandit1 needs the player's aircraft"),
            ("{ \"restart\": {} }", "restart needs the player's aircraft"),
            ("{ \"camera\": { \"mode\": \"orbit\", \"target\": \"own\", \"distance_m\": 40, \"hdg_deg\": 0, \"pitch_deg\": 0 } }", "camera mode=orbit target=own distance_m=40 hdg_deg=0 pitch_deg=0 needs the player's aircraft"),
            ("{ \"camera\": { \"mode\": \"cockpit\", \"hdg_deg\": 0, \"pitch_deg\": 0 } }", "camera mode=cockpit hdg_deg=0 pitch_deg=0 needs the player's aircraft"),
            ("{ \"camera\": { \"mode\": \"free\", \"x\": 0, \"z\": 0, \"alt_msl_m\": 100, \"look_at\": \"own\" } }", "camera mode=free x=0 z=0 alt_msl_m=100 look_at=own needs the player's aircraft"),
            ("{ \"ai\": { \"pin\": \"Bandit1\", \"target\": \"own\" } }", "ai pin=Bandit1 target=own needs the player's aircraft"),
            ("{ \"wait\": { \"path\": \"own.alive\", \"eq\": true }, \"timeout\": 5 }", "own.alive reads the player's aircraft"),
            ("{ \"check\": { \"path\": \"contacts.Bandit1.live\", \"eq\": true } }", "contacts.Bandit1.live reads the player's aircraft"),
            ("{ \"check\": { \"path\": \"truth.ai.own.state\", \"eq\": \"player controlled\" } }", "truth.ai.own.state reads the player's aircraft"),
            ("{ \"check\": { \"path\": \"truth.ai.nearest_range_m\", \"lt\": 5000 } }", "truth.ai.nearest_range_m reads the player's aircraft"),
            ("{ \"check\": { \"path\": \"truth.seen_by_enemy_age_s\", \"lt\": 4 } }", "truth.seen_by_enemy_age_s reads the player's aircraft"),
            ("{ \"wait\": { \"event\": \"damage\" }, \"timeout\": 5 }", "damage is an event on the player's aircraft"),
            ("{ \"wait\": { \"event\": \"mission_ready\" }, \"timeout\": 5 }", "mission_ready is an event on the player's aircraft"),
            ("{ \"check\": { \"event\": \"respawned\" } }", "respawned is an event on the player's aircraft"),
            ("{ \"check\": { \"event\": \"respawn_failed\" } }", "respawn_failed is an event on the player's aircraft"),
        })
        {
            ExpectText(Errors(step + ", " + ObserverCheck, Watched, dir)[0], $"steps[0]: {refused}, and an observer has none");
        }
    }

    /// <summary>
    /// The fixture mod builds against the game's own assemblies (build/Build.ps1), so off Windows it is usually not built;
    /// there the scenarios that load it are skipped until it is. On Windows an unbuilt fixture mod stays a failure.
    /// </summary>
    static bool FixtureModLintable => OperatingSystem.IsWindows()
        || File.Exists(Path.Combine(RepoRoot, "tests", "fixtures", "FixtureMod", "bin", "Release", "netstandard2.1", "NoAgenticFixture.dll"));

    const string FixtureModUnbuilt = "the fixture mod is not built (build/Build.ps1 builds it against the game)";

    /// <summary>
    /// The examples are read where they stand, since the fixture ones name the fixture mod's build folder by a relative path.
    /// Each loads under its file's name, which names its run folder and its story.
    /// The NO Map Overhaul examples load a published plugin a person downloads into .cache/mods, so they are skipped until it is there.
    /// </summary>
    static void BundledScenariosLint()
    {
        string examples = Path.Combine(RepoRoot, "examples");
        string mapOverhaul = Path.Combine(examples, "acceptance", "map_overhaul");
        bool mapOverhaulFetched = Directory.Exists(Path.Combine(RepoRoot, ".cache", "mods", "NoMapOverhaul-v0.7.0-beta-1", "BepInEx", "plugins", "NoMapOverhaul"));
        if (!mapOverhaulFetched)
        {
            Console.WriteLine($"SKIP linting {Path.GetRelativePath(RepoRoot, mapOverhaul)}: the NO Map Overhaul plugin is not in .cache/mods (see its README)");
        }

        var files = Directory.GetFiles(Templates, "*" + ScenarioFile.Extension, SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(examples, "*" + ScenarioFile.Extension, SearchOption.AllDirectories)
                .Where(f => mapOverhaulFetched || !f.StartsWith(mapOverhaul + Path.DirectorySeparatorChar, StringComparison.Ordinal))).ToList();
        if (!FixtureModLintable)
        {
            var fixtureExamples = files.Where(f => File.ReadAllText(f).Contains("tests/fixtures/FixtureMod/", StringComparison.Ordinal)).ToList();
            Console.WriteLine($"SKIP linting the {fixtureExamples.Count} examples that load the fixture mod: {FixtureModUnbuilt}");
            files = files.Except(fixtureExamples).ToList();
        }

        Expect(files.Count >= 12, $"expected the smoke and selftest templates and the examples, found {files.Count}");
        foreach (var file in files)
        {
            ExpectText(ScenarioFile.Load(file, Templates).Name + ScenarioFile.Extension, Path.GetFileName(file));
        }

        foreach (var (name, _, _) in SelfTest.Cases)
        {
            Expect(File.Exists(Path.Combine(Templates, "selftest", name + ScenarioFile.Extension)), $"selftest/{name}{ScenarioFile.Extension} is missing");
        }

        var exit = ScenarioFile.Load(Path.Combine(Templates, "selftest", "game_exit" + ScenarioFile.Extension), Templates);
        Expect(exit.Steps.Any(s => s.Kind == CommandNames.Mark && s.Args.Contains($"{CommandArgs.Label}={SelfTest.EndGameMark}")), "game_exit marks where the selftest ends the game");
    }

    /// <summary>
    /// The war template, the default crowd for measuring a mod's cost: a clean tier with no plugins loads only the game, so every
    /// unit is stock; and each frame-time window must open on a require that the crowd is alive and be followed by one that a
    /// missile was launched inside it before the window closes, so a thinned-out or quiet fight never passes for a busy one.
    /// </summary>
    static void WarTemplateIsAStockCrowd()
    {
        var war = ScenarioFile.Load(Path.Combine(Templates, "war" + ScenarioFile.Extension), Templates);
        Expect(war.Tier == Profile.Clean && war.Plugins.Count == 0 && war.Measure, "the war is a clean measurement with no plugins");
        var steps = war.Steps.ToList();
        Expect(war.Aircraft is not null && steps[0].Condition is AllCondition first
                && first.Parts.OfType<FieldCondition>().Single(p => p.Path == "own.type").Value as string == war.Aircraft,
            "the first require's own.type names the header's aircraft, so a run that flies another changes both");
        int Mark(string window) => steps.FindIndex(s => s.Kind == CommandNames.Mark && s.Args.Contains($"{CommandArgs.Label}={window}"));
        string Arg(Step step, string name) => step.Args.Single(a => a.StartsWith(name + "=", StringComparison.Ordinal));
        ExpectText(string.Join(", ", steps.Take(Mark("w1")).Where(s => s.Kind == CommandNames.Spawn).GroupBy(s => $"{Arg(s, "kind")} {Arg(s, "faction")} {Arg(s, "type")}")
                .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} x{g.Count()}")),
            "kind=aircraft faction=Boscali type=Fighter1 x16, kind=aircraft faction=Primeva type=Multirole1 x16, kind=vehicle faction=Boscali type=6x6_1_AT x25, "
            + "kind=vehicle faction=Boscali type=Linebreaker_IFV x25, kind=vehicle faction=Boscali type=MBT1 x25, kind=vehicle faction=Primeva type=Linebreaker_IFV x25, "
            + "kind=vehicle faction=Primeva type=MBT1 x25, kind=vehicle faction=Primeva type=SPAAG1 x25");
        foreach (var window in new[] { "w1", "w2", "w3" })
        {
            int mark = Mark(window);
            Expect(mark > 1 && steps[mark - 1].Kind == CommandNames.Perf && steps[mark - 1].Args.Count == 0, $"{window} marks its start right after the perf step that opens it");
            ExpectText(steps[mark - 2] is { Kind: StepKinds.Require, Condition: AllCondition crowd }
                    ? string.Join(", ", crowd.Parts.Select(p => p is FieldCondition { Op: Comparator.Gt } f ? $"{f.Path} > {f.Value}" : "?").Order(StringComparer.Ordinal))
                    : "no crowd require",
                "truth.factions.Boscali.alive.6x6_1_AT > 14, truth.factions.Boscali.alive.Fighter1 > 9, truth.factions.Boscali.alive.Linebreaker_IFV > 14, "
                + "truth.factions.Boscali.alive.MBT1 > 14, truth.factions.Primeva.alive.Linebreaker_IFV > 14, truth.factions.Primeva.alive.MBT1 > 14, "
                + "truth.factions.Primeva.alive.Multirole1 > 9, truth.factions.Primeva.alive.SPAAG1 > 14");
            int perf = steps.FindIndex(mark, s => s.Kind == CommandNames.Perf && s.Args.Contains($"{CommandArgs.Label}={window}"));
            int hold = steps.FindIndex(mark, s => s.Kind == StepKinds.Wait && s.HoldS > 0);
            var spawned = steps.Take(mark).Where(s => s.Kind == CommandNames.Spawn).ToList();
            int side = new Dictionary<string, int> { ["w1"] = 16, ["w2"] = 28, ["w3"] = 40 }[window];
            ExpectText(string.Join(", ", spawned.Where(s => Arg(s, "kind") == "kind=aircraft").GroupBy(s => Arg(s, "faction")).OrderBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => $"{g.Key} x{g.Count()}")),
                $"faction=Boscali x{side}, faction=Primeva x{side}");
            Expect(!steps.Skip(mark - 1).Take(perf - mark + 2).Any(s => s.Kind == CommandNames.Spawn), $"{window} spawns nothing between the perf that opens it and the one that closes it");
            Expect(hold > mark && hold < perf && steps[hold].HoldS == 20 && steps[hold].Condition is FieldCondition { Path: "own.alive", Op: Comparator.Eq, Value: true },
                $"{window} holds 20 s with the player alive between its mark and its close");
            foreach (var span in new[] { steps.Skip(mark).Take(hold - mark), steps.Skip(hold).Take(perf - hold) })
            {
                // Each gate as the kind of the units spawned before the window that it names, how many names it holds, and its bound: "kind=vehicle x150 < 4000".
                var gates = span.Where(s => s.Kind == StepKinds.Require && s.Condition is AnyCondition).Select(s => (s.DeadlineS, Parts: ((AnyCondition)s.Condition!).Parts
                    .Select(p => p is AllCondition { Parts: [FieldCondition { Path: var alive, Op: Comparator.Eq, Value: true }, FieldCondition { Op: Comparator.Lt } range] }
                        && range.Path.Split('.') is [_, _, var unit, _] && range.Path == $"truth.units.{unit}.range_m" && alive == $"truth.units.{unit}.alive"
                        ? (Unit: unit, Bound: range.Value)
                        : (Unit: "?", Bound: null)).ToList())).ToList();
                string Kind(string unit) => spawned.SingleOrDefault(x => Arg(x, "name") == $"name={unit}") is { } spawn ? Arg(spawn, "kind") : "?";
                ExpectText(string.Join(", ", gates.Select(g => $"{string.Join(" | ", g.Parts.Select(p => Kind(p.Unit)).Distinct())} x{g.Parts.Count} < {string.Join(" | ", g.Parts.Select(p => p.Bound).Distinct())}"
                        + (g.DeadlineS == 0 ? "" : $" within {g.DeadlineS} s"))),
                    "kind=vehicle x150 < 4000");
                foreach (var (_, parts) in gates)
                {
                    var kind = Kind(parts[0].Unit);
                    Expect(parts.Select(p => p.Unit).Order(StringComparer.Ordinal).SequenceEqual(spawned.Where(s => Arg(s, "kind") == kind).Select(s => Arg(s, "name")["name=".Length..]).Order(StringComparer.Ordinal)),
                        $"{window}'s {kind} gate names every {kind} unit spawned before it exactly once");
                }
            }
            Expect(perf > mark && steps.Skip(mark).Take(perf - mark).Any(s => s.Kind == StepKinds.Require && s.Condition is EventCondition { Name: EventNames.AiLaunch } launch
                    && launch.Since == window),
                $"{window} closes its frames only after a require on a launch since its mark");
            string Recorded(Step s) => s.Condition is RecordCondition { Path: { } path } ? $"{path} \"{s.Label}\"" : "no path record";
            ExpectText($"{Recorded(steps[mark - 3])}, {Recorded(steps[perf + 3])}",
                $"truth.ai.nearest_range_m \"nearest AI aircraft at the start of {window} (m)\", truth.ai.nearest_range_m \"nearest AI aircraft at the end of {window} (m)\"");
            Expect(!steps.Skip(mark).Take(perf - mark).Any(s => s.Condition is RecordCondition { Path: "truth.ai.nearest_range_m" }), $"{window} reads no nearest range inside its perf bracket");
        }
    }

    static void UnknownConditionField()
    {
        var e = Errors("{ \"check\": { \"path\": \"own.alt_msl_m\", \"near\": 3000, \"tolerance\": 50 } }");
        ExpectContains(e[0], "steps[0].check: unknown field \"tolerance\" (valid: path, eq, lt, gt, between, near, tol)");
    }

    static void UnknownPath()
    {
        var e = Errors("{ \"check\": { \"path\": \"own.altitude\", \"gt\": 100 } }");
        ExpectContains(e[0], "steps[0].check.path: unknown path \"own.altitude\" (valid: own.id, ");
        ExpectContains(e[0], SampleFields.OwnAltMslM);
    }

    /// <summary>near carries its tol, and for is a hold, never a deadline; tol goes with near alone.</summary>
    static void TolWithoutNear()
    {
        Expect(Parse("{ \"check\": { \"path\": \"own.alt_msl_m\", \"near\": 3000, \"tol\": 100 }, \"for\": 60 }").Steps[0]
            is { HoldS: 60, DeadlineS: 0, Condition: FieldCondition { Op: Comparator.Near, Tol: 100 } }, "near 3,000 +/- 100 for 60 s");
        ExpectContains(Errors("{ \"check\": { \"path\": \"own.alt_msl_m\", \"gt\": 100, \"tol\": 5 } }")[0], "\"tol\" goes with \"near\" and only with it");
    }

    /// <summary>An agent launches a draft to learn what its steps should be, so launch neither reads nor requires them.</summary>
    static void StageReadsSteps()
    {
        Scenario Stage(string steps) => ScenarioFile.Parse("{ \"mission\": \"airborne\", \"mods\": \"clean\", \"steps\": [" + steps + "] }", Templates, "stage", Templates, launch: true, stage: true);
        Expect(Stage("{ \"require\": { \"path\": \"own.alive\", \"eq\": true } }").Steps.Count == 1, "stage keeps a require-only scene's steps");
        ExpectContains(Refused(() => Stage("{ \"fly\": { \"mode\": \"typo\" } }"))[0], "mode");
    }

    static void LaunchIgnoresSteps()
    {
        var draft = ScenarioFile.Parse("{ \"mission\": \"airborne\", \"mods\": \"clean\", \"steps\": [ { \"fly\": { \"mode\": \"of\" } } ] }", Templates, "draft", Templates, launch: true);
        Expect(draft.Steps.Count == 0 && draft.MissionName == "airborne" && draft.Tier == "clean", "a launch loads the mission and tier, and no steps");
        Expect(ScenarioFile.Parse("{ \"mission\": \"airborne\" }", Templates, "bare", Templates, launch: true).Steps.Count == 0, "a launch needs no steps at all");
        ExpectContains(Refused(() => ScenarioFile.Parse("{ \"mission\": \"airborne\", \"mods\": \"full\" }", Templates, "bad", Templates, launch: true))[0], "mods: \"full\" is not a tier");
    }

    static void StepsRequired() =>
        ExpectText(Refused(() => ScenarioFile.Parse("{ \"mission\": \"airborne\" }", Templates, "draft", Templates)).Single(), "steps: missing");

    static void MeasureWithoutRecord() =>
        ExpectText(Refused(() => ScenarioFile.Load(Fixture("measure_without_record.scenario.jsonc"), Templates)).Single(),
            "steps: \"measure\": true but no record step, so the run could never be MEASURED");

    static void RecordWithoutMeasure() =>
        ExpectText(Refused(() => ScenarioFile.Load(Fixture("record_without_measure.scenario.jsonc"), Templates)).Single(),
            "steps: no check step, so the run could never PASS (a measurement says \"measure\": true and records instead)");

    static void RequireWithoutCheck() =>
        ExpectText(Refused(() => ScenarioFile.Load(Fixture("require_without_check.scenario.jsonc"), Templates)).Single(),
            "steps: no check step. A require step is a precondition and never counts toward PASS. A failed require ends the run as INCONCLUSIVE (setup:). Use a check step for what the run is meant to prove. The last require is at steps[1]. For a measurement, set \"measure\": true and use record steps instead.");

    static void SavedLoadoutCounts()
    {
        string json = File.ReadAllText(Fixture("saved_loadouts.mission.json"));
        Expect(MissionLint.LoadoutErrors(json).Count == 0, "offline lint defers prefab counts");
        ExpectText(string.Join(" | ", MissionLint.LoadoutErrors(json, _ => 4)),
            "aircraft Three (mod_jet).savedLoadout.Selected: 3 entries, but the aircraft has 4 hardpoint sets; supply one entry per hardpoint set, or [] for the default loadout");
        Expect(MissionLint.LoadoutErrors(json, _ => 3).Count == 0, "matching counts and default selections pass");
        ExpectContains(MissionLint.Errors(File.ReadAllText(Fixture("malformed_loadout.mission.json"))).Single(), "needs an array");
    }

    static void SeedRefusal()
    {
        Scenario Read(string steps) => ScenarioFile.Parse($$"""
            { "mission": "airborne", "mods": "clean", "steps": [ {{steps}} { "check": { "path": "own.alive", "eq": true } } ] }
            """, Templates, "seeded", Templates);
        var plain = Read("");
        Expect(ScenarioFile.SeedRefusal(plain, seed: 1, uncapped: false, online: false) is null, "an offline scenario takes a seed");
        Expect(ScenarioFile.SeedRefusal(Read("""{ "perf": { "label": "x" } },"""), seed: null, uncapped: true, online: true) is null, "without a seed nothing is refused");
        ExpectText(ScenarioFile.SeedRefusal(plain, 1, uncapped: false, online: true)!, "--seed needs offline single player: it pins one game's frames; drop it, or the peers, --steam-mp or --join");
        ExpectText(ScenarioFile.SeedRefusal(plain, 1, uncapped: true, online: false)!, "--seed sets the frame cap from the sim speed; drop --uncapped");
        ExpectText(ScenarioFile.SeedRefusal(Read("""{ "video": { "name": "a", "seconds": 1, "fps": 30, "resolution": "1280x720" } },"""), 1, uncapped: false, online: false)!,
            "--seed paces one physics step a frame, which a video step's own frame rate would change; record it in a run without --seed");
        ExpectText(ScenarioFile.SeedRefusal(Read("""{ "perf": {} }, { "perf": { "label": "flight" } },"""), 1, uncapped: false, online: false)!,
            "--seed caps frames at the sim speed, so its perf steps would measure the cap; run it without --seed");
        var group = ScenarioFile.Parse("""
            { "mission": "group_airborne", "peers": { "host": { "role": "host", "mods": "clean" }, "client": { "role": "client", "mods": "clean" } },
              "steps": [ { "check": { "path": "own.alive", "eq": true } } ] }
            """, Templates, "seeded_group", Templates);
        ExpectContains(ScenarioFile.SeedRefusal(group, 1, uncapped: false, online: false) ?? "", "--seed needs offline single player");
    }

    static void Tiers()
    {
        ExpectText(Parse(Check, "\"mission\": \"airborne\",").Tier, "mirror");
        ExpectContains(Errors(Check, "\"mission\": \"airborne\", \"mods\": \"full\",")[0], "mods: \"full\" is not a tier this build runs (valid: clean, mirror, live)");
    }

    static void WaitWithoutTimeout()
    {
        ExpectContains(Errors("{ \"wait\": { \"path\": \"own.alt_msl_m\", \"gt\": 100 } }, " + Check)[0], "a wait needs \"timeout\"");
        ExpectContains(Errors("{ \"log\": \"loaded\" }, " + Check)[0], "a log needs \"timeout\"");
    }

    static void Sleep()
    {
        var step = Parse("{ \"sleep\": 1.5 }, " + Check).Steps[0];
        var window = new Window(10, step.DeadlineS, step.HoldS, 1);
        window.TimeScale(10, 4);
        var scope = new ConditionScope(Array.Empty<TraceRecord>(), 0);
        WindowState Feed(double t) => window.Feed(t, step.Condition!.Read(new TraceRecord { T = t }, scope));
        Expect(Feed(10.1) == WindowState.Pending && Feed(11.5) == WindowState.Pending && Feed(11.6) == WindowState.Met,
            "at 4x, sleep ends 1.5 sim seconds after the first sample");
        step = Parse("{ \"sleep\": 0.000001 }, " + Check).Steps[0];
        window = new Window(0, step.DeadlineS, step.HoldS, 1);
        Expect(Feed(0) == WindowState.Pending && Feed(0.001) == WindowState.Met, "even a sub-millisecond sleep needs sim time to advance");
        ExpectContains(Errors("{ \"sleep\": 0 }, " + Check)[0], "sleep: needs a number above zero");
        ExpectContains(Errors("{ \"sleep\": 18001 }, " + Check)[0], "sleep takes at most 18,000 sim seconds");
        ExpectContains(Errors("{ \"freeze\": {} }, { \"sleep\": 1 }, { \"unfreeze\": {} }, " + Check)[0], "sleep is refused while");
        const string longSleep = "{ \"sleep\": 1800 }, " + Check;
        Parse(longSleep, Top + " \"speed\": 4, \"timeout\": 600,");
        ExpectContains(Errors(longSleep, Top + " \"speed\": 1, \"timeout\": 600,")[0], "can't fit the steps' 1,800 s");
        Scenario Override(int speed, SpeedFlag flag) => ScenarioFile.Parse(
            $"{{ {Top} \"speed\": {speed}, \"timeout\": 600, \"steps\": [ {longSleep} ] }}", Templates, "test", Templates, speedFlag: flag);
        Override(1, new SpeedFlag(4, "--speed 4"));
        ExpectContains(Refused(() => Override(4, new SpeedFlag(1, "--realtime")))[0], "can't fit the steps' 1,800 s");
    }

    static void AllErrors()
    {
        var e = Errors("{ \"spawnn\": {} }, { \"check\": { \"path\": \"own.nope\", \"gt\": 1 }, \"within\": -1 }", "\"mission\": \"nowhere\", \"mods\": \"clean\", \"sound\": true,");
        string[] starts =
        {
            "unknown field \"sound\"", "mission: \"nowhere\" is neither a template", "steps[0]: needs exactly one step kind (valid: ", "steps[0]: unknown field \"spawnn\"",
            "steps[1].check.path: unknown path \"own.nope\"", "steps[1].within: needs a number above zero",
        };
        Expect(e.Count == starts.Length && starts.All(s => e.Any(x => x.StartsWith(s, StringComparison.Ordinal))), "the six errors, in any order: " + string.Join(" | ", e));
    }

    static void InvalidFieldName() =>
        ExpectContains(Errors("""{ "sleep": { "\uD800": 1 } }""")[0], "steps[0].sleep: invalid Unicode in field name");

    static void DuplicateScenarioFields()
    {
        var errors = Errors("""{ "check": { "path": "own.alive", "eq": false, "eq": true } }""", Top + " \"mods\": \"live\",");
        ExpectText(string.Join(" | ", errors), "scenario: duplicate field \"mods\" | steps[0].check: duplicate field \"eq\"");
    }

    static void PluginsEntryTwice()
    {
        string folder = AppContext.BaseDirectory.Replace('\\', '/').TrimEnd('/');
        var e = Errors(Check, $"\"mission\": \"airborne\", \"mods\": \"clean\", \"plugins\": [\"{folder}\", \"{folder}/\"],");
        ExpectContains(e[0], "plugins[1]: ");
        ExpectContains(e[0], " is already a plugins entry");
    }

    static void BoundOfTheWrongType()
    {
        ExpectContains(Errors("{ \"check\": { \"path\": \"own.alive\", \"eq\": 1 } }")[0], "steps[0].check: own.alive is true or false, so it takes \"eq\": true or false");
        ExpectContains(Errors("{ \"check\": { \"path\": \"focused\", \"gt\": 0 } }")[0], "focused is true or false");
        ExpectContains(Errors("{ \"check\": { \"path\": \"own.type\", \"near\": 1, \"tol\": 0 } }")[0], "own.type is a string");
        ExpectContains(Errors("{ \"check\": { \"path\": \"own.alt_msl_m\", \"eq\": \"3000\" } }")[0], "own.alt_msl_m is a number");
        Expect(Parse("{ \"check\": { \"path\": \"own.alive\", \"eq\": true } }").Steps[0].Condition is FieldCondition { Value: true }, "own.alive eq true is valid");
    }

    static void StagedHoldBudget()
    {
        const string scenario = """
            { "mission": "airborne", "timeout": 180, "speed": 4, "steps": [
              { "check": { "path": "own.alive", "eq": true }, "for": 300 }
            ] }
            """;
        ExpectContains(Refused(() => ScenarioFile.Parse(scenario, Templates, "test", Templates, launch: true, stage: true))[0], "300 s of hold");
    }

    static void SlowHoldBudget() =>
        ExpectContains(Errors("""{ "check": { "path": "own.alive", "eq": true }, "for": 100 }""", Top + " \"speed\": 0.5, \"timeout\": 150,")[0], "200 s of hold");

    static void PlannedHoldBudget()
    {
        const string hold = """{ "check": { "path": "own.alive", "eq": true }, "for": 300 }""";
        const string fast = Top + " \"speed\": 4,";
        Parse(hold, fast + " \"timeout\": 180,");
        string scenario = $"{{ {fast} \"timeout\": 180, \"steps\": [{hold}] }}";
        ExpectContains(Refused(() => ScenarioFile.Parse(scenario, Templates, "test", Templates, speedFlag: new SpeedFlag(1, "--realtime")))[0], "300 s of hold");
        ExpectContains(Refused(() => ScenarioFile.Parse(scenario, Templates, "test", Templates, joined: true))[0], "300 s of hold");
        ExpectContains(Errors(hold, fast + " \"timeout\": 75,")[0], "75 s of hold");
        ExpectContains(Errors("{ \"perf\": {} }, " + hold, fast + " \"timeout\": 180,")[0], "300 s of hold");
        const string wait = """{ "wait": { "path": "own.alive", "eq": true }, "hold": 10, "timeout": 20 }""";
        ExpectContains(Errors(wait + ", " + hold, Top + " \"timeout\": 85,")[0], "85 s of hold");
    }

    /// <summary>The smoke template's steps at 1x with "timeout": 60: every run would end harness: at the timeout.</summary>
    static void TimeoutTooShort() =>
        ExpectContains(Errors("{ \"wait\": { \"path\": \"own.alt_msl_m\", \"near\": 3000, \"tol\": 100 }, \"timeout\": 30, \"hold\": 3 }, "
                + "{ \"check\": { \"path\": \"own.alt_msl_m\", \"near\": 3000, \"tol\": 100 }, \"for\": 60 }", Top + " \"speed\": 1, \"timeout\": 60,")[0],
            "timeout: 60 s can't fit the steps' 63 s of hold and for windows");

    static void TimeoutCap()
    {
        ExpectText(Errors(Check, Top + " \"timeout\": 18001,")[0], "timeout: 18,001 s is above 18,000 s, the maximum run timeout");
        Expect(Parse(Check, Top + " \"timeout\": 18000,").TimeoutS == 18000, "five hours is the longest run lint allows");
        Expect(Parse("{ \"check\": { \"path\": \"own.alive\", \"eq\": true }, \"for\": 700 }", Top + " \"timeout\": 900,").Steps[0].HoldS == 700,
            "a window longer than the idle watchdog fits a long run");
    }

    static void ConditionsNest()
    {
        var s = Parse("{ \"mark\": { \"label\": \"go\" } }, "
            + "{ \"require\": { \"any\": [ { \"path\": \"own.type\", \"eq\": \"COIN\" }, { \"not\": { \"path\": \"own.alive\", \"eq\": false } } ] }, \"within\": 2 }, "
            + "{ \"log\": \"^mark go$\", \"source\": \"NO Agentic Framework\", \"timeout\": 5 }, "
            + "{ \"check\": { \"all\": [ { \"event\": \"mark\", \"label\": \"go\" }, { \"log\": \"loaded\", \"since\": \"go\" } ] }, \"for\": 1 }");
        ExpectText(string.Join(" ", s.Steps.Select(x => x.Kind)), "mark require log check");
        Expect(s.Steps[1].Condition is AnyCondition { Parts: [FieldCondition, NotCondition { Inner: FieldCondition }] } && s.Steps[1].DeadlineS == 2, "require any(field, not(field)) within 2");
        Expect(s.Steps[2].Condition is LogCondition { Source: "NO Agentic Framework" } && s.Steps[2].DeadlineS == 5, "a log step is a wait on a log condition");
        Expect(s.Steps[3].Condition is AllCondition { Parts: [EventCondition { Name: "mark" }, LogCondition { Since: "go" }] }, "all(event, log since go)");
        ExpectContains(Errors("{ \"check\": { \"all\": [] } }")[0], "steps[0].check.all: needs at least one condition");
        ExpectContains(Errors("{ \"check\": { \"path\": \"own.alt_msl_m\", \"gt\": 1, \"event\": \"mark\" } }")[0], "needs exactly one of path, event, log, all, any, not");
    }

    static void UnknownEvent()
    {
        ExpectContains(Errors("{ \"check\": { \"event\": \"warning\" } }")[0], "steps[0].check.event: unknown event \"warning\" (valid: ");
        ExpectContains(Errors("{ \"check\": { \"event\": \"time_scale\", \"scale\": 0 } }")[0], "unknown field \"scale\" (valid: from, to, by, event, since)");
    }

    const string SpawnM1 = "{ \"spawn\": { \"kind\": \"missile\", \"type\": \"AAM2\", \"faction\": \"Boscali\", \"back_m\": 3000, \"speed_mps\": 450, \"name\": \"m1\" } }, ";

    /// <summary>threats.missiles.m1 is the missile an earlier spawn named m1; any other name could never be in the trace.</summary>
    static void MissilePathsNeedASpawn()
    {
        var s = Parse(SpawnM1 + "{ \"check\": { \"all\": [ { \"path\": \"threats.missiles.m1.range_m\", \"lt\": 2000 }, { \"path\": \"threats.missiles.m1.marker\", \"eq\": \"live\" },"
            + " { \"path\": \"threats.missiles.m1.cam.z\", \"lt\": 0 }, { \"event\": \"missile_end\", \"missile\": \"m1\", \"result\": \"hit\" } ] } }");
        ExpectText(string.Join(" ", s.Steps[0].Args), "kind=missile type=AAM2 faction=Boscali back_m=3000 speed_mps=450 name=m1");
        ExpectText(string.Join(", ", s.Steps[1].Condition!.Paths), "threats.missiles.m1.range_m, threats.missiles.m1.marker, threats.missiles.m1.cam.z");
        ExpectContains(Errors(SpawnM1 + "{ \"check\": { \"path\": \"threats.missiles.m2.range_m\", \"lt\": 2000 } }")[0], "steps[1].check.path: no earlier missile spawn step is named \"m2\" (earlier spawns: m1)");
        ExpectContains(Errors("{ \"check\": { \"path\": \"threats.missiles.m1.range_m\", \"lt\": 2000 } }, " + SpawnM1.TrimEnd(' ', ','))[0], "no earlier missile spawn step is named \"m1\" (earlier spawns: none)");
        ExpectContains(Errors(SpawnM1 + "{ \"check\": { \"path\": \"threats.missiles.m1.speed\", \"lt\": 2000 } }")[0], "unknown path \"threats.missiles.m1.speed\"");
        ExpectContains(Errors(SpawnM1 + "{ \"check\": { \"event\": \"warning_on\", \"missile\": \"m3\" } }")[0], "steps[1].check.missile: no earlier missile spawn step is named \"m3\"");
        ExpectContains(Errors(SpawnM1 + SpawnM1 + Check)[0], "steps[1].spawn.name: an earlier spawn step is already named \"m1\"");
        ExpectContains(Errors(SpawnM1.Replace("\"m1\"", "\"m.1\"") + Check)[0], "steps[0].spawn.name: \"m.1\" names a path segment");
        ExpectContains(Errors(SpawnM1.Replace("\"m1\"", "\"own\"") + Check)[0], "steps[0].spawn.name: \"own\" means the player");
    }

    /// <summary>A string outside a field's fixed values could never match, so the check would FAIL after the boot.</summary>
    static void ChoicesAreChecked()
    {
        ExpectContains(Errors("{ \"check\": { \"path\": \"own.gear\", \"eq\": \"retracted\" } }")[0], "steps[0].check.eq: own.gear is one of up, down, extending, retracting, unknown, never \"retracted\"");
        ExpectContains(Errors(SpawnM1 + "{ \"check\": { \"path\": \"threats.missiles.m1.marker\", \"eq\": \"stale\" } }")[0], "threats.missiles.m1.marker is one of live, outdated, none");
        ExpectContains(Errors(SpawnM1 + "{ \"check\": { \"event\": \"missile_end\", \"missile\": \"m1\", \"result\": \"kill\" } }")[0], "steps[1].check.result: result is one of hit, miss, never \"kill\"");
        ExpectContains(Errors("{ \"check\": { \"event\": \"gear\", \"state\": \"locked\" } }")[0], "state is one of up, down, extending, retracting, unknown");
        Expect(Parse("{ \"check\": { \"all\": [ { \"path\": \"own.gear\", \"eq\": \"up\" }, { \"event\": \"gear\", \"state\": \"down\" }, { \"path\": \"own.station.ready\", \"eq\": true } ] } }")
            .Steps[0].Condition is AllCondition { Parts.Count: 3 }, "gear up, a gear event going down, and a ready station are valid");
    }

    /// <summary>The trace writes "to" as the number 0, so a "0" string filter could never match and the check would FAIL after the boot.</summary>
    static void EventFilterOfTheWrongType()
    {
        ExpectContains(Errors("{ \"check\": { \"event\": \"time_scale\", \"to\": \"0\" } }")[0], "steps[0].check.to: to is a number");
        ExpectContains(Errors("{ \"check\": { \"event\": \"time_scale\", \"by\": 1 } }")[0], "steps[0].check.by: by is a string");
        ExpectContains(Errors("{ \"check\": { \"event\": \"mark\", \"label\": true } }")[0], "steps[0].check.label: label is a string");
        Expect(Parse("{ \"check\": { \"event\": \"time_scale\", \"to\": 0, \"by\": \"agentic\" } }").Steps[0].Condition is EventCondition { Filters.Count: 2 }, "to 0 by agentic is valid");
        Expect(Parse("{ \"check\": { \"event\": \"ai_launch\", \"range_nm\": { \"between\": [10, 20] }, \"type\": \"AAM2\" } }").Steps[0].Condition
            is EventCondition { Filters: var f } && f[EventFields.RangeNm] is NumberBound { Op: Comparator.Between, Low: 10, High: 20 }, "a number field compares");
        foreach (var bad in new[] { "{ \"lt\": \"5\" }", "{ \"between\": [20, 10] }", "{ \"lt\": 1, \"gt\": 0 }", "{ \"near\": 5 }", "{}" })
        {
            ExpectContains(Errors($"{{ \"check\": {{ \"event\": \"ai_launch\", \"range_m\": {bad} }} }}")[0],
                "steps[0].check.range_m: a number, or exactly one of { \"lt\": n }, { \"gt\": n } or { \"between\": [low, high] }");
        }

        ExpectContains(Errors("{ \"check\": { \"event\": \"ai_launch\", \"shooter\": { \"lt\": 1 } } }")[0], "steps[0].check.shooter: shooter is a string");
    }

    static void CommandSize()
    {
        static string Mark(string text) => "{ \"mark\": { \"label\": \"" + text + "\" } }, " + Check;
        Parse(Mark(new string('x', 2002)));
        ExpectText(Errors(Mark(new string('x', 2048)))[0], "steps[0].mark: 2094 UTF-8 bytes, the game accepts at most 2048");
        ExpectContains(Errors(Mark(new string('é', 334)))[0], "2050 UTF-8 bytes");
    }

    static void GeneratedCommandSize()
    {
        string value = new string('x', 1952);
        ExpectContains(Errors(Check, Top + $" \"ui\": [\"{new string('x', 2048)}\"],")[0], "ui: watch: 2092 UTF-8 bytes");
        ExpectContains(Errors(Check, Mirror + $$""" "config": { "g": { "S": { "BusyMs": "{{value}}" } } },""")[0],
            "config.g.S.BusyMs: dry run of config: 2049 UTF-8 bytes");
        ExpectContains(Errors(Slicing.Replace("\"on\": 2", $"\"on\": \"{value}\"") + Check, Mirror)[0],
            "steps[0].slices: dry run of config: 2049 UTF-8 bytes");
        string step = $$"""{ "config": { "guid": "g", "section": "S", "key": "BusyMs", "value": "{{value}}" } }""";
        ExpectContains(Errors(step + ", " + Check, Mirror)[0], "steps[0].config: dry run of config: 2049 UTF-8 bytes");
    }

    static void SinceNeedsAnEarlierMark()
    {
        var e = Errors("{ \"mark\": { \"label\": \"a\" } }, { \"check\": { \"event\": \"time_scale\", \"since\": \"b\" } }, { \"mark\": { \"label\": \"b\" } }");
        ExpectContains(e[0], "steps[1].check.since: no earlier mark step is labelled \"b\" (earlier marks: a)");
        ExpectContains(Errors("{ \"mark\": {} }, " + Check)[0], "steps[0].mark: needs a \"label\"");
        ExpectContains(Errors("{ \"mark\": { \"label\": \"a\" } }, { \"restart\": {} }, { \"check\": { \"event\": \"damage\", \"since\": \"a\" } }")[0],
            "steps[2].check.since: no earlier mark step is labelled \"a\" (earlier marks: none)");
    }

    static void BadRegex() =>
        ExpectContains(Errors("{ \"log\": \"(unclosed\", \"timeout\": 5 }, " + Check)[0], "steps[0].log: not a valid regex");

    static void UnknownCommandArgument()
    {
        ExpectContains(Errors("{ \"time\": { \"speed\": 0 } }, " + Check)[0], "steps[0].time: unknown field \"speed\" (valid: scale, lockstep)");
        ExpectContains(Errors("{ \"fly\": { \"mode\": \"hold\" }, \"label\": \"x\" }, " + Check)[0], "steps[0]: unknown field \"label\" (valid: fly)");
    }

    static void CatalogArgs()
    {
        ExpectText(Errors("{ \"catalog\": { \"kind\": \"hardpoints\" } }, " + Check)[0],
            "steps[0].catalog: kind=hardpoints needs type=<aircraft jsonKey> (catalog kind=aircraft lists them)");
        ExpectText(Errors("{ \"catalog\": { \"kind\": \"aircraft\", \"type\": \"Multirole1\" } }, " + Check)[0], "steps[0].catalog: type= goes with kind=hardpoints only");
        ExpectContains(Errors("{ \"catalog\": { \"kind\": \"loadouts\" } }, " + Check)[0], "steps[0].catalog: kind=loadouts is not a catalog (valid: missile, aircraft, vehicle, ship, loadout");
        Parse("{ \"catalog\": { \"kind\": \"hardpoints\", \"type\": \"Multirole1\" } }, " + Check);
    }

    /// <summary>Every "(valid: ...)" list lint can print, provoked one by one; each name must be a word in lint --list.</summary>
    static void RepeatedPoseArguments()
    {
        var errors = Errors("""
            { "fly": { "mode": "off", "mode": "off" } },
            { "spawn": { "kind": "aircraft", "type": "COIN", "name": "other", "faction": "Boscali", "speed_mps": 100, "speed_mps": 100 } },
            """ + Check);
        ExpectText(string.Join(" | ", errors), "steps[0].fly: duplicate field \"mode\" | steps[1].spawn: duplicate field \"speed_mps\"");
    }

    static void HandoffArguments() =>
        ExpectContains(ScenarioFile.List(Templates), "call-only handoff arguments: mute\n");

    static void InputAnchors()
    {
        const string Drag = """{ "input": { "drag": "Map/RangeRing", "anchor": "1,0.5", "from": "Map/RangeRing", "from_anchor": "0,0.5", "frames": 10 } }, """;
        var step = Parse(Drag + Check).Steps[0];
        Expect(step.Args.Contains("anchor=1,0.5") && step.Args.Contains("from_anchor=0,0.5"), "both anchors reach input");
        ExpectContains(Errors(Drag.Replace("0,0.5", "0,2") + Check)[0], "steps[0].input: from_anchor=0,2");
        string list = ScenarioFile.List(Templates);
        ExpectContains(list, "anchor=<x>,<y>");
        ExpectContains(list, "from_anchor=<x>,<y>");
    }

    static void ListIsComplete()
    {
        var provoked = new[]
        {
            Errors("{ \"nope\": {} }, " + Check),
            Errors("{ \"fly\": { \"altitude\": 1 } }, { \"mark\": { \"text\": \"x\" } }, { \"time\": { \"speed\": 1 } }, { \"catalog\": { \"kind\": \"nope\", \"name\": 1 } }, " + Check),
            Errors("{ \"wait\": { \"path\": \"own.x\", \"gt\": 1 }, \"timeout\": 1, \"held\": 1 }, { \"log\": \"x\", \"timeout\": 1, \"src\": \"\" }, " + Check),
            Errors("{ \"require\": { \"path\": \"own.alt_msl_m\", \"gte\": 1 }, \"timeout\": 1 }, { \"check\": { \"path\": \"own.alt_msl_m\", \"gt\": 1 }, \"timeout\": 1 }"),
            Errors("{ \"check\": { \"event\": \"nope\" } }, { \"check\": { \"event\": \"time_scale\", \"speed\": 1 } }, { \"check\": { \"log\": \"x\", \"level\": \"Error\" } }, { \"check\": {} }"),
            Errors("{ \"check\": { \"path\": \"own.alt_msl_m\", \"near\": 1, \"tolerance\": 1 } }"),
            Errors("{ \"check\": { \"path\": \"truth.ai.nope\", \"eq\": 1 } }, { \"ai\": { \"pin\": \"x\", \"points\": \"1,2,3\" } }, { \"analyze\": { \"target\": \"x\", \"station\": 1 } }"),
            Errors(Check, "\"mission\": \"nowhere\", \"mods\": \"full\", \"sound\": true,"),
            Errors("{ \"config\": { \"name\": 1 } }, { \"watch\": { \"names\": 1 } }, { \"screenshot\": { \"file\": 1 } }, { \"check\": { \"visible\": \"x\", \"text\": 1 } },"
                + " { \"check\": { \"ui_points_at\": { \"angle\": 1 } } }, { \"check\": { \"ui_on_edge\": { \"side\": 1 } } }, { \"check\": { \"ui_on_edge\": { \"edge\": \"mid\" } } }"),
            Errors(Slicing.Replace("\"settle_s\": 1", "\"settle_s\": 1, \"seconds\": 1") + "{ \"check\": { \"log_value\": { \"regex\": 1 } } }, { \"check\": { \"on_minus_off\": { \"field\": \"x\", \"value\": 1 } } }"),
        }.SelectMany(e => e).ToList();
        var listed = Regex.Split(ScenarioFile.List(Templates), "[\\s,:()\"]+").ToHashSet();
        var valid = provoked.SelectMany(e => Regex.Matches(e, @"\(valid: ([^)]*)\)|needs exactly one of (.*)$|template \(([^)]*)\)").Select(m => m.Groups.Values.Skip(1).First(g => g.Success).Value))
            .SelectMany(v => v.Split(", ")).ToHashSet();
        Expect(valid.Count >= 40, $"provoked only {valid.Count} valid names: {string.Join(" ", valid)}");
        var missing = valid.Where(v => !listed.Contains(v)).ToList();
        Expect(missing.Count == 0, "lint accepts but --list omits: " + string.Join(", ", missing));
    }

    static void MapKeyPaths()
    {
        string airborne = File.ReadAllText(Path.Combine(Templates, "airborne.mission.json"));
        string OnMap(string path) => airborne.Replace("\"Path\": \"\"", $"\"Path\": \"{path}\"");
        Expect(OnMap("Terrain_inland") != airborne, "the template's MapKey has an empty Path to replace");
        ExpectText(string.Join(" | ", MissionLint.Errors(OnMap("Terrain_inland"))),
            "MapKey.Path \"Terrain_inland\" names no map the game loads, so it would stay in the menu; leave it \"\" for Heartland or use "
            + "\"Heartland\", \"Terrain1\" for Heartland; \"Ignus Archipelago\", \"Terrain_naval\", \"Ignus\" for Ignus Archipelago; \"Inland\", \"Terrain_inland1\" for Inverno");
        foreach (string path in new[] { "", "Heartland", "Terrain1", "Ignus Archipelago", "Terrain_naval", "Ignus", "Inland", "Terrain_inland1", "terrain_INLAND1" })
        {
            Expect(MissionLint.Errors(OnMap(path)).Count == 0, $"MapKey.Path \"{path}\": " + string.Join("; ", MissionLint.Errors(OnMap(path))));
        }
    }

    /// <summary>Fixtures/bad.mission.json breaks all five rules at once.</summary>
    static void MissionRules()
    {
        ExpectText(string.Join(" | ", MissionLint.Errors(File.ReadAllText(Fixture("bad.mission.json")))),
            "JsonVersion is 5, not 6; open and save the mission in this game's editor"
            + " | no \"Mission Start\" objective, which the game starts every other objective from"
            + " | 2 aircraft have \"playerControlled\": true; a single-player run needs exactly one"
            + " | objective \"Start\" has no faction but ends the game (outcome \"win\"); give it a faction"
            + " | objective \"Briefing\" is a DialogueBox, which freezes time until someone clicks");
        ExpectContains(Errors(Check, "\"mission\": \"bad.mission.json\", \"mods\": \"clean\",", FixturesDir)[0], "mission bad.mission.json: JsonVersion is 5");
        Expect(!MissionLint.Errors(File.ReadAllText(Fixture("bad.mission.json")), steamHost: true).Any(e => e.Contains("playerControlled")),
            "a Steam host may carry a slot for each player joining from another PC");
    }
}
