using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NoAgenticFramework.Runner;

/// <summary>
/// One game process a run started, an entry of run.json's <c>games</c>: a single-player run's one game, each peer's in a group,
/// and a batch member's in that member's own run.json. The runner writes the PID and launch time as soon as the game starts, so
/// a live run shows them, and the exit time once the game is gone, so whoever must end only a run's own games matches its PIDs
/// rather than a start time read off the clock.
/// </summary>
internal sealed class RunGame
{
    /// <summary>The group peer's name; null, and left out, for a single-player run's game.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Peer { get; init; }

    public int Pid { get; init; }

    /// <summary>When Windows started the process, in UTC.</summary>
    public DateTime LaunchedUtc { get; init; }

    /// <summary>
    /// When the process exited, in UTC. Null while it runs, and when no runner saw it end: a launch session's game that quit
    /// without <c>stop</c>, or a run whose runner died, ended later by the next command's recovery.
    /// </summary>
    public DateTime? ExitedUtc { get; set; }

    /// <summary>The entry for a game just started. A Steam launch's game, opened by PID, already holds the handle the times need.</summary>
    public static RunGame Launched(string? peer, Process game) => new() { Peer = peer, Pid = game.Id, LaunchedUtc = game.StartTime.ToUniversalTime() };

    /// <summary>The game's exit time in UTC once it has exited, else null.</summary>
    public static DateTime? ExitTime(Process? game) => game is { HasExited: true } ? game.ExitTime.ToUniversalTime() : null;

    /// <summary>
    /// Writes <paramref name="exits"/> (PID to UTC exit time) into the <c>games</c> of a run.json read back as JSON elements, for
    /// <c>stop</c>, which ends a launch session's games in another process than the one that wrote the record. A game already
    /// given an exit time keeps it.
    /// </summary>
    public static void StampExits(Dictionary<string, object?> record, IReadOnlyDictionary<int, DateTime> exits)
    {
        if (record.GetValueOrDefault("games") is not JsonElement { ValueKind: JsonValueKind.Array } list)
        {
            return;
        }

        var games = list.Deserialize<List<RunGame>>(Runs.Json)!;
        foreach (var game in games.Where(g => g.ExitedUtc is null && exits.ContainsKey(g.Pid)))
        {
            game.ExitedUtc = exits[game.Pid];
        }

        record["games"] = games;
    }
}
