using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;
using static NoAgenticFramework.Tests.ScenarioFileTests;

namespace NoAgenticFramework.Tests;

/// <summary>Scenario-local C# checks, compiled from Fixtures/checks/, and the mods.&lt;guid&gt; paths a mod's AgenticState() fills.</summary>
internal static class ScenarioChecksTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("a scenario-local check compiles at lint and reads through a custom condition with its args, under not like a named check; a throw is the scenario's", CompiledAndCalled),
        ("a scenario-local check's scope ends at its sample's frame, so at one frozen sim time it reads no record of a later frame", ScopeThroughFrame),
        ("a scenario with a checks file records truth, since no step says what a check reads", ChecksRecordTruth),
        ("a missing checks file, a compile error, a public static method of another shape and a custom name no check has are lint errors", CheckLintErrors),
        ("a mods.<guid>.<key> path takes any key and bound, reads under a dotted GUID, and the ready gate wants a plugin with an AgenticState() for it", ModStatePaths),
    };

    static string WithChecks(string file) => Top + $" \"checks\": [\"checks/{file}\"],";

    static void CompiledAndCalled()
    {
        var not = Parse("{ \"check\": { \"not\": { \"custom\": { \"name\": \"AltAbove\", \"args\": { \"m\": 3000 } } } } }", WithChecks("alt_checks.cs"), Fixture("")).Steps[0].Condition!;
        var high = Record(RecordKinds.Sample, 1, (SampleFields.OwnAltMslM, 3500.0));
        var reading = not.Read(high, NoTrace);
        ExpectText($"{reading.Ok} {Format.Number(reading.Margin)} {reading.Detail}", "False -500 not (alt 3,500 above 3,000)");

        var throws = Parse("{ \"check\": { \"custom\": { \"name\": \"Throws\" } } }", WithChecks("alt_checks.cs"), Fixture("")).Steps[0].Condition!;
        try
        {
            throws.Read(high, NoTrace);
            throw new InvalidOperationException("a throwing check read without a ScenarioCheckException");
        }
        catch (ScenarioCheckException e)
        {
            ExpectContains(e.Message, "the scenario-local check Throws threw InvalidOperationException: no luck at AltChecks.Throws(");
            ExpectContains(e.Message, "alt_checks.cs:line 15");
        }
    }

    static void ScopeThroughFrame()
    {
        var first = Record(RecordKinds.Sample, 1, (RecordFields.Frame, 1.0));
        var last = Record(RecordKinds.Sample, 1, (RecordFields.Frame, 2.0));
        var scope = new ConditionScope([first, Record(RecordKinds.Event, 1, (RecordFields.Name, EventNames.Mark), (RecordFields.Label, "later"), (RecordFields.Frame, 2.0)), last], 0);
        var seen = new CustomCondition("Seen", (sample, s, _) => new Reading(true, 0, $"{s.Records.Count} records, mark {s.Since("later", sample.T)?.ToString() ?? "none"}"), default);
        ExpectText(seen.Read(first, scope).Detail, "1 records, mark none");
        ExpectText(seen.Read(last, scope).Detail, "3 records, mark 2");
    }

    static void ChecksRecordTruth()
    {
        const string Custom = "{ \"check\": { \"custom\": { \"name\": \"AltAbove\", \"args\": { \"m\": 3000 } } } }";
        Expect(Parse(Custom, WithChecks("alt_checks.cs"), Fixture("")).ReadsTruth, "a custom check alone, with no truth path in any step, records truth");
        Expect(!ScenarioFile.Parse($"{{ {WithChecks("alt_checks.cs")} \"steps\": [ {Custom} ] }}", Fixture(""), "test", Templates, launch: true).ReadsTruth,
            "a launch reads no steps, so its checks files record no truth");
    }

    static void CheckLintErrors()
    {
        ExpectContains(Errors(Check, WithChecks("nowhere.cs"), Fixture(""))[0], "checks: no file " + Fixture(Path.Combine("checks", "nowhere.cs")));
        ExpectContains(Errors(Check, WithChecks("broken_checks.cs"), Fixture(""))[0],
            "checks: checks/broken_checks.cs(6,97): error CS0103: The name 'undefinedName' does not exist in the current context");
        ExpectText(Errors(Check, WithChecks("shapeless_checks.cs"), Fixture(""))[0], "checks: ShapelessChecks.Near is public static but not a check: a check is"
            + " public static Reading <Name>(TraceRecord sample, ConditionScope scope, JsonElement args); make a helper private");
        ExpectText(Errors("{ \"check\": { \"custom\": { \"name\": \"AltBelow\" } } }", WithChecks("alt_checks.cs"), Fixture(""))[0],
            "steps[0].check.custom.name: \"AltBelow\" is no check in the scenario's \"checks\" files (checks: AltAbove, Throws)");
    }

    static void ModStatePaths()
    {
        const string Held = "mods.com.example.mymod.held_s";
        string steps = $"{{ \"check\": {{ \"path\": \"{Held}\", \"eq\": \"x\" }} }}, {{ \"check\": {{ \"path\": \"{Held}\", \"gt\": 1 }} }}";
        var mirror = Parse(steps, "\"mission\": \"airborne\",");

        // A GUID's dots stay in the path as the trace flattens it.
        Expect(mirror.Steps[1].Condition!.Read(TraceFile.Parse("{\"kind\":\"sample\",\"t\":1,\"mods\":{\"com.example.mymod\":{\"held_s\":1.5}}}"), NoTrace).Ok,
            "held_s 1.5 reads under its dotted GUID");

        ExpectText(Interpreter.UnstatedMod(mirror, new[] { "com.example.other" }) ?? "",
            $"setup: {Held} reads no plugin with a public AgenticState() (plugins with one: com.example.other)");
        Expect(Interpreter.UnstatedMod(mirror, new[] { "com.example.mymod" }) is null, "a plugin with an AgenticState() passes the gate");
    }
}
