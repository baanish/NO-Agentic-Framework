using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>The pure rule of act: one action, or a whole hold on the input controller.</summary>
internal static class ActRulesTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("act's arguments: one action, or hold with an action the controller carries, dir + or -, and seconds above 0 up to 30; fire and the countermeasures take the same seconds", Args),
        ("act targets preserve exact names and order, accept each all-kind, and refuse empty names, duplicates and unknown kinds", Targets),
    };

    static string? Error(params (string Key, string Value)[] args) => ActRules.ArgsError(args.ToDictionary(a => a.Key, a => a.Value));

    static void Targets()
    {
        Expect(CommandArgs.ParseActTargets("Bandit 1.A", out var single, out var kind) is null && kind is null
            && single.SequenceEqual(new[] { "Bandit 1.A" }), "the single form retains the exact UniqueName");
        Expect(CommandArgs.ParseActTargets("T3,T1,T2", out var names, out kind) is null && kind is null
            && names.SequenceEqual(new[] { "T3", "T1", "T2" }), "named targets retain their supplied order");
        foreach (var expected in new[] { "missiles", "aircraft", "vehicles", "ships", "all" })
        {
            Expect(CommandArgs.ParseActTargets("all:" + expected, out names, out kind) is null && kind == expected && names.Length == 0,
                $"all:{expected} is a kind, not a unit name");
        }

        foreach (var empty in new[] { "", "T1,", ",T1", "T1,,T2", "T1, ,T2" })
        {
            ExpectText(CommandArgs.ParseActTargets(empty, out _, out _)!, $"target={empty}: needs a UniqueName or a comma-separated list of UniqueNames");
        }

        ExpectText(CommandArgs.ParseActTargets("T1,T1", out _, out _)!, "target=T1,T1: each UniqueName must appear once");
        ExpectText(CommandArgs.ParseActTargets("all:tanks", out _, out _)!, "target=all:tanks: use all:<kind> (valid: missiles, aircraft, vehicles, ships, all)");
    }

    static void Args()
    {
        Expect(Error(("fire", "1")) is null && Error(("hold", "Throttle"), ("dir", "+"), ("seconds", "3")) is null && Error(("hold", "Throttle"), ("dir", "-"), ("seconds", "30")) is null,
            "one action, or a whole hold");
        foreach (var notOne in new[] { Error(("gear", "up"), ("fire", "1")), Error(("dir", "+")), Error() })
        {
            Expect(notOne!.StartsWith("takes exactly one action (valid: station, ") && notOne.EndsWith("), or hold with dir and seconds") && !notOne.Contains("hold, dir"),
                $"two actions, a hold's argument alone, or none: {notOne}");
        }

        ExpectText(Error(("hold", "Throttle"), ("dir", "+"), ("seconds", "3"), ("fire", "1"))!, "hold takes dir and seconds, not fire");
        ExpectContains(Error(("hold", "Pitch"), ("dir", "+"), ("seconds", "3"))!, "hold=Pitch is not an action the input controller carries (valid: Throttle");
        ExpectText(Error(("hold", "Throttle"), ("dir", "up"), ("seconds", "3"))!, "dir=up: hold the action's positive (dir=+) or negative (dir=-) direction");
        ExpectText(Error(("hold", "Throttle"), ("seconds", "3"))!, "dir=: hold the action's positive (dir=+) or negative (dir=-) direction");
        foreach (var seconds in new[] { "0", "30.5", "three" })
        {
            ExpectText(Error(("hold", "Throttle"), ("dir", "-"), ("seconds", seconds))!, $"seconds={seconds}: hold it for a number of sim seconds above 0, at most 30");
        }

        ExpectText(Error(("fire", "40"))!, "fire=40: hold it for a number of sim seconds above 0, at most 30");
        ExpectText(Error(("flares", "0"))!, "flares=0: hold it for a number of sim seconds above 0, at most 30");
        Expect(Error(("chaff", "30")) is null && Error(("jammer", "0.5")) is null && Error(("station", "40")) is null, "a countermeasure's seconds up to 30; a station's number is no duration");
    }
}
