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
        ("replay takes a run folder and cannot override its seed", ReplayCli),
        ("replay replaces next with execution steps and refuses a missing, reordered or wall-clock command", ReplaySteps),
        ("lint takes at_step on a stamped command as a whole number or next, and refuses another value, an act that takes effect on a later frame, or a command that takes no stamp", Lint),
    };

    static void ReplayCli()
    {
        Expect(CliArguments.Validate(["replay", "source"]) is null, "replay takes a run folder");
        Expect(CliArguments.Validate(["replay"]) is not null, "missing source");
        Expect(CliArguments.Validate(["replay", "source", "--seed", "2"]) is not null, "the source owns its seed");
    }

    static void ReplaySteps()
    {
        Expect(StepStamps.Recorded("time", ["scale=0.0"]), "a pause stops physics");
        Expect(!StepStamps.Recorded("time", ["scale=4"]), "a seeded frame cap does not change physics");
        Expect(!StepStamps.Recorded("config", ["key=a"]), "reading config does not change it");
        Expect(!StepStamps.Recorded("config", ["value=b", "dry_run=true"]), "a config probe writes nothing");
        Expect(StepStamps.Recorded("config", ["value=b", "dry_run=true", "dry_run=false"]), "the last dry_run decides");
        Expect(StepStamps.Recorded("mark", ["label=start"]), "marks delimit replay checks");
        Step down = new() { Kind = "act", Args = ["gear=down", "at_step=next"] };
        Step up = down with { Args = ["gear=up", "at_step=next"] };
        const string first = """{"name":"act","args":["gear=down"],"step":245,"at_step":245}""";
        const string second = """{"name":"act","args":["gear=up"],"step":486,"at_step":486}""";
        var steps = Replay.Stamp([down, new Step { Kind = "sleep" }, up], [first, second]);
        Expect(steps[0].Replayed && !steps[1].Replayed && steps[2].Replayed, "only the logged commands are prequeued");
        ExpectText(string.Join(" ", steps[0].Args), "gear=down at_step=245");
        ExpectText(steps[1].Kind, "sleep");
        ExpectText(string.Join(" ", steps[2].Args), "gear=up at_step=486");
        void Refused(string reason, params string[] rows)
        {
            try { Replay.Stamp([down, up], rows); }
            catch (ScenarioException e) { ExpectContains(e.Message, reason); return; }
            throw new Exception($"expected refusal: {reason}");
        }
        Refused("missing act", first);
        Refused("does not match", second, first);
        Refused("invalid physics step", first, second.Replace("486", "91"));
        Refused("between physics steps", first.Replace("\"at_step\":245", "\"at_step\":null"), second);
        Refused("outside the scenario", first, second, second);
        Step mark = new() { Kind = "mark", Args = ["label=start", "at_step=next"] };
        const string row = """{"name":"mark","args":["label=start"],"step":14,"at_step":14}""";
        try { Replay.Stamp([mark, mark], [row, row]); }
        catch (ScenarioException e) { ExpectContains(e.Message, "unique label"); return; }
        throw new Exception("a later mark could reset an earlier since check");
    }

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
