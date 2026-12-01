// The scenario-local check flown.jsonc lists in its "checks": it reads only its own args, so a sweep that rewrote them shows.
using System.Text.Json;
using NoAgenticFramework.Shared;

public static class Calibration
{
    public static Reading IsMultirole1(TraceRecord sample, ConditionScope scope, JsonElement args) =>
        new(args.GetProperty("eq").GetString() == "Multirole1", 0, args.GetProperty("eq").GetString() ?? "");
}
