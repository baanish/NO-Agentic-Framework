// The scenario-local check agentic_state.scenario.jsonc lists in its "checks" (decision 4): the runner compiles this file with
// Roslyn at lint, and its custom step calls TracksSimTime by name on each sample. It compares a mod state field's growth with
// the sim clock, arithmetic over time that no named check does.
using System;
using System.Linq;
using System.Text.Json;
using NoAgenticFramework.Shared;

public static class HoldTime
{
    const string HeldS = "mods.com.baanish.nuclearoption.agenticfixture.held_s";

    /// <summary>
    /// Over the latest run of samples since the step's window opened in which the fixture's held_s reads above 0: held_s grew by
    /// the sim time the run spans, within args.tol_s, once the run spans args.min_s. A shorter run is unreadable, so a not over
    /// it stays false.
    /// </summary>
    public static Reading TracksSimTime(TraceRecord sample, ConditionScope scope, JsonElement args)
    {
        double minS = args.GetProperty("min_s").GetDouble(), tolS = args.GetProperty("tol_s").GetDouble();
        double Held(TraceRecord r) => r.Fields.TryGetValue(HeldS, out var v) && v is double d ? d : 0;
        var run = scope.Records.Skip(scope.From).Where(r => r.Kind == RecordKinds.Sample && r.T <= sample.T).Reverse().TakeWhile(r => Held(r) > 0).Reverse().ToList();
        double spans = run.Count < 2 ? 0 : run[^1].T - run[0].T;
        if (spans < minS)
        {
            return new Reading(false, double.NegativeInfinity, $"held_s above 0 for {Format.Number(spans)} s of the {Format.Number(minS)} s needed");
        }

        double grew = Held(run[^1]) - Held(run[0]), margin = tolS - Math.Abs(grew - spans);
        return new Reading(margin >= 0, margin, $"held_s grew {Format.Number(grew)} s over {Format.Number(spans)} s of sim time (tol {Format.Number(tolS)} s)");
    }
}
