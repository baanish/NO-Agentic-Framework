using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace NoAgenticFramework.Shared;

/// <summary>One trace line: its kind, its times, and every scalar field flattened to a dotted path ("own.alt_msl_m").</summary>
public sealed class TraceRecord
{
    public string Kind { get; init; } = "";

    /// <summary>Scaled sim seconds.</summary>
    public double T { get; init; }

    /// <summary>Values are double, bool or string.</summary>
    public IReadOnlyDictionary<string, object> Fields { get; init; } = new Dictionary<string, object>();

    public IReadOnlyList<string> NonScalarModPaths { get; init; } = Array.Empty<string>();

    /// <summary>Every list of objects by its path ("ui.NoMissileIndicator", "threats.missiles"), each item's fields flattened like <see cref="Fields"/>; named checks read these.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>> Lists { get; init; } =
        new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, object>>>();

    public string Text(string path) => Fields.TryGetValue(path, out var v) ? Format.Value(v) : "";

    /// <summary>How many log lines this record stands for: its <see cref="RecordFields.Repeat"/> count, or 1.</summary>
    public int Occurrences => Fields.TryGetValue(RecordFields.Repeat, out var v) && v is double n ? (int)n : 1;

    /// <summary>
    /// Whether this record was written no later than the frame of <paramref name="other"/>: by sim time, and at one sim time
    /// by frame, since every frame of a freeze or pause carries the same t. A record without a frame is bounded by t alone.
    /// </summary>
    public bool AtOrBefore(TraceRecord other) => T < other.T || (T == other.T && !(Frame > other.Frame));

    double? Frame => Fields.TryGetValue(RecordFields.Frame, out var f) && f is double n ? n : null;
}

public enum Comparator { Eq, Lt, Gt, Between, Near }

/// <summary>One reading of a condition on one sample. Margin is how far inside the bound the value sat; negative means outside.</summary>
public readonly record struct Reading(bool Ok, double Margin, string Detail);

/// <summary>
/// What a condition sees besides the sample: the trace so far, and the position in it where its step's event window opened. A
/// position, not a sim time: while paused every record carries the same t, and only file order still says what came first.
/// </summary>
public sealed class ConditionScope(IReadOnlyList<TraceRecord> records, int from)
{
    public IReadOnlyList<TraceRecord> Records { get; } = records;
    public int From { get; } = from;
    public bool ExcludeContaminated { get; init; }

    /// <summary>The <c>"since"</c> of a log condition that reads from the game's launch, unless a mark step has that label.</summary>
    public const string Launch = "launch";

    /// <summary>
    /// The lines BepInEx's own log held when the ready gate passed, null when it couldn't be read. Kept apart from
    /// <see cref="Records"/>: the trace lacks what plugins logged before the framework loaded, and only log conditions read these.
    /// </summary>
    public IReadOnlyList<TraceRecord>? Startup { get; init; } = Array.Empty<TraceRecord>();

    /// <summary>
    /// Where the window opens for a condition with an optional <c>"since"</c> mark: <see cref="From"/>, or right after the
    /// latest <c>mark</c> event with that label at or before <paramref name="sample"/>'s frame; null when that mark isn't in the trace yet.
    /// </summary>
    public int? Since(string? mark, TraceRecord sample) => Since(mark, r => r.AtOrBefore(sample));

    /// <summary>
    /// <see cref="Since(string?, TraceRecord)"/> bounded by sim time alone, for a scenario-local check, whose scope
    /// <see cref="Through"/> already ends at its sample's frame.
    /// </summary>
    public int? Since(string? mark, double t) => Since(mark, r => r.T <= t);

    int? Since(string? mark, Func<TraceRecord, bool> upTo)
    {
        if (mark is null)
        {
            return From;
        }

        for (int i = Records.Count - 1; i >= 0; i--)
        {
            var r = Records[i];
            if (r.Kind == RecordKinds.Event && upTo(r) && r.Text(RecordFields.Name) == EventNames.Mark && r.Text(RecordFields.Label) == mark)
            {
                return i + 1;
            }
        }

        return null;
    }

    /// <summary>
    /// This scope with only the records up to <paramref name="sample"/>'s frame, for a scenario-local check: it may bound its
    /// reads by sim time alone, which while frozen would reach the later frames of the batch read with the sample.
    /// </summary>
    public ConditionScope Through(TraceRecord sample)
    {
        int end = Records.Count;
        while (end > 0 && !Records[end - 1].AtOrBefore(sample))
        {
            end--;
        }

        return new ConditionScope(new Prefix(Records, end), From) { ExcludeContaminated = ExcludeContaminated, Startup = Startup };
    }

    /// <summary>
    /// The first <paramref name="count"/> records of <paramref name="all"/>, read in place: a check reads on every sample, so a
    /// copy would grow with the run. An <see cref="IList{T}"/>, so LINQ's Skip jumps to an index instead of walking to it.
    /// </summary>
    sealed class Prefix(IReadOnlyList<TraceRecord> all, int count) : IReadOnlyList<TraceRecord>, IList<TraceRecord>
    {
        public int Count => count;

        public bool IsReadOnly => true;

        public TraceRecord this[int index]
        {
            get => index >= 0 && index < count ? all[index] : throw new ArgumentOutOfRangeException(nameof(index));
            set => throw new NotSupportedException();
        }

        public int IndexOf(TraceRecord item)
        {
            for (int i = 0; i < count; i++)
            {
                if (ReferenceEquals(all[i], item))
                {
                    return i;
                }
            }

            return -1;
        }

        public bool Contains(TraceRecord item) => IndexOf(item) >= 0;

        public void CopyTo(TraceRecord[] array, int arrayIndex)
        {
            for (int i = 0; i < count; i++)
            {
                array[arrayIndex + i] = all[i];
            }
        }

        public IEnumerator<TraceRecord> GetEnumerator()
        {
            for (int i = 0; i < count; i++)
            {
                yield return all[i];
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        public void Add(TraceRecord item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public void Insert(int index, TraceRecord item) => throw new NotSupportedException();
        public bool Remove(TraceRecord item) => throw new NotSupportedException();
        public void RemoveAt(int index) => throw new NotSupportedException();
    }

    /// <summary>The sim time of the record just before position <paramref name="from"/>, for "since t=" in a detail.</summary>
    public double OpenedAt(int from) => from > 0 ? Records[from - 1].T : 0;
}

/// <summary>A condition read on one sample (decision 4): a field, an event, a log line, or a combination of them.</summary>
public abstract class Condition
{
    public abstract Reading Read(TraceRecord sample, ConditionScope scope);

    /// <summary>The sample paths this condition reads, which story.md shows at the step's decision.</summary>
    public virtual IEnumerable<string> Paths => Array.Empty<string>();

    /// <summary>The events this condition waits on, which the ready gate needs bound.</summary>
    public virtual IEnumerable<string> Events => Array.Empty<string>();

    /// <summary>The log sources this condition names, which the ready gate needs to exist: a source no log carries matches nothing, which <c>not</c> would read as a pass.</summary>
    public virtual IEnumerable<string> Sources => Array.Empty<string>();
}

public sealed class MissingCondition(string path) : Condition
{
    public override IEnumerable<string> Paths => new[] { path };

    public override Reading Read(TraceRecord sample, ConditionScope scope)
    {
        if (sample.Fields.TryGetValue(path, out var value))
        {
            return new Reading(false, -1, $"{path} {Format.Value(value)} (expected missing)");
        }

        return sample.NonScalarModPaths.Contains(path)
            ? new Reading(false, -1, $"{path} present (expected missing)")
            : new Reading(true, 0, $"{path} missing");
    }
}

/// <summary>A condition on one sample field. <c>near</c> on a <c>_deg</c> field compares with angle wrap.</summary>
public sealed class FieldCondition : Condition
{
    public string Path { get; init; } = "";
    public Comparator Op { get; init; }

    /// <summary>The bound: a number for every comparator, or a string or bool for <c>eq</c>.</summary>
    public object Value { get; init; } = 0.0;

    public double Tol { get; init; }
    public double High { get; init; }

    public override IEnumerable<string> Paths => new[] { Path };

    public override Reading Read(TraceRecord sample, ConditionScope scope) =>
        sample.Fields.TryGetValue(Path, out var actual) ? Judge(actual) : new Reading(false, double.NegativeInfinity, $"{Path} missing");

    /// <summary>A value read for <see cref="Path"/>, or for the named value <paramref name="of"/>, against the bound.</summary>
    public Reading Judge(object actual, string? of = null)
    {
        string detail = $"{of ?? Path} {Format.Value(actual)} ({Bound()})";
        if (Op == Comparator.Eq && Value is not double)
        {
            bool same = Equals(actual, Value);
            return new Reading(same, same ? 0 : -1, detail);
        }

        if (actual is not double v)
        {
            return new Reading(false, double.NegativeInfinity, $"{Path} {Format.Value(actual)} is not a number ({Bound()})");
        }

        double bound = (double)Value;
        double margin = Op switch
        {
            Comparator.Eq => -Math.Abs(v - bound),
            Comparator.Lt => bound - v,
            Comparator.Gt => v - bound,
            Comparator.Between => Math.Min(v - bound, High - v),
            _ => Tol - Math.Abs(Path.EndsWith("_deg", StringComparison.Ordinal) ? AngleDelta(v, bound) : v - bound),
        };
        bool ok = Op switch
        {
            Comparator.Eq => v == bound,
            Comparator.Lt or Comparator.Gt => margin > 0,
            _ => margin >= 0,
        };
        return new Reading(ok, margin, detail);
    }

    /// <summary>The signed difference a minus b, wrapped into [-180, 180).</summary>
    public static double AngleDelta(double a, double b) => ((a - b) % 360 + 540) % 360 - 180;

    string Bound() => Op switch
    {
        Comparator.Eq => "= " + Format.Value(Value),
        Comparator.Lt => "< " + Format.Value(Value),
        Comparator.Gt => "> " + Format.Value(Value),
        Comparator.Between => $"{Format.Value(Value)} to {Format.Value(High)}",
        _ => $"{Format.Value(Value)} +/- {Format.Value(Tol)}",
    };
}

/// <summary>
/// An event filter on a number field that compares instead of equalling: <c>{ "range_nm": { "between": [10, 20] } }</c>, or
/// <c>lt</c> or <c>gt</c> with one number (<see cref="Low"/>).
/// </summary>
public sealed record NumberBound(Comparator Op, double Low, double High = 0)
{
    public bool Holds(object value) => value is double v && Op switch
    {
        Comparator.Lt => v < Low,
        Comparator.Gt => v > Low,
        _ => v >= Low && v <= High,
    };

    public override string ToString() => Op switch
    {
        Comparator.Lt => "< " + Format.Number(Low),
        Comparator.Gt => "> " + Format.Number(Low),
        _ => $"{Format.Number(Low)} to {Format.Number(High)}",
    };
}

/// <summary>An event since the step's window opened (or since a mark) whose fields equal every filter, or hold its <see cref="NumberBound"/>.</summary>
public sealed class EventCondition : Condition
{
    public string Name { get; init; } = "";
    public IReadOnlyDictionary<string, object> Filters { get; init; } = new Dictionary<string, object>();
    public string? Since { get; init; }

    public override IEnumerable<string> Events => new[] { Name };

    /// <summary>The event's name and its filters, as a detail names them.</summary>
    public string What => Name + string.Concat(Filters.Select(f => f.Value is NumberBound b ? $" {f.Key} {b}" : $" {f.Key}={Format.Value(f.Value)}"));

    public override Reading Read(TraceRecord sample, ConditionScope scope)
    {
        if (scope.Since(Since, sample) is not { } from)
        {
            return new Reading(false, -1, $"no mark \"{Since}\" yet");
        }

        var named = Named(sample, scope, from).ToList();
        var hit = named.FirstOrDefault(Holds);
        if (hit is not null)
        {
            return new Reading(true, 0, $"event {What} at t={Format.Number(hit.T)}{Bounded(hit)}");
        }

        // The event that came closest: every equality filter met, a bound broken; its values say by how much.
        return new Reading(false, -1, $"no event {What} since t={Format.Number(scope.OpenedAt(from))}"
            + (named.LastOrDefault() is { } near ? $" ({Name} at t={Format.Number(near.T)}{Bounded(near)})" : ""));
    }

    /// <summary>The latest matching event up to the sample, and how many matched, for a record step; null when none did or the mark isn't in the trace yet.</summary>
    public (TraceRecord Latest, int Count)? Latest(TraceRecord sample, ConditionScope scope)
    {
        var matched = scope.Since(Since, sample) is { } from ? Named(sample, scope, from).Where(Holds).ToList() : new List<TraceRecord>();
        return matched.Count > 0 ? (matched[^1], matched.Count) : null;
    }

    /// <summary>This event since <paramref name="from"/> up to the sample, every equality filter met.</summary>
    IEnumerable<TraceRecord> Named(TraceRecord sample, ConditionScope scope, int from)
    {
        int end = scope.Records.Count;
        if (Name == EventNames.TrackEnd)
        {
            bool restart = Filters.TryGetValue(EventFields.Reason, out var reason) && reason is CommandNames.Restart;
            int missionStart = from;
            for (int i = from; i < end; i++)
            {
                var record = scope.Records[i];
                if (record == sample)
                {
                    end = i;
                    break;
                }
                if (record.Kind == RecordKinds.Event && record.Text(RecordFields.Name) == EventNames.MissionRestart && record.AtOrBefore(sample))
                {
                    from = restart ? missionStart : i + 1;
                    missionStart = i + 1;
                }
            }
        }
        return scope.Records.Skip(from).Take(end - from).Where(r => r.Kind == RecordKinds.Event && r.AtOrBefore(sample)
            && r.Text(RecordFields.Name) == Name && Filters.All(f => f.Value is NumberBound || (r.Fields.TryGetValue(f.Key, out var v) && Equals(v, f.Value))));
    }

    bool Holds(TraceRecord e) => Filters.All(f => f.Value is not NumberBound bound || (e.Fields.TryGetValue(f.Key, out var v) && bound.Holds(v)));

    /// <summary>", range_nm 17.7" for each field a <see cref="NumberBound"/> filters, as the event carried it.</summary>
    string Bounded(TraceRecord e) => string.Concat(Filters.Where(f => f.Value is NumberBound).Select(f => $", {f.Key} {e.Text(f.Key)}"));
}

/// <summary>
/// A record step's reading (decision 4): a path's value on the sample (or the truth record, for a truth path), one field of
/// the latest event since a mark that matches the filters, or a named value. It always holds, since a record judges nothing;
/// the value is null when the path, the event or the named value is absent, which the detail says.
/// </summary>
public sealed class RecordCondition : Condition
{
    /// <summary>The path read, or null for an event's field.</summary>
    public string? Path { get; init; }

    public EventCondition? Event { get; init; }

    /// <summary>The field of <see cref="Event"/> read.</summary>
    public string Field { get; init; } = "";

    /// <summary>A named value read, or null.</summary>
    public NamedValue? Named { get; init; }

    /// <summary>What it reads, as the records name it: the path, the named value, or the event's name and field.</summary>
    public string Of => Path ?? Named?.Of ?? $"{Event!.Name}.{Field}";

    public override IEnumerable<string> Paths => Path is null ? Named?.Paths ?? Array.Empty<string>() : new[] { Path };

    public override IEnumerable<string> Events => Event?.Events ?? Array.Empty<string>();

    public override IEnumerable<string> Sources => Named?.Sources ?? Array.Empty<string>();

    public object? Value(TraceRecord sample, ConditionScope scope) => Path is not null
        ? sample.Fields.TryGetValue(Path, out var v) ? v : null
        : Named is not null ? Named.Value(sample, scope).Value
        : Event!.Latest(sample, scope) is { } hit && hit.Latest.Fields.TryGetValue(Field, out var f) ? f : null;

    public override Reading Read(TraceRecord sample, ConditionScope scope)
    {
        if (Path is not null)
        {
            return new Reading(true, 0, $"{Path} {(Value(sample, scope) is { } v ? Format.Value(v) : "missing")}");
        }

        if (Named is not null)
        {
            var (value, from) = Named.Value(sample, scope);
            return new Reading(true, 0, $"{Of} {(value is { } v ? Format.Number(v) : "none")}: {from}");
        }

        string since = Event!.Since is { } mark ? $" since \"{mark}\"" : "";
        return Event.Latest(sample, scope) is not { } hit ? new Reading(true, 0, $"{Of} none: no {Event.What} event{since}")
            : new Reading(true, 0, $"{Of} {(hit.Latest.Fields.TryGetValue(Field, out var f) ? Format.Value(f) : "missing")}"
                + $" (the latest of {hit.Count} {Event.Name} event{(hit.Count == 1 ? "" : "s")}{since}, at t={Format.Number(hit.Latest.T)})");
    }
}

/// <summary>
/// A log line since the step's window opened (or since a mark) matching a regex, from one source, or from any source but
/// the framework's own: its <c>mark &lt;label&gt;</c> echo would otherwise meet a pattern taken from the scenario's own label.
/// Each line of a record is matched on its own.
/// </summary>
public sealed class LogCondition : Condition
{
    public Regex Pattern { get; init; } = new("");
    public string Source { get; init; } = "";
    public string? Since { get; init; }

    public override IEnumerable<string> Sources => Source.Length > 0 ? new[] { Source } : Array.Empty<string>();

    /// <summary>Opens the detail of a reading since launch with no startup log, which decides nothing about the mod.</summary>
    public const string StartupUnread = "the run's LogOutput.log could not be read";

    /// <summary>The last <see cref="ConditionScope.Startup"/> searched and its matching line: it never changes in a run, and a check reads on every sample.</summary>
    (IReadOnlyList<TraceRecord> Lines, TraceRecord? Hit)? searched;

    TraceRecord? StartupHit(IReadOnlyList<TraceRecord> startup, TraceRecord sample)
    {
        if (searched?.Lines != startup)
        {
            searched = (startup, Lines(new ConditionScope(startup, 0), 0, sample, Source).FirstOrDefault(l => Pattern.IsMatch(l.Line)).Record);
        }

        return searched.Value.Hit;
    }

    public override Reading Read(TraceRecord sample, ConditionScope scope)
    {
        string what = $"/{Pattern}/{(Source.Length > 0 ? " from " + Source : "")}";
        int? opened = scope.Since(Since, sample);
        bool launch = opened is null && Since == ConditionScope.Launch;
        if (launch && scope.Startup is null)
        {
            return new Reading(false, double.NegativeInfinity, StartupUnread + " for what was logged at launch (missing, locked, over 64 MB, another run's, or a line's source can't be told from its text: an unpaired bracket, or a space at either end of its name)");
        }

        if (opened is null && !launch)
        {
            return new Reading(false, -1, $"no mark \"{Since}\" yet");
        }

        int from = opened ?? 0;
        var hit = Lines(scope, from, sample, Source).FirstOrDefault(l => Pattern.IsMatch(l.Line)).Record;
        var startup = hit is null && scope.Startup is { } lines ? StartupHit(lines, sample) : null;
        hit ??= launch ? startup : null;
        return hit is null
            ? new Reading(false, -1, $"no log line {what} since {(launch ? "launch" : "t=" + Format.Number(scope.OpenedAt(from)))}"
                + (startup is null ? "" : "; one was logged while the game started " + (scope.Since(ConditionScope.Launch, sample) is null
                    ? $"(a check, require or wait with \"since\": \"{ConditionScope.Launch}\" reads from the game's launch)"
                    : $"(rename the mark \"{ConditionScope.Launch}\", then a check, require or wait with \"since\": \"{ConditionScope.Launch}\" reads from the game's launch)")))
            : new Reading(true, 0, $"log [{hit.Text(RecordFields.Level)} {hit.Text(RecordFields.Source)}] {hit.Text(RecordFields.Text).Split('\n')[0]} at t={Format.Number(hit.T)}");
    }

    /// <summary>Each line of the log records from <paramref name="from"/> up to <paramref name="sample"/>, from <paramref name="source"/> or any but the framework's own.</summary>
    internal static IEnumerable<(TraceRecord Record, string Line)> Lines(ConditionScope scope, int from, TraceRecord sample, string source) =>
        scope.Records.Skip(from).Where(r => r.Kind == RecordKinds.Log && r.AtOrBefore(sample)
                && (source.Length == 0 ? r.Text(RecordFields.Source) != Protocol.PluginName : r.Text(RecordFields.Source) == source))
            .SelectMany(r => r.Text(RecordFields.Text).Split('\n').Select(line => (r, line)));
}

/// <summary>Every part holds; the margin is the worst part's. False parts come first in the detail, an unread startup log last of them, since the others are false whatever it says.</summary>
public sealed class AllCondition(IReadOnlyList<Condition> parts) : Condition
{
    public IReadOnlyList<Condition> Parts { get; } = parts;

    public override IEnumerable<string> Paths => Parts.SelectMany(p => p.Paths).Distinct();

    public override IEnumerable<string> Events => Parts.SelectMany(p => p.Events).Distinct();

    public override IEnumerable<string> Sources => Parts.SelectMany(p => p.Sources).Distinct();

    public override Reading Read(TraceRecord sample, ConditionScope scope)
    {
        var readings = Parts.Select(p => p.Read(sample, scope)).ToList();
        bool ok = readings.All(r => r.Ok);
        IEnumerable<Reading> decisiveFirst = ok ? readings : readings.OrderBy(r => r.Ok).ThenBy(r => r.Detail.Contains(LogCondition.StartupUnread)).ThenByDescending(r => double.IsNegativeInfinity(r.Margin));
        return new Reading(ok, readings.Min(r => r.Margin), string.Join(", ", decisiveFirst.Select(r => r.Detail)));
    }
}

/// <summary>At least one part holds; the margin is the best part's, or when none holds and one was unreadable, -infinity.</summary>
public sealed class AnyCondition(IReadOnlyList<Condition> parts) : Condition
{
    public IReadOnlyList<Condition> Parts { get; } = parts;

    public override IEnumerable<string> Paths => Parts.SelectMany(p => p.Paths).Distinct();

    public override IEnumerable<string> Events => Parts.SelectMany(p => p.Events).Distinct();

    public override IEnumerable<string> Sources => Parts.SelectMany(p => p.Sources).Distinct();

    public override Reading Read(TraceRecord sample, ConditionScope scope)
    {
        var readings = Parts.Select(p => p.Read(sample, scope)).ToList();
        var ok = readings.Where(r => r.Ok).ToList();
        return ok.Count > 0
            ? new Reading(true, ok.Max(r => r.Margin), ok[0].Detail)
            : new Reading(false, readings.Any(r => double.IsNegativeInfinity(r.Margin)) ? double.NegativeInfinity : readings.Max(r => r.Margin),
                string.Join(" or ", readings.OrderByDescending(r => double.IsNegativeInfinity(r.Margin)).Select(r => r.Detail)));
    }
}

/// <summary>
/// The inner condition doesn't hold. A margin of -infinity marks a reading that couldn't be made (a missing or non-numeric
/// field), and that stays false: absent data never reads as a pass (decision 4).
/// </summary>
public sealed class NotCondition(Condition inner) : Condition
{
    public Condition Inner { get; } = inner;

    public override IEnumerable<string> Paths => Inner.Paths;

    public override IEnumerable<string> Events => Inner.Events;

    public override IEnumerable<string> Sources => Inner.Sources;

    public override Reading Read(TraceRecord sample, ConditionScope scope)
    {
        var r = Inner.Read(sample, scope);
        return double.IsNegativeInfinity(r.Margin) ? r with { Detail = $"not ({r.Detail})" } : new Reading(!r.Ok, -r.Margin, $"not ({r.Detail})");
    }
}

public enum WindowState { Pending, Met, Failed, Gap }

/// <summary>
/// The sim-time rules a wait or check decides by (decision 4), fed one sample at a time. The condition may first hold at any
/// sample until <c>deadline</c> seconds after the step starts, and must then hold for <c>hold</c> seconds without a break; a
/// false sample at or past the deadline decides Failed, and so does a first true one past it, since samples fall between the
/// deadline and the next. Two samples further apart than <c>maxGap</c> decide Gap, because a window with a hole in it proves
/// nothing. Acceleration divides each gap segment by its traced scale; scales below 1 keep the existing sim-time gap limit.
/// </summary>
public sealed class Window(double start, double deadline, double hold, double maxGap)
{
    double prevT = start;
    double gapFrom = start, gapS, scale = 1;
    readonly double failAt = start + deadline;
    double? runStart;

    /// <summary>The reading that decided, or while a run holds, its worst one so far.</summary>
    public Reading Decisive { get; private set; }

    public double DecidedAt { get; private set; }
    public double? MissedDeadline { get; private set; }
    public double HeldFor { get; private set; }
    public int Samples { get; private set; }

    /// <summary>Account for the old scale up to this trace event before using the new one.</summary>
    public void TimeScale(double t, double to)
    {
        AdvanceGap(t);
        scale = to;
    }

    void AdvanceGap(double t)
    {
        gapS += (t - gapFrom) / Math.Max(1, scale);
        gapFrom = t;
    }

    public WindowState Feed(double t, Reading r)
    {
        Samples++;
        DecidedAt = t;
        AdvanceGap(t);
        if (gapS > maxGap + 1e-6)
        {
            Decisive = r with { Detail = $"sample gap of {Format.Number(t - prevT)} s after t={Format.Number(prevT)}" };
            return WindowState.Gap;
        }

        prevT = t;
        gapS = 0;
        if (runStart is null && deadline > 0 && t > failAt + 1e-6)
        {
            MissedDeadline = failAt;
        }
        if (!r.Ok)
        {
            runStart = null;
            HeldFor = 0;
            Decisive = r;
            return t >= failAt ? WindowState.Failed : WindowState.Pending;
        }

        if (MissedDeadline is not null)
        {
            Decisive = r with { Ok = false, Detail = $"{r.Detail}, first at t={Format.Number(t)}, past the deadline" };
            return WindowState.Failed;
        }

        if (runStart is null || r.Margin < Decisive.Margin)
        {
            Decisive = r;
        }

        runStart ??= t;
        HeldFor = t - runStart.Value;

        // Trace times carry three decimals, so 0.7 - 0.3 may land a hair under 0.4.
        return HeldFor >= hold - 1e-6 ? WindowState.Met : WindowState.Pending;
    }
}

/// <summary>Number and value formatting shared by step details and the story, so the same value reads the same everywhere.</summary>
public static class Format
{
    public static string Number(double v) => v.ToString("#,0.##", CultureInfo.InvariantCulture);

    public static string Value(object v) => v switch
    {
        double d => Number(d),
        bool b => b ? "true" : "false",
        _ => v.ToString() ?? "",
    };
}
