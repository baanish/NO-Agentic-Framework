using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>
/// The run queue: its file read again before each run, the lines a restarted queue skips, its stop file and its exit code, on the
/// queue files and state in Fixtures/queue.
/// </summary>
internal static class QueueTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("a queue file's scenario lines skip blanks and # comments, trimmed, and a line listed twice is its second occurrence", Lines),
        ("a queue line's run flags follow its path, a double-quoted path holding spaces whole", FlagLines),
        ("a queue line with a flag it may not take, a broken quote or a bad value is refused with why", RefusedLines),
        ("queue lint takes --game-dir but not single-scenario lint options", LintArguments),
        ("queue lint resolves quoted paths and checks per-line run flags and scenarios without an install", LintQueue),
        ("queue lint refuses a missing queue file and a queue with only comments", LintMissingOrEmpty),
        ("a queue started again skips a line that ran though its flags changed since", RestartFlagsChanged),
        ("a line's run flags replace the queue's flags of the same group and keep the rest", RunFlags),
        ("each queue line inherits or replaces the window resolution and HUD units independently", ResolutionAndUnits),
        ("a queue reads its file again before each run, so a line appended while it runs is run too", Appended),
        ("--stop-on-failure saves the failed line and keeps its exit code without starting another", StopOnFailure),
        ("a queue started again skips the lines its state says ran, and refuses the state of another queue file of the same name", Restart),
        ("a queue retries only the refused occurrence, not a launched INCONCLUSIVE run of the same scenario", RetryRefused),
        ("a partial retry preserves the later refusal until its own retry", PartialRetry),
        ("a queue started again after every line ran, or on a file emptied since, runs nothing, says why in its summary and exits 2, not the earlier runs' 0", RestartAllRan),
        ("a queue folder's stop file ends the queue before its next run, keeping the runs so far in the summary", Stop),
        ("a queue checks the PC before each run and stops before the line it would start when a game runs, naming the check", PcBusy),
        ("the PC is busy while a Nuclear Option runs, while Steam's RunningAppID is not 0, or while a process --stop-if-running names runs", PcBusyChecks),
        ("--stop-if-running takes comma separated process names, trimmed, with or without .exe", ProcessNames),
        ("a Ctrl+C during the last run still stops the queue", CtrlCOnLastLine),
        ("a queue exits 0 when every run passed or measured, 1 on a FAIL, 2 on an INCONCLUSIVE, a stop or no run", ExitCodes),
    };

    const string StateFile = "C:\\queues\\nightly.queue";

    static string Queue(string name) => File.ReadAllText(Fixture(Path.Combine("queue", name)));

    static (string, Verdict) Pass(QueueLine line) => ("runs/" + line.Number, new Verdict(Outcome.Pass, "ok"));

    static QueueRun Ran(string verdict) => new(1, "a", 1, "runs/1", verdict, "", DateTime.UnixEpoch, 1);

    static void Lines()
    {
        var lines = RunQueue.Lines(Queue("nightly.queue"));
        ExpectText(string.Join("\n", lines.Select(l => $"{l.Number} {l.Text} #{l.Occurrence}")), string.Join("\n",
            "2 own_aircraft.scenario.jsonc #1",
            "4 ../fixture/hud.scenario.jsonc #1",
            "6 own_aircraft.scenario.jsonc #2"));
    }

    static void FlagLines()
    {
        var lines = RunQueue.Lines(Queue("flags.queue"));
        ExpectText(string.Join("\n", lines.Select(l => $"{l.Number} {l.Text} #{l.Occurrence} [{string.Join(" ", l.Flags)}] {l.Error ?? "ok"}")), string.Join("\n",
            "2 own_aircraft.scenario.jsonc #1 [--realtime] ok",
            "4 ../my checks/hud.scenario.jsonc #1 [--headless --game-arg -force-d3d12] ok",
            "5 own_aircraft.scenario.jsonc #2 [--speed 2 --potato] ok",
            "6 ../my checks/hud.scenario.jsonc #2 [--steam --sound --uncapped --activate] ok"));
    }

    static void RefusedLines()
    {
        var lines = RunQueue.Lines(Queue("refused.queue"));
        ExpectText(string.Join("\n", lines.Select(l => $"{l.Number} {l.Text} #{l.Occurrence} [{string.Join(" ", l.Flags)}] {l.Error}")), string.Join("\n",
            "2 own_aircraft.scenario.jsonc #1 [] --monitor holds for the whole queue; give it on the queue command",
            "3 own_aircraft.scenario.jsonc #2 [] --steam-mp is not a run flag a queue line takes; a queue line takes --speed, --realtime, --uncapped, --steam, --no-rawinput, --game-arg, --activate, --no-activate, --sound, --potato, --headless, --seed, --resolution, --units",
            "4 own_aircraft.scenario.jsonc #3 [] --fast is not a run flag a queue line takes; a queue line takes --speed, --realtime, --uncapped, --steam, --no-rawinput, --game-arg, --activate, --no-activate, --sound, --potato, --headless, --seed, --resolution, --units",
            "5 my #1 [] 'checks/hud.scenario.jsonc' is not a flag; a path that holds spaces goes in double quotes",
            "6 \"my checks/hud.scenario.jsonc --realtime #1 [] a double quote is not closed",
            "7 --realtime own_aircraft.scenario.jsonc #1 [] a queue line starts with its scenario path, then the run's flags",
            "8 own_aircraft.scenario.jsonc #4 [] --realtime is --speed 1; give one of them",
            "9 own_aircraft.scenario.jsonc #5 [] --speed needs a value",
            "10 own_aircraft.scenario.jsonc #6 [] --speed takes " + CommandArgs.SpeedRange,
            "11 own_aircraft.scenario.jsonc #7 [] --sound is given twice",
            "12 own_aircraft.scenario.jsonc #8 [] --activate and --no-activate contradict each other; give one",
            "13 own_aircraft.scenario.jsonc #9 [] " + Game.GameArgError("-mission"),
            "14 \"\" --realtime #1 [] a queue line starts with its scenario path, then the run's flags"));
        ExpectText(RunQueue.Lines("a.scenario.jsonc --seed x")[0].Error ?? "", "--seed must be a whole number from 0 to 2147483647");
        Expect(RunQueue.Lines("a.scenario.jsonc --seed 3")[0].Error is null, "a line takes a whole-number seed");
    }

    static void LintArguments()
    {
        Expect(RunQueue.IsQueuePath("checks.QUEUE") && !RunQueue.IsQueuePath("checks.scenario.jsonc"), "lint recognizes the queue extension");
        Expect(CliArguments.Validate(["lint", "checks.QUEUE", "--game-dir", "game"]) is null, "queue lint takes --game-dir");
        foreach (string[] option in new string[][] { ["--steam-mp"], ["--join", "123"], ["--save-mission", "title"], ["--list"] })
            ExpectContains(CliArguments.Validate(["lint", "checks.queue", .. option]) ?? "", $"unknown or repeated argument '{option[0]}'");
    }

    static void LintQueue()
    {
        var errors = RunQueue.LintErrors(Fixture("queue/lint.queue"), Templates, gameDir: null);
        Expect(errors.Count == 14, string.Join("\n", errors));
        ExpectContains(errors[0], "line 4: a double quote");
        ExpectContains(errors[1], "line 5: --monitor");
        ExpectContains(errors[2], "line 6 (missing.scenario.jsonc):");
        ExpectContains(errors[3], "line 7 (bad.scenario.jsonc): mission");
        ExpectContains(errors[4], "line 7 (bad.scenario.jsonc): steps[0]");
        ExpectContains(errors[5], "line 8 (lint capture.scenario.jsonc): --headless");
        ExpectContains(errors[6], "line 9 (bad_mission.scenario.jsonc):");
        ExpectContains(errors[7], "line 10 (bad_objective.scenario.jsonc):");
        ExpectContains(errors[8], "line 11 (bad_video.scenario.jsonc):");
        ExpectContains(errors[9], "line 12 (group.scenario.jsonc): --steam");
        ExpectContains(errors[10], "line 13 (group.scenario.jsonc): a group refuses time");
        ExpectContains(errors[11], "line 16: --resolution takes");
        ExpectText(errors[12], "line 17: --units must be imperial or metric");
        ExpectContains(errors[13], "line 18 (group.scenario.jsonc): --resolution");
    }

    static void LintMissingOrEmpty()
    {
        const string missing = "missing.queue";
        var errors = RunQueue.LintErrors(Fixture($"queue/{missing}"), Templates, gameDir: null);
        ExpectContains(errors.Single(), missing);
        ExpectContains(RunQueue.LintErrors(Fixture("queue/empty.queue"), Templates, gameDir: null).Single(), "lists no scenario");
    }

    static void RestartFlagsChanged()
    {
        var done = RunQueue.ParseState(Queue("queue.json"), StateFile);
        var started = new List<int>();
        RunQueue.Drive(done, () => Queue("flags.queue"), () => false, () => false, l => { started.Add(l.Number); return Pass(l); }, _ => { });
        ExpectText(string.Join(" ", started), "4 5 6");
    }

    static void RunFlags()
    {
        string[] queue = ["--speed", "4", "--headless", "--game-arg", "-a", "--sound", "--show", "--game-dir", "C:\\game", "--resolution", "1280x720"];
        ExpectText(string.Join(" ", RunQueue.RunFlags(queue, [])), string.Join(" ", queue));
        ExpectText(string.Join(" ", RunQueue.RunFlags(queue, ["--realtime", "--potato"])), "--game-arg -a --sound --show --game-dir C:\\game --resolution 1280x720 --realtime --potato");
        ExpectText(string.Join(" ", RunQueue.RunFlags(queue, ["--game-arg", "-b", "--game-arg", "-c", "--uncapped"])),
            "--speed 4 --headless --sound --show --game-dir C:\\game --resolution 1280x720 --game-arg -b --game-arg -c --uncapped");
        ExpectText(string.Join(" ", RunQueue.RunFlags(["--no-activate"], ["--activate"])), "--activate");
        ExpectText(string.Join(" ", RunQueue.RunFlags(["--seed", "1", "--sound"], ["--seed", "2"])), "--sound --seed 2");
        ExpectText(string.Join(" ", RunQueue.RunFlags(["--speed", "4"], ["--game-arg", "--realtime"])), "--speed 4 --game-arg --realtime");
    }

    static void ResolutionAndUnits()
    {
        string[] defaults = ["--resolution", "1280x720", "--units", "metric"];
        var queue = new RunOptions(null, false, Window: (1280, 720), Resolution: (1280, 720), Units: "metric");
        void Check(string flags, (int, int) size, string units)
        {
            var line = RunQueue.Lines("a " + flags).Single();
            var run = Runner.Program.LineOptions(queue, RunQueue.RunFlags(defaults, line.Flags));
            Expect(run.Window == size && run.Resolution == size && run.Units == units, $"'{flags}' should give {size} and {units}");
        }

        Check("--resolution 1920x1080 --units imperial", (1920, 1080), "imperial");
        Check("--units imperial", (1280, 720), "imperial");
        Check("--resolution 1920x1080", (1920, 1080), "metric");
        Check("", (1280, 720), "metric");
    }

    static void Appended()
    {
        int reads = 0;
        var (runs, stopped) = RunQueue.Drive([], () => Queue(++reads == 1 ? "nightly.queue" : "nightly-appended.queue"), () => false, () => false, Pass, _ => { });
        Expect(stopped is null, "a queue that ran every line did not stop");
        ExpectText(string.Join(" ", runs.Select(r => r.Line)), "2 4 6 7");
        Expect(reads == 5, $"the file is read before each of the four runs and once more to find none left, read {reads} times");
    }

    static void Restart()
    {
        var done = RunQueue.ParseState(Queue("queue.json"), StateFile);
        var started = new List<int>();
        var (runs, _) = RunQueue.Drive(done, () => Queue("nightly.queue"), () => false, () => false, l => { started.Add(l.Number); return Pass(l); }, _ => { });
        ExpectText(string.Join(" ", started), "4 6");
        ExpectText(runs[0].Folder, "C:\\queues\\.agentic\\runs\\20261206-101500-own_aircraft");
        Expect(RunQueue.ParseState(null, StateFile).Count == 0, "a queue with no state yet has run nothing");
        try
        {
            RunQueue.ParseState(Queue("queue.json"), "C:\\other\\nightly.queue");
            Expect(false, "the state of another queue file of the same name is refused");
        }
        catch (InvalidDataException e)
        {
            Expect(e.Message.Contains("another queue file of the same name"), e.Message);
        }
    }

    static void RetryRefused()
    {
        string? state = null;
        var attempted = new List<int>();
        var (runs, stopped) = RunQueue.Drive([], () => Queue("nightly.queue"), () => false, () => false, line =>
        {
            attempted.Add(line.Number);
            return line.Number switch
            {
                2 => ("", new Verdict(Outcome.Inconclusive, "setup: bad flags")),
                6 => ("runs/6", new Verdict(Outcome.Inconclusive, "setup: timed out")),
                _ => Pass(line)
            };
        }, rows => state = RunQueue.StateJson(StateFile, rows));
        ExpectText(string.Join(" ", attempted), "2 4 6");
        attempted.Clear();
        var (resumed, _) = RunQueue.Drive(RunQueue.ParseState(state, StateFile), () => Queue("nightly.queue"), () => false, () => false,
            line => { attempted.Add(line.Number); return Pass(line); }, _ => { });
        ExpectText(string.Join(" ", attempted), "2");
        ExpectText(string.Join(" ", resumed.Select(r => r.Verdict)), "PASS INCONCLUSIVE PASS");
        Expect(RunQueue.ExitCode([runs[0], runs[1]], false) == 2, "a refusal and a pass exit 2");
        string summary = RunQueue.Summary(StateFile, runs, stopped);
        ExpectContains(summary, "2 runs, 1 PASS, 1 INCONCLUSIVE.");
        ExpectContains(summary, "Refused line 2 (own_aircraft.scenario.jsonc): setup: bad flags");
    }

    static void PartialRetry()
    {
        string? state = null;
        RunQueue.Drive([], () => Queue("nightly.queue"), () => false, () => false,
            line => ("", new Verdict(Outcome.Inconclusive, $"setup: refused {line.Number}")), rows => state = RunQueue.StateJson(StateFile, rows));
        var prior = RunQueue.ParseState(state, StateFile);
        var (_, why) = RunQueue.Drive(prior, () => "", () => false, () => false, Pass, _ => { });
        ExpectText(why ?? "", "Ran nothing: the queue file lists no scenario.");
        List<QueueRun> saved = [];
        RunQueue.Drive(prior, () => Queue("nightly.queue"), () => saved.Count > 0, () => false, Pass, rows => saved = rows);
        ExpectText(string.Join(" ", saved.Select(r => r.Line)), "2 4 6");
        ExpectText(saved[0].Folder, "runs/2");
        ExpectText(saved[1].Reason, "setup: refused 4");
        var (failed, stopped) = RunQueue.Drive(prior, () => Queue("nightly.queue"), () => false, () => false,
            _ => ("runs/2", new Verdict(Outcome.Fail, "failed")), _ => { }, stopOnFailure: true);
        ExpectText(string.Join(" ", failed.Select(r => r.Line)), "2 4 6");
        Expect(RunQueue.ExitCode(failed, stopped is not null) == 2, "the pending refusals still count");
        var retry = RunQueue.Drive(prior, () => Queue("nightly.queue"), () => false, () => false,
            _ => ("runs/2", new Verdict(Outcome.Fail, "failed")), _ => { }, stopOnFailure: true, rerun: true);
        ExpectText(string.Join(" ", retry.Runs.Select(r => r.Line)), "2 4 6");
        Expect(RunQueue.ExitCode(retry.Runs, retry.Stopped is not null, rerunUntilFailure: true) == 1, "a rerun stops on the new failure, not the old refusals");
    }

    static void RestartAllRan()
    {
        var (done, _) = RunQueue.Drive(RunQueue.ParseState(Queue("queue.json"), StateFile), () => Queue("nightly.queue"), () => false, () => false, Pass, _ => { });
        var started = new List<int>();
        var (runs, stopped) = RunQueue.Drive(done, () => Queue("nightly.queue"), () => false, () => false, l => { started.Add(l.Number); return Pass(l); }, _ => { });
        Expect(started.Count == 0, $"no line runs again, ran lines {string.Join(" ", started)}");
        Expect(runs.All(r => r.Verdict == "PASS"), "every earlier run passed, so only the restart itself can make the exit code 2");
        Expect(RunQueue.ExitCode(runs, stopped is not null) == 2, "a queue that ran nothing on this start exits 2");
        Expect(RunQueue.Summary(StateFile, runs, stopped).Contains("Ran nothing: every line had already run"), "the summary says the queue ran nothing");

        Expect(CliArguments.Validate(["queue", "nightly.queue", "--rerun"]) is null, "queue accepts --rerun");
        var saved = done;
        RunQueue.Drive(done, () => Queue("nightly.queue"), () => false, () => false, Pass, rows => saved = rows, () => "busy", rerun: true);
        Expect(saved.Count == 0, "a rerun stopped before launch saves the reset");
        var (again, _) = RunQueue.Drive(saved, () => Queue("nightly.queue"), () => false, () => false,
            l => { started.Add(l.Number); return Pass(l); }, _ => { });
        Expect(started.SequenceEqual(done.Select(r => r.Line)) && again.Count == done.Count, "rerun starts every line once without keeping earlier verdicts");

        var (emptied, why) = RunQueue.Drive(done, () => "# every line removed\n", () => false, () => false, Pass, _ => { });
        Expect(RunQueue.ExitCode(emptied, why is not null) == 2, "a queue started again on a file emptied since exits 2");
        ExpectText(why ?? "", "Ran nothing: the queue file lists no scenario.");
    }

    static void Stop()
    {
        Expect(RunQueue.StopRequested(Fixture(Path.Combine("queue", "stopped"))), "a queue folder holding a stop file asks to stop");
        Expect(!RunQueue.StopRequested(Fixture("queue")), "a queue folder with no stop file goes on");
        var saved = new List<int>();
        var (runs, stopped) = RunQueue.Drive([], () => Queue("nightly.queue"), () => saved.Count > 0, () => false, Pass, r => saved.Add(r.Count));
        ExpectText(stopped ?? "null", "Stopped before line 4: the queue folder holds a stop file.");
        ExpectText(string.Join(" ", saved), "1");
        bool asked = false;
        ExpectText(RunQueue.Drive([], () => "last", () => asked, () => false, l => throw new Exception("the line ran"), _ => { }, () => { asked = true; return null; }).Stopped ?? "null",
            "Stopped before line 1: the queue folder holds a stop file.");
        ExpectText(RunQueue.Summary("nightly.queue", runs.Select(r => r with { Seconds = 64.2 }).ToList(), stopped), string.Join(Environment.NewLine,
            "Queue nightly.queue: 1 run, 1 PASS.",
            "Stopped before line 4: the queue folder holds a stop file.",
            "",
            "| line | scenario | run folder | verdict | duration |",
            "| --- | --- | --- | --- | --- |",
            "| 2 | own_aircraft.scenario.jsonc | runs/2 | PASS | 64 s |",
            ""));
    }

    static void PcBusy()
    {
        var pids = new Dictionary<string, int[]>();
        var (runs, stopped) = RunQueue.Drive([], () => Queue("nightly.queue"), () => false, () => false,
            l => { pids["notepad"] = [4242]; return Pass(l); }, _ => { },
            () => RunQueue.PcBusy(["notepad"], name => pids.GetValueOrDefault(name) ?? [], () => 0));
        ExpectText(string.Join(" ", runs.Select(r => r.Line)), "2");
        ExpectText(stopped ?? "null", "Stopped before line 4: notepad is running (PID 4242), named in --stop-if-running.");
        Expect(RunQueue.ExitCode(runs, stopped is not null) == 2, "a queue stopped by a busy PC exits 2");

        var (resumed, again) = RunQueue.Drive(runs, () => Queue("nightly.queue"), () => false, () => false, Pass, _ => { },
            () => RunQueue.PcBusy(["notepad"], _ => [], () => null));
        Expect(again is null, "a queue started again on a free PC runs to the end");
        ExpectText(string.Join(" ", resumed.Select(r => r.Line)), "2 4 6");
    }

    static void PcBusyChecks()
    {
        IReadOnlyList<int> None(string name) => [];
        Expect(RunQueue.PcBusy([], None, () => null) is null, "no game and no RunningAppID value is a free PC");
        Expect(RunQueue.PcBusy(["notepad"], None, () => 0) is null, "RunningAppID 0 is a free PC");
        ExpectText(RunQueue.PcBusy([], name => name == "NuclearOption" ? [17, 18] : [], () => 0) ?? "null", "Nuclear Option is running (PID 17, 18)");
        ExpectText(RunQueue.PcBusy([], None, () => 1938090) ?? "null", "Steam reports a running game, RunningAppID 1938090");
        ExpectText(RunQueue.PcBusy(["other", "notepad"], name => name == "notepad" ? [9] : [], () => 0) ?? "null", "notepad is running (PID 9), named in --stop-if-running");
        Expect(RunQueue.PcBusy([], name => name == "notepad" ? [9] : [], () => 0) is null, "a process no check names is ignored");
        Expect(RunQueue.PcBusy([], name => name == "NuclearOption" ? [17, 18] : [], () => 2168680, shared: [17, 18]) is null, "a queue that shares plays beside the registered runs' games");
        ExpectText(RunQueue.PcBusy([], name => name == "NuclearOption" ? [17, 18] : [], () => 2168680, shared: [17]) ?? "null", "Nuclear Option is running (PID 18)");
        ExpectText(RunQueue.PcBusy([], None, () => 1938090, shared: []) ?? "null", "Steam reports a running game, RunningAppID 1938090");
    }

    static void ProcessNames()
    {
        ExpectText(string.Join("|", RunQueue.ProcessNames(" cod.exe, Game.EXE ,,other ")), "cod|Game|other");
        Expect(RunQueue.ProcessNames(null).Count == 0, "no --stop-if-running names no process");
    }

    static void CtrlCOnLastLine()
    {
        int ran = 0;
        var (runs, stopped) = RunQueue.Drive([], () => Queue("nightly.queue"), () => false, () => ran == 3, l => { ran++; return Pass(l); }, _ => { });
        ExpectText(string.Join(" ", runs.Select(r => r.Line)), "2 4 6");
        ExpectText(stopped ?? "null", "Stopped after the last line: Ctrl+C.");
    }

    static void StopOnFailure()
    {
        foreach (var outcome in new[] { Outcome.Fail, Outcome.Inconclusive })
        {
            int saved = 0;
            var (runs, stopped) = RunQueue.Drive([], () => Queue("nightly.queue"), () => false, () => false,
                _ => ("runs/first", new Verdict(outcome, "failed")), rows => saved = rows.Count, stopOnFailure: true);
            Expect(saved == 1 && runs.Count == 1, "only the first line ran and was saved");
            Expect(RunQueue.ExitCode(runs, stopped is not null) == (outcome == Outcome.Fail ? 1 : 2), "failed line's exit code");
        }
    }

    static void ExitCodes()
    {
        Expect(RunQueue.ExitCode([Ran("PASS"), Ran("MEASURED")], stopped: false) == 0, "every run passed or measured exits 0");
        Expect(RunQueue.ExitCode([Ran("PASS"), Ran("FAIL")], stopped: false) == 1, "a FAIL exits 1");
        Expect(RunQueue.ExitCode([Ran("FAIL"), Ran("INCONCLUSIVE")], stopped: false) == 2, "an INCONCLUSIVE exits 2");
        Expect(RunQueue.ExitCode([Ran("PASS")], stopped: true) == 2, "a stop exits 2");
        Expect(RunQueue.ExitCode([], stopped: false) == 2, "a queue that ran nothing exits 2");
    }
}
