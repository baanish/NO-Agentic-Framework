using System;
using System.Text.Json;
using NoAgenticFramework.Shared;

public static class AltChecks
{
    public static Reading AltAbove(TraceRecord sample, ConditionScope scope, JsonElement args)
    {
        double m = args.GetProperty("m").GetDouble();
        return sample.Fields.TryGetValue(SampleFields.OwnAltMslM, out var v) && v is double alt
            ? new Reading(alt > m, alt - m, $"alt {Format.Number(alt)} above {Format.Number(m)}")
            : new Reading(false, double.NegativeInfinity, "no altitude");
    }

    public static Reading Throws(TraceRecord sample, ConditionScope scope, JsonElement args) => throw new InvalidOperationException("no luck");

    static bool Helper() => true;
}
