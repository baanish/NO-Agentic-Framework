using System;
using System.Collections.Generic;
using System.Linq;

namespace NoAgenticFramework.Shared;

public sealed record MeasurementTouch(string Kind, double T);

/// <summary>Contamination is evidence about measurements only. Checks keep their original inputs.</summary>
public static class MeasurementWindows
{
    public static List<MeasurementTouch> Touches(IReadOnlyList<TraceRecord> trace, int from, int to) =>
        trace.Skip(from).Take(to - from).Where(r => r.Kind == RecordKinds.Event
            && r.Text(RecordFields.Name) is EventNames.HumanInput or EventNames.FocusChanged)
            .Select(r => new MeasurementTouch(r.Text(RecordFields.Name), r.T)).ToList();

    public static RecordedValue Frames(IReadOnlyList<TraceRecord> trace, TraceRecord frames)
    {
        int end = trace.ToList().IndexOf(frames);
        int start = end;
        while (start > 0)
        {
            start--;
            if (trace[start].Kind == RecordKinds.Command && trace[start].Text(RecordFields.Name) == CommandNames.Perf)
            {
                start++;
                break;
            }
        }

        return new RecordedValue(frames.Text(RecordFields.Label), EventNames.Frames, frames.T,
            frames.Fields.Where(f => f.Key is EventFields.MeanMs or EventFields.P95Ms or EventFields.P99Ms or EventFields.GcCount or EventFields.Frames).ToDictionary(f => f.Key, f => f.Value))
            { Touches = Touches(trace, start, end) };
    }

    public static string Detail(IReadOnlyList<MeasurementTouch> touches) => touches.Count == 0 ? ""
        : "; contaminated: " + string.Join(", ", touches.Select(t => $"{t.Kind} at t={Format.Number(t.T)}"));
}
