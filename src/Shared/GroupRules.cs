using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace NoAgenticFramework.Shared;

/// <summary>
/// Decision 11's private loopback group, the rules the plugin, the runner and the tests share: what peer.json holds, the one
/// address a host may hold its game port on, the HMAC a host answers a client's nonce with, the commands a group refuses, the
/// gate state of a group peer, and the paths a group peer's sample adds (<c>net.*</c>) or a bare peer's trace holds
/// (<c>peer.alive</c>).
/// </summary>
public static class GroupRules
{
    public const string Host = "host", Client = "client";

    /// <summary>A client tier: no framework and no Doorstop, judged by its player.log and its process alone.</summary>
    public const string Bare = "none";

    /// <summary>Beside a framework peer's trace: its name and role, the group's token, UDP port and head count, and the host's lag.</summary>
    public const string PeerFile = "peer.json";

    public const string Name = "name", Role = "role", Token = "token", Port = "port", Peers = "peers", LatencyMs = "latency_ms", Drop = "drop";

    /// <summary>The address the host's bind patch takes; the runner kills a group whose host holds the game port on any other.</summary>
    public const string BindAddress = "127.0.0.1";

    /// <summary>Seconds a client's mission runs without the host's proof before it reads the group as a violation.</summary>
    public const double ProofTimeoutS = 10;

    public const string Udp = "UDP", LagUdp = "LagUdp";

    // A framework peer's net group, and the bare peer's one path.
    // connections counts the server's authenticated players (Mirage's NetworkServer.AuthenticatedPlayers, the host's own
    // included once it authenticates): a joining client counts there from authentication on, while it still loads the map,
    // before players (the mission's spawned players) counts it. A connection still authenticating, or refused, never counts.
    public const string Net = "net", Transport = "transport", Players = "players", Connections = "connections", ErrorKicks = "error_kicks", RttMs = "rtt_ms";
    public const string Peer = "peer", PeerAlive = Peer + "." + SampleFields.Alive;
    public static readonly IReadOnlyList<string> NetStrings = new[] { Net + "." + Role, Net + "." + Transport };
    public static readonly IReadOnlyList<string> NetPaths = NetStrings.Concat(new[] { Players, Connections, ErrorKicks, RttMs }.Select(f => Net + "." + f)).ToList();

    /// <summary>HMAC-SHA256 of the nonce under the group token, in lower-case hex: a host that answers it holds the run's token.</summary>
    public static string Proof(string token, string nonce)
    {
        using var mac = new HMACSHA256(Encoding.UTF8.GetBytes(token));
        return BitConverter.ToString(mac.ComputeHash(Encoding.UTF8.GetBytes(nonce))).Replace("-", "").ToLowerInvariant();
    }

    /// <summary>Why a group peer refuses <paramref name="command"/>, or null; lint gives the same reason for a step.</summary>
    public static string? Refusal(string role, string command) => command switch
    {
        CommandNames.Time => "time is refused in a group: the game pauses only in single player, so a paused peer would drift from the rest",
        CommandNames.Freeze or CommandNames.Unfreeze => $"{command} is refused in a group: the game pauses only in single player, so a frozen peer would drift from the rest",
        CommandNames.Restart => "restart is refused in a group: the game's Restart Mission re-hosts as offline single player and drops every client",
        CommandNames.Spawn when role != Host => "spawn runs on the host only, which owns the world",
        _ => null,
    };

    /// <summary>
    /// A group peer's gate state (decision 11) and why, from what it sees: its role and game state, the transport its socket
    /// factory runs, whether a Steam game server or the host's listener runs and how often the bind patch ran, the address a
    /// client connected to, the host's players against the head count, whether the host proved itself and for how long the
    /// mission has run, and whether it runs. Violation, which quits, for anything outside the private loopback group; not
    /// ready while it boots, loads or waits for the host's proof; active once every condition holds.
    /// </summary>
    public static (string State, string Why) Gate(string role, string gameState, string transport = "", bool steamServer = false, bool listening = false,
        int binds = 0, string target = "", int players = 0, int peers = 0, bool proven = false, double runningS = 0, bool missionRunning = false)
    {
        // A peer.json is a file anyone can write: a role the runner never writes must not reach the host-only or client-only
        // checks, which a stranger's server would pass.
        if (role is not (Host or Client))
        {
            return (GateStates.Violation, $"role {role} is not a group role");
        }

        if (gameState is "ServerWaiting" or "SinglePlayer")
        {
            return (GateStates.Violation, $"game state {gameState}: a group peer runs only in its multiplayer game");
        }

        if (gameState != "Multiplayer")
        {
            return (GateStates.NotReady, "game state " + gameState);
        }

        string? violation = steamServer ? "a Steam game server runs in this process"
            : transport is not (Udp or LagUdp) ? $"transport {transport}: a group runs on {Udp} or {LagUdp} only"
            : role == Host && !listening ? "the host peer is not hosting"
            : role == Host && binds == 0 ? "the host listens without the loopback bind"
            : role == Host && players > peers ? $"{players} players in a group of {peers}"
            : role == Client && target != BindAddress ? $"connected to {target}, not {BindAddress}"
            : role == Client && !proven && runningS > ProofTimeoutS ? $"the host gave no proof that it belongs to this run within {ProofTimeoutS} s"
            : null;
        return violation is not null ? (GateStates.Violation, violation)
            : role == Client && !proven ? (GateStates.NotReady, "waiting for the host's proof")
            : missionRunning ? (GateStates.Active, "") : (GateStates.NotReady, "mission loading");
    }
}
