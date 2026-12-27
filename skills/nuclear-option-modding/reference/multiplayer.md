# Multiplayer and networking

Covers how the game networks, rules for a mod that sends data or changes networked state, player
identity, remote data, and testing with two peers. Read it before you build anything that runs in
multiplayer, sends data, or changes state other players see.

## How the game networks (0.34.2)

- Mirage runs one role per process: host, dedicated server, or client. Offline single player is
  still an in-process server plus a local client.
- The Steam transport seats one player per Steam account; a second connection with the same account
  displaces the first. UDP checks only an optional password, so one account can seat several local
  clients, but UDP skips Steam identity, bans, family sharing, and faction or rank restoration.
- The handshake doesn't compare mod sets; a build-hash mismatch only warns. `Application.version`
  filters only the lobby browser and `-joinLobby`, and `-autoConnect` skips both. Modded and vanilla
  peers therefore connect. 0.35.4 reports `0.35.4` and 0.35.3 reported `0.35`, so neither can join
  the other's lobbies.
- Blueprinter mods, and any mod that adds units, weapons or aircraft, require every player in the
  game to have them installed. A player joining without one isn't a supported case: don't test it,
  fix it, add a version check for it or report it as a bug.
- An unknown custom Mirage message costs its sender error points: 60 for an unknown id, 20 for a
  known id with no handler, against a 200-point bucket refilled at 50 a second. The server kicks on
  overflow by default. A client can't kick the host this way, so check the vanilla client's log when
  a modded host sends messages.
- Joining a game doesn't join its Steam lobby (`SteamLobby.TryJoinLobby` calls `StartClient` without
  `SteamMatchmaking.JoinLobby`). Lobby membership is not a player roster; use
  `UnitRegistry.playerLookup`.
- A dedicated server's Steam identity is an `AnonymousGameServer` account, unlike a player host.
  Eligibility checks written for player hosts reject it.
- The stock UDP listener binds every interface, not loopback. A password-protected listen host must
  also set its own local client's password, or the host never spawns.
- `-autoHost` accepts 16 remote connections by default (`Server.PeerConfig.MaxConnections`). The
  server sends the mission to clients during authentication, so clients need no local copy.
- Each player's process simulates its own aircraft; the host simulates AI aircraft. A client missile
  launch asks the server to spawn it.
- `-batchmode -nographics -autoConnect` alone turns into a public dedicated server, because
  `-autoConnect` never sets `CommandLineArgParser.IsAutoStart`. A headless client needs
  `IsAutoStart = true` and a non-rendering `MainCamera` (read every frame by
  `SendTransformBatcher.VisualUpdate`). Headless processes disable Radar, so jamming behaves
  differently.

## Rules for a mod that sends data

- Don't send custom Mirage messages to stock servers. A separate Steam channel
  (`SteamNetworkingMessages`) between modded clients avoids the error-point kick.
- A separate channel doesn't isolate you from the game's transport callbacks. Mirage's Steam
  transport handled the mod's connection callbacks without checking which socket owned them, tried
  to accept the mod's connection, got `InvalidParam`, and closed it: zero handshakes completed.
  Filter the transport's callbacks by connection ownership, and verify coexistence in the real game.
- Log every stage before the first playtest: eligibility, handshake attempts and results, send
  results, snapshots sent and applied, exclusions with the excluded type, rejections with their
  reason, and session resets. A first failed session with only gameplay logging could not be
  diagnosed; the next run with these logs found the cause in one pass. Use anonymous peer labels and
  bounded output, keep contents and coordinates out, and put the switch in the settings UI.
- Default those diagnostics on for private playtest builds and off for wider releases. A changed
  default doesn't reach testers whose config already saved the old value.
- List every content type the feature must carry before building it. A sharing build that excluded
  every unit-anchored drawing dropped bearing arrows the user called essential.
- Resolve shared references from the receiver's own knowledge: a shared measurement uses the
  receiver's tracks and hides when an endpoint is unknown. Enforce privacy in the sent payload, not
  only in the receiver's rendering.
- Separate valid traffic over a capacity budget from malformed or unauthorized traffic; otherwise
  one heavy sender gets other legitimate peers rejected.
- Exercise reconnects, asynchronous send failures, exhausted retries, team changes, enable and
  disable, and channel edits explicitly. Revoke a player's old-team eligibility across live data and
  undo history.

## Networked state a mod changes

- Before coding any networked or tuning-locked state (moving parts, damage and tears, a tuning lock,
  transform sync), write its transition table: spawn, late join, ownership change, server rejection,
  single player to multiplayer and back, and local, remote and detached bodies. Test each row in a
  two-peer run tied to the plugin and bundle hashes.
- Give late joiners a path to the current state, not only the events: a torn part sends its torn
  state and collision state to a joiner.
- Commit a local change only after the server accepts it. A part tear commits in authority order:
  the client waits for the server.
- Rerun the multiplayer evidence after any change to the part tree, the damage model or the
  protocol.
- A breakup sends many part breaks at once: budget for Mirage's per-player message rate limit, a
  separate bucket from the error points above (60 tokens, refilled at 10 a second). Damageable
  registration ids are append-only for the session (reviewed, not tested).

## Player identity

- SteamID64 is identity. Steam persona names are mutable, reusable, and not unique; never
  authenticate by name.
- `Player.TryGetNameFromSteam` resolves names for most display surfaces, but scoreboard, chat, HUD,
  map, kill feed, and system messages each need their own check. Lobby titles are separate Steam
  lobby metadata. Already rendered chat and kill-feed lines don't change.
- Changing a name source means invalidating `UnitRegistry.cachedPlayerNames` and each `Player` cache
  on the main thread, then re-running resolution. `RebuildAllPlayerNameCaches` only reformats cached
  names.
- A player-host's process contains the server: a client-side name patch reached the host's ban list
  and third-party recordings.

## Remote data and the Mono runtime

- Treat downloaded data as validated, in-memory data, never code. Require HTTPS, reject redirects,
  bound time and body size, and keep endpoints, response bodies, and credentials out of logs.
- Send credentials in a header, never the URL. A settings UI mask doesn't encrypt the BepInEx
  config. When the URL or credential changes, stop credential-bearing fetches until the player
  re-enables them; a debounce alone sent a token to a half-typed hostname.
- Publish completed fetches on the main thread, drop cancelled or stale completions, and never
  overwrite unsaved edits. Keep each source's config, cache, status, and cancellation independent; a
  failed refresh keeps that source's last good data, while disabling it clears it.
- Don't trust .NET 8 tests for networking or TLS. The game's Mono casts
  `HttpClientHandler.ServerCertificateCustomValidationCallback`'s sender to `string`, and with no
  callback falls back to the process-wide `ServicePointManager` callback another mod can set. Use a
  request-local `HttpWebRequest` callback in its own connection group, and test that trusted
  certificates pass as well as untrusted ones fail.
- Unity's Mono stores `MaxResponseHeadersLength` without enforcing it. Request
  `Accept-Encoding: identity` when you can't decompress, and check headers on the wire.

## Testing multiplayer

- Use two PCs on two Steam accounts; the Steam transport seats one player per account. Put both on
  the same Steam build, and compare the installed DLL's SHA-256 on both before attributing a result.
  `-autoConnect` joins across builds with only a warning, and 0.35.4 changed the ammo sync message,
  so a 0.35.3 client on a 0.35.4 host, or the reverse, would read wrong ammo counts or throw (code
  reading).
- Host from the menu with a Private two-player lobby and a password, or join from the command line
  with `-autoConnect <host SteamID64>`. The autoConnect client quits on disconnect, so use the lobby
  when both games must stay open.
- A joining player picks a side and airbase, and FLY stays greyed out until they buy an aircraft.
  Require proof of a spawned client aircraft, not only a join.
- Preserve `LogOutput.log` and `Player.log` from both machines with source paths and SHA-256. Each
  log's clock starts at its own launch (one pair was offset about 54 s), so line them up by event
  sequence and counts.
- Test a vanilla peer in both directions (modded client to vanilla host, modded host to vanilla
  client) before calling a mod client-side; until then ship a prerelease. Inspect both peers'
  displays and logs, and the host's persisted outputs.
- With NO-Agentic-Framework, `--steam-mp` hosts a scenario as a Steam game, and
  `run <client>.scenario.jsonc --join <target>` on the second PC joins it and runs its own checks
  ([docs/MULTIPLAYER.md](https://github.com/baanish/NO-Agentic-Framework/blob/main/docs/MULTIPLAYER.md),
  "A scripted client on the second machine"; the game is unlisted but not password-protected: any
  Steam account with the game that knows the host's SteamID64 can join while it runs, and the second
  PC must use a different Steam account, since a second login on the same account disconnects the
  player); a private loopback group tests two peers on one PC
  ([AGENTS.md](https://github.com/baanish/NO-Agentic-Framework/blob/main/AGENTS.md)). A loopback
  pass doesn't prove two PCs.
- A Windows SSH session has no desktop, so a game started from it shows no window. Start it in the
  signed-in user's desktop through a scheduled task with `/IT` that runs a small launcher script
  (quoting the game's path inline in the task broke it), then capture the game window to confirm it
  is up before driving it remotely.
- On remote peers, test that each aircraft's part and id sets match the simulating peer's, rather
  than expecting local unmerged parts: replicas run merged physics.
- Offline protocol tests, clean builds, matching DLLs, and patch-load checks each prove something
  different from delivery. A build that passed about 250 offline tests and two independent code
  reviews delivered zero snapshots in a paired session.
- Compare with diagnostics on, diagnostics off, and the mod absent before blaming the mod for
  multiplayer slowdown. Exception-free logs don't measure FPS.

## Policy

- Classify a mod by its code, not its README or catalog tags. A mod appending to
  `Application.version` splits lobbies, so every peer needs it; a mod that looks local can still
  send an RPC.
- Don't promise safety on public servers. There is no client anti-cheat and no developer ruling;
  technical compatibility, catalog listing, and server permission are separate. Tell players to
  check their server's rules.
