using System.Text.RegularExpressions;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>Conditions read against samples: fields, events and log lines, and their combinations.</summary>
internal static class ConditionsTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("near on a _deg field wraps through north, and on any other field does not", NearWrapsOnDegrees),
        ("a missing field is false, and not over it stays false, through any too", NotOverMissingIsFalse),
        ("lt and gt are strict, between is inclusive", BoundsAtTheEdge),
        ("eq compares strings exactly", EqOnStrings),
        ("all needs every part, any needs one, not inverts", Combinators),
        ("an event matches only inside its window and with every filter", EventWindowAndFilters),
        ("track_end checks and records ignore holds lost in the previous mission", TrackWindow),
        ("a negated focus loss check fails when the game loses focus", FocusLoss),
        ("since opens the window at the latest mark with that label", SinceMark),
        ("a log check since a pre-restart mark sees the reload but not the first load", RestartLog),
        ("a log check since launch sees a line logged before its step and before the framework loaded, no earlier session's; without since the miss names launch", StartupLog),
        ("a not log since launch fails when a plugin with brackets in its name logged the line, and when its name can't be read back", StartupBrackets),
        ("startup lines are searched once per condition, not on every sample", StartupSearchedOnce),
        ("a missed startup line says to rename an earlier mark labelled launch, which since would read instead", StartupNoteWithLaunchMark),
        ("a log condition matches per line, from one source, or any but the framework's", LogPerLine),
        ("a number event filter may compare, and a miss names the closest event's value", EventNumberBound),
        ("a record reads a path's value, or a field of the latest matching event since its mark, and says so when either is absent", RecordReadings),
    };

    static void TrackWindow()
    {
        var scope = new ConditionScope([
            Event(1, EventNames.TrackEnd, (CommandArgs.Unit, "S1"), (EventFields.Reason, "restart")),
            Event(1, "mission_restart"),
            Event(2, EventNames.MissionReady),
            Event(4, EventNames.TrackEnd, (CommandArgs.Unit, "S1"), (EventFields.Reason, "disabled"))
        ], 0);
        var end = new EventCondition { Name = EventNames.TrackEnd };
        Expect(!end.Read(Sample(3), scope).Ok, "the previous hold ended, not the current one");
        Expect(end.Latest(Sample(5), scope) is { Count: 1, Latest.T: 4 }, "only the new loss counts");
        var restart = new EventCondition { Name = EventNames.TrackEnd, Filters = new Dictionary<string, object> { ["reason"] = "restart", ["unit"] = "S1" } };
        Expect(restart.Read(Sample(3), scope).Ok, "the restart ended the named hold");
        var next = new ConditionScope([.. scope.Records, Event(5, "mission_restart")], 0);
        Expect(!restart.Read(Sample(6), next).Ok, "a second restart ended no holds");
        var observer = new ConditionScope([
            Event(1, EventNames.Mark, (RecordFields.Label, "watch")),
            Event(2, EventNames.TrackEnd, (EventFields.Reason, "disabled")),
            Event(3, EventNames.MissionReady)
        ], 0);
        var watched = new EventCondition { Name = EventNames.TrackEnd, Since = "watch" };
        Expect(watched.Read(Sample(4), observer).Ok, "taking an aircraft does not restart the mission");
        var menu = new ConditionScope([.. observer.Records, Event(4, "mission_restart"), Event(5, EventNames.MissionReady)], 0);
        Expect(!watched.Read(Sample(6), menu).Ok, "a menu restart clears the marked loss even with no holds left");
        var before = Sample(4, (RecordFields.Frame, 40d));
        var sameFrame = new ConditionScope([.. observer.Records, before, Event(4, "mission_restart", (RecordFields.Frame, 40d))], 0);
        Expect(watched.Read(before, sameFrame).Ok, "a later restart in the same frame cannot erase the loss");
    }

    static void RecordReadings()
    {
        var mark = Record(RecordKinds.Event, 10, (RecordFields.Name, EventNames.Mark), (RecordFields.Label, "shot"));
        var early = Record(RecordKinds.Event, 5, (RecordFields.Name, EventNames.Damage), (EventFields.HpFrac, 0.9));
        var hit = Record(RecordKinds.Event, 41.2, (RecordFields.Name, EventNames.Damage), (EventFields.HpFrac, 0.62));
        var fire = Record(RecordKinds.Event, 42.2, (RecordFields.Name, EventNames.Damage), (EventFields.HpFrac, 0.38));
        var sample = Record(RecordKinds.Sample, 45, (SampleFields.OwnAlive, true));
        var scope = new ConditionScope(new[] { early, mark, hit, fire, sample }, 4);

        var alive = new RecordCondition { Path = SampleFields.OwnAlive };
        var read = alive.Read(sample, scope);
        Expect(read.Ok && alive.Value(sample, scope) is true, "a path's value");
        ExpectText(read.Detail, "own.alive true");
        var name = new RecordCondition { Path = SampleFields.OwnName };
        Expect(name.Value(sample, scope) is null, "a missing path reads null");
        ExpectText(name.Read(sample, scope).Detail, "own.name missing");

        var damage = new RecordCondition { Event = new EventCondition { Name = EventNames.Damage, Since = "shot" }, Field = EventFields.HpFrac };
        Expect(damage.Value(sample, scope) is 0.38, "the latest damage since the mark, not the one before it");
        ExpectText(damage.Read(sample, scope).Detail, "damage.hp_frac 0.38 (the latest of 2 damage events since \"shot\", at t=42.2)");
        var none = new RecordCondition { Event = new EventCondition { Name = EventNames.Destroyed, Since = "shot" }, Field = EventFields.HpFrac };
        Expect(none.Read(sample, scope).Ok && none.Value(sample, scope) is null, "no event is a reading too, never a failure");
        ExpectText(none.Read(sample, scope).Detail, "destroyed.hp_frac none: no destroyed event since \"shot\"");
        var filtered = new RecordCondition
        {
            Event = new EventCondition { Name = EventNames.Damage, Since = "shot", Filters = new Dictionary<string, object> { [EventFields.HpFrac] = 0.5 } }, Field = EventFields.HpFrac,
        };
        ExpectText(filtered.Read(sample, scope).Detail, "damage.hp_frac none: no damage hp_frac=0.5 event since \"shot\"");
    }

    /// <summary>The check a scenario makes on a launch range: Bandit1's ai_launch from between 10 and 20 nm.</summary>
    static void EventNumberBound()
    {
        var trace = new List<TraceRecord>
        {
            Event(15.26, EventNames.AiLaunch, (EventFields.Shooter, "Bandit1"), (EventFields.RangeNm, 17.7)),
            Event(20, EventNames.AiLaunch, (EventFields.Shooter, "SAM1"), (EventFields.RangeNm, 8.0)),
        };
        var scope = new ConditionScope(trace, 0);
        EventCondition Launch(string shooter, NumberBound range) =>
            new() { Name = EventNames.AiLaunch, Filters = new Dictionary<string, object> { [EventFields.Shooter] = shooter, [EventFields.RangeNm] = range } };
        var realistic = Launch("Bandit1", new NumberBound(Comparator.Between, 10, 20)).Read(Sample(30), scope);
        Expect(realistic.Ok, realistic.Detail);
        ExpectText(realistic.Detail, "event ai_launch shooter=Bandit1 range_nm 10 to 20 at t=15.26, range_nm 17.7");
        var close = Launch("SAM1", new NumberBound(Comparator.Gt, 10)).Read(Sample(30), scope);
        Expect(!close.Ok, "SAM1 launched from 8 nm");
        ExpectText(close.Detail, "no event ai_launch shooter=SAM1 range_nm > 10 since t=0 (ai_launch at t=20, range_nm 8)");
        Expect(Launch("Bandit1", new NumberBound(Comparator.Lt, 17.7)).Read(Sample(30), scope).Ok is false, "lt is strict");
    }

    static TraceRecord Sample(params (string Path, object Value)[] fields) => Sample(0, fields);

    static TraceRecord Sample(double t, params (string Path, object Value)[] fields) => Record(RecordKinds.Sample, t, fields);

    static TraceRecord Event(double t, string name, params (string Field, object Value)[] fields) => Record(RecordKinds.Event, t, [.. fields, (RecordFields.Name, name)]);

    static TraceRecord Log(double t, string source, string text) =>
        Record(RecordKinds.Log, t, (RecordFields.Level, "Info"), (RecordFields.Source, source), (RecordFields.Text, text));

    static void NearWrapsOnDegrees()
    {
        var north = new FieldCondition { Path = SampleFields.OwnHdgDeg, Op = Comparator.Near, Value = 1.0, Tol = 5 };
        Expect(north.Read(Sample((SampleFields.OwnHdgDeg, 359.0)), NoTrace).Ok, "359 deg should be within 5 of 1 deg");
        var off = new FieldCondition { Path = SampleFields.OwnHdgDeg, Op = Comparator.Near, Value = 350.0, Tol = 5 };
        Expect(off.Read(Sample((SampleFields.OwnHdgDeg, 10.0)), NoTrace) is { Ok: false, Margin: -15 }, "10 deg is 20 from 350 deg");
        var alt = new FieldCondition { Path = SampleFields.OwnAltMslM, Op = Comparator.Near, Value = 1.0, Tol = 5 };
        Expect(!alt.Read(Sample((SampleFields.OwnAltMslM, 359.0)), NoTrace).Ok, "an altitude must not wrap at 360");
    }

    /// <summary>After an ejection a sample has no own.* fields at all, so "not own.alive eq false" must not read as survived.</summary>
    static void NotOverMissingIsFalse()
    {
        var dead = new FieldCondition { Path = SampleFields.OwnAlive, Op = Comparator.Eq, Value = false };
        var off = new FieldCondition { Path = SampleFields.FlyMode, Op = Comparator.Eq, Value = CommandArgs.ModeOff };
        var ejected = Sample((SampleFields.FlyMode, CommandArgs.ModeHold));
        Expect(!dead.Read(ejected, NoTrace).Ok, "a sample without the field must not satisfy the condition");
        var r = new NotCondition(dead).Read(ejected, NoTrace);
        Expect(!r.Ok, "not over a missing field must not pass");
        ExpectText(r.Detail, "not (own.alive missing)");
        Expect(!new NotCondition(new AnyCondition(new Condition[] { dead, off })).Read(ejected, NoTrace).Ok, "not(any(missing, false)) must not pass either");
    }

    static void BoundsAtTheEdge()
    {
        var at = Sample((SampleFields.OwnTasMps, 200.0));
        Expect(!new FieldCondition { Path = SampleFields.OwnTasMps, Op = Comparator.Lt, Value = 200.0 }.Read(at, NoTrace).Ok, "lt 200 at 200");
        Expect(!new FieldCondition { Path = SampleFields.OwnTasMps, Op = Comparator.Gt, Value = 200.0 }.Read(at, NoTrace).Ok, "gt 200 at 200");
        Expect(new FieldCondition { Path = SampleFields.OwnTasMps, Op = Comparator.Between, Value = 200.0, High = 250 }.Read(at, NoTrace).Ok, "between 200 and 250 at 200");
    }

    static void EqOnStrings()
    {
        var type = new FieldCondition { Path = SampleFields.OwnType, Op = Comparator.Eq, Value = "Fighter1" };
        Expect(type.Read(Sample((SampleFields.OwnType, "Fighter1")), NoTrace).Ok, "Fighter1 eq Fighter1");
        Expect(!type.Read(Sample((SampleFields.OwnType, "fighter1")), NoTrace).Ok, "eq is case-sensitive, like jsonKeys");
    }

    static void Combinators()
    {
        var level = new FieldCondition { Path = SampleFields.OwnAltMslM, Op = Comparator.Near, Value = 3000.0, Tol = 100 };
        var wingsLevel = new FieldCondition { Path = SampleFields.OwnRollDeg, Op = Comparator.Near, Value = 0.0, Tol = 5 };
        var banked = Sample((SampleFields.OwnAltMslM, 3010.0), (SampleFields.OwnRollDeg, 30.0));
        Expect(!new AllCondition(new Condition[] { level, wingsLevel }).Read(banked, NoTrace).Ok, "all fails on one false part");
        Expect(new AnyCondition(new Condition[] { level, wingsLevel }).Read(banked, NoTrace).Ok, "any holds on one true part");
        Expect(new NotCondition(wingsLevel).Read(banked, NoTrace).Ok, "not inverts a false part");
        var all = new AllCondition(new Condition[] { level, new NotCondition(wingsLevel) }).Read(banked, NoTrace);
        Expect(all.Ok, "level and not wings-level while banked at 3,010 m");
        ExpectContains(all.Detail, "own.alt_msl_m 3,010 (3,000 +/- 100), not (own.roll_deg 30 (0 +/- 5))");
        ExpectText(string.Join(" ", new AllCondition(new Condition[] { level, new NotCondition(wingsLevel) }).Paths), "own.alt_msl_m own.roll_deg");
        var events = new AllCondition(new Condition[] { new EventCondition { Name = EventNames.WarningOn }, new AnyCondition(new Condition[] { level, new NotCondition(new EventCondition { Name = EventNames.Destroyed }) }) });
        ExpectText(string.Join(" ", events.Events), "warning_on destroyed");
    }

    static void FocusLoss()
    {
        const string step = """{ "check": { "not": { "event": "focus_changed", "focused": false } } }""";
        var check = ScenarioFileTests.Parse(step).Steps[0].Condition!;
        var trace = new List<TraceRecord> { Event(1, EventNames.FocusChanged, (SampleFields.Focused, false)) };
        Expect(!check.Read(Sample(2), new ConditionScope(trace, 0)).Ok, "the trace records a focus loss");
        ExpectContains(ScenarioFileTests.Errors(step.Replace("false", "\"false\""))[0], "focused is a boolean");
    }

    /// <summary>
    /// A pause before the step's window must not satisfy a wait for one; a resume must not satisfy a wait for a pause. As in
    /// a real pause, the pause and the resume carry the same frozen t, so only their order in the trace tells them apart.
    /// </summary>
    static void EventWindowAndFilters()
    {
        var trace = new List<TraceRecord>
        {
            Event(1, EventNames.TimeScale, (RecordFields.From, 1.0), (RecordFields.To, 0.0), (RecordFields.By, EventNames.ByAgentic)),
            Event(1, EventNames.TimeScale, (RecordFields.From, 0.0), (RecordFields.To, 1.0), (RecordFields.By, EventNames.ByAgentic)),
        };
        var paused = new EventCondition { Name = EventNames.TimeScale, Filters = new Dictionary<string, object> { [RecordFields.To] = 0.0, [RecordFields.By] = EventNames.ByAgentic } };
        Expect(paused.Read(Sample(2), new ConditionScope(trace, 0)).Ok, "the pause is inside a window opened before it");
        var late = paused.Read(Sample(2), new ConditionScope(trace, 1));
        Expect(!late.Ok, "only the resume is inside a window opened between the two, and it meets by=agentic alone");
        ExpectText(late.Detail, "no event time_scale to=0 by=agentic since t=1");
        Expect(!paused.Read(Sample(0.5), new ConditionScope(trace, 0)).Ok, "the pause hasn't happened yet at t=0.5");
    }

    static void SinceMark()
    {
        var trace = new List<TraceRecord>
        {
            Event(1, EventNames.TimeScale, (RecordFields.From, 1.0), (RecordFields.To, 0.0), (RecordFields.By, EventNames.ByAgentic)),
            Event(1, EventNames.Mark, (RecordFields.Label, "spawn")),
            Event(2, EventNames.TimeScale, (RecordFields.From, 0.0), (RecordFields.To, 1.0), (RecordFields.By, EventNames.ByGame)),
            Event(4, EventNames.Mark, (RecordFields.Label, "spawn")),
        };
        var anyScale = new EventCondition { Name = EventNames.TimeScale, Since = "spawn" };
        var stepAtTheEnd = new ConditionScope(trace, trace.Count);
        Expect(anyScale.Read(Sample(3), stepAtTheEnd).Ok, "the window opens at the mark at t=1, not at the step's start");
        Expect(!anyScale.Read(Sample(1), stepAtTheEnd).Ok, "a change at the mark's t but written before the mark is outside the window");
        Expect(!anyScale.Read(Sample(5), stepAtTheEnd).Ok, "a later mark with the same label reopens the window at t=4");
        ExpectText(new EventCondition { Name = EventNames.TimeScale, Since = "nowhere" }.Read(Sample(5), new ConditionScope(trace, 0)).Detail, "no mark \"nowhere\" yet");
    }

    static void RestartLog()
    {
        var scenario = ScenarioFileTests.Parse("""
            { "mark": { "label": "reload" } }, { "restart": {} },
            { "check": { "log": "bound", "since": "reload" } }
            """);
        var check = scenario.Steps[2].Condition!;
        var mark = Event(2, "mark", ("label", "reload"));
        var ready = Event(4, "mission_ready");
        var line = Log(3, "Fixture", "bound");
        Expect(check.Read(Sample(5), new ConditionScope([mark, Event(2, "mission_restart"), line, ready], 4)).Ok, "before mission_ready");
        Expect(!check.Read(Sample(5), new ConditionScope([Log(1, "Fixture", "bound"), mark, ready], 3)).Ok, "before the mark");
    }

    static void StartupLog()
    {
        var steps = ScenarioFileTests.Parse("""
            { "check": { "log": "^Fixture loaded$", "source": "NO Agentic Fixture", "since": "launch" } },
            { "check": { "log": "^Fixture loaded$", "source": "NO Agentic Fixture" } },
            { "check": { "log": "earlier session", "since": "launch" } },
            { "check": { "not": { "log": "Exception", "since": "launch" } } }
            """).Steps;
        string log = File.ReadAllText(Fixture("startup.LogOutput.log"));
        var startup = RunPeer.StartupLines(log, @"C:\runs\startup", [])!;
        ExpectText(string.Join(" | ", startup.Select(r => r.Text(RecordFields.Text))),
            @"2 plugins to load | Loading [NO Agentic Fixture 0.1.0] | Fixture loaded | Loading [NO Agentic Framework 0.6.0] | Active, run folder C:\runs\startup");
        Expect(RunPeer.StartupLines(log + "[Info   :My Mo", @"C:\runs\startup", [])?.Count == startup.Count, "a last line caught half written is left to the trace");
        Expect(RunPeer.StartupLines(log, @"C:\runs\earlier", []) is null, "a log whose last session is another run's is no log of this one");

        var trace = new List<TraceRecord> { Sample(4) };
        var step = new ConditionScope(trace, 1) { Startup = startup };
        ExpectText(steps[0].Condition!.Read(Sample(5), step).Detail, "log [Info NO Agentic Fixture] Fixture loaded at t=0");
        var missed = steps[1].Condition!.Read(Sample(5), step);
        Expect(!missed.Ok, "the default window opens at the step");
        ExpectText(missed.Detail, "no log line /^Fixture loaded$/ from NO Agentic Fixture since t=4; one was logged while the game started (a check, require or wait with \"since\": \"launch\" reads from the game's launch)");
        ExpectText(steps[2].Condition!.Read(Sample(5), step).Detail, "no log line /earlier session/ since launch");
        Expect(steps[3].Condition!.Read(Sample(5), step).Ok, "no exception since launch");
        Expect(!steps[3].Condition!.Read(Sample(5), new ConditionScope(trace, 1) { Startup = null }).Ok, "an unread log proves no absence");

        trace.Add(Event(4, EventNames.Mark, (RecordFields.Label, "launch")));
        Expect(!steps[0].Condition!.Read(Sample(5), step).Ok, "a mark labelled launch opens the window, as it did before the word had a meaning");
        ExpectContains(ScenarioFileTests.Errors("{ \"check\": { \"event\": \"damage\", \"since\": \"launch\" } }")[0], "no earlier mark step is labelled \"launch\"");
    }

    static void StartupBrackets()
    {
        string log = File.ReadAllText(Fixture("startup_brackets.LogOutput.log"));
        Reading Absent(string source, string text, string name)
        {
            var absent = new NotCondition(new LogCondition { Pattern = new Regex("^Fixture loaded$"), Source = source, Since = ConditionScope.Launch });
            return absent.Read(Sample(5), new ConditionScope([Sample(4)], 1) { Startup = RunPeer.StartupLines(text, @"C:\runs\startup", [name, Protocol.PluginName]) });
        }

        const string dev = "[Dev] NO Agentic Fixture";
        ExpectText(Absent(dev, log, dev).Detail, "not (log [Info [Dev] NO Agentic Fixture] Fixture loaded at t=0)");
        Expect(!Absent("", log, dev).Ok, "the line is whole without a source too");
        const string unpaired = "Dev] NO Agentic Fixture";
        Expect(!Absent(unpaired, log.Replace(dev, unpaired), unpaired).Ok, "a source the log can't tell from its text proves no absence");
        Expect(!Absent("", log.Replace(dev, "Sub [Dev"), "NO Agentic Fixture").Ok, "nor does a line of a source no plugin has the name of");
    }

    static void StartupSearchedOnce()
    {
        var absent = new NotCondition(new LogCondition { Pattern = new Regex("Exception") });
        var step = new ConditionScope([Sample(4)], 1) { Startup = Enumerable.Range(0, 10_000).Select(i => Log(0, "Fixture", $"line {i}")).ToList() };
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
        {
            Expect(absent.Read(Sample(5), step).Ok, "no exception");
        }

        long mb = (GC.GetAllocatedBytesForCurrentThread() - before) >> 20;
        Expect(mb < 10, $"200 samples over 10,000 startup lines allocated {mb} MB");
    }

    static void StartupNoteWithLaunchMark()
    {
        var step = new ConditionScope([Event(3, EventNames.Mark, (RecordFields.Label, "launch")), Sample(4)], 2) { Startup = [Log(0, "Fixture", "Fixture loaded")] };
        foreach (string? since in new[] { null, ConditionScope.Launch })
        {
            var missed = new LogCondition { Pattern = new Regex("^Fixture loaded$"), Since = since }.Read(Sample(5), step);
            Expect(!missed.Ok, "the mark or the step opens the window");
            ExpectContains(missed.Detail, "; one was logged while the game started (rename the mark \"launch\", then a check, require or wait with \"since\": \"launch\" reads from the game's launch)");
        }
    }

    static void LogPerLine()
    {
        var trace = new List<TraceRecord>
        {
            Log(1, "NO Missile Indicators", "Disabled after an error\n  at NoMissileIndicators.Arrows.Draw ()"),
            Log(2, "NO Map Overhaul", "arrow drawn"),
            Log(2, Protocol.PluginName, "mark arrows on"),
        };
        var frame = new LogCondition { Pattern = new Regex(@"^\s+at NoMissileIndicators\.") };
        Expect(frame.Read(Sample(3), new ConditionScope(trace, 0)).Ok, "the second line of the record matches on its own");
        var anchored = new LogCondition { Pattern = new Regex("^arrow drawn$"), Source = "NO Missile Indicators" };
        Expect(!anchored.Read(Sample(3), new ConditionScope(trace, 0)).Ok, "the matching line came from another source");
        Expect(new LogCondition { Pattern = new Regex("^arrow drawn$") }.Read(Sample(3), new ConditionScope(trace, 0)).Ok, "any source");
        Expect(!new LogCondition { Pattern = new Regex("arrows on") }.Read(Sample(3), new ConditionScope(trace, 0)).Ok, "any source but the framework's own mark echo");
        Expect(new LogCondition { Pattern = new Regex("arrows on"), Source = Protocol.PluginName }.Read(Sample(3), new ConditionScope(trace, 0)).Ok, "the framework's line, named");
    }
}
