using System;
using System.IO;
using System.Net;
using HarmonyLib;
using JamesFrowen.Mirage.DebugScripts;
using Mirage;
using Mirage.Serialization;
using Mirage.SocketLayer;
using Mirage.Sockets.Udp;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NoAgenticFramework.Shared;
using NuclearOption.Networking;
using UnityEngine;

namespace NoAgenticFramework;

/// <summary>
/// A peer of decision 11's private loopback group, for a game launched with a peer.json beside its trace. The host holds its
/// game port on loopback alone (a prefix on UdpSocketFactory.GetBindEndPoint, which LagUdp's factory calls too), takes the run
/// token as its password, answers each client's nonce with the token's HMAC, counts the players the error-rate limit kicks
/// and runs LagUdp at the scenario's values; a client sends its nonce once in the game and acts only once the host's answer
/// proves it holds the token. <see cref="Gate"/> stands in for the single-player gate.
/// </summary>
internal sealed class LoopbackGroup
{
    /// <summary>A nonce from a client, then the host's answer with its HMAC, through the game's own Mirage messaging.</summary>
    struct AgenticProof
    {
        public string Nonce, Mac;
    }

    /// <summary>The group this process belongs to, for the static Harmony prefixes.</summary>
    static LoopbackGroup current = null!;

    readonly JObject peer;
    readonly string target;
    int binds, errorKicks;
    string? nonce;
    bool proven;
    float? runningAt;
    MessageHandler? hostHandler, clientHandler;

    LoopbackGroup(JObject peer, string target)
    {
        this.peer = peer;
        this.target = target;
    }

    public string Name => (string)peer[GroupRules.Name]!;

    public string Role => (string)peer[GroupRules.Role]!;

    string Token => (string)peer[GroupRules.Token]!;

    /// <summary>
    /// The group in <paramref name="runDir"/>'s peer.json, its patches applied, or null for a single-player run. A patch that
    /// fails quits the game here, before the menu could host anything.
    /// </summary>
    public static LoopbackGroup? Load(string runDir, string[] args, Harmony harmony)
    {
        string file = Path.Combine(runDir, GroupRules.PeerFile);
        if (!File.Exists(file))
        {
            return null;
        }

        int address = Array.IndexOf(args, "-address"), connect = Array.IndexOf(args, "-autoConnect");
        int at = address >= 0 ? address : connect;
        current = new LoopbackGroup(JObject.Parse(File.ReadAllText(file)), at >= 0 && at + 1 < args.Length ? args[at + 1] : "");
        Writer<AgenticProof>.Write = (w, m) =>
        {
            w.WriteString(m.Nonce);
            w.WriteString(m.Mac);
        };
        Reader<AgenticProof>.Read = r => new AgenticProof { Nonce = r.ReadString(), Mac = r.ReadString() };
        try
        {
            harmony.Patch(AccessTools.Method(typeof(UdpSocketFactory), nameof(UdpSocketFactory.GetBindEndPoint)), new HarmonyMethod(typeof(LoopbackGroup), nameof(Bind)));
            harmony.Patch(AccessTools.Method(typeof(NetworkManagerNuclearOption), nameof(NetworkManagerNuclearOption.StartHostAsync)), new HarmonyMethod(typeof(LoopbackGroup), nameof(Host)));
            harmony.Patch(AccessTools.Method(typeof(NetworkServer), nameof(NetworkServer.ErrorRateLimitReached)), new HarmonyMethod(typeof(LoopbackGroup), nameof(Kicked)));
        }
        catch (Exception e)
        {
            Plugin.Log.LogError("Quitting: a group patch failed, so the host could bind beyond loopback: " + e);
            Application.Quit();
        }

        return current;
    }

    static bool Bind(UdpSocketFactory __instance, ref IBindEndPoint __result)
    {
        __result = __instance.SocketLib == SocketLib.Managed ? new UdpConnectionHandle(new IPEndPoint(IPAddress.Parse(GroupRules.BindAddress), __instance.Port))
            : new NanoConnectionHandle(GroupRules.BindAddress, __instance.Port);
        current.binds++;
        return false;
    }

    /// <summary>
    /// The run token as the host's password. UDPAuthenticate checks it on the host's own local connection too, whose client
    /// answers the challenge only with a client password set. LagUdp's settings object is the one its sockets read.
    /// </summary>
    static void Host(NetworkManagerNuclearOption __instance, HostOptions options)
    {
        options.Password = current.Token;
        __instance.Authenticator.SetClientPassword(current.Token);
        var lag = AccessTools.FieldRefAccess<NetworkManagerNuclearOption, LagSocketFactory>("lagTransport")(__instance).settings;
        lag.Latency = (float?)current.peer[GroupRules.LatencyMs] / 1000f ?? lag.Latency;
        lag.DropChance = (float?)current.peer[GroupRules.Drop] ?? lag.DropChance;
    }

    static void Kicked() => current.errorKicks++;

    /// <summary>Each frame: the proof handler on each new host or client message handler, and a client's nonce once it is in the game.</summary>
    public void Tick()
    {
        if (GameManager.gameState != GameState.Multiplayer)
        {
            return;
        }

        // The proof's clock starts once the mission runs: a client's map load can hold its frames, and its messages, longer.
        runningAt ??= MissionManager.IsRunning ? Time.realtimeSinceStartup : null;
        var network = NetworkManagerNuclearOption.i;
        if (Role == GroupRules.Host && network.Server.Active && network.Server.MessageHandler != hostHandler)
        {
            hostHandler = network.Server.MessageHandler;
            ((IMessageReceiver)hostHandler).RegisterHandler<AgenticProof>((player, m) => player.Send(new AgenticProof { Nonce = m.Nonce, Mac = GroupRules.Proof(Token, m.Nonce) }), false);
        }

        if (Role == GroupRules.Client && network.Client.Active && network.Client.MessageHandler != clientHandler)
        {
            // Each connection proves its host afresh: a proof from an earlier server must not carry over to the next one.
            clientHandler = network.Client.MessageHandler;
            proven = false;
            runningAt = null;
            nonce = Guid.NewGuid().ToString("N");
            ((IMessageReceiver)clientHandler).RegisterHandler<AgenticProof>((_, m) => proven |= m.Nonce == nonce && m.Mac == GroupRules.Proof(Token, nonce), false);
            network.Client.Send(new AgenticProof { Nonce = nonce, Mac = "" });
        }
    }

    public (string State, string Why) Gate()
    {
        var state = GameManager.gameState;
        if (state != GameState.Multiplayer)
        {
            return GroupRules.Gate(Role, state.ToString());
        }

        var network = NetworkManagerNuclearOption.i;
        return GroupRules.Gate(Role, state.ToString(), Transport(network), SteamManager.ServerInitialized, network.Server.Active && network.Server.Listening, binds,
            target, network.Server.Active ? network.Server.AllPlayers.Count : 0, (int)peer[GroupRules.Peers]!, proven, Time.realtimeSinceStartup - (runningAt ?? Time.realtimeSinceStartup), MissionManager.IsRunning);
    }

    string Transport(NetworkManagerNuclearOption network) => (Role == GroupRules.Host ? network.Server.SocketFactory : network.Client.SocketFactory) switch
    {
        UdpSocketFactory => GroupRules.Udp,
        LagSocketFactory { inner: UdpSocketFactory } => GroupRules.LagUdp,
        var other => other != null ? other.GetType().Name : "",
    };

    /// <summary>The sample's net group: role, transport, the players the mission holds, the host's error-rate kicks, and a client's round trip to the host.</summary>
    public void WriteNet(JsonTextWriter w)
    {
        var network = NetworkManagerNuclearOption.i;
        w.WritePropertyName(GroupRules.Net);
        w.WriteStartObject();
        Observation.Field(w, GroupRules.Role, Role);
        Observation.Field(w, GroupRules.Transport, Transport(network));
        Observation.Field(w, GroupRules.Players, UnitRegistry.playerLookup.Count);
        Observation.Field(w, GroupRules.Connections, network.Server.Active ? network.Server.AuthenticatedPlayers.Count : 0);
        Observation.Field(w, GroupRules.ErrorKicks, errorKicks);
        Observation.Field(w, GroupRules.RttMs, Role == GroupRules.Client && network.Client.Active ? Math.Round(network.Client.World.Time.Rtt * 1000, 1) : 0);
        w.WriteEndObject();
    }
}
