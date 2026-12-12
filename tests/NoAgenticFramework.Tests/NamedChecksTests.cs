using System.Text.RegularExpressions;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;
using Rules = NoAgenticFramework.Shared.ObservationRules;

namespace NoAgenticFramework.Tests;

/// <summary>The named checks over UI readback and the visibility rule behind them, on samples written the way the plugin writes them, and the named values.</summary>
internal static class NamedChecksTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("an instance is visible only with its canvases on, alpha above zero and its rect partly on screen", VisibilityRule),
        ("ui_points_at pairs instances with missiles one to one and reports the worst angle", PointsAtPairs),
        ("ui_points_at and ui_on_edge fail closed on a missing list, a missile without cam, or no missile", PointsAtFailsClosed),
        ("visible says why nothing is visible, and with_text needs the text", VisibleWithText),
        ("a container's text preserves child order with one space between nonblank labels", UiContainerText),
        ("a phrase split across visible labels fails with a ui_container hint", SplitLabelHint),
        ("on recorded samples the arrow points at m1 within 1 deg, and sits on the bottom edge for a missile astern and below", RecordedArrow),
        ("ui_on_edge judges the arrow paired with its missile among every known missile, fails when none is, and names every edge the rect reaches", OnEdgePairsAmongAllMissiles),
        ("the ui listing filters by name in any case, orders by path and caps; a watch matching nothing names the closest", Discovery),
        ("a watch refuses a name no graphic carries unless absent_ok, and an absent name's empty list reads not visible", AbsentWatch),
        ("on_minus_off takes each side's mean over its slices, so on, off, off, on cancels a steady drift, and one side alone is unreadable", OnMinusOff),
        ("log_value reads the latest matching line's first group as a number, compared like a field; no line or no number is unreadable", LogValue),
        ("a frames event's mean, 95th and 99th percentile, by nearest rank", FrameStats),
        ("change is a path's value on the sample less its value on the first record after the mark, an angle wrapped, and 0 on that first record", Change),
        ("max is a path's highest value on the records after the mark, still read once the path is gone, and unreadable when no record holds it", Max),
    };

    /// <summary>Samples 0.1 s apart of a missile launched at 220 m/s that speeds up to 690 m/s and hits, with a mark before the launch and a faster sample before it.</summary>
    static void Max()
    {
        const string Speed = "own.missiles.1.speed_mps";
        var trace = new List<TraceRecord>
        {
            Record(RecordKinds.Sample, 0, (Speed, 900.0)),
            Record(RecordKinds.Event, 0, (RecordFields.Name, EventNames.Mark), (RecordFields.Label, "fire")),
            Record(RecordKinds.Sample, 0.1, ("own.missiles.count", 0.0)),
            Record(RecordKinds.Sample, 0.2, (Speed, 220.0)),
            Record(RecordKinds.Sample, 0.3, (Speed, 690.0)),
            Record(RecordKinds.Sample, 0.4, (Speed, 640.0)),
            Record(RecordKinds.Sample, 0.5, ("own.missiles.count", 0.0)),
        };
        var scope = new ConditionScope(trace, 0);
        var peak = new MaxCondition { Path = Speed, Since = "fire", Bound = new FieldCondition { Op = Comparator.Eq, Value = 690.0 } }.Read(trace[6], scope);
        Expect(peak.Ok, peak.Detail);
        ExpectText(peak.Detail, "max own.missiles.1.speed_mps 690 (= 690): own.missiles.1.speed_mps at t=0.3, the highest of 3 records since t=0");
        ExpectText(new MaxCondition { Path = Speed, Since = "fire" }.Value(trace[3], scope).Value?.ToString() ?? "none", "220");
        ExpectText(new MaxCondition { Path = Speed, Since = "fire" }.Value(trace[2], scope).From, "own.missiles.1.speed_mps is no number on any record since t=0");
    }

    /// <summary>Samples 0.1 s apart of an aircraft flying north at 200 m/s, turning from heading 358 to 2, with a mark after the first.</summary>
    static void Change()
    {
        var trace = new List<TraceRecord>
        {
            Record(RecordKinds.Sample, 0, ("own.pos.z", 100.0), ("own.hdg_deg", 358.0)),
            Record(RecordKinds.Event, 0, (RecordFields.Name, EventNames.Mark), (RecordFields.Label, "m")),
            Record(RecordKinds.Sample, 0.1, ("own.pos.z", 120.0), ("own.hdg_deg", 358.0)),
            Record(RecordKinds.Sample, 0.2, ("own.pos.z", 140.0), ("own.hdg_deg", 0.0)),
            Record(RecordKinds.Sample, 0.3, ("own.pos.z", 160.0), ("own.hdg_deg", 2.0)),
        };
        var scope = new ConditionScope(trace, 0);
        var moved = new ChangeCondition { Path = "own.pos.z", Since = "m", Bound = new FieldCondition { Op = Comparator.Near, Value = 40.0, Tol = 1e-9 } }.Read(trace[4], scope);
        Expect(moved.Ok, moved.Detail);
        ExpectText(moved.Detail, "change own.pos.z 40 (40 +/- 0): own.pos.z 120 at t=0.1, 160 at t=0.3");
        Expect(new ChangeCondition { Path = "own.hdg_deg", Since = "m", Bound = new FieldCondition { Op = Comparator.Near, Value = 4.0, Tol = 1e-9 } }.Read(trace[4], scope).Ok,
            "358 to 2 deg is a change of 4");
        Expect(new ChangeCondition { Path = "own.pos.z", Since = "m", Bound = new FieldCondition { Op = Comparator.Eq, Value = 0.0 } }.Read(trace[2], scope).Ok,
            "the first sample after the mark reads 0");
        ExpectText(new ChangeCondition { Path = "own.pos.x", Since = "m", Bound = new FieldCondition { Op = Comparator.Eq, Value = 0.0 } }.Read(trace[4], scope).Detail,
            "change own.pos.x none: own.pos.x is no number on the sample or the first after t=0");
    }

    /// <summary>Eight slices whose frame time drifts up 0.1 ms a slice, with a 2 ms cost on the on side.</summary>
    static void OnMinusOff()
    {
        var slices = Enumerable.Range(0, 8).Select(i => Record(RecordKinds.Event, i, (RecordFields.Name, EventNames.Frames), (RecordFields.Label, NamedChecks.SliceSide(i)),
            (EventFields.MeanMs, 3 + 0.1 * i + (NamedChecks.SliceSide(i) == NamedChecks.On ? 2.0 : 0)))).ToList();
        ExpectText(string.Join(" ", slices.Select(s => s.Text(RecordFields.Label))), "on off off on on off off on");
        var after = Record(RecordKinds.Sample, 8);
        var cost = new OnMinusOffCondition { Field = EventFields.MeanMs, Bound = new FieldCondition { Op = Comparator.Near, Value = 2.0, Tol = 1e-9 } };
        var r = cost.Read(after, new ConditionScope(slices, 0));
        Expect(r.Ok, r.Detail);
        ExpectText(r.Detail, "on_minus_off mean_ms 2 (2 +/- 0): on 5.35 over 4 slices (5, 5.3, 5.4, 5.7), off 3.35 over 4 slices (3.1, 3.2, 3.5, 3.6)");
        Expect(!new OnMinusOffCondition { Field = EventFields.MeanMs, Bound = new FieldCondition { Op = Comparator.Gt, Value = 2.5 } }.Read(after, new ConditionScope(slices, 0)).Ok,
            "2 ms is not above 2.5");

        var onAlone = new ConditionScope(slices.Where(s => s.Text(RecordFields.Label) == NamedChecks.On).ToList(), 0);
        var none = cost.Read(after, onAlone);
        Expect(!none.Ok && double.IsNegativeInfinity(none.Margin) && !new NotCondition(cost).Read(after, onAlone).Ok, "one side alone is unreadable, and not over it stays false");
        ExpectText(none.Detail, "on_minus_off mean_ms none: on 5.35 over 4 slices (5, 5.3, 5.4, 5.7), off no slices since t=0");
    }

    static void LogValue()
    {
        TraceRecord Log(double t, string text, string source = "NO Agentic Fixture") =>
            Record(RecordKinds.Log, t, (RecordFields.Level, "Info"), (RecordFields.Source, source), (RecordFields.Text, text));
        var trace = new List<TraceRecord>
        {
            Log(1, "Fixture busy wait 2 ms per frame"), Log(2, "Fixture busy wait 0.5 ms per frame\nat its second line"),
            Log(3, "Fixture busy wait 9 ms per frame", Protocol.PluginName), Log(4, "unrelated"),
        };
        var at5 = Record(RecordKinds.Sample, 5);
        var busy = new Regex("^Fixture busy wait ([0-9.]+) ms per frame$");
        var r = new LogValueCondition { Pattern = busy, Bound = new FieldCondition { Op = Comparator.Near, Value = 0.5, Tol = 0.01 } }.Read(at5, new ConditionScope(trace, 0));
        Expect(r.Ok, r.Detail);
        ExpectText(r.Detail, "log_value /^Fixture busy wait ([0-9.]+) ms per frame$/ 0.5 (0.5 +/- 0.01): \"Fixture busy wait 0.5 ms per frame\" at t=2");
        Expect(!new LogValueCondition { Pattern = busy, Bound = new FieldCondition { Op = Comparator.Gt, Value = 1.0 } }.Read(at5, new ConditionScope(trace, 0)).Ok,
            "the latest line's 0.5 is not above 1, though an earlier line's 2 is");
        Expect(new LogValueCondition { Pattern = busy, Source = Protocol.PluginName, Bound = new FieldCondition { Op = Comparator.Eq, Value = 9.0 } }.Read(at5, new ConditionScope(trace, 0)).Ok,
            "the framework's own line only when its source is named");

        var word = new LogValueCondition { Pattern = new Regex("^(Fixture) busy"), Bound = new FieldCondition { Op = Comparator.Gt, Value = 0.0 } }.Read(at5, new ConditionScope(trace, 0));
        Expect(!word.Ok && double.IsNegativeInfinity(word.Margin), "a group that is no number is unreadable");
        ExpectText(word.Detail, "log_value /^(Fixture) busy/ none: \"Fixture\" is not a number in \"Fixture busy wait 0.5 ms per frame\" at t=2");
        ExpectText(new LogValueCondition { Pattern = busy, Bound = new FieldCondition { Op = Comparator.Gt, Value = 0.0 } }.Read(at5, new ConditionScope(trace, 3)).Detail,
            "log_value /^Fixture busy wait ([0-9.]+) ms per frame$/ none: no matching log line since t=3");
    }

    static void FrameStats()
    {
        var (mean, p95, _) = Rules.FrameStats(Enumerable.Range(1, 20).Select(i => (float)i).Reverse().ToList());
        Expect(mean == 10.5 && p95 == 19, $"1 to 20 ms: mean {mean}, p95 {p95}, not 10.5 and 19");
        var (_, p95Of200, p99) = Rules.FrameStats(Enumerable.Range(1, 200).Select(i => (float)i).Reverse().ToList());
        Expect(p95Of200 == 190 && p99 == 198, $"1 to 200 ms: p95 {p95Of200}, p99 {p99}, not 190 and 198");
        Expect(Rules.FrameStats(new List<float> { 2.5f }) == (2.5, 2.5, 2.5), "one frame is its own mean and percentiles");
    }

    /// <summary>
    /// Samples from real fixture runs: observe.sample.jsonl from 20261001-194752-arrow_points_at_missile with m1 behind and to
    /// the left, ui.samples.jsonl from 20261001-194838-arrow_on_bottom_edge with m2 astern and below.
    /// </summary>
    static void RecordedArrow()
    {
        var points = LoadTrace("observe.sample.jsonl").Single();
        var at = new PointsAtCondition { Ui = "AgenticFixtureArrow", Missile = "m1", TolDeg = 15 }.Read(points, NoTrace);
        Expect(at.Ok && at.Margin > 14, at.Detail);
        ExpectText(at.Detail, "AgenticFixtureArrow rot_deg 85.51 vs m1 85.53 (off by 0.02, tol 15)");

        var astern = LoadTrace("ui.samples.jsonl").Single();
        Expect(new OnEdgeCondition { Ui = "AgenticFixtureArrow", Missile = "m2", Edge = "bottom" }.Read(astern, NoTrace).Ok, "m2 astern and below: the bottom edge");
        ExpectText(new OnEdgeCondition { Ui = "AgenticFixtureArrow", Missile = "m2", Edge = "top" }.Read(astern, NoTrace).Detail,
            "AgenticFixtureArrow for m2 at x_px 640, y_px 703.3 (33.3 by 33.3 px) on the bottom edge, not top");
    }

    const string Arrow = """{"visible":true,"x_px":640,"y_px":Y,"w_px":32,"h_px":40,"rot_deg":ROT,"alpha":1,"canvas":true}""";
    const string M1 = """{"id":41,"name":"m1","marker":"live","cam":{"x":-0.4,"y":0.1,"z":-0.9}}""";
    const string M2 = """{"id":42,"marker":"live","cam":{"x":0.5,"y":-0.5,"z":-0.7}}""";

    static TraceRecord Sample(string arrows, string missiles = "[]") =>
        TraceFile.Parse("""{"k":"s","t":1,"screen":{"w_px":1280,"h_px":720},"threats":{"missiles":""" + missiles + ""","rwr":[]},"ui":{"Arrow":""" + arrows + "}}");

    /// <summary>An arrow turned to <paramref name="rot"/>, by default pinned on the bottom edge.</summary>
    static string At(double rot, double y = 700) =>
        Arrow.Replace("ROT", rot.ToString(System.Globalization.CultureInfo.InvariantCulture)).Replace("Y", y.ToString(System.Globalization.CultureInfo.InvariantCulture));

    static void VisibilityRule()
    {
        Expect(Rules.UiVisible(true, false, 1, 640, 360, 32, 32, 1280, 720), "centred, opaque, canvas on");
        Expect(!Rules.UiVisible(false, false, 1, 640, 360, 32, 32, 1280, 720), "a disabled canvas hides it");
        Expect(!Rules.UiVisible(true, false, 0, 640, 360, 32, 32, 1280, 720), "alpha 0 hides it");
        Expect(!Rules.UiVisible(true, true, 1, 640, 360, 32, 32, 1280, 720), "a RectMask2D culling it hides it, on screen and opaque");
        Expect(Rules.UiVisible(true, false, 0.01, 1290, 360, 32, 32, 1280, 720), "a rect 6 px over the right edge is still partly on screen");
        Expect(new[] { (1297.0, 360.0), (-16.0, 360.0), (640.0, -16.0), (640.0, 736.0) }.All(p => !Rules.UiVisible(true, false, 1, p.Item1, p.Item2, 32, 32, 1280, 720)),
            "a rect just past the right, left, top or bottom edge is not");
        Expect(Rules.UiVisible(true, false, 1, 640, 720, 32, 40, 1280, 720), "an arrow pinned on the bottom edge, half on screen");
    }

    /// <summary>m1's cam points up-left (76 deg as rot_deg measures), m2's down-right (225 deg); each arrow pairs with its own missile.</summary>
    static void PointsAtPairs()
    {
        var two = Sample($"[{At(220)},{At(77)}]", $"[{M1},{M2}]");
        var all = new PointsAtCondition { Ui = "Arrow", TolDeg = 15 }.Read(two, NoTrace);
        Expect(all.Ok && Math.Abs(all.Margin - 10) < 0.01, $"worst is m2 off by 5: {all.Detail}");
        ExpectText(all.Detail, "Arrow rot_deg 220 vs missile 42 225 (off by 5, tol 15), the worst of 2");
        var tight = new PointsAtCondition { Ui = "Arrow", TolDeg = 4 }.Read(two, NoTrace);
        Expect(!tight.Ok && tight.Margin < 0, "5 deg off fails a 4 deg tolerance");
        ExpectText(new PointsAtCondition { Ui = "Arrow", Missile = "m1", TolDeg = 15 }.Read(two, NoTrace).Detail, "2 visible Arrow for 1 missile");

        var flipped = new PointsAtCondition { Ui = "Arrow", Missile = "m1", TolDeg = 15 }.Read(Sample($"[{At(256)}]", $"[{M1},{M2}]"), NoTrace);
        Expect(!flipped.Ok, "an arrow turned around is 180 deg off");
        ExpectText(flipped.Detail, "Arrow rot_deg 256 vs m1 75.96 (off by 179.96, tol 15)");

        // Closest pair first would take 8 with 6 and leave 0 with 14, off by 14; 0 with 6 and 8 with 14 are off by 6 each.
        const string At6 = """{"id":51,"name":"a","marker":"live","cam":{"x":-0.1045,"y":0.9945,"z":-0.1}}""";
        const string At14 = """{"id":52,"name":"b","marker":"live","cam":{"x":-0.2419,"y":0.9703,"z":-0.1}}""";
        var crossed = new PointsAtCondition { Ui = "Arrow", TolDeg = 7 }.Read(Sample($"[{At(0)},{At(8)}]", $"[{At6},{At14}]"), NoTrace);
        Expect(crossed.Ok && Math.Abs(crossed.Margin - 1) < 0.05, $"the pairing off by 6 each passes a 7 deg tolerance: {crossed.Detail}");

        string blind = At(220).Replace("\"rot_deg\":220,", "").Replace("\"rot_deg\":220", "");
        Expect(!blind.Contains("rot_deg"), "the fixture arrow drops its rot_deg");
        var unread = new PointsAtCondition { Ui = "Arrow", TolDeg = 15 }.Read(Sample($"[{blind},{At(77)}]", $"[{M1},{M2}]"), NoTrace);
        Expect(!unread.Ok, $"an arrow with no rot_deg can't pass beside a good one: {unread.Detail}");
        ExpectContains(unread.Detail, "has no rot_deg");
    }

    static void PointsAtFailsClosed()
    {
        var noUi = TraceFile.Parse("""{"k":"s","t":1,"screen":{"w_px":1280,"h_px":720},"threats":{"missiles":[],"rwr":[]}}""");
        var missing = new PointsAtCondition { Ui = "Arrow", TolDeg = 15 }.Read(noUi, NoTrace);
        Expect(!missing.Ok && double.IsNegativeInfinity(missing.Margin), "no ui list is unreadable");
        Expect(!new NotCondition(new VisibleCondition { Ui = "Arrow" }).Read(noUi, NoTrace).Ok, "not visible over a missing list stays false");
        Expect(new NotCondition(new VisibleCondition { Ui = "Arrow" }).Read(Sample("[]"), NoTrace).Ok, "not visible over an empty list holds");

        var blind = new PointsAtCondition { Ui = "Arrow", Missile = "m1", TolDeg = 15 }.Read(Sample($"[{At(76)}]", """[{"id":41,"name":"m1","marker":"none"}]"""), NoTrace);
        ExpectText(blind.Detail, "m1 has no cam: its HUD marker shows no position");
        Expect(double.IsNegativeInfinity(blind.Margin), "a missile without cam is unreadable");
        ExpectText(new PointsAtCondition { Ui = "Arrow", Missile = "m1", TolDeg = 15 }.Read(Sample($"[{At(76)}]"), NoTrace).Detail, "m1 is not among the known missiles");
        var none = new PointsAtCondition { Ui = "Arrow", TolDeg = 15 }.Read(Sample("[]"), NoTrace);
        Expect(!none.Ok, "no missile and no arrow is no pass");
        ExpectText(new OnEdgeCondition { Ui = "Arrow", Missile = "m1", Edge = "bottom" }.Read(Sample("[]", $"[{M1}]"), NoTrace).Detail, "no visible Arrow for m1");
    }

    static void VisibleWithText()
    {
        var hidden = Sample("""[{"visible":false,"x_px":640,"y_px":200,"w_px":120,"h_px":30,"rot_deg":0,"alpha":0,"canvas":true,"culled":true,"text":"SEEDED"}]""");
        var r = new VisibleCondition { Ui = "Arrow" }.Read(hidden, NoTrace);
        ExpectText(r.Detail, "no visible Arrow: 1 listed, the first at x_px 640, y_px 200 (120 by 30 px), alpha 0, canvas true, culled by a RectMask2D, text \"SEEDED\"");
        var shown = Sample("""[{"visible":true,"x_px":640,"y_px":200,"w_px":120,"h_px":30,"rot_deg":0,"alpha":1,"canvas":true,"text":"SEEDED"}]""");
        ExpectText(new VisibleCondition { Ui = "Arrow", WithText = "SEEDED" }.Read(shown, NoTrace).Detail, "Arrow visible at x_px 640, y_px 200, text \"SEEDED\"");
        Expect(new VisibleCondition { Ui = "Arrow", WithText = "" }.Read(shown, NoTrace).Ok, "any text");
        ExpectText(new VisibleCondition { Ui = "Arrow", WithText = "OTHER" }.Read(shown, NoTrace).Detail,
            "no visible Arrow with text \"OTHER\": x_px 640, y_px 200 (120 by 30 px), alpha 1, canvas true, text \"SEEDED\"");
        Expect(!new VisibleCondition { Ui = "Arrow", WithText = "" }.Read(Sample($"[{At(0)}]"), NoTrace).Ok, "an arrow has no text");
        ExpectText(new VisibleCondition { Ui = "Arrow", WithTextContains = "EED" }.Read(shown, NoTrace).Detail, "Arrow visible at x_px 640, y_px 200, text \"SEEDED\"");
        Expect(new VisibleCondition { Ui = "Arrow", WithTextContains = "SEEDED" }.Read(shown, NoTrace).Ok, "the whole text contains itself");
        ExpectText(new VisibleCondition { Ui = "Arrow", WithTextContains = "eed" }.Read(shown, NoTrace).Detail,
            "no visible Arrow with text containing \"eed\": x_px 640, y_px 200 (120 by 30 px), alpha 1, canvas true, text \"SEEDED\"");
        Expect(!new VisibleCondition { Ui = "Arrow", WithTextContains = "SEEDED" }.Read(hidden, NoTrace).Ok, "a hidden instance's text is not read");
        Expect(!new VisibleCondition { Ui = "Arrow", WithTextContains = "A" }.Read(Sample($"[{At(0)}]"), NoTrace).Ok, "an arrow has no text to contain it");
    }

    static void SplitLabelHint()
    {
        var sample = TraceFile.Parse(File.ReadAllText(Fixture("split_label.json")));
        var match = new VisibleCondition { Ui = "Label", WithTextContains = "mod version. Receive only. Waiting for teammates" };
        var result = match.Read(sample, NoTrace);
        Expect(!result.Ok, "no single label contains the phrase");
        ExpectContains(result.Detail, "text spans visible instances; if they share a parent, watch it with ui_container");
    }

    static void UiContainerText()
    {
        ExpectText(Rules.JoinUiText(new[] { " FIRST \n", "\t", " SECOND  LINE " }), "FIRST SECOND  LINE");
        var combined = Sample("""[{"visible":true,"text":"FIRST SECOND  LINE"}]""");
        var match = new VisibleCondition { Ui = "Arrow", WithTextContains = "FIRST SECOND" };
        ExpectText(match.Read(combined, NoTrace).Detail, "Arrow visible, text \"FIRST SECOND  LINE\"");
        var separate = Sample("""[{"visible":true,"text":"FIRST"},{"visible":true,"text":"SECOND  LINE"}]""");
        Expect(!match.Read(separate, NoTrace).Ok, "a match cannot span different instances");
    }

    const string M2Named = """{"id":42,"name":"m2","marker":"live","cam":{"x":0.5,"y":-0.5,"z":-0.7}}""";

    /// <summary>
    /// m1's marker is up-left (rot 75.96), m2's down-right (rot 225). Pairing the arrows with m2 alone, or taking a sole arrow
    /// as m2's, passed a mod that drew m2 no arrow or put m2's on the wrong edge.
    /// </summary>
    static void OnEdgePairsAmongAllMissiles()
    {
        var mineOnly = Sample($"[{At(76)}]", $"[{M1},{M2Named}]");
        var none = new OnEdgeCondition { Ui = "Arrow", Missile = "m2", Edge = "bottom" }.Read(mineOnly, NoTrace);
        Expect(!none.Ok, "the one arrow on the bottom edge points at m1, so m2 has none");
        ExpectText(none.Detail, "no visible Arrow for m2");
        Expect(new OnEdgeCondition { Ui = "Arrow", Missile = "m1", Edge = "bottom" }.Read(mineOnly, NoTrace).Ok, "m1's arrow is on the bottom edge");

        var both = Sample($"[{At(76)},{At(225, y: 20)}]", $"[{M1},{M2Named}]");
        ExpectText(new OnEdgeCondition { Ui = "Arrow", Missile = "m2", Edge = "bottom" }.Read(both, NoTrace).Detail,
            "Arrow for m2 at x_px 640, y_px 20 (32 by 40 px) on the top edge, not bottom");

        // A missile without a cam has no marker to draw an arrow toward, so it stays out of the pairing.
        var blindM2 = Sample($"[{At(76)}]", $"[{M1},{M2Blind}]");
        ExpectText(new OnEdgeCondition { Ui = "Arrow", Missile = "m1", Edge = "bottom" }.Read(blindM2, NoTrace).Detail,
            "Arrow for m1 at x_px 640, y_px 700 (32 by 40 px) on the bottom edge");
        ExpectText(string.Join(" ", NamedChecks.EdgesReached(2, 2, 10, 10, 1280, 720)), "top left");
        ExpectText(string.Join(" ", NamedChecks.EdgesReached(640, 360, 10, 10, 1280, 720)), "");
    }

    /// <summary>
    /// A typo must never pass as a hidden element, so a watch refuses a name no graphic carries; absent_ok is the scenario saying
    /// the name may never appear, and the readback then lists it with no instances, which no visible check can pass.
    /// </summary>
    static void AbsentWatch()
    {
        var names = new List<string> { "AgenticFixtureArrow", "AgenticFixtureLabel" };
        ExpectText(Rules.WatchRefusal(new[] { "AgenticFixtureButton", "AgenticFixtureArrow" }, names, absentOk: false) ?? "",
            "no UI graphic is named AgenticFixtureButton (closest: AgenticFixtureArrow, AgenticFixtureLabel). Watch the GameObject that holds the Image or text,"
            + " once the mod has made it; call ui filter=<part of a name> lists them; absent_ok=true watches a name that may never appear");
        Expect(Rules.WatchRefusal(new[] { "AgenticFixtureButton" }, names, absentOk: true) is null, "absent_ok watches a name no graphic carries");
        Expect(Rules.WatchRefusal(names, names, absentOk: false) is null, "names that exist are watched without absent_ok");
        var absent = new VisibleCondition { Ui = "Arrow" }.Read(Sample("[]"), NoTrace);
        Expect(!absent.Ok, "an absent name is not visible");
        ExpectText(absent.Detail, "no visible Arrow: none listed (no matching instance is enabled and active)");
    }

    const string M2Blind = """{"id":42,"name":"m2","marker":"none"}""";

    /// <summary>
    /// The <c>ui</c> command's listing gets the graphics in name order, which is not their path order; a refused watch's
    /// closest names get them reversed, so two names at the same edit distance must fall back to name order.
    /// </summary>
    static void Discovery()
    {
        var graphics = new List<(string, string, bool)> { ("AgenticFixtureArrow", "Canvas/B/AgenticFixtureArrow", false), ("AgenticFixtureLabel", "Canvas/A/AgenticFixtureLabel", true) };
        var (fixture, none) = Rules.UiListing(graphics, "AGENTICFIXTURE", 250);
        ExpectText($"{string.Join(" ", fixture.Select(g => g.Name))} +{none}", "AgenticFixtureLabel AgenticFixtureArrow +0");
        var (capped, more) = Rules.UiListing(graphics, "", 1);
        ExpectText($"{string.Join(" ", capped.Select(g => g.Name))} +{more}", "AgenticFixtureLabel +1");
        ExpectText(string.Join(" ", Rules.UiListing(graphics, "arrow", 250).Listed.Select(g => g.Name)), "AgenticFixtureArrow");

        var names = graphics.Select(g => g.Item1).Reverse().ToList();
        ExpectText(string.Join(" ", Rules.ClosestNames("AgenticFixtureCanvas", names)), "AgenticFixtureArrow AgenticFixtureLabel");
        ExpectText(Rules.ClosestNames("agenticfixturelabels", names)[0], "AgenticFixtureLabel");
        ExpectText(Rules.ClosestNames("arrow", names)[0], "AgenticFixtureArrow");
    }
}
