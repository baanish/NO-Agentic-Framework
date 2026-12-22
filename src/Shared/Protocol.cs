using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace NoAgenticFramework.Shared;

// Every name the plugin writes and the runner reads lives here once, so the two sides can't drift.
// Unity-free and serializer-free: the plugin (netstandard2.1) compiles this file as well as the runner.

public static class Protocol
{
    public const string PluginGuid = "com.baanish.nuclearoption.agenticframework";
    public const string PluginName = "NO Agentic Framework";
    public const string PluginVersion = "0.5.0";

    /// <summary>The root namespace of the plugin and this file alike, which the log check looks for in stack frames.</summary>
    public const string PluginNamespace = nameof(NoAgenticFramework);

    /// <summary>The plugin is inert unless the game was launched with this flag followed by the run folder.</summary>
    public const string LaunchFlag = "-agentic";

    /// <summary>
    /// Every run and launch session adds this flag: the plugin switches off the player's input maps and the pause key for the
    /// whole run and records any key or mouse press (decision 7). Only <c>launch --input</c> leaves it out, so a person can
    /// take over, and <c>launch --computer-use</c>, which adds <see cref="ComputerUseFlag"/> instead.
    /// </summary>
    public const string LockInputFlag = "-agenticLockInput";

    /// <summary>
    /// A computer-use session's flag: input stays on for Codex, and every key or mouse press is still recorded as human_input,
    /// the agent's own in that session (decision 15).
    /// </summary>
    public const string ComputerUseFlag = "-agenticComputerUse";

    /// <summary>
    /// <c>run --no-activate</c>'s flag: the plugin refuses every activation of the game's windows but a click in them, from its
    /// Awake until the owner takes over (<c>NoActivate</c>), so neither the game's own request for the foreground during boot nor
    /// one Windows makes later moves the person's focus.
    /// </summary>
    public const string NoActivateFlag = "-agenticNoActivate";

    /// <summary><c>run</c> or <c>launch --sound</c>: the plugin leaves the game's sound on. Without it every run and session is silent.</summary>
    public const string SoundFlag = "-agenticSound";

    public const string HideJoinNoticeFlag = "-agenticHideJoinNotice";

    /// <summary>
    /// A scenario's <c>"throttle_settings"</c>: each flag, followed by 1 or 0, holds the game's ThrottleUseRelative or
    /// ThrottleUseNegative setting on or off in this process alone, never in PlayerPrefs. Without the flag the player's own setting stands.
    /// </summary>
    public const string ThrottleRelativeFlag = "-agenticThrottleRelative";

    /// <inheritdoc cref="ThrottleRelativeFlag"/>
    public const string ThrottleNegativeFlag = "-agenticThrottleNegative";

    public const string ImperialFlag = "-agenticImperial";

    /// <summary>
    /// <c>--potato</c>: the plugin cuts the game's graphics to the lightest GPU load for this process alone (Potato), never in
    /// PlayerPrefs, so a PC with a weak GPU can run checks. Frame times and pictures then hold only against other potato runs.
    /// </summary>
    public const string PotatoFlag = "-agenticPotato";

    /// <summary>
    /// <c>--headless</c>, always beside <see cref="PotatoFlag"/>: every camera also culls everything, so the game draws no scene.
    /// The plugin refuses screenshot and video, which would capture an empty frame.
    /// </summary>
    public const string HeadlessFlag = "-agenticHeadless";

    /// <summary>
    /// <c>--seed &lt;n&gt;</c>, followed by the seed: the plugin pins the game's random stream at each mission start and runs one
    /// physics step a frame (SeededRun), so two runs of one seed repeat each other up to a known split point.
    /// </summary>
    public const string SeedFlag = "-agenticSeed";

    /// <summary>Explicitly allows multiplayer outside a private loopback group; absent by default.</summary>
    public const string SteamMpFlag = "-agenticSteamMp";

    /// <summary><c>run --join</c>'s target (<see cref="JoinRules"/>): the game stays at its menu, then joins; it comes with <see cref="SteamMpFlag"/>.</summary>
    public const string JoinFlag = "-agenticJoin";

    /// <summary>A group peer that joins at an airbase as a player does from the map: <c>-agenticSpawnAt "faction|airbase|aircraft"</c>.</summary>
    public const string SpawnAtFlag = "-agenticSpawnAt";

    /// <summary>The fourth part of <see cref="SpawnAtFlag"/>'s value for a peer that flies one sortie as soon as it is in.</summary>
    public const string SpawnAtSortie = "sortie";

    /// <summary>
    /// A scripted run whose steps read a truth path adds this flag: the plugin then writes a truth record beside every sample
    /// (decision 5). Without it the trace holds the player tier alone.
    /// </summary>
    public const string TruthFlag = "-agenticTruth";

    /// <summary>Prefix of every command registered on the game's ServerRemoteCommands.</summary>
    public const string CommandPrefix = "agentic.";

    /// <summary>
    /// A scenario's <c>"sample_hz"</c> differing from <see cref="TraceHz"/> adds this flag with the rate: the plugin samples that often, at
    /// most once a frame and never faster than the game's physics step, and the trace header's <c>hz</c> says the rate it took.
    /// </summary>
    public const string SampleHzFlag = "-agenticSampleHz";

    /// <summary>
    /// The file in the run folder where the runner lists, one per line, the unit types its mission places, its player aircraft and
    /// its content keys: the plugin holds the game's command-line start until the Encyclopedia lists every one, since a mod
    /// registers its units after the main menu loads, and until the menu's last startup step has run (<see cref="StartRules"/>).
    /// It waits at most <see cref="AwaitKeysTimeoutS"/>.
    /// </summary>
    public const string AwaitKeysFileName = "await-keys.txt";

    public const int AwaitKeysTimeoutS = 60;

    public const string TraceFileName = "trace.jsonl";
    public const string FrameOwnersFileName = "frame-owners.json";
    public const int TraceHz = 10;

    /// <summary>The highest <c>"sample_hz"</c> lint takes; the plugin then caps it at the physics rate (1 / Time.fixedDeltaTime).</summary>
    public const int MaxSampleHz = 100;

    /// <summary>Engines in one sample's <c>own.engines</c>, keyed by their index from 0.</summary>
    public const int MaxEngines = 16;

    /// <summary>A hold or for window fails closed when two samples are further apart than this many sample periods.</summary>
    public const int MaxGapPeriods = 3;

    /// <summary>
    /// The plugin quits the game after this many real seconds with no command: an abandoned session ends itself. The runner
    /// sends ping keepalives during step windows, so an active run can outlast this watchdog.
    /// </summary>
    public const float IdleQuitS = 600f;

    /// <summary>Real seconds between the runner's ping keepalives to each framework peer during a step window.</summary>
    public const double KeepAliveS = 240;

    public const int RespawnTimeoutS = 55;

    /// <summary>The maximum scenario timeout in real seconds: five hours, with a lower cap for groups with a bare peer.</summary>
    public const double MaxRunS = 5 * 60 * 60;

    /// <summary>
    /// Contacts in one sample, nearest first. A dozen is the common case; the cap keeps a big mission's sample, and the
    /// <c>state</c> reply built from it, far inside the command server's 131,027-byte response cap. A unit a <c>track</c> step
    /// holds is written past it, since that step promises its contact.
    /// </summary>
    public const int MaxContacts = 32;

    /// <summary>
    /// A missile ends as a hit within this many metres of its target: inside it the game detonates relative to the target
    /// (Missile.cs:1459).
    /// </summary>
    public const float HitRangeM = 200f;

    /// <summary>Screenshots go into this folder of the run folder, as <c>&lt;name&gt;.png</c> beside a <c>&lt;name&gt;.json</c> sidecar.</summary>
    public const string ShotsFolder = "shots";

    /// <summary>Videos go into this folder of the run folder: <c>&lt;name&gt;.mp4</c>, encoded from the raw <c>&lt;name&gt;.rgb</c> the plugin writes, which the runner deletes once the MP4 checks out.</summary>
    public const string VideosFolder = "videos";
}

public static class CommandNames
{
    public const string Handoff = "handoff";
    /// <summary>The runner's no-op keepalive: only the command wrapper's idle refresh and trace record.</summary>
    public const string Ping = "ping";

    public const string Ready = "ready";
    public const string Quit = "quit";

    /// <summary>
    /// <c>fly mode=</c>: <c>hold</c> flies the player's fixed-wing at an altitude, heading and throttle through AutoAim inside the
    /// player's own state, or with <c>face</c> or <c>x</c> and <c>z</c> holds a helicopter's nose on a unit or a ground point; <c>ai</c>, <c>takeoff</c>, <c>land</c> and <c>taxi</c> hand its pilot to the game's own combat, takeoff, landing and taxi AI states behind the hand-off guards (decision 1,
    /// depth 3), <c>ai</c> with an optional <c>target</c> it holds, <c>land</c> with an optional <c>target</c> airbase or carrier to land at; <c>off</c> lets go. <see cref="FlightRules.ArgsError"/> says
    /// which arguments each mode takes.
    /// </summary>
    public const string Fly = "fly";

    public const string Mark = "mark";

    /// <summary><c>time scale=</c>: a number from 0 to 4; 0 pauses and 1 is normal speed (decision 10).</summary>
    public const string Time = "time";

    /// <summary>
    /// <c>catalog kind=</c>: every spawn kind, so a spawn refusal's "catalog kind=..." always works, plus the weapon loadouts;
    /// <c>kind=hardpoints type=&lt;aircraft jsonKey&gt;</c> lists that aircraft's hardpoint sets with the mounts each offers.
    /// </summary>
    public const string Catalog = "catalog";

    /// <summary>
    /// <c>state [tier=player|truth]</c>: the latest sample, contacts and threats included, as one JSON object, and with
    /// <c>tier=truth</c> the truth block beside it, read now. A call, not a step: steps read the trace.
    /// </summary>
    public const string State = "state";

    /// <summary>
    /// <c>spawn</c>, placed <c>back_m</c> and <c>left_m</c> from the player in its level heading frame and facing that heading.
    /// <c>kind=missile</c>: a missile of <c>type</c> (a jsonKey from <c>catalog kind=missile</c>) for <c>faction</c>,
    /// <c>down_m</c> below, flying at <c>speed_mps</c> toward <c>target</c> (<c>own</c>, the default, or a UniqueName), launched
    /// by the radar unit <c>guide</c> names when given; its <c>name</c> keys <c>threats.missiles</c> and the missile events. <c>kind=aircraft|vehicle|ship</c>: a mission unit of
    /// <c>type</c> for <c>faction</c> (an aircraft needs one; a vehicle or ship without one is inert, with no HQ), its <c>name</c>
    /// its UniqueName, so it keys <c>contacts</c> and <c>act target=</c>; an aircraft flies <c>down_m</c> below the player at
    /// <c>speed_mps</c>, a vehicle sits on the ground and a ship on the sea, both holding position, a ship with <c>air_defence=false</c>
    /// never firing at aircraft or missiles.
    /// </summary>
    public const string Spawn = "spawn";

    /// <summary>
    /// <c>config guid= section= key= [value=] [dry_run=true]</c>: without a value, reads a mod's entry; with one, sets it through
    /// ConfigEntryBase.BoxedValue, which raises SettingChanged; with dry_run too, converts the value as a set would and answers
    /// it as BepInEx writes it, setting nothing.
    /// </summary>
    public const string Config = "config";

    /// <summary>
    /// <c>watch</c>: adds GameObject names to the UI readback. <c>ui</c> watches Graphics; <c>ui_container</c> watches their
    /// combined descendant text. A name can't hold a comma or a dot. <c>absent_ok</c> allows names not yet present.
    /// </summary>
    public const string Watch = "watch";

    /// <summary>
    /// <c>screenshot name=</c>, a file name under <see cref="Protocol.ShotsFolder"/>, so letters, digits, _ and - only: answers
    /// accepted; the capture runs at the end of the frame and a <c>screenshot</c> event reports it.
    /// </summary>
    public const string Screenshot = "screenshot";

    /// <summary>
    /// <c>ui [filter=]</c>: the UI graphics under active canvases whose name holds the filter, any case, each with its path and
    /// whether it can be seen: how to find a name to watch. A call, not a step.
    /// </summary>
    public const string Ui = "ui";

    /// <summary>
    /// <c>act</c>, one discrete action through the calls the game's own PlayerControls makes (decision 7), exactly one of:
    /// <c>station=&lt;i&gt;</c> selects a weapon station, <c>target=&lt;UniqueName&gt;</c> makes a unit with a HUD marker the only
    /// target, <c>gear=up|down</c>, <c>eject=true</c>, and <c>fire</c>, <c>flares</c>, <c>chaff</c> or <c>jammer</c> (the radar
    /// ECM countermeasure, against ARH and SARH seekers) holding that button for so many sim seconds (at most
    /// <see cref="CommandArgs.MaxHoldS"/>). Or <c>hold=&lt;action&gt; dir=+|- seconds=&lt;s&gt;</c> (<c>value=&lt;-1..1&gt;</c> for an axis), a held input through Rewired
    /// for checks whose subject is the input path (<see cref="ActRules"/>).
    /// </summary>
    public const string Act = "act";

    /// <summary>Answers accepted and reloads the mission through MissionManager.RestartMission; a <c>mission_ready</c> event reports it running.</summary>
    public const string Restart = "restart";
    public const string Respawn = "respawn";

    public static string? ClientRefusal(string command, bool service) =>
        command == Respawn ? "respawn requires single player or the host: a client cannot reliably observe the airframe return"
        : command == Act && service ? "act service requires single player or the host: the supplier search runs on the server" : null;

    /// <summary>
    /// <c>ai</c> scripts a game AI aircraft (decision 1), exactly one of: <c>pin=&lt;UniqueName&gt; target=&lt;UniqueName|own&gt;</c>
    /// holds a game AI fighter's target (its combat AI weighs only that one, through a prefix on
    /// AIPilotCombatModes.AssessHQTargets); <c>path=&lt;UniqueName&gt; points=x,z,alt_m;...</c> flies it, or an AI helicopter,
    /// through those global points in order, then round the last (<see cref="AiRules.ParsePoints"/>); <c>release=&lt;UniqueName&gt;</c> lets go of
    /// both, a path's aircraft going back to a fresh combat AI. <c>unit=&lt;UniqueName&gt; route=true points=x,z,alt_m;...</c>
    /// guides the stock pilot while idle. <c>route=false</c> cancels guidance.
    /// </summary>
    public const string Ai = "ai";

    /// <summary><c>analyze target=&lt;UniqueName&gt;</c>: the game's CombatAI judgement of a shot from the player's selected station at that unit.</summary>
    public const string Analyze = "analyze";

    /// <summary>What CombatAI.ChooseHQTarget would pick for the player: a target and a station. A call, not a step.</summary>
    public const string Suggest = "suggest";

    /// <summary><c>perf [label=]</c>: with a label, a <c>frames</c> event under it summing up the frames since the previous perf; then counts afresh.</summary>
    public const string Perf = "perf";

    /// <summary>
    /// <c>mass [label=]</c>: a <c>mass</c> event with the player's aircraft's mass, centre of mass and inertia tensor about it, in the
    /// aircraft's axes, from the rigid bodies its attached parts ride on (<see cref="ObservationRules.MassProperties"/>); the reply
    /// adds each attached part's own mass and centre of mass. Reads only: it changes no mass.
    /// </summary>
    public const string Mass = "mass";

    /// <summary><c>camera mode=orbit|attached|free|game|cockpit|map</c>, framing screenshots through the game's own camera states or its full map (<see cref="CameraRules"/>).</summary>
    public const string Camera = "camera";

    /// <summary>
    /// <c>video name= seconds= fps= resolution= [crf=]</c> (<see cref="VideoRules"/>): answers accepted and records that many frames of
    /// the game's main camera at that size, with game time locked to the frame rate, into a raw file under
    /// <see cref="Protocol.VideosFolder"/>; a <c>video</c> event reports it done, and the runner encodes the MP4. The steps after
    /// it run meanwhile, so a camera step during the recording is what it records.
    /// </summary>
    public const string Video = "video";

    /// <summary>
    /// <c>hangar</c>, one action in the game's aircraft selection menu through the calls its own buttons make
    /// (<see cref="HangarRules"/>), for a player with no aircraft: <c>open=&lt;airbase&gt;</c>, <c>select=&lt;aircraft jsonKey&gt;</c>,
    /// <c>buy=true</c>, <c>livery=&lt;name&gt;</c>, <c>weapon=&lt;mount jsonKey|none&gt; station=&lt;i&gt;</c>, <c>fuel=&lt;0..1&gt;</c>,
    /// <c>fly=true</c> or <c>close=true</c>. The sample's <c>hangar</c> group reads what the menu shows.
    /// </summary>
    public const string Hangar = "hangar";

    /// <summary>
    /// <c>config_menu show=true [search=] [hover=] [click=]</c> opens BepInEx Configuration Manager's window, the F1 settings menu,
    /// with <c>search</c> typed into its search box first; <c>show=false</c> closes it. Refused when Configuration Manager isn't loaded.
    /// </summary>
    public const string ConfigMenu = "config_menu";

    /// <summary>
    /// <c>input</c>: the virtual keyboard and mouse that UnityEngine.Input reads, for a mod's hotkey or the UI, one action a step:
    /// a key combo or mouse button pressed down, up or tapped, a pointer move, a drag, a scroll or typed text (<see cref="InputRules"/>).
    /// </summary>
    public const string Input = "input";

    /// <summary>
    /// <c>freeze</c> stops sim time for a capture: it keeps the time scale it found and sets 0, through the game's
    /// TimeScaleManager as <c>time</c> does; <c>unfreeze</c> puts back the kept scale. Refused while frozen (freeze) or not
    /// (unfreeze), and <c>time</c> is refused while frozen, so the kept scale is the one to restore.
    /// </summary>
    public const string Freeze = "freeze", Unfreeze = "unfreeze";

    /// <summary>
    /// <c>track unit=&lt;UniqueName&gt;</c>: the player's side holds a live track on that unit from now on, at any range, through
    /// the game's own FactionHQ.CmdUpdateTrackingInfo once a sim second, so its contact reads live and a weapon can target it;
    /// <c>track release=&lt;UniqueName&gt;</c> stops, and the track goes outdated 4 s later unless a sensor of the side still sees the unit. A destroyed unit or a restart ends it.
    /// </summary>
    public const string Track = "track";

    /// <summary>
    /// The commands that take <see cref="CommandArgs.AtStep"/>: those whose effect lands inside the command, so they can act on
    /// a physics step rather than the frame their message is read in (<see cref="StepStamps"/>, which limits act further).
    /// Time, freeze and unfreeze are left out since a paused game runs no physics step to run them on. The stamp is taken off before the
    /// command's own arguments are checked, so it is not in <see cref="StepArgs"/>.
    /// </summary>
    public static readonly IReadOnlyList<string> Stamped = new[] { Fly, Act, Mark };

    /// <summary>The commands a scenario step may send and the arguments each takes; the plugin refuses any other argument.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> StepArgs = new Dictionary<string, string[]>
    {
        [Fly] = new[] { CommandArgs.Mode, CommandArgs.AltMslM, CommandArgs.PitchDeg, CommandArgs.HdgDeg, CommandArgs.Throttle, CommandArgs.ThrottleRampS, CommandArgs.Target,
            CommandArgs.Face, CommandArgs.X, CommandArgs.Z, CommandArgs.AltAglM, CommandArgs.AglM, CommandArgs.Turn,
            CommandArgs.BankDeg, CommandArgs.MaxG, CommandArgs.FloorM },
        [Mark] = new[] { CommandArgs.Label },
        [Time] = new[] { CommandArgs.Scale, CommandArgs.Lockstep },
        [Catalog] = new[] { CommandArgs.Kind, CommandArgs.Type },
        [Spawn] = new[]
        {
            CommandArgs.Kind, CommandArgs.Type, CommandArgs.Faction, CommandArgs.Target, CommandArgs.BackM, CommandArgs.LeftM, CommandArgs.DownM,
            CommandArgs.SpeedMps, CommandArgs.Name, CommandArgs.HoldFire, CommandArgs.HdgDeg, CommandArgs.PitchDeg, CommandArgs.Livery, CommandArgs.NearestSea,
            CommandArgs.AirDefence, CommandArgs.Guide,
        },
        [Config] = new[] { CommandArgs.Guid, CommandArgs.Section, CommandArgs.Key, CommandArgs.Value },
        [Watch] = new[] { CommandArgs.Ui, CommandArgs.UiContainer, CommandArgs.AbsentOk },
        [Screenshot] = new[] { CommandArgs.Name, CommandArgs.HideChat },
        [Act] = new[]
        {
            CommandArgs.Station, CommandArgs.Target, CommandArgs.Fire, CommandArgs.Rearm, CommandArgs.Service, CommandArgs.Gear, CommandArgs.Flares, CommandArgs.Chaff, CommandArgs.Jammer, CommandArgs.Eject, CommandArgs.Click, CommandArgs.Map,
            CommandArgs.Hold, CommandArgs.Dir, CommandArgs.Value, CommandArgs.Seconds, CommandArgs.Damage, CommandArgs.Amount,
        },
        [Respawn] = new[] { CommandArgs.Airbase, CommandArgs.Aircraft },
        [Restart] = new string[0],
        [Ai] = new[] { CommandArgs.Pin, CommandArgs.Target, CommandArgs.Path, CommandArgs.Points, CommandArgs.Release,
            CommandArgs.Unit, CommandArgs.Route, CommandArgs.HoldFire, CommandArgs.Flares, CommandArgs.Chaff, CommandArgs.Jammer, CommandArgs.Fire, CommandArgs.Station,
            CommandArgs.Damage, CommandArgs.Amount },
        [Analyze] = new[] { CommandArgs.Target },
        [Perf] = new[] { CommandArgs.Label },
        [Mass] = new[] { CommandArgs.Label },
        [Camera] = new[] { CommandArgs.Mode, CommandArgs.Target, CommandArgs.DistanceM, CommandArgs.HdgDeg, CommandArgs.PitchDeg, CommandArgs.X, CommandArgs.Z, CommandArgs.AltMslM,
            CommandArgs.LookAt, CommandArgs.BlendS, CommandArgs.FovDeg },
        [Video] = new[] { CommandArgs.Name, CommandArgs.Seconds, CommandArgs.Fps, CommandArgs.Resolution, CommandArgs.Crf },
        [Hangar] = HangarRules.Args,
        [Input] = InputRules.Args,
        [ConfigMenu] = new[] { CommandArgs.Show, CommandArgs.Search, CommandArgs.Hover, CommandArgs.Click },
        [Freeze] = new string[0],
        [Unfreeze] = new string[0],
        [Track] = new[] { CommandArgs.Unit, CommandArgs.Release },
    };

    /// <summary>
    /// The arguments the plugin takes from a call or the runner: every step command's, config's <c>dry_run</c>, which the
    /// ready gate sends and a step never needs, <c>ui</c>, which only finds names to watch, <c>state</c>'s tier, and
    /// <c>suggest</c>, which takes none.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> CallArgs = new Dictionary<string, string[]>(StepArgs)
    {
        [Config] = StepArgs[Config].Append(CommandArgs.DryRun).ToArray(),
        [Ui] = new[] { CommandArgs.Filter },
        [State] = new[] { CommandArgs.Tier },
        [Suggest] = new string[0],
        [Handoff] = new[] { CommandArgs.Mute },
    };
}

/// <summary>
/// Every command argument name once, and the fixed values some take: a name means the same in every command that takes it
/// (<c>target</c> is a UniqueName, and fly mode=land's an airbase's or a carrier's; act also takes an ordered list or all of a kind; only spawn, ai pin and camera also take <see cref="Own"/> for the player). <see cref="CommandNames.StepArgs"/>
/// says which command takes which, and each command's summary what they do.
/// </summary>
public static class CommandArgs
{
    /// <summary>
    /// <c>at_step=&lt;n&gt;|next</c> on a <see cref="CommandNames.Stamped"/> command: the plugin queues it and runs it on that physics
    /// step since the mission started (<see cref="SampleFields.MissionStep"/>), before the game's own physics code on that step.
    /// </summary>
    public const string AtStep = "at_step";

    public const string Damage = "damage";
    public const string Amount = "amount";
    public const string Unit = "unit";
    public const string Target = "target";
    public const string Name = "name";
    public const string Kind = "kind";
    public const string Type = "type";
    public const string Faction = "faction";
    public const string BackM = "back_m";
    public const string NearestSea = "nearest_sea";
    /// <summary>A spawned ship's fire at aircraft and missiles: <c>false</c> holds its turrets and launchers off them, so a missile at the ship can land.</summary>
    public const string AirDefence = "air_defence";
    /// <summary>A spawned missile's launching unit: its radar lights the target for a semi-active radar missile, which without one detonates at spawn (SARHSeeker.cs:64, 297).</summary>
    public const string Guide = "guide";
    public const string LeftM = "left_m";
    public const string DownM = "down_m";
    public const string SpeedMps = "speed_mps";
    public const string Station = "station";
    public const string Fire = "fire";
    public const string Rearm = "rearm";
    public const string Service = "service";
    public const string Airbase = "airbase";
    public const string Aircraft = "aircraft";
    public const string Gear = "gear";
    public const string Flares = "flares";
    public const string Chaff = "chaff";
    public const string Jammer = "jammer";
    public const string Eject = "eject";

    /// <summary>act's left click on the visible UI graphic of this GameObject name, through the EventSystem.</summary>
    public const string Click = "click";

    /// <summary>act's full map: <see cref="Open"/> or <see cref="Close"/>, as the Map key does.</summary>
    public const string Map = "map";

    /// <summary>hangar's own (<see cref="HangarRules"/>): an airbase to open the aircraft menu at, an aircraft to select, and the menu's buttons and controls.</summary>
    public const string Open = "open", Select = "select", Buy = "buy", Weapon = "weapon", Fuel = "fuel", FlyNow = "fly", Close = "close";

    /// <summary>A Rewired action by name, the game's (<see cref="ActRules.GameActions"/>) or a mod's, held with <see cref="Dir"/>, or <see cref="Value"/> for an axis, and <see cref="Seconds"/>.</summary>
    public const string Hold = "hold";
    public const string Dir = "dir";
    public const string Seconds = "seconds";

    /// <summary>A video's frames per second of game time, its frame size as <c>&lt;width&gt;x&lt;height&gt;</c>, and the encode's optional x264 CRF.</summary>
    public const string Fps = "fps", Resolution = "resolution", Crf = "crf";
    public const string Mode = "mode";
    public const string AltMslM = "alt_msl_m";
    public const string HdgDeg = "hdg_deg";
    public const string Throttle = "throttle";

    /// <summary>A hold's sim seconds to move its throttle from the one held now to <see cref="Throttle"/> in a straight line.</summary>
    public const string ThrottleRampS = "throttle_ramp_s";
    public const string AglM = "agl_m";
    public const string Turn = "turn";
    public const string BankDeg = "bank_deg";
    public const string MaxG = "max_g";
    public const string FloorM = "floor_m";

    /// <summary>A helicopter hold's nose target: a unit's UniqueName for <see cref="Face"/>, or a ground point by <c>x</c> and <c>z</c>; its height above the ground is <see cref="AltAglM"/>.</summary>
    public const string Face = "face";
    public const string AltAglM = "alt_agl_m";

    public const string Route = "route";
    /// <summary><c>x,z,alt_m;...</c>, global metres, flown in order, each reached within <see cref="AiRules.PointReachedM"/> metres measured level (a helicopter's within <see cref="AiRules.HelicopterPointReachedM"/>), then round the last.</summary>
    public const string Points = "points";
    public const string Pin = "pin";
    public const string Path = "path";
    public const string Release = "release";
    public const string HoldFire = "hold_fire";
    /// <summary>A spawned aircraft's livery, by the name the aircraft menu shows; a built-in livery of that aircraft.</summary>
    public const string Livery = "livery";
    public const string Guid = "guid";
    public const string Section = "section";
    public const string Key = "key";
    public const string Value = "value";
    /// <summary>On handoff: keep the game's sound off for the person, even in a <c>--sound</c> session.</summary>
    public const string Mute = "mute";
    public const string DryRun = "dry_run";
    public const string HideChat = "hide_chat";

    /// <summary>config_menu's own: open or close Configuration Manager's window, and the text to type into its search box.</summary>
    public const string Show = "show", Search = "search", Hover = "hover";
    public const string Filter = "filter";
    public const string Ui = "ui";
    public const string UiContainer = "ui_container";

    /// <summary>watch's own: true watches a name not yet present, so a check can assert it never shows.</summary>
    public const string AbsentOk = "absent_ok";
    public const string Label = "label";
    public const string Scale = "scale";
    public const string Lockstep = "lockstep";
    public const string LockstepRange = "a positive whole number of physics steps or off, without scale";
    public const string TimeScaleRange = "a number from 0 to 4 (0 pauses, 1 is normal)";

    /// <summary>A run's speed (<c>--speed</c>, a scenario's <c>"speed"</c>): the time scale range without its pause.</summary>
    public const string SpeedRange = "a number above 0 up to 4 (1 is normal speed)";
    public const string Tier = "tier";

    /// <summary>The player, as a <see cref="Target"/>.</summary>
    public const string Own = "own";
    /// <summary>No target, as a missile spawn's <see cref="Target"/>: the missile flies the player's heading with nothing to guide on.</summary>
    public const string NoTarget = "none";
    public const string Up = "up";
    public const string Down = "down";
    public const string Press = "press";
    public const string Pointer = "pointer";
    public const string Scroll = "scroll";
    /// <summary>input's own: a mouse button, a drag's end and start, a tap's or drag's length, and text to type.</summary>
    public const string Button = "button", Drag = "drag", From = "from", Frames = "frames", Tap = "tap", Text = "text";
    public const string Field = "field";
    public const string Anchor = "anchor", FromAnchor = "from_anchor";
    /// <summary>input's repeated tap: how many taps one step sends, and the frames each key stays up between them.</summary>
    public const string Taps = "taps", Gap = "gap";
    public const string Plus = "+";
    public const string Minus = "-";
    public const float MaxHoldS = 30f;
    public const string TierPlayer = "player";
    public const string TierTruth = "truth";
    public const string KindMissile = "missile";
    public const string KindAircraft = "aircraft";
    public const string KindVehicle = "vehicle";
    public const string KindShip = "ship";
    public const string KindLoadout = "loadout";
    public const string KindHardpoints = "hardpoints";
    public const string ModeHold = "hold";
    public const string ModePath = "path";
    public const string ModeGun = "gun";
    public const string ModeAi = "ai";
    public const string ModeTakeoff = "takeoff";
    public const string ModeLand = "land";
    public const string ModeTaxi = "taxi";
    public const string ModeOff = "off";

    public static readonly string[] SpawnKinds = { KindMissile, KindAircraft, KindVehicle, KindShip };
    public static readonly string[] ActTargetKinds = { "missiles", "aircraft", "vehicles", "ships", "all" };

    /// <summary>Parse an act target as exact UniqueNames in order, or all of a HUD-marked kind; null means valid.</summary>
    public static string? ParseActTargets(string value, out string[] names, out string? kind)
    {
        kind = value.StartsWith("all:", StringComparison.Ordinal) ? value.Substring(4) : null;
        names = kind is null ? value.Split(',') : Array.Empty<string>();
        return kind is not null ? ActTargetKinds.Contains(kind) ? null : $"target={value}: use all:<kind> (valid: {string.Join(", ", ActTargetKinds)})"
            : names.Any(string.IsNullOrWhiteSpace) ? $"target={value}: needs a UniqueName or a comma-separated list of UniqueNames"
            : names.Distinct(StringComparer.Ordinal).Count() != names.Length ? $"target={value}: each UniqueName must appear once"
            : null;
    }

    /// <summary>The catalog kinds that answer a list of jsonKeys, which the ready gate searches for a content addon's keys.</summary>
    public static readonly string[] KeyCatalogKinds = SpawnKinds.Append(KindLoadout).ToArray();
    public static readonly string[] CatalogKinds = KeyCatalogKinds.Append(KindHardpoints).ToArray();
    public static readonly string[] FlyModes = { ModeHold, ModePath, ModeGun, ModeAi, ModeTakeoff, ModeLand, ModeTaxi, ModeOff };

    public static int? LockstepSteps(string text) => text == ModeOff ? 0 :
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int steps) && steps > 0 ? steps : null;

    public static bool TryTimeScale(string? text, out float scale)
    {
        scale = 0;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !(value >= 0 && value <= 4))
        {
            return false;
        }

        scale = (float)value;
        return true;
    }

    /// <summary>Why a config_menu's arguments are wrong, or null: show=true with optional search, hover and click, or show=false alone.</summary>
    public static string? ConfigMenuArgsError(IReadOnlyDictionary<string, string> args) =>
        !args.TryGetValue(Show, out var show) ? $"needs {Show}=true or {Show}=false"
        : show is not ("true" or "false") ? $"{Show}={show}: use {Show}=true to open Configuration Manager's window or {Show}=false to close it"
        : show == "false" && args.ContainsKey(Search) ? $"{Search}= goes with {Show}=true only"
        : show == "false" && args.ContainsKey(Hover) ? $"{Hover}= goes with {Show}=true only"
        : show == "false" && args.ContainsKey(Click) ? $"{Click}= goes with {Show}=true only"
        : args.TryGetValue(Hover, out var name) && string.IsNullOrWhiteSpace(name) ? $"{Hover}= needs a setting name"
        : args.TryGetValue(Click, out var clicked) && string.IsNullOrWhiteSpace(clicked) ? $"{Click}= needs a setting name"
        : null;

    /// <summary>Why a track's arguments are wrong, or null: exactly one of unit or release, each a UniqueName.</summary>
    public static string? TrackArgsError(IReadOnlyDictionary<string, string> args) =>
        args.Count != 1 || !(args.TryGetValue(Unit, out var name) || args.TryGetValue(Release, out name)) ? $"takes exactly one of {Unit}=<UniqueName> or {Release}=<UniqueName>"
        : name.Length == 0 ? $"{args.Keys.First()}= needs a unit's UniqueName"
        : null;

    /// <summary>Why a catalog's arguments are wrong, or null: a known kind, and a <see cref="Type"/> with hardpoints and nowhere else.</summary>
    public static string? CatalogArgsError(string? kind, bool hasType) =>
        !CatalogKinds.Contains(kind) ? $"kind={kind} is not a catalog (valid: {string.Join(", ", CatalogKinds)})"
        : kind == KindHardpoints && !hasType ? $"kind={KindHardpoints} needs {Type}=<aircraft jsonKey> (catalog kind={KindAircraft} lists them)"
        : kind != KindHardpoints && hasType ? $"{Type}= goes with kind={KindHardpoints} only"
        : null;

    // camera's own (CameraRules): an orbit's distance, a pose's pitch, a free pose's global x and z, and the modes.
    public const string DistanceM = "distance_m", PitchDeg = "pitch_deg", X = "x", Z = "z", ModeOrbit = "orbit", ModeFree = "free", ModeGame = "game", ModeMap = "map";

    /// <summary>A camera held at a fixed pose in its unit's own frame (nose, wing plane and roll), set every frame after the game's camera.</summary>
    public const string ModeAttached = "attached";

    /// <summary>The cockpit view with the pilot's head turned, held every frame through the game's own cockpit look.</summary>
    public const string ModeCockpit = "cockpit";

    /// <summary>A free camera's unit, which it turns to every frame to keep centred, in place of a fixed hdg_deg and pitch_deg.</summary>
    public const string LookAt = "look_at";

    /// <summary>Sim seconds over which a camera moves from the pose it holds to the step's new one.</summary>
    public const string BlendS = "blend_s";

    /// <summary>The camera's vertical field of view in degrees, held until another camera step.</summary>
    public const string FovDeg = "fov_deg";
}

/// <summary>Fields of a command's JSON reply.</summary>
public static class ReplyFields
{
    public const string Ok = "ok";
    public const string Refused = "refused";
    public const string RoundsSupplied = "rounds_supplied";

    /// <summary>The frame (Time.frameCount) an input change shows on.</summary>
    public const string Frame = "frame";

    /// <summary>A scroll reply: whether its notches went to Zoom View as well as the UI (<see cref="InputRules.WheelZoomsView"/>).</summary>
    public const string ZoomView = "zoom_view";

    /// <summary><c>mass</c>: each attached part of the player's aircraft, its GameObject name, mass and centre of mass in aircraft axes.</summary>
    public const string Parts = "parts";
    public const string Ready = "ready";

    /// <summary>A stamped command's reply (<see cref="StepStamps"/>): queued for its step, and late when that step had already passed, so it runs on the next.</summary>
    public const string Queued = "queued", Late = "late";

    /// <summary>A stamped command's own reply, as the trace records it when it runs: the step it ran on.</summary>
    public const string RanAtStep = "ran_at_step";
    public const string Units = "units";
    public const string Gate = "gate";
    public const string GameState = "game_state";
    public const string Mission = "mission";

    /// <summary>The ready reply's group of the mission loaded (its MissionKey.Group.Name), <see cref="BuiltInGroup"/> for one of the game's own.</summary>
    public const string MissionGroup = "mission_group";

    /// <summary>MissionGroup.BuiltIn's name (MissionGroup.cs:28), which <c>-mission</c> falls back to after the player's own missions and the tutorials.</summary>
    public const string BuiltInGroup = "Missions";

    /// <summary>The ready reply's mission clock, as <see cref="SampleFields.MissionTimeS"/>; null before a mission loads.</summary>
    public const string MissionTimeS = "mission_time_s";
    public const string Aircraft = "aircraft";
    public const string AircraftKeys = "aircraft_keys";

    /// <summary>The ready reply's keys the mission start or a join is still held for (<see cref="Protocol.AwaitKeysFileName"/>); absent when none.</summary>
    public const string Awaiting = "awaiting";
    public const string Plugins = "plugins";
    public const string Discovered = "discovered";
    public const string DependencyErrors = "dependency_errors";
    public const string Disabled = "disabled";
    public const string Reason = "reason";
    public const string Kind = "kind";
    public const string Keys = "keys";

    // A catalog kind=hardpoints reply: each hardpoint set in the order a mission's savedLoadout lists them, with its index, name,
    // the game's default mount and each mount it offers: its key, name, the weapon's name, how many it holds and the missile
    // type own_launch carries for it (absent for a gun, a pod or cargo).
    public const string Sets = "sets";
    public const string Index = "index";
    public const string Default = "default";
    public const string Mounts = "mounts";
    public const string Key = "key";
    public const string Count = "count";
    public const string Launches = "launches";

    /// <summary>The events whose game subscriptions are bound to the current player aircraft, then mission_end once its patch holds.</summary>
    public const string Bound = "bound";

    // A spawn's reply: the missile's or unit's id and its range from the player as placed.
    public const string Id = "id";
    public const string RangeM = "range_m";

    // A config reply: the entry's value as BepInEx writes it, and its type.
    public const string Value = "value";
    public const string Type = "type";

    /// <summary>A watch reply: every watched name and its number of matching scene Graphics or containers, including inactive ones.</summary>
    public const string Ui = "ui";

    /// <summary>A ui reply: the graphics listed, each with its <see cref="Name"/>, <see cref="Path"/> and <see cref="SampleFields.Visible"/>.</summary>
    public const string Graphics = "graphics";

    /// <summary>A ui reply: how many more graphics matched than it lists.</summary>
    public const string More = "more";

    // A screenshot reply: it will run at the end of this frame, into this file under the run folder.
    public const string Accepted = "accepted";
    public const string File = "file";

    // Per loaded plugin, per discovered plugin, and per disabled command.
    public const string Guid = "guid";
    public const string Name = "name";
    public const string Version = "version";
    public const string Path = "path";
    public const string Plugin = "plugin";
    public const string ProcessFiltered = "process_filtered";
    public const string Command = "command";
    public const string Member = "member";

    // An analyze or suggest reply: the station (its index, as act station takes it) and its weapon, the target, and CombatAI's
    // numbers. An analyze also gives the range to the target's known position against the weapon's, the angle off the nose
    // against its arc, the player's speed against its minimum, and the verdict on the shot (AiRules.Shot) with why.
    public const string Station = "station";
    public const string Weapon = "weapon";
    public const string Target = "target";
    public const string Opportunity = "opportunity";
    public const string Threat = "threat";
    public const string Intercept = "intercept";
    public const string MinRangeM = "min_range_m";
    public const string MaxRangeM = "max_range_m";
    public const string AngleDeg = "angle_deg";
    public const string MaxAngleDeg = "max_angle_deg";
    public const string SpeedMps = "speed_mps";
    public const string MinSpeedMps = "min_speed_mps";
    public const string Valid = "valid";
    public const string Why = "why";
    public const string OutOfAmmo = "out_of_ammo";

    /// <summary>An ai release reply: what was let go, pin and path.</summary>
    public const string Released = "released";

    /// <summary>A state tier=truth reply: the truth block (<see cref="TruthFields"/>).</summary>
    public const string Truth = "truth";

    /// <summary>A group peer's ready reply: its process, so a command port another peer holds can't pass for its own.</summary>
    public const string Pid = "pid";
}

/// <summary>The three gate states of decision 11.</summary>
public static class GateStates
{
    public const string Active = "active";
    public const string NotReady = "not_ready";
    public const string Violation = "violation";

    /// <summary>A non-group session runs in multiplayer if steamMp was requested, otherwise offline. Menus and loading still wait.</summary>
    public static (string State, string Why) SessionGate(string gameState, bool missionRunning, bool listening = false, bool restarting = false, bool steamMp = false)
    {
        if (!steamMp && gameState is "Multiplayer" or "ServerWaiting")
        {
            return (Violation, "game state " + gameState);
        }

        if (restarting)
        {
            return (NotReady, "restarting the mission");
        }

        if (steamMp && gameState == "SinglePlayer" && missionRunning)
        {
            return (Violation, "multiplayer was requested but the mission is running in single player");
        }

        if (gameState != "SinglePlayer" && !(steamMp && gameState is "Multiplayer" or "ServerWaiting"))
        {
            return (NotReady, "game state " + gameState);
        }

        if (!steamMp && listening)
        {
            return (Violation, "the host is listening on a network socket");
        }

        return missionRunning ? (Active, "") : (NotReady, "mission loading");
    }
}

/// <summary>Every trace line is one JSON object; these are the keys every record carries, plus each kind's own.</summary>
public static class RecordFields
{
    public const string Kind = "k";
    public const string SimTime = "t";
    public const string WallTime = "rt";
    public const string Frame = "f";

    public const string Hz = "hz";
    public const string Version = "version";

    public const string Name = "name";
    public const string Args = "args";
    public const string Reply = "reply";

    public const string Level = "level";
    public const string Source = "source";
    public const string Text = "text";

    /// <summary>
    /// On a log record, the run of lines identical to the record before it (level, source and text) that the plugin counted
    /// instead of writing; the record's t is the first of them and <see cref="LastSimTime"/> the last.
    /// </summary>
    public const string Repeat = "repeat";
    public const string LastSimTime = "last_t";

    public const string From = "from";
    public const string To = "to";
    public const string By = "by";
    public const string Label = "label";
}

public static class RecordKinds
{
    public const string Header = "h";
    public const string Sample = "s";
    public const string Event = "e";
    public const string Command = "c";
    public const string Log = "l";

    /// <summary>The truth tier's record, written beside each sample only when a scenario reads truth paths (<see cref="TruthFields"/>).</summary>
    public const string Truth = "truth";
}

public static class EventNames
{
    public const string Handoff = "handoff";
    /// <summary>Time.timeScale changed; "by" says who wrote it.</summary>
    public const string TimeScale = "time_scale";
    public const string ByGame = "game";
    public const string ByAgentic = "agentic";

    /// <summary>The owner, through the panel or the takeover key: <see cref="OwnerView"/>, <see cref="OwnerTakeover"/>, <see cref="OwnerReturn"/> and the commands the panel sends.</summary>
    public const string ByHuman = "human";

    /// <summary>
    /// The owner picked a view on the panel (<c>view</c>): the camera alone moved, through the camera command. Told in the
    /// story, never judged; the scenario's own camera and screenshot steps still set the view they need.
    /// </summary>
    public const string OwnerView = "owner_view";

    /// <summary>
    /// The owner took the run over (<c>button</c>, with the mission's clock in <c>mission_time_s</c>): the takeover key
    /// (<see cref="EventFields.TakeoverKey"/>) in the game window, which hands them the game's sound and their own input, or a
    /// flight, combat or spawn button on the panel (<see cref="EventFields.Button"/>). The runner sends no step from then on, keeps tracing until the game ends, the owner hands back or the
    /// scenario's time runs out, and ends the run INCONCLUSIVE <c>owner:</c> (<see cref="Verdict.OwnerTookOver"/>).
    /// </summary>
    public const string OwnerTakeover = "owner_takeover";

    /// <summary>The owner pressed the takeover key again (<c>mission_time_s</c>): input locked and sound muted as before, and the commands it refused answer again.</summary>
    public const string OwnerReturn = "owner_return";

    /// <summary>A <c>mark</c> command's label, for slicing the trace and for <c>"since"</c>.</summary>
    public const string Mark = "mark";

    /// <summary>A missile aimed at the player became known (MissileWarning.onMissileWarning, within 5 km with line of sight).</summary>
    public const string WarningOn = "warning_on";

    /// <summary>A known missile stopped being one: it ended, or turned to another target.</summary>
    public const string WarningOff = "warning_off";

    /// <summary>The player's aircraft launched a missile (Unit.onRegisterMissile on that aircraft, Missile.cs:798).</summary>
    public const string OwnLaunch = "own_launch";

    /// <summary>A missile the run spawned, the player launched, or the game warned about ended, with the result and why.</summary>
    public const string MissileEnd = "missile_end";

    /// <summary>The player's aircraft took damage: the parts hit or come off and the landing gear broken in one frame, summed.</summary>
    public const string Damage = "damage";

    /// <summary>The player's aircraft was disabled other than by landing and returning it.</summary>
    public const string Destroyed = "destroyed";

    public const string Eject = "eject";

    /// <summary>
    /// The game returned the player's aircraft to its side's inventory, its end of a sortie: an eject while stopped at an
    /// airbase of the player's side (Aircraft.cs:257-262, ReturnToInventory), after the <see cref="Eject"/> it writes.
    /// </summary>
    public const string Returned = "returned";

    /// <summary>
    /// The live (not disabled) player aircraft went from airborne to the ground (Aircraft.OnTouchdown, checked at 10 Hz). A
    /// crash that reaches the ground before the game disables the aircraft writes touchdown first, then <see cref="Destroyed"/>;
    /// the wreck's own landing is dropped. So touchdown alone never proves a landing.
    /// </summary>
    public const string Touchdown = "touchdown";

    public const string Gear = "gear";

    /// <summary>The <c>config</c> command set an entry through BoxedValue; <c>value</c> is the entry's value as BepInEx writes it.</summary>
    public const string ConfigSet = "config_set";

    /// <summary>A <c>screenshot</c> command's capture is on disk: <c>file</c> under the run folder, with its sidecar beside it.</summary>
    public const string Screenshot = "screenshot";

    /// <summary>
    /// The mission runs with the player's aircraft bound: once per mission load, at the start and after each <c>restart</c>.
    /// <c>bound</c> lists the subscribed events bound on the new aircraft, space-separated.
    /// </summary>
    public const string MissionReady = "mission_ready";

    /// <summary>
    /// The game decided the mission (GameManager.FinishGame): <c>resolution</c> victory or defeat, at <c>mission_time_s</c>. The end
    /// screen after it pauses single player (LeaderboardMenu.cs:119): at once for an objective's end (FactionHQ.cs:2080), 5 s
    /// after the player's aircraft is lost for a defeat with no respawn (Player.cs:1120), so sim time stops after it.
    /// </summary>
    public const string MissionEnd = "mission_end";
    public const string Respawned = "respawned";
    public const string TrackEnd = "track_end";

    /// <summary>
    /// The game reported a unit killed (Unit.ReportKilled, which sends MessageManager.RpcKillMessage for its kill feed): any
    /// aircraft, vehicle, building, ship or missile, the player's and AI-on-AI alike. <c>unit</c> and <c>by</c> name the killed
    /// unit and the unit the game credits with the most damage, as missile_end's <c>struck</c> names a unit; <c>by</c> is empty
    /// when the game credits none (a crash with no damage from another unit). <c>type</c> is the killed unit's jsonKey. Only
    /// the game that hosts the mission reports kills, so a group's client writes none.
    /// </summary>
    public const string Kill = "kill";
    public const string MissionRestart = "mission_restart";
    public const string RespawnFailed = "respawn_failed";

    /// <summary>
    /// A key or mouse button went down while input was locked: the owner touched the game window, which the lock keeps off the
    /// aircraft. Told in the story, never judged. In a computer-use session (<see cref="Protocol.ComputerUseFlag"/>) it is the
    /// agent's own click or key.
    /// </summary>
    public const string HumanInput = "human_input";
    public const string FocusChanged = "focus_changed";

    /// <summary>The input lock switched off more of the player's Rewired maps; <c>maps</c> counts every one it holds off.</summary>
    public const string InputLocked = "input_locked";

    /// <summary>The run gave back the <c>maps</c> it switched off, as the game quits.</summary>
    public const string InputReleased = "input_released";

    /// <summary>
    /// Truth tier: a unit the game's AI fights with (an aircraft, vehicle or ship of a faction, never the player's) launched a
    /// missile, with the range to its target at launch. Written only while the run records truth, which a condition on this
    /// event asks for as a truth path does.
    /// </summary>
    public const string AiLaunch = "ai_launch";

    /// <summary>
    /// A labelled <c>perf</c>'s frames since the previous one: how many, their unscaled mean and 95th percentile in ms, the
    /// trace's own work per frame inside that mean, and the game's vsync count and frame cap (-1, none).
    /// </summary>
    public const string Frames = "frames";

    /// <summary>
    /// A <c>mass</c> step's readout of the player's aircraft: its mass, its centre of mass and inertia tensor about that centre in
    /// aircraft axes (x right, y up, z forward, from the aircraft's root, so Ixx is pitch, Iyy yaw and Izz roll), how many rigid
    /// bodies it sums, and whether the game had the aircraft on simple physics (every part merged onto the root body) or complex.
    /// </summary>
    public const string Mass = "mass";

    /// <summary>
    /// A part of the player's aircraft was torn off at its joint (UnitPart.onPartDetached, UnitPart.cs:380-391), named by its
    /// GameObject; the parts that hang from it go with it unnamed. Written after destroyed too, so a break-up reads in order.
    /// </summary>
    public const string PartDetached = "part_detached";

    /// <summary>
    /// A <c>video</c> step's recording ended: its raw <c>file</c> under the run folder, the <c>frames</c> written, their size,
    /// <c>fps</c>, the wall seconds it took, and <c>stopped</c>, empty when every frame was written, else why it stopped early.
    /// </summary>
    public const string Video = "video";

    /// <summary>
    /// A <c>--potato</c> run's graphics cuts took effect (<c>overrides</c>, each <c>setting=value</c>), written once, when the game's
    /// render pipeline first exists. The plugin holds them until the game exits.
    /// </summary>
    public const string Potato = "potato";

    /// <summary>
    /// An input step's tap or drag let go: written the frame after its last key or button went up (<c>key</c>, the KeyCodes joined
    /// by +), so a step that waits for it ends with the release frame whole behind it.
    /// </summary>
    public const string InputUp = "input_up";

    /// <summary>
    /// A <c>--seed</c> run pinned the game's random stream as a mission started (<c>seed</c>), before its units spawned: the
    /// cosmetic call sites moved to their own stream (<c>cosmetic_sites</c>), the slow updates given a seeded phase
    /// (<c>slow_updates</c>), and the cosmetic methods this game build lacks (<c>missing</c>). Its <c>t</c> is the origin a
    /// same-seed run's timeline is compared from.
    /// </summary>
    public const string Seed = "seed";

    /// <summary>Every event the plugin writes, with the fields an event condition may filter on.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Fields = new Dictionary<string, string[]>
    {
        [TimeScale] = new[] { RecordFields.From, RecordFields.To, RecordFields.By },
        [Mark] = new[] { RecordFields.Label },
        [WarningOn] = new[] { EventFields.Missile, EventFields.MissileId, EventFields.Type, EventFields.RangeM, EventFields.BearingDeg },
        [WarningOff] = new[] { EventFields.Missile, EventFields.MissileId, EventFields.Type },
        [OwnLaunch] = new[] { EventFields.MissileId, EventFields.Type, EventFields.Target },
        [MissileEnd] = new[] { EventFields.Missile, EventFields.MissileId, EventFields.Type, EventFields.Result, EventFields.Reason, EventFields.FlightS, EventFields.Struck },
        [Damage] = new[] { EventFields.Amount, EventFields.Parts, EventFields.HpFrac },
        [Destroyed] = new[] { EventFields.HpFrac },
        [Eject] = new string[0],
        [Returned] = new string[0],
        [Touchdown] = new[] { EventFields.VsMps, EventFields.GsMps },
        [Gear] = new[] { EventFields.State },
        [ConfigSet] = new[] { CommandArgs.Guid, CommandArgs.Section, CommandArgs.Key, CommandArgs.Value },
        [Screenshot] = new[] { EventFields.File, EventFields.WPx, EventFields.HPx },
        [Respawned] = new[] { CommandArgs.Airbase, EventFields.Type, EventFields.Bound },
        [TrackEnd] = new[] { CommandArgs.Unit, EventFields.Reason },
        [Kill] = new[] { CommandArgs.Unit, EventFields.Type, RecordFields.By },
        [MissionRestart] = Array.Empty<string>(),
        [RespawnFailed] = new[] { CommandArgs.Airbase, EventFields.Type, ReplyFields.Refused },
        [MissionReady] = new[] { EventFields.Mission, EventFields.Type, EventFields.Bound },
        [MissionEnd] = new[] { EventFields.Resolution, EventFields.MissionTimeS },
        [HumanInput] = new[] { EventFields.Device },
        [FocusChanged] = new[] { SampleFields.Focused },
        [InputLocked] = new[] { EventFields.Maps },
        [InputReleased] = new[] { EventFields.Maps },
        [AiLaunch] = new[] { EventFields.Shooter, EventFields.Type, EventFields.Target, EventFields.RangeM, EventFields.RangeNm },
        [Frames] = new[] { RecordFields.Label, EventFields.Frames, EventFields.MeanMs, EventFields.P95Ms, EventFields.P99Ms, EventFields.GcCount, EventFields.TraceMs, EventFields.Vsync, EventFields.FpsCap },
        [PartDetached] = new[] { EventFields.Part },
        [Mass] = new[]
        {
            RecordFields.Label, EventFields.MassKg, EventFields.ComXM, EventFields.ComYM, EventFields.ComZM, EventFields.IxxKgm2, EventFields.IyyKgm2,
            EventFields.IzzKgm2, EventFields.IxyKgm2, EventFields.IxzKgm2, EventFields.IyzKgm2, EventFields.Bodies, EventFields.Physics,
        },
        [Video] = new[] { EventFields.File, EventFields.Frames, EventFields.WPx, EventFields.HPx, EventFields.Fps, EventFields.WallS, EventFields.Stopped },
        [Potato] = new[] { EventFields.Overrides },
        [InputUp] = new[] { EventFields.Key },
        [Seed] = new[] { EventFields.Seed, EventFields.CosmeticSites, EventFields.SlowUpdates, EventFields.Missing },
        [OwnerView] = new[] { EventFields.View, RecordFields.By },
        [Handoff] = new[] { EventFields.MissionTimeS, RecordFields.By },
        [OwnerTakeover] = new[] { EventFields.Button, EventFields.TakeoverKey, EventFields.MissionTimeS, RecordFields.By },
        [OwnerReturn] = new[] { EventFields.TakeoverKey, EventFields.MissionTimeS, RecordFields.By },
    };

    /// <summary>
    /// The events a game subscription on the player's aircraft (or the patch on Missile.Detonate) produces, rebound whenever
    /// the aircraft changes. <c>ready</c> lists the bound ones, and the ready gate refuses a scenario that waits on one unbound.
    /// </summary>
    public static readonly IReadOnlyList<string> Subscribed = new[] { WarningOn, WarningOff, OwnLaunch, MissileEnd, Damage, Destroyed, Eject, Returned, Touchdown, Gear, PartDetached };

    public static readonly IReadOnlyList<string> BoolFields = new[] { SampleFields.Focused };

    /// <summary>Event fields outside BoolFields and NumberFields are strings.</summary>
    public static readonly IReadOnlyList<string> NumberFields = new[]
    {
        RecordFields.From, RecordFields.To, EventFields.MissileId, EventFields.RangeM, EventFields.BearingDeg, EventFields.FlightS,
        EventFields.Amount, EventFields.Parts, EventFields.HpFrac, EventFields.VsMps, EventFields.GsMps, EventFields.WPx, EventFields.HPx,
        EventFields.Maps, EventFields.RangeNm, EventFields.Frames, EventFields.MeanMs, EventFields.P95Ms, EventFields.P99Ms, EventFields.GcCount, EventFields.TraceMs, EventFields.Vsync, EventFields.FpsCap,
        EventFields.MissionTimeS, EventFields.Fps, EventFields.WallS, EventFields.MassKg, EventFields.ComXM, EventFields.ComYM, EventFields.ComZM,
        EventFields.IxxKgm2, EventFields.IyyKgm2, EventFields.IzzKgm2, EventFields.IxyKgm2, EventFields.IxzKgm2, EventFields.IyzKgm2, EventFields.Bodies,
        EventFields.Seed, EventFields.CosmeticSites, EventFields.SlowUpdates,
    };

    /// <summary>String fields with a fixed set of values; lint refuses a filter outside the set, since it could never match.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Choices = new Dictionary<string, string[]>
    {
        [RecordFields.By] = new[] { ByGame, ByAgentic, ByHuman },
        [EventFields.Result] = new[] { EventFields.Hit, EventFields.Miss },
        [EventFields.Resolution] = new[] { EventFields.Victory, EventFields.Defeat },
        [EventFields.Reason] = new[] { EventFields.ShotDown, EventFields.Terrain, EventFields.Impact, EventFields.Proximity, EventFields.SelfDestruct, EventFields.Removed },
        [EventFields.State] = SampleFields.GearStates,
        [EventFields.Device] = new[] { EventFields.Key, EventFields.Mouse },
        [EventFields.Physics] = new[] { EventFields.Simple, EventFields.Complex },
    };

    static readonly string[] TrackReasons = { Destroyed, "despawned", "disabled", CommandNames.Restart };

    /// <summary>The choices a filter on the field may take, or null for any value; kill's <c>by</c> names a unit, not a writer.</summary>
    public static string[]? FieldChoices(string name, string field) =>
        name == TrackEnd && field == EventFields.Reason ? TrackReasons : name == Kill && field == RecordFields.By ? null : Choices.GetValueOrDefault(field);
}

/// <summary>Fields of the observation events. <c>missile</c> is a spawn's name, written only for a missile the run named.</summary>
public static class EventFields
{
    public const string Missile = "missile";
    public const string MissileId = "missile_id";
    public const string Type = "type";
    public const string RangeM = "range_m";

    /// <summary>Clockwise from the player's nose, 0 to 360.</summary>
    public const string BearingDeg = "bearing_deg";

    /// <summary>
    /// The UniqueName of a launched missile's target; in ai_launch, for a unit the map places (whose UniqueName is the game's
    /// internal key), its display name and type.
    /// </summary>
    public const string Target = "target";

    /// <summary>ai_launch: the UniqueName of the unit that launched.</summary>
    public const string Shooter = "shooter";

    /// <summary>ai_launch: the range to the target at launch in nautical miles, beside <see cref="RangeM"/>.</summary>
    public const string RangeNm = "range_nm";

    /// <summary><see cref="Hit"/> when it went off on a unit or by its fuse within <see cref="Protocol.HitRangeM"/> of its target, else <see cref="Miss"/>.</summary>
    public const string Result = "result";

    public const string Reason = "reason";

    /// <summary>The missile's own clock (Missile.timeSinceSpawn), sim seconds.</summary>
    public const string FlightS = "flight_s";

    /// <summary>
    /// missile_end: the unit whose collider the missile last struck, named as ai_launch names a target, from the damageable part
    /// its impact fuse hit (Missile.PenetrateObject); empty when it struck none, as on a proximity fuse, and absent in a game
    /// build the plugin couldn't patch there, so no filter on it matches.
    /// </summary>
    public const string Struck = "struck";

    /// <summary>Damage summed over the parts hit, in part hit points (a fresh part has 100).</summary>
    public const string Amount = "amount";

    public const string Parts = "parts";
    public const string HpFrac = "hp_frac";
    public const string VsMps = "vs_mps";
    public const string GsMps = "gs_mps";

    /// <summary>The gear's new state, one of <see cref="SampleFields.GearStates"/>.</summary>
    public const string State = "state";

    public const string Hit = "hit";

    /// <summary>mission_end: how the game decided the mission for the player's side.</summary>
    public const string Resolution = "resolution", Victory = "victory", Defeat = "defeat";
    public const string Miss = "miss";

    // Why a missile ended: whether damage set it off, the arguments of Missile.Detonate, then how near its target it was.

    /// <summary>Detonated by damage it took (Missile.TakeDamage): shot down, or struck by something.</summary>
    public const string ShotDown = "shot_down";

    /// <summary>Hit the ground or the sea.</summary>
    public const string Terrain = "terrain";

    public const string Impact = "impact";
    public const string Proximity = "proximity";

    /// <summary>Detonated away from its target for any other reason, typically its seeker giving up (missed, too slow, no target).</summary>
    public const string SelfDestruct = "self_destruct";

    /// <summary>Disabled without detonating, such as destroyed with its mission.</summary>
    public const string Removed = "removed";

    /// <summary>A screenshot's PNG, relative to the run folder: <c>shots/&lt;name&gt;.png</c>.</summary>
    public const string File = "file";

    public const string WPx = "w_px";
    public const string HPx = "h_px";

    /// <summary>The loaded mission's name, as <c>ready</c> reports it.</summary>
    public const string Mission = "mission";

    /// <summary>The subscribed events bound on the player's aircraft, space-separated in <see cref="EventNames.Subscribed"/> order, then mission_end once its patch holds.</summary>
    public const string Bound = "bound";

    /// <summary>What a person pressed: <see cref="Key"/> (a keyboard or joystick button) or <see cref="Mouse"/>.</summary>
    public const string Device = "device";

    public const string Key = "key";
    public const string Mouse = "mouse";

    /// <summary>How many of the player's Rewired controller maps the run holds switched off.</summary>
    public const string Maps = "maps";

    // A frames event's figures (EventNames.Frames).
    public const string Frames = "frames", MeanMs = "mean_ms", P95Ms = "p95_ms", P99Ms = "p99_ms", GcCount = "gc_count", TraceMs = "trace_ms", Vsync = "vsync", FpsCap = "fps_cap";

    /// <summary>part_detached: the GameObject name of the part torn off.</summary>
    public const string Part = "part";

    /// <summary>potato: the graphics cuts in force, each <c>setting=value</c>, comma separated.</summary>
    public const string Overrides = "overrides";

    // A seed event's fields (EventNames.Seed); missing lists Type:Method names, comma separated.
    public const string Seed = "seed", CosmeticSites = "cosmetic_sites", SlowUpdates = "slow_updates", Missing = "missing";

    /// <summary>owner_view: the view the owner picked, as the panel's buttons name it ("behind 150 m", "cockpit").</summary>
    public const string View = "view";

    /// <summary>owner_takeover: the panel button the owner pressed, as it reads.</summary>
    public const string Button = "button";

    /// <summary>owner_takeover and owner_return: the takeover key the owner pressed, as the plugin's Keys.Takeover setting names it (F6 by default).</summary>
    public const string TakeoverKey = "takeover_key";

    /// <summary>owner_takeover and owner_return: the mission's clock (<see cref="SampleFields.MissionTimeS"/>) at the press; absent before a mission loads.</summary>
    public const string MissionTimeS = "mission_time_s";

    /// <summary>video: the frame rate it recorded at, the wall seconds the recording took, and why it stopped early (empty when it did not).</summary>
    public const string Fps = "fps", WallS = "wall_s", Stopped = "stopped";

    // A mass event's figures (EventNames.Mass): kg, m and kg m^2 in aircraft axes, the rigid bodies summed, and the physics mode.
    public const string MassKg = "mass_kg", ComXM = "com_x_m", ComYM = "com_y_m", ComZM = "com_z_m", Bodies = "bodies", Physics = "physics";
    public const string IxxKgm2 = "ixx_kgm2", IyyKgm2 = "iyy_kgm2", IzzKgm2 = "izz_kgm2", IxyKgm2 = "ixy_kgm2", IxzKgm2 = "ixz_kgm2", IyzKgm2 = "iyz_kgm2";
    public const string Simple = "simple", Complex = "complex";
}

/// <summary>
/// The sample field catalog (decision 5): every path a condition may read. A group becomes a nested object in the trace, so
/// <c>own.alt_msl_m</c> is <c>{"own": {"alt_msl_m": ...}}</c>, and a vector is an object of x, y and z (global axes: x east,
/// y up, z north; <c>cam</c> is camera space: x right, y up, z forward). A list reads as its <c>count</c>, a list of strings
/// also as one space-separated string, and a keyed list's items by their key: <c>threats.missiles.m1.range_m</c>, written in
/// the catalog as <c>threats.missiles.*.range_m</c>, and <c>contacts.&lt;UniqueName&gt;.live</c>. The <c>ui</c> group holds a list
/// of instances per watched name, read as <c>ui.&lt;name&gt;.count</c> (visible ones) and <c>enabled_count</c> (every listed one);
/// named checks read the instances themselves. Units are in the names: MSL versus AGL, true airspeed versus ground speed.
/// </summary>
public static class SampleFields
{
    // Groups and the names inside them, as the plugin writes them.
    public const string Own = "own";
    public const string Contacts = "contacts";
    public const string Threats = "threats";
    public const string Missiles = "missiles";
    public const string Rwr = "rwr";
    public const string Fly = "fly";

    /// <summary>
    /// While a camera step's attached camera holds: where the camera sits in its unit's own frame, measured from the two
    /// transforms as the step's terms put it (hdg_deg clockwise from the nose, pitch_deg above the wing plane), absent otherwise;
    /// with <see cref="FovDeg"/> while the step's fov_deg holds.
    /// </summary>
    public const string Camera = "camera";

    /// <summary>The running mission: <see cref="TimeS"/>, its clock as the game keeps it (MissionManager.MissionTime, Time.timeSinceLevelLoad in single player).</summary>
    public const string Mission = "mission";

    public const string TimeS = "time_s";

    public const string DistanceM = "distance_m";
    public const string FovDeg = "fov_deg";
    public const string Count = "count";
    public const string Id = "id";
    public const string Name = "name";
    public const string Type = "type";
    public const string Alive = "alive";
    public const string Pos = "pos";
    public const string X = "x";
    public const string Y = "y";
    public const string Z = "z";
    public const string AltMslM = "alt_msl_m";

    /// <summary>Unit.radarAlt: above ground or a ship's deck, refreshed at 10 Hz in game.</summary>
    public const string AltAglM = "alt_agl_m";

    /// <summary>True airspeed: velocity minus the wind.</summary>
    public const string TasMps = "tas_mps";

    /// <summary>Ground speed: the horizontal part of the velocity.</summary>
    public const string GsMps = "gs_mps";

    /// <summary>As the HUD reads it: Unit.speed over the speed of sound at that altitude (MachIndicator.cs).</summary>
    public const string Mach = "mach";

    /// <summary>An own missile's Unit.speed, its rigidbody's speed on its latest physics step, which its supersonic drag divides by the speed of sound (Missile.cs:1256, 1558).</summary>
    public const string SpeedMps = "speed_mps";

    /// <summary>An own missile's speed and Mach at launch: Missile.startingVelocity, which its first physics step reads as its speed, at its launch altitude.</summary>
    public const string LaunchSpeedMps = "launch_speed_mps", LaunchMach = "launch_mach";

    /// <summary>Where the nose points, compass degrees.</summary>
    public const string HdgDeg = "hdg_deg";

    /// <summary>Where the aircraft goes over the ground, compass degrees.</summary>
    public const string TrackDeg = "track_deg";

    public const string PitchDeg = "pitch_deg";

    /// <summary>Positive with the right wing down.</summary>
    public const string RollDeg = "roll_deg";

    public const string VsMps = "vs_mps";
    public const string VelMps = "vel_mps";

    /// <summary>Aircraft.gForce: kinematic |dv|/g with no +1 g, not the HUD's load factor.</summary>
    public const string GKin = "g_kin";

    /// <summary>
    /// Load factor along the aircraft's up axis with gravity in: 1 in level flight. The game's own G limiter's measure,
    /// Vector3.Dot(Aircraft.accel + Vector3.up, transform.up) (ControlsFilter.cs:494).
    /// </summary>
    public const string LoadG = "load_g";

    // Body rates in deg/s from the cockpit rigidbody's angular velocity in its own frame (as ControlsFilter.Filter reads it,
    // ControlsFilter.cs:959), signed as pitch_deg, roll_deg and hdg_deg move: nose up, right wing down, nose right.
    public const string PitchRateDps = "pitch_rate_dps";
    public const string RollRateDps = "roll_rate_dps";
    public const string YawRateDps = "yaw_rate_dps";

    /// <summary>Angle of attack: the air-relative velocity's angle below the nose in the body's vertical plane, positive nose above it (AoALimiter's sign, ControlsFilter.cs:667-668).</summary>
    public const string AoaDeg = "aoa_deg";

    /// <summary>Sideslip: the air-relative velocity's angle out of that plane, positive when the aircraft moves to the right of its nose.</summary>
    public const string SideslipDeg = "sideslip_deg";

    /// <summary>
    /// Equivalent airspeed: tas_mps scaled by the square root of Unit.airDensity over 1.225, the sea-level density the fly-by-wire's
    /// dynamic pressure is measured against (ControlsFilter.cs:226-227). The game shows no indicated airspeed.
    /// </summary>
    public const string EasMps = "eas_mps";

    /// <summary>What flies the player's pilot (Pilot.currentState): one of <see cref="PilotStates"/>.</summary>
    public const string Pilot = "pilot";

    /// <summary>
    /// The control chain around Aircraft.FilterInputs (Aircraft.cs:1602-1613, the relaxed stability controller then the
    /// ControlsFilter, fly-by-wire included) on its latest physics step: <see cref="In"/> what the pilot, the player's own state,
    /// the hold or the game's AI demanded, <see cref="Out"/> what the control surfaces got. In the game's own sign, as
    /// <see cref="Inputs"/>: positive pitch pushes the nose down. Absent when no pilot filtered inputs in the last 0.25 s.
    /// </summary>
    public const string Ctl = "ctl";

    public const string In = "in";
    public const string Out = "out";

    /// <summary>
    /// The fly-by-wire (ControlsFilter.FlyByWire) on its latest step, absent when it did not run in the last 0.25 s: an aircraft
    /// without one, or below the filter's minimum speed (25 m/s) or 1 m of radar altitude (ControlsFilter.cs:956).
    /// </summary>
    public const string Fbw = "fbw";

    /// <summary>The pitch rate the fly-by-wire steers to, targetPitchAngVel (ControlsFilter.cs:241-253), signed as <see cref="PitchRateDps"/>.</summary>
    public const string TargetPitchRateDps = "target_pitch_rate_dps";

    /// <summary>
    /// limitFactorSmoothed (ControlsFilter.cs:229, 253), 0 to 1: at 1 the pitch rate target is the g-limited one, at 0 the
    /// stick times maxPitchAngularVel; it eases to 1 with flight assist on or above 1.2 times the corner dynamic pressure.
    /// </summary>
    public const string LimitFactor = "limit_factor";

    /// <summary>
    /// The fixed-wing autopilot (AutopilotPlane.AutoAim), which the hold and every game AI state fly with, on its latest step;
    /// absent when it did not steer the player's aircraft in the last 0.25 s.
    /// </summary>
    public const string Ap = "ap";

    /// <summary>The aim point AutoAim was given: its altitude and its range from the aircraft.</summary>
    public const string AimAltMslM = "aim_alt_msl_m";

    public const string AimRangeM = "aim_range_m";

    /// <summary>The climb angle of the direction AutoAim steers the flight path to (its waypointDelta, AutopilotPlane.cs:56-60).</summary>
    public const string SteerClimbDeg = "steer_climb_deg";

    // The errors AutoAim hands its PID (AutopilotPlane.cs:121), as target minus current in the sample's signs: positive pitch
    // wants the flight path up, positive yaw the nose right, positive roll the right wing down.
    public const string PitchErrDeg = "pitch_err_deg";
    public const string YawErrDeg = "yaw_err_deg";
    public const string RollErrDeg = "roll_err_deg";

    /// <summary>
    /// Where the player's aircraft is against the runway the game's landing AI picked (the runwayUsage of AIPilotLandingState or
    /// AIPilotShortLandingState), at sample time; present only while one of them flies the pilot and holds a runway. Measured from
    /// the runway's touchdown point (RunwayUsage.GetTouchdownPoint, Airbase.cs:207-213: the start of a runway of 500 m or less, a
    /// carrier's deck among them, and 20 to 300 m into a longer one) along its landing direction, where a moving deck is now rather
    /// than where the AI leads it to.
    /// </summary>
    public const string Land = "land";

    /// <summary>Over the ground off the centreline through the touchdown point: positive right of it, looking along the landing direction.</summary>
    public const string LateralM = "lateral_m";

    /// <summary>
    /// Above the runway's glideslope, negative below it: the game's own RunwayUsage.GetGlideslopeError (Airbase.cs:233-247), a slope
    /// of 0.06 up from the touchdown point by the distance over the ground, raised by the aircraft's spawnOffset.y. The approach steers
    /// to a point on the slope along the runway instead (GetNearestGlideslopePoint), so off the centreline this reads lower than that.
    /// </summary>
    public const string GlideslopeM = "glideslope_m";

    /// <summary>Over the ground along the landing direction to the touchdown point: positive short of it, negative past it.</summary>
    public const string ToTouchdownM = "to_touchdown_m";

    /// <summary>
    /// Every engine of the player's aircraft (Aircraft.engineStates then Aircraft.engines, Aircraft.cs:431-433), keyed by its index
    /// from 0 as a string: <c>own.engines.0.thrust_n</c>.
    /// </summary>
    public const string Engines = "engines";

    /// <summary>An engine's GameObject name.</summary>
    public const string Part = "part";

    /// <summary>IEngine.GetThrust: the force the engine applies, in newtons (JetNozzle.cs:409, DuctedFan.cs:380); 0 for a turboshaft that drives a rotor or a fan.</summary>
    public const string ThrustN = "thrust_n";

    public const string MaxThrustN = "max_thrust_n";

    /// <summary>IEngine.GetRPMRatio: rpm over its maximum.</summary>
    public const string RpmFrac = "rpm_frac";

    public const string FuelFrac = "fuel_frac";
    public const string Gear = "gear";

    /// <summary>
    /// How far the player's air brake is open, 0 to 1: the most open of its Airbrake components (openAmount, Airbrake.cs:66-67)
    /// and split control surfaces (splitAmount over maxSplit, ControlSurfaceJob_Math.cs:76-80). Both open only at a throttle of
    /// exactly 0, so an idle throttle above it reads 0; a split surface also opens with yaw. Absent for an aircraft with neither.
    /// </summary>
    public const string Airbrake = "airbrake";

    /// <summary>
    /// How far the player's afterburner is lit, 0 to 1: the highest afterburnerAmount of the afterburner stages on its jet
    /// nozzles (JetNozzle.cs:48), the share of each stage's thrust the engine adds (JetNozzle.cs:121), and from 0.01 the flame the
    /// game draws (JetNozzle.cs:55-66). It eases toward its target (JetNozzle.cs:53), so it lags the throttle, and stays 0 below 85%
    /// rpm or below the stage's throttle start (JetNozzle.cs:402). Absent for an aircraft with no afterburner.
    /// </summary>
    public const string Afterburner = "afterburner";

    public const string Inputs = "inputs";
    public const string Pitch = "pitch";
    public const string Roll = "roll";
    public const string Yaw = "yaw";
    public const string Throttle = "throttle";
    public const string Brake = "brake";

    /// <summary>The selected weapon station: its weapon's name, ammo, whether it can fire now, and whether a safety holds it.</summary>
    public const string Station = "station";

    public const string Ammo = "ammo";
    public const string Ready = "ready";
    public const string Safety = "safety";

    /// <summary>
    /// Every weapon station of the player's aircraft (Unit.weaponStations), keyed by its index from 0 as a string, the number
    /// <c>act station=</c> takes and WeaponStation.Number holds: <c>own.stations.1.ammo</c>. Each holds its weapon's name, its
    /// ammo and whether it can fire now, as <see cref="Station"/> reads the selected one.
    /// </summary>
    public const string Stations = "stations";

    /// <summary>A station's WeaponInfo.weaponName, as <c>own.station.name</c> reads the selected one.</summary>
    public const string Weapon = "weapon";

    /// <summary>The target list's UniqueNames in order, space-separated once read; the first is the primary.</summary>
    public const string Target = "target";

    /// <summary>The parts' hit points as a fraction of new, a detached part counting as none. The framework's measure: the game shows none.</summary>
    public const string HpFrac = "hp_frac";

    public const string Side = "side";

    /// <summary>A contact's position is live (spotted in the last 4 s, or friendly) rather than frozen where last seen.</summary>
    public const string Live = "live";

    public const string RangeM = "range_m";

    /// <summary>Clockwise from the player's nose, 0 to 360.</summary>
    public const string BearingDeg = "bearing_deg";

    /// <summary>
    /// The HUD marker of a known missile: <see cref="MarkerLive"/>, <see cref="MarkerOutdated"/> or <see cref="MarkerNone"/>, by
    /// the rule of the HUD in use (<see cref="ObservationRules.MissileMarker"/>).
    /// </summary>
    public const string Marker = "marker";

    /// <summary>Unit vector from the camera to where the HUD marker shows the missile, in camera space; absent without a position.</summary>
    public const string Cam = "cam";

    public const string Detected = "detected";
    public const string IsTarget = "is_target";
    public const string AgeS = "age_s";
    public const string Mode = "mode";
    public const string AltErrM = "alt_err_m";
    public const string HdgErrDeg = "hdg_err_deg";
    /// <summary>A face hold's degrees between the aircraft's nose and the line to what it faces; a gun aim's between the gun line and the line from the gun to its lead point.</summary>
    public const string BoresightErrDeg = "boresight_err_deg";

    /// <summary>The game holds the Windows foreground, so a person's keys and clicks would reach it.</summary>
    public const string Focused = "focused";

    /// <summary>The full map is open (DynamicMap.mapMaximized), as the Map key or the map button leaves it.</summary>
    public const string MapOpen = "map_open";

    /// <summary>The full map's zoom level (DynamicMap.GetZoomLevel), 1 to 40, which the mouse wheel's Zoom View changes.</summary>
    public const string MapZoom = "map_zoom";

    /// <summary>
    /// The flight HUD: <see cref="Mode"/> is the game's HUD mode (HUDModeManager.CurrentMode), <see cref="Hud3d"/> for the cockpit's
    /// physical HUD or <see cref="Hud2d"/> for the screen canvas, absent before the manager exists; <see cref="Shown"/> is true while
    /// the flight HUD's canvas is active, which PilotPlayerState.LeaveState turns off. In 3D mode the canvas's compass is hidden and
    /// the HUD is meshes the <c>ui</c> readback cannot watch, so a check that the HUD stayed up reads <c>hud.shown</c>.
    /// </summary>
    public const string Hud = "hud";

    public const string Shown = "shown";
    public const string Hud3d = "3d", Hud2d = "2d";

    /// <summary>Wall milliseconds the plugin spent reading the game and serializing this sample, before writing it.</summary>
    public const string SampleMs = "sample_ms";

    /// <summary><c>mods.&lt;guid&gt;.&lt;key&gt;</c>: what a plugin's public <see cref="AgenticState"/>() returned (decision 6); the ready reply lists those plugins' GUIDs under it.</summary>
    public const string Mods = "mods";

    /// <summary>
    /// The GUIDs whose <see cref="AgenticState"/>() a trace sample leaves out of <see cref="Mods"/> because it serialized the same
    /// as the block last written for that GUID; a reader carries that block forward. A GUID in neither returned nothing.
    /// </summary>
    public const string ModsUnchanged = "mods_unchanged";

    /// <summary>The parameterless method a mod's plugin class declares for internal state it neither draws, logs nor configures.</summary>
    public const string AgenticState = "AgenticState";

    /// <summary>The game's screen in pixels, <see cref="WPx"/> by <see cref="HPx"/>, which UI positions are measured in.</summary>
    public const string Screen = "screen";

    /// <summary>The UI readback: per watched GameObject name, every instance whose Graphic is enabled and active in the hierarchy.</summary>
    public const string Ui = "ui";

    /// <summary><c>ui.&lt;name&gt;.enabled_count</c>: every listed instance, visible or not; <c>count</c> is the visible ones.</summary>
    public const string EnabledCount = "enabled_count";

    // One UI instance.

    /// <summary>
    /// Seen on screen: its parent canvases enabled, not <see cref="Culled"/>, its <see cref="Alpha"/> above zero and its rect at
    /// least partly on screen.
    /// </summary>
    public const string Visible = "visible";

    /// <summary>The centre of the rect's screen bounds, in pixels from the left edge.</summary>
    public const string XPx = "x_px";

    /// <summary>The centre of the rect's screen bounds, in pixels from the top edge, like the PNGs.</summary>
    public const string YPx = "y_px";

    public const string WPx = "w_px";
    public const string HPx = "h_px";

    /// <summary>The rect's rotation, counter-clockwise from screen up, 0 to 360: an arrow drawn pointing up reads 0, pointing left 90.</summary>
    public const string RotDeg = "rot_deg";

    /// <summary>
    /// The graphic's colour alpha times its CanvasRenderer alpha (what CrossFadeAlpha fades) times the alpha of every enabled
    /// CanvasGroup above it, up to one that ignores its parents.
    /// </summary>
    public const string Alpha = "alpha";

    /// <summary>Every Canvas from the instance up to the root is enabled.</summary>
    public const string Canvas = "canvas";

    /// <summary>A RectMask2D culled it (CanvasRenderer.cull): its rect lies wholly outside the mask, so nothing of it is drawn.</summary>
    public const string Culled = "culled";

    /// <summary>A text graphic's string (TextMeshPro or UI.Text); absent for any other graphic.</summary>
    public const string Text = "text";

    public const string MarkerLive = "live";
    public const string MarkerOutdated = "outdated";
    public const string MarkerNone = "none";
    public const string Friendly = "friendly";
    public const string Hostile = "hostile";
    public const string Neutral = "neutral";
    public static readonly string[] GearStates = { "up", "down", "extending", "retracting", "unknown" };

    /// <summary>
    /// <see cref="Pilot"/>'s values: the player's own state (PilotPlayerState), the framework's hold inside it, the game's combat,
    /// takeoff, landing (AIPilotLandingState or AIPilotShortLandingState) and taxi AI, parked, or any other state.
    /// </summary>
    public static readonly string[] PilotStates = { "player", "hold", "path", "gun", "combat", "takeoff", "landing", "taxi", "parked", "other" };

    // Paths the code reads by name.
    public const string OwnType = Own + "." + Type;
    public const string OwnName = Own + "." + Name;
    public const string OwnAlive = Own + "." + Alive;
    public const string OwnAltMslM = Own + "." + AltMslM;
    public const string OwnAltAglM = Own + "." + AltAglM;
    public const string OwnTasMps = Own + "." + TasMps;
    public const string OwnHdgDeg = Own + "." + HdgDeg;
    public const string OwnRollDeg = Own + "." + RollDeg;
    public const string OwnGear = Own + "." + Gear;
    public const string FlyMode = Fly + "." + Mode;
    public const string HudMode = Hud + "." + Mode;
    public const string HudShown = Hud + "." + Shown;
    public const string ThreatsMissiles = Threats + "." + Missiles;
    public const string OwnPilot = Own + "." + Pilot;
    public const string OwnEngines = Own + "." + Engines;
    public const string OwnStations = Own + "." + Stations;

    /// <summary>
    /// The player's missiles in flight, keyed by launch number: <c>own.missiles.1</c> is the first the player launched in the
    /// mission. Each is listed from its first physics step, when its speed is set, until it detonates or is destroyed (its
    /// missile_end).
    /// </summary>
    public const string OwnMissiles = Own + "." + Missiles;
    public const string MissionTimeS = Mission + "." + TimeS;

    /// <summary>
    /// The physics steps the running mission has completed since MissionManager.StartMission, the clock <c>at_step</c> counts on:
    /// a pilot that reads step s from a sample stamps s + k to act k steps on.
    /// </summary>
    public const string MissionStep = Mission + "." + Step;
    public const string Step = "step";

    /// <summary>Stands for an item's key in a catalog path.</summary>
    public const string AnyKey = "*";

    /// <summary>
    /// Lists whose items a path names by a key field: <c>threats.missiles.m1</c> is the missile spawned as m1, and
    /// <c>contacts.SAM1</c> the contact whose UniqueName is SAM1.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> KeyedLists = new Dictionary<string, string>
    {
        [ThreatsMissiles] = Name, [Contacts] = Name, [OwnEngines] = Name, [OwnStations] = Name, [OwnMissiles] = Name, [TruthFields.AiList] = Name, [TruthFields.UnitList] = Name, [TruthFields.MissileList] = Name,
        [TruthFields.OwnMissileList] = Name,
    };

    /// <summary>Paths written as true/false.</summary>
    public static readonly IReadOnlyList<string> Bools = new[] { OwnAlive, P(Own, Station, Ready), P(Own, Station, Safety), P(OwnStations, AnyKey, Ready), P(Contacts, AnyKey, Live), Focused, MapOpen, HudShown }.Concat(HangarRules.Bools).ToArray();

    /// <summary>Paths written as strings.</summary>
    public static readonly IReadOnlyList<string> Strings = new[]
    {
        OwnName, OwnType, OwnGear, P(Own, Station, Name), P(Own, Target), P(Contacts, AnyKey, Name), P(Contacts, AnyKey, Type), P(Contacts, AnyKey, Side),
        P(ThreatsMissiles, AnyKey, Name), P(ThreatsMissiles, AnyKey, Type), P(ThreatsMissiles, AnyKey, Marker), FlyMode,
        OwnPilot, P(OwnEngines, AnyKey, Name), P(OwnEngines, AnyKey, Type), P(OwnEngines, AnyKey, Part), P(OwnStations, AnyKey, Name), P(OwnStations, AnyKey, Weapon), P(OwnMissiles, AnyKey, Name), P(OwnMissiles, AnyKey, Type), P(Camera, Mode), P(Camera, Target), HudMode,
    }.Concat(HangarRules.Strings).ToArray();

    /// <summary>Paths written as numbers.</summary>
    public static readonly IReadOnlyList<string> Numbers = new[]
    {
        P(Own, Id), P(Own, Pos, X), P(Own, Pos, Y), P(Own, Pos, Z), OwnAltMslM, OwnAltAglM, OwnTasMps, P(Own, GsMps), P(Own, Mach),
        OwnHdgDeg, P(Own, TrackDeg), P(Own, PitchDeg), OwnRollDeg, P(Own, VsMps), P(Own, VelMps, X), P(Own, VelMps, Y), P(Own, VelMps, Z),
        P(Own, GKin), P(Own, FuelFrac), P(Own, Inputs, Pitch), P(Own, Inputs, Roll), P(Own, Inputs, Yaw), P(Own, Inputs, Throttle),
        P(Own, Inputs, Brake), P(Own, Airbrake), P(Own, Afterburner), P(Own, Station, Ammo), P(Own, Target, Count), P(Own, HpFrac), P(Contacts, Count), P(ThreatsMissiles, Count), P(Threats, Rwr, Count),
        P(Contacts, AnyKey, Id), P(Contacts, AnyKey, Pos, X), P(Contacts, AnyKey, Pos, Y), P(Contacts, AnyKey, Pos, Z), P(Contacts, AnyKey, RangeM),
        P(Contacts, AnyKey, BearingDeg), P(ThreatsMissiles, AnyKey, Id), P(ThreatsMissiles, AnyKey, RangeM), P(ThreatsMissiles, AnyKey, BearingDeg),
        P(ThreatsMissiles, AnyKey, Cam, X), P(ThreatsMissiles, AnyKey, Cam, Y), P(ThreatsMissiles, AnyKey, Cam, Z),
        P(Ui, AnyKey, Count), P(Ui, AnyKey, EnabledCount), P(Screen, WPx), P(Screen, HPx), P(Fly, AltErrM), P(Fly, HdgErrDeg), P(Fly, BoresightErrDeg), MapZoom, SampleMs,
        P(Own, LoadG), P(Own, PitchRateDps), P(Own, RollRateDps), P(Own, YawRateDps), P(Own, AoaDeg), P(Own, SideslipDeg), P(Own, EasMps),
        P(Own, Ctl, In, Pitch), P(Own, Ctl, In, Roll), P(Own, Ctl, In, Yaw), P(Own, Ctl, Out, Pitch), P(Own, Ctl, Out, Roll), P(Own, Ctl, Out, Yaw),
        P(Own, Fbw, TargetPitchRateDps), P(Own, Fbw, LimitFactor),
        P(Own, Ap, AimAltMslM), P(Own, Ap, AimRangeM), P(Own, Ap, SteerClimbDeg), P(Own, Ap, PitchErrDeg), P(Own, Ap, YawErrDeg), P(Own, Ap, RollErrDeg),
        P(Own, Land, LateralM), P(Own, Land, GlideslopeM), P(Own, Land, ToTouchdownM),
        P(OwnEngines, Count), P(OwnEngines, AnyKey, ThrustN), P(OwnEngines, AnyKey, MaxThrustN), P(OwnEngines, AnyKey, RpmFrac), P(OwnEngines, AnyKey, Throttle),
        P(OwnStations, Count), P(OwnStations, AnyKey, Ammo),
        P(OwnMissiles, Count), P(OwnMissiles, AnyKey, Id), P(OwnMissiles, AnyKey, SpeedMps), P(OwnMissiles, AnyKey, Mach), P(OwnMissiles, AnyKey, AltMslM),
        P(OwnMissiles, AnyKey, LaunchSpeedMps), P(OwnMissiles, AnyKey, LaunchMach),
        P(Camera, DistanceM), P(Camera, HdgDeg), P(Camera, PitchDeg), P(Camera, FovDeg), MissionTimeS, MissionStep,
    }.Concat(HangarRules.Numbers).ToArray();

    /// <summary>Every path a condition may read; a keyed list's item paths with <see cref="AnyKey"/> for the key.</summary>
    public static readonly IReadOnlyList<string> All = Numbers.Concat(Bools).Concat(Strings).ToList();

    /// <summary>String paths with a fixed set of values; lint refuses an <c>eq</c> outside the set.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Choices = new Dictionary<string, string[]>
    {
        [OwnGear] = GearStates,
        [P(Contacts, AnyKey, Side)] = new[] { Friendly, Hostile, Neutral },
        [P(ThreatsMissiles, AnyKey, Marker)] = new[] { MarkerLive, MarkerOutdated, MarkerNone },
        [FlyMode] = CommandArgs.FlyModes,
        [OwnPilot] = PilotStates,
        [HudMode] = new[] { Hud3d, Hud2d },
        [HangarRules.BlockedPath] = HangarRules.BlockedReasons,
    };

    static string P(params string[] parts) => string.Join(".", parts);
}

/// <summary>
/// The truth tier (decision 5): what no player could see, never in a sample. It is in <c>state tier=truth</c>, read when
/// called, and in trace records of kind <see cref="RecordKinds.Truth"/>, written beside every sample only when a scenario's
/// steps read a truth path (<see cref="Protocol.TruthFlag"/>). A condition reads one tier, so lint refuses one that mixes
/// truth paths with player-tier ones. The block holds:
/// <list type="bullet">
/// <item><c>ai</c>: per game AI aircraft, keyed by UniqueName like contacts, its pilot's state (Pilot.GetCurrentState; a
/// combat state with no display name yet is in its first mode, Flying To Target, and any other state without one reads as
/// its class), its target and weapon as its combat AI chose them (a target the map places reads as its display name and
/// type), how many points of an <c>ai path</c> it has reached, where it is and its range from the player, as <c>units</c>
/// gives them. It holds up to <see cref="Protocol.MaxContacts"/> AI aircraft, nearest first, so it reaches aircraft that
/// <c>units</c> and <c>contacts</c> miss when nearer ground units fill them. The player's own pilot is in the list too, keyed
/// <see cref="Own"/>: <c>player controlled</c> while its own state flies it (Fly's hold included), and the game AI state's
/// name, target and weapon while <c>fly mode=ai|takeoff|land|taxi</c> hands it to one.</item>
/// <item><c>units</c>: every unit the mission places or a spawn names but the player's own aircraft, keyed by UniqueName:
/// where it is, its side, whether it is alive, its velocity if it moves, its range from the player, how far the player tier's
/// position of it is from the truth (<see cref="TrackErrorM"/>), and whether a side hostile to the player tracks it.</item>
/// <item><c>missiles</c>: every missile in flight, a spawned one keyed by its spawn name and any other only counted (story.md
/// tells it by its id): its owner, target, seeker and seeker mode, and its range to its target.</item>
/// <item><see cref="SeenByEnemy"/>: whether a side hostile to the player holds a track on the player's aircraft, and how old
/// the freshest such track is.</item>
/// <item><c>factions</c>: per faction, keyed by its name, the aircraft its HQ can still field (<see cref="Supply"/>,
/// FactionHQ.AircraftSupply, every type the supply has held, so one used up reads 0) and its live units (<see cref="SampleFields.Alive"/>),
/// both counted by unit type: <c>truth.factions.Primeva.supply.COIN</c>. A type the faction has no live unit of is absent.</item>
/// </list>
/// The <see cref="EventNames.AiLaunch"/> event is truth tier too.
/// </summary>
public static class TruthFields
{
    public const string Truth = "truth";
    public const string Ai = "ai";
    public const string Units = "units";
    public const string Missiles = "missiles";
    public const string OwnMissiles = "own_missiles";
    public const string Factions = "factions";
    public const string Supply = "supply";

    /// <summary>The player's own pilot's key in the AI list: <c>truth.ai.own.state</c>.</summary>
    public const string Own = "own";
    public const string State = "state";
    public const string Target = "target";
    public const string Weapon = "weapon";
    public const string PointsReached = "points_reached";

    /// <summary>
    /// The smallest <c>range_m</c> in the AI list over every entry but <see cref="Own"/>, whose range is 0: the nearest AI
    /// aircraft's range from the player, read as <c>truth.ai.nearest_range_m</c>. The runner works it out from the list as it reads
    /// the trace, since a path names an entry by its UniqueName and none names the nearest. Absent while no entry has a range.
    /// </summary>
    public const string NearestRangeM = "nearest_range_m";

    /// <summary>
    /// A unit's distance from where the player tier shows it: 0 while its track is live, growing once the track is outdated
    /// and frozen; absent while the player's side has no track on it. Truth may read what the player knows, never the reverse.
    /// </summary>
    public const string TrackErrorM = "track_error_m";

    /// <summary>A side hostile to the player (not the unit's own) holds a track on it, live or outdated (FactionHQ.trackingDatabase).</summary>
    public const string SeenByEnemy = "seen_by_enemy";

    /// <summary>Seconds since the freshest such track was last spotted; the game counts a track live under 4 s (TrackingInfo.cs:82-89). Absent with none.</summary>
    public const string SeenByEnemyAgeS = "seen_by_enemy_age_s";

    /// <summary>A missile's owner: the unit that launched it, named as <see cref="Target"/> is; empty for a spawned missile.</summary>
    public const string Owner = "owner";

    /// <summary>The seeker's kind as the game names it: ARH, SARH, IR, ARAD, Laser, Optical, INS (MissileSeeker.GetSeekerType).</summary>
    public const string Seeker = "seeker";

    /// <summary>Missile.seekerMode: <see cref="ActiveLock"/>, <see cref="ActiveSearch"/> or <see cref="Passive"/> (Missile.cs:79-84).</summary>
    public const string SeekerMode = "seeker_mode";

    public const string ActiveLock = "active_lock";
    public const string ActiveSearch = "active_search";
    public const string Passive = "passive";
    public static readonly string[] SeekerModes = { ActiveLock, ActiveSearch, Passive };

    /// <summary>The AI aircraft list's path: <c>truth.ai.Bandit1.state</c> is Bandit1's.</summary>
    public const string AiList = Truth + "." + Ai;

    /// <summary>The unit list's path: <c>truth.units.SAM1.pos.x</c> is SAM1's.</summary>
    public const string UnitList = Truth + "." + Units;

    /// <summary>The missile list's path: <c>truth.missiles.m1.seeker_mode</c> is the missile spawned as m1.</summary>
    public const string MissileList = Truth + "." + Missiles;

    /// <summary>
    /// The player's missiles in flight, keyed by launch number as <see cref="SampleFields.OwnMissiles"/> is:
    /// <c>truth.own_missiles.1.range_m</c> is the first's range to its current target.
    /// </summary>
    public const string OwnMissileList = Truth + "." + OwnMissiles;

    /// <summary>How fast a missile's range to its target shrinks, m/s, negative while it opens: the relative velocity along the line between them.</summary>
    public const string ClosingMps = "closing_mps";

    /// <summary>The faction block's path: <c>truth.factions.Primeva.alive.FleetCarrier1</c> counts Primeva's live fleet carriers.</summary>
    public const string FactionList = Truth + "." + Factions;

    public const string SeenByEnemyPath = Truth + "." + SeenByEnemy;
    public const string SeenByEnemyAgePath = Truth + "." + SeenByEnemyAgeS;

    /// <summary>The <c>state</c> an AI aircraft flying an <c>ai path</c> shows.</summary>
    public const string PathState = "agentic path";

    /// <summary>The game's name for a combat AI's first mode, which it shows only once it comes back to it (AIPilotCombatModes.cs:1090).</summary>
    public const string FlyingToTarget = "Flying To Target";

    /// <summary>Truth paths written as strings.</summary>
    public static readonly IReadOnlyList<string> Strings = new[]
    {
        P(AiList, SampleFields.Name), P(AiList, SampleFields.Type), P(AiList, State), P(AiList, Target), P(AiList, Weapon),
        P(UnitList, SampleFields.Name), P(UnitList, SampleFields.Type), P(UnitList, SampleFields.Side),
        P(MissileList, SampleFields.Name), P(MissileList, SampleFields.Type), P(MissileList, Owner), P(MissileList, Target), P(MissileList, Seeker),
        P(MissileList, SeekerMode), P(OwnMissileList, SampleFields.Name), P(OwnMissileList, Target),
    };

    /// <summary>Truth paths written as true/false.</summary>
    public static readonly IReadOnlyList<string> Bools = new[] { P(UnitList, SampleFields.Alive), P(UnitList, SeenByEnemy), SeenByEnemyPath };

    /// <summary>Truth paths written as numbers.</summary>
    public static readonly IReadOnlyList<string> Numbers = new[]
    {
        AiList + "." + SampleFields.Count, P(AiList, SampleFields.Id), P(AiList, SampleFields.Pos, SampleFields.X), P(AiList, SampleFields.Pos, SampleFields.Y),
        P(AiList, SampleFields.Pos, SampleFields.Z), P(AiList, SampleFields.RangeM), P(AiList, PointsReached), AiList + "." + NearestRangeM,
        UnitList + "." + SampleFields.Count, P(UnitList, SampleFields.Id), P(UnitList, SampleFields.Pos, SampleFields.X), P(UnitList, SampleFields.Pos, SampleFields.Y),
        P(UnitList, SampleFields.Pos, SampleFields.Z), P(UnitList, SampleFields.VelMps, SampleFields.X), P(UnitList, SampleFields.VelMps, SampleFields.Y),
        P(UnitList, SampleFields.VelMps, SampleFields.Z), P(UnitList, SampleFields.RangeM), P(UnitList, TrackErrorM), P(UnitList, SeenByEnemyAgeS),
        MissileList + "." + SampleFields.Count, P(MissileList, SampleFields.Id), P(MissileList, SampleFields.RangeM), SeenByEnemyAgePath,
        OwnMissileList + "." + SampleFields.Count, P(OwnMissileList, SampleFields.Id), P(OwnMissileList, SampleFields.Pos, SampleFields.X),
        P(OwnMissileList, SampleFields.Pos, SampleFields.Y), P(OwnMissileList, SampleFields.Pos, SampleFields.Z), P(OwnMissileList, SampleFields.RangeM), P(OwnMissileList, ClosingMps),
        P(FactionList, Supply, SampleFields.AnyKey), P(FactionList, SampleFields.Alive, SampleFields.AnyKey),
    };

    /// <summary>Every truth path a condition may read, each list's items with <see cref="SampleFields.AnyKey"/> for the key.</summary>
    public static readonly IReadOnlyList<string> All = Numbers.Concat(Bools).Concat(Strings).ToList();

    /// <summary>Truth string paths with a fixed set of values; lint refuses an <c>eq</c> outside the set.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Choices = new Dictionary<string, string[]>
    {
        [P(UnitList, SampleFields.Side)] = new[] { SampleFields.Friendly, SampleFields.Hostile, SampleFields.Neutral },
        [P(MissileList, SeekerMode)] = SeekerModes,
    };

    public static bool IsTruthPath(string path) => path.StartsWith(Truth + ".", System.StringComparison.Ordinal);

    static string P(string list, params string[] field) => list + "." + SampleFields.AnyKey + "." + string.Join(".", field);
}
