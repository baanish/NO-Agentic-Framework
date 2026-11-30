using NoAgenticFramework.Shared;

namespace NoAgenticFramework.Runner;

/// <summary>
/// <c>no-agentic selftest</c>: the bundled scenarios in <c>templates/selftest/</c>, each run on the real game in turn and held
/// to the exit code and reason it must give, so every verdict path of decision 4 is proven end to end on this PC.
/// </summary>
internal static class SelfTest
{
    /// <summary>
    /// For game_exit, the selftest kills its own game by PID this many wall seconds after the mark labelled
    /// <see cref="EndGameMark"/> reaches the trace: a stand-in for a crash inside the check window that follows it.
    /// </summary>
    public const double EndGameAfterS = 3;

    public const string EndGameMark = "the selftest ends the game here";

    internal static readonly (string Scenario, int Exit, string Reason)[] Cases =
    {
        ("pass", 0, "steps passed"),
        ("fail", 1, "check "),
        ("require_failed", 2, "setup: require not met"),
        ("refused_command", 2, "setup: spawn refused"),
        ("paused_wait", 2, "harness: sim time stopped"),
        ("game_exit", 2, "harness: the game exited"),
    };

    /// <summary>Runs every case through <paramref name="execute"/>, which ends the game after <see cref="EndGameMark"/>; only game_exit carries that mark.</summary>
    public static int Run(string templates, Func<Scenario, Verdict> execute)
    {
        var rows = new List<string> { $"{"scenario",-16} {"expected",-15} {"actual",-15} result" };
        int mismatches = 0;
        foreach (var (name, exit, reason) in Cases)
        {
            Console.WriteLine($"== selftest {name}: expecting exit {exit}, reason containing \"{reason}\"");
            Verdict verdict;
            try
            {
                verdict = execute(ScenarioFile.Load(Path.Combine(templates, "selftest", name + ScenarioFile.Extension), templates));
            }
            catch (ScenarioException e)
            {
                verdict = new Verdict(Outcome.Inconclusive, "setup: the bundled scenario has lint errors: " + string.Join("; ", e.Errors));
            }

            bool ok = verdict.ExitCode == exit && verdict.Reason.Contains(reason, StringComparison.Ordinal);
            mismatches += ok ? 0 : 1;
            rows.Add($"{name,-16} {$"{exit} {Word(exit)}",-15} {$"{verdict.ExitCode} {Verdict.Word(verdict.Outcome)}",-15} {(ok ? "ok" : "MISMATCH: " + verdict.Reason)}");
        }

        rows.ForEach(Console.WriteLine);
        Console.WriteLine(mismatches == 0 ? $"selftest: all {Cases.Length} scenarios gave their expected verdict" : $"selftest: {mismatches} of {Cases.Length} scenarios did not");
        return mismatches == 0 ? 0 : 1;
    }

    static string Word(int exit) => Verdict.Word(exit switch { 0 => Outcome.Pass, 1 => Outcome.Fail, _ => Outcome.Inconclusive });
}
