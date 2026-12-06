using System.Text.Json.Nodes;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

internal static class StagedStateTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("staging overrides only the player type, resets incompatible loadout and selects built-in paint", Aircraft),
        ("staging pitch hold accepts a flight angle and refuses simultaneous altitude", Pitch),
        ("staging damage requires a part and a finite damage fraction", Damage),
        ("staging pose refuses invalid heading and pitch", Pose),
        ("saved staging spawns retain their heading and positive climb angle", SavedPose),
        ("a scenario's wind sets the staged mission's wind speed and the heading it blows toward, and nothing else", Wind),
        ("lint refuses a wind out of range, with an unknown field, or on a mission the run does not stage", WindLint),
    };

    static void Aircraft()
    {
        string json = File.ReadAllText(Fixture("staged.mission.json"));
        var original = JsonNode.Parse(json)!;
        var result = JsonNode.Parse(SavedMission.WithAircraft(json, "Fighter1", 2))!;
        var player = result["aircraft"]!.AsArray().Single(a => (bool?)a!["playerControlled"] == true)!;
        Expect((string?)player["type"] == "Fighter1" && (int?)player["livery"] == 2
            && (string?)player["liveryType"] == "Builtin" && (string?)player["liveryName"] == ""
            && player["savedLoadout"]!["Selected"]!.AsArray().Count == 0, "override fields and default loadout");
        var before = original["aircraft"]!.AsArray().Single(a => (bool?)a!["playerControlled"] == true)!;
        foreach (string key in new[] { "type", "livery", "liveryType", "liveryName", "savedLoadout" }) before[key] = player[key]?.DeepClone();
        Expect(JsonNode.DeepEquals(original, result) && SavedMission.WithAircraft(json, null, null) == json, "every other field and absent override stay unchanged");
    }

    static void Pitch()
    {
        string[] args = { "mode", "pitch_deg", "hdg_deg", "throttle" };
        Expect(FlightRules.ArgsError("hold", args) is null, "flight angle is an alternative hold");
        Expect(FlightRules.ArgsError("hold", args.Append("alt_msl_m")) is not null, "altitude and flight angle conflict");
    }

    static void Damage()
    {
        var args = new Dictionary<string, string> { ["damage"] = "all", ["amount"] = "0.75" };
        Expect(ActRules.ArgsError(args) is null, "thermal damage fraction is valid");
        foreach (string value in new[] { "-0.1", "1.01", "NaN", "Infinity" })
        {
            args["amount"] = value;
            Expect(ActRules.ArgsError(args) is not null, "invalid damage fraction " + value);
        }
        args["amount"] = "0.5";
        args.Remove("damage");
        Expect(ActRules.ArgsError(args) is not null, "amount alone cannot mutate an arbitrary part");
    }

    static void Pose()
    {
        foreach (var pair in new[] { ("pitch_deg", "90"), ("pitch_deg", "NaN"), ("hdg_deg", "Infinity") })
            Expect(ActRules.PoseError(new Dictionary<string, string> { [pair.Item1] = pair.Item2 }) is not null, "invalid pose " + pair);
    }

    static void SavedPose()
    {
        var scenario = ScenarioFile.Parse("""
            { "mission": "airborne", "aircraft": "Fighter1", "livery": 2, "steps": [
              { "spawn": { "kind": "aircraft", "type": "Fighter1", "name": "Climber", "faction": "Primeva", "speed_mps": 200, "hdg_deg": 180, "pitch_deg": 30 } },
              { "check": { "path": "own.alive", "eq": true } } ] }
            """, Templates, "staged", Templates);
        var root = JsonNode.Parse(SavedMission.WithSpawns(File.ReadAllText(scenario.MissionFile), scenario.Steps).Json)!;
        var q = root["aircraft"]!.AsArray().Single(a => (string?)a!["UniqueName"] == "Climber")!["rotation"]!;
        Expect(scenario.Aircraft == "Fighter1" && scenario.Livery == 2 && Math.Abs((double)q["x"]!) < 1e-6
            && Math.Abs((double)q["y"]! - 0.965925826) < 1e-6 && Math.Abs((double)q["z"]! - 0.258819045) < 1e-6
            && Math.Abs((double)q["w"]!) < 1e-6, "header values and quaternion for heading 180, pitch 30");
    }

    static void Wind()
    {
        var scenario = ScenarioFileTests.Parse(ScenarioFileTests.Check, ScenarioFileTests.Top + " \"wind\": { \"speed_mps\": 12.5, \"from_deg\": 270 },");
        Expect(scenario.Wind == new MissionWind(12.5, 270), "header wind parsed");
        string json = File.ReadAllText(scenario.MissionFile);
        var original = JsonNode.Parse(json)!;
        var result = JsonNode.Parse(SavedMission.WithWind(json, scenario.Wind))!;
        Expect((double?)result["environment"]!["windSpeed"] == 12.5 && (double?)result["environment"]!["windHeading"] == 90, "wind from 270 blows toward 90");
        Expect((double?)JsonNode.Parse(SavedMission.WithWind(json, new MissionWind(5, 90)))!["environment"]!["windHeading"] == 270, "wind from 90 blows toward 270, wrapped below 360");
        original["environment"]!["windSpeed"] = 12.5;
        original["environment"]!["windHeading"] = 90.0;
        Expect(JsonNode.DeepEquals(original, result) && SavedMission.WithWind(json, null) == json, "every other field and absent wind stay unchanged");
    }

    static void WindLint()
    {
        string Error(string wind, string top = ScenarioFileTests.Top) => string.Join(" | ", ScenarioFileTests.Errors(ScenarioFileTests.Check, top + $" \"wind\": {wind},"));
        ExpectContains(Error("{ \"speed_mps\": -1, \"from_deg\": 0 }"), "wind: { \"speed_mps\": metres per second, 0 or more");
        ExpectContains(Error("{ \"speed_mps\": 5, \"from_deg\": 360 }"), "the compass bearing the wind blows from, 0 to under 360");
        ExpectContains(Error("{ \"speed_mps\": 5 }"), "the compass bearing the wind blows from");
        ExpectContains(Error("{ \"speed_mps\": 1e400, \"from_deg\": 0 }"), "wind: { \"speed_mps\": metres per second, 0 or more");
        ExpectContains(string.Join(" | ", ScenarioFileTests.Errors(ScenarioFileTests.Check, "\"mission\": \"not_json.mission.json\", \"mods\": \"clean\", \"wind\": { \"speed_mps\": 5, \"from_deg\": 0 },", Fixture(""))), "mission not_json.mission.json: not valid JSON");
        ExpectContains(Error("{ \"speed_mps\": 5, \"from_deg\": 0, \"gust_mps\": 2 }"), "wind: unknown field \"gust_mps\" (valid: speed_mps, from_deg)");
        ExpectContains(Error("{ \"speed_mps\": 5, \"from_deg\": 0 }", "\"mission\": \"builtin:Escalation\", \"observe\": true, \"mods\": \"clean\","), "wind: sets the wind in the mission file the run stages");
    }
}
