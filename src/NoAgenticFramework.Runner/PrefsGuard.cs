using System.Diagnostics;
using System.Text.Json;
using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// Watches the player's PlayerPrefs key around one launch, until the game has shown that what it writes lands in its private copy
/// (Doorstop.Entrypoint in the plugin). Before the launch the key is exported into the run or batch folder; the export goes once
/// the game has shown that, so one still there tells <see cref="RunEnding.Restore"/> that a launch ended before it. Until it goes
/// no other launch exports there, since the key could hold this game's writes. A game that can't keep to its copy is ended at once
/// and what it wrote is put back, whether or not the player's own game runs by then.
/// </summary>
internal sealed class PrefsGuard
{
    /// <summary>
    /// How long a game may take to make its copy. It does so 0.2 s after it starts, before it has a window, and a loaded PC takes
    /// longer. A game that writes the player's key first is ended at that write.
    /// </summary>
    internal static int CopyWaitMs = 30_000;

    /// <summary>
    /// How long a launch waits for the game before it to show where its writes land, which takes a game 3 to 8 s from its start. Under
    /// session.lock, so with <see cref="CopyWaitMs"/> it stays below what a shared run waits for the lock, unless the game must be ended.
    /// </summary>
    internal static int ShownWaitMs = 60_000;

    static readonly string Mark = Protocol.PrefName(Protocol.PrivatePrefsMark);

    readonly string export, dir;

    /// <summary>Open on <see cref="Runs.PrefsJson"/> while the export is this launch's, so that others see its runner is alive.</summary>
    FileStream? held;
    readonly DateTime since;
    readonly Dictionary<string, Game.RegValue> before;

    /// <summary>The key as it stood the last time only no-agentic's games had run since the export: what differs from <see cref="before"/> is theirs.</summary>
    Dictionary<string, Game.RegValue> ours;

    /// <summary>
    /// Exports the key into <paramref name="export"/> for the game about to start in <paramref name="dir"/>, its run or peer folder.
    /// <paramref name="mayLaunch"/> throws when this launch may not go ahead; it is asked again after the wait, when much can have changed.
    /// </summary>
    internal PrefsGuard(string export, string dir, Action mayLaunch)
    {
        (this.export, this.dir) = (export, dir);
        AwaitEarlierLaunch(export, mayLaunch);
        mayLaunch();
        since = DateTime.UtcNow;
        string prefsFile = Path.Combine(export, Runs.PrefsJson);
        File.WriteAllText(prefsFile, JsonSerializer.Serialize(Game.ReadPrefs(), Runs.Json));
        held = new FileStream(prefsFile, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

        try
        {
            // Whole or absent: a runner killed while it writes the export must not owe a restore from half of one.
            string reg = Path.Combine(export, Runs.PrefsReg);
            Game.ExportKey(Game.PrefsKey, reg + ".tmp");
            File.Move(reg + ".tmp", reg);
            before = ours = Game.ReadPlayerPrefs();
        }
        catch
        {
            LetGo();
            throw;
        }
    }

    /// <summary>
    /// Waits until the launch before this one, of another run in the session, has shown where its game's writes land or put them back.
    /// Nobody watches the game of one whose runner died, so this throws while it runs, and then does <see cref="PutBackOwed"/>. Throws
    /// too when the wait is over.
    /// </summary>
    static void AwaitEarlierLaunch(string export, Action mayLaunch)
    {
        string prefsFile = Path.Combine(export, Runs.PrefsJson);
        for (var wait = Stopwatch.StartNew(); File.Exists(prefsFile); Thread.Sleep(50))
        {
            mayLaunch();
            if (!Held(prefsFile))
            {
                if (Unfinished(export) is { } why)
                {
                    throw new HarnessException(why);
                }

                PutBackOwed(export);
                return;
            }

            if (wait.ElapsedMilliseconds >= ShownWaitMs)
            {
                throw new HarnessException($"another run's game started before this one and hasn't shown in {ShownWaitMs / 1000} s that it leaves the player's PlayerPrefs alone, so nothing was launched; run it again once that run has ended");
            }
        }
    }

    const string Owed = "an earlier launch in this session didn't finish and may have left the player's PlayerPrefs changed";

    /// <summary>Why a launch that died keeps every other one out, or null when none does. Under session.lock, so that no launch is halfway through its export.</summary>
    internal static string? Blocked(string export) =>
        Path.Combine(export, Runs.PrefsJson) is var prefsFile && File.Exists(prefsFile) && !Held(prefsFile) ? Unfinished(export) : null;

    /// <summary>Why what a dead launch owes can't be put back now, or null: its game still runs, or the player has played since.</summary>
    static string? Unfinished(string export)
    {
        string prefsFile = Path.Combine(export, Runs.PrefsJson), gameFile = Path.Combine(export, Runs.PrefsGame);
        return File.Exists(gameFile) && int.TryParse(File.ReadAllText(gameFile), out int pid) && Game.RunningGamePids().Contains(pid)
            ? $"another run's runner died before its game (pid {pid}) had shown that it leaves the player's PlayerPrefs alone, so nothing was launched; run it again once that game has closed"
            : File.Exists(Path.Combine(export, Runs.PrefsReg)) && Interactive.PlayedSince(File.GetLastWriteTimeUtc(prefsFile))
            ? $"{Owed}, so nothing was launched, and nothing can be until every run in the session has ended. {Interactive.PlayedNote(export)}"
            : null;
    }

    static bool Held(string prefsFile)
    {
        try
        {
            using var free = new FileStream(prefsFile, FileMode.Open, FileAccess.Read, FileShare.Delete);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    /// <summary>
    /// Puts back what an earlier launch that didn't finish still owes the player, for a session its other runs keep open. Its export is
    /// the only copy of the player's settings, so it goes once they are back, and until then no launch may take one over it.
    /// </summary>
    static void PutBackOwed(string export)
    {
        string prefsFile = Path.Combine(export, Runs.PrefsJson);
        if (!File.Exists(prefsFile) || !File.Exists(Path.Combine(export, Runs.PrefsReg)))
        {
            return;
        }

        var before = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(prefsFile))!;
        Game.RestoreRun(export, null);
        var now = Game.ReadPrefs();
        if (now.Count != before.Count || before.Any(v => now.GetValueOrDefault(v.Key) != v.Value))
        {
            throw new HarnessException($"{Owed}, and putting them back from {export} didn't work, so nothing was launched");
        }

        Console.Error.WriteLine($"{Owed}; they were put back before this launch");
        DeleteExport(export);
    }

    /// <summary>
    /// Waits until the game just started has its private copy; otherwise ends it, puts back what it wrote and throws. Under
    /// <paramref name="steam"/> what changed before now isn't the game's: Steam took a while to start it, the player's own game
    /// may have run meanwhile, and Unity first opens the key seconds from now.
    /// </summary>
    internal Process AwaitCopy(Process game, bool steam = false)
    {
        string state = Path.Combine(dir, Protocol.PrivatePrefsState), said = "";
        bool ready = false;
        try
        {
            var atStart = steam ? Look() : before;
            File.WriteAllText(Path.Combine(export, Runs.PrefsGame), game.Id.ToString());
            for (var wait = Stopwatch.StartNew(); said.Length == 0 && wait.ElapsedMilliseconds < CopyWaitMs; Thread.Sleep(50))
            {
                bool changed = Differs(Look(), atStart), exited = game.HasExited;
                try { said = File.Exists(state) ? File.ReadAllText(state) : ""; }
                catch (IOException) { }

                // Whoever made the change, a game with no copy may not play on: ending it costs a run, never a setting.
                if (exited || changed)
                {
                    break;
                }
            }

            if (said == Protocol.PrivatePrefsReady)
            {
                ready = true;
                return game;
            }
        }
        finally
        {
            // Whatever went wrong, the caller never gets this game, so nothing else would end it.
            if (!ready)
            {
                game.Kill();
                game.WaitForExit(RunEnding.ExitWaitMs);
            }
        }

        throw new HarnessException(PutBack(said.Length > 0 ? said : "the game never made its private copy of PlayerPrefs (Doorstop did not start the framework)"));
    }

    /// <summary>
    /// Why the game's writes don't keep to its copy, or null when nothing says so: its PID, which it writes through Unity's
    /// PlayerPrefs, is in the player's key, or once <paramref name="marked"/> is not in the copy.
    /// </summary>
    internal string? Leak(int pid, bool marked)
    {
        Look();
        return Holds(Game.ReadPlayerPrefs(), pid) ? "the game wrote into the player's PlayerPrefs"
            : marked && !Shown(pid) ? "the game's writes to PlayerPrefs are not in its private copy"
            : null;
    }

    /// <summary>Whether the game's PID is in its private copy, so that its writes land there.</summary>
    internal bool Shown(int pid) => Holds(Game.ReadPrivatePrefs(Path.Combine(dir, Protocol.PrivatePrefsFile)), pid);

    static bool Holds(Dictionary<string, Game.RegValue> values, int pid) => values.GetValueOrDefault(Mark)?.Hex == Convert.ToHexString(BitConverter.GetBytes(pid)).ToLowerInvariant();

    /// <summary>Nothing of this launch's game is in the player's key, nor will be: the export goes, and the next launch may take its own.</summary>
    internal void Settle()
    {
        if (held is not null)
        {
            DeleteExport(export);
            LetGo();
        }
    }

    /// <summary>Leaves an export still there to the next launch or command, as a runner that dies does.</summary>
    internal void LetGo()
    {
        held?.Dispose();
        held = null;
    }

    /// <summary>
    /// Once the game is gone: puts back each value that still holds what no-agentic's games wrote, and leaves every other change
    /// to the player, whose own game may be running. Returns what happened, with <paramref name="why"/>.
    /// </summary>
    internal string PutBack(string why)
    {
        var now = Look();
        var changed = before.Keys.Union(now.Keys).Where(n => now.GetValueOrDefault(n) != before.GetValueOrDefault(n)).ToList();
        var wrote = changed.Where(n => n == Mark || ours.GetValueOrDefault(n) != before.GetValueOrDefault(n) && now.GetValueOrDefault(n) == ours.GetValueOrDefault(n)).ToList();
        wrote.ForEach(n => Game.WritePlayerPref(n, before.GetValueOrDefault(n)));
        ours = before;
        var left = changed.Except(wrote).ToList();
        if (left.Count == 0)
        {
            Settle();
        }

        LetGo();

        return $"{why}, so the game was ended; {wrote.Count} PlayerPrefs values it wrote were put back"
            + (left.Count == 0 ? "" : $", and {left.Count} changed since the player's own game started were left as they are ({string.Join(", ", left)})");
    }

    /// <summary>Whether the key holds something no-agentic's games wrote, for a game that ended before it had shown where its writes land.</summary>
    internal bool Changed()
    {
        return Look().ContainsKey(Mark) || Differs(ours, before);
    }

    static bool Differs(Dictionary<string, Game.RegValue> values, Dictionary<string, Game.RegValue> from) => values.Count != from.Count || values.Any(v => from.GetValueOrDefault(v.Key) != v.Value);

    /// <summary>Read before asking whether the player has played: his game logs from its first moment, seconds before it opens PlayerPrefs.</summary>
    Dictionary<string, Game.RegValue> Look()
    {
        var now = Game.ReadPlayerPrefs();
        if (!Interactive.PlayedSince(since))
        {
            ours = now;
        }

        return now;
    }

    static void DeleteExport(string export)
    {
        File.Delete(Path.Combine(export, Runs.PrefsReg));
        File.Delete(Path.Combine(export, Runs.PrefsGame));
        File.Delete(Path.Combine(export, Runs.PrefsJson));
    }
}
