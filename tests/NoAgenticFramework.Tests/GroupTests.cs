using System.Net;
using System.Net.Sockets;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;
using static NoAgenticFramework.Tests.ScenarioFileTests;

namespace NoAgenticFramework.Tests;

/// <summary>Decision 11's private loopback group: the gate's conditions, the peer proof, the outside bind check, and the peers and on lint.</summary>
internal static class GroupTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("a group peer is active only in its multiplayer game on UDP or LagUdp, the host bound on loopback and within its head count, the client's host proven", GateConditions),
        ("a non-group session allows multiplayer only with steam-mp and still waits for its mission", SessionGate),
        ("a Steam host refuses restart before the game can drop its clients", SteamHostRestart),
        ("the peer proof is the token's HMAC of the nonce, and a group refuses time, freeze, unfreeze and restart on every peer and spawn on a client", ProofAndRefusals),
        ("the outside check passes the game port on 127.0.0.1 alone, a dual-stack socket on ::ffff:127.0.0.1 among them, and names any other bind", OutsideBind),
        ("peers name one host and its clients; on names a step's peer; a bare peer reads only its log and peer.alive", PeersAndOn),
        ("a step can't read missile_end on a client, in a group or joined, and is sent to the host, which can", ClientMissileEnd),
        ("a bare client cannot share its host's folder by changing case", PeerFolderCase),
        ("groups accept five hours, a bare peer's too", TimeoutCaps),
        ("a group with two windowed peers refuses --resolution, which their tiled windows would drop; one with a single windowed peer takes it, and a group still takes --monitor", ResolutionRefused),
        ("a join target is a 17-digit SteamID64 over Steam or address:port over UDP (IPv6 unbracketed), with an optional password that may not start with '-'", JoinTargets),
        ("a two-PC half reads net.* once linted or run as one (steam-mp or join); a single-player scenario still refuses it", NetPathsOnTwoPcHalves),
        ("a Steam host's ai unit= names a joining player's slot for damage; offline single player and a --join client have no such unit", SteamHostDamagesPeerSlot),
        ("net.connections is available on joined clients and framework group peers, but not on bare peers or offline", ConnectionPaths),
        ("story.md lists every peer's screenshots by their path from the run folder", PeerShotsListed),
    };

    static void PeerShotsListed() => ExpectText(string.Join(" ", RunEnding.Files(Fixture("group_shots"), verdict: true)),
        "story.md verdict.json run.json peers/client/shots/merge.json peers/client/shots/merge.png peers/host/shots/merge.json peers/host/shots/merge.png");

    static void JoinTargets()
    {
        static string Show(string text)
        {
            var (socket, address, port, password, error) = JoinRules.Parse(text);
            return error ?? $"{socket} {address} {port} {password ?? "-"}";
        }

        ExpectText(Show("76561197960287930"), "Steam 76561197960287930 0 -");
        ExpectText(Show("198.51.100.2:7777 hunter2"), "UDP 198.51.100.2 7777 hunter2");
        ExpectText(Show(" 10.0.0.5:27015\r\n"), "UDP 10.0.0.5 27015 -");
        ExpectText(Show("10.0.0.5:27015 -pw"), "a join password may not start with '-', which the game drops");
        ExpectText(Show("10.0.0.5"), "join target 10.0.0.5 is neither a SteamID64 (17 digits) nor <address>:<port>");
        ExpectText(Show("10.0.0.5:70000"), "join target 10.0.0.5:70000 is neither a SteamID64 (17 digits) nor <address>:<port>");
        ExpectText(Show("12345"), "join target 12345 is neither a SteamID64 (17 digits) nor <address>:<port>");
        ExpectText(Show("765611979602879301"), "join target 765611979602879301 is neither a SteamID64 (17 digits) nor <address>:<port>");
        ExpectText(Show("[::1]:7777"), "UDP ::1 7777 -");
        ExpectText(Show("host.example:7777"), "UDP host.example 7777 -");
        ExpectText(Show("README\nPort:7777"), "a join target is one line: the target, then optionally a space and the password");
        ExpectText(Show("76561197960287930\r\nhunter2"), "a join target is one line: the target, then optionally a space and the password");
        ExpectText(Show("not a host!:7777"), "join target not is neither a SteamID64 (17 digits) nor <address>:<port>");
        ExpectText(Show("bad_host!:7777"), "join target bad_host!:7777 is neither a SteamID64 (17 digits) nor <address>:<port>");
        ExpectText(Show("[2001:db8::5]:27015 pw"), "UDP 2001:db8::5 27015 pw");
        ExpectText(Show("  "), "an empty join target; give a SteamID64 or <address>:<port>, then optionally a password");
    }

    static void NetPathsOnTwoPcHalves()
    {
        const string steps = "{ \"require\": { \"path\": \"net.connections\", \"eq\": 2 } }, { \"check\": { \"path\": \"net.players\", \"eq\": 2 } }";
        var half = ScenarioFile.Parse($"{{ {Top} \"steps\": [ {steps} ] }}", Templates, "test", Templates, steamHost: true);
        ExpectText(string.Join(" ", half.Steps.Select(s => s.Condition!.Paths.Single())), "net.connections net.players");
        ExpectContains(Errors(steps)[0], "steps[0].require.path: unknown path \"net.connections\"");
    }

    static void ClientMissileEnd()
    {
        const string group = "\"mission\": \"group_airborne\", \"peers\": { \"h\": { \"role\": \"host\" }, \"c\": { \"role\": \"client\" } },";
        const string missed = "\"check\": { \"not\": { \"event\": \"missile_end\", \"result\": \"hit\" } }, \"for\": 5";
        Parse($"{{ {missed} }}", group);
        string refused = Errors($"{{ \"on\": \"c\", {missed} }}, " + Check, group).Single();
        ExpectContains(refused, "steps[0].check: a client can't read missile_end");
        ExpectContains(refused, "Check missile_end on the host instead");
        ExpectContains(Refused(() => ScenarioFile.Joined(Parse($"{{ {missed} }}"))).Single(), "steps[0].check: a client can't read missile_end");
    }

    static void SteamHostDamagesPeerSlot()
    {
        const string top = "\"mission\": \"group_airborne\", \"mods\": \"clean\",";
        const string damage = """{ "ai": { "unit": "Agentic_Peer2", "damage": "engine_L", "amount": 0.2 } }, """;
        var hit = ScenarioFile.Parse($"{{ {top} \"steps\": [ {damage + Check} ] }}", Templates, "test", Templates, steamHost: true).Steps[0];
        ExpectText($"{hit.Kind} {string.Join(" ", hit.Args)}", "ai unit=Agentic_Peer2 damage=engine_L amount=0.2");
        ExpectContains(Errors(damage + Check, top).Single(e => e.StartsWith("steps[0]")), "no unit in the mission or an earlier spawn is named \"Agentic_Peer2\"");
        ExpectContains(Refused(() => ScenarioFile.Parse($"{{ {top} \"steps\": [ {damage + Check} ] }}", Templates, "test", Templates, steamHost: true, joined: true)).Single(e => e.StartsWith("steps[0]")),
            "no unit in the mission or an earlier spawn is named \"Agentic_Peer2\"");
    }

    static void ConnectionPaths()
    {
        const string check = "\"check\": { \"path\": \"net.connections\", \"eq\": 0 }";
        const string group = "\"mission\": \"group_airborne\", \"peers\": { \"h\": { \"role\": \"host\" }, \"c\": { \"role\": \"client\" } },";
        const string refusal = "net.connections requires a framework peer in a loopback group, --steam-mp or --join";
        ScenarioFile.Parse($"{{ {Top} \"steps\": [ {{ {check} }} ] }}", Templates, "test", Templates, joined: true);
        Parse($"{{ {check} }}, {{ \"on\": \"c\", {check} }}", group);
        ExpectContains(Errors($"{{ {check} }}")[0], refusal);
        ExpectContains(Errors($"{{ \"on\": \"c\", {check} }}", group.Replace("\"client\"", "\"client\", \"mods\": \"none\""))[0], refusal);
    }

    static void GateConditions()
    {
        static string Gate(string role = GroupRules.Host, string state = "Multiplayer", string transport = GroupRules.Udp, bool steam = false, int binds = 1,
            string target = GroupRules.BindAddress, int players = 3, bool proven = true, double runningS = 1, bool running = true)
        {
            var (s, why) = GroupRules.Gate(role, state, transport, steam, listening: role == GroupRules.Host, binds, target, players, peers: 3, proven, runningS, running);
            return $"{s}: {why}";
        }

        ExpectText(string.Join(" | ", Gate(), Gate(GroupRules.Client, binds: 0, players: 9), Gate(transport: GroupRules.LagUdp)), "active:  | active:  | active: ");
        ExpectText(Gate(state: "Menu"), "not_ready: game state Menu");
        ExpectText(Gate(state: "SinglePlayer"), "violation: game state SinglePlayer: a group peer runs only in its multiplayer game");
        ExpectText(Gate(state: "ServerWaiting"), "violation: game state ServerWaiting: a group peer runs only in its multiplayer game");
        ExpectText(Gate(steam: true), "violation: a Steam game server runs in this process");
        ExpectText(Gate(transport: "SteamworksSocketFactory"), "violation: transport SteamworksSocketFactory: a group runs on UDP or LagUdp only");
        ExpectText(Gate(binds: 0), "violation: the host listens without the loopback bind");
        ExpectText(Gate(players: 4), "violation: 4 players in a group of 3");
        ExpectText(Gate(GroupRules.Client, target: "203.0.113.5"), "violation: connected to 203.0.113.5, not 127.0.0.1");
        ExpectText(Gate(GroupRules.Client, proven: false), "not_ready: waiting for the host's proof");
        ExpectText(Gate(GroupRules.Client, proven: false, runningS: 11), "violation: the host gave no proof that it belongs to this run within 10 s");
        ExpectText(Gate(running: false), "not_ready: mission loading");
    }

    static void SessionGate()
    {
        static string Gate(string state = "SinglePlayer", bool running = true, bool listening = false, bool restarting = false, bool steamMp = false)
        {
            var (s, why) = GateStates.SessionGate(state, running, listening, restarting, steamMp);
            return $"{s}: {why}";
        }

        ExpectText(Gate(), "active: ");
        ExpectText(Gate(listening: true), "violation: the host is listening on a network socket");
        foreach (string state in new[] { "Multiplayer", "ServerWaiting" })
        {
            ExpectText(Gate(state), "violation: game state " + state);
            ExpectText(Gate(state, restarting: true), "violation: game state " + state);
            ExpectText(Gate(state, steamMp: true), "active: ");
            ExpectText(Gate(state, listening: true, steamMp: true), "active: ");
            ExpectText(Gate(state, running: false, steamMp: true), "not_ready: mission loading");
            ExpectText(Gate(state, restarting: true, steamMp: true), "not_ready: restarting the mission");
        }

        foreach (bool steamMp in new[] { false, true })
        {
            ExpectText(Gate(running: false, steamMp: steamMp), "not_ready: mission loading");
            ExpectText(Gate(listening: true, restarting: true, steamMp: steamMp), "not_ready: restarting the mission");
            foreach (string state in new[] { "Menu", "Uninitialized", "Editor", "Encyclopedia" })
            {
                ExpectText(Gate(state, listening: true, steamMp: steamMp), "not_ready: game state " + state);
            }
        }

        foreach (bool listening in new[] { false, true })
        {
            ExpectText(Gate(listening: listening, steamMp: true), "violation: multiplayer was requested but the mission is running in single player");
        }
    }

    static void SteamHostRestart()
    {
        const string steps = "{ \"restart\": {} }, { \"check\": { \"path\": \"own.alive\", \"eq\": true } }";
        string scenario = $"{{ {Top} \"steps\": [ {steps} ] }}";
        ExpectText(Refused(() => ScenarioFile.Parse(scenario, Templates, "test", Templates, steamHost: true)).Single(),
            "steps[0].restart: restart is refused on a --steam-mp host: the game restarts in offline single player and drops every client");
    }

    static void ProofAndRefusals()
    {
        // RFC 4231 test case 2.
        ExpectText(GroupRules.Proof("Jefe", "what do ya want for nothing?"), "5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843");
        ExpectText(string.Join(" | ", new[] { (GroupRules.Host, CommandNames.Time), (GroupRules.Client, CommandNames.Restart), (GroupRules.Client, CommandNames.Spawn),
                (GroupRules.Host, CommandNames.Spawn), (GroupRules.Client, CommandNames.Fly), (GroupRules.Host, CommandNames.Freeze), (GroupRules.Client, CommandNames.Unfreeze) }
                .Select(r => GroupRules.Refusal(r.Item1, r.Item2)?.Split(':')[0] ?? "none")),
            "time is refused in a group | restart is refused in a group | spawn runs on the host only, which owns the world | none | none | freeze is refused in a group | unfreeze is refused in a group");
    }

    /// <summary>
    /// Real sockets in this process: the dual-stack socket on ::ffff:127.0.0.1 the bind patch makes NanoSocket open, a second
    /// loopback address as the bind negative binds it, and the stock bind on every interface.
    /// </summary>
    static void OutsideBind()
    {
        WindowsOnly("Windows lists a dual-stack socket on ::ffff:127.0.0.1 as 127.0.0.1 in its UDP listener table");
        static (Socket Socket, int Port) Bind(string address)
        {
            var socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp) { DualMode = true };
            socket.Bind(new IPEndPoint(IPAddress.Parse(address), 0));
            return (socket, ((IPEndPoint)socket.LocalEndPoint!).Port);
        }

        var (mapped, mappedPort) = Bind("::ffff:127.0.0.1");
        var (second, secondPort) = Bind("::ffff:127.0.0.2");
        var (any, anyPort) = Bind("::");
        using (mapped)
        using (second)
        using (any)
        {
            ExpectText(string.Join(" | ", GroupRun.PortBinds(mappedPort).Append(GroupRun.OutsideBind(mappedPort) ?? "passes")), "127.0.0.1 | passes");
            ExpectText(GroupRun.OutsideBind(secondPort) ?? "", $"the game port is bound on 127.0.0.2:{secondPort}, not on 127.0.0.1:{secondPort} alone");
            ExpectContains(GroupRun.OutsideBind(anyPort) ?? "", $"the game port is bound on 0.0.0.0:{anyPort}");
        }
    }

    static void ResolutionRefused()
    {
        var group = Parse(Check, "\"mission\": \"group_airborne\", \"peers\": { \"h\": { \"role\": \"host\" }, \"c\": { \"role\": \"client\" } },");
        var single = Parse(Check, "\"mission\": \"airborne\",");
        var oneWindow = Parse(Check, "\"mission\": \"group_airborne\", \"peers\": { \"h\": { \"role\": \"host\" }, \"c\": { \"role\": \"client\", \"headless\": true } },");
        ExpectText(GroupRun.ResolutionRefusal(group, CliArguments.Resolution(["run", "g", "--resolution", "2560x1440"])) ?? "",
            "--resolution sizes one game's window, but this group's 2 windowed peers tile the monitor's work area, one cell per peer; drop --resolution, or give every client \"headless\": true");
        Expect(GroupRun.ResolutionRefusal(oneWindow, CliArguments.Resolution(["run", "g", "--resolution", "3840x2160"])) is null, "a group whose only windowed peer is the host takes --resolution");
        Expect(GroupRun.ResolutionRefusal(group, CliArguments.Resolution(["run", "g", "--monitor", "primary"])) is null, "a group takes --monitor");
        Expect(GroupRun.ResolutionRefusal(single, CliArguments.Resolution(["run", "s", "--resolution", "2560x1440"])) is null, "a single-player run takes --resolution");
    }

    static void PeerFolderCase()
    {
        const string group = """
            "mission": "group_airborne", "peers": {
              "red": { "role": "host", "mods": "clean" },
              "RED": { "role": "client", "mods": "none" }
            },
            """;
        ExpectContains(Errors(Check, group)[0], "peers.RED: shares a Windows folder with peer \"red\"");
    }

    static void PeersAndOn()
    {
        const string Group = "\"mission\": \"group_airborne\", \"peers\": { \"vanilla\": { \"role\": \"client\", \"mods\": \"none\" }, \"host\": { \"role\": \"host\" },"
            + " \"client\": { \"role\": \"client\", \"mods\": \"mirror\" } },";
        const string OnVanilla = "{ \"on\": \"vanilla\", ";
        var s = Parse("{ \"on\": \"client\", \"mark\": { \"label\": \"m\" } }, " + OnVanilla + "\"check\": { \"all\": [ { \"path\": \"peer.alive\", \"eq\": true }, { \"not\": { \"log\": \"x\" } } ] },"
            + " \"label\": \"up\" }, { \"check\": { \"path\": \"net.role\", \"eq\": \"host\" }, \"label\": \"on the host\" }", Group + " \"lag\": { \"latency_ms\": 150 },");
        ExpectText($"{string.Join(" ", s.Peers.Select(p => p.Name))} | {s.Tier} | {s.Lag}", "host vanilla client | mirror+none+mirror | (150, )");
        ExpectText(string.Join(" | ", s.Steps.Select(step => $"{step.On} {step.Label}")), "client client: label=m | vanilla vanilla: up | host on the host");

        string Error(string steps, string top = Group) => Errors(steps, top)[0];
        const string damage = """{ "on": "client", "act": { "damage": "engine_L", "amount": 0.2 } }, """;
        var hit = Parse(damage + Check, Group).Steps[0];
        ExpectText($"{hit.On} {hit.Kind} {string.Join(" ", hit.Args)}", "client act damage=engine_L amount=0.2");
        ExpectContains(Error(damage.Replace("client", "stranger") + Check), "no peer is named \"stranger\"");
        ExpectContains(Error(damage.Replace("client", "vanilla") + Check), "a bare peer runs no command");
        ExpectContains(Error(damage.Replace("0.2", "2") + Check), "damage takes");
        ExpectContains(Error("""{ "ai": { "unit": "Agentic_Peer4", "damage": "engine_L", "amount": 0.2 } }, """ + Check),
            "use act damage on the client");
        ExpectContains(Error(Check, "\"mission\": \"group_airborne\", \"peers\": { \"a\": { \"role\": \"client\" } },"), "peers: a group is one host and at least one client");
        ExpectContains(Error(Check, "\"mission\": \"group_airborne\", \"peers\": { \"h\": { \"role\": \"host\", \"mods\": \"none\" }, \"c\": { \"role\": \"client\", \"mods\": \"live\" } },"),
            "peers.h.mods: \"none\" is not a tier this peer runs (valid: clean, mirror, none; none only for a client");
        ExpectContains(Error(Check, "\"mission\": \"group_airborne\", \"peers\": { \"h\": { \"role\": \"host\", \"headless\": true }, \"c\": { \"role\": \"client\", \"mods\": \"none\", \"headless\": true } },"),
            "peers.h.headless: only a framework client runs headless");
        ExpectContains(Errors(Check, "\"mission\": \"group_airborne\", \"peers\": { \"h\": { \"role\": \"host\" }, \"c\": { \"role\": \"client\", \"mods\": \"none\", \"headless\": true } },")[0],
            "peers.c.headless: only a framework client runs headless");
        const string SpawnAt = "\"mission\": \"airborne\", \"peers\": { \"h\": { \"role\": \"host\" }, \"c\": { \"role\": \"client\", \"sortie\": true, \"spawn_at\": { \"faction\": \"Boscali\", \"airbase\": ";
        ExpectText(Parse(Check, SpawnAt + "\"Maris Airport\", \"aircraft\": \"COIN\" } } },").Peers[1].SpawnAt ?? "", "Boscali|Maris Airport|COIN|sortie");
        ExpectContains(Error("""{ "on": "c", "fly": { "mode": "taxi" } }, """ + Check,
            SpawnAt + "\"Maris Airport\", \"aircraft\": \"AttackHelo1\" } } },"), "no taxi");
        Parse("""{ "on": "c", "fly": { "mode": "hold", "hdg_deg": 30, "alt_msl_m": 1500, "throttle": 0.7 } }, """ + Check,
            SpawnAt.Replace("airborne", "group_airborne") + "\"Maris Airport\", \"aircraft\": \"AttackHelo1\" } } },");
        ExpectContains(Error("""{ "fly": { "mode": "hold", "hdg_deg": 30, "alt_agl_m": 150 } }, """ + Check,
            SpawnAt + "\"Maris Airport\", \"aircraft\": \"AttackHelo1\" } } },"), "requires a helicopter");
        ExpectContains(Error(damage.Replace("\"client\"", "\"c\"") + Check, SpawnAt + "\"Maris Airport\", \"aircraft\": \"COIN\" } } },"),
            "client damage needs a named mission slot");
        ExpectContains(Errors(Check, SpawnAt + "\"Sandrift Airbase\", \"aircraft\": \"COIN\" } } },")[0], "peer c: Sandrift Airbase starts with Primeva, not Boscali");
        ExpectContains(Errors(Check, SpawnAt + "\"Nowhere\", \"aircraft\": \"COIN\" } } },")[0], "peer c: no airbase \"Nowhere\" (airbases: ");
        ExpectContains(Errors(Check, "\"mission\": \"group_airborne\", \"peers\": { \"h\": { \"role\": \"host\" }, \"c\": { \"role\": \"client\", \"sortie\": true } },")[0],
            "peers.c.sortie: a sortie starts from the airbase spawn_at names, so it needs one");
        ExpectContains(Error(Check, "\"mission\": \"airborne\", \"peers\": { \"h\": { \"role\": \"host\" }, \"c\": { \"role\": \"client\" } },"),
            "mission airborne: 1 aircraft have \"playerControlled\": true; a group of 2 needs one per peer");
        ExpectContains(Error(Check, Group + " \"mods\": \"clean\","), "mods: a group names mods, plugins and config per peer in \"peers\"");
        ExpectContains(Error(Check, "\"mission\": \"airborne\", \"lag\": true,"), "lag: true, or { \"latency_ms\": ms, \"drop\": chance }, runs a group's host on LagUdp, so it needs \"peers\"");
        ExpectContains(Error("{ \"on\": \"nobody\", \"mark\": { \"label\": \"m\" } }, " + Check), "steps[0].on: no peer is named \"nobody\" (peers: host, vanilla, client)");
        ExpectContains(Errors("{ \"on\": \"client\", \"mark\": { \"label\": \"m\" } }, " + Check)[0], "steps[0]: unknown field \"on\" (valid: mark)");
        ExpectContains(Error("{ \"time\": { \"scale\": 0 } }, " + Check), "steps[0].time: time is refused in a group");
        ExpectContains(Error("{ \"on\": \"client\", \"spawn\": { \"kind\": \"missile\", \"type\": \"AAM2\", \"name\": \"m1\" } }, " + Check), "steps[0].spawn: spawn runs on the host only");
        ExpectContains(Error(OnVanilla + "\"mark\": { \"label\": \"m\" } }, " + Check), "steps[0]: a bare peer runs no command and records nothing");
        ExpectContains(Error(OnVanilla + "\"check\": { \"event\": \"eject\" } }"), "steps[0].check: a bare peer's trace holds its player.log and peer.alive alone");
        ExpectContains(Error(OnVanilla + "\"check\": { \"path\": \"own.alive\", \"eq\": true } }"), "steps[0].check.path: unknown path \"own.alive\" (valid: peer.alive)");
        ExpectContains(Error("{ \"check\": { \"path\": \"peer.alive\", \"eq\": true } }"), "steps[0].check.path: unknown path \"peer.alive\"");
        ExpectContains(Errors("{ \"check\": { \"path\": \"net.players\", \"eq\": 2 } }")[0], "steps[0].check.path: unknown path \"net.players\"");
        ExpectContains(Error("{ \"on\": \"client\", \"mark\": { \"label\": \"m\" } }, { \"check\": { \"log\": \"x\", \"since\": \"m\" } }"), "steps[1].check.since: no earlier mark step is labelled \"m\"");
    }

    static void TimeoutCaps()
    {
        const string Group = "\"mission\": \"group_airborne\", \"peers\": { \"host\": { \"role\": \"host\" }, \"client\": { \"role\": \"client\" } },";
        string bareGroup = Group.Replace("\"role\": \"client\"", "\"role\": \"client\", \"mods\": \"none\"");
        Expect(Parse(Check, bareGroup + " \"timeout\": 18000,").TimeoutS == 18000, "a group with a bare peer accepts five hours");
        Expect(Parse(Check, Group + " \"timeout\": 18000,").TimeoutS == 18000, "framework-only groups accept five hours");
        Expect(Errors(Check, Group + " \"timeout\": 18001,")[0].StartsWith("timeout:", StringComparison.Ordinal), "framework-only groups refuse more than five hours");
    }
}
