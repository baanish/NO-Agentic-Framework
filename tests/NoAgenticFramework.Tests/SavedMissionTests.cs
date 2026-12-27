using System.Text.Json.Nodes;
using NoAgenticFramework.Runner;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>--save-mission: the title rules, and the scenario's unit spawns turned into mission units, timed by the mission's own objectives.</summary>
internal static class SavedMissionTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("service and respawn stay out of saved missions", Respawn),
        ("a save title is refused for path characters, a trimmed dot or space, a device name and the _agentic prefix", TitleRules),
        ("from a runway start, an aircraft spawn is placed at start and a vehicle after a hold spawns from a timed objective; a missile is left out", RunwaySpawns),
        ("from a hangar start facing 069, a ship spawn sits on the sea along the player's heading", HeadingFrame),
        ("a saved mission leaves out a ship that needs terrain to find the sea", NearestSea),
        ("a saved mission names the aircraft settings it cannot carry", AircraftSettings),
        ("from an airborne start a vehicle spawn is left out, and with nothing carried the mission comes back as given", AirborneVehicle),
    };

    static void Respawn()
    {
        var carried = Carry("hangar_start", """
            { "act": { "service": true } },
            { "respawn": { "airbase": "Sandrift Airbase", "aircraft": "Multirole1" } },
            """);
        ExpectText(string.Join(", ", carried.LeftOut), "act, respawn");
    }

    static void TitleRules()
    {
        Expect(SavedMission.TitleError("Eyeball check 2") is null, "a plain title is taken");
        ExpectContains(SavedMission.TitleError(" ") ?? "", "needs a title");
        foreach (var title in new[] { "a/b", "a\\b", "a:b", "a?b" })
        {
            ExpectContains(SavedMission.TitleError(title) ?? "", "a title can't hold");
        }

        foreach (var title in new[] { ".hidden", "trailing.", " leading" })
        {
            ExpectContains(SavedMission.TitleError(title) ?? "", "start or end with a dot or a space");
        }

        ExpectContains(SavedMission.TitleError("con") ?? "", "Windows keeps for a device");
        foreach (var title in new[] { "_agentic airborne", "_AGENTIC x" })
        {
            ExpectContains(SavedMission.TitleError(title) ?? "", "framework's temporary mission folders");
        }
    }

    static SpawnsCarried Carry(string mission, string steps)
    {
        var scenario = ScenarioFile.Parse($"{{ \"mission\": \"{mission}\", \"steps\": [ {steps} {{ \"check\": {{ \"path\": \"own.alive\", \"eq\": true }} }} ] }}", Templates, "t", Templates);
        return SavedMission.WithSpawns(File.ReadAllText(scenario.MissionFile), scenario.Steps);
    }

    static JsonObject Unit(JsonNode root, string list, string name) =>
        root[list]!.AsArray().OfType<JsonObject>().Single(u => (string?)u["UniqueName"] == name);

    static void AircraftSettings()
    {
        var carried = Carry("airborne", """
            { "spawn": { "kind": "aircraft", "type": "Fighter1", "faction": "Boscali", "speed_mps": 200, "name": "B1", "hold_fire": true, "livery": "Grey" } },
            """);
        ExpectText(string.Join(", ", carried.Units), "B1 at start");
        ExpectText(string.Join(", ", carried.LeftOut), "B1 hold_fire=true (the pilot can fire), B1 livery=Grey (uses the default livery)");
    }

    static void RunwaySpawns()
    {
        // runway_start: the player at rest at x 27877, y 139.35, z -19300, facing north (+z); left is west (-x).
        var carried = Carry("runway_start", """
            { "spawn": { "kind": "aircraft", "type": "Fighter1", "faction": "Boscali", "back_m": -5000, "speed_mps": 200, "name": "B1" } },
            { "fly": { "mode": "taxi" } },
            { "wait": { "path": "own.alive", "eq": true }, "timeout": 30, "hold": 2 },
            { "spawn": { "kind": "vehicle", "type": "Truck2-T", "faction": "Boscali", "back_m": -1000, "left_m": 50, "name": "V1" } },
            { "spawn": { "kind": "missile", "type": "AAM2", "faction": "Boscali", "back_m": 3000, "speed_mps": 450, "name": "m1" } },
            """);
        ExpectText(string.Join(", ", carried.Units), "B1 at start, V1 at 2 s");
        ExpectText(string.Join(", ", carried.LeftOut), "fly, missile spawn");
        var root = JsonNode.Parse(carried.Json)!;
        var b1 = Unit(root, "aircraft", "B1");
        ExpectText($"{b1["globalPosition"]!.ToJsonString()} {b1["startingSpeed"]} {b1["faction"]} {b1["type"]}", """{"x":27877,"y":139.35,"z":-14300} 200 Boscali Fighter1""");
        ExpectText(Unit(root, "vehicles", "V1")["globalPosition"]!.ToJsonString(), """{"x":27827,"y":139.35,"z":-18300}""");

        var wait = root["objectives"]!.AsArray().OfType<JsonObject>().Single(o => (string?)o["Type"] == "WaitSeconds");
        ExpectText($"{wait["seconds"]} {wait["Outcomes"]!.ToJsonString()}", """2 ["Agentic spawn at 2 s"]""");
        var spawn = root["outcomes"]!.AsArray().OfType<JsonObject>().Single(o => (string?)o["Type"] == "SpawnUnit");
        ExpectText(spawn["UnitsToSpawn"]!.ToJsonString(), """["V1"]""");
        var start = root["outcomes"]!.AsArray().OfType<JsonObject>().Single(o => (string?)o["Type"] == "StartObjective");
        ExpectText(start["objectivesToStart"]!.ToJsonString(), $"[\"{wait["UniqueName"]}\"]");
        var missionStart = root["objectives"]!.AsArray().OfType<JsonObject>().Single(o => (string?)o["UniqueName"] == "Mission Start");
        ExpectText(missionStart["Outcomes"]!.ToJsonString(), $"[\"{start["UniqueName"]}\"]");
        Expect(MissionLint.Errors(carried.Json).Count == 0, "the saved mission passes the mission rules: " + string.Join("; ", MissionLint.Errors(carried.Json)));
    }

    static void NearestSea()
    {
        var carried = Carry("runway_start", """{ "spawn": { "kind": "ship", "type": "Corvette1", "nearest_sea": true, "name": "S1" } },""");
        Expect(carried.Units.Count == 0, "no ship carried");
        ExpectContains(carried.LeftOut.Single(), "ship S1 (nearest_sea needs the game's terrain)");
    }

    static void HeadingFrame()
    {
        // hangar_start: the player at x 27567.18, z -19406.35, facing 069; 1,000 m ahead is 1000 sin 69 east and 1000 cos 69 north.
        var carried = Carry("hangar_start", """{ "spawn": { "kind": "ship", "type": "Corvette1", "back_m": -1000, "name": "S1" } },""");
        var s1 = Unit(JsonNode.Parse(carried.Json)!, "ships", "S1");
        var at = s1["globalPosition"]!;
        Expect(Math.Abs((double)at["x"]! - (27567.18 + 1000 * Math.Sin(69 * Math.PI / 180))) < 1 && Math.Abs((double)at["z"]! - (-19406.35 + 1000 * Math.Cos(69 * Math.PI / 180))) < 1,
            $"S1 1,000 m ahead along 069, got {at.ToJsonString()}");
        ExpectText($"{at["y"]} [{s1["faction"]}] {s1["holdPosition"]}", "0 [] true");
        Expect(Math.Abs(Math.Atan2((double)s1["rotation"]!["y"]!, (double)s1["rotation"]!["w"]!) * 2 * 180 / Math.PI - 69) < 1, $"S1 faces 069, got {s1["rotation"]!.ToJsonString()}");
    }

    static void AirborneVehicle()
    {
        var carried = Carry("airborne", """{ "spawn": { "kind": "vehicle", "type": "Truck2-T", "faction": "Boscali", "back_m": -8000, "name": "V1" } },""");
        Expect(carried.Units.Count == 0, "no unit carried");
        ExpectContains(string.Join(", ", carried.LeftOut), "vehicle V1 (the player starts airborne");
        ExpectText(carried.Json, File.ReadAllText(Path.Combine(Templates, "airborne.mission.json")));
    }
}
