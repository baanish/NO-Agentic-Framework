# Multiplayer tests with no-agentic

This guide shows how to test a multiplayer mod for Nuclear Option with `no-agentic`, then lists what the game's networking does that a mod author needs to know. It was written against Nuclear Option 0.34.x (Steam build 24724372, build hash cb745d6c44f1), and its main points on hosting, joining, authentication, player slots and headless processes were checked again in 0.35.3 (Steam build 27560655). 0.35.4 (27635720) changed none of them.

Pick the setup that matches what you need to prove:

| You want to test | Use | Where |
| --- | --- | --- |
| A modded peer against a vanilla or modded peer, on one PC | A private loopback group: a `peers` block in the scenario | [Test on one PC with a private loopback group](#test-on-one-pc-with-a-private-loopback-group) |
| A person or another PC joining your modded host over Steam | `run --steam-mp` (or `launch --steam-mp`) on the host | [Host a Steam game for a second PC](#host-a-steam-game-for-a-second-pc) |
| A scripted client on a second PC, with its own checks | `run --join <target>` on the second PC | [A scripted client on the second machine](#a-scripted-client-on-the-second-machine) |

A loopback pass does not prove two PCs: a group runs every peer on one account, over plain UDP, on one clock.

Evidence conventions. A game citation such as `NetworkAuthenticatorNuclearOption.cs:960-971` is a file and line range in an ILSpy decompile of the 0.34.x build's `Assembly-CSharp.dll`; each file is named for the class it holds. Later builds moved many of those lines, so look a citation up by the member it names. Mirage citations name a type and member in the game's Mirage DLLs (`ilspycmd -t` on the installed DLL). "(inferred)" marks a claim not read in code or measured. "(reported, not re-read)" marks a citation from a decompile of the dedicated server's build 26327503 that this guide has not checked a second time.

Terms:
- **Mirage**: the game's networking library. One game process runs exactly one network role: a host (server plus a local player), a dedicated server (server only), or a client. `NetworkManagerNuclearOption` is a singleton, and `StartClient` throws if a client is already active (NetworkManagerNuclearOption.cs:879-913).
- **Transport** (the game calls it `SocketType`): `Steam` (Steam peer-to-peer, addressed by SteamID), `SteamGameServer` (the same, for a Steam-registered dedicated server), `UDP` (plain IP and port), `Offline`, and two latency simulators, `LagUdp` and `LagSteam` (NetworkManagerNuclearOption.cs:915-955).
- **Doorstop profile**: Doorstop's `--doorstop-target-assembly` points one game process at the framework's DLL, which gives it private PlayerPrefs and starts its own copy of BepInEx. The framework gives every run, and every peer of a group, its own profile (DESIGN.md decision 9).
- **Headless**: `-batchmode -nographics`, which leaves no graphics device. The game checks this as `GameManager.IsHeadless` (GameManager.cs:258-261).
- **PlayerPrefs**: Unity's per-user settings store. On Windows it is the registry key `HKCU\Software\Shockfront\NuclearOption`.

## Test on one PC with a private loopback group

To test peers against each other on one PC, add a `peers` block to the scenario and run it with `no-agentic run`. The runner starts one retail `NuclearOption.exe` per peer, all on loopback UDP and all on the Steam account already signed in, then runs the steps against the peers you name.

```jsonc
// A vanilla client stays connected and error-free while a modded host flies and fights.
{
  "mission": "group_airborne",              // four airborne playerControlled slots: host first, then each client
  "peers": {
    "host":    { "role": "host",   "mods": "mirror", "plugins": ["../../src/MyMod/bin/Release/netstandard2.1/"] },
    "vanilla": { "role": "client", "mods": "none" }
  },
  "lag": { "latency_ms": 100, "drop": 0.01 },   // LagUdp on the host: client-to-host packets only
  "timeout": 240,
  "steps": [
    { "require": { "path": "net.players", "eq": 2 }, "label": "the vanilla client joined" },
    { "fly": { "mode": "hold", "alt_msl_m": 3000, "hdg_deg": 0, "throttle": 0.8 } },
    { "spawn": { "kind": "missile", "type": "AAM2", "faction": "Boscali", "target": "own", "back_m": 3500, "speed_mps": 450, "name": "m1" } },
    { "check": { "path": "net.error_kicks", "eq": 0 }, "for": 60, "label": "no peer was kicked for messages the host can't handle" },
    { "on": "vanilla", "check": { "path": "peer.alive", "eq": true }, "label": "the vanilla client is still connected" },
    { "on": "vanilla", "check": { "not": { "log": "Exception" } }, "label": "the vanilla client logged no exceptions" }
  ]
}
```

In `examples/group/`, `client_damage` uses `act damage` on a client and checks that only the client's aircraft loses health. `fixture_message` runs a framework host and client with the fixture mod, whose host sends its own Mirage message to every client, beside a bare client that has no handler for it and stays connected. `furball` hands the host and the first client to the game's AI, each with the other as its target, on the `group_furball` mission.

### Peer kinds

A group is one host and one or more clients. The host always carries the framework, because only the framework can hold the host to loopback (see [What ends a group run](#what-ends-a-group-run)), so a "vanilla host" means the framework with no mod under test. A bare peer is always a client.

| Peer kind | Peer fields | Can run | Typical use |
| --- | --- | --- | --- |
| Host | `"role": "host"`, `"mods"` `clean` or `mirror`, `plugins` for the mods under test or none | Every step but `time` and `restart`, `spawn` included (the server owns the world) | Modded host against a vanilla client; vanilla host against a modded client |
| Framework client | `"role": "client"`, `"mods"` `clean` or `mirror` | `fly`, `act`, `screenshot`, `watch`, `config` and readback; no `spawn`, `time` or `restart` | A modded client, or a vanilla-gameplay client that can still fly and read back UI |
| Bare client | `"role": "client", "mods": "none"` | No commands. The runner writes its trace from its `player.log` and its process | A truly vanilla peer, for crash, log and disconnect checks |
| Airbase join | `"spawn_at": { "faction", "airbase", "aircraft" }`, optional `"sortie": true` | As its kind. It joins at the named airbase down the path the map and aircraft menu take, takes no mission slot, and with `sortie` taxis, takes off and hands itself to the game's combat AI as soon as it is in | Stock-style missions such as a copy of Escalation |
| Headless framework client | `"headless": true` on a framework client | As a framework client, but nothing renders, so no `screenshot` | Extra peers that load the host without a window |

`live` takes no group. `no-agentic lint --list` prints the peer fields and their values.

### Missions and flying peers

Flying peers come from the mission's `playerControlled` slots. `group_airborne` carries four airborne KR-67 (`Multirole1`) slots for Primeva, 1 km apart, ordered by `playerControlledPriority`. The host joins first and takes the top slot, and each client takes the next as it joins. The slot's aircraft also sets the joining player's faction, so no `faction` command is needed. `group_furball` gives the first client the opposing side's slot. Lint asks a group's mission for one slot per peer that has no `spawn_at`.

### Scenario rules in a group

- **Pick the peer with `on`.** A step runs against the peer its `on` names, the host by default, and its conditions read that peer's trace.
- **A bare peer only waits and checks.** It supports `wait`, `require` and `check` steps on log conditions over its `player.log` and on `peer.alive` (its process is running; with `-autoConnect` that means still connected). Its log conditions read its whole `player.log`. Lint enforces both.
- **`net.*` paths on framework peers.** A framework peer's sample adds `net.role`, `net.transport`, `net.players` (the players the mission holds), `net.connections` (the server's authenticated players, its own included, counted from authentication on, while a client still loads the map), `net.error_kicks` (the host's error-rate kicks) and `net.rtt_ms` (a client's round trip to the host).
- **Refused steps.** Lint and the plugin refuse `time` (the game pauses only in single player, LeaderboardMenu.cs:117-119, so a paused peer would drift from the rest) and `restart` (`RestartMission` re-hosts as offline single player and drops every client, MissionManager.cs:424-434). `spawn` runs on the host only.
- **Missile results on the host.** `missile_end` and `kill` come from the host alone, so check them on the host. Lint refuses a step that reads `missile_end` on a client, and one that reads `kill` there ends INCONCLUSIVE `harness:`. A client still gets `own_launch`, `warning_on` and `warning_off`.
- **1x only.** A group plays at 1x. A `speed` above 1, from the scenario or `--speed`, is refused; drop it or pass `--realtime`.
- **`run` only.** A group refuses `launch`, `--steam` and `--steam-mp`.
- **Wall time across peers.** Cross-peer checks align on wall time, because every peer shares one clock while each sim clock started at a different moment. The story is told from the host's trace.
- **Lag.** `"lag": true` runs the host on `LagUdp` with the game's shipped values (about 100 ms, up to 1% loss); `"lag": { "latency_ms", "drop" }` sets your own. `LagUdp` delays and drops inbound packets only, so on the host it shapes client-to-host traffic. On game build 24724372, 100 ms and 1% loss read as a 130.5 ms client round trip.
- **Chat notice.** Every framework peer posts the same all-chat notice as a two-PC session, saying an AI agent drives it ([Host a Steam game for a second PC](#host-a-steam-game-for-a-second-pc)), so a group's chat carries each peer's notice. The plugin logs each notice once its own chat has accepted it (`Agent notice: sent to the chat, for N players in the session.`, `player` when N is 1), which a `log` step can read; the server's rate limit could still drop it.
- **AI in a group.** `fly mode=ai` gives the game's AI the jet of the one peer it is sent to, on a client as on the host. The mission's AI aircraft belong to the host, so `ai` steps and `truth.ai.<name>` paths belong on the host (DESIGN.md decision 11, "The game's AI in a group").

### What the runner does with a group

1. **Preflight.** As in a single-player run: no NuclearOption process may be running before the host launches.
2. **Mission.** The runner installs one `Missions/_agentic <name>/` folder, since only the host loads the mission.
3. **Peer folders.** Each framework peer gets `<run>/peers/<peer>/` with its own profile, `player.log`, `trace.jsonl` (`trace.jsonl.gz` once the run ends, read with `no-agentic trace <run> --peer <peer>`), `LogOutput.log` and `peer.json` (name, role, run token, game port, head count, lag values). A bare peer gets a `player.log` and the trace the runner writes. Every peer also gets `prefs.hive`, its private copy of the player's PlayerPrefs.
4. **Ports.** One free loopback UDP game port (an ephemeral one, far from 7777, so a real session can't collide) and one free loopback TCP command port per framework peer.
5. **Launch in order.** The host first, through its ready gate; then each client once every peer before it has passed its gate. A framework client passes its own ready gate, which waits for the host's proof (below); a bare client counts once the host's `net.players` includes it. Each peer runs at `-limitframerate 60` (uncapped for a `perf` or `slices` step). The windows tile the host's monitor in a grid as normal windows with a title bar a person can drag them by, and stay restored with focus handed back, never minimized; when the host is the only windowed peer, `--resolution` sizes its borderless window (centred on the monitor) for a frame of exactly that size, and it is minimized unless `--show`, or unless that monitor shows no other app's window (DESIGN.md decision 7). A client gets a 10 s connect window: 40 attempts 0.25 s apart (NetworkManagerNuclearOption.cs:915-952).
6. **Teardown.** The runner quits the clients (a bare one by closing its window), then the host, and kills each by PID if it is still running 30 s later. It removes the mission folder once the last peer exits.

Each peer reads and writes only its private PlayerPrefs, so no peer sees another's settings change and none reaches the player's key ([REFERENCE.md](REFERENCE.md), "Never write the player's PlayerPrefs"). Set per-peer settings with the peer's `config` and runtime `config` steps.

The equivalent stock command lines, with the framework's flags kept:

```
host:    NuclearOption.exe --doorstop-enabled true --doorstop-target-assembly <tool>/plugin/NoAgenticFramework.dll
           -agentic <run>/peers/host -agenticBepInEx <run>/peers/host/profile/BepInEx -ServerRemoteCommands <tcp-port> -logFile <run>/peers/host/player.log
           -autoHost -mission "_agentic <name>" -state Multiplayer -socket UDP -port <udp>
vanilla: NuclearOption.exe --doorstop-enabled true --doorstop-target-assembly <tool>/plugin/NoAgenticFramework.dll
           -logFile <run>/peers/vanilla/player.log -autoConnect 127.0.0.1 <run-token> -port <udp>
```

### What ends a group run

The plugin stays inert without `-agentic`. With a `peer.json` beside its trace, a framework peer runs the group's gate instead of the single-player one. The gate is active only while every condition below holds, checked on every command and sample; anything else is a violation, and the peer quits.

- **Game state and transport.** The game state is Multiplayer (SinglePlayer and ServerWaiting are violations) and the socket factory is `UDP` or `LagUdp`. `Steam`, `SteamGameServer` and `LagSteam` are violations, and so is a Steam game server in the process (`SteamManager.ServerInitialized`).
- **Host bind.** The host holds its game port on loopback only. The stock bind is every interface (`::0`), and Windows Firewall may already admit the exe, so the plugin's prefix on `UdpSocketFactory.GetBindEndPoint` (which `LagUdp`'s factory calls too) returns `127.0.0.1:<port>`. A host that listens without the prefix having run is a violation. The runner checks the same thing from outside: on every tick from the host's launch it reads the address of every UDP socket on the game port from the system's tables (`IPGlobalProperties.GetActiveUdpListeners`, whichever process holds it), and kills every process of the group, INCONCLUSIVE `harness:`, on any address but `127.0.0.1`. NanoSocket opens the patched bind as a dual-stack socket on `::ffff:127.0.0.1`, which those tables list as `127.0.0.1`. On game build 24724372, a scratch plugin binding 127.0.0.2 had its group killed 7.9 s after launch.
- **Host password.** The host's password is the run token, so a stray local process can't authenticate even if the bind check failed.
- **Client target and host proof.** A client is connected to `127.0.0.1`, and the host has proved it belongs to this run. Once authenticated, the client plugin sends a nonce in a framework Mirage message, and the host plugin answers with the nonce's HMAC-SHA256 under the token. The client reads not ready until the answer comes, and a violation if it has not come 10 s after its mission runs. A local UDP forwarder pointing at a public server can't answer, so connecting to 127.0.0.1 alone isn't enough.
- **Head count.** The host's player count never exceeds the declared peer count, so a stranger joining is a violation that stops the group.
- **Command port.** A `ServerRemoteCommands` bind failure only logs a warning (ServerRemoteCommands.cs:131-138), so a group peer's `ready` reply carries its PID, and a command port answered by another process ends the run `harness:`.

This stops casual or accidental misuse of the shipped DLL, not someone who rebuilds it. The plugin never ships to NOMNOM or NOMM and lives only in run profiles.

## Host a Steam game for a second PC

To let another PC join your modded host, run the scenario with `--steam-mp`:

```
no-agentic lint host.scenario.jsonc --steam-mp
no-agentic run host.scenario.jsonc --steam-mp --realtime
```

`--steam-mp` hosts the scenario's mission as a Steam game (`-autoHost -socket Steam`) that another account joins by the host's SteamID64 through Steam's relay. A person on the other PC can join from the game with `-autoConnect <host SteamID64>`; a scripted client joins with `run --join` (next section). `launch --steam-mp` does the same for a session you drive with `call`.

- **It is not password-protected.** The game is unlisted, but any Steam account with the game that knows the host's SteamID64 can join while it runs.
- **The framework posts a chat notice to all-chat.** The framework's player says in all-chat, through the game's own chat (`ChatManager.SendChatMessage`), "This player is driven by an AI agent testing a mod. If this is a real match, it should not be here: please vote to kick it." It sends the notice at the start of the session, 5 wall seconds after another player joins (at most once every 15 s), and every five minutes, inside the game's chat rate limit. The 15 s and the five minutes are on the game's clock, which that limit counts, so they shrink in wall time on a host above 1x, and a game whose clock is stopped sends nothing after the first notice. The server applies its own rate limit after that, and a player who has turned chat off does not see it. It is one message, worded to fit the 128 characters the game allows a chat message (`ChatManager.CmdSendChatMessage`). The tool is for testing in your own sessions, and people in a public match should be able to see what is happening and vote the player out. It is a courtesy notice, not a lock: the source is open, so a build can remove it.
- **Use a different Steam account on the second PC.** A second login on the same account disconnects the player, and Steam auth allows one seat per account (see [Accounts and authentication](#accounts-and-authentication)).
- **Pass `--realtime`.** `--steam-mp` does not force 1x on the host, and a joined client always plays at 1x, so a host at the default 4x plays at a different speed from its client. Leave `time` steps out of the host's scenario for the same reason.
- **Lint with `--steam-mp`.** Without it, lint rejects `net.*` paths and a mission with more than one `playerControlled` slot; with it, the mission may carry extra slots for players joining from other PCs.
- **Damage a joined client from the host.** A joining player's aircraft takes its `playerControlled` slot's UniqueName, and the host's scenario damages it with `{ "ai": { "unit": "Agentic_Peer2", "damage": "engine_L", "amount": 0.2 } }`. Lint accepts a slot name there only with `--steam-mp`. The `--join` client has no command channel to the host, so it checks the damage with `own.hp_frac` or the `damage` event.
- **No `restart`.** Lint and `call restart` refuse it because the game restarts in offline single player and drops every client.
- **Single-player scenarios only.** `--steam-mp` refuses a `peers` group, which stays on loopback.

Both halves write `net.role`, `net.transport`, `net.players`, `net.connections`, `net.error_kicks` and `net.rtt_ms`. A host's `net.connections` counts the joining client from authentication on, so it is the step to wait on:

```jsonc
// Host half: no-agentic run host.scenario.jsonc --steam-mp --realtime
{
  "mission": "group_airborne",   // the client takes the next playerControlled slot
  "plugins": ["../../src/MyMod/bin/Release/netstandard2.1/"],
  "timeout": 600,
  "steps": [
    { "require": { "path": "net.connections", "eq": 2 }, "within": 300, "label": "the second PC's client authenticated" },
    { "fly": { "mode": "hold", "alt_msl_m": 3000, "hdg_deg": 0, "throttle": 0.8 } },
    { "check": { "path": "net.error_kicks", "eq": 0 }, "for": 120, "label": "the host kicked nobody" }
  ]
}
```

## A scripted client on the second machine

To run checks on the second PC as a client of the host, run a client scenario with `--join`:

```
no-agentic lint client.scenario.jsonc --join '@host.txt'
no-agentic run client.scenario.jsonc --join '@host.txt'
```

The game boots to its menu and waits there, since a content addon such as Blueprinter registers its units after the menu loads and a client that connects first can't place them. It waits until the game lists every `content:` key, the header's `"aircraft"` and the type of every aircraft, vehicle and ship placed by the mission file the scenario names (a `builtin:` mission has no file, so it adds no types). That wait ends after 60 s even with keys missing. The client also needs the aircraft catalog count to have stayed unchanged for 3 s, which it tracks during the key wait. Then it joins the target as the game's `-autoConnect` would and runs the scenario's steps as that client.

- **Targets.** A 17-digit SteamID64 joins over Steam; `<address>:<port>` joins over UDP (an IPv6 address in brackets, such as `[::1]:7777`); `@<file>` waits for an address file ([The address file handoff](#the-address-file-handoff)).
- **It connects only to the host it names, and hosts nothing.** It is never ready without a connection to a host, and it quits if the host drops or refuses it. The ready gate waits the scenario's whole `timeout`.
- **Name the host's mission.** A client's mission comes from the host. Its scenario names the same mission as the host's scenario so the ready gate can match it and the client waits for the unit types it places, under the name a framework host installs it as or its bare name, which a host that is no framework run (a person's own game, a dedicated server) plays it under. The runner still loads and lints the mission the client's scenario names, so a mission file it names has to be on the client's PC too, where the client's scenario finds it; a template ships with the tool, and a `builtin:<name>` mission needs no file. A built-in mission on the host is named `builtin:<name>`, as in the host's scenario, and matched by name: the client is not told which of the game's mission groups the host loaded it from. A mission file the game saved, `<name>.json`, such as one copied from a dedicated server's `MissionDirectory`, takes its name without the `.json`, which is the name the host plays it under.
- **1x, and no `time`, `restart` or `spawn`.** It plays at the host's time, whatever the scenario's `speed` or `--speed` say. Lint `--join` and the runner refuse `time`, `restart` and `spawn` steps before launch, as for a group client (`spawn` runs on the host only). Lint the client half with `--join`; `lint --steam-mp` still allows `time` and `spawn`.
- **One join per host run.** A mission's `playerControlled` slot goes to the first player who takes it, so a client that leaves and rejoins the same host run finds no aircraft. A client scenario with `"observe": true` may name a mission that has such slots, which lint refuses for an observer that starts the mission itself: it is on the faction screen only when the players before it hold every slot, and `hangar open` is refused when it was given an aircraft.
- **The client posts the chat notice too.** A joined client says in all-chat that an AI agent drives it, as a `--steam-mp` host does ([Host a Steam game for a second PC](#host-a-steam-game-for-a-second-pc)), so it goes to the host and every other player.
- **No peers, no `--steam-mp`.** `--join` refuses both.
- **From a remote shell, through a scheduled task.** An ssh shell runs in Windows session 0, which has no desktop for the game's window, so `run` and `launch` refuse there. Start the client from a scheduled task that runs in the signed-in user's session ([REFERENCE.md, "How the game is started"](REFERENCE.md#how-the-game-is-started) has the commands), or from a terminal on that PC's desktop. The same holds for a `--steam-mp` host.
- **What is recorded.** `run.json`'s `join` and its saved launch arguments, which `status` prints, hold only `file` or the socket, never the address, the file's path or a password. The game's own `player.log` and `LogOutput.log` in the run folder list its command line, with the target, and the address of the host it connected to.

```jsonc
// Client half: no-agentic run client.scenario.jsonc --join '@host.txt'
{
  "mission": "group_airborne",   // the host's mission, so the ready gate can match it
  "plugins": ["../../src/MyMod/bin/Release/netstandard2.1/"],
  "timeout": 600,
  "steps": [
    { "require": { "path": "own.alive", "eq": true }, "label": "the client flies the host's next slot" },
    { "check": { "path": "net.rtt_ms", "lt": 300 }, "for": 60, "label": "the round trip to the host stays under 300 ms" },
    { "check": { "not": { "log": "Exception" } }, "label": "the client logged no exception" }
  ]
}
```

### The address file handoff

Use `--join @<file>` to hand a client its host once the client is ready for it. In PowerShell put it in quotes (`--join '@host.txt'`): a bare `@host` is PowerShell's own syntax, and the command never reaches the tool. The sequence:

1. **The runner clears the files.** A relative path is made full from the runner's current directory before the game sees it. Before launch the runner deletes `<file>` and `<file>.menu`, so nothing from an earlier run counts. It refuses a folder that does not exist, and an existing file that is not a small regular file holding nothing or a target (at most 1024 bytes), before deleting anything.
2. **The game writes the marker.** Once its menu is ready, its wait for units has ended and the catalog has settled, the game writes a fresh `<file>.menu`. A wait that reaches 60 s ends with the units still missing, and `LogOutput.log` names them.
3. **You write the target.** After the marker appears, write the target whole, in one write. The body is the target, then optionally a space and the host's password. UTF-8, and UTF-16 with its byte order mark, both read.
4. **The game joins.** It polls `<file>` once a second and joins only when the same bytes parse as a target on two reads in a row. An empty, partial or unparsable file keeps it waiting to the scenario's timeout.
5. **The runner cleans up.** It deletes `<file>.menu` when the run ends; the address file is the host side's to manage.

A password goes only in the file's body. `--join` refuses one on the command line, which would land in `run.json`, `status` and the game's own logs, and the body is never logged or recorded. A password may not start with `-`, which the game's parser drops.

## How the game handles multiplayer

These are facts about the game itself, true for any mod, with or without this tool.

### Processes and accounts

- **Several game processes on one PC are allowed.** The build's player settings in `NuclearOption_Data/globalgamemanagers` have `forceSingleInstance` false and `runInBackground` true. The game has no mutex, and its only Steam restart call (`CheckRestart`, SteamManager.cs:163-178) has no callers.
- **One Steam account can seat any number of processes over UDP.** On game build 24724372, three retail processes on one account each logged `[SteamManager] ClientInit Success` and no `SteamAPI_Init() failed`, and the host logged `Accepting connection(IP: 127.0.0.1 ...), reason:UDP auth success` for each client. A failed `SteamAPI.Init` doesn't quit a client; it stalls after `State=Loaded` (SteamManager.cs:180-192, MainMenu.cs:197-226).
- **The stock command line already hosts and joins over UDP.** `-autoHost -mission <m> -state Multiplayer -socket UDP -port P` hosts, and `-autoConnect 127.0.0.1 [password] -port P` joins (CommandLineArgParser.cs:175-199, 239-280). Each process needs its own `-logFile`. Without `-state SinglePlayer -socket Offline`, `-autoHost` hosts a UDP Multiplayer game (CommandLineArgParser.cs:193).
- **Every `-autoConnect` client quits on any disconnect** (CommandLineArgParser.cs:273-279).
- **Some state is per Windows user, whatever the install.** That covers the PlayerPrefs key (controller maps and every setting) and `%USERPROFILE%/AppData/LocalLow/Shockfront/NuclearOption` (Missions, ban and block lists, the default `Player.log`). A second copy of the game shares both, since Unity keys them by company and product name.
- **A server binds every interface by default.** The stock UDP bind is `::0` (Mirage.Sockets.Udp.dll `UdpSocketFactory.GetBindEndPoint`), so a LAN client can reach a UDP host if the PC's firewall allows it.

### Accounts and authentication

- **UDP auth checks only a password.** The server branches on transport (NetworkAuthenticatorNuclearOption.cs:720-724). `UDPAuthenticate` runs the optional password check and admits the player with SteamID 0 (:960-971). Steam tickets, duplicate-SteamID handling, kick, ban, timeout and family-share checks all live on the Steam path only (:749-835, :973-996).
- **The host's own player is authenticated too.** `UDPAuthenticate` checks the host's local connection with the same password, so a host with a password needs it as its own client password as well (`Authenticator.SetClientPassword`). Without it the host never spawns and floods its log with NullReferenceExceptions.
- **`-autoHost` has no password flag.** A plugin sets `HostOptions.Password` (HostOptions.cs:17), for example with a prefix on `NetworkManagerNuclearOption.StartHostAsync`. The client's password is the token after the address in `-autoConnect`. It must not start with `-`, because the parser drops such tokens (CommandParser.cs:64-80), and it lands in that client's `Player.log` (CommandParser.cs:145-149).
- **Steam auth allows one seat per account.** A second connection with the same SteamID disconnects the first (:987-989), and two joining at once collide on a `Dictionary.Add` (:878). The server refuses family-shared accounts on one license with "This Steam game license is already in use on this server" (:803-810).
- **Over UDP, every remote player is "Player" with SteamID 0.** Only `PlayerIndex` tells them apart (BasePlayer.cs:57-68, Player.cs:467-514). The host's own player keeps its real SteamID on every peer (BasePlayer.cs:64-67). So a mod keyed by SteamID can be tested over loopback only through the host's player; kick, ban, and rejoin restoring faction and rank (Steam path only, NetworkAuthenticatorNuclearOption.cs:811-813) need separate Steam accounts, each with its own license, on separate machines.

### Mods and versions

- **The handshake checks no mods and no version.** A build-hash mismatch only flashes a warning, and auth continues (NetworkAuthenticatorNuclearOption.cs:707-714). `Application.version` filters only the Steam lobby browser and `-joinLobby` (SteamLobby.cs:129-132, 733-738), and `-autoConnect` skips both. Modded and vanilla peers therefore connect. So do two game versions over `-autoConnect`, while the lobbies keep 0.35.3 and 0.35.4 apart. Keep both ends on one build: 0.35.4 changed the ammo sync message, so a client on the other side of that update would read wrong ammo counts or throw (read in the code, not run).
- **An unknown message costs the sender error points.** 60 for an unknown message id, 20 for a known one with no handler (Mirage `MessageHandler.InvokeHandler`). The server's error-rate limit is 200 points, refilled 50 a second, read at runtime from the host's config, and it is on by default (NetworkManagerNuclearOption.cs:121). So four unknown messages inside a second get a client kicked. Mirage logs an unknown message id only at Log level, so the kick (`net.error_kicks` on the host) is the dependable signal.
- **A client never kicks the host.** The client's player for the host has no error-rate bucket: Mirage `NetworkClient.Connect` passes none, and `NetworkPlayer.SetError` returns without one.
- **The error-rate kick's immune list holds only SteamIDs.** UDP peers have SteamID 0, so none can be made immune (NetworkManagerNuclearOption.cs:121).

### Missions and slots

- **Clients need no local copy of the mission.** The server sends the mission to each player as it authenticates (NetworkMission.cs:470-480), in parts when it passes 64,000 bytes (:636-648).
- **Each joining player takes a mission aircraft.** The spawner queues aircraft marked `playerControlled` at mission load (Spawner.cs:173-176). Each Normal player that spawns while the mission runs takes the next one, highest `playerControlledPriority` first (NetworkManagerNuclearOption.cs:373-384, 185-200; Spawner.cs:39-53). A test mission with N airborne slots puts N players straight into the air, with no airbase spawn and no takeoff.
- **The slot sets the player's faction.** The slot's aircraft calls `Player.SetFaction` with its HQ in `OnStartServer` (Aircraft.cs:1132-1139).
- **Each player's jet is simulated by that player's process.** `Aircraft.CheckIfLocalSim` (Aircraft.cs:1330-1334) makes it `remoteSim` everywhere else, the host included. A client's missile launch goes to the host through `CmdLaunchMissile` (MountedMissile.cs:105-112), and only the server spawns missiles (`Spawner.SpawnMissile`).

### Connection cap and server load

- **The connection cap is 16 by default.** `-autoHost` passes `MaxConnections = null`, which becomes 16 (CommandLineArgParser.cs:193-197, NetworkManagerNuclearOption.cs:759). The host's own player doesn't count. A plugin can raise `Server.PeerConfig.MaxConnections` at runtime, as the dedicated server does on config reload (DedicatedServerManager.cs:590); a dedicated server takes `MaxPlayers` from its config (DedicatedServerManager.cs:125, 253-258). At the cap Mirage's `Peer` rejects with `ServerFull`.
- **A process waiting in `ServerWaiting` runs at 5 fps** and costs almost nothing (GameManager.cs:240-242).
- **`-recordcpu <file>` logs main-thread frame time** for every frame (CommandLineArgParser.cs:141-150, FrameTimeLogger.cs), a server-side metric with no plugin code.

### The dedicated server

- **The retail exe contains the whole dedicated server.** A headless process started without `-autoHost` turns itself into one (DedicatedServerManager.cs:87-94). It then inits a Steam game server and logs on anonymously, with no timeout, and loads no mission until the first client authenticates, unless 0.35's `IdleBypass` is on (DedicatedServerManager.cs:104-117, 244-333, 467-520; SteamManager.cs:124-136).
- **With no config file it advertises publicly.** The default config it writes has `Hidden=false` (DedicatedServerConfig.cs:118-136). A private server needs `-DedicatedServer <absolute path to config.json>` with `Hidden: true` and a `Password` in the config (DedicatedServerConfig.cs:12-136). It does not need `-socket UDP`. `Hidden` keeps it off the public list, the password keeps out anyone who learns its SteamID, and the default transport binds no game port.
- **The official dedicated server tool is Steam app 3930080**, separate from the game (app 2168680). `steamcmd +force_install_dir <dir> +login anonymous +app_update 3930080 validate +quit` installs it, and the anonymous login works. Build 26327503 (game 0.34.6) is about 969 MB. It ships `NuclearOptionServer.x86_64`, `RunServer.sh` and `linux64/steamclient.so`, with no sample config. On Linux it needs the 32-bit packages `lib32gcc-s1` and `libc6-i386`.
- **Start it from its install folder.** Run `LD_LIBRARY_PATH=linux64 ./NuclearOptionServer.x86_64 -logFile ./logs/server.log -limitframerate 60 -DedicatedServer <absolute path>/config.json`, with no `-socket` flag.
- **Its config keys.** The config holds `MissionDirectory` (an absolute path), `ModdedServer`, `Hidden`, `ServerName`, `Port`, `QueryPort`, `Password`, `MaxPlayers`, `BanListPaths`, `DisableErrorKick`, `ErrorKickImmuneListPaths`, `NoPlayerStopTime`, `PostMissionDelay`, `RotationType`, `MissionRotation` and `VoteKick`, and since 0.35 `StaffListPaths`, `IdleBypass` and the Tacview recording keys. `Port` and `QueryPort` are override objects, such as `{"IsOverride": true, "Value": 7777}` and `{"IsOverride": true, "Value": 7778}`. A `MissionRotation` entry looks like `{"Key": {"Group": "User", "Name": "<mission folder>"}, "MaxTime": 7200}`, and the groups are `User`, `BuiltIn`, `Workshop`, `Tutorial` and `Default`. A `User` mission sits at `<MissionDirectory>/<Name>/<Name>.json`.
- **The official tool logs on to Steam.** On build 26327503, `NuclearOptionServer.x86_64` under app 3930080 logged `[SteamManager] ServerInit Success`, `[DedicatedServerManager] SteamGameServer.LogOnAnonymous`, `Set Advertise Server: False` and `Steam Game Server logged on successfully.`, then a `Server ID: <SteamID64>` line about 3 s after launch. This was the tool's own executable, not the retail `NuclearOption.exe` under app 2168680 (see [Unknowns](#unknowns)).
- **It serves through Steam's relay, not plain UDP.** The dedicated server's default transport is `SteamGameServer` (DedicatedServerManager.cs:257, reported, not re-read), a Steam peer-to-peer listen socket addressed by the server's SteamID. Players keep their Steam names and SteamID64s (`AuthData.FromSteam`, reported, not re-read). Only `-socket UDP` switches it to UDP on `Port`, where `AuthData.FromUdp` gives every player SteamID 0 (reported, not re-read). On the default transport nothing binds 7777. The process holds UDP on `QueryPort`, one ephemeral Steam UDP socket and one loopback TCP socket. A Steam test identity that was not a game client connected to it through a Valve relay, with no inbound port open.
- **Its SteamID changes on every start.** Read the new `Server ID:` line from its log after each start.
- **Join a hidden server with `-autoConnect <Server ID> <password>`.** A numeric target selects the Steam transport, and the value after it is the password. This path skips the server list and the version check (CommandLineArgParser.cs `parseAutoConnect`, reported, not re-read). The server browser, `-joinLobby` and Discord's join look the server up in the public list, so they should fail for a hidden server (read from code, not run).
- **A game client joins a private dedicated server.** A client started by hand with `-autoConnect <Server ID> <password>` joined the official tool's server on its default transport, hidden and with a password. It authenticated with its own Steam identity: a Steam auth ticket, `JoinAs Normal` and a password challenge. It loaded the user mission the server served, spawned and flew, with a BepInEx client mod loaded, and the server kicked nobody.
- **`run --join` makes the same connect call.** An address file whose body is `<Server ID> <password>` connects over Steam to that SteamID with that password (RemoteJoin.cs). The server plays a `User` mission under its folder name, so the client's scenario names the server's `<Name>.json`, copied beside the scenario, and the ready gate matches the mission by `<Name>` ([A scripted client on the second machine](#a-scripted-client-on-the-second-machine)). The unit tests alone cover this match until a `run --join` client reaches its verdict against a dedicated server in game.

### Headless processes

- **`-autoConnect` alone breaks a headless client.** It never sets `CommandLineArgParser.IsAutoStart`, so the client turns itself into a Steam game server, binds 7777 and 7778, advertises, and races its own `StartClient` (DedicatedServerManager.cs:87-117; CommandLineArgParser.cs:175-177).
- **A headless client also needs a main camera.** `SendTransformBatcher.VisualUpdate` reads `Camera.main` every client frame, and the empty waiting scene has none (SendTransformBatcher.cs:295-314).
- The framework's `"headless": true` applies both fixes (`HeadlessClient.cs`: it sets `IsAutoStart = true` and adds a camera that renders nothing), adapted from [notestpilot](https://github.com/clankagent/notestpilot) (MIT).
- **A headless process plays differently in two ways.** It disables `Radar`, so jamming never decays there (Radar.cs:68-71), and it moves remote transforms only through `rb.Move` (SendTransformBatcher.cs:138-145). Their effect on gameplay is inferred.

### Lag sockets

- **`-socket LagUdp` works on a host, a client, or both.** It delays and drops inbound packets only; sends pass straight through (Assembly-CSharp-firstpass.dll `LagSocket`: send passthrough, receive queue, drop rule).
- **Shipped values.** About 100 ms one way, +/-9 ms on a 12.6 s sine, +/-2 ms jitter, a 0 to 2 ms sawtooth, and 0 to 1% loss for half of each 12.6 s cycle (the `LagSocketFactory` prefab's values in `resources.assets`). No flag changes them; a plugin sets `LagSocketFactory.settings`, which the live socket reads.
- **`LagSteam` doesn't work.** It throws in both roles: an `InvalidCastException` hosting, a `NotSupportedException` on client receive (read from code, not run).

### Sockets you will see

- **A patched loopback host shows extra UDP sockets that are not the game port.** Besides its game port on `::ffff:127.0.0.1`, the process holds `0.0.0.0` UDP sockets on ephemeral ports, a new one every few seconds. A single-player run holds the same, so they are Steam's own.

### Errors the game logs by itself

- **Expect game noise in multiplayer logs.** ThreatList and RadarWarning errors on an occupied reconnect, and ShipPropulsion errors when a ship unloads on rotation, come from the game, not from a mod (this list is from notestpilot's failure policy).

## What each peer costs

On game build 24724372, on one high-end desktop:

| Process | CPU | Memory | Conditions |
| --- | --- | --- | --- |
| Rendered host at 1280x720 | 3.6 cores (36 CPU-seconds every 10 s) | About 2.1 GB working set, 4.0 GB commit, 2.2 GB VRAM | Uncapped and minimized, one client in the mission |
| Rendered client at 1280x720 | 3.5 cores | About 1.5 GB working set, 4.1 GB commit | Uncapped and minimized |
| Rendered host at 60 fps | 0.9 cores | 6.1 GB commit | 8 headless clients, 60 s under the game's AI |
| Headless framework client | About 0.3 of a core | 1.1 GB commit | The same run |

A rendered peer at a frame cap should take 1 to 2 cores (inferred), which is why a group runs at `-limitframerate 60`. Three to six rendered peers at once fit on such a desktop (inferred).

Things that shift these numbers:
- **Thread count.** Every process starts 8 Unity job workers (GameManager.cs:280-288) and 32 PhysX workers (`Player.log`: "Initialized MultithreadedTaskDispatcher with 32 workers"), so twenty processes start about 800 worker threads.
- **Frame cap.** Saved prefs leave the frame rate uncapped (`FpsLimit -1`, `Vsync 0`), so every rendered peer needs `-limitframerate`.
- **Core placement.** For a load test, give the server the performance cores and the clients the efficiency cores with `Process.ProcessorAffinity`, or the clients' cost shows up as server slowness (inferred).

The 60 fps host and headless client rows come from one private loopback group: a rendered host and eight headless clients in a copy of `group_airborne` with more player slots, every aircraft flown by the game's AI for 60 s while each process's CPU and memory were sampled. To load a server the same way, start from `examples/group/headless_client.scenario.jsonc`.

For comparison, notestpilot measured headless clients of the Linux dedicated-server build, not retail Windows, on a 4 vCPU VM: 0.55 to 1.0 core and 1.1 to 1.24 GB each at 60 fps, and a server at 0.6 to 1.2 cores with 2 to 4 clients.

## Unknowns

- **Unknown: whether `LagSocket` corrupts its queue under load.** It reads its message list without a lock (Poll and Receive on the main thread, append on its own thread). A long `LagUdp` run could flake at random; keep lag runs short, or watch the error log on a long one.
- **Unknown: whether a retail `NuclearOption.exe -DedicatedServer` process passes `GameServer.Init` and anonymous logon** under the game's app id 2168680, and which sockets its Steam game server opens. The official tool under app 3930080 passes both ([The dedicated server](#the-dedicated-server)).
- **Unknown: whether a `run --join` client reaches its verdict against a dedicated server.** A hand `-autoConnect` client has joined one and flown ([The dedicated server](#the-dedicated-server)). The `run --join` client's match on the served mission is covered by the unit tests alone.
- **Unknown: whether `-recordcpu` writes real frame times on a headless process**, where frame timing stats may be off.
- **Unknown: how a host's CPU grows with the number of clients** beyond the measurements above.
