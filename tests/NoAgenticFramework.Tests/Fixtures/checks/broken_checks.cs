using System.Text.Json;
using NoAgenticFramework.Shared;

public static class BrokenChecks
{
    public static Reading Broken(TraceRecord sample, ConditionScope scope, JsonElement args) => undefinedName;
}
