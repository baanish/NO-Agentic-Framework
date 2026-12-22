using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;
using static NoAgenticFramework.Tests.Program;

namespace NoAgenticFramework.Tests;

/// <summary>at_step: which step a stamp runs on, and what lint takes.</summary>
internal static class StepStampsTests
{
    public static readonly (string Name, Action Test)[] All =
    {
        ("a stamp runs on its own step when ahead, on the next step for next or a step already past (late), and refuses anything else", Resolve),
        ("lint takes at_step on a stamped command as a whole number or next, and refuses another value, an act that takes effect on a later frame, or a command that takes no stamp", Lint),
    };

    static void Resolve()
    {
        Expect(StepStamps.Resolve("600", 120) == (600, false), "a step ahead runs on itself");
        Expect(StepStamps.Resolve(StepStamps.Next, 120) == (121, false), "next runs on the next step");
        Expect(StepStamps.Resolve("120", 120) == (121, true), "the step just completed is late, run on the next");
        Expect(StepStamps.Resolve("3", 120) == (121, true), "a step long past is late");
        foreach (string bad in new[] { "-1", "1.5", "soon", "", " 5" })
            Expect(StepStamps.Resolve(bad, 120) is null, $"'{bad}' is refused");
    }

    static void Lint()
    {
        string Errors(string step)
        {
            try
            {
                ScenarioFile.Parse($$"""
                    { "mission": "airborne", "mods": "clean", "steps": [ {{step}}, { "check": { "path": "own.alive", "eq": true } } ] }
                    """, Templates, "stamped", Templates);
                return "";
            }
            catch (ScenarioException e)
            {
                return string.Join(" | ", e.Errors);
            }
        }

        ExpectText(Errors("""{ "fly": { "mode": "hold", "alt_msl_m": 3000, "hdg_deg": 0, "throttle": 0.8, "at_step": 600 } }"""), "");
        ExpectText(Errors("""{ "mark": { "label": "turn", "at_step": "next" } }"""), "");
        ExpectText(Errors("""{ "act": { "gear": "down", "at_step": 900 } }"""), "");
        ExpectText(Errors("""{ "act": { "gear": "down", "at_step": "soon" } }"""), "steps[0].act.at_step: " + StepStamps.Valid);
        ExpectText(Errors("""{ "act": { "flares": 1, "at_step": 900 } }"""), "steps[0].act.at_step: at_step is refused on act flares: only act station, target, gear, eject take effect on their step");
        ExpectContains(Errors("""{ "time": { "scale": 1, "at_step": 600 } }"""), "unknown field \"at_step\"");
        ExpectContains(Errors("""{ "screenshot": { "name": "x", "at_step": 600 } }"""), "unknown field \"at_step\"");
    }
}
