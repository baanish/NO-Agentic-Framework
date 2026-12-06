using System.Diagnostics;
using System.Text.Json;
using NoAgenticFramework.Runner;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>run.json's games: each game's PID with its launch and exit times in UTC, as the runner and stop write them.</summary>
internal static class RunGameTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("a started game is written with its pid and its process start time in UTC, and no exit time while it runs", Launched),
        ("a single-player game's entry has no peer name, a group peer's names its peer, both in snake_case", Written),
        ("stop writes each exit it saw by pid into run.json's games, keeps an exit already written and ignores a pid no game has", StampExits),
        ("a run.json written before games existed is left without them", OlderRecord),
    };

    static void Launched()
    {
        using var self = Process.GetCurrentProcess();
        var game = RunGame.Launched("host", self);
        ExpectText($"{game.Peer}|{game.Pid}|{game.LaunchedUtc.Kind}|{game.ExitedUtc is null}", $"host|{self.Id}|Utc|True");
        Expect(game.LaunchedUtc == self.StartTime.ToUniversalTime(), "the launch time is the process's own start time");
        Expect(RunGame.ExitTime(self) is null && RunGame.ExitTime(null) is null, "a running or never launched game has no exit time");
    }

    static readonly JsonSerializerOptions Compact = new(Runs.Json) { WriteIndented = false };

    static void Written()
    {
        var at = new DateTime(2026, 12, 6, 14, 30, 5, DateTimeKind.Utc);
        ExpectText(JsonSerializer.Serialize(new RunGame { Pid = 42, LaunchedUtc = at }, Compact),
            """{"pid":42,"launched_utc":"2026-12-06T14:30:05Z","exited_utc":null}""");
        ExpectText(JsonSerializer.Serialize(new RunGame { Peer = "client", Pid = 43, LaunchedUtc = at, ExitedUtc = at.AddMinutes(2) }, Compact),
            """{"peer":"client","pid":43,"launched_utc":"2026-12-06T14:30:05Z","exited_utc":"2026-12-06T14:32:05Z"}""");
    }

    static void StampExits()
    {
        var record = JsonSerializer.Deserialize<Dictionary<string, object?>>("""
            {"games":[{"peer":"host","pid":42,"launched_utc":"2026-12-06T14:30:05Z","exited_utc":null},
                      {"peer":"client","pid":43,"launched_utc":"2026-12-06T14:30:20Z","exited_utc":"2026-12-06T14:31:00Z"}]}
            """)!;
        var stop = new DateTime(2026, 12, 6, 14, 40, 0, DateTimeKind.Utc);
        RunGame.StampExits(record, new Dictionary<int, DateTime> { [42] = stop, [43] = stop, [44] = stop });
        using var written = JsonDocument.Parse(JsonSerializer.Serialize(record, Runs.Json));
        ExpectText(string.Join(" ", written.RootElement.GetProperty("games").EnumerateArray().Select(g => $"{g.GetProperty("pid")}:{g.GetProperty("exited_utc")}")),
            "42:2026-12-06T14:40:00Z 43:2026-12-06T14:31:00Z");
    }

    static void OlderRecord()
    {
        var record = JsonSerializer.Deserialize<Dictionary<string, object?>>("""{"pid":42}""")!;
        RunGame.StampExits(record, new Dictionary<int, DateTime> { [42] = DateTime.UtcNow });
        Expect(!record.ContainsKey("games"), "no games entry is made up for an older run folder");
    }
}
