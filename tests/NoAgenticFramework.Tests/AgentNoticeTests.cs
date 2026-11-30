using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;
using Rules = NoAgenticFramework.Shared.AgentNoticeRules;

namespace NoAgenticFramework.Tests;

/// <summary>What the framework's player says in the multiplayer chat, and when.</summary>
internal static class AgentNoticeTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("the multiplayer chat notice says an agent drives the player and asks for a vote kick, in one message inside the game's chat limit", Text),
        ("the notice is due at a session's start, once a player the last one missed is settled but no sooner than 15 game seconds after it, and on its repeat", Due),
        ("a notice counts as reaching only the players seen for 5 wall seconds when the chat accepts it, so a younger joiner stays due", Settled),
    };

    static void Text()
    {
        ExpectText(Rules.Text, "This player is driven by an AI agent testing a mod. If this is a real match, it should not be here: please vote to kick it.");
        Expect(Rules.Text.Length <= Rules.MaxChatLength && Rules.MaxChatLength == 128, "the notice fits one chat message of 128 characters");
    }

    static void Due()
    {
        Expect(Rules.Due(nowS: 10, lastSentS: null, joinerSettled: false), "never sent in this session: due");
        Expect(!Rules.Due(nowS: 12, lastSentS: 10, joinerSettled: false), "just sent, nobody new: not due");
        Expect(!Rules.Due(nowS: 24.9, lastSentS: 10, joinerSettled: true), "a joiner is settled, but inside 15 s of the last notice: not yet");
        Expect(Rules.Due(nowS: 25, lastSentS: 10, joinerSettled: true), "a joiner is settled and 15 s have passed since the last notice: due");
        Expect(!Rules.Due(nowS: 75, lastSentS: 10, joinerSettled: false), "a late joiner not yet settled: not yet, its chat may not be up");
        Expect(!Rules.Due(nowS: 10 + Rules.RepeatS - 1, lastSentS: 10, joinerSettled: false), "before the repeat: not due");
        Expect(Rules.Due(nowS: 10 + Rules.RepeatS, lastSentS: 10, joinerSettled: false), "the repeat: due");
        Expect(Rules.RepeatS == 300 && Rules.JoinDelayS == 15 && Rules.JoinerSeenS == 5, "five minutes between repeats, 15 s between notices, 5 s after a joiner is seen");
    }

    static void Settled()
    {
        Expect(Rules.Settled(nowS: 75, firstSeenS: 70), "seen 5 wall seconds before the notice is sent: reached");
        Expect(!Rules.Settled(nowS: 74.9, firstSeenS: 70), "seen 4.9 wall seconds before: not reached, its chat may not be up");
    }
}
