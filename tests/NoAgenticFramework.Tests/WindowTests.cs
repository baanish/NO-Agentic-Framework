using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The sim-time rules of wait and check (decision 4), fed samples at 10 Hz.</summary>
internal static class WindowTests
{
    const double MaxGap = 0.3;

    public static readonly (string Name, Action Test)[] All =
    {
        ("hold needs an unbroken run of true samples", HoldNeedsUnbrokenRun),
        ("one false sample inside a for window fails the check", ForWindowBreaks),
        ("within lets the condition come true late, then fails past it", WithinDeadline),
        ("a run begun before the deadline may finish after it", RunMayFinishPastDeadline),
        ("with neither within nor for, the first sample decides", ReadOnce),
        ("two samples further apart than the max gap decide Gap, not a pass", GapIsNotAPass),
        ("accelerated gaps account for every scale segment and preserve sim-time holds and deadlines", ScaleSegments),
        ("while a video records, a gap counts its wall time, so a game drawing ahead of the video's frame rate is no hole and a stopped sampler still is", RecordingGap),
    };

    /// <summary>
    /// A recorded run's samples (t, rt) around a 60 fps video started at t=11.151 (rt 13.758), on a game drawing about 200 fps:
    /// game time ran about 3.3 times wall time, so the 10 Hz samples landed 0.33 s of game time apart.
    /// </summary>
    static void RecordingGap()
    {
        var samples = new[] { (11.368, 13.836), (11.701, 13.936) };
        WindowState FeedRecorded(bool recording)
        {
            var w = new Window(11.151, 0, 1, MaxGap) { Recording = (_, _) => recording, StartWall = 13.758 };
            return samples.Select(s => w.Feed(s.Item1, R(true), s.Item2)).Last();
        }

        Expect(FeedRecorded(recording: true) == WindowState.Pending, "0.33 s of game time over 0.1 s of wall time while recording is no gap");
        Expect(FeedRecorded(recording: false) == WindowState.Gap, "the same samples with no recording are a gap");
        var stopped = new Window(11.151, 0, 1, MaxGap) { Recording = (_, _) => true, StartWall = 13.758 };
        Expect(stopped.Feed(12.8, R(true), 14.258) == WindowState.Gap, "a sampler that stopped for 0.5 s of wall time while the game ran is a gap");
    }

    static Reading R(bool ok) => new(ok, ok ? 1 : -1, ok ? "ok" : "off");

    /// <summary>Feeds samples 0.1 s apart from t=0.1 and returns the state after each.</summary>
    static List<WindowState> Feed(Window w, params bool[] oks) =>
        oks.Select((ok, i) => w.Feed(Math.Round(0.1 * (i + 1), 3), R(ok))).ToList();

    static void HoldNeedsUnbrokenRun()
    {
        var w = new Window(0, 10, 0.5, MaxGap);
        var states = Feed(w, true, true, true, false, true, true, true, true, true, true);
        Expect(states.Take(9).All(s => s == WindowState.Pending), "pending until the second run has lasted 0.5 s: " + string.Join(",", states));
        Expect(states[9] == WindowState.Met, "met at t=1.0, 0.5 s after the run restarted at t=0.5");
        ExpectText(Format.Number(w.HeldFor), "0.5");
    }

    static void ForWindowBreaks()
    {
        var w = new Window(0, 0, 3, MaxGap);
        var states = Feed(w, true, true, true, false);
        Expect(states[3] == WindowState.Failed, "a false sample during for fails at once: " + string.Join(",", states));
        ExpectText(w.Decisive.Detail, "off");
    }

    static void WithinDeadline()
    {
        Expect(Feed(new Window(0, 0.5, 0, MaxGap), false, false, false, true).Last() == WindowState.Met, "true at t=0.4, inside within 0.5");
        Expect(Feed(new Window(0, 0.5, 0, MaxGap), false, false, false, false, false).Last() == WindowState.Failed, "still false at t=0.5");
        Expect(Feed(new Window(0, 0.35, 0, MaxGap), false, false, false, true).Last() == WindowState.Failed, "first true at t=0.4, past within 0.35");
    }

    static void RunMayFinishPastDeadline()
    {
        var states = Feed(new Window(0, 0.3, 0.4, MaxGap), false, false, true, true, true, true, true);
        Expect(states[^1] == WindowState.Met && states.Take(6).All(s => s == WindowState.Pending), "run from t=0.3 meets hold 0.4 at t=0.7: " + string.Join(",", states));
    }

    static void ReadOnce()
    {
        Expect(Feed(new Window(0, 0, 0, MaxGap), false).Single() == WindowState.Failed, "first sample false");
        Expect(Feed(new Window(0, 0, 0, MaxGap), true).Single() == WindowState.Met, "first sample true");
    }

    static void ScaleSegments()
    {
        var w = new Window(0, 0, 1, MaxGap);
        w.TimeScale(0, 4);
        Expect(w.Feed(0.4, R(true)) == WindowState.Pending, "a 0.1 wall-second sample starts the sim-time hold");
        w.TimeScale(0.6, 1);
        w.TimeScale(0.7, 4);
        Expect(w.Feed(1, R(true)) == WindowState.Pending, "0.225 wall seconds across three scale segments is within the gap limit");
        ExpectText(Format.Number(w.HeldFor), "0.6");
        Expect(w.Feed(1.4, R(true)) == WindowState.Met, "one sim second held at t=1.4");

        var gap = new Window(0, 0, 1, MaxGap);
        gap.TimeScale(0, 4);
        Expect(gap.Feed(0.4, R(true)) == WindowState.Pending, "first sample");
        gap.TimeScale(0.6, 1);
        gap.TimeScale(0.9, 4);
        Expect(gap.Feed(1, R(true)) == WindowState.Gap, "0.375 wall seconds is a real gap even with 4x at both samples");

        var boundary = new Window(0, 0, 0, MaxGap);
        boundary.TimeScale(0, 4);
        Expect(boundary.Feed(1.2, R(true)) == WindowState.Met, "exactly three sample periods at 4x is allowed");
        var over = new Window(0, 0, 0, MaxGap);
        over.TimeScale(0, 4);
        Expect(over.Feed(1.204, R(true)) == WindowState.Gap, "a gap one millisecond over three periods is refused");

        var deadline = new Window(0, 0.8, 0, MaxGap);
        deadline.TimeScale(0, 4);
        Expect(deadline.Feed(0.4, R(false)) == WindowState.Pending, "inside the sim-time deadline");
        Expect(deadline.Feed(0.8, R(false)) == WindowState.Failed, "the sim-time deadline is unchanged at 4x");
        var slow = new Window(0, 0, 0, MaxGap);
        slow.TimeScale(0, 0.5);
        Expect(slow.Feed(0.3, R(true)) == WindowState.Met, "slow motion keeps the existing sim-time gap allowance");
    }

    static void GapIsNotAPass()
    {
        var w = new Window(0, 0, 1, MaxGap);
        Expect(w.Feed(0.1, R(true)) == WindowState.Pending, "first sample");
        Expect(w.Feed(0.5, R(true)) == WindowState.Gap, "0.4 s without a sample inside a for window");
        ExpectContains(w.Decisive.Detail, "sample gap of 0.4 s after t=0.1");
    }
}
