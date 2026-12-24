using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;
using static NoAgenticFramework.Tests.ScenarioFileTests;

namespace NoAgenticFramework.Tests;

/// <summary>Decision 10's default speed: which scenarios play at 4x, where the switches fall, the sample rate that goes with the speed, and what the story and verdict say of it.</summary>
internal static class SpeedPlanTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("the speed comes in after the first wait completes, or at mission ready when there is no wait", SwitchAfterFirstWait),
        ("a first wait with a timeout over 60 s is no settle gate, so the speed comes in at mission ready, or right after a restart", LongFirstWait),
        ("perf brackets, screenshots, slices and restarts play at 1x and the speed returns after", OneXStretches),
        ("a scenario with its own time steps, or a run at 1x, is given no switches", NoSwitches),
        ("no switch is sent after a freeze through its unfreeze, which puts back the scale the freeze found", NoSwitchWhileFrozen),
        ("fly mode=ai, an ai command, a held act and a group default to 1x, a scenario's speed opts in, anything else defaults to 4x", DefaultSpeeds),
        ("sample_hz is multiplied by the speed, within 1 to 100, except where a scenario measures frame time", SampleRate),
        ("own time steps beat the command line, which beats the scenario's speed, which beats the default", Precedence),
        ("--speed and --realtime apply to run, one at a time, to a speed above 0 up to 4", Flags),
        ("the speed line tells the speed, why and every switch the runner made, and not the game's", SpeedLine),
        ("a run that kept up tells its played speed, with the boot, a freeze and a restart's loading left out", PlayedKeptUp),
        ("a run whose scale changes is held to what each stretch asked for, not to its top speed", PlayedSwitches),
        ("a run below 0.9x of what its changing scale asked for is called slow, and pointed at --headless only when that can help", PlayedSlow),
        ("--headless is suggested only for a command that takes it and a scenario with no picture, video or frame-time step", HeadlessSuggested),
        ("a trace with no running mission has no played speed", PlayedNothing),
    };

    const string Wait = "{ \"wait\": { \"path\": \"own.alive\", \"eq\": true }, \"timeout\": 5 }";
    const string Hold = "{ \"fly\": { \"mode\": \"hold\", \"alt_msl_m\": 3000, \"hdg_deg\": 0, \"throttle\": 0.8 } }";
    const string Mirror = "\"mission\": \"airborne\",";
    const string Slicing = "{ \"slices\": { \"guid\": \"g\", \"section\": \"S\", \"key\": \"BusyMs\", \"on\": 2, \"off\": 0, \"count\": 8, \"slice_s\": 3, \"settle_s\": 1 } }";
    const string Group = "\"mission\": \"group_airborne\", \"peers\": { \"host\": { \"role\": \"host\", \"mods\": \"clean\" }, \"client\": { \"role\": \"client\", \"mods\": \"none\" } },";

    /// <summary>The scale each step runs at, "-" for a step the runner sends no switch before.</summary>
    static string Scales(string steps, string top = Top, double speed = 4)
    {
        var scenario = Parse(steps, top);
        return string.Join(" ", scenario.Steps.Select((_, i) => SpeedPlan.ScaleDuring(scenario.Steps, i, speed) is { } scale ? Format.Number(scale) : "-"));
    }

    static void SwitchAfterFirstWait()
    {
        ExpectText(Scales($"{Wait}, {Check}"), "1 4");
        ExpectText(Scales($"{Hold}, {Wait}, {Wait}, {Check}"), "1 1 4 4");
        ExpectText(Scales($"{Hold}, {Check}"), "4 4");
        ExpectText(Scales($"{Wait}, {Check}", speed: 2.5), "1 2.5");
    }

    static void LongFirstWait()
    {
        string gate = Wait.Replace(": 5 }", ": 60 }"), arrival = Wait.Replace(": 5 }", ": 61 }"), restart = "{ \"restart\": {} }";
        ExpectText(Scales($"{gate}, {Check}"), "1 4");
        ExpectText(Scales($"{arrival}, {Check}"), "4 4");
        ExpectText(Scales($"{Hold}, {arrival}, {Wait}, {Check}"), "4 4 4 4");
        ExpectText(Scales($"{Wait}, {restart}, {arrival}, {Check}"), "1 1 4 4");
        ExpectText(SpeedPlan.Choose(Parse($"{arrival}, {Check}"), null).Why, "default, from mission ready: the first wait allows over 60 s");
        ExpectText(SpeedPlan.Choose(Parse($"{gate}, {Check}"), null).Why, "default");
    }

    static void OneXStretches()
    {
        string perf = "{ \"perf\": {} }", end = "{ \"perf\": { \"label\": \"a\" } }", shot = "{ \"screenshot\": { \"name\": \"a\" } }";
        ExpectText(Scales($"{Wait}, {perf}, {Check}, {end}, {Check}"), "1 1 1 1 4");
        ExpectText(Scales($"{Wait}, {perf}, {Check}"), "1 1 1");
        ExpectText(Scales($"{Wait}, {end}, {Check}"), "1 1 4");
        ExpectText(Scales($"{Wait}, {Check}, {shot}, {Check}"), "1 4 1 4");
        ExpectText(Scales($"{Wait}, {Slicing}, {Check}", Mirror), "1 1 4");
        ExpectText(Scales($"{Wait}, {{ \"restart\": {{}} }}, {Check}"), "1 1 4");
        ExpectText(Scales($"{Wait}, {{ \"restart\": {{}} }}, {Check}, {Wait}, {Check}"), "1 1 1 1 4");
    }

    static void NoSwitches()
    {
        ExpectText(Scales($"{{ \"time\": {{ \"scale\": 2 }} }}, {Wait}, {Check}"), "- - -");
        ExpectText(Scales($"{Wait}, {Check}", speed: 1), "- -");
    }

    static void NoSwitchWhileFrozen()
    {
        const string Shot = "{ \"screenshot\": { \"name\": \"a\" } }", Again = "{ \"screenshot\": { \"name\": \"b\" } }";
        ExpectText(Scales($"{Wait}, {Hold}, {{ \"freeze\": {{}} }}, {Shot}, {Wait}, {{ \"unfreeze\": {{}} }}, {Again}, {Check}"), "1 4 4 - - - 1 4");
    }

    static void DefaultSpeeds()
    {
        static string Chosen(Scenario scenario) { var c = SpeedPlan.Choose(scenario, null); return $"{Format.Number(c.Speed)}x {c.Why}"; }
        string Of(string steps, string top = Top) => Chosen(Parse($"{Wait}, {steps}, {Check}", top));
        ExpectText(Of("{ \"act\": { \"gear\": \"up\" } }"), "4x default");
        ExpectText(Of(Hold), "4x default");
        ExpectText(Of("{ \"fly\": { \"mode\": \"ai\" } }"), "1x 1x by default: fly mode=ai");
        foreach (string act in new[] { "\"fire\": 0.2", "\"flares\": 1", "\"chaff\": 1", "\"jammer\": 1", "\"hold\": \"Throttle\", \"dir\": \"+\", \"seconds\": 2" })
        {
            ExpectText(Of($"{{ \"act\": {{ {act} }} }}"), $"1x 1x by default: act {act.Split('"')[1]}");
        }

        ExpectText(Of("{ \"spawn\": { \"kind\": \"aircraft\", \"type\": \"COIN\", \"back_m\": -3000, \"speed_mps\": 150, \"name\": \"T1\" } }, { \"ai\": { \"release\": \"T1\" } }"), "1x 1x by default: ai release");
        ExpectText(Chosen(Parse(Check, Group)), "1x 1x by default: a group refuses time");
        ExpectText(Of("{ \"fly\": { \"mode\": \"ai\" } }", Top + " \"speed\": 2,"), "2x \"speed\" in the scenario");
        ExpectText(Of("{ \"act\": { \"fire\": 0.2 } }", Top + " \"speed\": 4,"), "4x \"speed\" in the scenario");
        ExpectText(Of("{ \"act\": { \"gear\": \"up\" } }", Top + " \"speed\": 1,"), "1x \"speed\" in the scenario");
    }

    static void SampleRate()
    {
        foreach (var (hz, speed, expected) in new[] { (10, 4.0, 40), (2, 4.0, 8), (1, 4.0, 4), (10, 1.0, 10), (3, 2.5, 8), (1, 0.1, 1), (25, 4.0, 100), (100, 4.0, 100) })
        {
            Expect(SpeedPlan.SampleHz(hz, speed) == expected, $"sample_hz {hz} at {speed}x launches the plugin at {SpeedPlan.SampleHz(hz, speed)} Hz, not {expected}");
        }

        Expect(SpeedPlan.SampleHz(Parse($"{Wait}, {Check}"), 4) == 40, "a scenario without frame-time steps launches at its rate times the speed");
        Expect(SpeedPlan.SampleHz(Parse($"{Wait}, {{ \"perf\": {{}} }}, {Check}"), 4) == 10, "a perf scenario keeps its written rate");
        Expect(SpeedPlan.SampleHz(Parse($"{Wait}, {Slicing}, {Check}", Mirror), 4) == 10, "a slices scenario keeps its written rate");
    }

    static void Precedence()
    {
        string Chosen(string steps, string top, SpeedFlag? flag) { var c = SpeedPlan.Choose(Parse(steps, top), flag); return $"{Format.Number(c.Speed)}x {c.Why}"; }
        var four = new SpeedFlag(4, "--speed 4");
        var realtime = new SpeedFlag(1, "--realtime");
        string ai = $"{Wait}, {{ \"fly\": {{ \"mode\": \"ai\" }} }}, {Check}";
        ExpectText(Chosen($"{{ \"time\": {{ \"scale\": 2 }} }}, {Check}", Top, four), "1x the scenario's own time steps set it");
        ExpectText(Chosen(ai, Top + " \"speed\": 2,", realtime), "1x --realtime");
        ExpectText(Chosen($"{Wait}, {Check}", Top + " \"speed\": 2,", four), "4x --speed 4");
        ExpectText(Chosen(ai, Top, four), "4x --speed 4");
        ExpectText(Chosen(ai, Top + " \"speed\": 3,", null), "3x \"speed\" in the scenario");
        ExpectText(Chosen($"{Wait}, {Check}", Top, null), "4x default");
    }

    static void Flags()
    {
        string Parsed(params string[] args) { var (flag, error) = SpeedPlan.ParseFlag(args); return error ?? (flag is null ? "none" : $"{Format.Number(flag.Value)} {flag.Name}"); }
        ExpectText(Parsed("run", "a.scenario.jsonc"), "none");
        ExpectText(Parsed("run", "a.scenario.jsonc", "--speed", "2"), "2 --speed 2");
        ExpectText(Parsed("run", "a.scenario.jsonc", "--speed", "0.5", "--digest"), "0.5 --speed 0.5");
        ExpectText(Parsed("run", "a.scenario.jsonc", "--realtime"), "1 --realtime");
        foreach (string bad in new[] { "0", "-1", "5", "4.01", "abc", "NaN" })
        {
            ExpectText(Parsed("run", "a.scenario.jsonc", "--speed", bad), "--speed takes " + CommandArgs.SpeedRange);
        }

        ExpectText(Parsed("run", "a.scenario.jsonc", "--speed"), "--speed takes " + CommandArgs.SpeedRange);
        ExpectText(Parsed("run", "a.scenario.jsonc", "--speed", "2", "--realtime"), "--realtime is --speed 1; give one of them");
        foreach (string verb in new[] { "smoke", "launch", "lint" })
        {
            ExpectText(Parsed(verb, "a", "--realtime"), "--speed and --realtime apply to run, batch and queue only");
        }

        ExpectText(Parsed("batch", "a", "b", "--realtime"), "1 --realtime");
        ExpectText(Parsed("queue", "a.queue", "--speed", "2"), "2 --speed 2");
    }

    static void SpeedLine()
    {
        TraceRecord Scale(double t, double from, double to, string by) =>
            Record(RecordKinds.Event, t, (RecordFields.Name, EventNames.TimeScale), (RecordFields.From, from), (RecordFields.To, to), (RecordFields.By, by));
        var trace = new[] { Scale(3.2, 1, 4, EventNames.ByAgentic), Scale(10, 4, 0, EventNames.ByGame), Scale(20, 4, 1, EventNames.ByAgentic), Scale(24.5, 1, 4, EventNames.ByAgentic) };
        ExpectText(SpeedPlan.Line(SpeedPlan.Report(new SpeedChoice(4, "default"), 40, trace)),
            "Speed: 4x (default), sampled at 40 Hz on wall time. Switches: t=3.2 1 to 4; t=20 4 to 1; t=24.5 1 to 4.");
        ExpectText(SpeedPlan.Line(SpeedPlan.Report(new SpeedChoice(4, "--speed 4"), 40, Array.Empty<TraceRecord>())),
            "Speed: 4x (--speed 4), sampled at 40 Hz on wall time. Switches: never switched.");
        ExpectText(SpeedPlan.Line(SpeedPlan.Report(new SpeedChoice(1, "--realtime"), 10, trace)), "Speed: 1x (--realtime).");
        Expect(SpeedPlan.Report(new SpeedChoice(1, "the scenario's own time steps set it"), 10, trace).Switches.Count == 0,
            "a scenario's own time steps are its author's, not switches the runner made");
    }

    /// <summary>25 s of play at 1x around a 7.6 s freeze and a restart that took 5.2 s to load.</summary>
    static void PlayedKeptUp()
    {
        var report = SpeedPlan.Report(new SpeedChoice(1, "--realtime"), 10, LoadTrace("played_speed_restart.trace.jsonl"), headlessHelps: true);
        Expect(report.Played == new PlayedSpeed(0.956, 1, 24.9, ""), $"{report.Played}");
        ExpectText(SpeedPlan.Line(report), "Speed: 1x (--realtime). Played at 0.96x of 1x asked, over 24.9 s of running mission.");
        ExpectText(SpeedPlan.DigestLine(report)!, SpeedPlan.Line(report));
    }

    /// <summary>20 s at 1x, then 4x to the end, both kept.</summary>
    static void PlayedSwitches() =>
        ExpectText(SpeedPlan.DigestLine(SpeedPlan.Report(new SpeedChoice(4, "default"), 40, LoadTrace("played_speed_switches.trace.jsonl")))!,
            "Speed: 4x (default). Played at 2.35x of 2.35x asked, over 37.1 s of running mission.");

    /// <summary>About a second of play at 1x, then 4x, around a 19.8 s freeze.</summary>
    static void PlayedSlow()
    {
        var trace = LoadTrace("played_speed_slow.trace.jsonl");
        var report = SpeedPlan.Report(new SpeedChoice(4, "default"), 40, trace, headlessHelps: true);
        const string played = " Played at 2.17x of 2.62x asked, over 1 s of running mission. Slow: below 0.9x of what was asked.";
        ExpectText(SpeedPlan.Line(report), "Speed: 4x (default), sampled at 40 Hz on wall time. Switches: t=5.48 1 to 4; t=7.03 4 to 0; t=7.03 0 to 4."
            + played + " Try --headless: no step takes a picture or video.");
        ExpectText(SpeedPlan.DigestLine(report)!, "Speed: 4x (default)." + played + " Try --headless: no step takes a picture or video.");
        ExpectText(SpeedPlan.DigestLine(SpeedPlan.Report(new SpeedChoice(4, "default"), 40, trace))!, "Speed: 4x (default)." + played);
    }

    static void HeadlessSuggested()
    {
        const string Shot = "{ \"screenshot\": { \"name\": \"a\" } }", Perf = "{ \"perf\": {} }";
        var plain = Parse($"{Wait}, {Check}");
        ExpectText(string.Join(" ", CliArguments.Flags.Keys.Where(c => SpeedPlan.HeadlessHelps(c, plain))), "run launch queue batch");
        foreach (string step in new[] { Shot, Perf })
        {
            Expect(!SpeedPlan.HeadlessHelps("run", Parse($"{Wait}, {step}, {Check}")), $"no suggestion with {step}");
        }

        Expect(!SpeedPlan.HeadlessHelps("run", Parse($"{Wait}, {Slicing}, {Check}", Mirror)), "no suggestion with slices");
    }

    static void PlayedNothing()
    {
        var report = SpeedPlan.Report(new SpeedChoice(1, "--realtime"), 10, LoadTrace("played_speed_slow.trace.jsonl").Where(r => r.Kind == RecordKinds.Event).ToList());
        Expect(report.Played is null && SpeedPlan.DigestLine(report) is null, "events alone, with no sample, are no running mission");
    }
}
