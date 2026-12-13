using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>What <see cref="SavedMission.WithSpawns"/> made: the mission's JSON, each unit it added with when it spawns, and the steps it left out.</summary>
public sealed record SpawnsCarried(string Json, IReadOnlyList<string> Units, IReadOnlyList<string> LeftOut);

/// <summary>
/// <c>--save-mission &lt;title&gt;</c>: the scenario's mission as a mission the player keeps, under a title the game would save
/// unchanged, with the scenario's aircraft, vehicle and ship spawns as mission units. A unit an outcome spawns is held back at
/// mission start (MissionObjectivesFactory.GetUnspawnedUnits), so a spawn the steps run later comes from a hidden WaitSeconds
/// objective, started with Mission Start, whose SpawnUnit outcome spawns it, the pattern the game's own missions use.
/// </summary>
/// <summary>A scenario's <c>"wind"</c>: its speed in metres per second and the compass bearing in degrees it blows from, as a weather report gives it.</summary>
public sealed record MissionWind(double SpeedMps, double FromDeg);

public static class SavedMission
{
    /// <summary>
    /// The mission with its environment's <c>windSpeed</c> and <c>windHeading</c> set from <paramref name="wind"/>. The game turns
    /// its WindZone to <c>windHeading</c> and blows the wind along the zone's forward (LevelInfo.UpdateWindHeading and
    /// UpdateWindVelocity), so <c>windHeading</c> is the bearing the wind blows toward, 180 degrees from the one it comes from.
    /// </summary>
    public static string WithWind(string json, MissionWind? wind)
    {
        if (wind is null) return json;
        var root = JsonNode.Parse(json)!.AsObject();
        if (root["environment"] is not JsonObject environment) throw new HarnessException("wind needs the mission's environment object");
        environment["windSpeed"] = wind.SpeedMps;
        environment["windHeading"] = (wind.FromDeg + 180) % 360;
        return root.ToJsonString();
    }

    public static string WithAircraft(string json, string? aircraft, int? livery)
    {
        if (aircraft is null) return json;
        var root = JsonNode.Parse(json)!.AsObject();
        var players = List(root, "aircraft").Where(a => (bool?)a["playerControlled"] == true).ToList();
        if (players.Count != 1) throw new HarnessException("aircraft override needs exactly one playerControlled aircraft in the mission");
        players[0]["type"] = aircraft;
        // A different aircraft has different hardpoints and paint keys, so use its own defaults.
        players[0]["savedLoadout"] = new JsonObject { ["Selected"] = new JsonArray() };
        players[0]["livery"] = livery ?? 0;
        players[0]["liveryType"] = "Builtin";
        players[0]["liveryName"] = "";
        return root.ToJsonString();
    }

    /// <summary>The prefix of the framework's own temporary mission folders (<see cref="Game.MissionFolder"/>), which a run's restore removes.</summary>
    const string TemporaryPrefix = "_agentic";

    static readonly string[] Reserved =
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$", "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// Command steps that act on the game and that a mission can't hold, named in the left-out list. The others only observe
    /// (mark, watch, screenshot, catalog, analyze, perf, camera).
    /// </summary>
    static readonly string[] Commands = { CommandNames.Fly, CommandNames.Act, CommandNames.Ai, CommandNames.Config, CommandNames.Time, CommandNames.Restart, CommandNames.Respawn, CommandNames.Hangar, CommandNames.Input, CommandNames.Track, StepKinds.Slices };

    /// <summary>The characters Windows refuses in a file name. The game is a Windows program, under Proton too, so these hold whatever OS the runner is on.</summary>
    static readonly char[] WindowsInvalidNameChars = "\"<>|:*?\\/".Concat(Enumerable.Range(0, 32).Select(c => (char)c)).ToArray();

    /// <summary>
    /// Why <paramref name="title"/> can't name a saved mission's folder, or null. The rules are the game's own for a save name
    /// (FileUtils.CheckOsSafeName, which would rename it: no file-name or path character, no leading or trailing dot or space,
    /// no Windows device name), plus the framework's temporary prefix.
    /// </summary>
    public static string? TitleError(string title)
    {
        char[] invalid = WindowsInvalidNameChars;
        return title.Trim().Length == 0 ? "--save-mission needs a title"
            : title.IndexOfAny(invalid) is >= 0 and var at ? $"--save-mission \"{title}\": a title can't hold {(char.IsControl(title[at]) ? "a control character" : $"'{title[at]}'")}, since it names a folder"
            : title[0] is '.' or ' ' || title[^1] is '.' or ' ' ? $"--save-mission \"{title}\": a title can't start or end with a dot or a space, which the game trims from a mission's name"
            : Reserved.Contains(title, StringComparer.OrdinalIgnoreCase) ? $"--save-mission \"{title}\": {title} is a name Windows keeps for a device"
            : title.StartsWith(TemporaryPrefix, StringComparison.OrdinalIgnoreCase) ? $"--save-mission \"{title}\": a title starting with {TemporaryPrefix} names the framework's temporary mission folders, which a run removes; pick another"
            : null;
    }

    /// <summary>
    /// <paramref name="missionJson"/> with each aircraft, vehicle and ship spawn step as a mission unit of the same type, faction
    /// and name (a nameless one gets its type and a number), placed at the step's offsets from the player's start pose, level,
    /// facing its heading, an aircraft at its <c>speed_mps</c> with the default loadout, a vehicle or ship holding position.
    /// A ship sits at sea level. A vehicle needs the ground's height, which only the game knows: it sits at the player's start
    /// height when the player starts at rest (on the ground), and is left out from an airborne start.
    /// <para>
    /// A spawn is timed at the earliest its step could run, in sim seconds from the first step: each step's <c>hold</c>,
    /// <c>for</c> or slices time counts, every wait, check and require is taken as met at once (their timeouts are upper bounds),
    /// and a restart starts the count again. A spawn at 0 s is placed at mission start.
    /// </para>
    /// With no unit spawn to carry, the JSON comes back as given.
    /// </summary>
    public static SpawnsCarried WithSpawns(string missionJson, IReadOnlyList<Step> steps)
    {
        var root = JsonNode.Parse(missionJson)!.AsObject();
        var player = List(root, "aircraft").Where(a => a["playerControlled"]?.GetValue<bool>() == true)
            .OrderByDescending(a => (int?)a["playerControlledPriority"] ?? 0).FirstOrDefault();
        var units = new List<string>();
        var leftOut = new List<string>();
        var taken = new[] { "aircraft", "vehicles", "ships", "buildings", "scenery", "containers", "missiles", "pilots" }
            .SelectMany(key => List(root, key)).Select(u => (string?)u["UniqueName"]).OfType<string>().ToHashSet();
        var timed = new SortedDictionary<double, List<string>>();
        double t = 0;
        foreach (var step in steps)
        {
            if (step.Kind == CommandNames.Spawn)
            {
                var args = step.Args.Select(a => a.Split('=', 2)).ToDictionary(a => a[0], a => a[1]);
                string kind = args.GetValueOrDefault(CommandArgs.Kind, ""), type = args.GetValueOrDefault(CommandArgs.Type, "");
                string name = args.GetValueOrDefault(CommandArgs.Name) ?? Enumerable.Range(1, 1000).Select(n => $"{type}_{n}").First(n => !taken.Contains(n));
                if (kind == CommandArgs.KindMissile)
                {
                    leftOut.Add("missile spawn");
                }
                else if (args.GetValueOrDefault(CommandArgs.NearestSea) == "true")
                {
                    leftOut.Add($"ship {name} (nearest_sea needs the game's terrain)");
                }
                else if (taken.Contains(name))
                {
                    leftOut.Add($"{name} spawned again after a restart");
                }
                else if (player is null || (kind == CommandArgs.KindVehicle && (double?)player["startingSpeed"] != 0))
                {
                    leftOut.Add(player is null ? $"{name} (no player aircraft to place it from)" : $"vehicle {name} (the player starts airborne, and only the game knows the ground's height under it)");
                }
                else
                {
                    var unit = Unit(kind, type, args.GetValueOrDefault(CommandArgs.Faction, ""), name, player, Number(args, CommandArgs.BackM), Number(args, CommandArgs.LeftM),
                        Number(args, CommandArgs.DownM), Number(args, CommandArgs.SpeedMps));
                    if (args.ContainsKey(CommandArgs.HdgDeg) || args.ContainsKey(CommandArgs.PitchDeg))
                    {
                        var rotation = unit["rotation"]!;
                        double yaw = args.ContainsKey(CommandArgs.HdgDeg) ? Number(args, CommandArgs.HdgDeg) * Math.PI / 180
                            : 2 * Math.Atan2((double)rotation["y"]!, (double)rotation["w"]!);
                        double pitch = -Number(args, CommandArgs.PitchDeg) * Math.PI / 180;
                        unit["rotation"] = new JsonObject { ["x"] = Math.Cos(yaw / 2) * Math.Sin(pitch / 2), ["y"] = Math.Sin(yaw / 2) * Math.Cos(pitch / 2),
                            ["z"] = -Math.Sin(yaw / 2) * Math.Sin(pitch / 2), ["w"] = Math.Cos(yaw / 2) * Math.Cos(pitch / 2) };
                    }
                    Items(root, kind == CommandArgs.KindAircraft ? "aircraft" : kind == CommandArgs.KindVehicle ? "vehicles" : "ships").Add(unit);
                    taken.Add(name);
                    units.Add(t > 0 ? $"{name} at {Format.Number(t)} s" : $"{name} at start");
                    if (t > 0)
                    {
                        (timed.TryGetValue(t, out var at) ? at : timed[t] = new List<string>()).Add(name);
                    }
                }
            }
            else if (Commands.Contains(step.Kind))
            {
                leftOut.Add(step.Kind);
            }

            t = step.Kind == CommandNames.Restart ? 0 : t + step.HoldS;
        }

        if (units.Count == 0)
        {
            return new SpawnsCarried(missionJson, units, Counted(leftOut));
        }

        if (timed.Count > 0)
        {
            var objectives = Items(root, "objectives");
            var outcomes = Items(root, "outcomes");
            var objectiveNames = objectives.OfType<JsonObject>().Select(o => (string?)o["UniqueName"]).OfType<string>().ToHashSet();
            var outcomeNames = outcomes.OfType<JsonObject>().Select(o => (string?)o["UniqueName"]).OfType<string>().ToHashSet();
            var waits = new List<string>();
            foreach (var (seconds, names) in timed)
            {
                string wait = Unique($"Agentic wait {Format.Number(seconds)} s", objectiveNames), spawn = Unique($"Agentic spawn at {Format.Number(seconds)} s", outcomeNames);
                objectives.Add(new JsonObject
                {
                    ["Type"] = "WaitSeconds", ["UniqueName"] = wait, ["Faction"] = "", ["DisplayName"] = wait, ["Hidden"] = true,
                    ["Outcomes"] = new JsonArray(spawn), ["seconds"] = seconds,
                });
                outcomes.Add(new JsonObject { ["Type"] = "SpawnUnit", ["UniqueName"] = spawn, ["UnitsToSpawn"] = new JsonArray(names.Select(n => (JsonNode?)n).ToArray()) });
                waits.Add(wait);
            }

            string start = Unique("Agentic start spawn timers", outcomeNames);
            outcomes.Add(new JsonObject { ["Type"] = "StartObjective", ["UniqueName"] = start, ["objectivesToStart"] = new JsonArray(waits.Select(w => (JsonNode?)w).ToArray()) });
            var missionStart = objectives.OfType<JsonObject>().First(o => (string?)o["UniqueName"] == "Mission Start");
            (missionStart["Outcomes"] as JsonArray ?? (JsonArray)(missionStart["Outcomes"] = new JsonArray())).Add(start);
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            root.WriteTo(writer);
        }

        return new SpawnsCarried(Encoding.UTF8.GetString(stream.ToArray()), units, Counted(leftOut));
    }

    /// <summary>A unit as the plugin's spawn places it (Act.Spawn), from the player's start pose instead of its pose at the step.</summary>
    static JsonObject Unit(string kind, string type, string faction, string name, JsonObject player, double back, double left, double down, double speed)
    {
        var p = player["globalPosition"]!;
        var q = player["rotation"]!;
        double qx = (double)q["x"]!, qy = (double)q["y"]!, qz = (double)q["z"]!, qw = (double)q["w"]!;

        // The player's nose, rotation * forward, levelled; right is Cross(up, forward), as in Act.Spawn.
        double fx = 2 * (qx * qz + qw * qy), fz = 1 - 2 * (qx * qx + qy * qy), length = Math.Sqrt(fx * fx + fz * fz);
        (fx, fz) = length > 1e-6 ? (fx / length, fz / length) : (0, 1);
        double x = (double)p["x"]! - fx * back - fz * left, z = (double)p["z"]! - fz * back + fx * left;
        double y = kind == CommandArgs.KindShip ? 0 : (double)p["y"]! - (kind == CommandArgs.KindAircraft ? down : 0);
        double yaw = Math.Atan2(fx, fz);
        var unit = new JsonObject
        {
            ["type"] = type, ["faction"] = faction, ["UniqueName"] = name,
            ["globalPosition"] = new JsonObject { ["x"] = Math.Round(x, 2), ["y"] = Math.Round(y, 2), ["z"] = Math.Round(z, 2) },
            ["rotation"] = new JsonObject { ["x"] = 0.0, ["y"] = Math.Round(Math.Sin(yaw / 2), 6), ["z"] = 0.0, ["w"] = Math.Round(Math.Cos(yaw / 2), 6) },
            ["CaptureStrength"] = new JsonObject { ["IsOverride"] = false, ["Value"] = 0.0 },
            ["CaptureDefense"] = new JsonObject { ["IsOverride"] = false, ["Value"] = 0.0 },
        };

        // SavedAircraft's, SavedVehicle's and SavedShip's own defaults, which the plugin's spawn keeps; an empty Selected list loads the default loadout.
        (string, JsonNode?)[] fields = kind == CommandArgs.KindAircraft
            ?
            [
                ("playerControlled", false), ("playerControlledPriority", 0), ("savedLoadout", new JsonObject { ["Selected"] = new JsonArray() }), ("livery", 0),
                ("liveryType", "Builtin"), ("liveryName", ""), ("fuel", 1.0), ("skill", 1.0), ("bravery", 0.5), ("startingSpeed", speed),
            ]
            : [("holdPosition", true), ("skill", 0.7), ("waypoints", new JsonArray())];
        foreach (var (key, value) in fields)
        {
            unit[key] = value;
        }

        return unit;
    }

    static double Number(Dictionary<string, string> args, string key) =>
        args.TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;

    static IEnumerable<JsonObject> List(JsonObject root, string key) => (root[key] as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>();

    static JsonArray Items(JsonObject root, string key) => root[key] as JsonArray ?? (JsonArray)(root[key] = new JsonArray());

    static string Unique(string name, HashSet<string> taken)
    {
        string unique = Enumerable.Range(1, 1000).Select(n => n == 1 ? name : $"{name} ({n})").First(n => !taken.Contains(n));
        taken.Add(unique);
        return unique;
    }

    /// <summary>Each left-out entry once, with its count after it when it repeats.</summary>
    static List<string> Counted(List<string> leftOut) =>
        leftOut.GroupBy(l => l).Select(g => g.Count() > 1 ? $"{g.Key} x{g.Count()}" : g.Key).ToList();
}
