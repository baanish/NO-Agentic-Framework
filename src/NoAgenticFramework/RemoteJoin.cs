using System;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using Mirage;
using Newtonsoft.Json;
using NoAgenticFramework.Shared;
using NuclearOption.Networking;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// A two-PC half under --steam-mp (a Steam host) or run --join (a client of a host on another PC): the sample's net group, and
/// for a client the join itself. The client holds at the menu until the Encyclopedia lists every awaited key
/// (<see cref="ContentWait"/>) and the aircraft catalog has settled (a content addon such as Blueprinter registers its
/// aircraft after the menu loads), then, for an <c>@file</c> target, writes <c>&lt;file&gt;.menu</c>
/// and waits for the file to hold a settled target (<see cref="JoinRules.Settled"/>); then it starts the game's own client as
/// <c>-autoConnect</c> does (CommandLineArgParser.cs:244-285) on the main thread. Any disconnect the framework did not ask
/// for ends the run through the plugin's own quit, instead of leaving a game at the menu.
/// </summary>
sealed class RemoteJoin
{
    const float CatalogSettleS = 3f, PollS = 1f;

    static int errorKicks;

    readonly string? target;
    readonly Action<string> requestQuit, endSession;
    readonly Func<bool> quitting;
    int catalogCount = -1;
    float settledAt, nextPollAt;
    bool menuTold, started, keysHeld, keysListed, joined;
    byte[]? lastRead;
    string? lastDiagnostic;

    RemoteJoin(string? target, Action<string> requestQuit, Action<string> endSession, Func<bool> quitting)
    {
        this.target = target;
        this.requestQuit = requestQuit;
        this.endSession = endSession;
        this.quitting = quitting;
    }

    /// <summary>A run --join client, as against a --steam-mp host.</summary>
    public bool Joining => target is not null;

    /// <summary>A join client not (or no longer) connected to a host: never ready, whatever its game state says.</summary>
    public bool WaitingForHost => Joining && !(NetworkManagerNuclearOption.i.Client.IsConnected && !NetworkManagerNuclearOption.i.Client.IsHost);

    /// <summary>
    /// For a --steam-mp session. <paramref name="requestQuit"/> is the plugin's own quit (logged as an error, controls released),
    /// <paramref name="endSession"/> the same quit logged as a warning, for a host that ended the session this client joined;
    /// <paramref name="quitting"/> says whether the framework has already asked for the shutdown.
    /// </summary>
    public static RemoteJoin? Load(string[] args, Harmony harmony, Action<string> requestQuit, Action<string> endSession, Func<bool> quitting)
    {
        if (!args.Contains(Protocol.SteamMpFlag))
        {
            return null;
        }

        try
        {
            harmony.Patch(AccessTools.Method(typeof(NetworkServer), nameof(NetworkServer.ErrorRateLimitReached)), new HarmonyMethod(typeof(RemoteJoin), nameof(Kicked)));
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning("net.error_kicks stays 0: the error-rate patch failed: " + e.Message);
        }

        int at = Array.IndexOf(args, Protocol.JoinFlag);
        return new RemoteJoin(at >= 0 && at + 1 < args.Length ? args[at + 1] : null, requestQuit, endSession, quitting);
    }

    static void Kicked() => errorKicks++;

    public void Tick()
    {
        joined |= started && !WaitingForHost && MissionManager.IsRunning;
        if (target is null || started || MainMenu.State != MainMenu.LoadingState.Loaded || GameManager.gameState != GameState.Menu)
        {
            return;
        }

        int count = Encyclopedia.Lookup?.Count ?? 0;
        if (count != catalogCount)
        {
            catalogCount = count;
            settledAt = Time.realtimeSinceStartup + CatalogSettleS;
        }

        if (!keysHeld)
        {
            keysHeld = true;
            HoldForKeys().Forget();
        }

        if (!keysListed || Time.realtimeSinceStartup < settledAt || Time.realtimeSinceStartup < nextPollAt)
        {
            return;
        }

        nextPollAt = Time.realtimeSinceStartup + PollS;
        string? text = target;
        if (target.StartsWith(JoinRules.FilePrefix))
        {
            text = ReadAddressFile(target.Substring(JoinRules.FilePrefix.Length));
            if (text is null)
            {
                return;
            }
        }

        var (socket, address, port, password, error) = JoinRules.Parse(text);
        if (error is not null)
        {
            // The runner refuses a bad --join target before launch, so this is only a guard.
            started = true;
            requestQuit("join target: " + error);
            return;
        }

        started = true;
        var options = socket == JoinRules.Steam ? new ConnectOptions(SocketType.Steam, address) : new ConnectOptions(SocketType.UDP, address, port);
        if (!string.IsNullOrEmpty(password))
        {
            options.Password = password;
        }

        var network = NetworkManagerNuclearOption.i;
        // The run's own end (the runner's quit, or a quit the plugin asked for) closes the connection too. A host that closes
        // the connection of a client already in its mission (Mirage's RequestedByRemotePeer: its run ended, or a kick) ends
        // the session; any other disconnect, a refused or failed join or a timeout among them, ends the run as a join failure.
        network.Client.Disconnected.AddListener(reason =>
        {
            if (quitting())
            {
                Plugin.Log.LogInfo($"Join: this client closed its connection ({reason})");
                return;
            }

            if (joined && reason == ClientStoppedReason.RemoteConnectionClosed)
            {
                endSession($"{JoinRules.HostEnded} ({reason})");
                return;
            }

            requestQuit($"the joined host disconnected or refused this client ({reason})");
        });
        Plugin.Log.LogInfo($"Join: starting the client over {socket} with {catalogCount} catalog entries");
        try
        {
            network.StartClient(options);
        }
        catch (Exception e)
        {
            // Steam, for one, can refuse a well-formed id at once. The type and message only: never the address file's body.
            requestQuit($"the client could not start ({e.GetType().Name}: {e.Message})");
        }
    }

    async UniTaskVoid HoldForKeys()
    {
        await ContentWait.Hold("join", CancellationToken.None);
        keysListed = true;
    }

    /// <summary>
    /// The settled target in the address file, or null to poll again. The <c>.menu</c> marker is written first, and counts as
    /// told only once written; a folder or file the game can't use is reported once as a join diagnostic and polled again.
    /// The file's body is never logged: it may hold the host's password.
    /// </summary>
    string? ReadAddressFile(string file)
    {
        try
        {
            if (!menuTold)
            {
                File.WriteAllText(file + JoinRules.MenuSuffix, DateTime.UtcNow.ToString("o"));
                menuTold = true;
                Plugin.Log.LogInfo($"Join: at the menu with {catalogCount} catalog entries; waiting for the address file");
            }

            if (!File.Exists(file))
            {
                return JoinRules.Poll(ref lastRead, null);
            }

            byte[] read = File.ReadAllBytes(file);
            bool unchanged = lastRead is not null && read.SequenceEqual(lastRead);
            string? settled = JoinRules.Poll(ref lastRead, read);
            if (settled is null && unchanged)
            {
                Diagnose("the address file holds no target yet (a SteamID64 or <address>:<port>, then optionally a password)");
            }

            return settled;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Diagnose($"{e.GetType().Name} on the address file or its marker: {e.Message}");
            return JoinRules.Poll(ref lastRead, null);
        }
    }

    void Diagnose(string text)
    {
        if (text != lastDiagnostic)
        {
            lastDiagnostic = text;
            Plugin.Log.LogWarning("Join: " + text + "; still waiting");
        }
    }

    /// <summary>The sample's net group as a group peer's has it (<see cref="LoopbackGroup.WriteNet"/>), for a Steam host or a joined client.</summary>
    public static void WriteNet(JsonTextWriter w)
    {
        var network = NetworkManagerNuclearOption.i;
        bool hosting = network.Server.Active;
        w.WritePropertyName(GroupRules.Net);
        w.WriteStartObject();
        Observation.Field(w, GroupRules.Role, hosting ? GroupRules.Host : network.Client.Active ? GroupRules.Client : "");
        Observation.Field(w, GroupRules.Transport, (hosting ? network.Server.SocketFactory : network.Client.Active ? network.Client.SocketFactory : null)?.GetType().Name ?? "");
        Observation.Field(w, GroupRules.Players, UnitRegistry.playerLookup.Count);
        Observation.Field(w, GroupRules.Connections, hosting ? network.Server.AuthenticatedPlayers.Count : 0);
        Observation.Field(w, GroupRules.ErrorKicks, errorKicks);
        Observation.Field(w, GroupRules.RttMs, !hosting && network.Client.Active ? Math.Round(network.Client.World.Time.Rtt * 1000, 1) : 0);
        w.WriteEndObject();
    }
}
