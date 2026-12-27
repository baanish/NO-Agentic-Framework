using System.Runtime.Versioning;
using NoAgenticFramework.Runner;
using NoAgenticFramework.Shared;

// The linked Game.cs reads the PlayerPrefs registry key, as the runner does; both run on Windows only.
[assembly: SupportedOSPlatform("windows")]

namespace NoAgenticFramework.Tests;

internal static class Program
{
    /// <summary>
    /// Set by --allow-uncaptured-sample-paths, the default for Install-Local.ps1 but not Build.ps1: a catalog path no
    /// recorded sample fixture holds yet reads as SKIP, naming the paths, instead of FAIL, so a branch that adds a sample path can install
    /// for the run that captures its fixture. Without it, the default, that test fails.
    /// </summary>
    internal static bool AllowUncapturedSamplePaths;

    private static int Main(string[] args)
    {
        foreach (var arg in args)
        {
            if (arg != "--allow-uncaptured-sample-paths")
            {
                Console.WriteLine($"unknown argument '{arg}' (valid: --allow-uncaptured-sample-paths)");
                return 2;
            }

            AllowUncapturedSamplePaths = true;
        }

        var tests = new List<(string Name, Action Test)>();
        tests.AddRange(ConditionsTests.All);
        tests.AddRange(MeasurementWindowsTests.All);
        tests.AddRange(WindowTests.All);
        tests.AddRange(ActivationRulesTests.All);
        tests.AddRange(SoloFlightTests.All);
        tests.AddRange(VerdictTests.All);
        tests.AddRange(StoryTests.All);
        tests.AddRange(ScenarioFileTests.All);
        tests.AddRange(ProfileTests.All);
        tests.AddRange(SessionTests.All);
        tests.AddRange(SharedPcTests.All);
        tests.AddRange(PrefsGuardTests.All);
        tests.AddRange(CommandSurfaceTests.All);
        tests.AddRange(RunPruneTests.All);
        tests.AddRange(RunGameTests.All);
        tests.AddRange(GameLaunchTests.All);
        tests.AddRange(ObservationTests.All);
        tests.AddRange(NamedChecksTests.All);
        tests.AddRange(InterpreterTests.All);
        tests.AddRange(SpeedPlanTests.All);
        tests.AddRange(GameAiTests.All);
        tests.AddRange(FlightRulesTests.All);
        tests.AddRange(ActRulesTests.All);
        tests.AddRange(CameraRulesTests.All);
        tests.AddRange(InputRulesTests.All);
        tests.AddRange(VideoRulesTests.All);
        tests.AddRange(DigestTests.All);
        tests.AddRange(GroupTests.All);
        tests.AddRange(JoinTests.All);
        tests.AddRange(ScenarioChecksTests.All);
        tests.AddRange(WindowLayoutTests.All);
        tests.AddRange(SavedMissionTests.All);
        tests.AddRange(TraceFileTests.All);
        tests.AddRange(StagedStateTests.All);
        tests.AddRange(HangarTests.All);
        tests.AddRange(AgentNoticeTests.All);
        tests.AddRange(QueueTests.All);
        tests.AddRange(QueueReceiptTests.All);
        tests.AddRange(PluginBuildTests.All);
        tests.AddRange(GameVersionTests.All);

        var failed = 0;
        var skipped = 0;
        foreach (var (name, test) in tests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS {name}");
            }
            catch (SkipException skip)
            {
                skipped++;
                Console.WriteLine($"SKIP {name}: {skip.Message}");
            }
            catch (Exception exception)
            {
                failed++;
                Console.WriteLine($"FAIL {name}: {exception.Message}");
            }
        }

        int ran = tests.Count - skipped;
        Console.WriteLine((failed == 0 ? $"All {ran} tests passed." : $"{failed} of {ran} tests failed.") + (skipped == 0 ? "" : $" {skipped} skipped."));
        return failed == 0 ? 0 : 1;
    }

    internal static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    internal static IReadOnlyList<TraceRecord> LoadTrace(string fixture)
    {
        var trace = new TraceFile(Fixture(fixture));
        trace.ReadNew();
        return trace.Records;
    }

    internal static string Templates => Path.Combine(AppContext.BaseDirectory, "templates");

    /// <summary>The scope of a condition read with no trace around its sample.</summary>
    internal static readonly ConditionScope NoTrace = new(Array.Empty<TraceRecord>(), 0);

    internal static TraceRecord Record(string kind, double t, params (string Field, object Value)[] fields) =>
        new() { Kind = kind, T = t, Fields = fields.ToDictionary(f => f.Field, f => f.Value) };

    /// <summary>The repo the tests were built from: the nearest folder above the test binaries holding AGENTS.md.</summary>
    internal static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            {
                dir = dir.Parent;
            }

            return dir?.FullName ?? throw new InvalidOperationException("no AGENTS.md above " + AppContext.BaseDirectory);
        }
    }

    /// <summary>A test that can't run here: Main reports it as SKIP, counted neither as passed nor as failed.</summary>
    internal sealed class SkipException(string reason) : Exception(reason);

    /// <summary>Skips the calling test off Windows, for one that reads what only Windows has (the registry, a Win32 API, its path or socket rules).</summary>
    internal static void WindowsOnly(string what)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new SkipException($"Windows only: {what}");
        }
    }

    internal static void Expect(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    internal static void ExpectText(string actual, string expected) =>
        Expect(actual == expected, $"expected '{expected}', got '{actual}'");

    internal static void ExpectContains(string actual, string part) =>
        Expect(actual.Contains(part, StringComparison.Ordinal), $"expected '{part}' in '{actual}'");
}
