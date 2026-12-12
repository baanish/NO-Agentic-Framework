using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Item = System.Collections.Generic.IReadOnlyDictionary<string, object>;

namespace NoAgenticFramework.Shared;

/// <summary>
/// The named checks (decision 4): conditions that need arithmetic rather than one field. The UI ones read the instances
/// listed for a watched name (<c>ui.&lt;name&gt;</c>, Graphic enabled and active) and, where they name one, the known
/// missiles' <c>cam</c> vectors; <c>shot_valid</c> reads an <c>analyze</c> reply; the named values read a log line's number
/// and a slices step's frames events. What a check needs and the trace lacks reads as unreadable, never as a pass.
/// </summary>
public static class NamedChecks
{
    public const string Visible = "visible";
    public const string UiPointsAt = "ui_points_at";
    public const string UiOnEdge = "ui_on_edge";

    /// <summary><c>{ "shot_valid": "T1" }</c>: the latest <c>analyze</c> of that target calls the planned shot valid (<see cref="ShotValidCondition"/>).</summary>
    public const string ShotValid = "shot_valid";

    /// <summary>The named values (<see cref="NamedValue"/>).</summary>
    public const string LogValue = "log_value", OnMinusOff = "on_minus_off", Change = "change", Max = "max";

    // Their arguments.
    public const string WithText = "with_text", WithTextContains = "with_text_contains";
    public const string Ui = "ui";
    public const string Missile = "missile";
    public const string TolDeg = "tol_deg";
    public const string Edge = "edge";
    public const string Match = "match", Field = "field";

    /// <summary>The labels a slices step gives its slices' frames events, which <see cref="OnMinusOffCondition"/> reads.</summary>
    public const string On = "on", Off = "off";

    /// <summary>A slices step's side for slice <paramref name="i"/>: on, off, off, on, repeated, so a steady drift lands on both sides alike.</summary>
    public static string SliceSide(int i) => i % 4 is 0 or 3 ? On : Off;

    public const string Top = "top", Bottom = "bottom", Left = "left", Right = "right";

    public static readonly string[] Edges = { Top, Bottom, Left, Right };

    /// <summary>An instance sits on an edge when its rect reaches within this many pixels of it.</summary>
    public const double EdgeTolPx = 4;

    /// <summary>The edges an instance's rect reaches, top-left origin like the PNGs, on a screen of <paramref name="w"/> by <paramref name="h"/> pixels.</summary>
    public static List<string> EdgesReached(double x, double y, double wPx, double hPx, double w, double h) =>
        new (string Edge, bool Reached)[]
        {
            (Top, y - hPx / 2 <= EdgeTolPx), (Bottom, y + hPx / 2 >= h - EdgeTolPx),
            (Left, x - wPx / 2 <= EdgeTolPx), (Right, x + wPx / 2 >= w - EdgeTolPx),
        }.Where(e => e.Reached).Select(e => e.Edge).ToList();

    /// <summary>
    /// Pairs each instance with one missile and returns each pair's error in degrees: the rotation that points an instance's
    /// up axis along the missile's <c>cam</c> vector against its <c>rot_deg</c>. Of the pairings, it takes the one whose worst
    /// error is least; closest pair first is not enough, since arrows at 0 and 8 degrees for missiles at 6 and 14 would pair
    /// 8 with 6 (off by 2) and leave 0 with 14 (off by 14), where 0 with 6 and 8 with 14 are off by 6 each. An instance or a
    /// missile left over when the lists differ in length stays unpaired; an instance with no <c>rot_deg</c> pairs last.
    /// </summary>
    internal static List<(Item Instance, Item Missile, double Expected, double Error)> Pair(IReadOnlyList<Item> instances, IReadOnlyList<Item> missiles)
    {
        var expected = missiles.Select(m => ObservationRules.ScreenDeg(Num(m, CamX)!.Value, Num(m, CamY)!.Value)).ToArray();
        var error = instances.Select(i => expected.Select(e => Math.Abs(FieldCondition.AngleDelta(Num(i, SampleFields.RotDeg) ?? double.NaN, e))).ToArray()).ToArray();
        int size = Math.Min(instances.Count, missiles.Count);
        var limits = error.SelectMany(row => row).Where(e => !double.IsNaN(e)).Distinct().OrderBy(e => e).Append(double.NaN);
        foreach (double limit in limits)
        {
            if (MatchWithin(error, missiles.Count, size, limit) is { } owner)
            {
                return Enumerable.Range(0, missiles.Count).Where(m => owner[m] >= 0)
                    .Select(m => (instances[owner[m]], missiles[m], expected[m], error[owner[m]][m])).OrderBy(p => p.Item4).ToList();
            }
        }

        return new List<(Item, Item, double, double)>();
    }

    /// <summary>
    /// For each missile the instance it is matched with (-1 for none) in a matching of <paramref name="size"/> pairs that uses
    /// only errors up to <paramref name="limit"/> (any error when it is NaN), found by augmenting paths; null when none exists.
    /// </summary>
    static int[]? MatchWithin(double[][] error, int missiles, int size, double limit)
    {
        var owner = Enumerable.Repeat(-1, missiles).ToArray();
        bool Allowed(int i, int m) => double.IsNaN(limit) || error[i][m] <= limit;
        bool Augment(int i, bool[] tried)
        {
            for (int m = 0; m < missiles; m++)
            {
                if (Allowed(i, m) && !tried[m])
                {
                    tried[m] = true;
                    if (owner[m] < 0 || Augment(owner[m], tried))
                    {
                        owner[m] = i;
                        return true;
                    }
                }
            }

            return false;
        }

        int matched = Enumerable.Range(0, error.Length).Count(i => Augment(i, new bool[missiles]));
        return matched >= size ? owner : null;
    }

    internal static readonly string CamX = SampleFields.Cam + "." + SampleFields.X, CamY = SampleFields.Cam + "." + SampleFields.Y;

    internal static double? Num(Item item, string key) => item.TryGetValue(key, out var v) && v is double d ? d : null;

    internal static bool IsVisible(Item item) => item.TryGetValue(SampleFields.Visible, out var v) && v is true;

    internal static string Where(Item i) => $"x_px {Fmt(i, SampleFields.XPx)}, y_px {Fmt(i, SampleFields.YPx)}";

    /// <summary>An instance as a detail names it: where it is, and what decides whether it can be seen.</summary>
    internal static string Describe(Item i) => !i.ContainsKey(SampleFields.XPx) && i.TryGetValue(SampleFields.Text, out var text)
        ? $"text \"{text}\""
        : $"{Where(i)} ({Fmt(i, SampleFields.WPx)} by {Fmt(i, SampleFields.HPx)} px), alpha {Fmt(i, SampleFields.Alpha)}, canvas {Fmt(i, SampleFields.Canvas)}"
            + $"{(i.TryGetValue(SampleFields.Culled, out var culled) && culled is true ? ", culled by a RectMask2D" : "")}{TextPart(i)}";

    internal static string TextPart(Item i) => i.TryGetValue(SampleFields.Text, out var t) ? $", text \"{t}\"" : "";

    internal static string Label(Item missile) => missile.TryGetValue(SampleFields.Name, out var n) ? (string)n : $"missile {Fmt(missile, SampleFields.Id)}";

    internal static string Fmt(Item i, string key) => i.TryGetValue(key, out var v) ? Format.Value(v) : "?";

    /// <summary>The known missiles the check is about: the one named, or every one; a reading instead when one can't be used.</summary>
    internal static List<Item>? Missiles(TraceRecord sample, string? named, out Reading why)
    {
        why = new Reading(false, double.NegativeInfinity, $"{SampleFields.ThreatsMissiles} missing");
        if (!sample.Lists.TryGetValue(SampleFields.ThreatsMissiles, out var known))
        {
            return null;
        }

        var missiles = known.Where(m => named is null || (m.TryGetValue(SampleFields.Name, out var n) && (string)n == named)).ToList();
        if (named is not null && missiles.Count == 0)
        {
            why = new Reading(false, double.NegativeInfinity, $"{named} is not among the known missiles");
            return null;
        }

        if (missiles.FirstOrDefault(m => Num(m, CamX) is null || Num(m, CamY) is null) is { } blind)
        {
            why = new Reading(false, double.NegativeInfinity, $"{Label(blind)} has no cam: its HUD marker shows no position");
            return null;
        }

        return missiles;
    }
}

/// <summary>A check over the instances listed for a watched name; a sample that lists none for it reads as unreadable.</summary>
public abstract class UiCheck : Condition
{
    public string Ui { get; init; } = "";

    public override IEnumerable<string> Paths => new[] { $"{SampleFields.Ui}.{Ui}.{SampleFields.Count}", $"{SampleFields.Ui}.{Ui}.{SampleFields.EnabledCount}" };

    public sealed override Reading Read(TraceRecord sample, ConditionScope scope) =>
        sample.Lists.TryGetValue($"{SampleFields.Ui}.{Ui}", out var listed)
            ? ReadListed(sample, listed, listed.Where(NamedChecks.IsVisible).ToList())
            : new Reading(false, double.NegativeInfinity, $"{SampleFields.Ui}.{Ui} missing");

    /// <summary>Reads the sample's <paramref name="listed"/> instances, of which <paramref name="seen"/> are the visible ones.</summary>
    protected abstract Reading ReadListed(TraceRecord sample, IReadOnlyList<Item> listed, List<Item> seen);
}

/// <summary>
/// <c>{ "visible": "&lt;ui&gt;" }</c>: at least one visible instance; with <c>"with_text": true</c> one with any text, with a
/// string one with exactly that text; with <c>"with_text_contains"</c> one whose text holds that string, case included.
/// </summary>
public sealed class VisibleCondition : UiCheck
{
    /// <summary>Null: any visible instance. Empty: one with any text. Otherwise one with exactly this text.</summary>
    public string? WithText { get; init; }

    /// <summary>When set, one whose text holds this string, compared ordinally; <see cref="WithText"/> is then null.</summary>
    public string? WithTextContains { get; init; }

    protected override Reading ReadListed(TraceRecord sample, IReadOnlyList<Item> listed, List<Item> seen)
    {
        var hit = seen.FirstOrDefault(i => (WithText is null && WithTextContains is null)
            || (i.TryGetValue(SampleFields.Text, out var t) && t is string text
                && (WithTextContains is not null ? text.Contains(WithTextContains)
                    : WithText!.Length == 0 ? text.Length > 0 : text == WithText)));
        if (hit is not null)
        {
            string where = hit.ContainsKey(SampleFields.XPx) ? $" at {NamedChecks.Where(hit)}" : "";
            return new Reading(true, 0, $"{Ui} visible{where}{NamedChecks.TextPart(hit)}");
        }

        string wanted = WithTextContains is not null ? $" with text containing \"{WithTextContains}\""
            : WithText is null ? "" : WithText.Length == 0 ? " with text" : $" with text \"{WithText}\"";
        if (WithTextContains is not null && seen.Count > 1
            && ObservationRules.JoinUiText(seen.Select(i => i.GetValueOrDefault(SampleFields.Text) as string ?? "")).Contains(WithTextContains))
        {
            return new Reading(false, -1, $"no visible {Ui}{wanted}: text spans visible instances; if they share a parent, watch it with ui_container");
        }

        return new Reading(false, -1, seen.Count > 0 ? $"no visible {Ui}{wanted}: {NamedChecks.Describe(seen[0])}"
            : listed.Count == 0 ? $"no visible {Ui}: none listed (no matching instance is enabled and active)"
            : $"no visible {Ui}: {listed.Count} listed, the first{(listed[0].ContainsKey(SampleFields.XPx) ? " at" : ":")} {NamedChecks.Describe(listed[0])}");
    }
}

/// <summary>
/// <c>{ "ui_points_at": { "ui": "&lt;ui&gt;", "missile": "m1", "tol_deg": 15 } }</c>: the visible instances pair one to one
/// with the named missile (every known missile when <c>missile</c> is left out), each instance's <c>rot_deg</c> within
/// <c>tol_deg</c> of the rotation that points its up axis along the missile's <c>cam</c> vector.
/// </summary>
public sealed class PointsAtCondition : UiCheck
{
    public string? Missile { get; init; }
    public double TolDeg { get; init; }

    public override IEnumerable<string> Paths => base.Paths
        .Concat(Missile is null ? Array.Empty<string>() : new[] { $"{SampleFields.ThreatsMissiles}.{Missile}.{NamedChecks.CamX}", $"{SampleFields.ThreatsMissiles}.{Missile}.{NamedChecks.CamY}" });

    protected override Reading ReadListed(TraceRecord sample, IReadOnlyList<Item> listed, List<Item> seen)
    {
        if (NamedChecks.Missiles(sample, Missile, out var why) is not { } missiles)
        {
            return why;
        }

        if (missiles.Count == 0)
        {
            return new Reading(false, -1, $"no known missile for {Ui} to point at ({seen.Count} visible)");
        }

        if (seen.Count != missiles.Count)
        {
            return new Reading(false, -1, $"{seen.Count} visible {Ui} for {missiles.Count} missile{(missiles.Count == 1 ? "" : "s")}");
        }

        var pairs = NamedChecks.Pair(seen, missiles);
        if (pairs.Any(p => double.IsNaN(p.Error)))
        {
            var blind = pairs.First(p => double.IsNaN(p.Error));
            return new Reading(false, -1, $"{Ui} at {NamedChecks.Where(blind.Instance)} has no rot_deg, so where it points can't be judged");
        }

        var worst = pairs.OrderByDescending(p => p.Error).First();
        double margin = TolDeg - worst.Error;
        return new Reading(margin >= 0, margin,
            $"{Ui} rot_deg {NamedChecks.Fmt(worst.Instance, SampleFields.RotDeg)} vs {NamedChecks.Label(worst.Missile)} {Format.Number(worst.Expected)}"
            + $" (off by {Format.Number(worst.Error)}, tol {Format.Number(TolDeg)}){(pairs.Count > 1 ? $", the worst of {pairs.Count}" : "")}");
    }
}

/// <summary>
/// <c>{ "shot_valid": "T1" }</c>: the latest <c>analyze target=T1</c> the game answered, at or before the sample, calls the
/// shot it planned valid: the player's selected station then at T1, judged by <see cref="AiRules.Shot"/> from the numbers the
/// reply carries (the game's CombatAI opportunity and intercept, the range, the angle off the nose and the speed against the
/// weapon's limits), so a stored trace judges the same way. No such reply reads as unreadable, so <c>not</c> over it stays false.
/// </summary>
public sealed class ShotValidCondition : Condition
{
    public string Target { get; init; } = "";

    public override Reading Read(TraceRecord sample, ConditionScope scope)
    {
        string Reply(string field) => RecordFields.Reply + "." + field;
        var analyzed = scope.Records.LastOrDefault(r => r.Kind == RecordKinds.Command && r.AtOrBefore(sample) && r.Text(RecordFields.Name) == CommandNames.Analyze
            && r.Text(Reply(ReplyFields.Target)) == Target && r.Fields.TryGetValue(Reply(ReplyFields.Ok), out var ok) && ok is true);
        double? Get(string field) => analyzed is not null && analyzed.Fields.TryGetValue(Reply(field), out var v) && v is double d ? d : null;
        if (analyzed is null || Get(ReplyFields.Opportunity) is not { } opportunity || Get(ReplyFields.RangeM) is not { } range || Get(ReplyFields.MinRangeM) is not { } min
            || Get(ReplyFields.MaxRangeM) is not { } max || Get(ReplyFields.AngleDeg) is not { } angle || Get(ReplyFields.MaxAngleDeg) is not { } maxAngle
            || Get(ReplyFields.SpeedMps) is not { } speed || Get(ReplyFields.MinSpeedMps) is not { } minSpeed)
        {
            return new Reading(false, double.NegativeInfinity, $"no analyze of {Target} answered by t={Format.Number(sample.T)}");
        }

        double? intercept = Get(ReplyFields.Intercept);
        var (valid, why) = AiRules.Shot(opportunity, intercept, range, min, max, angle, maxAngle, speed, minSpeed);
        return new Reading(valid, valid ? 0 : -1, $"analyze {Target} at t={Format.Number(analyzed.T)} with {analyzed.Text(Reply(ReplyFields.Weapon))}: {why}"
            + $" (opportunity {Format.Number(opportunity)}{(intercept is { } i ? $", intercept {Format.Number(i)}" : "")}, {Format.Number(range)} m of {Format.Number(min)}"
            + $" to {Format.Number(max)}, {Format.Number(angle)} deg of {Format.Number(maxAngle)})");
    }
}

/// <summary>
/// <c>{ "ui_on_edge": { "ui": "&lt;ui&gt;", "missile": "m2", "edge": "bottom" } }</c>: the missile's instance reaches the named
/// screen edge. Instances carry no missile, so its instance is the one paired with it when the visible instances pair one
/// to one with every known missile that has a <c>cam</c>, by the pairing whose worst rotation error is least; none paired with it is a fail. Rotation
/// can't tell apart missiles whose markers lie in nearly the same screen direction.
/// </summary>
public sealed class OnEdgeCondition : UiCheck
{
    public string Missile { get; init; } = "";
    public string Edge { get; init; } = "";

    protected override Reading ReadListed(TraceRecord sample, IReadOnlyList<Item> listed, List<Item> seen)
    {
        if (NamedChecks.Missiles(sample, Missile, out var why) is not { } missiles)
        {
            return why;
        }

        if (!sample.Fields.TryGetValue($"{SampleFields.Screen}.{SampleFields.WPx}", out var w) || !sample.Fields.TryGetValue($"{SampleFields.Screen}.{SampleFields.HPx}", out var h))
        {
            return new Reading(false, double.NegativeInfinity, $"{SampleFields.Screen} missing");
        }

        // A missile without a cam has no HUD position, so a mod draws it no instance: it stays out of the pairing.
        var withCam = sample.Lists[SampleFields.ThreatsMissiles].Where(m => NamedChecks.Num(m, NamedChecks.CamX) is not null && NamedChecks.Num(m, NamedChecks.CamY) is not null).ToList();
        if (NamedChecks.Pair(seen, withCam).FirstOrDefault(p => ReferenceEquals(p.Missile, missiles[0])).Instance is not { } i)
        {
            return new Reading(false, -1, $"no visible {Ui} for {Missile}");
        }

        double Get(string key) => NamedChecks.Num(i, key) ?? double.NaN;
        var reached = NamedChecks.EdgesReached(Get(SampleFields.XPx), Get(SampleFields.YPx), Get(SampleFields.WPx), Get(SampleFields.HPx), (double)w, (double)h);
        bool ok = reached.Contains(Edge);
        string on = reached.Count > 0 ? $"the {string.Join(" and ", reached)} edge" : "no edge";
        return new Reading(ok, ok ? 0 : -1,
            $"{Ui} for {Missile} at {NamedChecks.Where(i)} ({NamedChecks.Fmt(i, SampleFields.WPx)} by {NamedChecks.Fmt(i, SampleFields.HPx)} px) on {on}{(ok ? "" : ", not " + Edge)}");
    }
}

/// <summary>
/// A named value (decision 4): one number read from the trace since the step's window opened (or since a mark), judged by its
/// <see cref="Bound"/> in a condition and read as it is by a record step. No value reads as unreadable, so <c>not</c> over it
/// stays false.
/// </summary>
public abstract class NamedValue : Condition
{
    /// <summary>The comparator, held as a field condition; null in a record step.</summary>
    public FieldCondition? Bound { get; init; }

    public string? Since { get; init; }

    /// <summary>What it reads, as a detail and the records name it.</summary>
    public abstract string Of { get; }

    /// <summary>The value, or null, and what it came from or why there is none.</summary>
    public (double? Value, string From) Value(TraceRecord sample, ConditionScope scope) =>
        scope.Since(Since, sample) is { } from ? ValueFrom(sample, scope, from) : (null, $"no mark \"{Since}\" yet");

    /// <summary>The value from the records after position <paramref name="from"/>, up to the sample.</summary>
    protected abstract (double? Value, string From) ValueFrom(TraceRecord sample, ConditionScope scope, int from);

    public override Reading Read(TraceRecord sample, ConditionScope scope)
    {
        var (value, from) = Value(sample, scope);
        return value is { } v && Bound?.Judge(v, Of) is { } r ? r with { Detail = $"{r.Detail}: {from}" } : new Reading(false, double.NegativeInfinity, $"{Of} none: {from}");
    }
}

/// <summary>
/// <c>{ "log_value": { "match": "&lt;regex with a group&gt;", "gt": 0 } }</c>: the first capture group of the latest matching log
/// line, from <see cref="Source"/> or any but the framework's own, read as a number.
/// </summary>
public sealed class LogValueCondition : NamedValue
{
    public Regex Pattern { get; init; } = new("");
    public string Source { get; init; } = "";

    public override string Of => $"{NamedChecks.LogValue} /{Pattern}/";

    public override IEnumerable<string> Sources => Source.Length > 0 ? new[] { Source } : Array.Empty<string>();

    protected override (double? Value, string From) ValueFrom(TraceRecord sample, ConditionScope scope, int from)
    {
        var (record, line) = LogCondition.Lines(scope, from, sample, Source).LastOrDefault(l => Pattern.IsMatch(l.Line));
        if (record is null)
        {
            return (null, $"no matching log line{(Source.Length > 0 ? " from " + Source : "")} since t={Format.Number(scope.OpenedAt(from))}");
        }

        string group = Pattern.Match(line).Groups[1].Value, at = $"\"{line}\" at t={Format.Number(record.T)}";
        return double.TryParse(group, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? (v, at) : (null, $"\"{group}\" is not a number in {at}");
    }
}

/// <summary>
/// <c>{ "on_minus_off": { "field": "mean_ms", "since": "ab", "gt": 1.5 } }</c>: a frames field's mean over the slices labelled
/// on minus its mean over those labelled off, each slice counted once, so a slices step's on, off, off, on order cancels a
/// steady drift, and a cost the harness adds to both sides cancels too.
/// </summary>
public sealed class OnMinusOffCondition : NamedValue
{
    public string Field { get; init; } = EventFields.MeanMs;

    public override string Of => $"{NamedChecks.OnMinusOff} {Field}";

    protected override (double? Value, string From) ValueFrom(TraceRecord sample, ConditionScope scope, int from)
    {
        var slices = scope.Records.Skip(from).Where(r => r.Kind == RecordKinds.Event && r.AtOrBefore(sample) && r.Text(RecordFields.Name) == EventNames.Frames).ToList();
        int dropped = scope.ExcludeContaminated ? slices.RemoveAll(r => MeasurementWindows.Frames(scope.Records, r).Contaminated) : 0;
        List<double> Side(string label) => slices.Where(r => r.Text(RecordFields.Label) == label && r.Fields.ContainsKey(Field)).Select(r => (double)r.Fields[Field]).ToList();
        static string Figures(List<double> v) => v.Count == 0 ? "no slices" : $"{Format.Number(v.Average())} over {v.Count} slices ({string.Join(", ", v.Select(Format.Number))})";
        var (on, off) = (Side(NamedChecks.On), Side(NamedChecks.Off));
        string figures = $"on {Figures(on)}, off {Figures(off)}";
        if (dropped > 0) figures += $"; dropped {dropped} contaminated slices";
        return on.Count == 0 || off.Count == 0 ? (null, $"{figures} since t={Format.Number(scope.OpenedAt(from))}") : (on.Average() - off.Average(), figures);
    }
}

/// <summary>
/// <c>{ "change": { "path": "own.pos.x", "since": "frozen", "near": 0, "tol": 0.5 } }</c>: how far a number path moved, its
/// value on the sample minus its value on the first record after the mark that carries the path, an angle wrapped into
/// [-180, 180). The sample itself is that first record when none came before it, so it reads 0.
/// </summary>
public sealed class ChangeCondition : NamedValue
{
    public string Path { get; init; } = "";

    public override string Of => $"{NamedChecks.Change} {Path}";

    public override IEnumerable<string> Paths => new[] { Path };

    protected override (double? Value, string From) ValueFrom(TraceRecord sample, ConditionScope scope, int from)
    {
        var first = scope.Records.Skip(from).TakeWhile(r => !ReferenceEquals(r, sample)).FirstOrDefault(r => r.Fields.ContainsKey(Path)) ?? sample;
        if (first.Fields.GetValueOrDefault(Path) is not double was || sample.Fields.GetValueOrDefault(Path) is not double now)
        {
            return (null, $"{Path} is no number on the sample or the first after t={Format.Number(scope.OpenedAt(from))}");
        }

        double change = Path.EndsWith("_deg", StringComparison.Ordinal) ? FieldCondition.AngleDelta(now, was) : now - was;
        return (change, $"{Path} {Format.Number(was)} at t={Format.Number(first.T)}, {Format.Number(now)} at t={Format.Number(sample.T)}");
    }
}

/// <summary>
/// <c>{ "max": { "path": "own.missiles.1.speed_mps", "since": "fire" } }</c>: a number path's highest value on the records
/// after the mark up to the sample, so a value gone by the sample (a missile that has hit) still reads. The records are the
/// samples, so a peak between two of them reads as the higher of the two.
/// </summary>
public sealed class MaxCondition : NamedValue
{
    public string Path { get; init; } = "";

    public override string Of => $"{NamedChecks.Max} {Path}";

    public override IEnumerable<string> Paths => new[] { Path };

    protected override (double? Value, string From) ValueFrom(TraceRecord sample, ConditionScope scope, int from)
    {
        TraceRecord? at = null;
        int count = 0;
        foreach (var record in scope.Records.Skip(from).TakeWhile(r => !ReferenceEquals(r, sample)).Append(sample))
        {
            if (record.Fields.GetValueOrDefault(Path) is double value)
            {
                count++;
                if (at is null || value > (double)at.Fields[Path])
                {
                    at = record;
                }
            }
        }

        return at is null ? (null, $"{Path} is no number on any record since t={Format.Number(scope.OpenedAt(from))}")
            : ((double)at.Fields[Path], $"{Path} at t={Format.Number(at.T)}, the highest of {count} records since t={Format.Number(scope.OpenedAt(from))}");
    }
}
