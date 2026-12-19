using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NoAgenticFramework.Shared;
using NuclearOption.DedicatedServer.Commands;
using NuclearOption.ModdingApi;
using NuclearOption.Networking;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// The in-game half of the framework. Inert unless the game was launched with <c>-agentic &lt;run folder&gt;</c>; then it
/// registers its commands on the game's own loopback command server, writes the trace, and flies through <see cref="Fly"/>.
/// It never decides pass or fail: the runner judges the trace.
/// </summary>
[BepInPlugin(Protocol.PluginGuid, Protocol.PluginName, Protocol.PluginVersion)]
public sealed class Plugin : BaseUnityPlugin
{
    internal static ManualLogSource Log = null!;

    Trace? trace;
    Observation? observation;
    readonly UiReadback ui = new();
    readonly HeldButtons held = new();
    VideoRecorder? video;
    InputLock? inputLock;
    NoActivate? noActivate;
    Action<JsonTextWriter, Dictionary<string, string>?>? writeSample;
    readonly AgentNotice notice = new();

    /// <summary>The truth block, written as a truth record beside every sample, only when the run was launched with <see cref="Protocol.TruthFlag"/>.</summary>
    Action<JsonTextWriter>? writeTruth;
    string runDir = "";
    string? replayError;
    List<Dictionary<string, object?>>? plugins;
    List<Dictionary<string, object>>? discovered;
    bool quitRequested;
    bool steamMp, multiplayerTold;
    AirbaseSpawn? airbaseSpawn;
    Respawn? respawn;
    float lastCommandAt;

    /// <summary>A `launch --input` session: a person flies with physical input and sends no commands, so the idle watchdog stays off.</summary>
    bool personDriving;

    /// <summary>The run started with the game's sound off (no <c>--sound</c>), which a hand-back after a takeover restores.</summary>
    bool muted;

    /// <summary>The owner holds the controls after the takeover key (<see cref="ToggleTakeover"/>); the key again hands back.</summary>
    bool takenOver;
    ConfigEntry<KeyCode> takeoverKey = null!;
    bool handedOff;
    bool headless;

    /// <summary>A restart was accepted and the old mission is still running; the gate reads not ready from the command on.</summary>
    bool restarting;
    static Plugin? restartListener;

    /// <summary>mission_ready was written for the mission now loaded.</summary>
    bool missionReadyTold;

    /// <summary>The private loopback group this peer belongs to (decision 11); null in a single-player run.</summary>
    LoopbackGroup? group;

    /// <summary>A two-PC half under --steam-mp or run --join: the net group, and a client's join; null otherwise.</summary>
    RemoteJoin? remote;

    /// <summary>
    /// The frame-time sampler: each frame's unscaled ms since the last perf command (null until the first), the trace's per-frame
    /// work over them, and the garbage collection count at that command.
    /// </summary>
    List<float>? frameMs;
    bool perfInterrupted;
    double traceMs;
    int gcCountAtPerf;

    void Awake()
    {
        Log = Logger;
        var args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, Protocol.LaunchFlag);
        if (at < 0 || at + 1 >= args.Length)
        {
            Logger.LogInfo($"No {Protocol.LaunchFlag} flag: inert.");
            enabled = false;
            return;
        }

        // Runtime only: the game keeps its volume settings in the AudioMixer and never writes AudioListener.volume, and every
        // sound it plays goes through the listener (no ignoreListenerVolume source, video player or other audio engine).
        if (!args.Contains(Protocol.SoundFlag))
        {
            muted = true;
            AudioListener.volume = 0f;
        }

        // A launch session outlives the runner that started it, so the game itself keeps Windows from sleeping while it runs
        // (the display may still turn off); Windows drops the request when the game exits.
        SetThreadExecutionState(EsContinuous | EsSystemRequired);
        runDir = args[at + 1];
        steamMp = args.Contains(Protocol.SteamMpFlag);
        airbaseSpawn = AirbaseSpawn.Load(args);
        int hz = Array.IndexOf(args, Protocol.SampleHzFlag) is int i and >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out var asked) ? asked : Protocol.TraceHz;
        trace = new Trace(Path.Combine(runDir, Protocol.TraceFileName), hz);
        WriteReplay("");
        observation = new Observation(trace, ui);
        writeSample = observation.WriteSample;
        BepInEx.Logging.Logger.Listeners.Add(trace);
        Logger.LogInfo($"Game sound {(muted ? "muted" : "on")}: AudioListener.volume reads {AudioListener.volume}.");
        var harmony = new Harmony(Protocol.PluginGuid);
        if ((group = LoopbackGroup.Load(runDir, args, harmony)) is { } peer)
        {
            writeSample = (w, mods) =>
            {
                observation.WriteSample(w, mods);
                peer.WriteNet(w);
            };
        }
        else if ((remote = RemoteJoin.Load(args, harmony, RequestQuit, EndSession, () => quitRequested)) is not null)
        {
            writeSample = (w, mods) =>
            {
                observation.WriteSample(w, mods);
                RemoteJoin.WriteNet(w);
            };
        }

        HeadlessClient.Patch(harmony);
        ContentWait.Patch(harmony, runDir);
        Fly.Patch(harmony);
        Handoff.Patch(harmony);
        VirtualInput.Patch(harmony);
        InputLock.Patch(harmony);
        Observation.Patch(harmony);
        FlightTelemetry.Patch(harmony);
        GameAi.Patch(harmony);
        SeededRun.Install(args, harmony, trace, RequestQuit);
        StepQueue.Patch(harmony);
        var restart = AccessTools.DeclaredMethod(typeof(MissionManager), nameof(MissionManager.RestartMission));
        if (PatchSite(harmony, "reporting tracks lost to a menu restart",
            () => harmony.Patch(restart, prefix: new HarmonyMethod(typeof(Plugin), nameof(RestartPrefix))), restart) == "")
            restartListener = this;
        if (group is null && !steamMp && args.Contains(Protocol.HideJoinNoticeFlag))
        {
            var joinMessage = AccessTools.DeclaredMethod(typeof(MessageManager), nameof(MessageManager.JoinMessage), new[] { typeof(Player) });
            if (joinMessage is null || PatchSite(harmony, "hiding the join notice",
                    () => harmony.Patch(joinMessage, prefix: new HarmonyMethod(typeof(Plugin), nameof(JoinMessagePrefix))), joinMessage) != "")
            {
                RequestQuit("this game build cannot hide the join notice");
            }
        }

        throttleRelative = FlagSetting(args, Protocol.ThrottleRelativeFlag);
        throttleNegative = FlagSetting(args, Protocol.ThrottleNegativeFlag);
        imperial = FlagSetting(args, Protocol.ImperialFlag);
        if (imperial is not null)
        {
            var labels = AccessTools.DeclaredMethod(typeof(GameplayMenu), "UpdateLabels");
            if (labels is null || PatchSite(harmony, "keeping the saved units in the gameplay menu",
                    () => harmony.Patch(labels, postfix: new HarmonyMethod(typeof(Plugin), nameof(GameplayLabelsPostfix))), labels) != "")
            {
                RequestQuit("this game build cannot keep the HUD override out of the gameplay menu");
                imperial = null;
            }
        }

        if (throttleRelative is not null || throttleNegative is not null || imperial is not null)
        {
            // The game reads these from PlayerPrefs at startup and when a settings menu opens (PlayerSettings.cs:210-213,342-349), so they
            // are set again after each read, in memory only: PlayerPrefs keep the player's own.
            var loadPrefs = AccessTools.DeclaredMethod(typeof(PlayerSettings), nameof(PlayerSettings.LoadPrefs));
            string? held = null;
            try
            {
                held = HoldPlayerSettings();
            }
            catch (MissingFieldException)
            {
            }

            if (held is null || loadPrefs is null || PatchSite(harmony, "holding the run's player settings",
                    () => harmony.Patch(loadPrefs, postfix: new HarmonyMethod(typeof(Plugin), nameof(LoadPrefsPostfix))), loadPrefs) != "")
            {
                RequestQuit("this game build cannot hold the run's player settings");
            }
            else
            {
                Logger.LogInfo("Player settings for this run: " + held);
            }
        }

        if (AccessTools.DeclaredMethod(typeof(ScreenResolutionHelper), nameof(ScreenResolutionHelper.LoadPrefs)) is { } loadResolution)
        {
            PatchSite(harmony, "keeping the launch window size", () => harmony.Patch(loadResolution, prefix: new HarmonyMethod(typeof(Plugin), nameof(LoadResolutionPrefix))), loadResolution);
        }
        inputLock = args.Contains(Protocol.LockInputFlag) || args.Contains(Protocol.ComputerUseFlag) ? new InputLock(trace, locks: args.Contains(Protocol.LockInputFlag)) : null;
        personDriving = inputLock == null;
        writeTruth = args.Contains(Protocol.TruthFlag) ? w => Truth.Write(w, observation!) : null;
        if (args.Contains(Protocol.NoActivateFlag))
        {
            noActivate = NoActivate.Hold(out int error);
            Logger.LogInfo(noActivate is null ? $"--no-activate: Windows refused the hook (error {error}); the window may take the foreground"
                : "--no-activate: refusing every activation of the game window but a click in it, until the owner takes over");
        }

        HangarMenu.Patch(harmony);
        var sampleBefore = writeSample;
        writeSample = (w, mods) =>
        {
            sampleBefore(w, mods);
            HangarMenu.WriteSample(w);
        };

        // The command table is a plain Dictionary read from the server's side thread, so it is filled here, before the
        // header tells the runner it may connect.
        ServerRemoteCommands.GetOrCreate().AddCommands(new List<ServerCommand>
        {
            Command(CommandNames.Ready, Ready),
            Command(CommandNames.Handoff, HandoffCommand),
            Command(CommandNames.Ping, _ => Ok()),
            Command(CommandNames.Fly, FlyCommand),
            Command(CommandNames.Mark, MarkCommand),
            Command(CommandNames.Time, TimeCommand),
            Command(CommandNames.Freeze, FreezeCommand),
            Command(CommandNames.Unfreeze, UnfreezeCommand),
            Command(CommandNames.Catalog, CatalogCommand),
            Command(CommandNames.State, StateCommand),
            Command(CommandNames.Spawn, a => Act.Spawn(a, observation!)),
            Command(CommandNames.Config, a => Act.Config(a, trace!)),
            Command(CommandNames.Watch, WatchCommand),
            Command(CommandNames.Ui, a => ui.List(a.TryGetValue(CommandArgs.Filter, out var filter) ? filter : "")),
            Command(CommandNames.Screenshot, a => Act.Screenshot(a, this, runDir, trace!, w => writeSample!(w, null))),
            Command(CommandNames.Camera, ScreenshotCamera.Command),
            Command(CommandNames.Video, a =>
            {
                var reply = video!.Command(a, runDir, trace!);
                if (video.Recording)
                {
                    perfInterrupted |= frameMs != null;
                    frameMs = null;
                }

                return reply;
            }),
            Command(CommandNames.Act, a => Act.Controls(a, held, Logger.LogInfo)),
            Command(CommandNames.Respawn, RespawnCommand),
            Command(CommandNames.Restart, RestartCommand),
            Command(CommandNames.Ai, GameAi.Command),
            Command(CommandNames.Analyze, GameAi.Analyze),
            Command(CommandNames.Suggest, GameAi.Suggest),
            Command(CommandNames.Perf, PerfCommand),
            Command(CommandNames.Mass, MassCommand),
            Command(CommandNames.Hangar, HangarMenu.Command),
            Command(CommandNames.ConfigMenu, Act.ConfigMenu),
            Command(CommandNames.Input, VirtualInput.Command),
            Command(CommandNames.Track, Tracking.Command),
            Command(CommandNames.Quit, _ =>
            {
                Fly.Release("the run ended");
                quitRequested = true;
                return Ok();
            }),
        });
        lastCommandAt = Time.realtimeSinceStartup;
        trace.Header();
        // The game's default controls bind F2 to F4 (debug) and F9 and F10 (vote kick), and NORS and Unity Explorer take F7.
        takeoverKey = Config.Bind("Keys", "Takeover", KeyCode.F6, "Takes the run over in the game window, handing the owner the controls and the game's sound, and hands it back");
        var panelKey = Config.Bind("Keys", "Panel", KeyCode.F8, "Shows and hides the owner's panel in the game window");
        Logger.LogInfo($"Takeover key {takeoverKey.Value}, panel key {panelKey.Value}");
        Panel.Install(gameObject, args, trace, panelKey, () =>
        {
            respawn?.Fail("the owner took over at the panel");
            if (lockstep)
            {
                EndLockstep("the owner took over at the panel");
                SetSpeed(1f, EventNames.ByHuman);
            }
        });
        gameObject.AddComponent<ScreenshotCamera.AttachedCamera>();
        gameObject.AddComponent<StepQueue>();
        video = gameObject.AddComponent<VideoRecorder>();
        if (args.Contains(Protocol.PotatoFlag))
        {
            headless = args.Contains(Protocol.HeadlessFlag);
            var potato = gameObject.AddComponent<Potato>();
            potato.Trace = trace;
            potato.Headless = headless;
        }

        Logger.LogInfo("Active, run folder " + args[at + 1]);
    }

    void Update()
    {
        if (trace is null)
        {
            return;
        }

        // The old mission runs on for a frame or more after a restart's command; once the game stops it, its own state says loading.
        restarting &= GameManager.gameState == GameState.SinglePlayer && MissionManager.IsRunning;
        group?.Tick();
        remote?.Tick();
        notice.Tick();
        VirtualInput.Tick(trace);
        Tracking.Tick(trace);
        SeededRun.Tick();
        string gate = Gate(out string why);
        if (steamMp && group is null && !multiplayerTold && GameManager.gameState is GameState.Multiplayer or GameState.ServerWaiting)
        {
            multiplayerTold = true;
            Logger.LogInfo("Session runs in multiplayer under --steam-mp.");
        }

        if (gate == GateStates.Violation)
        {
            RequestQuit(steamMp ? why : $"{why}. The framework runs only in offline single player{(group != null ? " or its private loopback group" : "")}.");
        }

        // The runner pings during long windows, so silence this long means nobody is driving the game.
        // In a `launch --input` session a person flies with their own controls and sends no commands, so
        // silence there means nothing; the person ends the session by closing the game.
        if (!personDriving && !takenOver && Time.realtimeSinceStartup - lastCommandAt > Protocol.IdleQuitS && !quitRequested)
        {
            Logger.LogWarning($"Quitting: no command for {Protocol.IdleQuitS} s.");
            Fly.Release("quitting");
            quitRequested = true;
        }

        // A group's clients are the host's run, which reads the host's trace alone, so only a single-player run or the host takes over.
        if (!handedOff && Input.GetKeyDown(takeoverKey.Value) && !VirtualInput.Down(takeoverKey.Value) && gate == GateStates.Active && (group?.Role is null or GroupRules.Host) && !quitRequested)
        {
            ToggleTakeover();
        }

        inputLock?.Tick();
        noActivate?.Track();
        if (gate == GateStates.Active)
        {
            observation!.Update();
            Fly.CheckPilot();
            Handoff.Tick();
            airbaseSpawn?.Tick();
            MissionReady();
            respawn?.Tick(observation, takenOver || handedOff || quitRequested);
            if (writeTruth != null)
            {
                GameAi.WatchLaunches(trace);
            }
        }
        else
        {
            respawn?.Fail("mission no longer active");
            missionReadyTold = false;
        }

        long tickStart = System.Diagnostics.Stopwatch.GetTimestamp();
        long? stopped = TickLockstep(gate == GateStates.Active);
        string? previous = trace.LastSample;
        trace.Tick(gate == GateStates.Active, writeSample!, writeTruth, stopped != null);
        if (stopped is { } step)
        {
            FinishAdvance(ReferenceEquals(previous, trace.LastSample) ? Refuse($"no sample at step {step}")
                : step != advanceTo ? Refuse($"lockstep timed out advancing from {advanceFrom} to {advanceTo}: held at {step}; use fewer steps or time lockstep=off")
                : Ok(("from_step", advanceFrom), (SampleFields.Step, step)));
        }
        frameMs?.Add(Time.unscaledDeltaTime * 1000f);
        traceMs += (System.Diagnostics.Stopwatch.GetTimestamp() - tickStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        if (quitRequested)
        {
            // Once, before the quit: the trace still takes the event, and nothing re-asserts the lock after it.
            inputLock?.Release();
            inputLock = null;
            Application.Quit();
        }
    }

    /// <summary>A failure that ends the session (a join that failed or was dropped): logged as an error, controls let go, quit at the end of the next Update.</summary>
    void RequestQuit(string why)
    {
        if (quitRequested)
        {
            return;
        }

        Logger.LogError("Quitting: " + why);
        Fly.Release("quitting");
        quitRequested = true;
    }

    /// <summary>The joined host ended the session (<see cref="JoinRules.HostEnded"/>): the run ends as <see cref="RequestQuit"/> ends it, logged as a warning, since nothing failed on this client.</summary>
    void EndSession(string why)
    {
        if (quitRequested)
        {
            return;
        }

        Logger.LogWarning(why);
        Fly.Release("quitting");
        quitRequested = true;
    }

    /// <summary>After PlayerControls has read the player's own buttons this frame, the buttons act holds (<see cref="HeldButtons"/>).</summary>
    void LateUpdate()
    {
        InputController.Tick();
        if (trace is not null && Gate(out _) == GateStates.Active)
        {
            held.Tick();
            GameAi.Tick();
        }
    }

    /// <summary>mission_ready once per mission load, as soon as the mission runs with the player's aircraft bound.</summary>
    void MissionReady()
    {
        if (missionReadyTold || !GameManager.GetLocalAircraft(out var ac) || !observation!.IsBound(ac))
        {
            return;
        }

        missionReadyTold = true;
        trace!.Event(EventNames.MissionReady, (EventFields.Mission, MissionManager.CurrentMission?.Name ?? ""), (EventFields.Type, ac.definition.jsonKey),
            (EventFields.Bound, string.Join(" ", observation.Bound)));
    }

    /// <summary>
    /// The takeover key in the game window (decision 7): the owner takes the run over, or hands it back. Taking over undoes what a run holds:
    /// the input lock gives the owner's keyboard, mouse and joysticks back, the game's sound comes back, the time scale drops to
    /// 1x, and the framework lets go of whatever it flew, held or framed, then refuses fly, act, camera, video and hangar from the
    /// runner (<see cref="Handle"/>). owner_takeover tells the runner, which sends no step from there and ends the run INCONCLUSIVE
    /// owner:. Handing back locks the input and mutes as the run started, and owner_return ends the runner's wait.
    /// </summary>
    void ToggleTakeover()
    {
        takenOver = !takenOver;
        double at = Observation.MissionTimeS() ?? 0;
        if (takenOver)
        {
            // Told first, so the runner stops before anything else changes.
            trace!.Event(EventNames.OwnerTakeover, (EventFields.TakeoverKey, takeoverKey.Value.ToString()), (EventFields.MissionTimeS, at), (RecordFields.By, EventNames.ByHuman));
            StepQueue.DropAll("dropped: the owner took over");
            Fly.Release("owner takeover");
            held.Clear();
            VirtualInput.Release();
            ConfigMenuHover.Release();
            ScreenshotCamera.LetGo();
            video?.Stop("the owner took over");
            inputLock?.Suspend();
            noActivate?.Dispose();
            noActivate = null;
            AudioListener.volume = 1f;
            frozenFrom = null;
            EndLockstep("the owner took over");
            if (SeededRun.Speed != 1f)
            {
                float from = SeededRun.Speed;
                SeededRun.SetSpeed(1f);
                trace.TimeScale(from, 1f, EventNames.ByHuman);
            }

            Logger.LogInfo($"Takeover on at mission time {at:0.##} s: the owner has the controls and the sound; the run can't PASS or FAIL. {takeoverKey.Value} hands back.");
            return;
        }

        inputLock?.Resume();
        AudioListener.volume = muted ? 0f : 1f;
        lastCommandAt = Time.realtimeSinceStartup;
        trace!.Event(EventNames.OwnerReturn, (EventFields.TakeoverKey, takeoverKey.Value.ToString()), (EventFields.MissionTimeS, at), (RecordFields.By, EventNames.ByHuman));
        Logger.LogInfo($"Takeover off at mission time {at:0.##} s: input {(inputLock != null ? "locked" : "left on")}, sound {(muted ? "muted" : "on")} again.");
    }

    Dictionary<string, object?> HandoffCommand(Dictionary<string, string> args)
    {
        if (group != null || steamMp)
            return Refuse("handoff needs offline single player; stop and launch --stage without --steam-mp");
        var camera = SceneSingleton<CameraStateManager>.i;
        if (camera == null)
            return Refuse("the game's camera is unavailable; stop and stage again once the mission has a camera");

        ScreenshotCamera.LetGo();
        held.Clear();
        // FreeState preserves pitch with this flag, but its entry can look at the old target. Keep the staged pose.
        var position = camera.transform.position;
        var rotation = camera.transform.rotation;
        camera.freeState.DontResetRotationFlag = true;
        camera.SwitchState(camera.freeState);
        camera.transform.SetPositionAndRotation(position, rotation);
        camera.cameraVelocity = Vector3.zero;
        camera.allowInputs = true;
        float from = SeededRun.Speed;
        SeededRun.HandOff();
        frozenFrom = null;
        trace!.TimeScale(from, 0f, EventNames.ByAgentic);
        inputLock?.Release();
        inputLock = null;
        VirtualInput.Release();
        ConfigMenuHover.Release();
        muted |= args.TryGetValue(CommandArgs.Mute, out var mute) && mute == "true";
        AudioListener.volume = muted ? 0f : 1f;
        personDriving = handedOff = true;
        takenOver = false;
        noActivate?.Dispose();
        noActivate = null;
        SetForegroundWindow(GetActiveWindow());
        trace.Event(EventNames.Handoff, (EventFields.MissionTimeS, Observation.MissionTimeS() ?? 0), (RecordFields.By, EventNames.ByAgentic));
        return Ok();
    }

    [DllImport("user32.dll")]
    static extern IntPtr GetActiveWindow();

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr window);

    /// <summary>The takeover's hint in the bottom-left corner, IMGUI like the panel, while the owner holds the controls.</summary>
    void OnGUI()
    {
        if (takenOver)
        {
            GUI.Box(new Rect(8, Screen.height - 32, 190, 24), $"Takeover: {takeoverKey.Value} to return");
        }
    }

    Dictionary<string, object?> RespawnCommand(Dictionary<string, string> args)
    {
        if (!missionReadyTold) return Refuse("respawn requires a previous aircraft in this mission");
        if (respawn != null) return Refuse("respawn already pending");
        var request = Respawn.Start(args, trace!, () => respawn = null, out var error);
        if (request == null) return Refuse(error);
        Fly.Release("respawn");
        held.Clear();
        respawn = request;
        return Ok((ReplyFields.Accepted, true));
    }

    /// <summary>
    /// The game's own Restart Mission button (RestartMissionButton.cs:19-28): MissionManager.RestartMission, which reloads the
    /// mission while the gate reads not ready (decision 11); mission_ready reports the new one running. Fly (a game AI state
    /// flying the player's pilot giving it back), the held buttons, the old mission's missiles and the AI pins are let go
    /// first, since the new mission's units are other units.
    /// </summary>
    Dictionary<string, object?> RestartCommand(Dictionary<string, string> args)
    {
        respawn?.Fail("mission restarting");
        Fly.Release("restart");
        held.Clear();
        observation!.Forget();
        GameAi.Forget();
        if (restartListener is null) BeginRestart();
        MissionManager.RestartMission().Forget();
        return Ok((ReplyFields.Accepted, true));
    }

    static void RestartPrefix() => restartListener?.BeginRestart();

    void BeginRestart()
    {
        restarting = true;
        Tracking.Forget(trace!);
    }

    // The trace stays a log listener: plugins destroyed after this one still log their quit errors, and its LogEvent is
    // what flushes those to LogOutput.log.
    void OnDestroy()
    {
        EndLockstep("session ended");
        Fly.Release("plugin unloaded");
        noActivate?.Dispose();
        respawn?.Fail("session ended");
        restartListener = null;
        trace?.Dispose();
    }

    /// <summary>
    /// Decision 11. Multiplayer quits unless --steam-mp explicitly allows it. Menus, boot, loading and restart are not ready,
    /// where every command but ready and quit refuses. Active: an allowed game state with the mission running.
    /// A group peer's gate is the private loopback group's instead (<see cref="GroupRules.Gate"/>).
    /// </summary>
    string Gate(out string why)
    {
        if (group != null)
        {
            (string groupState, why) = group.Gate();
            return groupState;
        }

        var state = GameManager.gameState;
        // Before the menu preloads it, NetworkManagerNuclearOption.i logs an error. Allowed multiplayer needs no socket check.
        bool listening = !steamMp && !restarting && state == GameState.SinglePlayer && NetworkManagerNuclearOption.i.Server.Listening;
        (string sessionState, why) = GateStates.SessionGate(state.ToString(), MissionManager.IsRunning, listening, restarting, steamMp);
        if (sessionState == GateStates.Active && remote is { WaitingForHost: true })
        {
            (sessionState, why) = (GateStates.NotReady, "no connection to a host yet");
        }

        return sessionState;
    }

    Dictionary<string, object?> Ready(Dictionary<string, string> args)
    {
        string gate = Gate(out string why);
        if (gate == GateStates.Active)
        {
            // An aircraft that appeared this frame is bound before ready reports the bound events.
            observation!.Update();
        }

        var aircraft = GameManager.GetLocalAircraft(out var ac) ? ac : null;
        bool bound = aircraft != null && observation!.IsBound(aircraft);
        var reply = Ok();
        reply[ReplyFields.Ready] = gate == GateStates.Active && bound;
        reply[ReplyFields.Units] = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric ? "metric" : "imperial";
        reply[ReplyFields.Gate] = gate;
        reply[ReplyFields.Reason] = gate != GateStates.Active ? why : aircraft == null ? "no player aircraft yet" : bound ? "" : "binding events to the player aircraft";
        reply[ReplyFields.GameState] = GameManager.gameState.ToString();
        reply[ReplyFields.Mission] = MissionManager.CurrentMission?.Name;
        reply[ReplyFields.MissionGroup] = MissionManager.CurrentMission?.LoadKey?.Group.Name;
        reply[ReplyFields.MissionTimeS] = Observation.MissionTimeS();
        reply[ReplyFields.Aircraft] = aircraft != null ? aircraft.definition.jsonKey : null;
        if (ContentWait.Awaiting() is { Count: > 0 } awaiting)
            reply[ReplyFields.Awaiting] = awaiting.ToArray();
        if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.Count > 0)
            reply[ReplyFields.AircraftKeys] = Encyclopedia.Lookup.Values.OfType<AircraftDefinition>().Select(d => d.jsonKey).ToArray();
        reply[ReplyFields.Plugins] = plugins ??= LoadedPlugins();

        // The chainloader's own discovery, cached as it started: every plugin type per DLL, loaded or not.
        reply[ReplyFields.Discovered] = discovered ??= (TypeLoader.LoadAssemblyCache<PluginInfo>("chainloader") ?? new Dictionary<string, CachedAssembly<PluginInfo>>())
            .SelectMany(kv => kv.Value.CacheItems.Select(p => new Dictionary<string, object>
            {
                [ReplyFields.Path] = kv.Key, [ReplyFields.Guid] = p.Metadata.GUID, [ReplyFields.Plugin] = p.ToString(),
                [ReplyFields.Version] = p.Metadata.Version.ToString(),
                [ReplyFields.ProcessFiltered] = p.Processes.Any() && !p.Processes.Any(f =>
                    string.Equals(f.ProcessName.Replace(".exe", ""), Paths.ProcessName, StringComparison.InvariantCultureIgnoreCase)),
            }))
            .ToList();
        reply[ReplyFields.DependencyErrors] = Chainloader.DependencyErrors;

        // An entry names a command, then the arguments of the steps it disables, each as a step's argument starts.
        reply[ReplyFields.Disabled] = new[]
            {
                (CommandNames.Fly, Fly.Missing), ("fly mode=ai", Handoff.Missing), ("fly mode=takeoff", Handoff.Missing), ("fly mode=land", Handoff.Missing), ("fly mode=taxi", Handoff.Missing),
                (CommandNames.Ai, GameAi.Missing), ("ai route=", GameAi.RouteMissing), ("fly mode=ai target=", GameAi.Missing), ("act hold=", InputController.Missing),
                ("camera mode=cockpit", ScreenshotCamera.CockpitMissing), (CommandNames.Hangar, HangarMenu.Missing), (CommandNames.Input, VirtualInput.Missing),
                ("spawn air_defence=false", GameAi.AirDefenceMissing),
            }.Where(d => d.Item2.Length > 0)
            .Select(d => new Dictionary<string, string> { [ReplyFields.Command] = d.Item1, [ReplyFields.Member] = d.Item2 }).ToList();
        reply[ReplyFields.Bound] = observation!.Bound.ToList();
        reply[SampleFields.Mods] = ModState.Mods.Select(m => m.Guid).ToList();
        reply[ReplyFields.Pid] = group != null ? System.Diagnostics.Process.GetCurrentProcess().Id : null;
        return reply;
    }

    /// <summary>
    /// The latest sample as one object, own aircraft, contacts and threats included: the record's fields after its kind. With
    /// tier=truth, the truth block beside it, read now and never mixed into the sample's fields (decision 5). Parsed only
    /// here, on a call, never while sampling.
    /// </summary>
    Dictionary<string, object?> StateCommand(Dictionary<string, string> args)
    {
        args.TryGetValue(CommandArgs.Tier, out var tier);
        if (tier is not (null or CommandArgs.TierPlayer or CommandArgs.TierTruth))
        {
            return Refuse($"tier={tier} is not a tier: use tier=player (the default) or tier=truth");
        }

        if (trace!.LastSample is not { } sample)
        {
            return Refuse("no sample yet: the first comes once the mission runs");
        }

        var reply = Ok();
        var record = JObject.Parse(sample);
        if (record[SampleFields.ModsUnchanged] is JArray unchanged && record[SampleFields.Mods] is JObject mods)
        {
            foreach (string guid in unchanged.Values<string>().OfType<string>())
            {
                mods[guid] = JToken.Parse(trace.ModsWritten[guid]);
            }

            record.Remove(SampleFields.ModsUnchanged);
        }

        foreach (var property in record.Properties().Where(p => p.Name != RecordFields.Kind))
        {
            reply[property.Name] = property.Value;
        }

        if (tier == CommandArgs.TierTruth)
        {
            reply[ReplyFields.Truth] = JObject.Parse(Trace.Render(RecordKinds.Truth, w => Truth.Write(w, observation!)))[TruthFields.Truth];
        }

        return reply;
    }

    /// <summary>
    /// With a label, the frames since the previous perf as a frames event, the trace's own work per frame beside them (inside the
    /// mean) and the garbage collections that ran meanwhile; then counts afresh. Frame times stay in memory, never on the wire,
    /// and none are kept before the first perf. Mono's collector has one generation, so GC.CollectionCount(0) counts every collection.
    /// </summary>
    Dictionary<string, object?> PerfCommand(Dictionary<string, string> args)
    {
        if (perfInterrupted && args.ContainsKey(CommandArgs.Label))
            return Refuse("lockstep or a video changed the frame clock: start a new perf window without a label");
        perfInterrupted = false;
        int gcCount = GC.CollectionCount(0);
        if (frameMs is { Count: > 0 } && args.TryGetValue(CommandArgs.Label, out var label))
        {
            var (mean, p95, p99) = ObservationRules.FrameStats(frameMs);
            trace!.Event(EventNames.Frames, (RecordFields.Label, label), (EventFields.Frames, frameMs.Count),
                (EventFields.MeanMs, mean), (EventFields.P95Ms, p95), (EventFields.P99Ms, p99), (EventFields.GcCount, gcCount - gcCountAtPerf),
                (EventFields.TraceMs, Math.Round(traceMs / frameMs.Count, 3)), (EventFields.Vsync, QualitySettings.vSyncCount), (EventFields.FpsCap, Application.targetFrameRate));
        }

        (frameMs ??= new List<float>()).Clear();
        traceMs = 0;
        gcCountAtPerf = gcCount;
        return Ok();
    }

    /// <summary>
    /// The player's aircraft's mass properties as a mass event, and each attached part's mass and centre of mass in the reply. The
    /// sum is over the distinct rigid bodies the attached parts ride on, so a merged part (simple physics) counts once, in the root
    /// body's mass, and a part's own mass field is what the game's CalcCenterOfMass weighs it at. Writes nothing to the game.
    /// </summary>
    Dictionary<string, object?> MassCommand(Dictionary<string, string> args)
    {
        if (!GameManager.GetLocalAircraft(out var ac) || ac.disabled)
        {
            return Refuse("no player aircraft: wait for ready, or restart after an eject or a crash");
        }

        var toAircraft = Quaternion.Inverse(ac.transform.rotation);
        double[] Local(Vector3 world) => Axes(toAircraft * (world - ac.transform.position));
        double[] Axes(Vector3 v) => new double[] { v.x, v.y, v.z };

        var parts = ac.partLookup.Where(p => p != null && !p.IsDetached()).ToList();
        var bodies = parts.Select(p => p.rb).Append(ac.rb).Where(rb => rb != null).Distinct().Select(rb =>
        {
            var principal = toAircraft * rb.transform.rotation * rb.inertiaTensorRotation;
            return ((double)rb.mass, Local(rb.transform.position + rb.transform.rotation * rb.centerOfMass), Axes(rb.inertiaTensor),
                new[] { Axes(principal * Vector3.right), Axes(principal * Vector3.up), Axes(principal * Vector3.forward) });
        }).ToList();
        var (massKg, com, inertia) = ObservationRules.MassProperties(bodies);

        (string Field, object Value)[] fields =
        {
            (EventFields.MassKg, Math.Round(massKg, 2)), (EventFields.ComXM, Math.Round(com[0], 3)), (EventFields.ComYM, Math.Round(com[1], 3)),
            (EventFields.ComZM, Math.Round(com[2], 3)), (EventFields.IxxKgm2, Math.Round(inertia[0, 0], 1)), (EventFields.IyyKgm2, Math.Round(inertia[1, 1], 1)),
            (EventFields.IzzKgm2, Math.Round(inertia[2, 2], 1)), (EventFields.IxyKgm2, Math.Round(inertia[0, 1], 1)), (EventFields.IxzKgm2, Math.Round(inertia[0, 2], 1)),
            (EventFields.IyzKgm2, Math.Round(inertia[1, 2], 1)), (EventFields.Bodies, bodies.Count),
            (EventFields.Physics, ac.simplePhysics ? EventFields.Simple : EventFields.Complex),
        };
        trace!.Event(EventNames.Mass, args.TryGetValue(CommandArgs.Label, out var label) ? fields.Prepend((RecordFields.Label, (object)label)).ToArray() : fields);

        var reply = Ok(fields.Select(f => (f.Field, (object?)f.Value)).ToArray());
        reply[ReplyFields.Parts] = parts.Select(p =>
        {
            var partCom = Local(p.CenterOfMass != null ? p.CenterOfMass.position : p.transform.position);
            return new Dictionary<string, object?>
            {
                [EventFields.Part] = p.name, [EventFields.MassKg] = Math.Round(p.mass, 2),
                [EventFields.ComXM] = Math.Round(partCom[0], 3), [EventFields.ComYM] = Math.Round(partCom[1], 3), [EventFields.ComZM] = Math.Round(partCom[2], 3),
            };
        }).ToList();
        return reply;
    }

    /// <summary>Adds GameObject names to the UI readback; the next sample lists their instances.</summary>
    Dictionary<string, object?> WatchCommand(Dictionary<string, string> args)
    {
        bool graphic = args.TryGetValue(CommandArgs.Ui, out var uiNames);
        bool container = args.TryGetValue(CommandArgs.UiContainer, out var containerNames);
        if (graphic == container)
        {
            return Refuse($"watch takes {CommandArgs.Ui} or {CommandArgs.UiContainer}, not both");
        }

        var names = (uiNames ?? containerNames!).Split(',').Select(n => n.Trim()).Where(n => n.Length > 0).ToList();
        if (names.Count == 0 || names.Any(n => n.Contains('.')))
        {
            return Refuse($"watch needs {(container ? CommandArgs.UiContainer : CommandArgs.Ui)}=<name>[,<name>]: GameObject names, without dots");
        }

        args.TryGetValue(CommandArgs.AbsentOk, out var absentOk);
        if (absentOk is not (null or "true" or "false"))
        {
            return Refuse($"{CommandArgs.AbsentOk}={absentOk}: use true or false");
        }

        return ui.Watch(names, absentOk == "true", container);
    }

    /// <summary>A mark event to slice the trace by, also logged so LogOutput.log and player.log line up with it.</summary>
    Dictionary<string, object?> MarkCommand(Dictionary<string, string> args)
    {
        if (!args.TryGetValue(CommandArgs.Label, out var label) || label.Length == 0)
        {
            return Refuse("mark needs label=<text>");
        }

        trace!.Event(EventNames.Mark, (RecordFields.Label, label));
        Logger.LogInfo("mark " + label);
        return Ok();
    }

    /// <summary>Set sim speed through the game's own TimeScaleManager, traced as the framework's write so the verdict doesn't count it as outside.</summary>
    Dictionary<string, object?> TimeCommand(Dictionary<string, string> args)
    {
        if (frozenFrom is not null)
        {
            return Refuse("time is refused while frozen: unfreeze first, which puts back the scale the freeze found");
        }

        if (args.TryGetValue(CommandArgs.Lockstep, out var count))
        {
            if (steamMp || takenOver || !MissionManager.IsRunning || StepQueue.Step is not { } now)
                return Refuse("lockstep needs a running offline single-player mission under framework control");
            if (args.Count != 1 || CommandArgs.LockstepSteps(count) is not { } steps)
                return Refuse($"lockstep={count} is refused: use {CommandArgs.LockstepRange}");
            if (steps == 0)
            {
                EndLockstep("lockstep ended");
                SetSpeed(1f);
                return Ok();
            }
            if (!SeededRun.Active && Time.captureDeltaTime != 0f)
                return Refuse("lockstep needs the frame clock: end the capture first");

            advanceFrom = now;
            advanceTo = now + steps;
            advanceStarted = Time.realtimeSinceStartup;
            advance = new();
            lockstep = true;
            perfInterrupted |= frameMs != null;
            frameMs = null;
            Time.captureDeltaTime = Time.fixedDeltaTime;
            SetSpeed(1f);
            return Ok();
        }

        if (lockstep)
            return Refuse("use time lockstep=off before setting scale");

        args.TryGetValue(CommandArgs.Scale, out var text);
        if (!CommandArgs.TryTimeScale(text, out float to))
        {
            return Refuse($"scale={text} is refused: use {CommandArgs.TimeScaleRange}");
        }

        if (SeededRun.SpeedError(to) is { } slow)
        {
            return Refuse(slow);
        }

        SetSpeed(to);
        return Ok();
    }

    void SetSpeed(float to, string by = EventNames.ByAgentic)
    {
        float from = SeededRun.Speed;
        SeededRun.SetSpeed(to);
        trace!.TimeScale(from, to, by);
    }

    bool lockstep;
    long advanceFrom, advanceTo;
    float advanceStarted;
    TaskCompletionSource<string>? advance;

    long? TickLockstep(bool active)
    {
        if (!lockstep)
            return null;
        if (!active || !MissionManager.IsRunning || StepQueue.Step is not { } now || now < advanceFrom || now > advanceTo
            || SeededRun.Speed != (advance == null ? 0f : 1f))
        {
            EndLockstep("the mission or its clock changed during lockstep");
            return null;
        }
        if (advance == null || now < advanceTo && Time.realtimeSinceStartup - advanceStarted < 12f)
            return null;

        SetSpeed(0f);
        return now;
    }

    void EndLockstep(string why)
    {
        lockstep = false;
        if (advance != null)
            FinishAdvance(Refuse(why));
    }

    void FinishAdvance(Dictionary<string, object?> result)
    {
        if (!SeededRun.Active)
            Time.captureDeltaTime = 0f;
        string reply = JsonConvert.SerializeObject(result);
        trace!.Command(CommandNames.Time, new[] { $"lockstep={advanceTo - advanceFrom}" }, reply);
        advance!.SetResult(reply);
        advance = null;
    }

    /// <summary>The time scale a freeze found, which unfreeze puts back; null while not frozen. A takeover or a hand-off clears it.</summary>
    float? frozenFrom;

    /// <summary>Stops sim time for a capture, keeping the scale it found for unfreeze; traced as the framework's write, like time.</summary>
    Dictionary<string, object?> FreezeCommand(Dictionary<string, string> args)
    {
        if (frozenFrom is not null)
        {
            return Refuse("already frozen: unfreeze first");
        }

        float from = SeededRun.Speed;
        frozenFrom = from;
        SeededRun.SetSpeed(0f);
        trace!.TimeScale(from, 0f, EventNames.ByAgentic);
        return Ok();
    }

    Dictionary<string, object?> UnfreezeCommand(Dictionary<string, string> args)
    {
        if (frozenFrom is not { } to)
        {
            return Refuse("not frozen: no freeze to end");
        }

        float from = SeededRun.Speed;
        frozenFrom = null;
        SeededRun.SetSpeed(to);
        trace!.TimeScale(from, to, EventNames.ByAgentic);
        return Ok();
    }

    /// <summary>jsonKeys from the Encyclopedia's lookups, which include anything a content addon registered.</summary>
    static Dictionary<string, object?> CatalogCommand(Dictionary<string, string> args)
    {
        args.TryGetValue(CommandArgs.Kind, out var kind);
        args.TryGetValue(CommandArgs.Type, out var type);
        if (CommandArgs.CatalogArgsError(kind, type != null) is { } wrong)
        {
            return Refuse(wrong);
        }

        if (Encyclopedia.Lookup == null || Encyclopedia.WeaponLookup == null)
        {
            return Refuse("the Encyclopedia isn't loaded yet");
        }

        if (kind == CommandArgs.KindHardpoints)
        {
            return Hardpoints(type!);
        }

        var keys = kind == CommandArgs.KindLoadout ? Encyclopedia.WeaponLookup.Keys : Encyclopedia.Lookup.Values.Where(d => Act.OfKind(d, kind)).Select(d => d.jsonKey);
        return Ok((ReplyFields.Kind, kind), (ReplyFields.Keys, keys.OrderBy(k => k, StringComparer.Ordinal).ToList()));
    }

    /// <summary>
    /// The hardpoint sets of an aircraft type's prefab WeaponManager, in the order a mission's savedLoadout lists one mount
    /// key per set, each with the default loadout's mount (aircraftParameters.loadouts[1], what an empty savedLoadout loads,
    /// Aircraft.cs:1200) and the weaponOptions the loadout menu offers (WeaponChecker.GetAvailableWeaponsNonAlloc), which a
    /// content addon that adds a weapon to a hardpoint extends: a mount the game disables, or event content in a mission
    /// without it, is left out, as is a null option, the menu's empty choice; no faction's restrictions apply.
    /// </summary>
    static Dictionary<string, object?> Hardpoints(string type)
    {
        if (!Encyclopedia.Lookup.TryGetValue(type, out var definition) || definition is not AircraftDefinition aircraft)
        {
            return Refuse($"type={type} is not an aircraft; catalog kind={CommandArgs.KindAircraft} lists them");
        }

        var prefab = aircraft.unitPrefab.GetComponent<Aircraft>();
        var manager = prefab != null ? prefab.weaponManager : null;
        if (manager == null || manager.hardpointSets == null)
        {
            return Refuse($"{type} has no weapon manager, so no hardpoints");
        }

        var defaults = aircraft.aircraftParameters.DefaultPlayerLoadout?.mounts.Select(m => m.WeaponMount).ToList() ?? new List<WeaponMount>();
        var sets = manager.hardpointSets.Select((set, i) => new Dictionary<string, object?>
        {
            [ReplyFields.Index] = i,
            [ReplyFields.Name] = set.name,
            [ReplyFields.Default] = i < defaults.Count && defaults[i] != null ? defaults[i].jsonKey : "",
            [ReplyFields.Mounts] = set.weaponOptions.Where(m => m != null && WeaponChecker.MountAllowedHQ(m, null)).Select(m =>
            {
                var mount = new Dictionary<string, object?>
                {
                    [ReplyFields.Key] = m.jsonKey, [ReplyFields.Name] = m.mountName, [ReplyFields.Weapon] = m.info != null ? m.info.weaponName : null, [ReplyFields.Count] = m.ammo,
                };
                if (Act.MissileType(m.info) is { } missile)
                {
                    mount[ReplyFields.Launches] = missile;
                }

                return mount;
            }).ToList(),
        }).ToList();
        return Ok((ReplyFields.Kind, CommandArgs.KindHardpoints), (ReplyFields.Type, type), (ReplyFields.Sets, sets));
    }

    internal static Dictionary<string, object?> FlyCommand(Dictionary<string, string> args)
    {
        if (Fly.Missing.Length > 0)
        {
            return Refuse($"fly is disabled: {Fly.Missing} is missing in this game build");
        }

        args.TryGetValue(CommandArgs.Mode, out var mode);
        if (FlightRules.ArgsError(mode, args.Keys) is { } wrong)
        {
            return Refuse(wrong);
        }

        if (ActRules.PoseError(args) is { } poseError) return Refuse(poseError);
        if ((FlightRules.FaceError(args) ?? FlightRules.ThrottleRampError(args)) is { } numbersError) return Refuse(numbersError);

        if (mode == CommandArgs.ModeOff)
        {
            Fly.Release("fly mode=off");
            return Ok();
        }

        if (!GameManager.GetLocalAircraft(out var ac) || ac.disabled)
        {
            return Refuse("no player aircraft: wait for ready, or restart after an eject or a crash");
        }

        bool agl = args.ContainsKey(CommandArgs.AltAglM);
        if (ac.autopilot is AutopilotTiltwing) return Refuse(FlightRules.TiltwingError);
        if (ac.autopilot is AutopilotHelo)
        {
            if (ac.pilots.Length == 0 || ac.pilots[0] == null || ac.pilots[0].dead || ac.pilots[0].playerState == null)
                return Refuse("no live helicopter pilot");
            if (FlightRules.HelicopterError(mode, agl, args.ContainsKey(CommandArgs.Target)) is { } refusal) return Refuse(refusal);
            if (agl && !args.ContainsKey(CommandArgs.HdgDeg)) return FaceCommand(ac, args);
        }
        else if (agl || ac.autopilot is not AutopilotPlane)
        {
            return Refuse($"fly mode={mode} needs {(agl ? "AutopilotHelo" : "AutopilotPlane")}, this {ac.definition.jsonKey} flies with {ac.autopilot?.GetType().Name ?? "no autopilot"}");
        }

        if (mode is CommandArgs.ModePath or CommandArgs.ModeGun)
        {
            if (FlightPath.Parse(args, out var path) is { } error) return Refuse(error);
            if (ac.radarAlt <= ac.definition.spawnOffset.y + 1f) return Refuse($"fly mode={mode} starts in the air");
            if (ac.pilots.Length == 0 || ac.pilots[0] == null || ac.pilots[0].dead) return Refuse("no live pilot");
            if (!path.Gun)
            {
                Fly.Release("fly mode=path");
                Fly.EngagePath(ac, path);
                return Ok();
            }

            var unit = UnitRegistry.allUnits.Find(u => u.UniqueName == path.Target);
            if (unit == null || unit.disabled) return Refuse($"{CommandArgs.Target}={path.Target} is not a live unit's UniqueName");
            if (unit == ac) return Refuse($"{CommandArgs.Target}={path.Target} is the player's own aircraft");
            var station = ac.weaponManager.currentWeaponStation;
            if (station?.WeaponInfo == null || !station.WeaponInfo.gun || !station.WeaponInfo.boresight || station.WeaponInfo.muzzleVelocity <= 0
                || station.HasTurret() || station.Weapons.Count == 0)
            {
                return Refuse($"fly mode=gun aims the selected fixed forward gun: act station=<i> first (stations: {Act.Stations(ac)})");
            }

            Fly.Release("fly mode=gun");
            Fly.EngageGun(ac, path, unit, station);
            return Ok();
        }

        // No default throttle: cruiseThrottle is 0.99 to 1.0, which is afterburner on the Fighter1. FlightRules.ArgsError has
        // already required every number read here, so Act.Number never meets a missing one.
        float alt = 0, hdg = 0, throttle = 0, pitch = 0;
        bool holds = mode is CommandArgs.ModeHold or CommandArgs.ModeTakeoff;
        if (holds && (!Act.Number(args, CommandArgs.Throttle, ref throttle)
                || !Act.Number(args, agl ? CommandArgs.AltAglM : CommandArgs.AltMslM, ref alt) || !Act.Number(args, CommandArgs.HdgDeg, ref hdg)
                || !Act.Number(args, CommandArgs.PitchDeg, ref pitch)))
        {
            return Refuse($"{CommandArgs.AltMslM}, {CommandArgs.HdgDeg} and {CommandArgs.Throttle} are numbers");
        }

        if (throttle < 0f || throttle > 1f)
        {
            return Refuse($"{CommandArgs.Throttle}={throttle} is outside 0 to 1");
        }

        if (mode != CommandArgs.ModeHold)
        {
            return Handoff.Take(ac, mode!, args.TryGetValue(CommandArgs.Target, out var target) ? target : null, (alt, hdg, throttle));
        }

        Fly.Release("fly mode=hold");
        float rampS = 0;
        Act.Number(args, CommandArgs.ThrottleRampS, ref rampS);
        Fly.Engage(ac, alt, hdg, throttle, args.ContainsKey(CommandArgs.PitchDeg) ? pitch : null, rampS);
        return Ok();
    }

    /// <summary>
    /// <c>fly mode=hold face=|x= z= alt_agl_m=</c>: a helicopter only, since AutopilotHelo's BoresightAim flies it and the
    /// fixed-wing's is an empty virtual (Autopilot.cs:288). A tiltwing has its own BoresightAim, so it is refused too.
    /// </summary>
    static Dictionary<string, object?> FaceCommand(Aircraft ac, Dictionary<string, string> args)
    {
        // FlightRules.FaceError has already required every number read here.
        float agl = 0, x = 0, z = 0;
        Act.Number(args, CommandArgs.AltAglM, ref agl);
        Unit? unit = null;
        GlobalPosition point;
        if (args.TryGetValue(CommandArgs.Face, out var name))
        {
            unit = string.IsNullOrEmpty(name) ? null : UnitRegistry.allUnits.Find(u => u.UniqueName == name);
            if (unit == null || unit.disabled)
            {
                return Refuse($"{CommandArgs.Face}={name} is not a live unit's UniqueName");
            }

            if (unit == ac)
            {
                return Refuse($"{CommandArgs.Face}={name} is the player's own aircraft, which it can't face");
            }

            point = unit.GlobalPosition();
        }
        else
        {
            Act.Number(args, CommandArgs.X, ref x);
            Act.Number(args, CommandArgs.Z, ref z);
            var local = new GlobalPosition(x, 0f, z).ToLocalPosition();
            point = (Physics.Raycast(new Vector3(local.x, local.y + 10000f, local.z), Vector3.down, out var hit, 30000f, PhysicsLayers.StaticsMask) && hit.point.y > Datum.LocalSeaY
                ? hit.point : new Vector3(local.x, Datum.LocalSeaY, local.z)).ToGlobalPosition();
        }

        Fly.Release("fly mode=hold");
        Fly.EngageFacing(ac, unit, point, agl);
        return Ok();
    }

    /// <summary>
    /// Wraps a handler as a server command: argument parsing, the gate, the hop onto the main thread, and the command record.
    /// </summary>
    ServerCommand Command(string name, Func<Dictionary<string, string>, Dictionary<string, object?>> handler) =>
        new(Protocol.CommandPrefix + name, (server, arguments) =>
        {
            arguments ??= new string[0];
            Task<string>? completion = null;
            int caller = Environment.CurrentManagedThreadId;
            var (ran, body) = server.RunOnMainThreadBlocking(() =>
            {
                if (name == CommandNames.Time && advance != null)
                    return (true, JsonConvert.SerializeObject(Refuse("a lockstep advance is already running")));
                if (name == CommandNames.Time && caller == Environment.CurrentManagedThreadId && arguments.Any(a => a.StartsWith(CommandArgs.Lockstep + "=", StringComparison.Ordinal)))
                    return (true, JsonConvert.SerializeObject(Refuse("lockstep needs a remote command")));
                lastCommandAt = Time.realtimeSinceStartup;
                string reply = JsonConvert.SerializeObject(Stamped(name, arguments, handler) ?? Handle(name, arguments, handler));
                if (name == CommandNames.Time && advance != null)
                    completion = advance.Task;
                else
                    trace!.Command(name, arguments, reply, Panel.Sending ? EventNames.ByHuman : null);
                return (true, reply);
            });
            return new CommandResponse
            {
                StatusCode = ran ? StatusCode.Success : StatusCode.CommandError,
                Body = Encoding.UTF8.GetBytes(completion?.Result ?? body ?? ""),
            };
        });

    /// <summary>
    /// A command stamped <c>at_step</c> (<see cref="StepStamps"/>): queued with its stamp removed, then handled as any command on
    /// its step, the reply traced there with the step it ran on. Null for a command without a stamp.
    /// </summary>
    Dictionary<string, object?>? Stamped(string name, string[] arguments, Func<Dictionary<string, string>, Dictionary<string, object?>> handler)
    {
        string prefix = CommandArgs.AtStep + "=";
        if (!CommandNames.Stamped.Contains(name) || arguments.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.Ordinal)) is not { } stamp)
        {
            return null;
        }

        var rest = arguments.Where(a => a != stamp).ToArray();
        if (StepStamps.Refusal(name, rest.Select(a => a.Split('=')[0])) is { } refused)
        {
            return Refuse(refused);
        }

        return StepQueue.Enqueue(stamp.Substring(prefix.Length), step =>
        {
            var reply = Handle(name, rest, handler, step);
            reply[ReplyFields.RanAtStep] = step;
            trace!.Command(name, arguments, JsonConvert.SerializeObject(reply));
        }, why => trace!.Command(name, arguments, JsonConvert.SerializeObject(Refuse(why))));
    }

    Dictionary<string, object?> Handle(string name, string[] arguments, Func<Dictionary<string, string>, Dictionary<string, object?>> handler, long? stamped = null)
    {
        var args = new Dictionary<string, string>();
        foreach (var a in arguments)
        {
            int eq = a.IndexOf('=');
            if (eq <= 0)
            {
                return Refuse($"argument '{a}' is not key=value");
            }

            args[a.Substring(0, eq)] = a.Substring(eq + 1);
        }

        if (CommandNames.CallArgs.TryGetValue(name, out var valid) && args.Keys.FirstOrDefault(k => !valid.Contains(k)) is { } unknown)
        {
            return Refuse($"unknown argument {unknown} (valid: {string.Join(", ", valid)})");
        }

        if ((group?.Role == GroupRules.Client || remote is { Joining: true })
            && CommandNames.ClientRefusal(name, args.ContainsKey(CommandArgs.Service)) is { } clientError)
            return Refuse(clientError);

        if (group != null && GroupRules.Refusal(group.Role, name) is { } refused)
        {
            return Refuse(refused);
        }

        if (remote is { Joining: true } && JoinRules.Refusal(name) is { } refusedJoined)
        {
            return Refuse(refusedJoined);
        }

        if (remote is { Joining: false } && name == CommandNames.Restart)
        {
            return Refuse(JoinRules.SteamHostRestartRefusal);
        }

        if (name != CommandNames.Ready && name != CommandNames.Ping && name != CommandNames.Quit && Gate(out string why) != GateStates.Active)
        {
            return Refuse("not ready: " + why);
        }

        // The owner's own panel buttons still go; the runner's would fight the owner's hands.
        if (handedOff && name is CommandNames.Respawn or CommandNames.Fly or CommandNames.Act or CommandNames.Camera or CommandNames.Time or CommandNames.Freeze or CommandNames.Unfreeze or CommandNames.Hangar or CommandNames.Input)
            return Refuse($"the person has the staged scene, so {name} is disabled; use the game's controls, or stop and launch --stage again");
        if (takenOver && !Panel.Sending && name is CommandNames.Respawn or CommandNames.Fly or CommandNames.Act or CommandNames.Camera or CommandNames.Video or CommandNames.Hangar or CommandNames.ConfigMenu or CommandNames.Input)
        {
            return Refuse($"the owner took over with {takeoverKey.Value}, so {name} would fight their input; it answers again once they press {takeoverKey.Value} to hand back");
        }

        if (lockstep && name is CommandNames.Freeze or CommandNames.Restart or CommandNames.Video or CommandNames.Handoff or CommandNames.Perf)
            return Refuse($"use time lockstep=off before {name}");

        if (video!.Recording && name == CommandNames.Perf)
            return Refuse("a video is recording, which caps the frame rate at its fps: perf after its video event");

        if (SeededRun.Active && name == CommandNames.Video)
        {
            return Refuse("--seed paces one physics step a frame, which a video's own frame rate would change; record it in a run without --seed");
        }

        if (headless && name is CommandNames.Screenshot or CommandNames.Video)
        {
            return Refuse($"--headless draws no scene, so {name} would capture an empty frame; run without --headless");
        }

        var result = handler(args);
        if ((StepStamps.Recorded(name, arguments) || name == CommandNames.Time && !SeededRun.Active) && result[ReplyFields.Ok] is true)
        {
            var row = new { name, args = arguments, step = stamped ?? StepQueue.Step, at_step = stamped };
            WriteReplay(JsonConvert.SerializeObject(row) + "\n");
        }
        if (replayError is not null) result[StepStamps.ReplayError] = replayError;
        return result;
    }

    void WriteReplay(string line)
    {
        if (replayError is not null) return;
        try { File.AppendAllText(Path.Combine(runDir, StepStamps.ReplayFile), line); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            replayError = $"Cannot write {StepStamps.ReplayFile}: {e.Message}";
            Logger.LogWarning(replayError);
        }
    }

    internal static Dictionary<string, object?> Ok() => new() { [ReplyFields.Ok] = true };

    /// <summary>An ok reply with <paramref name="fields"/> after <c>ok</c>, in order.</summary>
    internal static Dictionary<string, object?> Ok(params (string Field, object? Value)[] fields) =>
        fields.Aggregate(Ok(), (reply, f) => { reply[f.Field] = f.Value; return reply; });

    internal static Dictionary<string, object?> Refuse(string reason) => new() { [ReplyFields.Ok] = false, [ReplyFields.Refused] = reason };

    /// <summary>
    /// Runs a patch site's setup and returns its Missing: empty, or the member the name pre-checks couldn't see. Harmony throws
    /// when a game update renames a field a patch injects or a parameter it binds by name, as FieldRefAccess and MethodDelegate
    /// do on a changed type, so this disables only <paramref name="feature"/>, not the whole plugin. Harmony keeps a failed
    /// patch registered, where it would break any other mod's patch of that method, so the site's patches come off again. Only
    /// the patches this setup added come off: another site's patch of the same method (Fly's and own.ap's of ApplyInputs) stays.
    /// </summary>
    internal static string PatchSite(Harmony harmony, string feature, Action setup, params MethodBase?[] originals)
    {
        var patched = originals.OfType<MethodBase>().Distinct().ToList();
        var before = patched.ToDictionary(m => m, m => OwnPatches(harmony, m));
        try
        {
            setup();
            return "";
        }
        catch (Exception e)
        {
            foreach (var original in patched)
            {
                foreach (var patch in OwnPatches(harmony, original).Except(before[original]))
                {
                    harmony.Unpatch(original, patch);
                }
            }

            string missing = "a member the patch of " + string.Join(" or ", patched.Select(m => m.DeclaringType.Name + "." + m.Name)) + " uses";
            Log.LogWarning($"{feature} is disabled: {missing} is missing in this game build: {e.Message}");
            return missing;
        }
    }

    static List<MethodInfo> OwnPatches(Harmony harmony, MethodBase original) =>
        Harmony.GetPatchInfo(original) is { } info
            ? info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers)
                .Where(p => p.owner == harmony.Id).Select(p => p.PatchMethod).ToList()
            : new List<MethodInfo>();

    /// <summary>
    /// Skips the game's saved resolution (MainMenu.Awake, GameManager.PreSetupGame, ScreenResolutionHelper.LoadPrefs), which
    /// once a player has picked one in the Graphics menu sets the window to it, or to the desktop's size, borderless fullscreen
    /// unless they chose windowed, over the size and windowed mode the runner launched the game with. Skipping it saves nothing.
    /// </summary>
    static bool LoadResolutionPrefix() => false;

    static bool JoinMessagePrefix() => GameManager.gameState != GameState.SinglePlayer;

    static bool? throttleRelative, throttleNegative, imperial;

    static bool? FlagSetting(string[] args, string flag) =>
        Array.IndexOf(args, flag) is int i and >= 0 && i + 1 < args.Length ? args[i + 1] == "1" : null;

    static void LoadPrefsPostfix() => HoldPlayerSettings();

    // GameplayMenu.cs:85,118 copies the HUD units into the dropdown and saves it even when applying an unrelated change.
    static void GameplayLabelsPostfix(UnityEngine.UI.Dropdown ___unitSystemDropdown) =>
        ___unitSystemDropdown.SetValueWithoutNotify(PlayerPrefs.GetInt("UnitSystem", (int)PlayerSettings.UnitSystem.Metric));

    /// <summary>Sets the options the run names; a game build without them throws MissingFieldException here, not in Awake.</summary>
    static string HoldPlayerSettings()
    {
        if (throttleRelative is bool relative) PlayerSettings.throttleUseRelative = relative;
        if (throttleNegative is bool negative) PlayerSettings.throttleUseNegative = negative;
        if (imperial is bool useImperial) PlayerSettings.unitSystem = useImperial ? PlayerSettings.UnitSystem.Imperial : PlayerSettings.UnitSystem.Metric;
        return $"throttle relative {PlayerSettings.throttleUseRelative}, negative {PlayerSettings.throttleUseNegative}, HUD units {PlayerSettings.unitSystem}";
    }

    List<Dictionary<string, object?>> LoadedPlugins()
    {
        var loaded = Chainloader.PluginInfos.Values;
        var owners = FrameOwners.ByPlugin(loaded.ToDictionary(p => p.Metadata.GUID,
            p => p.Instance != null ? PluginTypes(p.Instance.GetType().Assembly) : Array.Empty<Type>()));
        File.WriteAllText(Path.Combine(runDir, Protocol.FrameOwnersFileName), JsonConvert.SerializeObject(owners));
        return loaded.Select(p => new Dictionary<string, object?>
        {
            [ReplyFields.Guid] = p.Metadata.GUID,
            [ReplyFields.Name] = p.Metadata.Name,
            [ReplyFields.Version] = p.Metadata.Version.ToString(),
            [ReplyFields.Path] = p.Location,
        }).ToList();
    }

    static Type[] PluginTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.OfType<Type>().ToArray();
        }
    }

    const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001;

    [DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);
}
