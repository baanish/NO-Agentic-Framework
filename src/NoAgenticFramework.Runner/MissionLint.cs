using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// The five mission rules of decision 4, and a MapKey the game can load, checked before launch so a mission that can't run
/// unattended costs no boot.
/// Objective and outcome <c>Type</c> may be the enum name or its number, as the game's Newtonsoft reader accepts both.
/// </summary>
public static class MissionLint
{
    const int JsonVersion = 6;
    const int DialogueBox = 7, EndGame = 8;
    enum MountType { Empty, Weapon, Cargo }

    /// <summary>
    /// Each map the game loads, by the name it shows, with the MapKey paths that load it, from its MapDetails assets (JsonKey.Path
    /// first, then AlternativeJsonKey). MapLoader.TryResolveKey loads Heartland for an empty Path and otherwise the map one of
    /// whose paths matches, ignoring case and Type (MapDetails.Matches); with none it logs "Failed to find map for key" and the
    /// game stays in the menu. A folder or scene name, such as Terrain_inland, is not a path.
    /// </summary>
    static readonly (string Map, string[] Paths)[] Maps =
    {
        ("Heartland", new[] { "Heartland", "Terrain1" }),
        ("Ignus Archipelago", new[] { "Ignus Archipelago", "Terrain_naval", "Ignus" }),
        ("Inverno", new[] { "Inland", "Terrain_inland1" }),
    };

    /// <summary>What <c>lint</c> prints about a scenario that may still run as written.</summary>
    public static IEnumerable<string> Warnings(Scenario scenario) => new[] { ShipWarning(scenario) }.OfType<string>()
        .Concat(scenario.Steps.SelectMany((step, index) => step.Kind != CommandNames.Act ? [] : step.Args
            .Where(a => a.StartsWith(CommandArgs.Hold + "=", StringComparison.Ordinal)).Select(a => a[(CommandArgs.Hold.Length + 1)..])
            .Where(action => !ActRules.GameActions.Contains(action))
            .Select(action => $"steps[{index}].act: \"{action}\" is not one of the game's own actions (closest: "
                + $"{string.Join(", ", ObservationRules.ClosestNames(action, ActRules.GameActions))}). Fix it if it is a typo. "
                + "If it is a mod's action, the game checks the name when the step runs")));

    public static string? ShipWarning(Scenario scenario)
    {
        if (scenario.BuiltIn || scenario.Joined || scenario.Peers.Count > 0) return null;
        int index = scenario.Steps.TakeWhile(s => s.Kind is "require" or "check" or "mark" or "record" && s.DeadlineS == 0 && s.HoldS == 0).Count();
        if (scenario.Steps.ElementAtOrDefault(index) is not { Kind: "spawn" } step
            || !step.Args.Contains("kind=ship") || step.Args.Contains("nearest_sea=true")
            || step.Args.Any(a => a.Split('=', 2) is ["back_m" or "left_m", not ("0" or "-0")]))
            return null;

        using var mission = JsonDocument.Parse(File.ReadAllText(scenario.MissionFile));
        var players = List(mission.RootElement, "aircraft").Where(a => a.TryGetProperty("playerControlled", out var p) && p.ValueKind == JsonValueKind.True).ToList();
        return players.Count == 1 && players[0].TryGetProperty("startingSpeed", out var speed) && speed.ValueKind == JsonValueKind.Number && speed.GetDouble() == 0
            ? $"steps[{index}].spawn: the ship starts under a stationary aircraft. If it is parked on land, set nearest_sea=true or move the ship with back_m and left_m"
            : null;
    }

    /// <summary>
    /// The rules' errors; in a group of <paramref name="peers"/>, rule 3 asks for a playerControlled slot per peer but those
    /// in <paramref name="airbaseJoins"/>. A single-peer run that hosts over Steam (<paramref name="steamHost"/>) may carry
    /// more slots. An observer's mission (<paramref name="observe"/>) must carry none: the game seats the first player in a
    /// playerControlled aircraft, so an observer given one is never on the faction screen the hangar steps start from. An
    /// observer that joins a host (<paramref name="joined"/>) is not that first player, so its slots are not counted.
    /// </summary>
    public static List<string> Errors(string json, int peers = 0, IReadOnlyList<(string Peer, string SpawnAt)>? airbaseJoins = null, bool steamHost = false, bool observe = false, bool joined = false)
    {
        var root = JsonDocument.Parse(json).RootElement;
        var errors = new List<string>();
        errors.AddRange(LoadoutErrors(json));
        if (!root.TryGetProperty("JsonVersion", out var version) || version.ValueKind != JsonValueKind.Number || version.GetDouble() != JsonVersion)
        {
            errors.Add($"JsonVersion is {(version.ValueKind == JsonValueKind.Undefined ? "missing" : version.ToString())}, not {JsonVersion}; open and save the mission in this game's editor");
        }

        string path = root.TryGetProperty("MapKey", out var mapKey) && mapKey.ValueKind == JsonValueKind.Object ? Text(mapKey, "Path") : "";
        if (path.Length > 0 && !Maps.Any(m => m.Paths.Contains(path, StringComparer.OrdinalIgnoreCase)))
        {
            errors.Add($"MapKey.Path \"{path}\" names no map the game loads, so it would stay in the menu; leave it \"\" for Heartland or use "
                + string.Join("; ", Maps.Select(m => $"{string.Join(", ", m.Paths.Select(p => $"\"{p}\""))} for {m.Map}")));
        }

        var objectives = List(root, "objectives");
        if (!objectives.Any(o => Text(o, "UniqueName") == "Mission Start"))
        {
            errors.Add("no \"Mission Start\" objective, which the game starts every other objective from");
        }

        int players = List(root, "aircraft").Count(a => a.TryGetProperty("playerControlled", out var p) && p.ValueKind == JsonValueKind.True);
        int slotted = peers - (airbaseJoins?.Count ?? 0);
        if (!(observe && joined) && (observe ? players > 0 : peers > 0 ? players < slotted : steamHost ? players < 1 : players != 1))
        {
            errors.Add($"{players} aircraft have \"playerControlled\": true; " + (observe
                ? "an observer's mission has none, since the game seats the first player in one (a Steam host too), where hangar open and every aircraft step are refused; "
                + "leave them out, as menu_start does: players who join an observing host come in through the aircraft menu"
                : peers > 0 ? $"a group of {peers} needs one per peer{(slotted < peers ? $" without a spawn_at, {slotted} here" : "")} (group_airborne has four)"
                : steamHost ? "a Steam host needs at least one" : "a single-player run needs exactly one"));
        }

        var airbases = List(root, "airbases").ToList();
        foreach (var (peer, spawnAt) in airbaseJoins ?? Array.Empty<(string, string)>())
        {
            var (faction, airbase) = (spawnAt.Split('|')[0], spawnAt.Split('|')[1]);
            var held = airbases.FirstOrDefault(a => Text(a, "UniqueName") == airbase || Text(a, "DisplayName") == airbase);
            if (held.ValueKind == JsonValueKind.Undefined)
            {
                errors.Add($"peer {peer}: no airbase \"{airbase}\" (airbases: {string.Join(", ", airbases.Select(a => Text(a, "DisplayName")).Where(n => n.Length > 0))})");
            }
            else if (Text(held, "faction") != faction)
            {
                errors.Add($"peer {peer}: {airbase} starts with {(Text(held, "faction") is { Length: > 0 } f ? f : "no faction")}, not {faction}");
            }
        }

        var endGames = List(root, "outcomes").Where(o => IsType(o, "EndGame", EndGame)).Select(o => Text(o, "UniqueName")).ToHashSet();
        foreach (var o in objectives)
        {
            string name = Text(o, "UniqueName");
            if (IsType(o, "DialogueBox", DialogueBox))
            {
                errors.Add($"objective \"{name}\" is a DialogueBox, which freezes time until someone clicks");
            }

            // EndGameOutcome.Complete calls DeclareEndGame on the completing objective's faction HQ, null without a faction.
            var ends = List(o, "Outcomes").Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : "").Where(endGames.Contains).ToList();
            if (Text(o, "Faction").Length == 0 && ends.Count > 0)
            {
                errors.Add($"objective \"{name}\" has no faction but ends the game (outcome \"{ends[0]}\"); give it a faction");
            }
        }

        return errors;
    }

    /// <summary>Empty selections request the default. Nonempty selections need one entry per hardpoint set, whose count only the loaded aircraft prefab supplies.</summary>
    public static List<string> LoadoutErrors(string json, Func<string, int>? hardpointCount = null)
    {
        var root = JsonDocument.Parse(json).RootElement;
        var errors = new List<string>();
        foreach (var aircraft in List(root, "aircraft"))
        {
            if (!aircraft.TryGetProperty("savedLoadout", out var loadout) || loadout.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            string at = $"aircraft {Text(aircraft, "UniqueName")} ({Text(aircraft, "type")}).savedLoadout.Selected";
            if (loadout.ValueKind != JsonValueKind.Object || !loadout.TryGetProperty("Selected", out var selected) || selected.ValueKind != JsonValueKind.Array)
            {
                errors.Add($"{at}: needs an array with one entry per hardpoint set, or [] for the default loadout");
                continue;
            }

            int firstBad = selected.EnumerateArray().TakeWhile(LoadsAsMount).Count();
            if (firstBad < selected.GetArrayLength())
            {
                errors.Add($"{at}[{firstBad}]: the game can't load this entry; use {{ \"Type\": \"Weapon\", \"Key\": \"<mount key>\" }}, {{ \"Type\": \"Empty\" }}, "
                    + "{ \"Type\": \"Cargo\", \"Cargo\": [\"<unit key>\"] }, or a \"Key\" alone (\"\" for an empty hardpoint set)");
            }
            else if (selected.GetArrayLength() > 0 && hardpointCount is not null)
            {
                int count = hardpointCount(Text(aircraft, "type"));
                if (selected.GetArrayLength() != count)
                {
                    errors.Add($"{at}: {selected.GetArrayLength()} entries, but the aircraft has {count} hardpoint sets; supply one entry per hardpoint set, or [] for the default loadout");
                }
            }
        }

        return errors;
    }

    /// <summary>
    /// Whether the game loads a savedLoadout entry: what NewtonsoftHelper.SavedMountJsonConverter reads, less three entries
    /// the game then throws on: a null entry (SavedLoadout.CreateLoadout), a Weapon with no Key
    /// (MissionVersionUpgrade.ConvertRemovedCargoMounts) and a null Cargo unit (UnitCargo.SpawnFromLoadout).
    /// </summary>
    static bool LoadsAsMount(JsonElement entry)
    {
        if (entry.ValueKind != JsonValueKind.Object) return false;
        bool hasKey = entry.TryGetProperty("Key", out var key) && key.ValueKind != JsonValueKind.Null;
        if (!entry.TryGetProperty("Type", out var type)) return !hasKey || ReadsAsText(key);
        return Enum.TryParse<MountType>(type.ToString(), ignoreCase: true, out var mount) && mount switch
        {
            MountType.Empty => true,
            MountType.Weapon => hasKey && ReadsAsText(key),
            MountType.Cargo => List(entry, "Cargo").All(ReadsAsText),
            _ => false,
        };
    }

    static bool ReadsAsText(JsonElement value) => value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False;

    /// <summary>
    /// The UniqueNames a sample's contacts can carry: every unit the mission places (Mission.cs), but the player's
    /// own aircraft, which is never its own contact, and scenery, which contacts leave out. In a <paramref name="group"/>, or on a
    /// Steam host, each playerControlled slot but a player's own is another player's aircraft, spawned under the slot's UniqueName
    /// (Spawner.cs), which that player sees as a contact and a host's ai unit= damages, so the slots stay.
    /// </summary>
    public static List<string> ContactNames(string json, bool group = false) => Names(json, group, "aircraft", "vehicles", "ships", "buildings", "containers", "missiles", "pilots");

    /// <summary>The UniqueNames truth.ai can carry: the aircraft the mission places, but the player's own, since the truth block lists aircraft only.</summary>
    public static List<string> AircraftNames(string json) => Names(json, false, "aircraft");

    /// <summary>The names <c>fly mode=land target=</c> can take from the mission: each airbase's UniqueName and DisplayName, and each ship's UniqueName, a carrier's.</summary>
    public static List<string> LandingNames(string json, bool includeShips = true)
    {
        var root = JsonDocument.Parse(json).RootElement;
        return List(root, "airbases").Where(a => a.ValueKind == JsonValueKind.Object).SelectMany(a => new[] { Text(a, "UniqueName"), Text(a, "DisplayName") }).Concat(includeShips ? Names(json, false, "ships") : Array.Empty<string>())
            .Where(n => n.Length > 0).Distinct().ToList();
    }

    /// <summary>Whether the mission has the "environment" object a scenario's wind is written into.</summary>
    public static bool HasEnvironment(string json) =>
        JsonDocument.Parse(json).RootElement is { ValueKind: JsonValueKind.Object } root && root.TryGetProperty("environment", out var env) && env.ValueKind == JsonValueKind.Object;

    /// <summary>The types of the aircraft, vehicles and ships the mission places, which the game looks up in its Encyclopedia as it spawns them.</summary>
    public static List<string> UnitTypes(string json)
    {
        var root = JsonDocument.Parse(json).RootElement;
        return new[] { "aircraft", "vehicles", "ships" }.SelectMany(key => List(root, key)).Select(u => Text(u, "type")).Where(t => t.Length > 0).Distinct().ToList();
    }

    public static (int Count, string? SingleType) PlayerSlots(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var players = List(doc.RootElement, "aircraft")
            .Where(a => a.ValueKind == JsonValueKind.Object && a.TryGetProperty("playerControlled", out var p) && p.ValueKind == JsonValueKind.True).ToList();
        return (players.Count, players.Count == 1 ? Text(players[0], "type") : null);
    }

    static List<string> Names(string json, bool slots, params string[] keys)
    {
        var root = JsonDocument.Parse(json).RootElement;
        return keys.SelectMany(key => List(root, key))
            .Where(u => slots || !(u.TryGetProperty("playerControlled", out var p) && p.ValueKind == JsonValueKind.True))
            .Select(u => Text(u, "UniqueName")).Where(n => n.Length > 0).Distinct().ToList();
    }

    static List<JsonElement> List(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToList() : new List<JsonElement>();

    static string Text(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    static bool IsType(JsonElement obj, string name, int number) =>
        obj.TryGetProperty("Type", out var t) && (t.ValueKind == JsonValueKind.String ? t.GetString() == name : t.ValueKind == JsonValueKind.Number && t.GetInt32() == number);
}
