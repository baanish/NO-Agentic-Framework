using System;
using System.Collections.Generic;
using System.Linq;
using NoAgenticFramework.Shared;
using NuclearOption.Chat;
using NuclearOption.Networking;
using UnityEngine;
using Rules = NoAgenticFramework.Shared.AgentNoticeRules;

namespace NoAgenticFramework;

/// <summary>
/// Says in the multiplayer chat that an agent drives this player (<see cref="AgentNoticeRules"/>), through the game's own
/// chat, to every player: when a multiplayer session starts, after another player joins, and every few minutes. It waits
/// for the chat's own rate limit (ChatManager.CanSend), and the rule paces repeats under that limit on the clock the
/// limiter counts. A log line records each notice once this client's chat has accepted it, which a scenario's log step can
/// read; the server applies its own limit after that, so the line is not proof every player saw it.
/// </summary>
sealed class AgentNotice
{
    bool pending;
    readonly Dictionary<uint, double> firstSeenS = new();
    readonly HashSet<uint> listed = new(), reached = new();
    double? lastSentS;
    double nextLineS;
    bool failed;

    public void Tick()
    {
        var chat = NetworkSceneSingleton<ChatManager>.i;
        if (GameManager.gameState != GameState.Multiplayer || !MissionManager.IsRunning || chat == null || !(chat.IsClient || chat.IsServer)
            || !GameManager.GetLocalPlayer<Player>(out _) || lastSentS > Time.timeSinceLevelLoad)
        {
            // A new session says it again, and a new level restarts the clock the notice is paced on.
            pending = false;
            firstSeenS.Clear();
            reached.Clear();
            lastSentS = null;
            nextLineS = 0;
            failed = false;
            return;
        }

        // The chat limiter counts Time.timeSinceLevelLoad (ChatManager.CheckRateLimit), which follows the time scale.
        double now = Time.timeSinceLevelLoad;
        // A joiner's chat comes up on wall time, whatever the host's time scale.
        double nowWall = Time.realtimeSinceStartupAsDouble;
        // The players already here when the session starts are in it, so the first notice reaches them.
        bool start = firstSeenS.Count == 0;
        bool joinerSettled = false;
        listed.Clear();
        foreach (var player in UnitRegistry.playerLookup.Keys)
        {
            listed.Add(player.PlayerId);
            firstSeenS.TryAdd(player.PlayerId, start ? nowWall - Rules.JoinerSeenS : nowWall);
            joinerSettled |= !reached.Contains(player.PlayerId) && Rules.Settled(nowWall, firstSeenS[player.PlayerId]);
        }

        // A player who leaves and comes back is a joiner again.
        foreach (uint id in firstSeenS.Keys.Where(id => !listed.Contains(id)).ToList())
        {
            firstSeenS.Remove(id);
        }

        reached.RemoveWhere(id => !listed.Contains(id));

        if (!pending && now >= nextLineS && Rules.Due(now, lastSentS, joinerSettled))
        {
            pending = true;
        }

        if (!pending || now < nextLineS)
        {
            return;
        }

        try
        {
            // The chat throws on a message it would refuse, so it is asked first; a full rate limit only waits.
            if (ChatManager.CanSend(Rules.Text, checkAsServer: false, realSend: false))
            {
                ChatManager.SendChatMessage(Rules.Text, allChat: true);
                pending = false;
                lastSentS = now;
                // Who it reached is read when the chat accepts it; a player seen too recently for its chat to be up stays due.
                reached.Clear();
                foreach (var (id, seenS) in firstSeenS)
                {
                    if (Rules.Settled(nowWall, seenS))
                    {
                        reached.Add(id);
                    }
                }
                Plugin.Log.LogInfo($"Agent notice: sent to the chat, for {reached.Count} player{(reached.Count == 1 ? "" : "s")} in the session.");
            }
            else
            {
                nextLineS = now + 2;
            }
        }
        catch (Exception e)
        {
            // Unrecorded, so the notice stays due and goes out again in full once the gap has passed.
            pending = false;
            nextLineS = now + Rules.JoinDelayS;
            if (!failed)
            {
                failed = true;
                Plugin.Log.LogWarning($"Agent notice: the chat refused it: {e.Message}");
            }
        }
    }
}
