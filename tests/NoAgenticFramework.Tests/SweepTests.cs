using System.Text.Json;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>
/// The mod cost sweep: its plan, its order, and the cost math on a real war sweep (Fixtures/sweep: its sweep file, the runs it
/// recorded, and one baseline run's frames and perf trace lines with its PresentMon CSV). The pinned figures were computed
/// independently from the same runs.
/// </summary>
internal static class SweepTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("a sweep mod loads its dependencies' plugins with its own and is costed over the mod loading exactly them, or over a condition added for the set", Dependencies),
        ("a sweep file refuses an unknown or circular dependency, a repeated or reserved name, an empty plugins list and the live tier", Refusals),
        ("a sweep runs a baseline first, after every baseline_every condition runs and last", Order),
        ("a sweep stops before its next run once its folder holds a stop file, and goes on without one", Stop),
        ("a flown entry's aircraft replaces the header aircraft in each own.type require that named it, except between a hangar step that presses Fly and a restart", FlownRequire),
        ("a sweep refuses a scenario with no labelled perf after another perf, and no slices step, before launching, and names a scenario file of any name without its extension", NoMeasurement),
        ("a sweep rejects duplicate scenario fields before replacing plugins", DuplicateFields),
        ("a run's baseline is interpolated between the baselines around it, and is the nearest one outside them", Interpolation),
        ("the war sweep's noise is the population SD of each baseline against the others' interpolation", Noise),
        ("the war sweep's mods change over their dependency sets, with bands scaled by both run counts", Deltas),
        ("a frame time change reads as baseline, mod and change in FPS, its FPS band leaving exactly when the frame time band does", Fps),
        ("the war sweep's report leads each mod with FPS, ranks the biggest drop first and reads a change inside the band as no measurable cost", Report),
        ("a war run's perf windows come from its trace, and PresentMon's frames line up with their frame counts or give no figures", PresentMonWindows),
        ("a crash during the last slices step keeps the finished window out of sweep figures", InterruptedSlices),
        ("a crash after the last perf window cannot turn an invalidated run into a measurement", CrashedSweep),
        ("a sweep run keeps each record from its verdict.json by label, the first reading of a repeated label, null when it read nothing, and skips a reading of no number such as a perf window's figures", RunRecords),
        ("the report lists each record per condition after the cost table: the mean over counted runs, the lowest and highest when several read it, and what is missing", ReportRecords),
    };

    static SweepPlan War => Sweep.Load(Fixture(Path.Combine("sweep", "war.sweep.jsonc")), Templates);

    static void CrashedSweep()
    {
        var game = new RunGame { ExitCause = GameExit.Itself, ExitCode = unchecked((int)0xC0000005) };
        string folder = Fixture("sweep/20261130-111701-baseline");
        var verdict = Verdict.Decide([], 0, ["the game changed the time scale"], gameExit: RunGame.UnexpectedExit([game], folder));
        var run = Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, folder, verdict, null);
        Expect(run.Windows.Count > 0 && run.Verdict == "FAIL", "the crash remains the reason for failure after the windows finished");
        Expect(!run.Measured, "a crash must not make the affected frames count");
    }

    static void InterruptedSlices()
    {
        var run = Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, Fixture("sweep/interrupted"), new Verdict(Outcome.Fail, "the game crashed"), null);
        Expect(run.Windows.Count == 1 && run.NotRun == 0 && !run.Contaminated, "the last step started and finished one window");
        Expect(!run.Measured, "the interrupted step did not finish all its windows");
    }

    static List<SweepRun> WarRuns => JsonSerializer.Deserialize<List<SweepRun>>(File.ReadAllText(Fixture(Path.Combine("sweep", "war.sweep.json"))), Runs.Json)!;

    static SweepPlan Plan(string mods, string header = "") => Sweep.Parse($"{{ {header} \"mods\": [{mods}] }}", Path.GetTempPath(), "test", Templates);

    static void Near(double actual, double expected, string what) => Expect(Math.Abs(actual - expected) < 1e-9, $"{what}: expected {expected}, got {actual}");

    static void Dependencies()
    {
        var plan = Plan("""
            { "name": "cm", "plugins": ["installed:cm"] },
            { "name": "nap", "plugins": ["installed:nap"], "deps": ["cm"] },
            { "name": "tools", "plugins": ["installed:tools"], "deps": ["nap"] },
            { "name": "jet@flown", "plugins": ["installed:jet"], "deps": ["cm"], "aircraft": "Jet1" },
            { "name": "voice", "plugins": ["installed:voice"], "deps": ["cm", "jet@flown"] },
            { "name": "bird@flown", "plugins": ["installed:bird"], "aircraft": "Bird1" },
            { "name": "solo", "plugins": ["installed:solo"], "deps": ["bird@flown"] }
            """);
        string Row(SweepCondition c) => $"{c.Name}: {string.Join(" ", c.Plugins)} over {c.Over ?? "-"}{(c.Aircraft is null ? "" : " flying " + c.Aircraft)}";
        ExpectText(string.Join("\n", plan.Conditions.Select(Row)), string.Join("\n",
            "baseline:  over -",
            "cm: installed:cm over -",
            "nap: installed:cm installed:nap over cm",
            "tools: installed:cm installed:nap installed:tools over nap",
            "jet@flown: installed:cm installed:jet over cm flying Jet1",
            "voice: installed:cm installed:jet installed:voice over +cm+jet@flown",
            "bird@flown: installed:bird over - flying Bird1",
            "solo: installed:bird installed:solo over +bird@flown",
            "+cm+jet@flown: installed:cm installed:jet over -",
            "+bird@flown: installed:bird over -"));
        ExpectText(Path.GetFileName(War.Scenario), "war" + ScenarioFile.Extension);
        ExpectText(War.Conditions.Single(c => c.Name == "NO_Tactitools").Over!, "no-autopilot-mod");
    }

    static void FlownRequire()
    {
        var plan = Plan("""{ "name": "a", "plugins": ["installed:a"] }""", $"\"scenario\": {JsonSerializer.Serialize(Fixture(Path.Combine("sweep", "flown.jsonc")))},");
        var flown = Sweep.Scenario(plan, new SweepCondition("jet@flown", [], "PB22Trident", null), Templates, null);
        IEnumerable<FieldCondition> Fields(Condition? c) => c switch
        {
            FieldCondition f => [f],
            AllCondition all => all.Parts.SelectMany(Fields),
            AnyCondition any => any.Parts.SelectMany(Fields),
            _ => [],
        };
        string Types(Scenario s) => string.Join(" ", s.Steps.Where(st => st.Kind == StepKinds.Require).SelectMany(st => Fields(st.Condition)).Where(f => f.Path == "own.type").Select(f => f.Value));
        ExpectText(Types(flown), "PB22Trident PB22Trident PB22Trident Fighter1 PB22Trident Multirole1 PB22Trident");
        ExpectText(Types(Sweep.Scenario(plan, plan.Conditions[0], Templates, null)), "Multirole1 Multirole1 Multirole1 Fighter1 Multirole1 Multirole1 Multirole1");
        var custom = flown.Steps.Single(s => s.Kind == StepKinds.Require && s.Condition is CustomCondition).Condition!.Read(Record(RecordKinds.Sample, 0), NoTrace);
        Expect(custom.Ok, $"a custom check's args are its own and keep Multirole1, got {custom.Detail}");
    }

    static void DuplicateFields()
    {
        var plan = War with { Scenario = Fixture(Path.Combine("sweep", "duplicate.jsonc")) };
        ExpectContains(ScenarioFileTests.Refused(() => Sweep.Scenario(plan, plan.Conditions[0], Templates, null))[0],
            "plugins[0]: duplicate field \"path\"");
    }

    static void NoMeasurement()
    {
        var plan = Plan("""{ "name": "a", "plugins": ["installed:a"] }""", $"\"scenario\": {JsonSerializer.Serialize(Fixture(Path.Combine("sweep", "no-perf.jsonc")))},");
        try
        {
            Sweep.Scenario(plan, plan.Conditions[0], Templates, null);
            Expect(false, "a scenario with no labelled perf or slices step is refused");
        }
        catch (ScenarioException e)
        {
            ExpectContains(string.Join("\n", e.Errors), "no-perf.jsonc: no labelled perf step after another perf step, and no slices step, so no run would measure a frame");
        }

        var measured = Plan("""{ "name": "a", "plugins": ["installed:a"] }""", $"\"scenario\": {JsonSerializer.Serialize(Fixture(Path.Combine("sweep", "perf.jsonc")))},");
        ExpectText(Sweep.Scenario(measured, measured.Conditions[0], Templates, null).Name, "perf_baseline");
    }

    static void Refusals()
    {
        string Errors(string mods, string header = "")
        {
            try
            {
                Plan(mods, header);
                return "";
            }
            catch (ScenarioException e)
            {
                return string.Join("\n", e.Errors);
            }
        }

        ExpectContains(Errors("""{ "name": "a", "plugins": ["x"], "deps": ["b"] }"""), "mods.a.deps: \"b\" is not a mod in this sweep");
        ExpectContains(Errors("""{ "name": "a", "plugins": ["x"], "deps": ["b"] }, { "name": "b", "plugins": ["y"], "deps": ["a"] }"""), "mods.a.deps: it depends on itself");
        ExpectContains(Errors("""{ "name": "a", "plugins": ["x"] }, { "name": "a", "plugins": ["y"] }"""), "mods[1].name: a unique name");
        ExpectContains(Errors("""{ "name": "baseline", "plugins": ["x"] }"""), "mods[0].name: a unique name");
        ExpectContains(Errors("""{ "name": "a", "plugins": [] }"""), "mods[0].plugins: at least one plugins entry");
        ExpectContains(Errors("""{ "name": "a", "plugins": ["x"] }""", "\"tier\": \"live\","), "tier: \"live\" is not one a sweep builds each run's profile in");
    }

    static void Order()
    {
        var plan = Plan("""{ "name": "a", "plugins": ["x"] }, { "name": "b", "plugins": ["y"] }""", "\"repeats\": 3, \"baseline_every\": 4,");
        ExpectText(string.Join(" ", Sweep.Order(plan)), "baseline a b a b baseline a b baseline");
        ExpectText(string.Join(" ", Sweep.Order(War)).Split(' ').Take(9).Aggregate((a, b) => a + " " + b),
            "baseline BepInEx.ConfigurationManager ClientSideRenamer InputFramework baseline NOBlackBox NOSMR NVGConfig baseline");
    }

    static void Stop()
    {
        ExpectText(Sweep.Stopped(Fixture(Path.Combine("sweep", "stopped")), 2, 5) ?? "null", "Stopped before run 2 of 5: the sweep folder holds a stop file.");
        Expect(Sweep.Stopped(Fixture("sweep"), 2, 5) is null, "a sweep folder with no stop file goes on");
    }

    static List<(double T, double Value)> Baselines(Func<SweepRun, double?> of) => WarRuns.Where(r => r.Measured && r.Condition == Sweep.Baseline)
        .Select(r => ((r.StartedUtc - DateTime.UnixEpoch).TotalSeconds, of(r)!.Value)).ToList();

    static void Interpolation()
    {
        var baselines = Baselines(r => r.Windows.Average(w => w.MeanMs));
        double t = (WarRuns.First(r => r.Condition == "PB22Trident@flown").StartedUtc - DateTime.UnixEpoch).TotalSeconds;
        Near(ModCost.Interpolate(baselines, t), 17.16928534868842, "PB22Trident@flown sits 0.509 of the way from 17.761 to 16.598 ms");
        Near(ModCost.Interpolate(baselines, baselines[0].T - 60), baselines[0].Value, "before the first baseline");
        Near(ModCost.Interpolate(baselines, baselines[^1].T + 60), baselines[^1].Value, "after the last baseline");
    }

    static void Noise()
    {
        var summary = ModCost.Summarize(War, WarRuns);
        Expect(summary.Baselines == 19, $"19 of the 20 baselines counted (one lost its jet), got {summary.Baselines}");
        Near(summary.NoiseSd[ModCost.MeanMs], 0.9890772610144785, "mean ms");
        Near(summary.NoiseSd[ModCost.P95Ms], 1.8223496759418774, "p95 ms");
        Near(summary.NoiseSd[ModCost.PmMeanMs], 0.9729732683257488, "PresentMon mean ms");
        Near(summary.NoiseSd[ModCost.PmLow1Fps], 3.8129540894429885, "PresentMon 1% low FPS");
        Near(summary.NoiseSd[ModCost.PmGpuBusyMs], 0.19006090747755086, "PresentMon GPU busy ms");
        Expect(double.IsNaN(ModCost.NoiseSd(Baselines(r => r.Windows.Average(w => w.MeanMs)).Take(1).ToList())), "one baseline has no spread");
    }

    static void Deltas()
    {
        var rows = ModCost.Summarize(War, WarRuns).Rows.ToDictionary(r => r.Condition.Name);
        void Pinned(string mod, string metric, double change, double band)
        {
            var f = rows[mod].Figures[metric]!;
            Near(f.Change, change, $"{mod} {metric} change");
            Near(f.Band, band, $"{mod} {metric} band");
        }

        Pinned("NOBlackBox", ModCost.MeanMs, 2.8864920078759866, 2.422734605675045);
        Pinned("NOBlackBox", ModCost.P95Ms, 4.740042569673742, 4.463826838983877);
        Pinned("NOBlackBox", ModCost.PmLow1Fps, -6.245426394941273, 9.339791931793773);
        Pinned("NOBlackBox", ModCost.PmGpuBusyMs, 0.23809834555447118, 0.4655522433703234);
        Pinned("NO_Tactitools", ModCost.MeanMs, -2.3360399286329496, 2.7975329535230187);
        Pinned("com.nikkorap.blueprinter", ModCost.MeanMs, -0.4550230479058315, 0.9890772610144785);
        Near(rows["NOBlackBox"].Figures[ModCost.MeanMs]!.Mod, 18.544, "NOBlackBox's own mean");
        Expect(rows["com.nikkorap.blueprinter"].Runs == 4 && rows["BepInEx.ConfigurationManager"].Runs == 2, "every counted run of a condition goes into its figure");
        Expect(rows["ClientSideRenamer"].Runs == 1 && rows["NO_Tactitools"].Runs == 1, "an INCONCLUSIVE run and a run a person's input touched don't count");
        Expect(!(WarRuns.First(r => r.Condition == "NoWingmen") with { NotRun = 1 }).Measured, "a run that stopped before its last step doesn't count, FAIL or not");
    }

    static void Fps()
    {
        var mean = ModCost.Summarize(War, WarRuns).Rows.Single(r => r.Condition.Name == "NOBlackBox").Figures[ModCost.MeanMs]!;
        var fps = ModCost.Fps(mean);
        Near(fps.Baseline, 63.86712371489873, "baseline FPS, 1000 over the mod's mean less its change");
        Near(fps.Mod, 53.92579810181191, "mod FPS");
        Near(fps.Change, -9.941325613086825, "FPS change");
        Near(fps.Band, 8.558131338782509, "band in FPS: the drop a frame time change of exactly the band would make");
        var cm = ModCost.Summarize(War, WarRuns).Rows.Single(r => r.Condition.Name == "BepInEx.ConfigurationManager").Figures[ModCost.MeanMs]!;
        Near(ModCost.Fps(cm).Change, 5.103521328823135, "Configuration Manager's FPS gain");
        Near(ModCost.Fps(cm).Band, 5.142484932220782, "its band, on the faster side of the baseline");
        ExpectText(ModCost.Verdict(cm), "no measurable cost");
        ExpectText(ModCost.Verdict(mean), "measurable cost");
        ExpectText(ModCost.Verdict(mean with { Change = 2.4 }), "no measurable cost");
        ExpectText(ModCost.Verdict(mean with { Change = -2.5 }), "measurably faster");
        Expect(double.IsPositiveInfinity(ModCost.Fps(new CostFigure(8, -17, 60)).Band), "a band reaching zero frame time on the faster side is infinite in FPS");
    }

    static void Report()
    {
        var lines = ModCost.Report(War, WarRuns).Split(Environment.NewLine);
        ExpectText(lines[0], "# Mod cost sweep: war");
        ExpectText(lines[2], "Scenario war.scenario.jsonc, clean tier, 1 run of each mod, 19 of 20 baselines counted.");
        ExpectText(lines[4], "PresentMon lined up with 60 of the 60 runs that counted.");
        ExpectText(lines[6], "| Rank | Mod | Over | Runs | Avg FPS baseline | Avg FPS mod | Avg FPS change | 5% low FPS baseline | 5% low FPS mod | 5% low FPS change "
            + "| Mean ms change | p95 ms change | p99 ms change | GC count change | PresentMon mean ms change | PresentMon p95 ms change | PresentMon 1% low FPS change | PresentMon GPU busy ms change | Verdict |");
        ExpectText(lines[8], "| 1 | aryx.oa27@flown | com.nikkorap.blueprinter | 1 | 66.6 | 54.7 | -12.0 (band 8.6) | 52.0 | 39.3 | -12.7 (band 9.1) "
            + "| +3.29 (band 2.21) | +6.22 (band 4.07) | 0.00 (band 0.00) | 0.0 (band 0.0) | +3.23 (band 2.18) | +6.07 (band 4.08) | -9.1 (band 8.5) | +1.58 (band 0.42) | measurable cost |");
        ExpectContains(string.Join("\n", lines), "| NOBlackBox | BepInEx.ConfigurationManager | 1 | 63.9 | 53.9 | -9.9 (band 8.6) |");
        ExpectContains(string.Join("\n", lines), "| NoWingmen | baseline | 1 |");
        var failed = WarRuns.Select((r, i) => i == 1 ? r with { PresentMon = [], PresentMonFailure = "PresentMon wrote no capture (PresentMon exit code 1)" } : r).ToList();
        var failedLines = ModCost.Report(War, failed).Split(Environment.NewLine);
        ExpectText(failedLines[4], "PresentMon lined up with 59 of the 60 runs that counted.");
        ExpectText(failedLines[5], $"- PresentMon failed on run 2, {failed[1].Condition}: PresentMon wrote no capture (PresentMon exit code 1).");
        Expect(lines.Single(l => l.Contains("| NoWingmen | baseline |")).EndsWith("| no measurable cost |"), "NoWingmen's +1.04 ms sits inside its 1.98 ms band");

        var plan = Plan("""
            { "name": "cm", "plugins": ["installed:cm"] },
            { "name": "jet@flown", "plugins": ["installed:jet"], "deps": ["cm"], "aircraft": "Jet1" },
            { "name": "voice", "plugins": ["installed:voice"], "deps": ["cm", "jet@flown"] }
            """);
        SweepRun Ran(string condition, int minute, double meanMs) => new(condition, DateTime.UnixEpoch.AddMinutes(minute), "", "MEASURED", "", false,
            [new SweepWindow("w1", 1000, meanMs, meanMs, meanMs, 0, 0, 20)]);
        var added = ModCost.Report(plan, [Ran("baseline", 0, 10), Ran("cm", 1, 10.5), Ran("jet@flown", 2, 12), Ran("baseline", 3, 10),
            Ran("voice", 4, 13), Ran("+cm+jet@flown", 5, 30), Ran("baseline", 6, 10)]).Split(Environment.NewLine);
        Expect(added.Any(l => l.StartsWith("| 1 | jet@flown |")), "the biggest drop among the listed mods ranks first, over a dependency set the sweep added");
        int setRow = Array.FindIndex(added, l => l.StartsWith("| - | +cm+jet@flown |"));
        int lastRanked = Array.FindIndex(added, l => l.StartsWith("| 3 | "));
        Expect(lastRanked > 0 && setRow > lastRanked, "a dependency set the sweep added is listed unranked, after the ranked mods");
    }

    static void PresentMonWindows()
    {
        string folder = Fixture(Path.Combine("sweep", "20261130-111701-baseline"));
        var run = Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, folder, new Verdict(Outcome.Measured, ""), Path.Combine(folder, "presentmon.csv"));
        ExpectText(string.Join(" ", run.Windows.Select(w => FormattableString.Invariant($"{w.Label}:{w.Frames}@{w.StartRt}-{w.EndRt}"))), "w1:1429@16.297-36.431 w2:1187@39.982-60.097 w3:1172@63.465-83.614");
        Expect(run.PresentMonCountRms == 0, $"each window holds the sampler's frame count, got an RMS mismatch of {run.PresentMonCountRms}");
        var pm = run.PresentMon!;
        Expect(pm.Select(w => w.Frames).SequenceEqual([1429, 1187, 1172]), "PresentMon's frames per window");
        Near(pm[0].MeanMs, 14.088370958712387, "w1 mean");
        Near(pm[0].P95Ms, 20.627, "w1 p95");
        Near(pm[0].Low1Fps, 41.212470893692426, "w1 1% low");
        Near(pm[0].GpuBusyMs!.Value, 6.715482295311406, "w1 GPU busy");
        Near(pm[2].MeanMs, 17.192409982935153, "w3 mean");
        Near(pm[2].GpuBusyMs!.Value, 5.433227303754267, "w3 GPU busy");
        var cut = run.Windows.Select((w, i) => i == 2 ? w with { Frames = w.Frames + 20 } : w).ToList();
        var missed = PresentMon.Align(PresentMon.Read(Path.Combine(folder, "presentmon.csv")), cut);
        Expect(missed.Windows.Count == 0 && missed.CountRms > 0, $"a capture that misses one window's count by over 1% gives no figures, and keeps its closest count mismatch, got {missed.CountRms}");
        var steady = Enumerable.Range(0, 30 * 128).Select(i => (i / 128.0, 1000 / 128.0, (double?)null)).ToList();
        Expect(PresentMon.Align(steady, [new SweepWindow("w1", 384, 7.8125, 7.8125, 7.8125, 0, 12, 15)]).Windows.Count == 0, "one window at a steady frame rate fits many clock offsets, so it gives no figures");
        int Fits(int frames) => PresentMon.Align(Enumerable.Range(0, frames).Select(i => (2 + i / 128.0, 7.8125, (double?)null)).ToList(), [new SweepWindow("w1", 128, 7.8125, 7.8125, 7.8125, 0, 0.839, 1.839)]).Windows.Count;
        Expect(Fits(192) == 1 && Fits(194) == 0, "offsets that fit equally well 0.50 s apart still give figures, and 0.51 s apart none");
        IEnumerable<(double, double, double?)> Block(double start, int count) => Enumerable.Range(0, count).Select(i => (start + 0.001 + i * 0.0099, 9.9, (double?)null));
        var outside = Block(2, 99).Concat(Block(4, 99)).Concat(Block(7, 100)).Concat(Block(9, 98)).ToList();
        var fit = PresentMon.Align(outside, [new SweepWindow("w1", 100, 9.9, 9.9, 9.9, 0, 2, 3), new SweepWindow("w2", 99, 9.9, 9.9, 9.9, 0, 4, 5)]).Windows;
        Expect(fit.Select(w => w.Frames).SequenceEqual([99, 99]), "an offset 5 s away that ties the best fit but misses one window's count by over 1% does not compete with it");
        Expect(PresentMon.Read(Fixture(Path.Combine("sweep", "presentmon-empty.csv"))).Count == 0, "an empty capture gives no frames");
        Expect(run.PresentMonFailure is null, $"a capture that lines up is no failure, got {run.PresentMonFailure}");
        var csvPath = Path.Combine(folder, "presentmon.csv");
        Expect(Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, folder, new Verdict(Outcome.Measured, ""), csvPath, "PresentMon exit code 0").PresentMonFailure is null, "a clean exit after a capture that lines up is no failure");
        ExpectText(Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, folder, new Verdict(Outcome.Measured, ""), csvPath, "PresentMon exit code 1; its session stop exited with code 2").PresentMonFailure!,
            "the capture lined up, but PresentMon exit code 1; its session stop exited with code 2");
        ExpectText(Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, folder, new Verdict(Outcome.Measured, ""), Path.Combine(folder, "absent.csv"), "PresentMon exit code 1").PresentMonFailure!,
            "PresentMon wrote no capture (PresentMon exit code 1)");
        ExpectText(Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, folder, new Verdict(Outcome.Measured, ""), Fixture(Path.Combine("sweep", "presentmon-empty.csv"))).PresentMonFailure!,
            "the capture is empty");
        ExpectText(Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, folder, new Verdict(Outcome.Measured, ""), Fixture(Path.Combine("sweep", "presentmon-no-frametime.csv"))).PresentMonFailure!,
            "the capture lacks Application, CPUStartTime or FrameTime");
        ExpectText(Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, folder, new Verdict(Outcome.Measured, ""), Fixture(Path.Combine("sweep", "presentmon-other-game.csv"))).PresentMonFailure!,
            "the capture holds no usable NuclearOption.exe frames (by application: OtherGame.exe=2)");
        ExpectText(Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, folder, new Verdict(Outcome.Measured, ""), Fixture(Path.Combine("sweep", "presentmon-elsewhen.csv"))).PresentMonFailure!,
            "its frame counts gave no single offset onto the perf windows (closest count RMS 1268.1)");
        var short98 = Enumerable.Range(0, 98).Select(i => (2.2 + i * 0.005, 5.0, (double?)null)).ToList();
        var rms = PresentMon.Align(short98, [new SweepWindow("w1", 100, 5, 5, 5, 0, 0, 1)]).CountRms;
        Expect(rms == 2, $"a capture 2 frames short of its one window keeps the closest count mismatch, 2, got {rms}");
        Expect(PresentMon.Read(Fixture(Path.Combine("sweep", "presentmon-no-frametime.csv"))).Count == 0, "a capture missing a column it needs gives no frames");
        string unknown = Fixture(Path.Combine("sweep", "presentmon-unknown.csv"));
        Expect(PresentMon.Read(unknown).Count == 0 && PresentMon.Read(unknown, 4242).Count == 3, "a game PresentMon names <unknown> is read by its PID, and only then");
        ExpectText(PresentMon.Applications(unknown), "<unknown>=3, wallpaper64.exe=2");
        string foreign = Fixture(Path.Combine("sweep", "presentmon-foreign.csv"));
        Expect(PresentMon.Read(foreign, 4242).Select(f => f.T).SequenceEqual([1.0, 1.0166]), "with the game PID, only that PID's game or <unknown> rows count, never another game's PID or another program at the game's PID");
        Expect(PresentMon.Read(foreign).Select(f => f.T).SequenceEqual([1.005, 1.0166]), "without the game PID, the rows named for the game count");
        foreach (var record in new[] { "bad-record", "short-record" })
        {
            ExpectText(Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, Fixture(Path.Combine("sweep", record)), new Verdict(Outcome.Measured, ""), unknown).PresentMonFailure!,
                "the capture holds no usable NuclearOption.exe frames (by application: <unknown>=3, wallpaper64.exe=2)");
        }

        string shortRow = Fixture(Path.Combine("sweep", "presentmon-short-row.csv"));
        Expect(PresentMon.Read(shortRow, 4242).Count == 1 && PresentMon.Read(shortRow).Count == 0, "a short row is skipped, with the game PID or without");
        ExpectText(Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, folder, new Verdict(Outcome.Measured, ""), unknown).PresentMonFailure!,
            "the capture holds no usable NuclearOption.exe frames (by application: <unknown>=3, wallpaper64.exe=2)");
        ExpectText(Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, Fixture(Path.Combine("sweep", "unknown-game")), new Verdict(Outcome.Measured, ""), unknown).PresentMonFailure!,
            "the run has no perf window to line the capture up with");
    }

    static void RunRecords()
    {
        var run = Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, Fixture(Path.Combine("sweep", "recorded")), new Verdict(Outcome.Measured, ""), null);
        ExpectText(string.Join("; ", run.Records!.Select(r => FormattableString.Invariant($"{r.Key}={(object?)r.Value ?? "null"}"))),
            "aircraft at start, the player's included=33; nearest AI aircraft at w1 (m)=null; w1=15.681; Primeva MBT1 alive before w1=25");
        Expect(Sweep.Read(Sweep.Baseline, DateTime.UnixEpoch, Fixture(Path.Combine("sweep", "unknown-game")), new Verdict(Outcome.Measured, ""), null).Records is null,
            "a run folder with no verdict.json has no records");
    }

    static void ReportRecords()
    {
        var plan = Plan("""{ "name": "a", "plugins": ["installed:a"] }, { "name": "b", "plugins": ["installed:b"] }, { "name": "c", "plugins": ["installed:c"] }""");
        var runs = JsonSerializer.Deserialize<List<SweepRun>>(File.ReadAllText(Fixture(Path.Combine("sweep", "records.sweep.json"))), Runs.Json)!;
        var lines = ModCost.Report(plan, runs).Split(Environment.NewLine).ToList();
        int records = lines.IndexOf("## Records");
        Expect(records > lines.FindIndex(l => l.StartsWith("| Rank |")) && records < lines.IndexOf("## Runs"), "the records follow the cost table and come before the runs");
        ExpectText(string.Join("\n", lines.Skip(records + 4).Take(6)), string.Join("\n",
            "| Condition | Runs | aircraft at start, the player's included | Primeva MBT1 alive before w1 | nearest AI aircraft at w1 (m) |",
            "| --- | --- | --- | --- | --- |",
            "| baseline | 3 | 33 (33 to 33) | 24.67 (22 to 27) | missing |",
            "| a | 3 | 33 (33 to 33) | 22 (20 to 24), missing in 1 | missing |",
            "| b | 2 | 32.5 (32 to 33) | missing | missing |",
            "| c | 0 | - | - | - |"));
        Expect(!ModCost.Report(War, WarRuns).Contains("## Records"), "a sweep whose runs kept no records has no records section");
        var twoLines = runs.Select(r => r with { Records = new Dictionary<string, double?> { ["alive\nbefore w1"] = 25 } }).ToList();
        ExpectContains(ModCost.Report(plan, twoLines), "| Condition | Runs | alive before w1 |");
    }
}
