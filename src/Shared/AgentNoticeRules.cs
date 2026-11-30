using System.Collections.Generic;

namespace NoAgenticFramework.Shared;

/// <summary>
/// What the framework's player says in the multiplayer chat, and when: in every multiplayer session, the private loopback
/// group included, so that anyone in a match it should not be in can see what is happening and vote the player out. It is a
/// notice, not a lock: the source is open, and nothing stops a build without it.
/// </summary>
public static class AgentNoticeRules
{
    /// <summary>The game refuses a longer chat message (ChatManager.CmdSendChatMessage, MaxLength 128), and the notice is one message.</summary>
    public const int MaxChatLength = 128;

    /// <summary>The notice, one chat message sent to every player.</summary>
    public const string Text = "This player is driven by an AI agent testing a mod. If this is a real match, it should not be here: please vote to kick it.";

    /// <summary>
    /// Seconds between repeats in one session, and the least between two notices, on the game's clock as its chat limiter
    /// counts them (Time.timeSinceLevelLoad, which follows the time scale), not wall seconds. The limiter allows 5 messages
    /// per 30 s a player, on the client and again on the server, and a notice is one message, so 15 s keeps repeats under it.
    /// </summary>
    public const double RepeatS = 300, JoinDelayS = 15;

    /// <summary>
    /// Wall seconds after a joining player is first seen before the notice goes out, so the joiner's chat is up to show it.
    /// Wall time, since the joiner's client loads at its own pace whatever the host's time scale.
    /// </summary>
    public const double JoinerSeenS = 5;

    /// <summary>
    /// Whether a player first seen at <paramref name="firstSeenS"/> has been in the session <see cref="JoinerSeenS"/> by
    /// <paramref name="nowS"/>, both in wall seconds. Only such a player counts as reached by a notice sent then; a younger
    /// one stays due.
    /// </summary>
    public static bool Settled(double nowS, double firstSeenS) => nowS - firstSeenS >= JoinerSeenS;

    /// <summary>
    /// Whether the notice is due at <paramref name="nowS"/> (game seconds, as <paramref name="lastSentS"/>): never sent in
    /// this session, or <see cref="RepeatS"/> has passed, or <paramref name="joinerSettled"/> (a player the last notice did
    /// not reach is <see cref="Settled"/>) and <see cref="JoinDelayS"/> has passed since the last notice.
    /// </summary>
    public static bool Due(double nowS, double? lastSentS, bool joinerSettled) =>
        lastSentS is not { } last || nowS - last >= RepeatS
        || joinerSettled && nowS - last >= JoinDelayS;
}
