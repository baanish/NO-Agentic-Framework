using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

public sealed record Scenario
{
    internal string? SourceFile { get; init; }
    public string? Aircraft { get; init; }
    public int? Livery { get; init; }

    /// <summary><c>"wind"</c>: the steady wind the staged mission sets (<see cref="SavedMission.WithWind"/>); null keeps the mission's own.</summary>
    public MissionWind? Wind { get; init; }
    public string Name { get; init; } = "";
    public string MissionName { get; init; } = "";

    /// <summary>The mission JSON the run installs as a temporary user mission; empty for a built-in mission.</summary>
    public string MissionFile { get; init; } = "";

    /// <summary><c>"mission": "builtin:&lt;name&gt;"</c>: the game's own mission <see cref="MissionName"/>, loaded by name, nothing installed.</summary>
    public bool BuiltIn { get; init; }

    /// <summary>
    /// <c>"observe": true</c>: the run starts with no aircraft of its own, ready once the mission's clock runs, and lint refuses
    /// every step that needs the player's aircraft (<see cref="ScenarioFile.ObserverRefusal"/>) until a <c>hangar</c> step
    /// presses Fly in the aircraft selection menu.
    /// </summary>
    public bool Observe { get; init; }

    public bool HideJoinNotice { get; init; }

    /// <summary>
    /// <c>"throttle_settings"</c>: the game's ThrottleUseRelative and ThrottleUseNegative held for the run in the game's memory
    /// alone (<see cref="Protocol.ThrottleRelativeFlag"/>); null leaves the player's own setting.
    /// </summary>
    public bool? ThrottleRelative { get; init; }

    /// <inheritdoc cref="ThrottleRelative"/>
    public bool? ThrottleNegative { get; init; }

    /// <summary>Run with <c>--join</c> (<see cref="ScenarioFile.Joined"/>): one client of a host on another PC, whose mission comes from that host.</summary>
    public bool Joined { get; init; }

    public string Tier { get; init; } = "";

    public IReadOnlyList<PluginEntry> Plugins { get; init; } = new List<PluginEntry>();

    /// <summary>Wall seconds for the whole run, launch included.</summary>
    public double TimeoutS { get; init; }

    public IReadOnlyList<Step> Steps { get; init; } = new List<Step>();

    /// <summary>The folder whose git repo story.md names: the scenario's, or for smoke the build folder's.</summary>
    public string RepoDir { get; init; } = "";

    /// <summary>GameObject names the runner sends to <c>watch</c> once the ready gate passes.</summary>
    public IReadOnlyList<string> Ui { get; init; } = new List<string>();

    /// <summary>Settings written into the profile's config before launch.</summary>
    public IReadOnlyList<ConfigSetting> Config { get; init; } = new List<ConfigSetting>();

    /// <summary>
    /// A measurement (<c>"measure": true</c>): it needs no check, and a run whose steps all held ends MEASURED, listing what
    /// its record steps read (decision 4).
    /// </summary>
    public bool Measure { get; init; }

    /// <summary>
    /// <c>"expected_errors"</c>: required faults or optional errors the plugin must retract (<see cref="Verdict.ExpectedErrors"/>).
    /// </summary>
    public IReadOnlyList<ExpectedError> ExpectedErrors { get; init; } = new List<ExpectedError>();

    /// <summary>Samples a second (<c>"sample_hz"</c>), <see cref="Protocol.TraceHz"/> unless the scenario sets another rate (<see cref="Protocol.SampleHzFlag"/>).</summary>
    public int SampleHz { get; init; } = Protocol.TraceHz;

    /// <summary>The scenario's own <c>"speed"</c>, null when it names none (<see cref="SpeedPlan.Choose"/>).</summary>
    public double? Speed { get; init; }

    /// <summary>A step reads a truth path or waits on ai_launch, a truth-tier event, so the run records truth (<see cref="Protocol.TruthFlag"/>).</summary>
    public bool ReadsTruth => Steps.Any(s => s.Condition is not null && (s.Condition.Paths.Any(TruthFields.IsTruthPath) || s.Condition.Events.Contains(EventNames.AiLaunch)));

    /// <summary>A private loopback group's peers (decision 11), the host first; empty for a single-player run.</summary>
    public IReadOnlyList<PeerSpec> Peers { get; init; } = new List<PeerSpec>();

    /// <summary>A group's host runs on LagUdp (<c>"lag"</c>): each value null keeps the game's shipped one; null runs plain UDP.</summary>
    public (double? LatencyMs, double? Drop)? Lag { get; init; }
}

/// <summary>
/// A peer of a group: its name, which steps' <c>"on"</c> give, its role, its tier (<see cref="GroupRules.Bare"/> loads nothing),
/// plugins and seeds, whether a framework client runs with <c>-batchmode -nographics</c>, no window and no rendering, and the
/// <c>faction|airbase|aircraft</c> it joins at as a player does from the map, where it takes no mission slot, with a
/// fourth <c>|sortie</c> when it flies one as soon as it is in.
/// </summary>
public sealed record PeerSpec(string Name, string Role, string Tier, IReadOnlyList<PluginEntry> Plugins, IReadOnlyList<ConfigSetting> Config, bool Headless = false,
    string? SpawnAt = null)
{
    public bool Bare => Tier == GroupRules.Bare;
}

/// <summary>One setting the scenario's <c>"config"</c> seeds: <c>key = value</c> in the section of <c>config/&lt;guid&gt;.cfg</c>.</summary>
public sealed record ConfigSetting(string Guid, string Section, string Key, string Value);

/// <summary>
/// One step: a command with its k=v arguments, a wait, log, require or check on a condition, or slices. <see cref="DeadlineS"/> is
/// a wait or log's <c>timeout</c> or a require or check's <c>within</c>; <see cref="HoldS"/> is <c>hold</c> or <c>for</c>
/// (each kind takes only its own pair, so the other is 0). Both 0 means the condition is read once. In a group, <see cref="On"/>
/// names the peer it runs against.
/// </summary>
public sealed record Step
{
    internal bool Replayed { get; init; }
    public string Kind { get; init; } = "";
    public string On { get; init; } = "";
    public string Label { get; init; } = "";
    public IReadOnlyList<string> Args { get; init; } = new List<string>();
    public Condition? Condition { get; init; }
    public double DeadlineS { get; init; }
    public double HoldS { get; init; }

    /// <summary>A slices step's values and timing; its <see cref="Args"/> name the setting as a config step's do.</summary>
    public SlicePlan? Slices { get; init; }

    public bool IsCommand => StepKinds.IsCommand(Kind);
    public bool IsLockstep => Kind == CommandNames.Time && Args.Any(a => a.StartsWith(CommandArgs.Lockstep + "=", StringComparison.Ordinal));
    public bool HoldsClock => IsLockstep && !Args.Contains("lockstep=off");
}

/// <summary>A slices step's plan: the setting's <paramref name="On"/> and <paramref name="Off"/> values, <paramref name="Count"/> slices of <paramref name="SliceS"/>, and the sim seconds discarded after each flip.</summary>
public sealed record SlicePlan(string On, string Off, int Count, double SliceS, double SettleS);

public sealed class ScenarioException(IReadOnlyList<string> errors) : Exception(string.Join("\n", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>A run that can't start or finish cleanly because of the PC, the install or the framework; INCONCLUSIVE harness.</summary>
public sealed class HarnessException(string message) : Exception(message);

/// <summary>
/// Loads <c>&lt;check&gt;.scenario.jsonc</c> (decision 4): JSON with comments and trailing commas. Anything it doesn't know
/// (a field, a step kind, an argument, a path, an event, a comparator) is an error naming the valid set, never silently
/// ignored; <see cref="List"/> prints every valid name from the same tables.
/// </summary>
public static class ScenarioFile
{
    public const string Extension = ".scenario.jsonc";
    public const string DefaultTier = Profile.Mirror;
    const string MissionExtension = ".mission.json";
    /// <summary>The extension the game saves a user mission under, <c>Missions/&lt;name&gt;/&lt;name&gt;.json</c>, which a dedicated server serves too, so a mission file copied from there is named for its folder.</summary>
    const string SavedMissionExtension = ".json";
    public const string BuiltIn = "builtin:";
    const string Installed = "installed:", Content = "content:";
    const double DefaultTimeoutS = 150;

    static readonly string[] TopFields = { "aircraft", "livery", "mission", "observe", "mods", "plugins", "config", "ui", "hide_join_notice", "throttle_settings", "timeout", "measure", "sample_hz", "speed", "steps", "peers", "lag", "checks", "wind", "expected_errors" };
    static readonly string[] Tiers = { Profile.Clean, DefaultTier, Profile.Live };
    static readonly string[] PeerFields = { "role", "mods", "plugins", "config", "headless", "spawn_at", "sortie" };
    static readonly string[] PeerTiers = { Profile.Clean, DefaultTier, GroupRules.Bare };
    static readonly string[] LagFields = { GroupRules.LatencyMs, GroupRules.Drop };
    static readonly string[] WindFields = { "speed_mps", "from_deg" };
    static readonly string[] ExpectedErrorFields = { "source", "contains", "min", "retracted_by" };
    static readonly string[] ThrottleSettingFields = { "relative", "negative" };
    static readonly string[] Comparators = Enum.GetNames<Comparator>().Select(n => n.ToLowerInvariant()).ToArray();
    static readonly string[] FieldKeys = Comparators.Prepend("path").Append("tol").ToArray();

    /// <summary>Each named check's fields; <c>visible</c> takes its UI name as its own value.</summary>
    static readonly Dictionary<string, string[]> NamedCheckFields = new()
    {
        [NamedChecks.Visible] = new[] { NamedChecks.Visible, NamedChecks.WithText, NamedChecks.WithTextContains },
        [NamedChecks.UiPointsAt] = new[] { NamedChecks.Ui, NamedChecks.Missile, NamedChecks.TolDeg },
        [NamedChecks.UiOnEdge] = new[] { NamedChecks.Ui, NamedChecks.Missile, NamedChecks.Edge },
    };

    /// <summary>Each named value's fields besides a condition's comparator, which a record step takes none of.</summary>
    static readonly Dictionary<string, string[]> NamedValueFields = new()
    {
        [NamedChecks.LogValue] = new[] { NamedChecks.Match, "source", "since" },
        [NamedChecks.OnMinusOff] = new[] { NamedChecks.Field, "since" },
        [NamedChecks.Change] = new[] { "path", "since" },
        [NamedChecks.Max] = new[] { "path", "since" },
    };

    /// <summary>The frames figures on_minus_off compares.</summary>
    static readonly string[] SliceFigures = { EventFields.MeanMs, EventFields.P95Ms, EventFields.P99Ms, EventFields.GcCount, EventFields.TraceMs, EventFields.Frames };

    static readonly string[] ConditionKinds = new[] { "path", "event", "log", "all", "any", "not" }.Concat(NamedCheckFields.Keys).Append(NamedChecks.ShotValid)
        .Concat(NamedValueFields.Keys).Append(ScenarioChecks.Custom).ToArray();
    static readonly string[] LogKeys = { "log", "source", "since" };

    /// <summary>A slices step's fields: the setting as a config step names it, its two values, and the timing.</summary>
    static readonly string[] SliceFields = { CommandArgs.Guid, CommandArgs.Section, CommandArgs.Key, NamedChecks.On, NamedChecks.Off, "count", "slice_s", "settle_s" };

    static readonly Dictionary<string, string[]> WatchModifiers = new()
    {
        [StepKinds.Wait] = new[] { "timeout", "hold", "label" },
        [StepKinds.Sleep] = new[] { "label" },
        [StepKinds.Log] = new[] { "source", "timeout", "label" },
        [StepKinds.Require] = new[] { "within", "for", "label" },
        [StepKinds.Check] = new[] { "within", "for", "label" },
        [StepKinds.Record] = new[] { "label" },
    };

    static readonly string[] RecordKeys = new[] { "path", "event", "field", "since" }.Concat(NamedValueFields.Keys).ToArray();

    static readonly string[] StepKindNames = CommandNames.StepArgs.Keys.Concat(WatchModifiers.Keys).Append(StepKinds.Slices).ToArray();

    /// <summary>
    /// With <paramref name="launch"/>, for <c>no-agentic launch</c>: the steps are neither read nor required, since a launch runs
    /// none, unless <paramref name="stage"/> retains and validates them for staging. <paramref name="gameDir"/> is the install <c>installed:</c> entries are looked up in, null when none was found.
    /// </summary>
    public static Scenario Load(string path, string templatesDir, bool launch = false, string? gameDir = null, bool steamHost = false, bool stage = false, bool joined = false, SpeedFlag? speedFlag = null)
    {
        string full = Path.GetFullPath(path);
        string name = Path.GetFileName(full);
        name = name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? name[..^Extension.Length] : Path.GetFileNameWithoutExtension(name);
        return Parse(File.ReadAllText(full), Path.GetDirectoryName(full)!, name, templatesDir, launch, gameDir, steamHost, stage, joined, speedFlag) with { SourceFile = full };
    }

    internal static string? HeadlessRefusal(Scenario scenario, bool headless) =>
        headless && scenario.Steps.FirstOrDefault(s => s.Kind is CommandNames.Screenshot or CommandNames.Video) is { } capture
            ? $"--headless draws no scene, so the {capture.Kind} step {capture.Label} would capture an empty frame; run without --headless"
            : null;

    /// <summary>
    /// Why a <c>--seed</c> run can't play <paramref name="scenario"/>, or null: the seed pins one offline game's frames, so it
    /// refuses a group or an online session, and a frame cap of its own (<c>--uncapped</c>) or a frame-time measurement.
    /// </summary>
    internal static string? SeedRefusal(Scenario scenario, int? seed, bool uncapped, bool online) =>
        seed is null ? null
        : scenario.Peers.Count > 0 || online ? "--seed needs offline single player: it pins one game's frames; drop it, or the peers, --steam-mp or --join"
        : uncapped ? "--seed sets the frame cap from the sim speed; drop --uncapped"
        : scenario.Steps.FirstOrDefault(s => s.Kind is CommandNames.Perf or StepKinds.Slices) is { } timed
            ? $"--seed caps frames at the sim speed, so its {timed.Kind} steps would measure the cap; run it without --seed"
        : scenario.Steps.Any(s => s.Kind == CommandNames.Video) ? "--seed paces one physics step a frame, which a video step's own frame rate would change; record it in a run without --seed"
        : null;

    static string? ClientRefusal(Step step) =>
        CommandNames.ClientRefusal(step.Kind, step.Args.Contains($"{CommandArgs.Service}=true"));

    /// <summary>Checks a joined client's scenario for commands the client refuses (<see cref="JoinRules.Refusal"/>).</summary>
    public static Scenario Joined(Scenario scenario)
    {
        var errors = scenario.Steps.Select((step, i) => (JoinRules.Refusal(step.Kind) ?? ClientRefusal(step)) is { } refused ? $"steps[{i}].{step.Kind}: {refused}" : null).OfType<string>().ToList();
        if (scenario.Peers.Count > 0)
        {
            errors.Add("--join cannot be combined with scenario peers: it runs one client of a host on another PC");
        }

        return errors.Count > 0 ? throw new ScenarioException(errors) : scenario with { Joined = true };
    }

    /// <summary>
    /// The bundled smoke scenario with one plugins entry, resolved against the current directory, in mirror; with
    /// <paramref name="live"/> (<c>--live</c>), in live, since writing the install takes an explicit opt-in.
    /// </summary>
    public static Scenario Smoke(string entry, string templatesDir, string? gameDir, bool live = false)
    {
        var errors = new List<string>();
        var plugin = Entry(entry, Directory.GetCurrentDirectory(), gameDir, "smoke", errors);
        string tier = live ? Profile.Live : DefaultTier;
        LiveErrors(tier, new[] { plugin }.OfType<PluginEntry>(), gameDir, errors);
        return errors.Count > 0 ? throw new ScenarioException(errors)
            : Load(Path.Combine(templatesDir, "smoke" + Extension), templatesDir) with { Plugins = new[] { plugin! }, RepoDir = plugin!.Location, Tier = tier };
    }

    internal static JsonElement ParseRoot(string json)
    {
        var errors = new List<string>();
        JsonElement root;
        try
        {
            root = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }).RootElement;
        }
        catch (JsonException e)
        {
            throw new ScenarioException(new[] { "not valid JSONC: " + e.Message });
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new ScenarioException(new[] { "the scenario must be one JSON object" });
        }

        DuplicateFields(root, "", errors);
        if (errors.Count > 0)
        {
            throw new ScenarioException(errors);
        }

        return root;
    }

    public static Scenario Parse(string json, string baseDir, string name, string templatesDir, bool launch = false, string? gameDir = null, bool steamHost = false, bool stage = false, bool joined = false, SpeedFlag? speedFlag = null)
    {
        var root = ParseRoot(json);
        var errors = new List<string>();
        Unknown(root, TopFields, "", errors);
        var peers = root.TryGetProperty("peers", out var peersJson) ? ParsePeers(peersJson, baseDir, gameDir, errors) : new List<PeerSpec>();
        foreach (var field in new[] { "mods", "plugins", "config", "ui" }.Where(f => peers.Count > 0 && root.TryGetProperty(f, out _)))
        {
            errors.Add($"{field}: a group names mods, plugins and config per peer in \"peers\", and watches UI with a watch step on its peer");
        }

        (double?, double?)? lag = null;
        if (root.TryGetProperty("lag", out var lagJson))
        {
            double? Value(string field) => lagJson.TryGetProperty(field, out var v) ? Positive(v, "lag." + field, errors, allowZero: true) : null;
            if (lagJson.ValueKind == JsonValueKind.Object)
            {
                Unknown(lagJson, LagFields, "lag", errors);
                lag = (Value(GroupRules.LatencyMs), Value(GroupRules.Drop));
            }

            lag ??= lagJson.ValueKind == JsonValueKind.True ? (null, null) : null;
            if (peers.Count == 0 || lag is null)
            {
                errors.Add($"lag: true, or {{ \"{GroupRules.LatencyMs}\": ms, \"{GroupRules.Drop}\": chance }}, runs a group's host on LagUdp, so it needs \"peers\"");
            }
        }

        bool observe = false;
        if (root.TryGetProperty("observe", out var observeJson))
        {
            observe = observeJson.ValueKind == JsonValueKind.True;
            if (observeJson.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                errors.Add("observe: true or false");
            }
            else if (observe && peers.Count > 0)
            {
                errors.Add("observe: a group's peers each fly a slot of their own, so only a single-player run observes");
            }
        }

        bool hideJoinNotice = false;
        if (root.TryGetProperty("hide_join_notice", out var hideNotice))
        {
            hideJoinNotice = hideNotice.ValueKind == JsonValueKind.True;
            if (hideNotice.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                errors.Add("hide_join_notice: true or false");
            }
            else if (hideJoinNotice && (peers.Count > 0 || steamHost || joined))
            {
                errors.Add("hide_join_notice: only offline single player can hide the join notice");
            }
        }

        string missionName = "", missionFile = "";
        bool builtIn = false;
        (int Count, string? SingleType) slots = default;
        string? playerAircraft = Str(root, "aircraft", "aircraft", errors);
        int? livery = null;
        if (root.TryGetProperty("livery", out var paint))
        {
            if (paint.ValueKind == JsonValueKind.Number && paint.TryGetInt32(out int index) && index >= 0) livery = index;
            else errors.Add("livery: use a nonnegative built-in livery index");
            if (playerAircraft is null) errors.Add("livery: set aircraft as well");
        }
        if (playerAircraft is not null && (string.IsNullOrWhiteSpace(playerAircraft) || observe || peers.Count > 0 || (Str(root, "mission", "mission", errors)?.StartsWith(BuiltIn, StringComparison.Ordinal) ?? false)))
            errors.Add("aircraft: use a nonempty jsonKey with a single-player mission file and a player aircraft, without observe or peers");
        List<string> units = new(), aircraft = new();
        List<string>? landings = null, airbases = null;
        if (Str(root, "mission", "mission", errors) is not { } mission)
        {
            errors.Add($"mission: missing (a template, {Names(templatesDir, MissionExtension)}, a {MissionExtension} path, or {BuiltIn}<name> for one of the game's own)");
        }
        else if (mission.StartsWith(BuiltIn, StringComparison.Ordinal))
        {
            // The game keeps its own missions in its data, so lint reads none of their units: steps read them by faction and type.
            builtIn = true;
            missionName = mission[BuiltIn.Length..];
            if (missionName.Trim().Length == 0)
            {
                errors.Add($"mission: {BuiltIn}<name> names one of the game's own missions, such as {BuiltIn}Escalation");
            }
            else if (peers.Count > 0)
            {
                errors.Add($"mission: a group hosts a mission file on loopback, so {mission} runs single player only");
            }
            else if (!observe)
            {
                errors.Add($"mission: {mission} starts the player on the faction screen with no aircraft, so it runs with \"observe\": true");
            }
        }
        else
        {
            string template = Path.Combine(templatesDir, mission + MissionExtension);
            string relative = Path.GetFullPath(Path.Combine(baseDir, mission));
            missionFile = File.Exists(template) ? template : File.Exists(relative) ? relative : "";
            missionName = Path.GetFileName(mission).Replace(MissionExtension, "", StringComparison.OrdinalIgnoreCase);
            missionName = missionName.EndsWith(SavedMissionExtension, StringComparison.OrdinalIgnoreCase) ? missionName[..^SavedMissionExtension.Length] : missionName;
            if (missionFile.Length == 0)
            {
                errors.Add($"mission: \"{mission}\" is neither a template ({Names(templatesDir, MissionExtension)}) nor a file next to the scenario (one of the game's own is {BuiltIn}<name>)");
            }
            else
            {
                string missionJson = File.ReadAllText(missionFile);
                try
                {
                    errors.AddRange(MissionLint.Errors(missionJson, peers.Count, peers.Where(p => p.SpawnAt is not null).Select(p => (p.Name, p.SpawnAt!)).ToList(), steamHost, observe, joined)
                        .Select(e => $"mission {mission}: {e}"));
                    units = MissionLint.ContactNames(missionJson, group: peers.Count > 0 || steamHost && !joined);
                    if (!observe && !joined) slots = MissionLint.PlayerSlots(missionJson);
                    aircraft = MissionLint.AircraftNames(missionJson);
                    landings = MissionLint.LandingNames(missionJson);
                    airbases = MissionLint.LandingNames(missionJson, includeShips: false);
                    if (root.TryGetProperty("wind", out _) && !MissionLint.HasEnvironment(missionJson))
                        errors.Add($"wind: mission {mission} has no \"environment\" object to set it in");
                }
                catch (JsonException e)
                {
                    errors.Add($"mission {mission}: not valid JSON: {e.Message}");
                    landings = airbases = new();
                }
            }
        }

        bool? throttleRelative = null, throttleNegative = null;
        if (root.TryGetProperty("throttle_settings", out var throttleJson))
        {
            bool isObject = throttleJson.ValueKind == JsonValueKind.Object;
            bool? Setting(string field) => isObject && throttleJson.TryGetProperty(field, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
            if (isObject) Unknown(throttleJson, ThrottleSettingFields, "throttle_settings", errors);
            throttleRelative = Setting("relative");
            throttleNegative = Setting("negative");
            if (!isObject || !throttleJson.EnumerateObject().Any() || throttleJson.EnumerateObject().Any(f => f.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)))
                errors.Add("throttle_settings: { \"relative\": true or false, \"negative\": true or false }, either or both");
        }

        MissionWind? wind = null;
        if (root.TryGetProperty("wind", out var windJson))
        {
            double? Number(string field) => windJson.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
            if (windJson.ValueKind == JsonValueKind.Object) Unknown(windJson, WindFields, "wind", errors);
            if (windJson.ValueKind != JsonValueKind.Object || Number("speed_mps") is not (>= 0 and < double.PositiveInfinity and var speedMps) || Number("from_deg") is not (>= 0 and < 360 and var fromDeg))
                errors.Add("wind: { \"speed_mps\": metres per second, 0 or more, \"from_deg\": the compass bearing the wind blows from, 0 to under 360 }");
            else wind = new MissionWind(speedMps, fromDeg);
            if (builtIn || joined)
                errors.Add("wind: sets the wind in the mission file the run stages, so it needs a mission file, not builtin: or --join");
        }

        string tier = Str(root, "mods", "mods", errors) ?? DefaultTier;
        if (!Tiers.Contains(tier))
        {
            errors.Add($"mods: \"{tier}\" is not a tier this build runs (valid: {string.Join(", ", Tiers)})");
        }

        var plugins = UniqueEntries(root, "plugins", "a plugins entry is a string", (raw, at) => Entry(raw, baseDir, gameDir, at, errors), e => e.Location,
            StringComparer.OrdinalIgnoreCase, location => $"{location} is already a plugins entry", errors);
        LiveErrors(tier, plugins, gameDir, errors);
        errors.AddRange(Profile.ContentErrors(plugins));

        var guids = Guids(tier, plugins, "", errors);
        var config = ParseConfig(root, "", guids, errors);
        var expectedErrors = root.TryGetProperty("expected_errors", out var expectedJson) ? ParseExpectedErrors(expectedJson, plugins.Count > 0, peers.Count > 0, errors) : new();

        // GameObject names are case-sensitive, so ui entries repeat only exactly.
        var ui = UniqueEntries(root, "ui", "a UI name is a string", (raw, at) => UiName(raw, at, errors), n => n, StringComparer.Ordinal, n => $"\"{n}\" is already listed", errors);
        if (ui.Count > 0 && Channel.SizeError(CommandNames.Watch, [$"{CommandArgs.Ui}={string.Join(",", ui)}"]) is { } watchError)
        {
            errors.Add($"ui: {watchError}");
        }

        // Scenario-local checks, compiled here so that a compile error is a lint error.
        var checks = ScenarioChecks.Compile(UniqueEntries(root, "checks", "a checks entry is a C# file beside the scenario", (raw, _) => raw, f => f, StringComparer.OrdinalIgnoreCase,
            f => $"\"{f}\" is already listed", errors), baseDir, errors);

        bool measure = false;
        if (root.TryGetProperty("measure", out var measureJson))
        {
            measure = measureJson.ValueKind == JsonValueKind.True;
            if (measureJson.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                errors.Add("measure: true or false");
            }
        }

        int sampleHz = Protocol.TraceHz;
        if (root.TryGetProperty("sample_hz", out var hzJson))
        {
            if (hzJson.ValueKind != JsonValueKind.Number || !hzJson.TryGetInt32(out sampleHz) || sampleHz < 1 || sampleHz > Protocol.MaxSampleHz)
            {
                errors.Add($"sample_hz: a whole number from 1 to {Protocol.MaxSampleHz} (the plugin caps it at the game's physics rate)");
                sampleHz = Protocol.TraceHz;
            }
        }

        double? speed = null;
        if (root.TryGetProperty("speed", out var speedJson))
        {
            if (speedJson.ValueKind != JsonValueKind.Number || !SpeedPlan.TryParse(speedJson.GetRawText(), out double asked))
            {
                errors.Add($"speed: {CommandArgs.SpeedRange}");
            }
            else if (peers.Count > 0 && asked != 1)
            {
                errors.Add("speed: a group refuses time, so it plays at 1x");
            }
            else
            {
                speed = asked;
            }
        }

        double timeout = root.TryGetProperty("timeout", out var t) ? Positive(t, "timeout", errors) : DefaultTimeoutS;
        if (timeout > Protocol.MaxRunS)
        {
            errors.Add($"timeout: {Format.Number(timeout)} s is above {Format.Number(Protocol.MaxRunS)} s, the maximum run timeout");
        }

        // An unstaged launch runs no steps, so a draft scenario's steps are neither read nor required.
        var steps = new List<Step>();
        if (launch && !stage || !root.TryGetProperty("steps", out var stepsJson))
        {
            if (!launch || stage)
            {
                errors.Add("steps: missing");
            }
        }
        else
        {
            // Each peer of a group refers to what was made or watched on it; the mission's names are every peer's.
            int i = 0;
            string? StartingType(PeerSpec? peer) => peer is null ? playerAircraft ?? slots.SingleType
                : peers.IndexOf(peer) < slots.Count ? slots.SingleType : peer.SpawnAt?.Split('|')[2];
            Earlier New(IReadOnlyList<string>? loaded, PeerSpec? peer) =>
                new(new List<string>(), new List<string>(), new List<string>(ui), units, new List<string>(), new List<string>(), loaded, new List<string>(), aircraft, new List<string>()) { Peer = peer, Checks = checks, Networked = steamHost || joined, Landings = landings, Airbases = airbases, PlayerType = StartingType(peer) };
            var earliers = peers.Count == 0 ? new Dictionary<string, Earlier> { [""] = New(guids, null) }
                : peers.ToDictionary(p => p.Name, p => New(Guids(p.Tier, p.Plugins, "", new List<string>()), p));
            string host = peers.Count == 0 ? "" : peers[0].Name;
            // An observer who presses Fly in the aircraft menu has an aircraft from that step on. The plugin acts only on a menu a
            // hangar open opened, so every other menu action needs one since the last close or Fly, which leaves no menu.
            bool flewFromMenu = false, menuOpen = false;
            // A freeze holds sim time at 0 until its unfreeze, so the steps between can't change the scale or wait on sim time.
            string? frozenAt = null;
            bool lockstep = false;
            foreach (var s in Items(stepsJson, "steps", errors))
            {
                string at = $"steps[{i++}]", on = peers.Count > 0 && s.ValueKind == JsonValueKind.Object && s.TryGetProperty("on", out _) ? Str(s, "on", at + ".on", errors) ?? host : host;
                if (!earliers.TryGetValue(on, out var earlier))
                {
                    errors.Add($"{at}.on: no peer is named \"{on}\" (peers: {string.Join(", ", earliers.Keys)})");
                }
                else if (ParseStep(s, at, errors, earlier) is { } step)
                {
                    if ((joined || earlier.Peer?.Role == GroupRules.Client) && ClientRefusal(step) is { } clientError)
                    {
                        errors.Add($"{at}.{step.Kind}: {clientError}");
                    }

                    if (steamHost && !joined && step.Kind == CommandNames.Restart)
                    {
                        errors.Add($"{at}.{step.Kind}: {JoinRules.SteamHostRestartRefusal}");
                    }

                    if (observe && (flewFromMenu ? RestartRefusal(step) : ObserverRefusal(step)) is { } refused)
                    {
                        errors.Add($"{at}: {refused}");
                    }

                    string? action = step.Kind == CommandNames.Hangar ? step.Args.Select(a => a.Split('=')[0]).FirstOrDefault(a => a != CommandArgs.Station) : null;
                    if (observe && action is not (null or CommandArgs.Open) && !menuOpen)
                    {
                        errors.Add($"{at}: hangar {action} acts on the aircraft menu, which no earlier hangar open has opened since the last close or fly; open it first with \"{CommandArgs.Open}\": \"<airbase>\"");
                    }

                    if (FreezeError(step, at, ref frozenAt) is { } frozen)
                    {
                        errors.Add(frozen);
                    }

                    if (step.IsLockstep)
                    {
                        if (steamHost)
                            errors.Add($"{at}.time.lockstep: needs offline single player");
                        lockstep = step.HoldsClock;
                    }
                    else if (lockstep && step.Args.Any(a => a.StartsWith(CommandArgs.AtStep + "=", StringComparison.Ordinal)))
                    {
                        errors.Add($"{at}: a scenario waits for at_step to run; use time lockstep=off first");
                    }
                    else if (lockstep && step.Kind == CommandNames.Input && step.Args.Any(a => a.StartsWith(CommandArgs.Seconds + "=", StringComparison.Ordinal)))
                    {
                        errors.Add($"{at}: lockstep holds sim time, so an input timed in seconds would never let go; time it in frames or use time lockstep=off first");
                    }
                    else if (lockstep && step.Kind is CommandNames.Time or CommandNames.Freeze or CommandNames.Restart or CommandNames.Video
                        or CommandNames.Perf or StepKinds.Sleep or StepKinds.Slices)
                    {
                        errors.Add($"{at}: lockstep holds sim time; use time lockstep=off before {step.Kind}");
                    }

                    menuOpen = action == CommandArgs.Open || menuOpen && action != CommandArgs.Close;
                    flewFromMenu |= menuOpen && action == CommandArgs.FlyNow;
                    menuOpen &= action != CommandArgs.FlyNow;
                    if (step.Kind == CommandNames.Restart)
                    {
                        earlier.PlayerType = StartingType(earlier.Peer);
                        earlier.SelectedType = null;
                    }

                    steps.Add(on == host ? step with { On = on } : step with { On = on, Label = $"{on}: {step.Label}" });
                }
            }

            if (stage && lockstep)
                errors.Add("end lockstep with time lockstep=off before the staged handoff");

            if (frozenAt is not null)
            {
                errors.Add($"{frozenAt}: a freeze with no unfreeze after it; end the capture with {{ \"{CommandNames.Unfreeze}\": {{}} }}");
            }

            if (!stage && errors.Count == 0 && !measure && !steps.Any(s => s.Kind == StepKinds.Check))
            {
                int lastRequire = steps.FindLastIndex(s => s.Kind == StepKinds.Require);
                errors.Add(lastRequire < 0
                    ? "steps: no check step, so the run could never PASS (a measurement says \"measure\": true and records instead)"
                    : "steps: no check step. A require step is a precondition and never counts toward PASS. "
                        + "A failed require ends the run as INCONCLUSIVE (setup:). Use a check step for what the run is meant to prove. "
                        + $"The last require is at steps[{lastRequire}]. For a measurement, set \"measure\": true and use record steps instead.");
            }

            if (!stage && errors.Count == 0 && measure && !steps.Any(s => s.Kind == StepKinds.Record))
            {
                errors.Add("steps: \"measure\": true but no record step, so the run could never be MEASURED");
            }

            if (speed is not null && steps.Any(s => s.Kind == CommandNames.Time))
            {
                errors.Add("speed: the scenario's own time steps set its timing, so drop the speed or the time steps");
            }

            // Explicit time steps keep the 1x lower bound for pause and slow motion.
            double plannedSpeed = stage ? 1 : SpeedPlan.Choose(new Scenario { Steps = steps, Peers = peers, Speed = speed }, speedFlag, joined).Speed;
            double mandatory = 0, requestedScale = 1;
            bool frozenBudget = false;
            for (int index = 0; index < steps.Count; index++)
            {
                var step = steps[index];
                frozenBudget = step.IsLockstep ? step.HoldsClock : step.Kind == CommandNames.Freeze || frozenBudget && step.Kind != CommandNames.Unfreeze;
                if (step.Kind == CommandNames.Time && CommandArgs.TryTimeScale(step.Args.FirstOrDefault(a => a.StartsWith(CommandArgs.Scale + "=", StringComparison.Ordinal))?[(CommandArgs.Scale.Length + 1)..], out float scale))
                {
                    requestedScale = Math.Max(1, scale);
                }
                else if (step.Kind == CommandNames.Restart || step.IsLockstep)
                {
                    requestedScale = 1;
                }

                if (step.HoldS > 0)
                {
                    double planned = SpeedPlan.ScaleDuring(steps, index, plannedSpeed) ?? requestedScale;
                    mandatory += step.HoldS / (frozenBudget ? 1 : planned);
                }
            }
            if (errors.Count == 0 && mandatory >= timeout)
            {
                string windows = steps.Any(s => s.Kind == StepKinds.Sleep) ? "sleep, hold and for windows" : "hold and for windows";
                errors.Add($"timeout: {Format.Number(timeout)} s can't fit the steps' {Format.Number(mandatory)} s of {windows}, plus boot; raise it");
            }
        }

        if (errors.Count > 0)
        {
            throw new ScenarioException(errors);
        }

        return new Scenario
        {
            Aircraft = playerAircraft, Livery = livery, Wind = wind, Name = name, MissionName = missionName, MissionFile = missionFile, BuiltIn = builtIn, Observe = observe, Tier =peers.Count > 0 ? string.Join("+", peers.Select(p => p.Tier)) : tier,
            Plugins = plugins, TimeoutS = timeout, Steps = steps, RepoDir = baseDir, Ui = ui, Config = config, Measure = measure, Peers = peers, Lag = lag,
            SampleHz = sampleHz, Speed = speed, HideJoinNotice = hideJoinNotice, ExpectedErrors = expectedErrors,
            ThrottleRelative = throttleRelative, ThrottleNegative = throttleNegative,
        };
    }

    /// <summary>
    /// <c>"expected_errors"</c>: <c>[ { "source": "&lt;plugin's log source&gt;", "contains": "&lt;text&gt;", "min": 1 } ]</c>. The
    /// source is a plugin under test, so it needs a plugins entry, and the ready gate checks it loaded (<see
    /// cref="Interpreter.UntestedExpectedError"/>); never the framework, whose errors mean the run can't be judged, nor Unity Log,
    /// whose exceptions the log check credits to the plugin by stack frame. A group judges each peer's log apart, so it takes none.
    /// </summary>
    static List<ExpectedError> ParseExpectedErrors(JsonElement json, bool hasPlugins, bool group, List<string> errors)
    {
        var expected = new List<ExpectedError>();
        if (group)
        {
            errors.Add("expected_errors: a group judges each peer's log on its own, so only a single-player run takes expected errors");
        }
        else if (!hasPlugins && json.ValueKind == JsonValueKind.Array && json.GetArrayLength() > 0)
        {
            errors.Add("expected_errors: an expected error comes from a plugin under test, so list that plugin as a plugins entry");
        }

        int i = 0;
        foreach (var entry in Items(json, "expected_errors", errors))
        {
            string at = $"expected_errors[{i++}]";
            if (entry.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"{at}: needs an object (valid: {string.Join(", ", ExpectedErrorFields)})");
                continue;
            }

            Unknown(entry, ExpectedErrorFields, at, errors);
            string? source = entry.TryGetProperty("source", out var sourceJson) && sourceJson.ValueKind == JsonValueKind.String ? sourceJson.GetString() : null;
            string? contains = entry.TryGetProperty("contains", out var containsJson) && containsJson.ValueKind == JsonValueKind.String ? containsJson.GetString() : null;
            int min = 1;
            if (string.IsNullOrEmpty(source))
            {
                errors.Add($"{at}.source: the log source of a plugin under test, as in its BepInPlugin attribute");
            }
            else if (source is "Unity Log" or Protocol.PluginName)
            {
                errors.Add($"{at}.source: \"{source}\" is no plugin under test ({(source == Protocol.PluginName
                    ? "the framework's own errors mean the run can't be judged, so none is expected"
                    : "a Unity exception counts as the plugin's whose stack frame it has, so name that plugin")})");
            }

            if (string.IsNullOrEmpty(contains))
            {
                errors.Add($"{at}.contains: the text the error line holds, matched case-sensitively anywhere in it, its stack trace included");
            }

            string? retractedBy = null;
            if (entry.TryGetProperty("retracted_by", out var retraction))
            {
                min = 0;
                retractedBy = retraction.ValueKind == JsonValueKind.String ? retraction.GetString() : null;
                if (string.IsNullOrWhiteSpace(retractedBy))
                {
                    errors.Add($"{at}.retracted_by: nonblank text in a later line from the same plugin");
                }

                if (entry.TryGetProperty("min", out _))
                {
                    errors.Add($"{at}: use min for a required error or retracted_by for an optional error, not both");
                }
            }
            else if (entry.TryGetProperty("min", out var minJson) && (minJson.ValueKind != JsonValueKind.Number || !minJson.TryGetInt32(out min) || min < 1))
            {
                errors.Add($"{at}.min: a whole number of lines, 1 or more");
            }

            if (source is not null && contains is not null && expected.Any(e => e.Source == source && e.Contains == contains))
            {
                errors.Add($"{at}: {source} containing \"{contains}\" is already expected");
            }
            else if (!string.IsNullOrEmpty(source) && !string.IsNullOrEmpty(contains))
            {
                expected.Add(new ExpectedError(source, contains, min, retractedBy));
            }
        }

        return expected;
    }

    /// <summary>
    /// A group's peers (decision 11): one host and at least one client, each keyed by its name, which steps' <c>"on"</c> give,
    /// with its role, its tier (clean, mirror, or for a client none: a bare peer with no framework, which loads nothing), its
    /// plugins entries and its config seeds. The host comes first.
    /// </summary>
    static List<PeerSpec> ParsePeers(JsonElement json, string baseDir, string? gameDir, List<string> errors)
    {
        var peers = new List<PeerSpec>();
        foreach (var p in json.ValueKind == JsonValueKind.Object ? json.EnumerateObject() : Enumerable.Empty<JsonProperty>())
        {
            string at = "peers." + p.Name;
            if (p.Value.ValueKind != JsonValueKind.Object || !Regex.IsMatch(p.Name, "^[A-Za-z0-9_-]+$"))
            {
                errors.Add($"{at}: a peer is named with letters, digits, _ and -, and is an object of {string.Join(", ", PeerFields)}");
                continue;
            }

            if (peers.FirstOrDefault(peer => peer.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)) is { } other)
            {
                errors.Add($"{at}: shares a Windows folder with peer \"{other.Name}\"; choose a different name");
                continue;
            }

            Unknown(p.Value, PeerFields, at, errors);
            string role = Str(p.Value, "role", at + ".role", errors) ?? "", tier = Str(p.Value, "mods", at + ".mods", errors) ?? DefaultTier;
            if (role is not (GroupRules.Host or GroupRules.Client))
            {
                errors.Add($"{at}.role: \"{role}\" is not a role (valid: {GroupRules.Host}, {GroupRules.Client})");
            }

            if (!PeerTiers.Contains(tier) || (tier == GroupRules.Bare && role == GroupRules.Host))
            {
                errors.Add($"{at}.mods: \"{tier}\" is not a tier this peer runs (valid: {string.Join(", ", PeerTiers)}; {GroupRules.Bare} only for a client, since the host carries the framework)");
            }

            var plugins = UniqueEntries(p.Value, "plugins", "a plugins entry is a string", (raw, entryAt) => Entry(raw, baseDir, gameDir, entryAt, errors), e => e.Location,
                StringComparer.OrdinalIgnoreCase, location => $"{location} is already a plugins entry", errors, at + ".");
            errors.AddRange(Profile.ContentErrors(plugins).Select(e => $"{at}.plugins: {e}"));
            var config = ParseConfig(p.Value, at + ".", Guids(tier, plugins, at + ".", errors), errors);
            if (tier == GroupRules.Bare && plugins.Count + config.Count > 0)
            {
                errors.Add($"{at}: a bare peer loads nothing, so it takes no plugins and no config");
            }

            bool headless = p.Value.TryGetProperty("headless", out var headlessJson) && headlessJson.ValueKind == JsonValueKind.True;
            if (headlessJson.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.True or JsonValueKind.False))
            {
                errors.Add($"{at}.headless: true or false");
            }
            else if (headless && (role != GroupRules.Client || tier == GroupRules.Bare))
            {
                errors.Add($"{at}.headless: only a framework client runs headless; the framework keeps a headless game from starting the game's own dedicated server");
            }

            string? spawnAt = null;
            if (p.Value.TryGetProperty("spawn_at", out var spawnJson))
            {
                string[] parts = { "faction", "airbase", "aircraft" };
                var values = spawnJson.ValueKind == JsonValueKind.Object
                    ? parts.Select(k => spawnJson.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null).ToList() : new();
                if (values.Count != 3 || values.Any(v => string.IsNullOrEmpty(v) || v!.Contains('|')) || spawnJson.EnumerateObject().Any(f => !parts.Contains(f.Name)))
                {
                    errors.Add($"{at}.spawn_at: {{ \"faction\": \"Primeva\", \"airbase\": \"Sandrift Airbase\", \"aircraft\": \"COIN\" }}, each a name");
                }
                else if (tier == GroupRules.Bare)
                {
                    errors.Add($"{at}.spawn_at: a bare peer loads nothing, so it can't join at an airbase");
                }
                else
                {
                    spawnAt = string.Join("|", values);
                }
            }

            if (p.Value.TryGetProperty("sortie", out var sortieJson))
            {
                if (sortieJson.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    errors.Add($"{at}.sortie: true or false");
                }
                else if (sortieJson.ValueKind == JsonValueKind.True && spawnAt is null)
                {
                    errors.Add($"{at}.sortie: a sortie starts from the airbase spawn_at names, so it needs one");
                }
                else if (sortieJson.ValueKind == JsonValueKind.True)
                {
                    spawnAt += "|" + Protocol.SpawnAtSortie;
                }
            }

            peers.Add(new PeerSpec(p.Name, role, tier, plugins, config, headless, spawnAt));
        }

        if (peers.Count(p => p.Role == GroupRules.Host) != 1 || peers.Count < 2)
        {
            errors.Add("peers: a group is one host and at least one client, each keyed by its name: { \"host\": { \"role\": \"host\", \"mods\": \"clean\" }, \"client\": { \"role\": \"client\", \"mods\": \"none\" } }");
        }

        return peers.OrderBy(p => p.Role != GroupRules.Host).ToList();
    }

    /// <summary>
    /// In clean the framework and the plugins entries are every plugin that loads, so a config GUID or content host none of them
    /// declares could never bind: their GUIDs, each content entry's host checked against them. Null in mirror and live, where
    /// the install's plugins load too and only the ready gate can ask.
    /// </summary>
    static List<string>? Guids(string tier, IReadOnlyList<PluginEntry> plugins, string at, List<string> errors)
    {
        var guids = tier == Profile.Clean
            ? plugins.Where(e => !e.IsContent).SelectMany(e => Profile.Declared(e.Location)).Select(p => p.Guid).Append(Protocol.PluginGuid).ToList()
            : null;
        foreach (var addon in plugins.Where(e => e.IsContent))
        {
            KnownGuid(addon.Host, $"{at}plugins: {addon.Source} host", guids, errors);
        }

        return guids;
    }

    /// <summary>The <c>"config"</c> seeds under <paramref name="owner"/> (the scenario, or a group's peer): <c>{ "&lt;guid&gt;": { "&lt;section&gt;": { "&lt;key&gt;": value } } }</c>.</summary>
    static List<ConfigSetting> ParseConfig(JsonElement owner, string at, IReadOnlyList<string>? guids, List<string> errors)
    {
        var config = new List<ConfigSetting>();
        foreach (var plugin in owner.TryGetProperty("config", out var configJson) ? Members(configJson, at + "config", errors) : Enumerable.Empty<JsonProperty>())
        {
            KnownGuid(plugin.Name, $"{at}config.{plugin.Name}", guids, errors);
            foreach (var section in Members(plugin.Value, $"{at}config.{plugin.Name}", errors))
            {
                foreach (var key in Members(section.Value, $"{at}config.{plugin.Name}.{section.Name}", errors))
                {
                    if (key.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                    {
                        string value = ArgText(key.Value);
                        ConfigSize([$"{CommandArgs.Guid}={plugin.Name}", $"{CommandArgs.Section}={section.Name}", $"{CommandArgs.Key}={key.Name}", $"{CommandArgs.Value}={value}"],
                            $"{at}config.{plugin.Name}.{section.Name}.{key.Name}", errors);
                        config.Add(new ConfigSetting(plugin.Name, section.Name, key.Name, value));
                    }
                    else
                    {
                        errors.Add($"{at}config.{plugin.Name}.{section.Name}.{key.Name}: a setting is a string, a number or true/false");
                    }
                }
            }
        }

        return config;
    }

    static void ConfigSize(IReadOnlyList<string> args, string at, List<string> errors)
    {
        if (Channel.SizeError(CommandNames.Config, [.. args, $"{CommandArgs.DryRun}=true"]) is { } error)
        {
            errors.Add($"{at}: dry run of {error}");
        }
    }

    /// <summary>Every name lint accepts, from the tables it checks against, for <c>no-agentic lint --list</c>.</summary>
    public static string List(string templatesDir)
    {
        var sb = new StringBuilder();
        void Line(string heading, IEnumerable<string> names) => sb.Append(heading).Append(": ").AppendJoin(", ", names).Append('\n');
        Line("Top-level fields", TopFields);
        Line("Rewired input source (launch flag)", new[] { "-rawinput by default", "--no-rawinput keeps the saved setting", "MCP no_rawinput=true" });
        Line("replay <run folder> (clean --seed run, replay.jsonl supplies at_step)", StepStamps.Acts.Select(a => $"act {a}").Prepend("fly").Prepend("mark"));
        Line("Launch staging (runs steps before handing the frozen scene to a person)", new[] { "--stage", "MCP launch stage=true" });
        Line($"  call-only {CommandNames.Handoff} arguments", CommandNames.CallArgs[CommandNames.Handoff]);
        Line($"Tiers (\"mods\", default {DefaultTier})", Tiers);
        Line("Expected errors (\"expected_errors\": [ { fields } ], min defaults to 1; use retracted_by instead for one optional error followed by its retraction)", ExpectedErrorFields);
        Line("Plugins entries", new[] { "a build folder", Installed + "<id>", Content + "<file> host=<guid> keys=<jsonKey>[,...]" });
        Line("Group (\"peers\": { \"<name>\": { fields } }, one host and at least one client; a step's \"on\" names its peer, the host by default; \"lag\": true or fields)",
            PeerFields.Append("on").Concat(LagFields));
        Line("  peer roles and tiers", new[] { GroupRules.Host, GroupRules.Client }.Concat(PeerTiers));
        Line("  client \"headless\": true (clean or mirror)", new[] { "no window, HUD markers or camera shake; --resolution sizes the host when every client is headless" });
        Line("  group act damage=<part|all> amount=<0..1>", new[] { "on=<framework client> asks the host to damage that client's named mission aircraft" });
        Line($"  group paths ({GroupRules.Net}.* on a framework peer, {GroupRules.PeerAlive} on a bare one)", GroupRules.NetPaths.Append(GroupRules.PeerAlive));
        Line("Mission templates", Names(templatesDir, MissionExtension).Split(", "));
        Line("Step kinds", StepKindNames);
        foreach (var (command, args) in CommandNames.StepArgs)
        {
            Line($"  {command} arguments", args);
        }

        Line("  act service=true (single player or host)", new[] { "resupply while parked near a friendly base" });
        Line("  respawn after leaving the aircraft (single player or host)", new[] { "airbase=<name> aircraft=<owned jsonKey>, waits for respawned" });
        Line("  ai unit=<UniqueName> idle route", new[] { "route=true points=x,z,alt_m;...", "route=false" });
        Line("  ai path on a helicopter (AttackHelo1, UtilityHelo1)", new[] { "path=<UniqueName> points=x,z,alt_m;... with no speed", "each point reached within 100 m, then a hover at the last" });
        Line($"  {CommandNames.Time} {CommandArgs.Scale}", new[] { CommandArgs.TimeScaleRange });
        Line($"  {CommandNames.Time} {CommandArgs.Lockstep}", new[] { CommandArgs.LockstepRange, "offline single player; holds after each advance until the next count or off (1x)" });
        Line("  fly fixed-wing mode=path", new[] { "agl_m=20..5000 throttle=0..1 (hdg_deg=0..360 or turn=left|right or x= z=)", "[bank_deg=1..85] [max_g=1.5..9] [floor_m=10..agl_m]" });
        Line("  fly fixed-wing mode=gun, the selected fixed forward gun's lead on a unit, never firing", new[] { "target=<UniqueName> throttle=0..1", "[bank_deg=1..85] [max_g=1.5..9] [floor_m=10..5000]" });
        Line("  fly helicopter", new[] { "mode=hold alt_agl_m= hdg_deg= [pitch_deg=]", "mode=hold alt_agl_m= (face= or x= z=)", "mode=takeoff alt_agl_m= hdg_deg=", "mode=land (nearest vertical point)", "mode=off" });
        Line($"  {CommandNames.Hangar} actions, exactly one a step ({CommandArgs.Weapon} with {CommandArgs.Station}), for a player with no aircraft", HangarRules.Actions);
        Line($"  {CommandNames.Input} actions, exactly one a step (a place is <x>,<y> in screen pixels, unit:<UniqueName>|unit:own for that unit's icon on the open full map, or a UI graphic's name, <Parent>/<name> or <name>[<n>])", new[] {
            $"{CommandArgs.Key}=<KeyCode[+KeyCode]> or {CommandArgs.Button}={string.Join("|", InputRules.Buttons)}, with {CommandArgs.Press}={string.Join("|", InputRules.Presses)}",
            $"{CommandArgs.Pointer}=<place>|{CommandArgs.ModeOff}", $"{CommandArgs.Drag}=<place> with {CommandArgs.From}=<place> and an optional {CommandArgs.Button}",
            $"{CommandArgs.Anchor}=<x>,<y> for a named UI pointer or drag end, {CommandArgs.FromAnchor}=<x>,<y> for a named UI drag start (rect fractions from 0 to 1, bottom left to top right)",
            $"{CommandArgs.Scroll}=<notches>", $"{CommandArgs.Text}=<characters> with optional {CommandArgs.Field}=<selected input field name>", $"a tap and a drag take {CommandArgs.Frames}=<count> or {CommandArgs.Seconds}=<sim seconds>",
            $"a {CommandArgs.Frames}= tap repeats with {CommandArgs.Taps}=<count> {CommandArgs.Gap}=<frames up between taps, 2 or more>; the step ends after the last tap's release" });
        Line($"  {CommandNames.ConfigMenu} {CommandArgs.Show} (Configuration Manager's window)", new[] { $"true, with optional {CommandArgs.Search}, {CommandArgs.Hover} (setting name) and {CommandArgs.Click} (an on/off setting's label: flips it as its toggle does)", "false" });
        Line($"  {CommandNames.Freeze} and {CommandNames.Unfreeze} (single player)", new[] { "a pair around a capture: time stands still between them and the scale before the freeze comes back at the unfreeze",
            "hold, for, within and timeout between them count wall seconds", $"{CommandNames.Time}, {CommandNames.Restart}, {StepKinds.Sleep} and {StepKinds.Slices} between them are refused" });
        Line($"  {CommandNames.Camera} modes, each with all of its arguments", CameraRules.Shapes.Select(m => m.Value.Length > 0 ? $"{m.Key} ({string.Join(" ", m.Value)}"
            + (m.Key == CommandArgs.ModeFree ? $", or {CommandArgs.LookAt} in place of {CommandArgs.HdgDeg} {CommandArgs.PitchDeg}" : "")
            + (CameraRules.Optional.TryGetValue(m.Key, out var o) ? $", optionally {string.Join(" ", o)}" : "") + ")" : m.Key));

        foreach (var (watch, modifiers) in WatchModifiers)
        {
            Line($"  {watch} modifiers", modifiers);
        }

        Line($"  {{ \"{StepKinds.Sleep}\": 3 }}", new[] { $"sim seconds above zero, up to {Format.Number(Protocol.MaxRunS)}" });
        Line($"  {StepKinds.Slices} fields (count a multiple of 4; label as a modifier)", SliceFields);
        Line("Conditions", ConditionKinds);
        Line("  path comparators", Comparators.Append("tol"));
        Line("  instead of a comparator", new[] { """{ "path": "contacts.S1.live", "missing": true }""" });
        Line("  event fields", new[] { "since" }.Concat(EventNames.Fields.Values.SelectMany(f => f)).Distinct());
        Line("  a number event field takes a number, or an object of one comparator", BoundKeys);
        Line("  log fields (since can name a mark before restart)", LogKeys.Skip(1));
        Line("  record fields (a path, an event's field since a mark with the event's filters, or a named value without its comparator)", RecordKeys);
        foreach (var (check, fields) in NamedCheckFields)
        {
            Line($"  {check} fields", fields);
        }

        foreach (var (value, fields) in NamedValueFields)
        {
            Line($"  {value} fields, and in a condition one path comparator", fields);
        }

        Line($"  {NamedChecks.OnMinusOff} {NamedChecks.Field} values", SliceFigures);

        Line($"  {NamedChecks.ShotValid} value", new[] { "the UniqueName an earlier analyze step named" });
        Line($"  {NamedChecks.Edge} values", NamedChecks.Edges);
        Line($"  {ScenarioChecks.Custom} fields (name: a public static Reading <name>(TraceRecord sample, ConditionScope scope, JsonElement args) of a \"checks\" file)", ScenarioChecks.Fields);
        Line($"Mod state paths (what a loaded plugin's public {SampleFields.AgenticState}() returns, of any type)", new[] { $"{SampleFields.Mods}.<guid>.<key>" });
        Line($"Paths ({SampleFields.AnyKey} is a spawn step's name under {SampleFields.ThreatsMissiles}, a mission unit's UniqueName under {SampleFields.Contacts},"
            + $" a watched UI name under {SampleFields.Ui}, an engine's index from 0 under {SampleFields.OwnEngines},"
            + $" a station's index from 0, the number act station= takes, under {SampleFields.OwnStations}, a launch number from 1 under {SampleFields.OwnMissiles})", SampleFields.All.Select(p => p + Kind(p)));
        Line($"Truth paths ({SampleFields.AnyKey} is an AI aircraft's UniqueName or {TruthFields.Own} for the player's own pilot under {TruthFields.AiList}, a mission unit's UniqueName"
            + $" under {TruthFields.UnitList}, a missile spawn step's name under {TruthFields.MissileList}, a launch number from 1 under {TruthFields.OwnMissileList}, a faction's name then a unit type under {TruthFields.FactionList}; a condition reads player paths or truth paths, never both, and a run records"
            + $" truth, the {EventNames.AiLaunch} event included, only when a step reads a truth path or waits on {EventNames.AiLaunch})", TruthFields.All.Select(p => p + Kind(p)));
        Line("Events", EventNames.Fields.Select(e => $"{e.Key} ({string.Join(", ", e.Value.Select(f => f + (EventNames.NumberFields.Contains(f) ? " (number)" : EventNames.BoolFields.Contains(f) ? " (boolean)" : "")
            + (EventNames.FieldChoices(e.Key, f) is { } values ? $" (one of {string.Join(" ", values)})" : "")))})"));
        Line("Spawn kinds", CommandArgs.SpawnKinds);
        Line($"Catalog kinds ({CommandArgs.KindHardpoints} takes {CommandArgs.Type}=<aircraft jsonKey>)", CommandArgs.CatalogKinds);
        Line($"Held actions (act {CommandArgs.Hold}=<action> {CommandArgs.Dir}=+|- {CommandArgs.Seconds}=<s>; an action a loaded mod adds holds by its Rewired name too)", ActRules.GameActions);
        Line($"Held axes (act {CommandArgs.Hold}=<axis> {CommandArgs.Value}=<-1..1> {CommandArgs.Seconds}=<s>)", ActRules.AxisActions);
        Line("Act targets (target=<UniqueName>[,<UniqueName>...] in order, or target=all:<kind>; every target needs a HUD marker)", CommandArgs.ActTargetKinds);
        return sb.ToString();

        static string Kind(string path) => SampleFields.Bools.Contains(path) || TruthFields.Bools.Contains(path) ? " (true/false)"
            : Choices(path) is { } values ? $" (one of {string.Join(" ", values)})"
            : SampleFields.Strings.Contains(path) || TruthFields.Strings.Contains(path) ? " (string)" : "";
    }

    /// <summary>
    /// What a step may refer to: mark labels for "since", missile spawn names, watched UI names (the header's and earlier
    /// watch steps'), unit names for contacts, act targets, ai and analyze (the mission's units and earlier spawns of
    /// aircraft, vehicles and ships), screenshot names, each used once, in clean the GUIDs of every plugin the run loads
    /// (null in mirror and live, where the install's plugins load too), the targets of earlier analyze steps for shot_valid, and the
    /// aircraft among the units, the only ones truth.ai lists. A restart clears spawns and analyses. Only log conditions
    /// can name marks from earlier missions.
    /// </summary>
    sealed record Earlier(List<string> Marks, List<string> Spawns, List<string> Ui, IReadOnlyList<string> Units, List<string> SpawnedUnits, List<string> Shots,
        IReadOnlyList<string>? Guids, List<string> Analyzed, IReadOnlyList<string> Aircraft, List<string> SpawnedAircraft)
    {
        public List<string> LogMarks { get; } = new();

        /// <summary>The group peer the steps run against; null in a single-player run.</summary>
        public PeerSpec? Peer { get; init; }
        public string? PlayerType { get; set; }
        public string? SelectedType { get; set; }

        /// <summary>A two-PC half (run --steam-mp or --join, lint --steam-mp): its sample carries the net group too.</summary>
        public bool Networked { get; init; }

        /// <summary>The mission's airbases and ships by name, which fly mode=land's target names, as earlier ship spawns do; null for one of the game's own missions, whose names lint can't read.</summary>
        public IReadOnlyList<string>? Landings { get; init; }
        public IReadOnlyList<string>? Airbases { get; init; }

        /// <summary>Earlier ship spawns' names, the spawns fly mode=land's target can name.</summary>
        public List<string> SpawnedShips { get; } = new();

        /// <summary>Earlier video steps' names, each a file under videos/ used once.</summary>
        public List<string> Videos { get; } = new();

        public HashSet<string> UiContainers { get; } = new();

        /// <summary>The scenario-local checks a custom condition may name, by name.</summary>
        public IReadOnlyDictionary<string, ScenarioCheck> Checks { get; init; } = new Dictionary<string, ScenarioCheck>();

        public bool Bare => Peer?.Bare == true;

        /// <summary>A step's valid fields, and in a group <c>on</c>.</summary>
        public string[] Fields(params string[] valid) => Peer is null ? valid : valid.Append("on").ToArray();

        public List<string> AllUnits => Units.Concat(SpawnedUnits).ToList();

        public List<string> AllAircraft => Aircraft.Concat(SpawnedAircraft).ToList();
    }

    /// <summary>A kind of name a step refers to, which the mission, the header or an earlier step must have made.</summary>
    enum Ref { Mark, Spawn, Ui, Unit, Aircraft, Analyzed, Engine, Landing }

    /// <summary>The keys own.engines writes: each engine's index, up to <see cref="Protocol.MaxEngines"/>.</summary>
    static readonly IReadOnlyList<string> EngineKeys = Enumerable.Range(0, Protocol.MaxEngines).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();

    /// <summary>Each <see cref="Ref"/>'s names so far, and the error for a name not among them ({0} the name, {1} the names).</summary>
    static readonly Dictionary<Ref, (Func<Earlier, IReadOnlyList<string>> Names, string Missing)> Refs = new()
    {
        [Ref.Mark] = (e => e.Marks, "no earlier mark step is labelled \"{0}\" (earlier marks: {1})"),
        [Ref.Spawn] = (e => e.Spawns, "no earlier missile spawn step is named \"{0}\" (earlier spawns: {1})"),
        [Ref.Ui] = (e => e.Ui, "\"{0}\" is not watched; list it in \"ui\" or an earlier watch step (watched: {1})"),
        [Ref.Unit] = (e => e.AllUnits, "no unit in the mission or an earlier spawn is named \"{0}\" (units by name: {1})"),
        [Ref.Aircraft] = (e => e.AllAircraft.Prepend(TruthFields.Own).ToList(), "no AI aircraft in the mission or an earlier aircraft spawn is named \"{0}\" (aircraft by name: {1})"),
        [Ref.Analyzed] = (e => e.Analyzed, "no earlier analyze step names \"{0}\" (analyzed: {1})"),
        [Ref.Landing] = (e => (e.Landings ?? Array.Empty<string>()).Concat(e.SpawnedShips).ToList(), "no airbase or ship in the mission or an earlier spawn is named \"{0}\" (by name: {1})"),
        [Ref.Engine] = (_ => EngineKeys, "an engine is keyed by its index, never \"{0}\" (keys: {1})"),
    };

    /// <summary><paramref name="name"/> when it is null or among <paramref name="kind"/>'s names so far; null, with an error at <paramref name="at"/>, otherwise.</summary>
    static string? Known(Ref kind, string? name, string at, List<string> errors, Earlier earlier)
    {
        var names = Refs[kind].Names(earlier);
        if (name is null || names.Contains(name))
        {
            return name;
        }

        errors.Add($"{at}: " + string.Format(CultureInfo.InvariantCulture, Refs[kind].Missing, name, names.Count > 0 ? string.Join(", ", names) : "none"));
        return null;
    }

    sealed class SleepCondition : Condition
    {
        public override Reading Read(TraceRecord sample, ConditionScope scope) => new(true, 0, "");
    }

    static Step? ParseStep(JsonElement s, string at, List<string> errors, Earlier earlier)
    {
        if (s.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{at}: a step is an object");
            return null;
        }

        var kinds = s.EnumerateObject().Select(p => p.Name).Where(StepKindNames.Contains).ToList();
        if (kinds.Count != 1)
        {
            errors.Add($"{at}: needs exactly one step kind (valid: {string.Join(", ", StepKindNames)})");
            Unknown(s, earlier.Fields(StepKindNames.Concat(WatchModifiers.Values.SelectMany(m => m)).Distinct().ToArray()), at, errors);
            return null;
        }

        string kind = kinds[0];
        var body = s.GetProperty(kind);
        if (earlier.Bare && kind is not (StepKinds.Wait or StepKinds.Log or StepKinds.Require or StepKinds.Check))
        {
            errors.Add($"{at}: a bare peer runs no command and records nothing; a step on it waits on, requires or checks its log or {GroupRules.PeerAlive}");
            return null;
        }

        if (StepKinds.IsCommand(kind))
        {
            return ParseCommand(kind, s, body, at, errors, earlier);
        }

        string label = Str(s, "label", $"{at}.label", errors) ?? "";
        if (kind == StepKinds.Slices)
        {
            return ParseSlices(s, body, label, at, errors, earlier);
        }

        Unknown(s, earlier.Fields(WatchModifiers[kind].Append(kind).ToArray()), at, errors);
        if (kind == StepKinds.Sleep)
        {
            double duration = Positive(body, $"{at}.{kind}", errors);
            if (duration > Protocol.MaxRunS)
            {
                errors.Add($"{at}.{kind}: sleep takes at most {Format.Number(Protocol.MaxRunS)} sim seconds");
                return null;
            }

            return new Step { Kind = kind, Label = label, Condition = new SleepCondition(), HoldS = Math.Max(0.001, duration) };
        }

        double Seconds(string key) => s.TryGetProperty(key, out var v) ? Positive(v, $"{at}.{key}", errors) : 0;
        if (kind is StepKinds.Wait or StepKinds.Log && !s.TryGetProperty("timeout", out _))
        {
            errors.Add($"{at}: a {kind} needs \"timeout\" (sim seconds)");
        }

        var condition = kind == StepKinds.Log
            ? LogPattern(body, $"{at}.log", errors) is { } pattern ? new LogCondition { Pattern = pattern, Source = Str(s, "source", $"{at}.source", errors) ?? "" } : null
            : kind == StepKinds.Record ? ParseRecord(body, $"{at}.record", errors, earlier)
            : ParseCondition(body, $"{at}.{kind}", errors, earlier);

        // A condition is read against one tier's records, samples or truth records, so it states which it reads.
        if (condition?.Paths.FirstOrDefault(TruthFields.IsTruthPath) is { } truth && condition.Paths.FirstOrDefault(p => !TruthFields.IsTruthPath(p)) is { } player)
        {
            errors.Add($"{at}.{kind}: reads a player-tier path ({player}) and a truth path ({truth}) together; a condition reads one tier, so split it into two steps");
        }

        return new Step
        {
            Kind = kind, Label = label.Length == 0 && condition is RecordCondition record ? record.Of : label, Condition = condition,
            DeadlineS = Seconds("timeout") + Seconds("within"), HoldS = Seconds("hold") + Seconds("for"),
        };
    }

    /// <summary>
    /// A slices step (decision 4): a setting, named as a config step names it, set to <c>on</c> and <c>off</c> in turn for
    /// <c>count</c> slices of <c>slice_s</c>, the <c>settle_s</c> after each flip discarded. The count is a multiple of 4, since
    /// the order on, off, off, on lands a steady drift on both sides alike. Its hold is the time it takes, which the timeout counts.
    /// </summary>
    static Step? ParseSlices(JsonElement s, JsonElement body, string label, string at, List<string> errors, Earlier earlier)
    {
        int before = errors.Count;
        Unknown(s, earlier.Fields(StepKinds.Slices, "label"), at, errors);
        at += "." + StepKinds.Slices;
        if (body.ValueKind != JsonValueKind.Object || SliceFields.Any(f => !body.TryGetProperty(f, out _)))
        {
            errors.Add($"{at}: needs every one of {string.Join(", ", SliceFields)}");
            return null;
        }

        Unknown(body, SliceFields, at, errors);
        var setting = new[] { CommandArgs.Guid, CommandArgs.Section, CommandArgs.Key }.Select(k => (Key: k, Value: Str(body, k, $"{at}.{k}", errors))).ToList();
        if (setting[0].Value is { } guid)
        {
            KnownGuid(guid, $"{at}.{CommandArgs.Guid}", earlier.Guids, errors);
        }

        string[] values = { ArgText(body.GetProperty(NamedChecks.On)), ArgText(body.GetProperty(NamedChecks.Off)) };
        var args = setting.Select(a => $"{a.Key}={a.Value}").ToList();
        foreach (string value in values)
        {
            ConfigSize([.. args, $"{CommandArgs.Value}={value}"], at, errors);
        }
        double count = Positive(body.GetProperty("count"), $"{at}.count", errors), slice = Positive(body.GetProperty("slice_s"), $"{at}.slice_s", errors);
        double settle = Positive(body.GetProperty("settle_s"), $"{at}.settle_s", errors, allowZero: true);
        if (count % 4 != 0)
        {
            errors.Add($"{at}.count: a multiple of 4, since the slices run on, off, off, on so that a steady drift lands on both sides alike");
        }

        int flips = Enumerable.Range(0, (int)count).Count(i => i == 0 || NamedChecks.SliceSide(i) != NamedChecks.SliceSide(i - 1));
        return errors.Count > before ? null : new Step
        {
            Kind = StepKinds.Slices, Label = label.Length > 0 ? label : $"{setting[2].Value} on={values[0]} off={values[1]}",
            Args = args, Slices = new SlicePlan(values[0], values[1], (int)count, slice, settle),
            HoldS = count * slice + flips * settle,
        };
    }

    /// <summary>
    /// A command step: the object of k=v arguments the plugin's command takes. A mark's label becomes valid for later
    /// <c>"since"</c>, and a spawn's name for later missile paths and filters.
    /// </summary>
    static Step? ParseCommand(string kind, JsonElement s, JsonElement body, string at, List<string> errors, Earlier earlier)
    {
        if (body.ValueKind == JsonValueKind.Object && CommandNames.Stamped.Contains(kind) && body.TryGetProperty(CommandArgs.AtStep, out var stamp))
        {
            string text = ArgText(stamp);
            if (StepStamps.Resolve(text, 0) is null)
            {
                errors.Add($"{at}.{kind}.{CommandArgs.AtStep}: {StepStamps.Valid}");
            }

            var fields = body.EnumerateObject().Where(p => p.Name != CommandArgs.AtStep).ToDictionary(p => p.Name, p => p.Value);
            if (StepStamps.Refusal(kind, fields.Keys) is { } stampRefused)
            {
                errors.Add($"{at}.{kind}.{CommandArgs.AtStep}: {stampRefused}");
            }

            if (ParseCommand(kind, s, JsonSerializer.SerializeToElement(fields), at, errors, earlier) is not { } step)
            {
                return null;
            }

            string[] stamped = [.. step.Args, $"{CommandArgs.AtStep}={text}"];
            if (Channel.SizeError(kind, stamped) is { } size)
            {
                errors.Add($"{at}.{kind}: {size}");
            }

            return step with { Args = stamped, Label = $"{step.Label} {CommandArgs.AtStep}={text}".TrimStart() };
        }

        var valid = CommandNames.StepArgs[kind];
        Unknown(s, earlier.Fields(kind), at, errors);
        if (earlier.Peer is { } peer && GroupRules.Refusal(peer.Role, kind) is { } refused)
        {
            errors.Add($"{at}.{kind}: {refused}");
        }

        if (body.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{at}.{kind}: needs an object of arguments (valid: {string.Join(", ", valid)})");
            return null;
        }

        Unknown(body, valid, $"{at}.{kind}", errors);
        var args = body.EnumerateObject().Select(p => p.Name + "=" + ArgText(p.Value)).ToList();
        if (kind != CommandNames.Config && Channel.SizeError(kind, args) is { } error)
        {
            errors.Add($"{at}.{error}");
        }

        if (kind == CommandNames.Time && body.TryGetProperty(CommandArgs.Lockstep, out var count))
        {
            if (body.TryGetProperty(CommandArgs.Scale, out _) || (count.ValueKind == JsonValueKind.String ? count.GetString() != CommandArgs.ModeOff
                : count.ValueKind != JsonValueKind.Number || CommandArgs.LockstepSteps(count.GetRawText()) is null))
            {
                errors.Add($"{at}.time.lockstep: {CommandArgs.LockstepRange}");
            }
        }
        else if (kind == CommandNames.Time && (!body.TryGetProperty(CommandArgs.Scale, out var scale) || scale.ValueKind != JsonValueKind.Number
            || !CommandArgs.TryTimeScale(scale.GetRawText(), out _)))
        {
            errors.Add($"{at}.time.scale: {CommandArgs.TimeScaleRange}");
        }

        if (kind == CommandNames.Config)
        {
            ConfigSize(args, $"{at}.{kind}", errors);
            foreach (var required in new[] { CommandArgs.Guid, CommandArgs.Section, CommandArgs.Key })
            {
                if (Str(body, required, $"{at}.config.{required}", errors) is null)
                {
                    errors.Add($"{at}.config: needs \"{required}\"");
                }
            }

            // A value may be a string, a number or true/false, so its presence is checked apart from the strings above.
            if (!body.TryGetProperty(CommandArgs.Value, out _))
            {
                errors.Add($"{at}.config: needs \"{CommandArgs.Value}\" (a config step sets a setting; read one with no-agentic call config)");
            }

            if (body.TryGetProperty(CommandArgs.Guid, out var guid) && guid.ValueKind == JsonValueKind.String)
            {
                KnownGuid(guid.GetString()!, $"{at}.config.guid", earlier.Guids, errors);
            }
        }

        if (kind == CommandNames.Catalog
            && CommandArgs.CatalogArgsError(Str(body, CommandArgs.Kind, $"{at}.catalog.kind", errors), body.TryGetProperty(CommandArgs.Type, out _)) is { } wrongCatalog)
        {
            errors.Add($"{at}.catalog: {wrongCatalog}");
        }

        // Watched names key ui paths (ui.<name>.count) and named checks; screenshot names are files, used once.
        if (kind == CommandNames.Watch)
        {
            bool container = body.TryGetProperty(CommandArgs.UiContainer, out _);
            bool graphic = body.TryGetProperty(CommandArgs.Ui, out _);
            if (container == graphic)
            {
                errors.Add($"{at}.watch: takes {CommandArgs.Ui} or {CommandArgs.UiContainer}, not both");
            }
            else
            {
                string key = container ? CommandArgs.UiContainer : CommandArgs.Ui;
                if (Str(body, key, $"{at}.watch.{key}", errors) is { } names)
                {
                    foreach (var watched in names.Split(',').Select(n => n.Trim()))
                    {
                        if (UiName(watched, $"{at}.watch.{key}", errors) is not { } ok)
                        {
                            continue;
                        }

                        if (!earlier.Ui.Contains(ok))
                        {
                            earlier.Ui.Add(ok);
                            if (container)
                            {
                                earlier.UiContainers.Add(ok);
                            }
                        }
                        else if (container != earlier.UiContainers.Contains(ok))
                        {
                            errors.Add($"{at}.watch.{key}: \"{ok}\" is already watched with {(container ? CommandArgs.Ui : CommandArgs.UiContainer)}");
                        }
                    }
                }
            }

            if (body.TryGetProperty(CommandArgs.AbsentOk, out var absent) && absent.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                errors.Add($"{at}.watch.{CommandArgs.AbsentOk}: takes true or false");
            }
        }

        if (kind == CommandNames.Screenshot)
        {
            if (body.TryGetProperty(CommandArgs.HideChat, out var hideChat) && hideChat.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                errors.Add($"{at}.screenshot.{CommandArgs.HideChat}: takes true or false");
            }
            if (Str(body, CommandArgs.Name, $"{at}.screenshot.name", errors) is not { } shot || !Regex.IsMatch(shot, "^[A-Za-z0-9_-]+$"))
            {
                errors.Add($"{at}.screenshot: needs a \"name\" of letters, digits, _ and - (it names shots/<name>.png)");
            }
            else if (earlier.Shots.FirstOrDefault(s => s.Equals(shot, StringComparison.OrdinalIgnoreCase)) is { } taken)
            {
                errors.Add($"{at}.screenshot.name: an earlier screenshot step is already named \"{taken}\" (Windows file names ignore case)");
            }
            else
            {
                earlier.Shots.Add(shot);
            }
        }

        if (kind == CommandNames.Video)
        {
            if (VideoRules.ArgsError(body.EnumerateObject().GroupBy(p => p.Name).ToDictionary(g => g.Key, g => ArgText(g.First().Value))) is { } wrong)
            {
                errors.Add($"{at}.video: {wrong}");
            }
            else if (earlier.Videos.FirstOrDefault(v => v.Equals(Str(body, CommandArgs.Name, $"{at}.video.name", errors), StringComparison.OrdinalIgnoreCase)) is { } taken)
            {
                errors.Add($"{at}.video.name: an earlier video step is already named \"{taken}\" (Windows file names ignore case)");
            }
            else
            {
                earlier.Videos.Add(Str(body, CommandArgs.Name, $"{at}.video.name", errors)!);
            }
        }

        if (kind == CommandNames.Mark)
        {
            if (Str(body, CommandArgs.Label, $"{at}.mark.label", errors) is { Length: > 0 } label)
            {
                earlier.Marks.Add(label);
                earlier.LogMarks.Add(label);
            }
            else
            {
                errors.Add($"{at}.mark: needs a \"label\"");
            }
        }

        if (kind == CommandNames.Spawn)
        {
            if (body.TryGetProperty(CommandArgs.NearestSea, out var sea)
                && (sea.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                    || !body.TryGetProperty(CommandArgs.Kind, out var ship) || ship.ValueKind != JsonValueKind.String || !ship.ValueEquals(CommandArgs.KindShip)))
                errors.Add($"{at}.spawn: nearest_sea takes true or false for kind=ship; leave it out for other kinds");
            if (body.TryGetProperty(CommandArgs.AirDefence, out var defence)
                && (defence.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                    || !body.TryGetProperty(CommandArgs.Kind, out var defended) || defended.ValueKind != JsonValueKind.String || !defended.ValueEquals(CommandArgs.KindShip)))
                errors.Add($"{at}.spawn: air_defence takes true or false for kind=ship; leave it out for other kinds");
            if (body.TryGetProperty(CommandArgs.HoldFire, out var held)
                && (held.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                    || !body.TryGetProperty(CommandArgs.Kind, out var spawnedKind) || spawnedKind.ValueKind != JsonValueKind.String || !spawnedKind.ValueEquals(CommandArgs.KindAircraft)))
                errors.Add($"{at}.spawn: hold_fire takes true or false for kind=aircraft; leave it out for other kinds");
            if (body.TryGetProperty(CommandArgs.Livery, out var paint)
                && (paint.ValueKind != JsonValueKind.String
                    || !body.TryGetProperty(CommandArgs.Kind, out var paintedKind) || paintedKind.ValueKind != JsonValueKind.String || !paintedKind.ValueEquals(CommandArgs.KindAircraft)))
                errors.Add($"{at}.spawn: livery takes a livery name for kind=aircraft; leave it out for other kinds");
            if (body.TryGetProperty(CommandArgs.Kind, out var guided) && guided.ValueKind == JsonValueKind.String && guided.ValueEquals(CommandArgs.KindMissile))
                UnitName(body, CommandArgs.Guide, $"{at}.spawn", errors, earlier);
            SpawnName(body, at, errors, earlier);
        }

        if (kind == CommandNames.Act)
        {
            ActTarget(body, at, errors, earlier);
            if (earlier.Peer is { Role: GroupRules.Client, SpawnAt: not null } && body.TryGetProperty(CommandArgs.Damage, out _))
                errors.Add($"{at}.act: client damage needs a named mission slot, not spawn_at");
        }

        if (kind == CommandNames.Ai)
        {
            AiStep(body, at, errors, earlier);
        }

        if (kind == CommandNames.Fly)
        {
            string? mode = Str(body, CommandArgs.Mode, $"{at}.fly.{CommandArgs.Mode}", errors);
            if (FlightRules.ArgsError(mode, body.EnumerateObject().Select(p => p.Name)) is { } wrong)
            {
                errors.Add($"{at}.fly: {wrong}");
            }
            else if (earlier.PlayerType == "QuadVTOL1" && mode != CommandArgs.ModeOff)
            {
                errors.Add($"{at}.fly: {FlightRules.TiltwingError}");
            }
            else if (earlier.PlayerType is "Fighter1" or "Multirole1" or "CAS1" or "SmallFighter1" or "trainer"
                or "VTOLTrainer1" or "COIN" or "FastBomber1" or "Darkreach" or "EW1"
                && body.TryGetProperty(CommandArgs.AltAglM, out _))
            {
                errors.Add($"{at}.fly: alt_agl_m requires a helicopter");
            }
            else if (earlier.PlayerType is "AttackHelo1" or "UtilityHelo1"
                && FlightRules.HelicopterError(mode, body.TryGetProperty(CommandArgs.AltAglM, out _),
                    body.TryGetProperty(CommandArgs.Target, out _)) is { } refusal)
            {
                errors.Add($"{at}.fly: {refusal}");
            }

            if (mode == CommandArgs.ModeLand)
            {
                string? landAt = Str(body, CommandArgs.Target, $"{at}.fly.{CommandArgs.Target}", errors);
                if (earlier.Landings is not null)
                {
                    Known(Ref.Landing, landAt, $"{at}.fly.{CommandArgs.Target}", errors, earlier);
                }
            }
            else
            {
                UnitName(body, CommandArgs.Target, $"{at}.fly", errors, earlier);
                UnitName(body, CommandArgs.Face, $"{at}.fly", errors, earlier);
            }
        }

        if (kind is CommandNames.Fly or CommandNames.Spawn)
        {
            var fields = body.EnumerateObject().ToLookup(p => p.Name).ToDictionary(g => g.Key, g => ArgText(g.First().Value));
            if (ActRules.PoseError(fields) is { } poseError)
            {
                errors.Add($"{at}.{kind}: {poseError}");
            }

            if (kind == CommandNames.Spawn && fields.GetValueOrDefault(CommandArgs.Kind) is { } spawnKind && CommandArgs.SpawnKinds.Contains(spawnKind)
                && ActRules.SpawnArgsError(spawnKind, fields) is { } spawnError)
            {
                errors.Add($"{at}.spawn: {spawnError}");
            }

            if (kind == CommandNames.Fly && (fields.GetValueOrDefault(CommandArgs.Mode) is CommandArgs.ModePath or CommandArgs.ModeGun
                ? FlightPath.Parse(fields, out _) : FlightRules.FaceError(fields) ?? FlightRules.ThrottleRampError(fields)) is { } numbersError)
            {
                errors.Add($"{at}.fly: {numbersError}");
            }
        }

        if (kind == CommandNames.Analyze)
        {
            if (UnitName(body, CommandArgs.Target, $"{at}.analyze", errors, earlier) is { } analyzed)
            {
                earlier.Analyzed.Add(analyzed);
            }
            else if (!body.TryGetProperty(CommandArgs.Target, out _))
            {
                errors.Add($"{at}.analyze: needs \"{CommandArgs.Target}\", the UniqueName of the unit the planned shot is at");
            }
        }

        if (kind == CommandNames.Input && body.EnumerateObject().Any(p => p.Name is CommandArgs.Key or CommandArgs.Button or CommandArgs.Drag)
            || kind == CommandNames.Act && body.TryGetProperty(CommandArgs.Click, out _))
        {
            earlier.PlayerType = null;
            earlier.SelectedType = null;
        }

        if (kind == CommandNames.Track)
        {
            if (CommandArgs.TrackArgsError(body.EnumerateObject().GroupBy(p => p.Name).ToDictionary(g => g.Key, g => ArgText(g.First().Value))) is { } wrongTrack)
            {
                errors.Add($"{at}.track: {wrongTrack}");
            }
            else
            {
                UnitName(body, CommandArgs.Unit, $"{at}.track", errors, earlier);
                UnitName(body, CommandArgs.Release, $"{at}.track", errors, earlier);
            }
        }

        if (kind == CommandNames.Hangar)
        {
            if (HangarRules.ArgsError(body.EnumerateObject().GroupBy(p => p.Name).ToDictionary(g => g.Key, g => ArgText(g.First().Value))) is { } wrongHangar)
            {
                errors.Add($"{at}.hangar: {wrongHangar}");
            }
            else if (body.TryGetProperty(CommandArgs.Select, out var selected))
            {
                earlier.SelectedType = ArgText(selected);
            }
            else if (body.TryGetProperty(CommandArgs.FlyNow, out _))
            {
                earlier.PlayerType = earlier.SelectedType;
                earlier.SelectedType = null;
            }
            else if (body.TryGetProperty(CommandArgs.Open, out _) || body.TryGetProperty(CommandArgs.Close, out _))
            {
                earlier.PlayerType = null;
                earlier.SelectedType = null;
            }
        }

        if (kind == CommandNames.Input
            && InputRules.ArgsError(body.EnumerateObject().GroupBy(p => p.Name).ToDictionary(g => g.Key, g => ArgText(g.First().Value))) is { } wrongInput)
        {
            errors.Add($"{at}.{CommandNames.Input}: {wrongInput}");
        }

        if (kind == CommandNames.ConfigMenu
            && CommandArgs.ConfigMenuArgsError(body.EnumerateObject().GroupBy(p => p.Name).ToDictionary(g => g.Key, g => ArgText(g.First().Value))) is { } wrongMenu)
        {
            errors.Add($"{at}.{CommandNames.ConfigMenu}: {wrongMenu}");
        }

        if (kind == CommandNames.Camera)
        {
            if (CameraRules.ArgsError(body.EnumerateObject().GroupBy(p => p.Name).ToDictionary(g => g.Key, g => ArgText(g.First().Value))) is { } wrong)
            {
                errors.Add($"{at}.camera: {wrong}");
            }

            if (body.TryGetProperty(CommandArgs.Target, out var subject)
                && !(subject.ValueKind == JsonValueKind.String && (subject.GetString() == CommandArgs.Own || CameraRules.TypeAtFaction(subject.GetString()!) is not null)))
            {
                UnitName(body, CommandArgs.Target, $"{at}.camera", errors, earlier);
            }

            if (body.TryGetProperty(CommandArgs.LookAt, out var looked)
                && !(looked.ValueKind == JsonValueKind.String && (looked.GetString() == CommandArgs.Own || CameraRules.TypeAtFaction(looked.GetString()!) is not null)))
            {
                UnitName(body, CommandArgs.LookAt, $"{at}.camera", errors, earlier);
            }
        }

        if (kind == CommandNames.Respawn)
        {
            foreach (var key in valid)
            {
                var name = Str(body, key, $"{at}.respawn.{key}", errors);
                if (string.IsNullOrWhiteSpace(name))
                    errors.Add($"{at}.respawn.{key}: needs a nonempty name");
                else if (key == CommandArgs.Airbase && earlier.Airbases != null && !earlier.Airbases.Contains(name))
                    errors.Add($"{at}.respawn.airbase: no airbase named {name} in the mission");
                else if (key == CommandArgs.Aircraft)
                {
                    earlier.PlayerType = name;
                    earlier.SelectedType = null;
                }
            }
        }

        if (kind == CommandNames.Restart)
        {
            earlier.Marks.Clear();
            earlier.Spawns.Clear();
            earlier.SpawnedUnits.Clear();
            earlier.SpawnedAircraft.Clear();
            earlier.SpawnedShips.Clear();
            earlier.Analyzed.Clear();
        }

        return new Step { Kind = kind, Label = string.Join(" ", args), Args = args };
    }

    /// <summary>
    /// Why an observer (<see cref="Scenario.Observe"/>) can't run <paramref name="step"/>, or null when it can: a command that
    /// flies, fires, spawns from, weighs or looks through the player's aircraft, a restart (it waits for mission_ready, which needs one),
    /// or a condition on the player's aircraft, its contacts, threats or flight, or on an event bound to it, which would only
    /// wait out its timeout.
    /// </summary>
    internal static string? ObserverRefusal(Step step)
    {
        string? Arg(string key) => step.Args.FirstOrDefault(a => a.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..];
        string[] ownPaths = { SampleFields.Own + ".", SampleFields.Contacts + ".", SampleFields.Threats + ".", SampleFields.Fly + ".", $"{TruthFields.AiList}.{TruthFields.Own}.", TruthFields.SeenByEnemyPath, TruthFields.OwnMissileList + "." };
        return step.Kind is CommandNames.Fly or CommandNames.Spawn or CommandNames.Analyze or CommandNames.Respawn or CommandNames.Restart or CommandNames.Mass
            || step.Kind == CommandNames.Act && Arg(CommandArgs.Click) is null && Arg(CommandArgs.Map) is null
            || step.Kind == CommandNames.Camera && (Arg(CommandArgs.Target) == CommandArgs.Own || Arg(CommandArgs.LookAt) == CommandArgs.Own || Arg(CommandArgs.Mode) is CommandArgs.ModeGame or CommandArgs.ModeCockpit)
            || step.Kind == CommandNames.Ai && Arg(CommandArgs.Target) == CommandArgs.Own
            ? $"{string.Join(" ", step.Args.Prepend(step.Kind))} needs the player's aircraft, and an observer has none"
            : step.Condition?.Paths.FirstOrDefault(p => ownPaths.Any(o => p.StartsWith(o, StringComparison.Ordinal)) || p == $"{TruthFields.AiList}.{TruthFields.NearestRangeM}") is { } path
            ? $"{path} reads the player's aircraft, and an observer has none"
            : step.Condition?.Events.FirstOrDefault(e => EventNames.Subscribed.Contains(e) || e is EventNames.MissionReady or EventNames.Respawned or EventNames.RespawnFailed or EventNames.Mass) is { } bound
            ? $"{bound} is an event on the player's aircraft, and an observer has none"
            : null;
    }

    /// <summary>
    /// Why <paramref name="step"/> can't run where it stands against a freeze, or null; <paramref name="frozenAt"/> is the open
    /// freeze's step, kept up to date. A freeze nests in none, an unfreeze ends one, and between them time would change the
    /// scale unfreeze puts back, a restart reloads the mission onto sim time, and slices count sim seconds.
    /// </summary>
    internal static string? FreezeError(Step step, string at, ref string? frozenAt)
    {
        string? open = frozenAt;
        frozenAt = step.Kind == CommandNames.Freeze ? open ?? at : step.Kind == CommandNames.Unfreeze ? null : open;
        return step.Kind switch
        {
            CommandNames.Freeze when open is not null => $"{at}: a freeze inside the freeze at {open}; unfreeze first",
            CommandNames.Unfreeze when open is null => $"{at}: an unfreeze with no freeze before it",
            CommandNames.Time or CommandNames.Restart or StepKinds.Sleep or StepKinds.Slices when open is not null =>
                $"{at}: {step.Kind} is refused while the freeze at {open} holds sim time; unfreeze before it",
            CommandNames.Input when open is not null && step.Args.Any(a => a.StartsWith(CommandArgs.Seconds + "=", StringComparison.Ordinal)) =>
                $"{at}: an input timed in seconds is refused while the freeze at {open} holds sim time, since it would never let go; time it in frames or unfreeze before it",
            _ => null,
        };
    }

    /// <summary>
    /// An observer who took an aircraft through the aircraft menu can't restart: the mission would reload to the faction screen,
    /// and a restart waits for mission_ready, which needs the player's aircraft.
    /// </summary>
    static string? RestartRefusal(Step step) =>
        step.Kind == CommandNames.Restart ? "restart reloads the mission to the faction screen, where an observer has no aircraft for mission_ready to wait on" : null;

    /// <summary>
    /// A spawn's kind decides what its name keys: a missile's <c>threats.missiles.&lt;name&gt;</c> and the missile filters, a
    /// unit's <c>contacts.&lt;name&gt;</c> and <c>act target=</c>, as a mission UniqueName. Either way one path segment, used
    /// once, never own (the player), and a unit's not a name the mission already places.
    /// </summary>
    static void SpawnName(JsonElement body, string at, List<string> errors, Earlier earlier)
    {
        string kind = Str(body, CommandArgs.Kind, $"{at}.spawn.kind", errors) ?? "";
        if (!CommandArgs.SpawnKinds.Contains(kind))
        {
            errors.Add($"{at}.spawn.kind: \"{kind}\" is not a kind (valid: {string.Join(", ", CommandArgs.SpawnKinds)})");
            return;
        }

        if (Str(body, CommandArgs.Name, $"{at}.spawn.name", errors) is not { } name)
        {
            return;
        }

        if (!Regex.IsMatch(name, "^[A-Za-z0-9_-]+$"))
        {
            errors.Add($"{at}.spawn.name: \"{name}\" names a path segment, so letters, digits, _ and - only");
        }
        else if (name == CommandArgs.Own)
        {
            errors.Add($"{at}.spawn.name: \"{name}\" means the player (in ai and spawn targets and truth.ai); pick another");
        }
        else if (earlier.Spawns.Contains(name) || earlier.SpawnedUnits.Contains(name))
        {
            errors.Add($"{at}.spawn.name: an earlier spawn step is already named \"{name}\"");
        }
        else if (earlier.Units.Contains(name))
        {
            errors.Add($"{at}.spawn.name: the mission already places a unit named \"{name}\"");
        }
        else
        {
            (kind == CommandArgs.KindMissile ? earlier.Spawns : earlier.SpawnedUnits).Add(name);
            if (kind == CommandArgs.KindAircraft)
            {
                earlier.SpawnedAircraft.Add(name);
            }

            if (kind == CommandArgs.KindShip)
            {
                earlier.SpawnedShips.Add(name);
            }
        }
    }

    /// <summary>An act step does one thing or holds an input (<see cref="ActRules"/>); <c>eject</c> is <c>true</c>, and targets name known units in order or all of a HUD-marked kind.</summary>
    static void ActTarget(JsonElement body, string at, List<string> errors, Earlier earlier)
    {
        if (ActRules.ArgsError(body.EnumerateObject().GroupBy(p => p.Name).ToDictionary(g => g.Key, g => ArgText(g.First().Value))) is { } wrong)
        {
            errors.Add($"{at}.act: {wrong}");
        }

        foreach (var action in new[] { CommandArgs.Eject, CommandArgs.Rearm, CommandArgs.Service })
        {
            if (body.TryGetProperty(action, out var flag) && flag.ValueKind != JsonValueKind.True)
                errors.Add($"{at}.act.{action}: is true (\"{action}\": true)");
        }

        if ((earlier.Peer is not null || earlier.Networked) && body.TryGetProperty(CommandArgs.Rearm, out _))
            errors.Add($"{at}.act.rearm: requires offline single player");

        if (Str(body, CommandArgs.Target, $"{at}.act.target", errors) is { } target)
        {
            if (CommandArgs.ParseActTargets(target, out var names, out _) is { } wrongTarget)
            {
                errors.Add($"{at}.act.target: {wrongTarget}");
            }
            else
            {
                foreach (var name in names)
                {
                    Known(Ref.Unit, name, $"{at}.act.target", errors, earlier);
                }
            }
        }
    }

    /// <summary>
    /// An ai step: pin with target, path with points, or release, each naming a mission unit or an earlier unit spawn (the
    /// game refuses one that isn't a fixed-wing AI aircraft, or a helicopter for a path), a target that is also <c>own</c>, and points that read as points.
    /// </summary>
    static void AiStep(JsonElement body, string at, List<string> errors, Earlier earlier)
    {
        if (AiRules.ArgsError(body.EnumerateObject().GroupBy(p => p.Name).ToDictionary(g => g.Key, g => ArgText(g.First().Value))) is { } wrong)
        {
            errors.Add($"{at}.ai: {wrong}");
            return;
        }

        if (body.TryGetProperty(CommandArgs.Route, out _))
        {
            Known(Ref.Aircraft, Str(body, CommandArgs.Unit, $"{at}.ai.unit", errors), $"{at}.ai.unit", errors, earlier);
            return;
        }

        foreach (var key in new[] { CommandArgs.Pin, CommandArgs.Path, CommandArgs.Release, CommandArgs.Unit })
        {
            if (UnitName(body, key, $"{at}.ai", errors, earlier) is { } unit && key == CommandArgs.Unit
                && earlier.Peer is not null && body.TryGetProperty(CommandArgs.Damage, out _) && !earlier.AllAircraft.Contains(unit))
                errors.Add($"{at}.ai.unit: damage needs an AI aircraft; for a player's aircraft use act damage on the client or host that flies it");
        }

        if (body.TryGetProperty(CommandArgs.Target, out var target) && body.TryGetProperty(CommandArgs.Fire, out _))
        {
            foreach (string name in ArgText(target).Split(','))
                if (name != CommandArgs.Own) Known(Ref.Unit, name, $"{at}.ai.target", errors, earlier);
        }
        else if (body.TryGetProperty(CommandArgs.Target, out target) && !(target.ValueKind == JsonValueKind.String && target.GetString() == CommandArgs.Own))
        {
            UnitName(body, CommandArgs.Target, $"{at}.ai", errors, earlier);
        }

        if (Str(body, CommandArgs.Points, $"{at}.ai.{CommandArgs.Points}", errors) is { } points && AiRules.ParsePoints(points, out string why) is null)
        {
            errors.Add($"{at}.ai.{CommandArgs.Points}: {why}");
        }
    }

    /// <summary>The string under <paramref name="key"/> when it names a mission unit or an earlier unit spawn; null, with an error unless absent, otherwise.</summary>
    static string? UnitName(JsonElement body, string key, string at, List<string> errors, Earlier earlier) =>
        Known(Ref.Unit, Str(body, key, $"{at}.{key}", errors), $"{at}.{key}", errors, earlier);

    static Condition? ParseCondition(JsonElement c, string at, List<string> errors, Earlier earlier)
    {
        if (c.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{at}: a condition is an object such as {{ \"path\": \"own.alt_msl_m\", \"near\": 3000, \"tol\": 50 }}");
            return null;
        }

        var kinds = ConditionKinds.Where(k => c.TryGetProperty(k, out _)).ToList();
        if (kinds.Count != 1)
        {
            errors.Add($"{at}: needs exactly one of {string.Join(", ", ConditionKinds)}");
            Unknown(c, FieldKeys.Concat(ConditionKinds).Concat(LogKeys).Distinct().ToArray(), at, errors);
            return null;
        }

        string kind = kinds[0];
        var body = c.GetProperty(kind);
        if (earlier.Bare && kind is not ("path" or "log" or "all" or "any" or "not"))
        {
            errors.Add($"{at}: a bare peer's trace holds its player.log and {GroupRules.PeerAlive} alone, so only log and path conditions read it");
            return null;
        }

        switch (kind)
        {
            case "path":
                return ParseField(c, at, errors, earlier);
            case "event":
                return ParseEvent(c, at, errors, earlier);
            case "log":
                Unknown(c, LogKeys, at, errors);
                var pattern = LogPattern(body, $"{at}.log", errors);
                string source = Str(c, "source", $"{at}.source", errors) ?? "";
                string? since = Since(c, at, errors, earlier with { Marks = earlier.LogMarks });
                return pattern is null ? null : new LogCondition { Pattern = pattern, Source = source, Since = since };
            case "not":
                Unknown(c, new[] { kind }, at, errors);
                return ParseCondition(body, $"{at}.not", errors, earlier) is { } inner ? new NotCondition(inner) : null;
            case NamedChecks.ShotValid:
                Unknown(c, new[] { kind }, at, errors);
                return Known(Ref.Analyzed, Str(c, kind, $"{at}.{kind}", errors), $"{at}.{kind}", errors, earlier) is { } shot ? new ShotValidCondition { Target = shot } : null;
            case var named when NamedCheckFields.ContainsKey(named):
                return ParseNamedCheck(kind, c, body, at, errors, earlier);
            case var value when NamedValueFields.ContainsKey(value):
                Unknown(c, new[] { kind }, at, errors);
                return ParseNamedValue(kind, body, at, errors, earlier, record: false);
            case ScenarioChecks.Custom:
                Unknown(c, new[] { kind }, at, errors);
                return ScenarioChecks.Parse(body, $"{at}.{kind}", earlier.Checks, errors);
            default:
                Unknown(c, new[] { kind }, at, errors);
                var parts = Items(body, $"{at}.{kind}", errors).Select((p, i) => ParseCondition(p, $"{at}.{kind}[{i}]", errors, earlier)).ToList();
                if (parts.Count == 0)
                {
                    errors.Add($"{at}.{kind}: needs at least one condition");
                }

                var parsed = parts.OfType<Condition>().ToList();
                return parts.Count == 0 || parsed.Count < parts.Count ? null
                    : kind == "all" ? new AllCondition(parsed) : new AnyCondition(parsed);
        }
    }

    /// <summary>
    /// A named check: <c>{ "visible": "&lt;ui&gt;", "with_text": true | "&lt;text&gt;" }</c> or <c>"with_text_contains": "&lt;part&gt;"</c>, or <c>ui_points_at</c> and
    /// <c>ui_on_edge</c> over an object of fields. The UI name must be watched and a missile an earlier spawn's name.
    /// </summary>
    static Condition? ParseNamedCheck(string kind, JsonElement c, JsonElement body, string at, List<string> errors, Earlier earlier)
    {
        int before = errors.Count;
        var fields = NamedCheckFields[kind];
        JsonElement args = c;
        if (kind == NamedChecks.Visible)
        {
            Unknown(c, fields, at, errors);
        }
        else if (body.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{at}.{kind}: needs an object of fields (valid: {string.Join(", ", fields)})");
            return null;
        }
        else
        {
            Unknown(c, new[] { kind }, at, errors);
            Unknown(body, fields, $"{at}.{kind}", errors);
            args = body;
            at = $"{at}.{kind}";
        }

        // A ui that isn't a string already has its error from Str.
        string key = kind == NamedChecks.Visible ? kind : NamedChecks.Ui;
        string? ui = Str(args, key, $"{at}.{key}", errors);
        if (ui is null && !args.TryGetProperty(key, out _))
        {
            errors.Add($"{at}: needs \"{key}\", a watched UI name");
        }
        else
        {
            Known(Ref.Ui, ui, at, errors, earlier);
            if (kind != NamedChecks.Visible && ui is not null && earlier.UiContainers.Contains(ui))
            {
                errors.Add($"{at}: \"{ui}\" is watched for child text, not position");
            }
        }

        string? missile = Str(args, NamedChecks.Missile, $"{at}.{NamedChecks.Missile}", errors);
        Known(Ref.Spawn, missile, $"{at}.{NamedChecks.Missile}", errors, earlier);

        switch (kind)
        {
            case NamedChecks.Visible:
                string? text = null;
                if (c.TryGetProperty(NamedChecks.WithText, out var with))
                {
                    text = with.ValueKind switch { JsonValueKind.True => "", JsonValueKind.False => null, JsonValueKind.String => with.GetString(), _ => null };

                    // "" stands for any text inside VisibleCondition, so as a value it would check the opposite of a blank label.
                    if (with.ValueKind is not (JsonValueKind.True or JsonValueKind.False or JsonValueKind.String) || (with.ValueKind == JsonValueKind.String && text!.Length == 0))
                    {
                        errors.Add($"{at}.{NamedChecks.WithText}: true for any text, or the text itself (\"\" is no text; a blank label is"
                            + $" {{ \"all\": [ {{ \"visible\": \"{ui}\" }}, {{ \"not\": {{ \"visible\": \"{ui}\", \"with_text\": true }} }} ] }})");
                    }
                }

                string? part = null;
                if (c.TryGetProperty(NamedChecks.WithTextContains, out var contains))
                {
                    part = contains.ValueKind == JsonValueKind.String ? contains.GetString() : null;
                    if (string.IsNullOrEmpty(part))
                    {
                        errors.Add($"{at}.{NamedChecks.WithTextContains}: the part of the text to find, a string that is not empty");
                    }
                    else if (c.TryGetProperty(NamedChecks.WithText, out _))
                    {
                        errors.Add($"{at}: takes {NamedChecks.WithText} or {NamedChecks.WithTextContains}, not both");
                    }
                }

                return errors.Count > before ? null : new VisibleCondition { Ui = ui!, WithText = text, WithTextContains = part };
            case NamedChecks.UiPointsAt:
                double tol = args.TryGetProperty(NamedChecks.TolDeg, out var tolJson) ? Positive(tolJson, $"{at}.{NamedChecks.TolDeg}", errors) : 0;
                if (tol == 0 && !args.TryGetProperty(NamedChecks.TolDeg, out _))
                {
                    errors.Add($"{at}: needs \"{NamedChecks.TolDeg}\"");
                }

                return errors.Count > before ? null : new PointsAtCondition { Ui = ui!, Missile = missile, TolDeg = tol };
            default:
                string edge = Str(args, NamedChecks.Edge, $"{at}.{NamedChecks.Edge}", errors) ?? "";
                if (missile is null)
                {
                    errors.Add($"{at}: needs \"{NamedChecks.Missile}\", the spawn whose instance should sit on the edge");
                }

                if (!NamedChecks.Edges.Contains(edge))
                {
                    errors.Add($"{at}.{NamedChecks.Edge}: \"{edge}\" is not an edge (valid: {string.Join(", ", NamedChecks.Edges)})");
                }

                return errors.Count > before ? null : new OnEdgeCondition { Ui = ui!, Missile = missile!, Edge = edge };
        }
    }

    /// <summary>
    /// A named value: log_value's match (a regex with a group around the number), source and since, or on_minus_off's field (a
    /// frames figure) and since, or change's number path and since; a condition adds exactly one comparator, which a record
    /// step takes none of. A record of any, and on_minus_off and change anywhere, needs since: from the step's own start no line
    /// or slice would have come yet, and nothing would have moved.
    /// </summary>
    static NamedValue? ParseNamedValue(string kind, JsonElement body, string at, List<string> errors, Earlier earlier, bool record)
    {
        at += "." + kind;
        var fields = NamedValueFields[kind];
        if (body.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"{at}: needs an object of fields (valid: {string.Join(", ", fields)})");
            return null;
        }

        int before = errors.Count;
        Unknown(body, record ? fields : fields.Concat(FieldKeys.Skip(1)).ToArray(), at, errors);
        var bound = record ? null : Bound(body, kind, "", at, errors, errors.Count);
        string? since = Since(body, at, errors, earlier), source = Str(body, "source", $"{at}.source", errors);
        if ((record || kind is NamedChecks.OnMinusOff or NamedChecks.Change or NamedChecks.Max) && !body.TryGetProperty("since", out _))
        {
            errors.Add($"{at}: needs \"since\", the mark it counts from");
        }

        if (kind == NamedChecks.OnMinusOff)
        {
            string? field = Str(body, NamedChecks.Field, $"{at}.{NamedChecks.Field}", errors);
            if (!SliceFigures.Contains(field))
            {
                errors.Add($"{at}.{NamedChecks.Field}: \"{field}\" is not a frames figure (valid: {string.Join(", ", SliceFigures)})");
            }

            return errors.Count > before ? null : new OnMinusOffCondition { Field = field!, Since = since, Bound = bound };
        }

        if (kind is NamedChecks.Change or NamedChecks.Max)
        {
            string? path = Str(body, "path", $"{at}.path", errors);
            string catalogPath = path is null ? "" : CatalogPath(path, at, errors, earlier);
            if (path is null)
            {
                errors.Add($"{at}: needs \"path\", a number path");
            }
            else if (SampleFields.Bools.Contains(catalogPath) || TruthFields.Bools.Contains(catalogPath) || SampleFields.Strings.Contains(catalogPath) || TruthFields.Strings.Contains(catalogPath)
                || GroupRules.NetStrings.Contains(catalogPath) || catalogPath == GroupRules.PeerAlive)
            {
                errors.Add($"{at}.path: {path} is not a number, so it has no {kind}");
            }

            return errors.Count > before ? null
                : kind == NamedChecks.Max ? new MaxCondition { Path = path!, Since = since, Bound = bound } : new ChangeCondition { Path = path!, Since = since, Bound = bound };
        }

        var pattern = body.TryGetProperty(NamedChecks.Match, out var match) ? LogPattern(match, $"{at}.{NamedChecks.Match}", errors) : null;
        if (!body.TryGetProperty(NamedChecks.Match, out _) || pattern?.GetGroupNumbers().Length < 2)
        {
            errors.Add($"{at}.{NamedChecks.Match}: needs a regex with a group, ( ), around the number");
        }

        return errors.Count > before ? null : new LogValueCondition { Pattern = pattern!, Source = source ?? "", Since = since, Bound = bound };
    }

    static Condition? ParseField(JsonElement c, string at, List<string> errors, Earlier earlier)
    {
        int before = errors.Count;
        bool testsMissing = c.TryGetProperty("missing", out var missing);
        Unknown(c, testsMissing ? new[] { "path", "missing" } : FieldKeys, at, errors);
        string? path = Str(c, "path", $"{at}.path", errors);
        string catalogPath = path is null ? "" : CatalogPath(path, at, errors, earlier);
        if (testsMissing)
        {
            if (missing.ValueKind != JsonValueKind.True)
            {
                errors.Add($"{at}.missing: expected true");
            }

            return errors.Count > before ? null : new MissingCondition(path!);
        }

        return Bound(c, path ?? "", catalogPath, at, errors, before);
    }

    /// <summary>
    /// The comparator of a field condition on <paramref name="path"/>, or of a named value (its name, no catalog path, so a
    /// number): exactly one of eq, lt, gt, between and near with tol, its bound of the type and among the values the path takes.
    /// Null when any error came after <paramref name="before"/>; the type is judged only when none came before it.
    /// </summary>
    static FieldCondition? Bound(JsonElement c, string path, string catalogPath, string at, List<string> errors, int before)
    {
        var ops = Comparators.Where(o => c.TryGetProperty(o, out _)).ToList();
        if (ops.Count != 1)
        {
            errors.Add($"{at}: needs exactly one comparator (valid: {string.Join(", ", Comparators)})");
            return null;
        }

        var op = Enum.Parse<Comparator>(ops[0], ignoreCase: true);
        var value = c.GetProperty(ops[0]);
        bool hasTol = c.TryGetProperty("tol", out var tol);
        if (hasTol != (op == Comparator.Near))
        {
            errors.Add($"{at}: \"tol\" goes with \"near\" and only with it");
        }

        object bound = 0.0;
        double high = 0;
        if (op == Comparator.Between)
        {
            var range = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().ToList() : new List<JsonElement>();
            if (range.Count != 2 || range.Any(r => r.ValueKind != JsonValueKind.Number) || range[0].GetDouble() > range[1].GetDouble())
            {
                errors.Add($"{at}.between: needs [low, high], two numbers with low <= high");
            }
            else
            {
                bound = range[0].GetDouble();
                high = range[1].GetDouble();
            }
        }
        else if (TraceFile.Scalar(value) is { } scalar && (scalar is double || op == Comparator.Eq))
        {
            bound = scalar;
        }
        else
        {
            errors.Add($"{at}.{ops[0]}: needs a number{(op == Comparator.Eq ? ", a string or true/false" : "")}");
        }

        // A bound of the wrong type, or a string outside the path's values, can never match, so a check on it would FAIL after
        // the boot for a scenario typo.
        bool isBool = SampleFields.Bools.Contains(catalogPath) || TruthFields.Bools.Contains(catalogPath) || catalogPath == GroupRules.PeerAlive;
        bool isString = SampleFields.Strings.Contains(catalogPath) || TruthFields.Strings.Contains(catalogPath) || GroupRules.NetStrings.Contains(catalogPath);
        bool fits = catalogPath == SampleFields.Mods || (isBool ? op == Comparator.Eq && bound is bool : isString ? op == Comparator.Eq && bound is string : bound is double);
        if (errors.Count == before && !fits)
        {
            errors.Add($"{at}: {path} is {(isBool ? "true or false, so it takes \"eq\": true or false" : isString ? "a string, so it takes \"eq\" with a string" : "a number, so its bound is a number")}");
        }
        else if (errors.Count == before && bound is string text && Choices(catalogPath) is { } values && !values.Contains(text))
        {
            errors.Add($"{at}.eq: {path} is one of {string.Join(", ", values)}, never \"{text}\"");
        }

        double tolerance = hasTol && op == Comparator.Near ? Positive(tol, $"{at}.tol", errors, allowZero: true) : 0;
        return errors.Count > before ? null : new FieldCondition { Path = path, Op = op, Value = bound, Tol = tolerance, High = high };
    }

    /// <summary>
    /// The catalog path <paramref name="path"/> reads: itself, or for a keyed item its path with <see cref="SampleFields.AnyKey"/>
    /// for the key, which must be an earlier spawn's name under threats.missiles, a mission unit's UniqueName under contacts,
    /// an aircraft's or own under truth.ai (the truth block lists aircraft only), a watched name under ui, a station's index from 0
    /// under own.stations, or a launch number under own.missiles or truth.own_missiles. A truth path is checked
    /// against the truth catalog. Empty, with an error, when unknown.
    /// </summary>
    static string CatalogPath(string path, string at, List<string> errors, Earlier earlier)
    {
        var catalog = earlier.Bare ? new[] { GroupRules.PeerAlive } : TruthFields.IsTruthPath(path) ? TruthFields.All
            : earlier.Peer is not null || earlier.Networked ? SampleFields.All.Concat(GroupRules.NetPaths).ToList() : SampleFields.All;
        if (catalog.Contains(path) && !path.Split('.').Contains(SampleFields.AnyKey))
        {
            return path;
        }

        if (GroupRules.NetPaths.Contains(path))
        {
            errors.Add($"{at}.path: unknown path \"{path}\" here; {path} requires a framework peer in a loopback group, --steam-mp or --join");
            return "";
        }

        // A faction's name and a unit type's jsonKey key the faction block; a built-in mission's are unknown to lint, so neither is checked.
        if (TruthFields.IsTruthPath(path) && path.Split('.') is [_, TruthFields.Factions, { Length: > 0 }, TruthFields.Supply or SampleFields.Alive, { Length: > 0 }] parts)
        {
            string factionTemplate = $"{TruthFields.FactionList}.{SampleFields.AnyKey}.{parts[3]}.{SampleFields.AnyKey}";
            if (parts[2] == SampleFields.AnyKey || parts[4] == SampleFields.AnyKey)
            {
                errors.Add($"{at}.path: {KeyPlaceholderError(path, factionTemplate, catalog)}");
                return "";
            }

            return factionTemplate;
        }

        // A mod's AgenticState() is the mod's to shape, so any path under mods reads; the ready gate asks which plugins have one.
        if (!earlier.Bare && path.StartsWith(SampleFields.Mods + ".", StringComparison.Ordinal))
        {
            return SampleFields.Mods;
        }

        var keyed = new (string List, Ref? Names)[]
        {
            (SampleFields.ThreatsMissiles, Ref.Spawn), (SampleFields.Contacts, Ref.Unit), (SampleFields.Ui, Ref.Ui), (SampleFields.OwnEngines, Ref.Engine),
            (SampleFields.OwnStations, null), (SampleFields.OwnMissiles, null), (TruthFields.AiList, Ref.Aircraft), (TruthFields.UnitList, Ref.Unit), (TruthFields.MissileList, Ref.Spawn),
            (TruthFields.OwnMissileList, null),
        };
        var (list, names) = keyed.FirstOrDefault(k => path.StartsWith(k.List + ".", StringComparison.Ordinal));
        if (list is null)
        {
            errors.Add($"{at}.path: unknown path \"{path}\" (valid: {string.Join(", ", catalog)})");
            return "";
        }

        // The key may hold dots (a UniqueName can), so a known key is matched whole before the path is split at a dot.
        var keys = names is { } kind ? Refs[kind].Names(earlier) : Array.Empty<string>();
        string rest = path[(list.Length + 1)..];
        string key = keys.FirstOrDefault(k => rest.StartsWith(k + ".", StringComparison.Ordinal)) ?? rest.Split('.')[0];
        string template = rest.Length <= key.Length ? "" : $"{list}.{SampleFields.AnyKey}.{rest[(key.Length + 1)..]}";
        if (!catalog.Contains(template))
        {
            errors.Add($"{at}.path: unknown path \"{path}\" (valid: {string.Join(", ", catalog)})");
            return "";
        }

        if (key == SampleFields.AnyKey && !keys.Contains(key))
        {
            errors.Add($"{at}.path: {KeyPlaceholderError(path, template, catalog)}");
            return "";
        }

        if (names is { } known)
        {
            Known(known, key, $"{at}.path", errors, earlier);
        }
        else if (list == SampleFields.OwnStations)
        {
            if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || key != index.ToString(CultureInfo.InvariantCulture))
            {
                errors.Add($"{at}.path: a station is keyed by its index from 0, the number act station= takes, never \"{key}\"");
            }
        }
        else if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int launch) || launch < 1 || key != launch.ToString(CultureInfo.InvariantCulture))
        {
            errors.Add($"{at}.path: an own missile is keyed by its launch number, 1 for the player's first in the mission, never \"{key}\"");
        }

        return template;
    }

    /// <summary>What a run reads in place of each <see cref="SampleFields.AnyKey"/> in a catalog path, by the path up to it.</summary>
    static readonly Dictionary<string, string> KeyNames = new()
    {
        [SampleFields.ThreatsMissiles] = "<spawn name>", [SampleFields.Contacts] = "<unit name>", [SampleFields.Ui] = "<watched name>",
        [SampleFields.OwnEngines] = "<engine index>", [SampleFields.OwnStations] = "<station index>", [SampleFields.OwnMissiles] = "<launch number>", [TruthFields.AiList] = "<aircraft name>",
        [TruthFields.UnitList] = "<unit name>", [TruthFields.MissileList] = "<spawn name>", [TruthFields.OwnMissileList] = "<launch number>", [TruthFields.FactionList] = "<faction>",
        [$"{TruthFields.FactionList}.{SampleFields.AnyKey}.{TruthFields.Supply}"] = "<unit type>",
        [$"{TruthFields.FactionList}.{SampleFields.AnyKey}.{SampleFields.Alive}"] = "<unit type>",
    };

    /// <summary>
    /// A path written as the catalog lists it, with <see cref="SampleFields.AnyKey"/> for a key no step declared: a run reads each
    /// item under its own key and never a key named *, so the error names the key to write and the list's count where it has one.
    /// </summary>
    static string KeyPlaceholderError(string path, string template, IReadOnlyList<string> catalog)
    {
        var parts = path.Split('.');
        var listed = template.Split('.');
        var keyed = parts.Select((part, i) => part == SampleFields.AnyKey && listed[i] == SampleFields.AnyKey ? KeyNames[string.Join(".", listed[..i])] : part);
        string count = $"{string.Join(".", listed.TakeWhile(part => part != SampleFields.AnyKey))}.{SampleFields.Count}";
        return $"\"{path}\" reads no item: * stands for a key in the catalog, and a run reads {string.Join(".", keyed)}"
            + (catalog.Contains(count) ? $" (or {count} for how many there are)" : "");
    }

    /// <summary>
    /// A record step's body: <c>{ "path": "&lt;path&gt;" }</c>, a sample or truth path read on the next record of its tier, or
    /// <c>{ "event": "&lt;name&gt;", "field": "&lt;field&gt;", "since": "&lt;mark&gt;" }</c> with the event's filters, that field of the
    /// latest matching event since the mark. An event record needs its mark: from the step's own start no event would have come yet.
    /// </summary>
    static RecordCondition? ParseRecord(JsonElement c, string at, List<string> errors, Earlier earlier)
    {
        if (NamedValueFields.Keys.FirstOrDefault(k => c.ValueKind == JsonValueKind.Object && c.TryGetProperty(k, out _)) is { } named)
        {
            Unknown(c, new[] { named }, at, errors);
            return ParseNamedValue(named, c.GetProperty(named), at, errors, earlier, record: true) is { } value ? new RecordCondition { Named = value } : null;
        }

        bool hasPath = c.ValueKind == JsonValueKind.Object && c.TryGetProperty("path", out _);
        if (c.ValueKind != JsonValueKind.Object || hasPath == c.TryGetProperty("event", out _))
        {
            errors.Add($"{at}: needs {{ \"path\": \"<path>\" }} or {{ \"event\": \"<name>\", \"field\": \"<field>\", \"since\": \"<mark>\" }},"
                + $" or a named value's fields, without a comparator ({string.Join(", ", NamedValueFields.Keys)})");
            return null;
        }

        if (hasPath)
        {
            Unknown(c, new[] { "path" }, at, errors);
            return Str(c, "path", $"{at}.path", errors) is { } path && CatalogPath(path, at, errors, earlier).Length > 0 ? new RecordCondition { Path = path } : null;
        }

        string? field = Str(c, "field", $"{at}.field", errors);
        if (!c.TryGetProperty("since", out _))
        {
            errors.Add($"{at}: an event record needs \"since\", the mark it counts from");
        }

        if (ParseEvent(c, at, errors, earlier, "field") is not { } e)
        {
            return null;
        }

        if (field is null || !EventNames.Fields[e.Name].Contains(field))
        {
            errors.Add($"{at}.field: \"{field}\" is not a field of {e.Name} (fields: {string.Join(", ", EventNames.Fields[e.Name])})");
            return null;
        }

        return new RecordCondition { Event = e, Field = field };
    }

    /// <summary>The fixed values a string path takes, of either tier; null for a free string.</summary>
    static string[]? Choices(string catalogPath) =>
        SampleFields.Choices.TryGetValue(catalogPath, out var values) || TruthFields.Choices.TryGetValue(catalogPath, out values) ? values : null;

    static EventCondition? ParseEvent(JsonElement c, string at, List<string> errors, Earlier earlier, string? extraKey = null)
    {
        string name = Str(c, "event", $"{at}.event", errors) ?? "";
        if (!EventNames.Fields.TryGetValue(name, out var fields))
        {
            errors.Add($"{at}.event: unknown event \"{name}\" (valid: {string.Join(", ", EventNames.Fields.Keys)})");
            return null;
        }

        int before = errors.Count;
        Unknown(c, fields.Concat(new[] { "event", "since", extraKey }).OfType<string>().ToArray(), at, errors);
        var filters = new Dictionary<string, object>();
        foreach (var field in fields.Where(f => c.TryGetProperty(f, out _)))
        {
            // A number field may compare instead: { "lt": n }, { "gt": n } or { "between": [low, high] }.
            bool number = EventNames.NumberFields.Contains(field);
            if (number && c.GetProperty(field).ValueKind == JsonValueKind.Object)
            {
                if (NumberBoundOf(c.GetProperty(field), $"{at}.{field}", errors) is { } bound)
                {
                    filters[field] = bound;
                }

                continue;
            }

            // A filter of the wrong type, a string outside the field's values, or a missile no spawn named can never equal the
            // trace's value, so the check would FAIL after the boot.
            bool boolean = EventNames.BoolFields.Contains(field);
            if (TraceFile.Scalar(c.GetProperty(field)) is not { } value || (number ? value is not double : boolean ? value is not bool : value is not string))
            {
                errors.Add($"{at}.{field}: {field} is {(number ? "a number" : boolean ? "a boolean" : "a string")}");
            }
            else if (EventNames.FieldChoices(name, field) is { } values && !values.Contains((string)value))
            {
                errors.Add($"{at}.{field}: {field} is one of {string.Join(", ", values)}, never \"{value}\"");
            }
            else if (field != EventFields.Missile || Known(Ref.Spawn, (string)value, $"{at}.{field}", errors, earlier) is not null)
            {
                filters[field] = value;
            }
        }

        string? since = Since(c, at, errors, earlier);
        return errors.Count > before ? null : new EventCondition { Name = name, Filters = filters, Since = since };
    }

    static readonly string[] BoundKeys = { "lt", "gt", "between" };

    /// <summary>A number field's comparing filter: exactly one of lt or gt with a number, or between with [low, high].</summary>
    static NumberBound? NumberBoundOf(JsonElement body, string at, List<string> errors)
    {
        var keys = body.EnumerateObject().Select(p => p.Name).ToList();
        var value = keys.Count == 1 && BoundKeys.Contains(keys[0]) ? body.GetProperty(keys[0]) : default;
        var range = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().ToList() : new List<JsonElement>();
        NumberBound? bound = keys is ["between"]
            ? range.Count == 2 && range.All(r => r.ValueKind == JsonValueKind.Number) && range[0].GetDouble() <= range[1].GetDouble()
                ? new NumberBound(Comparator.Between, range[0].GetDouble(), range[1].GetDouble()) : null
            : value.ValueKind == JsonValueKind.Number ? new NumberBound(keys[0] == "lt" ? Comparator.Lt : Comparator.Gt, value.GetDouble()) : null;
        if (bound is null)
        {
            errors.Add($"{at}: a number, or exactly one of {{ \"lt\": n }}, {{ \"gt\": n }} or {{ \"between\": [low, high] }}");
        }

        return bound;
    }

    static Regex? LogPattern(JsonElement v, string at, List<string> errors)
    {
        if (v.ValueKind != JsonValueKind.String)
        {
            errors.Add($"{at}: needs a regex string");
            return null;
        }

        try
        {
            return new Regex(v.GetString()!, RegexOptions.CultureInvariant);
        }
        catch (ArgumentException e)
        {
            errors.Add($"{at}: not a valid regex: {e.Message}");
            return null;
        }
    }

    /// <summary><c>"since"</c> names the label of an earlier mark step; anything else could never open the window.</summary>
    static string? Since(JsonElement c, string at, List<string> errors, Earlier earlier) =>
        Known(Ref.Mark, Str(c, "since", $"{at}.since", errors), $"{at}.since", errors, earlier);

    /// <summary>
    /// A plugins entry (decision 9), resolved: a build folder, or a DLL standing for the folder it sits in, against
    /// <paramref name="baseDir"/>; <c>installed:&lt;id&gt;</c> among the install's folders (<see cref="Profile.Installed"/>); or
    /// <c>content:&lt;file&gt; host=&lt;guid&gt; keys=&lt;jsonKey&gt;[,...]</c>, the file against <paramref name="baseDir"/>.
    /// </summary>
    static PluginEntry? Entry(string raw, string baseDir, string? gameDir, string at, List<string> errors)
    {
        if (raw.StartsWith(Installed, StringComparison.Ordinal))
        {
            var installed = gameDir is null ? new() : Profile.Installed(gameDir);
            if (installed.FirstOrDefault(i => i.Id == raw[Installed.Length..]).Folder is { } found)
            {
                // The ready gate looks for plugins loaded from the folder, so one with none would read as a broken build.
                if (Profile.Declared(found).Count > 0)
                {
                    return new PluginEntry(raw, found, Installed: true);
                }

                errors.Add($"{at}: {raw} holds no BepInEx plugin, so it is a content addon: name its file as {Content}<file> host=<guid> keys=<jsonKey>[,...]");
                return null;
            }

            errors.Add(gameDir is null ? $"{at}: no Nuclear Option install was found to look \"{raw}\" up in; pass --game-dir"
                : $"{at}: no folder in BepInEx/plugins or disabledPlugins has the id \"{raw[Installed.Length..]}\" (installed: {string.Join(", ", installed.Select(i => i.Id))})");
            return null;
        }

        if (raw.StartsWith(Content, StringComparison.Ordinal))
        {
            var content = Regex.Match(raw, $"^{Content}(?<file>.+) host=(?<host>\\S+) keys=(?<keys>[^\\s,]+(,[^\\s,]+)*)$");
            string file = Path.GetFullPath(Path.Combine(baseDir, content.Groups["file"].Value));
            if (content.Success && File.Exists(file))
            {
                return new PluginEntry(file, file, Host: content.Groups["host"].Value, Keys: content.Groups["keys"].Value.Split(','));
            }

            errors.Add(content.Success ? $"{at}: no file {file}" : $"{at}: a content entry is \"{Content}<file> host=<guid> keys=<jsonKey>[,...]\"");
            return null;
        }

        string full = Path.GetFullPath(Path.Combine(baseDir, raw));
        bool dll = full.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        string folder = dll ? Path.GetDirectoryName(full)! : full.TrimEnd('\\', '/');
        string? why = raw.Contains(':') && !Path.IsPathRooted(raw) ? $"{at}: \"{raw}\" is not a build folder, {Installed}<id> or {Content}<file> host=<guid> keys=<jsonKey>[,...]"
            : dll && !File.Exists(full) ? $"{at}: no file {full} (build the mod first)"
            : !Directory.Exists(folder) || Directory.GetFiles(folder, "*.dll").Length == 0 ? $"{at}: no .dll in {folder} (build the mod first)" : null;
        if (why is not null)
        {
            errors.Add(why);
            return null;
        }

        return new PluginEntry(folder, folder);
    }

    /// <summary>
    /// live runs the install as it is, so only what BepInEx/plugins holds loads there: an installed folder, or a content file
    /// already under it, which the ready gate checks in place (nothing copied). A build folder or another content file would
    /// have to be copied into the install, and a disabled folder moved.
    /// </summary>
    static void LiveErrors(string tier, IEnumerable<PluginEntry> plugins, string? gameDir, List<string> errors)
    {
        foreach (var entry in plugins.Where(_ => tier == Profile.Live))
        {
            bool enabled = entry.Location.StartsWith(Path.Combine(gameDir ?? "", "BepInEx", "plugins") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            if (!entry.Installed && !(entry.IsContent && enabled))
            {
                errors.Add($"plugins: {entry.Source} can't load in live, which runs the install as it is: "
                    + (entry.IsContent ? "name the addon's installed file under BepInEx/plugins, or use mirror" : "install it (`Build.ps1 -Install`) or use mirror"));
            }
            else if (!enabled)
            {
                errors.Add($"plugins: {entry.Source} is in disabledPlugins, which live doesn't load: enable it, or use mirror (smoke without --live)");
            }
        }
    }

    /// <summary>A command argument or seeded setting as BepInEx and the plugin read it: numbers round-trip, true/false lower case.</summary>
    static string ArgText(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Number => v.GetDouble().ToString("R", CultureInfo.InvariantCulture),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => v.ToString(),
    };

    /// <summary>A GameObject name to watch: it becomes a path segment and travels in a comma-separated list, so no dot and no comma.</summary>
    static string? UiName(string name, string at, List<string> errors)
    {
        if (InputRules.NthGraphic(name).Nth is not null)
        {
            errors.Add($"{at}: \"{name}\" ends in a count, which picks one graphic only for an input place or act click: watch the name without it, since a watch reads every graphic of the name");
            return null;
        }

        if (name.Length > 0 && !name.Contains('.') && !name.Contains(','))
        {
            return name;
        }

        errors.Add($"{at}: \"{name}\" is not a UI name this build can watch: a GameObject name, not empty, without a dot or a comma");
        return null;
    }

    /// <summary>A config GUID or content host must be a plugin the run loads, when lint knows them all (<paramref name="guids"/>, in clean).</summary>
    static void KnownGuid(string guid, string at, IReadOnlyList<string>? guids, List<string> errors)
    {
        if (Profile.GuidError(guid) is { } why)
        {
            errors.Add($"{at}: {why}");
        }
        else if (guids is not null && !guids.Contains(guid))
        {
            errors.Add($"{at}: no plugin in this clean run has the GUID \"{guid}\" (plugins: {string.Join(", ", guids)})");
        }
    }

    /// <summary>A top-level list of strings, each read by <paramref name="read"/> (null once it has added its error) and listed once by its <paramref name="key"/>.</summary>
    static List<T> UniqueEntries<T>(JsonElement root, string field, string notString, Func<string, string, T?> read, Func<T, string> key, StringComparer same,
        Func<string, string> twice, List<string> errors, string prefix = "") where T : class
    {
        var found = new List<T>();
        if (!root.TryGetProperty(field, out var json))
        {
            return found;
        }

        int i = 0;
        foreach (var entry in Items(json, prefix + field, errors))
        {
            string at = $"{prefix}{field}[{i++}]";
            if (entry.ValueKind != JsonValueKind.String)
            {
                errors.Add($"{at}: {notString}");
            }
            else if (read(entry.GetString()!, at) is { } value)
            {
                if (found.Select(key).Contains(key(value), same))
                {
                    errors.Add($"{at}: {twice(key(value))}");
                }
                else
                {
                    found.Add(value);
                }
            }
        }

        return found;
    }

    static IEnumerable<JsonProperty> Members(JsonElement v, string at, List<string> errors)
    {
        if (v.ValueKind == JsonValueKind.Object)
        {
            return v.EnumerateObject();
        }

        errors.Add($"{at}: needs an object (config is {{ \"<guid>\": {{ \"<section>\": {{ \"<key>\": value }} }} }})");
        return Enumerable.Empty<JsonProperty>();
    }

    static void DuplicateFields(JsonElement value, string at, List<string> errors)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>();
            string owner = at == "" ? "scenario" : at;
            foreach (var field in value.EnumerateObject())
            {
                string name;
                try { name = field.Name; }
                catch (InvalidOperationException)
                {
                    errors.Add($"{owner}: invalid Unicode in field name");
                    continue;
                }

                if (!names.Add(name))
                {
                    errors.Add($"{owner}: duplicate field \"{name}\"");
                }

                DuplicateFields(field.Value, at == "" ? name : $"{at}.{name}", errors);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            int i = 0;
            foreach (var item in value.EnumerateArray())
            {
                DuplicateFields(item, $"{at}[{i++}]", errors);
            }
        }
    }

    static void Unknown(JsonElement obj, string[] valid, string at, List<string> errors)
    {
        foreach (var p in obj.EnumerateObject().Where(p => !valid.Contains(p.Name)))
        {
            errors.Add($"{(at.Length > 0 ? at + ": " : "")}unknown field \"{p.Name}\" ({(valid.Length > 0 ? "valid: " + string.Join(", ", valid) : "it takes none")})");
        }
    }

    static string? Str(JsonElement obj, string key, string at, List<string> errors)
    {
        if (!obj.TryGetProperty(key, out var v))
        {
            return null;
        }

        if (v.ValueKind == JsonValueKind.String)
        {
            return v.GetString();
        }

        errors.Add($"{at}: needs a string");
        return null;
    }

    static IEnumerable<JsonElement> Items(JsonElement v, string at, List<string> errors)
    {
        if (v.ValueKind == JsonValueKind.Array)
        {
            return v.EnumerateArray();
        }

        errors.Add($"{at}: needs a list");
        return Enumerable.Empty<JsonElement>();
    }

    static double Positive(JsonElement v, string at, List<string> errors, bool allowZero = false)
    {
        if (v.ValueKind == JsonValueKind.Number && (v.GetDouble() > 0 || (allowZero && v.GetDouble() == 0)))
        {
            return v.GetDouble();
        }

        errors.Add($"{at}: needs a number above zero{(allowZero ? " or zero" : "")}");
        return 0;
    }

    static string Names(string dir, string extension) => string.Join(", ",
        Directory.Exists(dir) ? Directory.GetFiles(dir, "*" + extension).Select(f => Path.GetFileName(f)[..^extension.Length]) : Enumerable.Empty<string>());
}
