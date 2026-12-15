using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>Decision 4's fail-closed verdict rules and the built-in log check against a recorded LogOutput.log.</summary>
internal static class VerdictTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("every step passing with a check is PASS, exit 0", AllPassIsPass),
        ("a crash before quit fails a run whose last check passed", CrashBeforeQuit),
        ("a clean exit before quit leaves a passing run inconclusive", ClosedBeforeQuit),
        ("a clean close cannot hide a framework error or another peer's nonzero exit", ExplainedExit),
        ("a bare client that exits normally on disconnect leaves its peer.alive check to decide", BareExit),
        ("a peer's crash dump decides the run even when another peer closed cleanly", PeerCrashDump),
        ("a shutdown fault and a runner kill do not count as unexpected exits", RequestedExit),
        ("an outside touch outranks a failed check", OutsideTouchOutranksFail),
        ("a failed check outranks a later harness stop", FailOutranksInconclusive),
        ("a failed check still decides a run whose restore did not complete, and the restore is told as the first note", FailWithIncompleteRestore),
        ("a run that never evaluated a check is not a PASS", NoCheckIsInconclusive),
        ("a run that stopped early is not a PASS", EarlyStopIsInconclusive),
        ("the game's own errors don't fail the plugin under test", GameNoiseIsClean),
        ("an error from the plugin's log source fails it", SourceErrorFails),
        ("a Unity exception with a frame in the plugin fails it: a global type, a sibling namespace, or a .NET-style frame", FramesOutsideThePluginNamespace),
        ("Unity frames name a declaring type, not a shared namespace or a type in two plugins", SharedNamespace),
        ("an expected error doesn't fail its plugin's log check, which counts it; any other error from the plugin still does", ExpectedErrorIsExcused),
        ("an expected error matched at least its min lines PASSes and one matched fewer FAILs the run, its Unity exceptions credited by frame", ExpectedErrorMissFails),
        ("a clean startup needs no retraction", () => Startup("", Outcome.Pass)),
        ("one startup error followed by its retraction passes", () => Startup(Inert + Retracted, Outcome.Pass)),
        ("an unretracted startup error fails", () => Startup(Inert, Outcome.Fail)),
        ("a retraction before the startup error fails", () => Startup(Retracted + Inert, Outcome.Fail)),
        ("another plugin cannot retract the startup error", () => Startup(Inert + "[Info :Other] RETRACTED\n", Outcome.Fail)),
        ("a retraction without an error fails", () => Startup(Retracted, Outcome.Fail)),
        ("a second startup error fails even if both are retracted", () => Startup(Inert + Retracted + Inert + Retracted, Outcome.Fail)),
        ("a retracted startup error does not excuse another error", () => Startup(Inert + Retracted + Fault, Outcome.Fail)),
        ("a retracted startup error does not waive a required fault", () => Startup(Inert + Retracted, Outcome.Fail, requireFault: true)),
        ("a missed expected error in a run that stopped or stalled before its end, a launch refused at its gate included, is not judged, and the stop decides the verdict", ExpectedErrorUnjudgedAfterStop),
        ("a framework error leaves a missed expected error unjudged, and a run with no log to count it in is a harness stop a failed check still outranks", ExpectedErrorLogJudging),
        ("a missing plugin or framework log stops a passing run even without expected errors", MissingLog),
        ("only a peer launched with the framework needs a log", PeerLog),
        ("a line under a log name two loaded plugins share is credited to neither, the check INCONCLUSIVE naming both, which a failed check outranks", SharedLogNameIsUncredited),
        ("an error the framework logs makes the run inconclusive", FrameworkErrorIsHarness),
        ("a framework error outranks a failed check", FrameworkErrorOutranksFail),
        ("other mods' errors are noise, collapsed with counts, never judged", OtherModErrorsAreNoise),
        ("the scenario's own pause is not an outside touch; the game's is", AgenticPauseIsNotOutside),
        ("a restart's own time-scale writes are not outside touches, and a key or mouse press never is one", RestartAndHumanInput),
        ("the end screen's one pause after mission_end is not an outside touch, and a later game write is", EndScreenPause),
        ("a measurement whose steps all held is MEASURED, exit 0, its reason listing what each record read", MeasuredRun),
        ("in a measurement a failed check is FAIL, a failed require or wait INCONCLUSIVE, and no record or an early stop never MEASURED", MeasuredFailsClosed),
        ("a player loss before a step that did not pass is told as before it began or during its window, and a restart in between clears it", PlayerLoss),
        ("a shoot-down during a failed check is inconclusive unless checking survival or measuring", ShotDownDuringCheck),
        ("the owner's takeover ends the run INCONCLUSIVE owner:, naming its mission time and key or button, never harness:", OwnerTakeover),
        ("a takeover taints the run: it outranks a failed check before it, a failed log check after it and an outside touch", TakeoverTaints),
    };

    static void OwnerTakeover()
    {
        var taken = new StepResult(StepKinds.Gate, "owner", Outcome.Inconclusive, 50.1, Verdict.OwnerTookOver(50.1, "F9", "", 42.5));
        var verdict = Verdict.Decide(new[] { new StepResult(StepKinds.Wait, "level", Outcome.Pass, 20, "ok"), taken }, 3, Array.Empty<string>());
        ExpectText($"{verdict.Outcome} {verdict.Reason}", "Inconclusive owner: taken over by the player at mission time 42.5 s (t=50.1) with F9, so the steps from there"
            + " did not run and the run can't PASS or FAIL; story.md tells what the player did; run the scenario again for a verdict");
        ExpectText(Verdict.OwnerTookOver(42.5, "", "Hold here", null), "owner: taken over by the player at t=42.5 with Hold here on the panel, so the steps from there"
            + " did not run and the run can't PASS or FAIL; story.md tells what the player did; run the scenario again for a verdict");
    }

    static void TakeoverTaints()
    {
        var taken = new StepResult(StepKinds.Gate, "owner", Outcome.Inconclusive, 50.1, Verdict.OwnerTookOver(50.1, "F6", "", 42.5));
        var failed = new StepResult(StepKinds.Check, "climbed", Outcome.Fail, 30, "own.alt_msl_m 900 (> 1000)");
        var noisy = new StepResult(StepKinds.Builtin, "mod errors", Outcome.Fail, null, "1 error line");
        foreach (var (results, touches) in new[] { (new[] { failed, taken }, Array.Empty<string>()), (new[] { taken, noisy }, Array.Empty<string>()), (new[] { taken }, new[] { "time_scale by game" }) })
        {
            var verdict = Verdict.Decide(results, 3, touches);
            Expect(verdict.Outcome == Outcome.Inconclusive && verdict.Reason == taken.Detail, $"{verdict.Outcome} {verdict.Reason}");
        }

        Expect(Verdict.Decide(new[] { failed }, 1, Array.Empty<string>()).Outcome == Outcome.Fail, "without a takeover the failure decides");
    }

    static readonly StepResult[] Measured =
    {
        Step(StepKinds.Gate, Outcome.Pass), Step(CommandNames.Fly, Outcome.Pass), Step(StepKinds.Wait, Outcome.Pass),
        new(StepKinds.Record, "damage taken", Outcome.Measured, 41.2, "damage.hp_frac 0.38 (the latest of 2 damage events since \"shot\", at t=41.2)"),
        new(StepKinds.Record, "survived", Outcome.Measured, 44.1, "own.alive true"), Step(StepKinds.Builtin, Outcome.Pass),
    };

    static void MeasuredRun()
    {
        var v = Verdict.Decide(Measured, 4, Array.Empty<string>(), measure: true);
        Expect(v.Outcome == Outcome.Measured && v.ExitCode == 0, $"expected MEASURED 0, got {v}");
        ExpectText(Verdict.Word(v.Outcome), "MEASURED");
        ExpectText(v.Reason, "2 records: damage taken: damage.hp_frac 0.38 (the latest of 2 damage events since \"shot\", at t=41.2); survived: own.alive true");
        var passing = Measured.Append(Step(StepKinds.Check, Outcome.Pass)).ToList();
        Expect(Verdict.Decide(passing, 5, Array.Empty<string>(), measure: true).Outcome == Outcome.Measured, "a check that holds leaves a measurement MEASURED");
        Expect(Verdict.Decide(passing, 5, Array.Empty<string>()).Outcome == Outcome.Pass, "records in a scenario that isn't a measurement leave it PASS");
    }

    static void MeasuredFailsClosed()
    {
        Outcome Decide(StepResult extra, int steps = 5) => Verdict.Decide(Measured.Append(extra).ToList(), steps, Array.Empty<string>(), measure: true).Outcome;
        Expect(Decide(Step(StepKinds.Check, Outcome.Fail)) == Outcome.Fail, "a failed check is FAIL, records or not");
        Expect(Decide(Step(StepKinds.Require, Outcome.Inconclusive, "setup: require not met")) == Outcome.Inconclusive, "a require not met is INCONCLUSIVE setup");
        Expect(Decide(Step(StepKinds.Wait, Outcome.Inconclusive, "harness: the game exited")) == Outcome.Inconclusive, "a wait cut short is INCONCLUSIVE harness");
        Expect(Verdict.Decide(Measured, 6, Array.Empty<string>(), measure: true).Outcome == Outcome.Inconclusive, "a run that stopped early is never MEASURED");
        Expect(Verdict.Decide(Measured, 4, new[] { "the game changed the time scale from 1 to 0 at t=5 (a pause menu?)" }, measure: true).Outcome == Outcome.Inconclusive, "an outside touch outranks the records");
        var v = Verdict.Decide(Measured.Where(r => r.Kind != StepKinds.Record).ToList(), 2, Array.Empty<string>(), measure: true);
        Expect(v.Outcome == Outcome.Inconclusive, $"expected INCONCLUSIVE, got {v}");
        ExpectText(v.Reason, "setup: no record step was evaluated");
    }

    static readonly string[] Indicators = { "NoMissileIndicators." };

    static StepResult Step(string kind, Outcome o, string detail = "ok") => new(kind, kind + " step", o, 1, detail);

    static readonly StepResult[] Passing =
    {
        Step(StepKinds.Gate, Outcome.Pass), Step(CommandNames.Fly, Outcome.Pass), Step(StepKinds.Wait, Outcome.Pass),
        Step(StepKinds.Check, Outcome.Pass), Step(StepKinds.Builtin, Outcome.Pass),
    };

    static void AllPassIsPass()
    {
        var v = Verdict.Decide(Passing, 3, Array.Empty<string>());
        Expect(v.Outcome == Outcome.Pass && v.ExitCode == 0, $"expected PASS 0, got {v}");
    }

    static RunGame Exited(int code, string cause = GameExit.Itself, string? peer = null)
    {
        var game = new RunGame { Peer = peer };
        game.Stamp(new GameEnd(DateTime.UtcNow, code, cause));
        return game;
    }

    static void CrashBeforeQuit()
    {
        var game = Exited(unchecked((int)0xC0000005));
        Expect(game.Crashed == true, "the process has already exited with an access violation");
        var exit = RunGame.UnexpectedExit([game], Fixture("queue"));
        var verdict = Verdict.Decide([Step(StepKinds.Check, Outcome.Pass)], 1, [], gameExit: exit);
        ExpectText($"{verdict.Outcome} {verdict.Reason}", "Fail the game crashed with 0xC0000005 before the runner asked it to quit");
        var takeover = Step(StepKinds.Gate, Outcome.Inconclusive, Verdict.OwnerTookOver(5, "F6", "", null));
        Expect(Verdict.Decide([takeover], 1, [], gameExit: exit).Reason == takeover.Detail, "a takeover still decides the run");
    }

    static void ClosedBeforeQuit()
    {
        var game = Exited(0);
        Expect(game.Crashed == false, "the process exited cleanly");
        var verdict = Verdict.Decide([Step(StepKinds.Check, Outcome.Pass)], 1, [], gameExit: RunGame.UnexpectedExit([game], Fixture("queue")));
        ExpectText($"{verdict.Outcome} {verdict.Reason}", "Inconclusive owner: the game closed before the runner asked it to quit");
        var unknown = RunGame.UnexpectedExit([Exited(3)], Fixture("queue"));
        Expect(unknown is { Outcome: Outcome.Inconclusive } && unknown.Reason.StartsWith("harness:"), "a nonzero code alone does not prove a crash or a clean close");
    }

    static void PeerCrashDump()
    {
        var host = Exited(0, peer: "host");
        var client = Exited(0, peer: "client");
        var exit = RunGame.UnexpectedExit([host, client], Fixture("early_exit"));
        Expect(host.Crashed == false && client.Crashed == true, "only the client left a dump");
        var verdict = Verdict.Decide([Step(StepKinds.Wait, Outcome.Inconclusive, "harness: the game exited")], 2, [], gameExit: exit);
        ExpectText($"{verdict.Outcome} {verdict.Reason}", "Fail peer client crashed (Unity dump, exit code 0) before the runner asked it to quit");
        ExpectContains(RunGame.ExitLine([host, client]), "client crashed (Unity dump");
    }

    static void BareExit()
    {
        var bare = new PeerSpec("client", GroupRules.Client, GroupRules.Bare, [], []);
        var closed = RunGame.UnexpectedExit([Exited(0, peer: "client")], Fixture("queue"), [bare]);
        Expect(closed is null, "a normal disconnect is not an owner close");
        var crash = RunGame.UnexpectedExit([Exited(0, peer: "client")], Fixture("early_exit"), [bare]);
        Expect(crash?.Outcome == Outcome.Fail, "a bare peer's crash still fails the run");
    }

    static void ExplainedExit()
    {
        var client = Exited(0, peer: "client");
        var clean = RunGame.UnexpectedExit([client], Fixture("queue"));
        var framework = Verdict.FrameworkErrors(Log("[Error  :NO Agentic Framework] Quitting: the host disconnected\n"))!;
        var verdict = Verdict.Decide([Step(StepKinds.Check, Outcome.Pass), framework], 1, [], gameExit: clean);
        Expect(verdict.Reason == framework.Detail, "the framework explained why it quit");
        var group = RunGame.UnexpectedExit([client, Exited(3, peer: "host")], Fixture("queue"));
        ExpectContains(group!.Reason, "harness: peer host exited with code 3");
    }

    static void RequestedExit()
    {
        var shutdown = Exited(unchecked((int)0xC000041D), GameExit.Quit, "client");
        var killed = Exited(-1, GameExit.Killed, "host");
        Expect(RunGame.UnexpectedExit([shutdown, killed], Fixture("early_exit")) is null, "even the client's dump came after quit");
        var later = new RunGame { LaunchedUtc = DateTime.UtcNow.AddDays(1), Peer = "client", ExitCode = 0, ExitCause = GameExit.Itself };
        RunGame.UnexpectedExit([later], Fixture("early_exit"));
        Expect(later.Crashed == false, "a dump older than this launch cannot prove a crash");
    }

    static void OutsideTouchOutranksFail()
    {
        var results = Passing.Append(Step(StepKinds.Check, Outcome.Fail)).ToList();
        var v = Verdict.Decide(results, 4, new[] { "the game changed the time scale from 1 to 0 at t=9" });
        Expect(v.Outcome == Outcome.Inconclusive && v.ExitCode == 2, $"expected INCONCLUSIVE, got {v}");
        ExpectContains(v.Reason, "harness: the game changed the time scale");
    }

    static void FailOutranksInconclusive()
    {
        var results = new[]
        {
            Step(CommandNames.Fly, Outcome.Pass), Step(StepKinds.Check, Outcome.Fail, "own.alt_msl_m 2,850 (3,000 +/- 100)"),
            Step(StepKinds.Wait, Outcome.Inconclusive, "harness: the game exited"),
        };
        var v = Verdict.Decide(results, 4, Array.Empty<string>());
        Expect(v.Outcome == Outcome.Fail && v.ExitCode == 1, $"expected FAIL, got {v}");
        ExpectContains(v.Reason, "own.alt_msl_m 2,850");
    }

    static void FailWithIncompleteRestore()
    {
        var restore = new StepResult(StepKinds.Gate, Verdict.RestoreLabel, Outcome.Inconclusive, null,
            "harness: restore incomplete, the next no-agentic call retries it: 1 PlayerPrefs values differ (Volume), Missions match");
        var results = new[] { Step(CommandNames.Fly, Outcome.Pass), Step(StepKinds.Check, Outcome.Fail, "own.alt_msl_m 2,850 (3,000 +/- 100)"), restore };
        var v = Verdict.Decide(results, 2, Array.Empty<string>());
        Expect(v.Outcome == Outcome.Fail && v.ExitCode == 1, $"expected FAIL, got {v}");
        ExpectText(Verdict.RestoreProblem(results, v) ?? "", restore.Detail);
        var passed = new[] { Step(CommandNames.Fly, Outcome.Pass), Step(StepKinds.Check, Outcome.Pass), restore };
        var told = Verdict.Decide(passed, 2, Array.Empty<string>());
        Expect(told.Reason == restore.Detail && Verdict.RestoreProblem(passed, told) is null, "a restore that is the verdict's reason is not told twice");
    }

    static void NoCheckIsInconclusive()
    {
        var v = Verdict.Decide(new[] { Step(CommandNames.Fly, Outcome.Pass), Step(StepKinds.Wait, Outcome.Pass) }, 2, Array.Empty<string>());
        Expect(v.Outcome == Outcome.Inconclusive, $"expected INCONCLUSIVE, got {v}");
        ExpectText(v.Reason, "setup: no check step was evaluated");
    }

    static void EarlyStopIsInconclusive()
    {
        var v = Verdict.Decide(Passing, 5, Array.Empty<string>());
        Expect(v.Outcome == Outcome.Inconclusive, $"expected INCONCLUSIVE, got {v}");
        ExpectText(v.Reason, "harness: only 3 of 5 steps ran");
    }

    static List<(string Level, string Source, string Text)> Log(string extra = "") =>
        Verdict.ParseBepInExLog(File.ReadAllText(Fixture("clean.LogOutput.log")) + extra);

    static void GameNoiseIsClean()
    {
        var r = Verdict.LogCheck(Log(), "NO Missile Indicators", Indicators);
        Expect(r.Outcome == Outcome.Pass, $"expected PASS, got {r}");
        Expect(Verdict.FrameworkErrors(Log()) is null, "the framework logged no error");
    }

    static void SourceErrorFails()
    {
        var r = Verdict.LogCheck(Log("[Error  :NO Missile Indicators] Disabled after an error; the game is unaffected. System.InvalidOperationException: boom\n"),
            "NO Missile Indicators", Indicators);
        Expect(r.Outcome == Outcome.Fail, $"expected FAIL, got {r}");
        ExpectContains(r.Detail, "Disabled after an error");
    }

    interface IHandler<T> { void Handle(); }

    sealed class NestedPatch : IDisposable, IHandler<int[]>
    {
        void IDisposable.Dispose() { }
        void IHandler<int[]>.Handle() { }
    }
    sealed class GenericPatch<T> { }

    static void SharedNamespace()
    {
        var duplicate = System.Reflection.Assembly.Load(File.ReadAllBytes(typeof(Program).Assembly.Location)).GetType(typeof(Program).FullName!)!;
        var owners = FrameOwners.ByPlugin(new()
        {
            ["One"] = [typeof(VerdictTests), typeof(NestedPatch), typeof(GenericPatch<>), typeof(Program)],
            ["Other"] = [typeof(StoryTests), duplicate],
            ["SameDll"] = [typeof(StoryTests)]
        });
        static string Thrown(string type) => $"[Error  : Unity Log] NullReferenceException\nStack trace:\nNoAgenticFramework.Tests.{type}.LateUpdate () (at <0>:0)\n";
        var other = Verdict.ParseBepInExLog(Thrown("StoryTests"));
        Expect(Verdict.LogCheck(other, "One", owners["One"]).Outcome == Outcome.Pass, "another plugin in the same namespace");
        Expect(Verdict.LogCheck(other, "Other", owners["Other"]).Outcome == Outcome.Fail, "the declaring plugin");
        Expect(Verdict.LogCheck(other, "SameDll", owners["SameDll"]).Outcome == Outcome.Fail, "the same declaring type under a second GUID");
        Expect(Verdict.LogCheck(Log(Thrown("VerdictTests+NestedPatch")), "One", owners["One"]).Outcome == Outcome.Fail, "a nested patch");
        Expect(Verdict.LogCheck(Log(Thrown("VerdictTests+GenericPatch`1[System.Int32]")), "One", owners["One"]).Outcome == Outcome.Fail, "a generic patch");
        Expect(Verdict.LogCheck(Log(Thrown("VerdictTests+GenericPatch`1[System.Int32[]]")), "One", owners["One"]).Outcome == Outcome.Fail, "a generic patch over an array");
        var disposal = Log("[Error  : Unity Log] Exception\n  at NoAgenticFramework.Tests.VerdictTests+NestedPatch.System.IDisposable.Dispose ()\n");
        Expect(Verdict.LogCheck(disposal, "One", owners["One"]).Outcome == Outcome.Fail, "an explicit interface implementation");
        var colon = Log("[Error  : Unity Log] Exception\nNoAgenticFramework.Tests.VerdictTests+NestedPatch:Run ()\n");
        Expect(Verdict.LogCheck(colon, "One", owners["One"]).Outcome == Outcome.Fail, "a colon-separated Unity frame");
        var caught = Log("[Error  : Unity Log] Exception\n  at NoAgenticFramework.Tests.VerdictTests+NestedPatch.Run ()\nStack trace:\nGame.Logger.Log ()\n");
        Expect(Verdict.LogCheck(caught, "One", owners["One"]).Outcome == Outcome.Fail, "a caught exception before the logging stack");
        foreach (string call in new[] { "Run()", "Run ()" })
        {
            var description = Log($"[Error  : Unity Log] Could not load patch:\nNoAgenticFramework.Tests.VerdictTests+NestedPatch:{call}\nStack trace:\nGame.Loader.Load ()\n");
            Expect(Verdict.LogCheck(description, "One", owners["One"]).Outcome == Outcome.Pass, "a method named in a multiline message is not a stack frame");
        }
        var captured = Log("[Error  : Unity Log] Exception\nNoAgenticFramework.Tests.VerdictTests+NestedPatch:Run ()\nStack trace:\nGame.Logger:Log ()\n");
        Expect(Verdict.LogCheck(captured, "One", owners["One"]).Outcome == Outcome.Fail, "a captured Unity frame before the logging stack");
        var headerless = Log("[Error  : Unity Log] Could not load patch:\nNoAgenticFramework.Tests.VerdictTests+NestedPatch:Run()\n");
        Expect(Verdict.LogCheck(headerless, "One", owners["One"]).Outcome == Outcome.Pass, "a method named in a headerless message");
        foreach (string detail in new[] { " invalid value (1)", "invalid value (1)", "Failure(1)" })
        {
            foreach (string stack in new[] { "", "Stack trace:\nGame.Other.Update ()\n" })
            {
                var message = Log($"[Error  : Unity Log] \nNoAgenticFramework.Tests.Program:{detail}\n{stack}");
                Expect(Verdict.LogCheck(message, "One", ["NoAgenticFramework.Tests.Program"]).Outcome == Outcome.Pass, $"a message is not a frame: {detail}");
            }
        }
        var arrayHandler = Log("[Error  : Unity Log] Exception\n  at NoAgenticFramework.Tests.VerdictTests+NestedPatch.NoAgenticFramework.Tests.VerdictTests.IHandler<System.Int32[]>.Handle ()\n");
        Expect(Verdict.LogCheck(arrayHandler, "One", owners["One"]).Outcome == Outcome.Fail, "an explicit interface with an array argument");
        Expect(Verdict.LogCheck(Log(Thrown("VerdictTests.Child")), "One", owners["One"]).Outcome == Outcome.Pass, "a namespace named like a type");
        var ambiguous = Verdict.ParseBepInExLog(Thrown("Program"));
        foreach (var plugin in owners)
            Expect(Verdict.LogCheck(ambiguous, plugin.Key, plugin.Value).Outcome == Outcome.Pass, "neither plugin owns a shared type");
        var loaded = owners.Select(p => (p.Key, p.Value)).ToList();
        ExpectText(Verdict.Noise(ambiguous, [], loaded, []).Single().Source, "Unity Log");
        ExpectText(Verdict.Noise(other, [], loaded, []).Single().Source, "Other");
    }

    /// <summary>The prefixes the plugin reports for a mod with its plugin class in MyMod.Core, a HUD in MyMod.Hud and a global type.</summary>
    static void FramesOutsideThePluginNamespace()
    {
        var prefixes = new[] { "MyMod.Core.", "MyMod.Hud.", "Arrow." };
        static string Thrown(string frame) => $"[Error  : Unity Log] NullReferenceException\nStack trace:\n{frame} (at <0a1b2c3d>:0)\n";
        Expect(Verdict.LogCheck(Log(Thrown("Arrow.LateUpdate ()")), "My Mod", prefixes).Outcome == Outcome.Fail, "a frame in a global type");
        Expect(Verdict.LogCheck(Log(Thrown("MyMod.Hud.Marker.Draw ()")), "My Mod", prefixes).Outcome == Outcome.Fail, "a frame in a sibling namespace");
        Expect(Verdict.LogCheck(Log(Thrown("ArrowLayer.LateUpdate ()")), "My Mod", prefixes).Outcome == Outcome.Pass, "a game type whose name starts the same");
        Expect(Verdict.LogCheck(Log("[Error  : Unity Log] NullReferenceException in SlowUpdate\n  at MyMod.Hud.Marker.Draw () [0x00101] in <0a1b2c3d>:0\n"), "My Mod", prefixes)
            .Outcome == Outcome.Fail, "a caught exception the game logs, its frames .NET-style");
    }

    const string Fault = "[Error  :NO Missile Indicators] Injected fault: guidance threw\n";

    static readonly ExpectedError[] FaultExpected = { new("NO Missile Indicators", "Injected fault", 1) };

    const string Inert = "[Error :NO Missile Indicators] INERT\n";
    const string Retracted = "[Info :NO Missile Indicators] RETRACTED\n";

    static void Startup(string lines, Outcome outcome, bool requireFault = false)
    {
        var log = Log(lines);
        const string source = "NO Missile Indicators";
        var expected = new List<ExpectedError> { new(source, "INERT", 0, "RETRACTED") };
        if (requireFault)
        {
            expected.AddRange(FaultExpected);
        }

        var results = Passing.Append(Verdict.LogCheck(log, source, Indicators, expected))
            .Concat(Verdict.ExpectedErrors(log, source, Indicators, expected, judged: true)).ToList();
        var verdict = Verdict.Decide(results, 3, Array.Empty<string>());
        Expect(verdict.Outcome == outcome, $"expected {outcome}, got {verdict}");
    }

    static void ExpectedErrorIsExcused()
    {
        var excused = Verdict.LogCheck(Log(Fault), "NO Missile Indicators", Indicators, FaultExpected);
        Expect(excused.Outcome == Outcome.Pass, $"expected PASS, got {excused}");
        ExpectText(excused.Detail, "0 lines besides 1 expected");
        var other = Verdict.LogCheck(Log(Fault + "[Error  :NO Missile Indicators] Disabled after an error\n"), "NO Missile Indicators", Indicators, FaultExpected);
        Expect(other.Outcome == Outcome.Fail, $"expected FAIL, got {other}");
        ExpectText(other.Detail, "1 error line besides 1 expected, first: [Error NO Missile Indicators] Disabled after an error");
        Expect(Verdict.LogCheck(Log(Fault), "NO Missile Indicators", Indicators, new[] { new ExpectedError("Other Mod", "Injected fault", 1) }).Outcome == Outcome.Fail,
            "an expected error from another plugin excuses nothing here");
    }

    static void ExpectedErrorMissFails()
    {
        var seen = Verdict.ExpectedErrors(Log(Fault + Fault), "NO Missile Indicators", Indicators, FaultExpected, judged: true).Single();
        Expect(seen is { Kind: StepKinds.Expected, Outcome: Outcome.Pass }, $"expected PASS, got {seen}");
        ExpectText($"{seen.Label}  {seen.Detail}", "error from NO Missile Indicators containing \"Injected fault\"  2 lines, at least 1 expected");

        var missed = Verdict.ExpectedErrors(Log(Fault), "NO Missile Indicators", Indicators, new[] { new ExpectedError("NO Missile Indicators", "Injected fault", 2) }, judged: true).Single();
        Expect(missed.Outcome == Outcome.Fail, $"expected FAIL, got {missed}");
        ExpectText(missed.Detail, "1 line, at least 2 expected");
        var verdict = Verdict.Decide(Passing.Append(Verdict.LogCheck(Log(Fault), "NO Missile Indicators", Indicators, FaultExpected)).Append(missed).ToList(), 3, Array.Empty<string>());
        Expect(verdict.Outcome == Outcome.Fail, $"expected FAIL, got {verdict}");
        ExpectText(verdict.Reason, "expected error from NO Missile Indicators containing \"Injected fault\": 1 line, at least 2 expected");

        var none = Verdict.ExpectedErrors(Log(), "NO Missile Indicators", Indicators, FaultExpected, judged: true).Single();
        ExpectText($"{none.Outcome} {none.Detail}", "Fail 0 lines, at least 1 expected");
        var prefixes = new[] { "MyMod." };
        var thrown = Verdict.ExpectedErrors(Log("[Error  : Unity Log] NullReferenceException: injected\nStack trace:\nMyMod.Guidance.Seek () (at <0>:0)\n"), "My Mod", prefixes,
            new[] { new ExpectedError("My Mod", "MyMod.Guidance.Seek", 1) }, judged: true).Single();
        Expect(thrown.Outcome == Outcome.Pass, $"a Unity exception with the plugin's frame matches by its stack trace, got {thrown}");
        Expect(!Verdict.ExpectedErrors(Log(Fault), "Other Mod", prefixes, FaultExpected, judged: true).Any(), "another source's log check reports none of them");
    }

    static void ExpectedErrorUnjudgedAfterStop()
    {
        var stopped = Passing.Take(2).Append(Step(StepKinds.Require, Outcome.Inconclusive, "setup: own.alive false")).ToList();
        Expect(!Verdict.JudgesExpectedErrors(stopped, 5), "a failed require stops the run before the fault");
        var stalled = Passing.Append(Step(StepKinds.Wait, Outcome.Inconclusive, "setup: not met within 30 s")).ToList();
        Expect(!Verdict.JudgesExpectedErrors(stalled, 4), "a last wait that stalled leaves the run undecided");
        Expect(!Verdict.JudgesExpectedErrors(Passing, 5), "a run that stopped with no step's result");
        var refused = new[] { new StepResult(StepKinds.Gate, "ready", Outcome.Inconclusive, 1, "setup: expected_errors source \"My Mod\" is no plugin under test") };
        Expect(!Verdict.JudgesExpectedErrors(refused, 0), "a launch, with no steps, whose ready gate refused it");
        Expect(Verdict.JudgesExpectedErrors(Passing.Append(Step(StepKinds.Check, Outcome.Fail, "own.alt_msl_m 2,850")).ToList(), 4), "a run that ran every step, a failed check included");

        var unjudged = Verdict.ExpectedErrors(Log(), "NO Missile Indicators", Indicators, FaultExpected, judged: false).Single();
        ExpectText($"{unjudged.Outcome} {unjudged.Detail}", "Inconclusive not judged, as the run stopped, stalled or logged a framework error: 0 lines, at least 1 expected");
        ExpectText(Verdict.Decide(stopped.Append(unjudged).ToList(), 5, Array.Empty<string>()).Reason, "setup: own.alive false");
        var startup = new[] { new ExpectedError("NO Missile Indicators", "INERT", 0, "RETRACTED") };
        var pending = Verdict.ExpectedErrors(Log(Inert), "NO Missile Indicators", Indicators, startup, judged: false).Single();
        Expect(pending.Outcome == Outcome.Inconclusive, $"a stop before retraction leaves the pair unjudged, got {pending}");
        var duplicate = Verdict.ExpectedErrors(Log(Inert + Inert), "NO Missile Indicators", Indicators, startup, judged: false).Single();
        Expect(duplicate.Outcome == Outcome.Fail, $"a later retraction cannot excuse two errors, got {duplicate}");
        ExpectText(Verdict.Decide(Passing.Append(unjudged).ToList(), 5, Array.Empty<string>()).Reason, "harness: only 3 of 5 steps ran");
        var failed = Verdict.Decide(Passing.Take(2).Append(Step(StepKinds.Check, Outcome.Fail, "own.alt_msl_m 2,850")).Append(unjudged).ToList(), 5, Array.Empty<string>());
        Expect(failed.Outcome == Outcome.Fail, $"a failed check still decides the run, got {failed}");
    }

    static void ExpectedErrorLogJudging()
    {
        var fixture = new[] { ("NO Agentic Fixture", "com.baanish.nuclearoption.agenticfixture", new[] { "NoAgenticFixture." }) };
        var expected = new[] { new ExpectedError("NO Agentic Fixture", "Fixture injected fault", 1) };
        var results = new List<StepResult>();
        RunEnding.JudgeLogs(Fixture("expected_errors/framework_error"), fixture, fixture, expected, judged: true, results.Add);
        ExpectText(string.Join(" | ", results.Select(r => $"{r.Kind} {r.Outcome} {r.Detail}")),
            "builtin Pass 0 lines | expected Inconclusive not judged, as the run stopped, stalled or logged a framework error: 0 lines, at least 1 expected"
            + " | builtin Inconclusive harness: the framework logged 1 error line, first: [Error NO Agentic Framework] Fly released after an error: System.NullReferenceException");

        var missing = new List<StepResult>();
        RunEnding.JudgeLogs(Fixture("queue"), fixture, fixture, expected, judged: true, missing.Add);
        ExpectText(string.Join(" | ", missing.Select(r => $"{r.Kind} {r.Outcome} {r.Detail}")), "gate Inconclusive harness: the run has no LogOutput.log to count its expected errors in");
        ExpectText(Verdict.Decide(Passing.Concat(missing).ToList(), 3, Array.Empty<string>()).Reason, "harness: the run has no LogOutput.log to count its expected errors in");
        Expect(Verdict.Decide(Passing.Append(Step(StepKinds.Check, Outcome.Fail, "own.alt_msl_m 2,850")).Concat(missing).ToList(), 4, Array.Empty<string>()).Outcome == Outcome.Fail,
            "a failed check still decides the run");
        var untested = new List<StepResult>();
        RunEnding.JudgeLogs(Fixture("queue"), fixture, fixture, new[] { new ExpectedError("Other Mod", "boom", 1) }, judged: true, untested.Add);
        Expect(untested.Single().Label == "log", "an expected error for another plugin does not need counting here");
    }

    static void PeerLog()
    {
        var peer = new RunPeer(new PeerSpec("client", GroupRules.Client, "clean", [], []), Fixture("queue"));
        Expect(!peer.NeedsLog, "a client never launched after the host's refusal has no log to check");
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        peer.Game = process;
        Expect(peer.NeedsLog, "a launched client needs its log even before the ready gate");
        var bare = new RunPeer(peer.Spec with { Tier = GroupRules.Bare }, Fixture("queue")) { Game = process };
        Expect(!bare.NeedsLog, "the bare client runs no framework");
    }

    static void MissingLog()
    {
        var fixture = new[] { ("NO Agentic Fixture", "com.baanish.nuclearoption.agenticfixture", new[] { "NoAgenticFixture." }) };
        foreach (bool testingPlugin in new[] { true, false })
        {
            var results = new List<StepResult> { Step(StepKinds.Check, Outcome.Pass) };
            RunEnding.JudgeLogs(Fixture("queue"), testingPlugin ? fixture : [], fixture, [], judged: true, results.Add);
            var verdict = Verdict.Decide(results, 1, []);
            ExpectText($"{verdict.Outcome} {verdict.Reason}", "Inconclusive harness: the run has no LogOutput.log for the built-in log checks");
            Expect(results.Last().Kind == StepKinds.Gate, "the missing log is a gate, not a framework error");
            results[0] = Step(StepKinds.Check, Outcome.Fail);
            Expect(Verdict.Decide(results, 1, []).Outcome == Outcome.Fail, "the failed check still decides the run");
        }
    }

    /// <summary>
    /// Two plugins named Radar Tweaks, one under test: BepInEx logs both under that name, so the error the other one logged
    /// is the under-test plugin's only when the name is its alone. A Unity exception is still credited by stack frame.
    /// </summary>
    static void SharedLogNameIsUncredited()
    {
        var tested = ("Radar Tweaks", "com.example.radartweaks", new[] { "RadarTweaks." });
        var loaded = new[] { tested, ("Radar Tweaks", "com.other.radartweaks", new[] { "OtherRadar." }), (Protocol.PluginName, Protocol.PluginGuid, Verdict.FrameworkPrefixes) };
        var shared = new List<StepResult>();
        var noise = RunEnding.JudgeLogs(Fixture("shared_name"), new[] { tested }, loaded, Array.Empty<ExpectedError>(), judged: true, shared.Add);
        var check = shared.Single();
        ExpectText($"{check.Label} | {check.Outcome} {check.Detail}", "no errors from Radar Tweaks (com.example.radartweaks) | Inconclusive setup: 1 error line under \"Radar Tweaks\", "
            + "the name of loaded plugins com.example.radartweaks, com.other.radartweaks, so none is credited to com.example.radartweaks; first: [Error Radar Tweaks] Could not read radar_presets.json");
        Expect(noise.Count == 0, "the uncredited line is told by the log check, not again as noise");
        ExpectText(Verdict.Decide(Passing.Append(check).ToList(), 3, Array.Empty<string>()).Reason, check.Detail);
        Expect(Verdict.Decide(Passing.Append(Step(StepKinds.Check, Outcome.Fail, "own.alt_msl_m 2,850")).Append(check).ToList(), 4, Array.Empty<string>()).Outcome == Outcome.Fail,
            "a failed check still decides the run");

        var alone = new List<StepResult>();
        RunEnding.JudgeLogs(Fixture("shared_name"), new[] { tested }, new[] { tested }, Array.Empty<ExpectedError>(), judged: true, alone.Add);
        ExpectText(string.Join(" | ", alone.Select(r => $"{r.Label} {r.Outcome}")), "no errors from Radar Tweaks Fail");

        string log = File.ReadAllText(Path.Combine(Fixture("shared_name"), Runs.LogOutput)) + "[Error  : Unity Log] NullReferenceException\nStack trace:\nRadarTweaks.Sweep.Update () (at <0>:0)\n";
        var thrown = Verdict.LogCheck(Verdict.ParseBepInExLog(log), tested.Item1, tested.Item3, null, tested.Item2, Verdict.Namesakes(loaded, tested.Item1));
        ExpectText($"{thrown.Outcome} {thrown.Detail}", "Fail 1 error line, first: [Error Unity Log] NullReferenceException");
        var unityNamed = Verdict.LogCheck(Verdict.ParseBepInExLog(log), "Unity Log", tested.Item3, null, tested.Item2, new[] { "com.a", "com.b" });
        ExpectText($"{unityNamed.Outcome} {unityNamed.Detail}", "Fail 1 error line, first: [Error Unity Log] NullReferenceException");

        var counted = new List<StepResult>();
        RunEnding.JudgeLogs(Fixture("shared_name"), new[] { tested }, loaded, new[] { new ExpectedError("Radar Tweaks", "Could not read", 1) }, judged: false, counted.Add);
        ExpectText(string.Join(" | ", counted.Where(r => r.Kind == StepKinds.Expected).Select(r => $"{r.Outcome} {r.Detail}")),
            "Inconclusive not judged, as the run stopped, stalled or logged a framework error: 0 lines, at least 1 expected");
        ExpectText(string.Join(", ", Verdict.Namesakes(loaded.Append(("Radar Tweaks ", "com.third.radartweaks", new[] { "Third." })), "Radar Tweaks")),
            "com.example.radartweaks, com.other.radartweaks, com.third.radartweaks");
    }

    static void FrameworkErrorIsHarness()
    {
        var r = Verdict.FrameworkErrors(Log("[Error  :NO Agentic Framework] Fly released after an error: System.NullReferenceException\n  at NoAgenticFramework.Fly.FixedUpdatePrefix ()\n"));
        Expect(r is { Outcome: Outcome.Inconclusive }, $"expected INCONCLUSIVE, got {r}");
        ExpectContains(r!.Detail, "harness: the framework logged 1 error line, first: [Error NO Agentic Framework] Fly released after an error");
        var thrown = Verdict.FrameworkErrors(Log("[Error  : Unity Log] NullReferenceException\nStack trace:\nNoAgenticFramework.Plugin.Update () (at <0>:0)\n"));
        Expect(thrown is { Outcome: Outcome.Inconclusive }, "a throw in the plugin's Update, logged by Unity");
    }

    /// <summary>Fly drops out after an error, so the check that then fails, or the wait that stalls, says nothing about the mod.</summary>
    static void FrameworkErrorOutranksFail()
    {
        var framework = Verdict.FrameworkErrors(Log("[Error  :NO Agentic Framework] Fly released after an error: System.NullReferenceException\n"))!;
        var failed = Verdict.Decide(Passing.Append(Step(StepKinds.Check, Outcome.Fail, "own.alt_msl_m 2,850 (3,000 +/- 100)")).Append(framework).ToList(), 4, Array.Empty<string>());
        Expect(failed.Outcome == Outcome.Inconclusive && failed.ExitCode == 2, $"expected INCONCLUSIVE, got {failed}");
        ExpectContains(failed.Reason, "harness: the framework logged");
        var stalled = Verdict.Decide(new[] { Step(StepKinds.Wait, Outcome.Inconclusive, "setup: not met within 30 s"), framework }, 3, Array.Empty<string>());
        ExpectContains(stalled.Reason, "harness: the framework logged");
        var peer = Verdict.Decide(Passing.Append(Step(StepKinds.Check, Outcome.Fail, "own.alt_msl_m 2,850")).Append(framework with { Label = "host: " + framework.Label }).ToList(), 4, Array.Empty<string>());
        ExpectContains(peer.Reason, "harness: the framework logged");
    }

    /// <summary>
    /// A mirror run's errors, shaped as in 20261001-162903-smoke: NO_Tactitools' patch failure (thrown in its Awake, through
    /// HarmonyLib) twice, NoWingmen's quit error (first frame the game's), a mod logging an error itself, the game's own
    /// exception, and errors judged elsewhere: the mod under test's thrown frame and the framework's error.
    /// </summary>
    static void OtherModErrorsAreNoise()
    {
        const string patch = "[Error  : Unity Log] ArgumentException: Undefined target method for patch method static void NO_Tactitools.Core.Patch::Prefix()\nStack trace:\n"
            + "HarmonyLib.PatchClassProcessor.Patch () (at <4>:0)\nNO_Tactitools.Core.Plugin.Awake () (at <8>:0)\n";
        var log = Log(patch + patch
            + "[Error  : Unity Log] \nNullReferenceException\nStack trace:\nVirtualMFD.SetupButtons () (at <6>:0)\nNoWingmen.Mfd.WingScreen.Dispose () (at <8>:0)\n"
            + "[Error  :NVG Config] Could not read the config\n"
            + "[Error  : Unity Log] NullReferenceException\nStack trace:\nNoMissileIndicators.Plugin.LateUpdate () (at <0>:0)\n"
            + "[Error  :NO Agentic Framework] Fly released after an error\n"
            + "[Error  :NO Missile Indicators] Disabled after an error\n");
        var loaded = new List<(string, string[])> { ("NO_Tactitools", new[] { "NO_Tactitools.Core." }), ("NoWingmen", new[] { "NoWingmen.", "NoWingmen.Mfd." }) };
        var noise = Verdict.Noise(log, new List<(string, string[])> { ("NO Missile Indicators", Indicators) }, loaded);
        ExpectText(string.Join(" | ", noise.Select(n => $"{n.Count}x {n.Source}: {n.Text}")),
            "1x Unity Log: NullReferenceException in SlowUpdate: System.NullReferenceException: Object reference not set to an instance of an object"
            + " | 1x Unity Log: Leak warning: NuclearOption.Jobs.JobsAllocator`1[System.Int32] still allocated when sorting: 33 / 256"
            + " | 2x NO_Tactitools: ArgumentException: Undefined target method for patch method static void NO_Tactitools.Core.Patch::Prefix()"
            + " | 1x NoWingmen: NullReferenceException | 1x NVG Config: Could not read the config");
    }

    static TraceRecord Scale(double t, string by) =>
        Record(RecordKinds.Event, t, (RecordFields.Name, EventNames.TimeScale), (RecordFields.From, 1.0), (RecordFields.To, 0.0), (RecordFields.By, by));

    static void AgenticPauseIsNotOutside()
    {
        Expect(Verdict.OutsideTouches(new[] { Scale(5, EventNames.ByAgentic) }, 0, 10).Count == 0, "a time step's own pause");
        var touches = Verdict.OutsideTouches(new[] { Scale(5, EventNames.ByGame), Scale(12, EventNames.ByGame) }, 0, 10);
        ExpectText(string.Join(" | ", touches), "the game changed the time scale from 1 to 0 at t=5 (a pause menu?)");
    }

    static TraceRecord Restart(bool accepted) => Record(RecordKinds.Command, 6, (RecordFields.Name, CommandNames.Restart), ("reply.ok", accepted));

    static TraceRecord Event(double t, string name, params (string, object)[] fields) =>
        Record(RecordKinds.Event, t, new[] { (RecordFields.Name, (object)name) }.Concat(fields).ToArray());

    /// <summary>A restart's own pause and resume fall between its accepted command and mission_ready; anything else the game writes is an outside touch, and a key or mouse press never is.</summary>
    static void RestartAndHumanInput()
    {
        var restart = new[] { Restart(true), Scale(6, EventNames.ByGame), Scale(6, EventNames.ByGame), Event(6, EventNames.MissionReady), Scale(8, EventNames.ByGame) };
        ExpectText(string.Join(" | ", Verdict.OutsideTouches(restart, 0, 10)), "the game changed the time scale from 1 to 0 at t=8 (a pause menu?)");
        ExpectText(Verdict.OutsideTouches(new[] { Restart(false), Scale(6, EventNames.ByGame) }, 0, 10).Single(), "the game changed the time scale from 1 to 0 at t=6 (a pause menu?)");

        var pressed = new[] { Event(0.5, EventNames.HumanInput, (EventFields.Device, EventFields.Mouse)), Event(5, EventNames.HumanInput, (EventFields.Device, EventFields.Key)) };
        Expect(Verdict.OutsideTouches(pressed, 3, 10).Count == 0, "a press inside the steps' window is the owner's, held off the aircraft by the input lock");
    }

    static void EndScreenPause()
    {
        var ended = new[] { Event(4, EventNames.MissionEnd, (EventFields.Resolution, EventFields.Victory), (EventFields.MissionTimeS, 120.5)), Scale(5, EventNames.ByGame) };
        Expect(Verdict.OutsideTouches(ended, 0, 10).Count == 0, "the end screen's pause");
        ExpectText(Verdict.OutsideTouches(ended.Append(Scale(6, EventNames.ByGame)).ToArray(), 0, 10).Single(), "the game changed the time scale from 1 to 0 at t=6 (a pause menu?)");
        var restarted = ended.Append(Event(7, EventNames.MissionReady)).Append(Scale(8, EventNames.ByGame)).ToArray();
        ExpectText(Verdict.OutsideTouches(restarted, 0, 10).Single(), "the game changed the time scale from 1 to 0 at t=8 (a pause menu?)");
    }

    static void ShotDownDuringCheck()
    {
        Verdict Run(string path, int loss = 3, bool measure = false, double within = 1)
        {
            var results = InterpreterTests.RunBatch($$"""
                { "check": { "path": "{{path}}", "eq": true }, "within": {{Format.Number(within)}}, "label": "indicator" }
                """, (n, t) =>
            {
                var sample = Record(RecordKinds.Sample, t, (path, false));
                return n == loss ? [Event(t, EventNames.Destroyed), sample] : [sample];
            }, measure);
            return Verdict.Decide(results, 1, [], measure);
        }

        var interrupted = Run("map_open");
        ExpectText($"{interrupted.Outcome} {interrupted.Reason}", "Inconclusive setup: player aircraft destroyed at t=0.3 during check indicator");
        Expect(Run("own.alive").Outcome == Outcome.Fail, "an explicit survival check still fails");
        Expect(Run("map_open", measure: true).Outcome == Outcome.Fail, "checks in measurements still fail");
        Expect(Run("map_open", loss: 20).Outcome == Outcome.Fail, "a later loss in the same trace read cannot excuse a failure");
        Expect(Run("map_open", loss: 10, within: 0.95).Outcome == Outcome.Fail, "a loss after the deadline but at the deciding sample cannot excuse a failure");
        var afterLoss = InterpreterTests.RunBatch("""
            { "check": { "path": "map_open", "eq": false } },
            { "check": { "path": "map_open", "eq": true } }
            """, (n, t) =>
        {
            var sample = Record(RecordKinds.Sample, t, ("map_open", false));
            return n == 1 ? [sample, Event(t, EventNames.Destroyed)] : [sample];
        });
        ExpectText(string.Join(", ", afterLoss.Select(r => r.Outcome)), "Pass, Fail");
        var lateEvent = InterpreterTests.RunBatch("""
            { "check": { "path": "map_open", "eq": true }, "within": 4 },
            { "check": { "path": "map_open", "eq": true } }
            """, (n, t) =>
        {
            var sample = Record(RecordKinds.Sample, t, ("map_open", n == 30));
            return n == 31 ? [Event(3, EventNames.Eject), sample] : [sample];
        });
        ExpectText(string.Join(", ", lateEvent.Select(r => r.Outcome)), "Pass, Fail");
        var afterSample = InterpreterTests.RunBatch("""
            { "check": { "path": "map_open", "eq": true } }
            """, (_, t) => [Record(RecordKinds.Sample, t, ("map_open", false)), Event(t, EventNames.Eject)]);
        Expect(afterSample.Single().Outcome == Outcome.Fail, "an eject after the deciding sample cannot excuse the failure");
        foreach (string name in new[] { EventNames.Destroyed, EventNames.Eject })
        {
            var survival = new NotCondition(new EventCondition { Name = name });
            Expect(Verdict.InterruptedCheck(survival, "survival", [Event(1, name)]) is null, $"not {name} explicitly checks survival");
        }
    }

    static void PlayerLoss()
    {
        var failed = new StepResult(StepKinds.Check, "S1 fires", Outcome.Fail, 88.35, "no event");
        var refused = new StepResult(CommandNames.Act, "eject=true", Outcome.Inconclusive, 88.45, "setup: act refused");
        var passed = new StepResult(StepKinds.Wait, "level", Outcome.Pass, 20, "ok");
        var shotDown = new List<TraceRecord> { Event(1, EventNames.MissionReady), Event(43.59, EventNames.Destroyed) };
        ExpectText(Verdict.PlayerLoss(new[] { passed, failed, refused }, shotDown) ?? "", "player aircraft destroyed at t=43.59, during the step from t=20 to t=88.35 that did not pass");
        var shotFirst = new List<TraceRecord> { Event(1, EventNames.MissionReady), Event(12.5, EventNames.Destroyed) };
        ExpectText(Verdict.PlayerLoss(new[] { passed, failed, refused }, shotFirst) ?? "", "player aircraft destroyed at t=12.5, before the step that began at t=20 and did not pass");
        Expect(Verdict.PlayerLoss(new[] { passed }, shotDown) is null, "nothing to explain on a pass");

        Expect(Verdict.PlayerLoss(new[] { failed }, shotDown.Append(Event(50, EventNames.Respawned)).ToList()) is null, "respawn clears earlier loss");
        var restarted = shotDown.Append(Event(50, EventNames.MissionReady)).ToList();
        Expect(Verdict.PlayerLoss(new[] { failed }, restarted) is null, "a restart after the loss brings a fresh aircraft");

        var early = new StepResult(StepKinds.Check, "early", Outcome.Fail, 10, "no");
        var ejected = new List<TraceRecord> { Event(30, EventNames.Eject) };
        ExpectText(Verdict.PlayerLoss(new[] { failed }, ejected) ?? "", "player ejected at t=30, during the step from t=0 to t=88.35 that did not pass");
        Expect(Verdict.PlayerLoss(new[] { early, failed, refused }, ejected) is null, "a FAIL taken before the loss decides the verdict, and a later loss never explains it away");
        var builtin = new StepResult(StepKinds.Builtin, "no errors from the mod", Outcome.Fail, null, "1 line");
        Expect(Verdict.PlayerLoss(new[] { builtin, refused }, ejected) is null, "a builtin log check's FAIL is the mod's, whatever came after");
    }
}
